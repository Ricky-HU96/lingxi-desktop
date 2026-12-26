using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace LingxiDesk
{
    internal static class ClientTest
    {
        const string Root = "https://client.invalid:8443";
        const string StreamPath = "/api/chat2/conversations/7/stream";
        static readonly CancellationToken None = CancellationToken.None;

        static void Check(bool complete,string issue)
        {
            if (!complete) throw new InvalidOperationException("灵犀连接测试失败，"+issue);
        }

        static async Task Reject(Task work,string reason)
        {
            try { await work; }
            catch (InvalidOperationException ex)
            {
                Check(ex.Message.Contains(reason),"没有给出预期的错误说明");
                return;
            }
            throw new InvalidOperationException("灵犀连接测试失败，意外接受了无效请求");
        }

        static async Task Cancelled(Task work)
        {
            try { await work; }
            catch (OperationCanceledException) { return; }
            throw new InvalidOperationException("灵犀连接测试失败，取消后仍返回旧结果");
        }

        static HttpResponseMessage JsonResponse(object data,int status=200)
        {
            return new HttpResponseMessage((HttpStatusCode)status) {
                Content=new StringContent(new JavaScriptSerializer().Serialize(data),Encoding.UTF8,"application/json")
            };
        }

        // 模拟处理器不创建网络连接。每次连接都有单独的账号、校验标记和挂起请求。
        sealed class Mock : HttpMessageHandler
        {
            internal int User, Health, Logout, Searches, Expire;
            internal bool LoginOnly, ChangedUser, BadOrigin, BadHeader, Closed, NoKnowledge;
            internal readonly TaskCompletionSource<HttpResponseMessage> Delay =
                new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal readonly TaskCompletionSource<bool> Arrived =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal readonly TaskCompletionSource<bool> Disposed =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal CancellationToken WaitToken;
            string Name { get { return User==1 ? "甲" : "乙"; } }
            string Csrf { get { return "mock-"+User; } }

            protected override void Dispose(bool disposing)
            {
                Closed = true;
                base.Dispose(disposing);
                Disposed.TrySetResult(true);
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                var uri=request.RequestUri;
                if (uri.GetLeftPart(UriPartial.Authority)!=Root) BadOrigin=true;
                IEnumerable<string> headers;
                string supplied=request.Headers.TryGetValues("X-EG2-CSRF",out headers) ? String.Join(",",headers) : null;
                if (supplied!=(User==0 ? null : Csrf)) BadHeader=true;
                string path=uri.AbsolutePath;
                if (path=="/health")
                {
                    Health++;
                    return JsonResponse(new { status="ok",version="4.0.0",model_ready=false,pid=99 });
                }
                if (path=="/api/auth/status") return JsonResponse(new { user=(object)null,need_bootstrap=false });
                if (path=="/api/auth/login")
                {
                    var payload=new JavaScriptSerializer().Deserialize<Json>(await request.Content.ReadAsStringAsync());
                    string name=LingxiClient.Field(payload,"name");
                    if (request.Method!=HttpMethod.Post || (name!="甲" && name!="乙") ||
                        LingxiClient.Field(payload,"pwd")!="测试专用") return JsonResponse(new {},401);
                    User=name=="甲" ? 1 : 2;
                    return JsonResponse(new { user=new { id=User,name=Name },csrf=Csrf });
                }
                if (path=="/api/auth/logout")
                {
                    if (request.Method==HttpMethod.Post) Logout++;
                    return JsonResponse(new { ok=true });
                }
                if (path=="/api/auth/me") return JsonResponse(new { user=new { id=ChangedUser ? 88 : User,name=Name } });
                if (path=="/api/kb") return JsonResponse(new { kbs=new object[0] },NoKnowledge ? 404 : LoginOnly && User==0 ? 401 : 200);
                if (path=="/api/search")
                {
                    Searches++;
                    if (LoginOnly && User==0) return JsonResponse(new {},401);
                    if (uri.Query=="?q=wait")
                    {
                        WaitToken=token;
                        Arrived.TrySetResult(true);
                        return await Delay.Task;
                    }
                    if (Expire!=0) return JsonResponse(new {},Expire);
                    return JsonResponse(new { results=new[] { new { id=User } } });
                }
                if (path=="/api/preview/1/text" || path=="/api/preview/2/text")
                    return path=="/api/preview/"+User+"/text" ? JsonResponse(new { text=Name }) : JsonResponse(new {},403);
                if (path=="/api/chat2/conversations" && request.Method==HttpMethod.Post)
                    return JsonResponse(new { id=7 });
                if (path==StreamPath && request.Method==HttpMethod.Post)
                {
                    const string stream=": 连接正常\r\ndata: {\"delta\":\"你\"}\n\ndata:{\"delta\":\"好\"}\r\n\r\n"+
                        "data: {\"done\":true}\n\ndata: [DONE]\n\ndata: {\"delta\":\"后续内容应被忽略\"}\n\n";
                    return new HttpResponseMessage(HttpStatusCode.OK) {
                        Content=new StringContent(stream,Encoding.UTF8,"text/event-stream")
                    };
                }
                return JsonResponse(new {},404);
            }
        }

        static async Task Simulate()
        {
            foreach (var invalid in new [] { "http://client.invalid", "https://other@client.invalid/",
                "https://client.invalid/search", "https://client.invalid/?x=1", "https://client.invalid/#chat",
                "file:///C:/test", "ftp://client.invalid/" })
            {
                bool denied=false;
                try { LingxiClient.Origin(invalid); }
                catch (InvalidOperationException) { denied=true; }
                Check(denied,"服务根地址校验");
            }
            Check(LingxiClient.Origin(LingxiClient.Local).IsLoopback && LingxiClient.Origin(Root).Port==8443,
                "未接受有效地址");
            var attempts=new List<Mock>();
            bool requireLogin=true;
            var client=new LingxiClient(delegate {
                var mock=new Mock { LoginOnly=requireLogin };
                attempts.Add(mock); return mock;
            });
            int notifications=0;
            client.Changed+=delegate { notifications++; };
            await Reject(client.GetAsync("/api/search",None),"连接");
            await Reject(client.ConnectAsync(Root,"甲","",None),"同时");
            Check(attempts.Count==0,"未填写完整账号仍发出请求");
            await Reject(client.ConnectAsync(Root,"","",None),"登录");
            await Reject(client.ConnectAsync(Root,"甲","错误",None),"密码");
            Check(!client.Connected && notifications==0 && attempts.All(h=>h.Closed),"连接失败未释放会话");
            requireLogin=false;
            await client.ConnectAsync(Root,"","",None);
            Check(client.Connected && !client.ModelReady && client.Label.Contains("访客"),"模型加载期间访客状态错误");
            await Reject(client.GetAsync("//other.invalid/api/search",None),"接口");
            await Reject(client.GetAsync("https://other.invalid/api/search",None),"接口");
            await Reject(client.GetAsync("/api/../unrelated",None),"接口");
            var visitor=attempts.Last();
            Check(visitor.Searches==1,"访客连接未检查检索权限");
            visitor.NoKnowledge=true;
            await Reject(client.GetAsync("/api/kb",None),"缺少知识库接口");
            Check(client.Connected,"缺少知识库导致其他功能断开");
            visitor.Expire=503;
            await Reject(client.GetAsync("/api/search",None),"模型");
            client.Disconnect();
            Check(visitor.Logout==0 && visitor.Closed && !client.Connected,"断开访客时发生写请求");

            await client.ConnectAsync(Root,"甲","测试专用",None);
            var first=attempts.Last();
            await Reject(client.ConnectAsync(Root,"乙","测试专用",None),"断开");
            Check(LingxiClient.Field(await client.GetAsync("/api/preview/1/text",None),"text")=="甲","账号甲预览");
            await Reject(client.GetAsync("/api/preview/2/text",None),"无权");
            Check(client.Connected && first.Logout==0,"仅拒绝预览却导致账号退出");
            var delayed=client.GetAsync("/api/search?q=wait",None);
            await Task.WhenAny(first.Arrived.Task,delayed,Task.Delay(4000));
            Check(!delayed.IsCompleted && first.WaitToken.CanBeCanceled,"首次搜索未保持待处理");
            client.Disconnect();
            await Task.WhenAny(first.Disposed.Task,Task.Delay(4000));
            Check(first.WaitToken.IsCancellationRequested && first.Logout==1 && first.Closed,"退出未释放旧连接");
            await client.ConnectAsync(Root,"乙","测试专用",None);
            var second=attempts.Last();
            first.Delay.SetResult(JsonResponse(new { results=new[] { new { id=1 } } }));
            await Cancelled(delayed);
            Check(client.Label.Contains("乙") && !client.Label.Contains("甲"),"旧账号回包干扰新连接");
            await Reject(client.GetAsync("/api/preview/1/text",None),"无权");
            Check(LingxiClient.Field(await client.GetAsync("/api/preview/2/text",None),"text")=="乙","账号乙预览");
            using (var stop=new CancellationTokenSource())
            {
                var pending=client.GetAsync("/api/search?q=wait",stop.Token);
                await Task.WhenAny(second.Arrived.Task,pending,Task.Delay(4000));
                var regular=await client.GetAsync("/api/search?q=second",None);
                var results=(object[])regular["results"];
                Check(results.Length==1 && LingxiClient.Field((Json)results[0],"id")=="2","并发搜索响应归属错误");
                stop.Cancel();
                Check(second.WaitToken.IsCancellationRequested,"未传递取消信号");
                second.Delay.SetResult(JsonResponse(new { results=new object[0] }));
                await Cancelled(pending);
            }

            var conversation=await client.PostAsync("/api/chat2/conversations",new { title="模拟" },None);
            Check(LingxiClient.Field(conversation,"id")=="7","模拟会话未成功创建");
            var fragments=new List<Json>();
            await client.StreamAsync(StreamPath,new { text="本地模拟" },fragments.Add,None);
            Check(fragments.Count==3 && LingxiClient.Field(fragments[0],"delta")=="你" &&
                LingxiClient.Field(fragments[1],"delta")=="好" && Object.Equals(fragments[2]["done"],true),
                "流式响应的片段或结束标记错误");
            using (var end=new CancellationTokenSource())
            {
                int received=0;
                await Cancelled(client.StreamAsync(StreamPath,new {},delegate { received++; end.Cancel(); },end.Token));
                Check(received==1 && client.Connected,"单卡取消导致其他连接失效或继续回调");
            }
            int before=second.Searches;
            second.ChangedUser=true;
            await Reject(client.GetAsync("/api/search",None),"失效");
            await Task.WhenAny(second.Disposed.Task,Task.Delay(4000));
            Check(before==second.Searches && !client.Connected && second.Logout==1,"账号身份变化后继续读取资料");
            await client.ConnectAsync(Root,"甲","测试专用",None);
            var last=attempts.Last();
            last.Expire=401;
            await Reject(client.GetAsync("/api/search",None),"失效");
            client.Disconnect();
            await Task.WhenAny(last.Disposed.Task,Task.Delay(4000));
            Check(last.Logout==1 && !client.Connected && notifications==8,"会话失效或重复退出");
            Check(attempts.All(h=>h.Health==1 && !h.BadHeader && !h.BadOrigin && h.Closed),
                "来源、跨请求校验标记或资源清理异常");
        }

        internal static void Run()
        {
            Task.Run((Func<Task>)Simulate).GetAwaiter().GetResult();
            Console.WriteLine("通过：模拟访客、两账号隔离、同源、失效、权限、并发取消、旧回包与流式片段。");
        }

        // 仅显式实测时访问本机访客接口，校验字段，不输出检索词、文件名、路径或资料内容。
        internal static void Live()
        {
            Task.Run(async delegate {
                var client=new LingxiClient();
                try
                {
                    const string local="http://127.0.0.1:8199";
                    await client.ConnectAsync(local,"","",None);
                    string word="桌面验收样例"+Guid.NewGuid().ToString("N");
                    var response=await client.GetAsync("/api/search?top_k=1&q="+Uri.EscapeDataString(word),None);
                    object raw;
                    int count;
                    Check(client.Address==local && response.TryGetValue("results",out raw) && raw is object[] &&
                        Int32.TryParse(LingxiClient.Field(response,"count"),out count) && count>=0 && count<=1 &&
                        count==((object[])raw).Length && LingxiClient.Field(response,"query")==word,"本机访客搜索返回格式");
                }
                finally { client.Disconnect(); }
            }).GetAwaiter().GetResult();
            Console.WriteLine("通过：本机访客连接与只读检索，未输出资料内容。");
        }
    }
}

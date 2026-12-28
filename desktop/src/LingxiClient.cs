using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace LingxiDesk
{
    // 各卡片共用显式建立的灵犀会话。地址、密码、会话令牌均不写入布局。
    internal sealed class LingxiClient
    {
        internal const string Local = "http://127.0.0.1:8199";
        internal const string Repository = "https://github.com/yqdnsjs-qq/lingxi";
        internal const string Releases = Repository+"/releases/latest";
        internal const string Deployment = Repository+"/blob/main/docs/部署手册.md";
        const string GuestProbe = "/api/search?q=&top_k=1";
        const int Limit = 4 * 1024 * 1024;
        sealed class Session
        {
            internal HttpClient Http;
            internal string UserId, UserName;
            internal bool Ready;
            internal readonly CancellationTokenSource End = new CancellationTokenSource();
        }
        readonly Func<HttpMessageHandler> handler;
        Session current;
        internal event Action Changed;
        internal bool Connected { get { return current!=null; } }
        internal string Address { get; private set; }
        internal string Label { get { return current==null ? "未连接" : (current.UserName ?? "访客") + " · " + Address; } }
        internal bool ModelReady { get { return current!=null && current.Ready; } }

        internal LingxiClient(Func<HttpMessageHandler> factory=null)
        {
            Address=Local;
            handler=factory ?? delegate { return new HttpClientHandler {
                AllowAutoRedirect=false, UseCookies=true, CookieContainer=new CookieContainer(),
                UseDefaultCredentials=false, AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
            }; };
        }

        internal static Uri Origin(string address)
        {
            Uri target;
            if (!Uri.TryCreate((address??"").Trim(),UriKind.Absolute,out target) || target.Host.Length==0 ||
                target.UserInfo.Length!=0 || target.AbsolutePath!="/" || target.Query.Length!=0 ||
                target.Fragment.Length!=0 || target.Port<=0)
                throw new InvalidOperationException("请输入服务根地址，不要附加路径、账号、查询参数或片段。");
            bool local=target.Host=="127.0.0.1" || target.Host=="localhost" || target.Host=="[::1]";
            if (target.Scheme!="https" && !(target.Scheme=="http" && local))
                throw new InvalidOperationException("远程灵犀请使用 HTTPS 地址。本机可用 http://127.0.0.1:8199。");
            return target;
        }

        internal static string Field(Json data,string key)
        {
            object value;
            return data!=null && data.TryGetValue(key,out value) && value!=null ? Convert.ToString(value) : "";
        }

        internal async Task ConnectAsync(string address,string name,string password,CancellationToken cancel)
        {
            if (Connected) throw new InvalidOperationException("请先断开原会话。");
            var origin=Origin(address);
            name=(name??"").Trim();
            if ((name.Length==0)!=String.IsNullOrEmpty(password)) throw new InvalidOperationException("请同时填写账号和密码，或都留空。");
            var link=new Session { Http=new HttpClient(handler()) { BaseAddress=origin,
                MaxResponseContentBufferSize=Limit, Timeout=Timeout.InfiniteTimeSpan } };
            try
            {
                var info=await Request(link,"/health",null,null,cancel,12);
                if (Field(info,"status")!="ok" || Field(info,"version").Length==0 || !info.ContainsKey("model_ready") || !info.ContainsKey("pid"))
                    throw new InvalidOperationException("该地址未返回兼容的灵犀服务信息。");
                link.Ready=Object.Equals(info["model_ready"],true);
                var status=await Request(link,"/api/auth/status",null,null,cancel,15);
                if (!status.ContainsKey("user") || !status.ContainsKey("need_bootstrap"))
                    throw new InvalidOperationException("该服务不支持灵犀账号。");
                if (name.Length!=0)
                {
                    var login=await Request(link,"/api/auth/login",new { name=name,pwd=password },null,cancel,20);
                    object user;
                    if (!login.TryGetValue("user",out user) || !(user is Json) || Field((Json)user,"id").Length==0)
                        throw new InvalidOperationException("未能验证登录，请检查账号。");
                    link.UserId=Field((Json)user,"id"); link.UserName=Field((Json)user,"name");
                    var csrf=Field(login,"csrf");
                    if (csrf.Length>0) link.Http.DefaultRequestHeaders.Add("X-EG2-CSRF",csrf);
                    await CheckUser(link,cancel);
                }
                else
                {
                    // 空查询检查访客权限，缺少知识库模块也能使用搜索和聊天。
                    var probe=await Request(link,GuestProbe,null,null,cancel,25);
                    if (!probe.ContainsKey("results")) throw new InvalidOperationException("该服务不支持资料检索。");
                }
                cancel.ThrowIfCancellationRequested();
                if (current!=null) throw new InvalidOperationException("已在其他窗口建立连接。");
            }
            catch { EndSession(link); throw; }
            Address=origin.GetLeftPart(UriPartial.Authority);
            current=link;
            Notify();
        }

        static async Task CheckUser(Session link,CancellationToken cancel)
        {
            var data=await Request(link,"/api/auth/me",null,null,cancel,12);
            object value;
            if (!data.TryGetValue("user",out value) || Field(value as Json,"id")!=link.UserId)
                throw new UnauthorizedAccessException();
        }

        void Notify()
        {
            var notify=Changed;
            if (notify!=null) notify();
        }

        static async void EndSession(Session link)
        {
            link.End.Cancel();
            try
            {
                if (link.UserId!=null)
                    using (var stop=new CancellationTokenSource(3500))
                    using (var response=await link.Http.PostAsync("/api/auth/logout",new StringContent("{}",
                        Encoding.UTF8,"application/json"),stop.Token).ConfigureAwait(false)) {}
            }
            catch (Exception) { /* 网络中断时仍立即解除所有卡片与旧会话的关联。 */ }
            finally { link.Http.Dispose(); link.End.Dispose(); }
        }

        internal void Disconnect()
        {
            var link=current;
            if (link==null) return;
            current=null;
            EndSession(link);
            Notify();
        }

        internal void Open(string route)
        {
            if (!Connected || (route!="/search" && route!="/search#chat2" && route!="/search#kb" && route!="/search#search")) return;
            try { Process.Start(new ProcessStartInfo(Address+route) { UseShellExecute=true }); }
            catch (Exception) { View.Notice("未能打开浏览器，请检查系统默认浏览器。"); }
        }

        internal Task<Json> GetAsync(string path,CancellationToken token) { return Query(path,null,null,token); }
        internal Task<Json> PostAsync(string path,object data,CancellationToken token) { return Query(path,data,null,token); }

        internal async Task<byte[]> PhotoAsync(int id,CancellationToken token)
        {
            if (id<=0) throw new ArgumentOutOfRangeException("id");
            var result=await Query("/api/preview/"+id+"/image?w=1024",null,null,token,true);
            return (byte[])result["jpeg"];
        }
        internal Task StreamAsync(string path,object data,Action<Json> onEvent,CancellationToken token)
        { return Query(path,data,onEvent,token); }

        async Task<Json> Query(string path,object data,Action<Json> onEvent,CancellationToken token,bool photo=false)
        {
            var link=current;
            if (link==null) throw new InvalidOperationException("请先连接灵犀。");
            try
            {
                if (link.UserId!=null) await CheckUser(link,token);
                if (current!=link) throw new OperationCanceledException();
                var result=await Request(link,path,data,onEvent,token,photo ? 35 : onEvent==null ? 145 : 240,photo);
                if (current!=link) throw new OperationCanceledException();
                return result;
            }
            catch (UnauthorizedAccessException)
            {
                if (link==current) Disconnect();
                throw new InvalidOperationException("登录已失效，请重新连接。");
            }
        }

        static async Task<Json> Request(Session link,string path,object data,Action<Json> onEvent,
            CancellationToken token,int seconds,bool photo=false)
        {
            Uri actual;
            if ((!path.StartsWith("/api/",StringComparison.Ordinal) && path!="/health") ||
                !Uri.TryCreate(link.Http.BaseAddress,path,out actual) ||
                !actual.GetLeftPart(UriPartial.Authority).Equals(link.Http.BaseAddress.GetLeftPart(UriPartial.Authority),StringComparison.OrdinalIgnoreCase) ||
                (!actual.AbsolutePath.StartsWith("/api/",StringComparison.Ordinal) && actual.AbsolutePath!="/health"))
                throw new InvalidOperationException("未识别的接口。");
            var json = new JavaScriptSerializer { MaxJsonLength=Limit,RecursionLimit=48 };
            using (var cancel=CancellationTokenSource.CreateLinkedTokenSource(token,link.End.Token))
            using (var message=new HttpRequestMessage(data==null ? HttpMethod.Get : HttpMethod.Post,path))
            {
                cancel.CancelAfter(TimeSpan.FromSeconds(seconds));
                if (data!=null) message.Content=new StringContent(json.Serialize(data),Encoding.UTF8,"application/json");
                try
                {
                    var mode=onEvent==null ? HttpCompletionOption.ResponseContentRead : HttpCompletionOption.ResponseHeadersRead;
                    using (var response=await link.Http.SendAsync(message,mode,cancel.Token))
                    {
                        cancel.Token.ThrowIfCancellationRequested();
                        if (response.StatusCode==HttpStatusCode.Unauthorized)
                        {
                            if (path=="/api/auth/login") throw new InvalidOperationException("账号或密码不正确。");
                            if (link.UserId==null && path==GuestProbe) throw new InvalidOperationException("服务要求登录，请填写账号与密码。");
                            throw new UnauthorizedAccessException();
                        }
                        if (response.StatusCode==HttpStatusCode.Forbidden) throw new InvalidOperationException("当前账号无权访问该内容。");
                        if (response.StatusCode==HttpStatusCode.NotFound && path=="/api/kb")
                            throw new InvalidOperationException("此服务缺少知识库接口，请更新灵犀或补齐知识库模块。");
                        if (response.StatusCode==HttpStatusCode.ServiceUnavailable) throw new InvalidOperationException("模型尚未就绪，请稍后再试。");
                        if ((int)response.StatusCode==429) throw new InvalidOperationException("请求过于频繁，请稍后再试。");
                        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("灵犀请求未完成（"+(int)response.StatusCode+"），请检查连接或服务配置。");
                        if (photo)
                        {
                            var type=response.Content.Headers.ContentType;
                            if (type==null || type.MediaType!="image/jpeg")
                                throw new InvalidOperationException("服务没有返回图片预览。");
                            var bytes=await response.Content.ReadAsByteArrayAsync();
                            cancel.Token.ThrowIfCancellationRequested();
                            return new Json { { "jpeg",bytes } };
                        }
                        if (onEvent==null)
                        {
                            var raw=await response.Content.ReadAsStringAsync();
                            cancel.Token.ThrowIfCancellationRequested();
                            var result=json.DeserializeObject(raw) as Json;
                            if (result==null) throw new InvalidOperationException("灵犀返回了无法识别的内容。");
                            return result;
                        }
                        using (var stream=await response.Content.ReadAsStreamAsync())
                        using (cancel.Token.Register(stream.Dispose))
                        using (var reader=new StreamReader(stream,Encoding.UTF8))
                        {
                            int count=0;
                            string line;
                            while ((line=await reader.ReadLineAsync())!=null)
                            {
                                cancel.Token.ThrowIfCancellationRequested();
                                count+=line.Length;
                                if (count>Limit) throw new InvalidOperationException("本次回答太长，请在完整窗口查看。");
                                if (!line.StartsWith("data:",StringComparison.Ordinal)) continue;
                                string part=line.Substring(5).Trim();
                                if (part=="[DONE]") break;
                                if (part.Length==0) continue;
                                var current=json.DeserializeObject(part) as Json;
                                if (current==null) throw new InvalidOperationException("无法解析回答。");
                                onEvent(current);
                            }
                            cancel.Token.ThrowIfCancellationRequested();
                        }
                        return new Json();
                    }
                }
                catch (Exception ex)
                {
                    token.ThrowIfCancellationRequested();
                    if (link.End.IsCancellationRequested) throw new OperationCanceledException();
                    if (cancel.IsCancellationRequested || ex is OperationCanceledException)
                        throw new InvalidOperationException("灵犀响应超时，稍后可重试。");
                    if (ex is UnauthorizedAccessException || ex is InvalidOperationException) throw;
                    if (ex is ArgumentException) throw new InvalidOperationException("服务返回格式不兼容，请检查地址。");
                    if (link.Http.BaseAddress.IsLoopback && path=="/health")
                        throw new InvalidOperationException("本机灵犀没有响应。请先启动服务，尚未安装时可按上方指南部署。");
                    throw new InvalidOperationException("无法连接灵犀，请检查服务地址、网络和证书。");
                }
            }
        }
    }
}

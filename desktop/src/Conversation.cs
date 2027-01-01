using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace LingxiDesk
{
    // 由控制器提供同一登录会话。测试仅替换这里的调用，不接触真实资料。
    internal sealed class ConversationApi
    {
        internal Func<bool> Connected;
        internal Func<string,CancellationToken,Task<Json>> Get;
        internal Func<string,object,CancellationToken,Task<Json>> Post;
        internal Func<string,object,Action<Json>,CancellationToken,Task> Stream;
        internal Action<Window> Connect;
        internal Action<string> Open;
        internal Action<Window,int,string> Preview;
        internal Action<FrameworkElement,string> Share;

        internal static ConversationApi From(DeskController c)
        {
            return new ConversationApi {
                Connected = delegate { return c.Lingxi.Connected; },
                Get = (path,t) => c.Lingxi.GetAsync(path,t),
                Post = (path,data,t) => c.Lingxi.PostAsync(path,data,t),
                Stream = (path,data,read,t) => c.Lingxi.StreamAsync(path,data,read,t),
                Connect = w => c.ConnectLingxi(w), Open = path => c.Lingxi.Open(path),
                Preview = (w,id,name) => c.PreviewLingxi(w,id,name),
                Share = (anchor,text) => c.ShareText(anchor,text,false,true)
            };
        }
    }

    internal sealed class ConversationBook
    {
        internal string Key, Name;
        internal bool Locked;
    }

    internal sealed class ConversationSource
    {
        internal int Id, Number;
        internal string Name, Text;
        internal bool Cited;
    }

    internal sealed class ConversationModel
    {
        internal string Key, Name;
    }

    internal sealed class ConversationSession
    {
        internal readonly bool Knowledge;
        internal readonly ConversationApi Api;
        internal string Draft = "", Question = "", Answer = "", Notice = "";
        internal ConversationBook Book;
        internal ConversationModel Model;
        string Pick { get { return Model==null ? "" : Model.Key; } }
        internal readonly List<ConversationSource> Sources = new List<ConversationSource>();
        internal int Id { get; private set; }
        internal int Generation { get; private set; }
        internal bool Busy { get { return pending != null; } }
        internal Action Redraw;
        CancellationTokenSource pending;

        internal ConversationSession(ConversationApi api, bool knowledge)
        {
            Api = api; Knowledge = knowledge;
        }

        void Draw() { if (Redraw != null) Redraw(); }

        // 切换账号时先让回调失效，再取消请求，防止回调重新填入上个账号的答案。
        internal void Reset()
        {
            Generation++;
            var old = pending;
            pending = null;
            Id = 0; Book = null; Model=null; Draft = Question = Answer = Notice = "";
            Sources.Clear();
            if (old!=null) old.Cancel();
            Draw();
        }

        internal void Stop()
        {
            var old = pending;
            if (old == null) return;
            pending = null;
            old.Cancel();
            Notice = "已停止接收。服务端可能已处理本次请求。";
            Draw();
        }

        internal void Select(ConversationBook book)
        {
            if (Busy || !Knowledge || !Api.Connected()) return;
            if (Book == null || Book.Key != book.Key || Book.Locked!=book.Locked)
            {
                Sources.Clear();
                Question = Answer = "";
            }
            if (book.Locked) Model=null;
            Book = book; Notice = "";
            Draw();
        }

        internal void StartFresh(ConversationModel next)
        {
            if (Busy || !Api.Connected() || (next!=null && Book!=null && Book.Locked)) return;
            // 更换模型时新开对话，不把已有对话的历史带到新模型。
            Generation++;
            Id=0; Question=Answer=Draft=Notice="";
            Model=next;
            Sources.Clear();
            Draw();
        }

        static object Value(Json data,string key)
        {
            object raw;
            return data != null && data.TryGetValue(key,out raw) ? raw : null;
        }
        static string StringOf(Json data,string key) { return Value(data,key) as string ?? ""; }
        static int Number(Json data,string key)
        {
            int n;
            return Int32.TryParse(Convert.ToString(Value(data,key),CultureInfo.InvariantCulture),
                NumberStyles.None,CultureInfo.InvariantCulture,out n) ? n : 0;
        }
        static IEnumerable<Json> Rows(Json data,string key)
        {
            var raw = Value(data,key) as IEnumerable;
            return raw == null ? Enumerable.Empty<Json>() : raw.OfType<Json>();
        }

        static List<ConversationBook> ReadBooks(Json data)
        {
            return Rows(data,"kbs").Where(row=>Object.Equals(Value(row,"allowed"),true) &&
                Number(row,"folder_count")>0 && !String.IsNullOrWhiteSpace(StringOf(row,"slug")))
                .Select(row=>new ConversationBook {
                    Key=StringOf(row,"slug"), Name=StringOf(row,"title"),
                    Locked=Object.Equals(Value(Value(row,"policy") as Json,"offline"),true)
                }).ToList();
        }

        internal static List<ConversationModel> ModelsForPlans(Json data) { return ParseModels(data,false); }
        List<ConversationModel> ReadModels(Json data) { return ParseModels(data,Knowledge); }
        static List<ConversationModel> ParseModels(Json data,bool Knowledge)
        {
            var options=new List<ConversationModel>();
            var local=Value(data,"local") as Json;
            var path=StringOf(local,"current");
            // 只有聊天接口支持显式指定本机模型。知识库问答的本机优先策略由服务控制。
            if (!Knowledge && Object.Equals(Value(local,"available"),true) && !String.IsNullOrWhiteSpace(path))
                options.Add(new ConversationModel { Key="local:"+path, Name="仅限服务端本机模型" });
            foreach (var entry in Rows(data,"models"))
            {
                var id=StringOf(entry,"id");
                var name=StringOf(entry,"label");
                if (StringOf(entry,"kind")!="api" || !Regex.IsMatch(id,@"\Aapi:[0-9]{1,8}\z") || String.IsNullOrWhiteSpace(name)) continue;
                options.Add(new ConversationModel { Key=id,Name="外部 · "+name });
            }
            return options;
        }

        static string ErrorText(Exception ex)
        {
            if (ex is OperationCanceledException || ex is TimeoutException) return "请求超时或已取消，请稍后再试。";
            if (ex is InvalidOperationException && !String.IsNullOrWhiteSpace(ex.Message)) return ex.Message;
            return "暂时无法获取响应，请检查灵犀服务和模型设置。";
        }

        async Task<List<T>> ReadChoices<T>(string path,string status,Func<Json,List<T>> parse)
        {
            if (Busy || !Api.Connected()) return null;
            using (var job=new CancellationTokenSource())
            {
                pending=job;
                Notice=status;
                Draw();
                try
                {
                    var data=await Api.Get(path,job.Token);
                    if (pending!=job) return null;
                    Notice="";
                    return parse(data);
                }
                catch (Exception ex) { if (pending==job) Notice=ErrorText(ex); return null; }
                finally { if (pending==job) { pending=null; Draw(); } }
            }
        }

        internal Task<List<ConversationBook>> Books()
        {
            return ReadChoices("/api/kb","正在读取可用知识库…",delegate(Json data) {
                var choices=ReadBooks(data);
                if (Book!=null && !choices.Any(b=>b.Key==Book.Key && b.Locked==Book.Locked))
                {
                    Book=null; Question=Answer=""; Sources.Clear();
                }
                if (choices.Count==0) Notice="没有已授权且关联了资料目录的知识库。";
                return choices;
            });
        }

        internal Task<List<ConversationModel>> Models()
        {
            return ReadChoices("/api/chat2/models","正在读取可用模型…",ReadModels);
        }

        // 对话页也会过滤模型附带的思考段。流里未闭合的标签暂不显示。
        static readonly Regex Reasoning = new Regex(@"<think[\s\S]*?(?:</think\s*>|\z)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static string VisibleText(string raw)
        {
            string clean=Reasoning.Replace(raw,"");
            int tail=clean.LastIndexOf('<');
            if (tail>=0 && clean.Length-tail<6 && "<think".StartsWith(clean.Substring(tail),StringComparison.OrdinalIgnoreCase))
                clean=clean.Substring(0,tail);
            return clean.Trim();
        }

        async Task AskLibrary(CancellationTokenSource job)
        {
            var available=await Api.Get("/api/kb",job.Token);
            if (pending!=job) return;
            var selected=ReadBooks(available).FirstOrDefault(b=>b.Key==Book.Key);
            if (selected==null || selected.Locked!=Book.Locked)
            {
                Book=null;
                throw new InvalidOperationException(selected==null ? "该知识库暂不可用，请重新选择。" :
                    "该知识库的模型使用策略已改变，请重新选择后再发送。");
            }
            Book=selected;
            if (Book.Locked) Model=null;
            // 服务端用所选库的实际目录覆盖 folder_ids。如果目录刚好被移除，
            // 保留一个不可能存在的目录编号，防止旧服务回退到所有知识库。
            var data=await Api.Post("/api/chat",new { q=Question,kbs=new [] { selected.Key },pick=Pick,
                folder_ids=new [] { -1 },top_k=7,dify=false },job.Token);
            if (pending!=job) return;
            Answer=VisibleText(StringOf(data,"answer"));
            if (Answer.Length==0) throw new InvalidOperationException("没有收到答案，请检查服务中的模型设置。");
            Notice=StringOf(data,"note");
            foreach (var row in Rows(data,"sources").Take(20))
            {
                int id=Number(row,"file_id"), number=Number(row,"n");
                if (id<=0 || number<=0) continue;
                var source=new ConversationSource { Id=id,Number=number,
                    Name=StringOf(row,"name"),Text=StringOf(row,"text"),Cited=Object.Equals(Value(row,"cited"),true) };
                if (source.Name.Length==0) source.Name="资料 "+number;
                Sources.Add(source);
            }
        }

        async Task Talk(CancellationTokenSource job)
        {
            if (Id==0)
            {
                var created=await Api.Post("/api/chat2/conversations",new { title="新对话" },job.Token);
                if (pending!=job) return;
                Id=Number(created,"id");
                if (Id==0) throw new InvalidOperationException("未能建立对话，请检查登录状态。");
            }
            var text=new StringBuilder();
            var repaint=System.Diagnostics.Stopwatch.StartNew();
            bool done=false;
            var path="/api/chat2/conversations/"+Id.ToString(CultureInfo.InvariantCulture)+"/stream";
            await Api.Stream(path,new { text=Question,pick=Pick,kb=false,web=false,dify=false },delegate(Json part) {
                if (pending!=job || done) return;
                if (Value(part,"error")!=null)
                    throw new InvalidOperationException("生成中断，请检查灵犀模型配置。");
                string fragment=StringOf(part,"delta");
                if (fragment.Length>0)
                {
                    if (text.Length+fragment.Length>65536)
                        throw new InvalidOperationException("回复过长，请到完整聊天查看。");
                    text.Append(fragment);
                    if (repaint.ElapsedMilliseconds>=45 || text.Length==fragment.Length)
                    {
                        Answer=VisibleText(text.ToString());
                        Draw(); repaint.Restart();
                    }
                }
                if (Object.Equals(Value(part,"done"),true))
                {
                    done=true; Notice=StringOf(part,"model_note");
                    Answer=VisibleText(text.ToString());
                }
            },job.Token);
            if (pending!=job) return;
            if (!done) throw new InvalidOperationException("连接中断，回复可能不完整。");
            if (Answer.Length==0) throw new InvalidOperationException("未收到有效回复，请检查模型设置。");
        }

        internal async Task Send()
        {
            if (Busy || !Api.Connected() || String.IsNullOrWhiteSpace(Draft)) return;
            if (Knowledge && Book==null) { Notice="请先选择知识库。"; Draw(); return; }
            using (var job=new CancellationTokenSource())
            {
                pending=job;
                Question=Draft.Trim(); Draft=Answer=Notice="";
                Sources.Clear(); Draw();
                try
                {
                    if (Model!=null)
                    {
                        // 外部模型编号是动态序号，撤销共享或重排以后不可沿用旧编号。
                        var choices=await Api.Get("/api/chat2/models",job.Token);
                        if (pending!=job) return;
                        if (!ReadModels(choices).Any(m=>m.Key==Model.Key && m.Name==Model.Name))
                            throw new InvalidOperationException("模型配置已改变，请重新选择模型。");
                    }
                    if (Knowledge) await AskLibrary(job); else await Talk(job);
                }
                catch (Exception ex)
                {
                    if (pending!=job) return;
                    Notice=ErrorText(ex);
                    if (Draft.Length==0) Draft=Question;
                }
                finally { if (pending==job) { pending=null; Draw(); } }
            }
        }
    }

    internal sealed partial class DeskController
    {
        // 对话内容只在当前连接的内存中保留，不序列化到桌面布局或撤销历史。
        readonly Dictionary<string,ConversationSession> conversations = new Dictionary<string,ConversationSession>();
        bool watchingConversations;
        internal ConversationSession ConversationFor(Zone z)
        {
            if (!watchingConversations)
            {
                watchingConversations=true;
                Lingxi.Changed += delegate {
                    foreach (var s in conversations.Values.ToList()) s.Reset();
                };
            }
            ConversationSession model;
            if (!conversations.TryGetValue(z.Key,out model))
                conversations.Add(z.Key,model=new ConversationSession(ConversationApi.From(this),z.Kind=="knowledge"));
            return model;
        }

        internal void CloseConversation(Zone z,ConversationSession session)
        {
            if (Model.Widgets.Any(w=>w.Key==z.Key && !w.Archived)) return;
            ConversationSession current;
            if (conversations.TryGetValue(z.Key,out current) && current==session)
            {
                conversations.Remove(z.Key);
                session.Reset();
            }
        }
    }
}

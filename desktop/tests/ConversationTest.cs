using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace LingxiDesk
{
    internal static class ConversationTest
    {
        static void Check(bool ok,string issue)
        {
            if (!ok) throw new InvalidOperationException("对话组件验证失败，"+issue);
        }

        static Json Body(object data)
        {
            var json=new JavaScriptSerializer();
            return (Json)json.DeserializeObject(json.Serialize(data));
        }

        static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach (var item in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return item;
        }

        static Button Click(FrameworkElement root,string name)
        {
            var button=Find<Button>(root).Single(x=>AutomationProperties.GetName(x)==name);
            Check(button.IsEnabled,"按钮不可用 "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return button;
        }

        static Border Panel(ConversationSession model)
        {
            var wrap=new Border { Background=View.Brush("#EAF4FF"),Child=ConversationCard.ForTest(model) };
            wrap.Measure(new Size(295,222));
            wrap.Arrange(new Rect(0,0,295,222));
            wrap.UpdateLayout();
            return wrap;
        }

        static void Chat(string output)
        {
            bool online=false;
            var sent=new List<string>();
            var paths=new List<string>();
            string opened="";
            int made=0;
            var api=new ConversationApi {
                Connected=delegate { return online; },
                Open=path=>opened=path,
                Post=delegate(string path,object data,CancellationToken token) {
                    Check(path=="/api/chat2/conversations","聊天会话路径");
                    return Task.FromResult(Body(new { id=++made }));
                },
                Stream=delegate(string path,object body,Action<Json> read,CancellationToken token) {
                    paths.Add(path);
                    var request=Body(body);
                    sent.Add((string)request["text"]);
                    Check((bool)request["web"]==false && (bool)request["kb"]==false &&
                          (bool)request["dify"]==false,"聊天不应附加知识库或联网搜索");
                    read(Body(new { delta="<thi" }));
                    read(Body(new { delta="nk>隐藏段</think>先核对" }));
                    read(Body(new { delta="标题和日期。" }));
                    read(Body(new { done=true }));
                    return Task.FromResult(0);
                }
            };
            var chat=new ConversationSession(api,false);
            var panel=Panel(chat);
            Check(made==0 && !Find<TextBox>(panel).Any(),"未连接时不应请求或出现可发消息的编辑框");
            online=true; chat.Reset();
            panel.UpdateLayout();
            var input=Find<TextBox>(panel).Single();
            int submitted=0;
            input.Text="上文下文"; input.Select(2,0);
            ConversationCard.HandleEnter(input,System.Windows.Input.ModifierKeys.Alt,false,delegate { submitted++; });
            Check(input.Text=="上文"+Environment.NewLine+"下文" && submitted==0,"换行位置");
            ConversationCard.HandleEnter(input,System.Windows.Input.ModifierKeys.Shift,false,delegate { submitted++; });
            ConversationCard.HandleEnter(input,System.Windows.Input.ModifierKeys.None,true,delegate { submitted++; });
            Check(submitted==0,"组合键或忙碌时误发送");
            input.Text="校对文件时应该先看哪些内容？";
            ConversationCard.HandleEnter(input,System.Windows.Input.ModifierKeys.None,false,delegate { Click(panel,"发送"); });
            Check(chat.Answer=="先核对标题和日期。" && input.Text=="" && !chat.Busy && sent.Count==1,"分段回复和思考段过滤");
            LayoutTest.Render(panel,295,222,Path.Combine(output,"聊天卡片样例.png"));
            input.Text="下一步呢？"; Click(panel,"发送");
            Check(made==1 && paths.Count==2 && paths.All(p=>p=="/api/chat2/conversations/1/stream"),"同一张卡片不能连续追问");
            var other=new ConversationSession(api,false) { Draft="独立的问题" };
            other.Send().GetAwaiter().GetResult();
            Check(made==2 && other.Id!=chat.Id && paths.Last().Contains("/2/"),"两张聊天卡片串话");
            Click(panel,"打开完整聊天");
            Check(opened=="/search#chat2","完整聊天入口");
            Click(panel,"新对话");
            Check(chat.Id==0 && chat.Answer=="" && other.Id==2,"新对话影响其他卡片");
            var task=new TaskCompletionSource<int>();
            Action<Json> stale=null;
            CancellationToken cancellation=CancellationToken.None;
            api.Stream=delegate(string path,object body,Action<Json> read,CancellationToken token) {
                cancellation=token; stale=read; return task.Task;
            };
            panel.UpdateLayout();
            Find<TextBox>(panel).Single().Text="停止这个请求";
            Click(panel,"发送");
            Check(chat.Busy && !cancellation.IsCancellationRequested,"在途状态");
            Click(panel,"停止");
            Check(!chat.Busy && cancellation.IsCancellationRequested,"未取消请求");
            online=false; chat.Reset();
            stale(Body(new { delta="旧用户的过期内容" }));
            task.SetResult(0);
            Dispatcher.CurrentDispatcher.Invoke(new Action(delegate {}),DispatcherPriority.ApplicationIdle);
            Check(chat.Id==0 && chat.Draft=="" && chat.Answer=="" && chat.Question=="","账号切换后出现旧会话");
        }

        static void Library(string output)
        {
            int queries=0,asks=0,previewed=0;
            bool allowed=true, locked=true;
            var api=new ConversationApi {
                Connected=delegate { return true; },
                Get=delegate(string path,CancellationToken token) {
                    queries++;
                    Check(path=="/api/kb","读取知识库目录");
                    var books=new [] {
                        new { slug="demo",title="设计规范",allowed=allowed,folder_count=1,policy=new { offline=locked } },
                        new { slug="deny",title="隐藏资料",allowed=false,folder_count=1,policy=new { offline=false } },
                        new { slug="empty",title="空库",allowed=true,folder_count=0,policy=new { offline=false } }
                    };
                    return Task.FromResult(Body(new { kbs=books }));
                },
                Post=delegate(string path,object data,CancellationToken token) {
                    asks++;
                    var payload=Body(data);
                    Check(path=="/api/chat" && ((object[])payload["kbs"]).Single().Equals("demo") &&
                        ((object[])payload["folder_ids"]).Single().Equals(-1) &&
                        (string)payload["q"]=="标题字号是多少？" && !(bool)payload["dify"],"提问范围错误");
                    return Task.FromResult(Body(new { answer="一级标题为 20 磅。[1]",sources=new [] {
                        new { file_id=13,n=1,name="版式规范.pdf",text="标题用字要求",cited=true }
                    } }));
                },
                Preview=delegate(Window owner,int id,string name) { previewed=id; }
            };
            var library=new ConversationSession(api,true);
            var panel=Panel(library);
            Check(queries==0 && asks==0,"添加卡片时自动请求资料");
            var button=Click(panel,"选择知识库");
            var choices=button.ContextMenu.Items.OfType<MenuItem>().ToList();
            Check(choices.Count==1 && ((string)choices[0].Header).Contains("设计规范"),"未授权资料库或空库复用");
            choices[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Find<TextBox>(panel).Single().Text="标题字号是多少？";
            Click(panel,"发送");
            Check(queries==2 && asks==1 && library.Book.Locked && library.Sources.Count==1 &&
                library.Answer.Contains("20 磅"),"按授权范围问答与来源");
            Check(!Find<Button>(panel).Single(b=>AutomationProperties.GetName(b)=="选择回答模型").IsEnabled,
                "受限库开放了外部模型选择");
            LayoutTest.Render(panel,295,222,Path.Combine(output,"知识库卡片样例.png"));
            Click(panel,"[1] 版式规范.pdf");
            Check(previewed==13,"资料预览未使用接口返回的文件编号");
            locked=false;
            library.Draft="策略改变的请求";
            library.Send().GetAwaiter().GetResult();
            Check(asks==1 && library.Book==null && library.Draft=="策略改变的请求" &&
                library.Notice.Contains("策略已改变"),"知识库取消受限策略后自动发给了外部模型");
            library.Select(library.Books().GetAwaiter().GetResult().Single());
            allowed=false;
            library.Draft="撤权后不可继续查询";
            library.Send().GetAwaiter().GetResult();
            Check(asks==1 && library.Book==null && library.Sources.Count==0 && library.Answer=="" &&
                library.Draft=="撤权后不可继续查询","取消授权后仍查询或泄露旧内容");
        }

        static void Models()
        {
            int sent=0,created=0;
            string selection="";
            var shared="公共测试模型";
            string copied=null;
            var api=new ConversationApi {
                Share=delegate(FrameworkElement sender,string body) { copied=body; },
                Connected=delegate { return true; },
                Get=delegate(string path,CancellationToken token) {
                    Check(path=="/api/chat2/models","可用模型列表路径");
                    return Task.FromResult(Body(new {
                        local=new { available=true,current="本机模型" },
                        models=new [] { new { kind="api",id="api:3",label=shared },
                                        new { kind="api",id="未知",label="忽略异常" } }
                    }));
                },
                Post=delegate { return Task.FromResult(Body(new { id=++created })); },
                Stream=delegate(string path,object data,Action<Json> read,CancellationToken token) {
                    sent++;
                    selection=(string)Body(data)["pick"];
                    read(Body(new { delta="测试内容" })); read(Body(new { done=true }));
                    return Task.FromResult(0);
                }
            };
            var session=new ConversationSession(api,false);
            var panel=Panel(session);
            session.Draft="旧版消息"; session.Send().GetAwaiter().GetResult();
            Click(panel,"保存回答到便签或待办");
            Check(copied=="测试内容" && sent==1,"组件转存重复发送或未传递回答");
            var entry=Find<TextBox>(panel).Single();
            entry.Text="暂不发送的草稿";
            var options=Click(panel,"选择回答模型").ContextMenu.Items.OfType<MenuItem>().ToList();
            Check(options.Count==4 && options.All(i=>!i.Header.ToString().Contains("忽略异常")),"异常模型未被过滤");
            var change=options.Single(i=>i.Header.ToString().Contains(shared));
            change.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(sent==1 && created==1 && session.Id==0 && session.Answer=="" && session.Question=="" &&
                session.Draft=="" && entry.Text=="" && !entry.CanUndo,"切换模型时保留或转发了旧对话");
            session.Draft="新模型问题"; session.Send().GetAwaiter().GetResult();
            Check(sent==2 && created==2 && selection=="api:3","共享模型选择或隔离不生效");
            shared="另一个模型";
            session.Draft="不可发给重排后的模型"; session.Send().GetAwaiter().GetResult();
            Check(sent==2 && session.Notice.Contains("模型配置已改变"),"使用了失效模型序号");
            session.Reset();
            change.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(session.Model==null && session.Draft=="" && session.Id==0,"切换账号后旧菜单仍然可以设置模型");
        }

        internal static void Run(string output)
        {
            Chat(output);
            Library(output);
            Models();
            Console.WriteLine("通过：聊天分段输出、追问和实例隔离、取消、切换模型和账号、知识库授权筛选、来源预览与撤权。");
        }
    }
}

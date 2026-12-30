using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LingxiDesk
{
    internal sealed class ConversationCard
    {
        readonly Border root = new Border { Margin=new Thickness(12,0,12,12) };
        readonly ConversationSession session;
        readonly ConversationApi api;
        readonly bool library;
        readonly string route;
        Button action, send, copy, modelButton, share;
        TextBlock notice, placeholder, question, response;
        TextBox input;
        ScrollViewer scroll;
        StackPanel sources;
        ContextMenu choices;
        int generation=-1;
        string label;

        internal static FrameworkElement Build(DeskController c,Zone z,bool preview)
        {
            if (preview)
            {
                var box=new Border { Margin=new Thickness(12,0,12,9) };
                var api=ConversationApi.From(c);
                Action show=delegate { box.Child=Guide(api,z.Kind=="knowledge",true); };
                box.Loaded+=delegate { c.Lingxi.Changed+=show; show(); };
                box.Unloaded+=delegate { c.Lingxi.Changed-=show; };
                show();
                return box;
            }
            var model=c.ConversationFor(z);
            var card=new ConversationCard(model);
            card.root.Unloaded+=delegate { c.CloseConversation(z,model); };
            return card.root;
        }

        static FrameworkElement Guide(ConversationApi api,bool library,bool preview)
        {
            bool ready=api.Connected();
            var body=new StackPanel { VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center };
            var row=View.Row(); row.HorizontalAlignment=HorizontalAlignment.Center;
            row.Children.Add(View.Symbol(library ? "\uE82D" : "\uE8BD",19,View.Blue));
            var title=View.Text(ready ? "灵犀已连接" : "连接你的灵犀",15,View.Ink,true);
            title.Margin=new Thickness(8,0,0,0);
            row.Children.Add(title); body.Children.Add(row);
            var hint=View.Text(library ? "选择有权限的知识库，提问并查看来源。" : "发送问题，边读回复边继续对话。",12,View.Muted);
            if (preview && ready) hint.Text=library ? "启用组件后在桌面选择知识库。" : "启用组件后可直接在桌面对话。";
            hint.Margin = new Thickness(0,8,0,14); hint.TextAlignment=TextAlignment.Center; hint.TextWrapping=TextWrapping.Wrap;
            body.Children.Add(hint);
            var button = View.Button(ready ? (library ? "打开知识库" : "打开聊天") : "连接灵犀",
                ready ? "\uE8A7" : "\uE71B",delegate {
                    if (api.Connected()) api.Open(library ? "/search#kb" : "/search#chat2");
                    else api.Connect(Window.GetWindow(body));
                },!ready);
            button.Margin=new Thickness(0); button.HorizontalAlignment=HorizontalAlignment.Center;
            body.Children.Add(button);
            if (!ready)
            {
                var setup=View.Text("尚未安装？在连接窗口查看部署指南",11,View.Muted);
                setup.Margin=new Thickness(0,7,0,0);
                setup.HorizontalAlignment=HorizontalAlignment.Center;
                body.Children.Add(setup);
            }
            return body;
        }

        internal static FrameworkElement ForTest(ConversationSession model)
        {
            return new ConversationCard(model).root;
        }

        ConversationCard(ConversationSession model)
        {
            session=model; api=session.Api;
            library=session.Knowledge;
            route=library ? "/search#kb" : "/search#chat2";
            session.Redraw=Draw;
            root.Loaded+=delegate { session.Redraw=Draw; Draw(); };
            root.Unloaded+=delegate {
                if (choices!=null) choices.IsOpen=false;
                if (session.Redraw!=Draw) return;
                session.Redraw=null;
                session.Stop();
            };
            Draw();
        }

        void Compose()
        {
            var layout = new DockPanel();
            var head = View.Docked(layout,new DockPanel { Height=30 },Dock.Top);
            var open=View.Tool("\uE8A7",library ? "打开完整知识库" : "打开完整聊天",delegate { api.Open(route); });
            View.Docked(head,open,Dock.Right);
            copy=View.Tool("\uE8C8","复制回答",delegate {
                if (String.IsNullOrEmpty(session.Answer)) return;
                try { Clipboard.SetText(session.Answer); notice.Text="回答已复制"; }
                catch (Exception) { notice.Text="暂时无法复制，请重试。"; }
            });
            View.Docked(head,copy,Dock.Right);
            share=View.Tool("\uE72D","保存回答到便签或待办",delegate {
                if (api.Share!=null && api.Connected()) api.Share(share,session.Answer);
            });
            View.Docked(head,share,Dock.Right);
            modelButton=View.Tool("\uE713","选择回答模型",PickModel);
            View.Docked(head,modelButton,Dock.Right);
            action=View.Button("",null,delegate {
                if (library) PickBook();
                else { session.StartFresh(session.Model); input.Focus(); }
            },false,true);
            WidgetPalette.ButtonFace(action,true); action.Margin=new Thickness(0,0,5,0);
            action.Padding=new Thickness(7,3,7,3); action.MinHeight=26;
            head.Children.Add(action);
            notice=View.Docked(layout,View.Text("",11,View.Muted),Dock.Bottom);
            notice.Margin=new Thickness(2,5,2,0);
            var entry=View.Docked(layout,new DockPanel { Margin=new Thickness(0,6,0,0) },Dock.Bottom);
            send=View.Button("发送",null,Submit,true);
            send.Padding=new Thickness(10,5,10,5); send.Margin=new Thickness(6,0,0,0);
            send.Height=35; send.VerticalAlignment=VerticalAlignment.Bottom;
            View.Docked(entry,send,Dock.Right);
            var canvas=new Grid();
            input=new TextBox { Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(0),
                MaxLength=8000,MinHeight=23,MaxHeight=63,VerticalContentAlignment=VerticalAlignment.Center,
                AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,FontFamily=View.Font,FontSize=13,
                Foreground=View.Brush(View.Ink),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                AllowDrop=false,ToolTip="回车发送 · Alt + 回车换行" };
            WidgetPalette.Edit(input);
            AutomationProperties.SetName(input,library ? "知识库问题" : "聊天消息");
            placeholder=View.Text(library ? "输入知识库问题…" : "输入消息…",13,View.Muted);
            placeholder.IsHitTestVisible=false;
            input.TextChanged+=delegate {
                session.Draft=input.Text;
                placeholder.Visibility=input.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
                send.IsEnabled=session.Busy || !String.IsNullOrWhiteSpace(session.Draft);
            };
            var box=input;
            bool composing=false;
            TextCompositionManager.AddPreviewTextInputStartHandler(box,delegate { composing=true; });
            box.AddHandler(TextCompositionManager.PreviewTextInputEvent,new TextCompositionEventHandler(delegate { composing=false; }),true);
            box.LostKeyboardFocus+=delegate { composing=false; };
            box.AddHandler(Keyboard.PreviewKeyDownEvent,new KeyEventHandler(delegate(object sender,KeyEventArgs e) {
                if (composing || e.Key==Key.ImeProcessed) return;
                var key=e.Key==Key.System ? e.SystemKey : e.Key;
                if (key!=Key.Enter) return;
                e.Handled=true;
                if (!e.IsRepeat) HandleEnter(box,Keyboard.Modifiers,session.Busy,Submit);
            }),true);
            canvas.Children.Add(input); canvas.Children.Add(placeholder);
            var editor=new Border { CornerRadius=new CornerRadius(8),
                BorderThickness=new Thickness(1),Padding=new Thickness(8,5,6,5),Child=canvas };
            WidgetPalette.Inset(editor);
            entry.Children.Add(editor);
            var content=new StackPanel();
            question=View.Text("",12,View.Blue,true);
            question.Margin=new Thickness(0,0,0,5); content.Children.Add(question);
            response=View.Text("",13); response.TextWrapping=TextWrapping.Wrap; response.LineHeight=20;
            content.Children.Add(response);
            sources=new StackPanel();
            content.Children.Add(sources);
            scroll=new ScrollViewer { Content=content,Margin=new Thickness(2,6,0,0),
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            layout.Children.Add(scroll);
            root.Child=layout;
            label=null;
        }

        internal static void HandleEnter(TextBox editor,ModifierKeys modifiers,bool busy,Action sendMessage)
        {
            if (modifiers==ModifierKeys.Alt)
            {
                int start=editor.SelectionStart;
                var newline=Environment.NewLine;
                if (editor.MaxLength>0 && editor.Text.Length-editor.SelectionLength+newline.Length>editor.MaxLength) return;
                editor.SelectedText=newline;
                editor.Select(start+newline.Length,0);
                int line=editor.GetLineIndexFromCharacterIndex(editor.CaretIndex);
                if (line>=0) editor.ScrollToLine(line);
            }
            else if (modifiers==ModifierKeys.None && !busy && !String.IsNullOrWhiteSpace(editor.Text)) sendMessage();
        }

        async void Submit()
        {
            if (session.Redraw!=Draw) return;
            if (send.IsKeyboardFocusWithin && input.IsVisible) input.Focus();
            if (session.Busy) { session.Stop(); return; }
            if (library && session.Book==null) { PickBook(); return; }
            await session.Send();
        }

        async void PickBook()
        {
            if (session.Redraw!=Draw) return;
            int version=generation;
            var options=await session.Books();
            if (options==null || options.Count==0 || version!=session.Generation || session.Redraw!=Draw) return;
            choices=new ContextMenu();
            foreach (var choice in options)
            {
                var book=choice;
                View.Menu(choices,Title(book),delegate {
                    if (version!=session.Generation || session.Redraw!=Draw) return;
                    session.Select(book); input.Focus();
                },session.Book!=null && book.Key==session.Book.Key);
            }
            ShowChoices(action,choices);
        }

        async void PickModel()
        {
            if (session.Redraw!=Draw || (session.Book!=null && session.Book.Locked)) return;
            int version=generation;
            var options=await session.Models();
            if (options==null || version!=session.Generation || session.Redraw!=Draw) return;
            choices=new ContextMenu();
            View.Menu(choices,"切换模型将清空卡片，开启新对话",null).IsEnabled=false;
            View.Menu(choices,"跟随灵犀配置",delegate {
                if (version==session.Generation && session.Redraw==Draw && session.Model!=null)
                    session.StartFresh(null);
            },session.Model==null);
            foreach (var choice in options)
            {
                var model=choice;
                bool current=session.Model!=null && session.Model.Key==model.Key && session.Model.Name==model.Name;
                View.Menu(choices,model.Name,delegate {
                    if (version!=session.Generation || session.Redraw!=Draw || current) return;
                    session.StartFresh(model); input.Focus();
                },current);
            }
            if (options.Count==0) View.Menu(choices,"暂无可另选的模型",null).IsEnabled=false;
            ShowChoices(modelButton,choices);
        }

        void ShowChoices(Button button,ContextMenu menu)
        {
            // 菜单关闭后不留缓存，避免右键重新打开上次查询得到的授权列表。
            button.ContextMenu=menu;
            menu.Closed+=delegate {
                if (button.ContextMenu==menu) button.ContextMenu=null;
                if (choices==menu) choices=null;
            };
            if (button.IsVisible) View.Popup(button,menu);
        }

        static string Title(ConversationBook book)
        {
            return (book.Locked ? "受限 · " : "")+(String.IsNullOrEmpty(book.Name) ? book.Key : book.Name);
        }

        void Draw()
        {
            if (generation!=session.Generation)
            {
                if (choices!=null) { choices.IsOpen=false; choices=null; }
                // 重新创建输入框，避免用户切换账号后可通过撤销键取回旧草稿。
                if (input!=null)
                {
                    input.IsUndoEnabled=false; input.Clear();
                    question.Text=response.Text=""; question.ToolTip=null;
                    notice.Text=""; notice.ToolTip=modelButton.ToolTip=action.ToolTip=null;
                    action.Content=null; AutomationProperties.SetName(action,"");
                    sources.Children.Clear(); modelButton.ContextMenu=action.ContextMenu=null;
                }
                generation=session.Generation;
                if (!api.Connected()) { root.Child=Guide(api,library,false); return; }
                Compose();
            }
            if (!api.Connected()) return;
            var book=session.Book;
            string title=library ? (book==null ? "选择知识库" : Title(book)) : "新对话";
            if (label!=title)
            {
                action.Content=View.Text(library ? title + "  ▾" : "＋  新对话",12,View.Blue,true);
                action.ToolTip=title; label=title;
                AutomationProperties.SetName(action,title);
            }
            action.IsEnabled=!session.Busy;
            modelButton.IsEnabled=!session.Busy && (book==null || !book.Locked);
            modelButton.ToolTip=book!=null && book.Locked ? "受限知识库由灵犀选择许可模型" :
                session.Model==null ? "选择回答模型" : session.Model.Name;
            WidgetPalette.Choose(modelButton,session.Model!=null);
            bool busy=session.Busy;
            string verb=busy ? "停止" : library && book==null ? "选库" : "发送";
            send.Content=View.Text(verb,13,"#FFFFFF",true);
            AutomationProperties.SetName(send,verb);
            send.Background=View.Brush(busy ? "#AD493D" : View.Blue);
            if (session.Draft!=input.Text) { input.Text=session.Draft; input.CaretIndex=input.Text.Length; }
            send.IsEnabled=busy || !String.IsNullOrWhiteSpace(session.Draft);
            copy.IsEnabled=session.Answer.Length>0;
            share.IsEnabled=copy.IsEnabled && !busy && api.Share!=null;
            notice.Text=session.Notice.Length>0 ? session.Notice :
                session.Model!=null ? session.Model.Name + (library ? "" : " · 会话保存在灵犀") :
                library ? (book!=null && book.Locked ? "受限知识库 · 按库内策略选择模型" : "所选资料可能由灵犀配置的外部模型处理") :
                "会话保存在灵犀，可能使用已配置的外部模型";
            notice.ToolTip=notice.Text;
            if (session.Notice.Length==0 && !busy && input.Text.Length==0) notice.Text="回车发送 · Alt + 回车换行";
            question.Text=session.Question;
            question.ToolTip=session.Question;
            question.Visibility=session.Question.Length==0 ? Visibility.Collapsed : Visibility.Visible;
            bool answered=session.Answer.Length>0;
            WidgetPalette.Ink(response,answered ? View.Ink : View.Muted);
            response.Text=answered ? session.Answer : busy ?
                (library ? "正在读取知识库…" : "正在生成回复…") :
                session.Question.Length>0 && session.Notice.Length>0 ? session.Notice :
                library ? book==null ? "先选择有权限的知识库，再提问。回答下方可以查看资料来源。" :
                    "提问只会查找当前选择的知识库。" : "在下方输入问题，按回车发送。可在同一对话中追问。";
            sources.Children.Clear();
            if (session.Sources.Count>0)
            {
                var heading=View.Text("资料来源",12,View.Muted,true); heading.Margin=new Thickness(0,9,0,2);
                sources.Children.Add(heading);
                foreach (var row in session.Sources.OrderByDescending(r=>r.Cited))
                {
                    var reference=row;
                    string caption="["+row.Number+"] "+row.Name;
                    int version=generation;
                    var source=View.Button(caption,null,delegate {
                        if (version==session.Generation && api.Connected() && session.Sources.Contains(reference))
                            api.Preview(Window.GetWindow(root),reference.Id,reference.Name);
                    },false,true);
                    source.Content=View.Text(caption,12,View.Blue,row.Cited);
                    source.MinHeight=24; source.Padding=new Thickness(6,3,6,3);
                    WidgetPalette.ButtonFace(source,true); source.Margin=new Thickness(0,2,0,0);
                    source.ToolTip=row.Text; sources.Children.Add(source);
                }
            }
            if (busy && !library) scroll.ScrollToEnd();
            else if (library) scroll.ScrollToTop();
        }
    }
}

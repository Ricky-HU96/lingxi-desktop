using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Automation;
using Json = System.Collections.Generic.Dictionary<string,object>;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        internal event Action ItemsChanged;
    }

    // 桌面按键即时匹配。资料检索只在明确切换范围并提交时发送本次关键词。
    internal sealed class SearchCard
    {
        readonly DeskController desk;
        readonly DockPanel root=new DockPanel { Margin=new Thickness(13,0,13,12) };
        readonly TextBox input=new TextBox { Padding=new Thickness(7,6,7,6),FontSize=14,MaxLength=180,
            VerticalContentAlignment=VerticalAlignment.Center,BorderBrush=View.Brush("#ABBDCF") };
        readonly TextBlock status=View.Text("",12,View.Muted);
        readonly StackPanel results=new StackPanel();
        readonly Button local,library,go,computer;
        readonly Popup flyout;
        bool whole=true;
        int generation;
        readonly ScrollViewer list;
        bool online;
        CancellationTokenSource pending;

        internal static FrameworkElement Build(DeskController c,Zone z,bool preview)
        {
            return new SearchCard(c).root;
        }

        internal static FrameworkElement Compact(DeskController desk)
        {
            var search=new SearchCard(desk,true);
            var line=new Grid { Tag=search };
            line.Children.Add(search.input);
            var prompt=View.Text("搜索这台电脑",13,View.Muted);
            prompt.IsHitTestVisible=false;
            prompt.Margin=new Thickness(9,0,4,0);
            line.Children.Add(prompt);
            Action label=delegate {
                prompt.Visibility=search.input.Text.Length==0 && !search.input.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
                prompt.Text=search.whole ? "搜索这台电脑" : search.online ? "搜索灵犀资料" : "搜索桌面";
            };
            search.input.TextChanged+=delegate { label(); };
            search.input.IsKeyboardFocusedChanged+=delegate { label(); };
            return line;
        }

        internal SearchCard(DeskController c,bool compact=false)
        {
            desk=c;
            var tabs=View.Row();
            computer=View.Button("全电脑",null,delegate { Scope(false,true); },false,true);
            local=View.Button("桌面",null,delegate { Scope(false,false); },false,true);
            library=View.Button("灵犀资料",null,delegate { Scope(true,false); },false,true);
            foreach (var b in new [] { computer,local,library })
            {
                b.MinHeight=27; b.Margin=new Thickness(0); b.Padding=new Thickness(8,3,8,3);
                tabs.Children.Add(b);
            }
            View.Docked(root,tabs,Dock.Top);
            var line=View.Docked(root,new DockPanel { Margin=new Thickness(0,8,0,0) },Dock.Top);
            go=View.Button("搜索","\uE721",Submit,true);
            go.Margin=new Thickness(7,0,0,0); go.Padding=new Thickness(9,5,9,5);
            View.Docked(line,go,Dock.Right);
            WidgetPalette.Edit(input);
            AutomationProperties.SetName(input,"搜索关键词");
            input.TextChanged+=delegate { Cancel(); Reset(); if (input.Text.Length>0) ShowResults(); };
            input.KeyDown+=delegate(object s,KeyEventArgs e) {
                if (e.Key==Key.Enter) { e.Handled=true; Submit(); }
                if (e.Key==Key.Escape) { e.Handled=true; Cancel(); input.Clear(); Reset(); HideResults(); }
                if (e.Key==Key.Down && results.Children.Count!=0 && results.Children[0] is Button) { e.Handled=true; ((Button)results.Children[0]).Focus(); }
            };
            if (!compact) line.Children.Add(input);
            else
            {
                root.Children.Remove(line);
                input.Height=31; input.Padding=new Thickness(6,2,6,2);
                input.ToolTip="输入文件名、路径或 *.pdf，按 Esc 清空";
                input.Cursor=Cursors.IBeam;
                root.Margin=new Thickness(10);
                var panel=new Border { Background=Brushes.White,Child=root,Width=368,MaxHeight=360,
                    BorderBrush=View.Brush("#BDCEDE"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10) };
                WidgetPalette.LightPopup(panel);
                GlassScroll.Apply(panel,false,false,false);
                flyout=new Popup { PlacementTarget=input,Placement=PlacementMode.Bottom,AllowsTransparency=true,
                    VerticalOffset=6,Child=panel,StaysOpen=false };
                input.GotKeyboardFocus+=delegate { ShowResults(); };
                input.PreviewMouseLeftButtonDown+=delegate { ShowResults(); };
                input.IsVisibleChanged+=delegate { if (!input.IsVisible) HideResults(); };
                root.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                    if (e.Key==Key.Escape) { input.Focus(); HideResults(); e.Handled=true; }
                };
            }
            View.Docked(root,status,Dock.Top).Margin=new Thickness(1,7,0,3);
            list=new ScrollViewer { Content=results,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
            root.Children.Add(list);
            FrameworkElement owner=compact ? (FrameworkElement)input : root;
            owner.Loaded+=delegate { c.Lingxi.Changed+=SessionChanged; c.ItemsChanged+=LocalChanged; Reset(); };
            owner.Unloaded+=delegate { c.Lingxi.Changed-=SessionChanged; c.ItemsChanged-=LocalChanged; Cancel(); HideResults(); };
            WidgetPalette.Choose(computer,true); WidgetPalette.Choose(local,false); WidgetPalette.Choose(library,false);
            Reset();
        }

        void ShowResults()
        {
            if (flyout!=null && input.IsVisible && (input.IsKeyboardFocused || input.IsMouseOver))
                flyout.IsOpen=true;
        }
        void HideResults() { if (flyout!=null) flyout.IsOpen=false; }

        internal FrameworkElement Content { get { return root; } }
        void LocalChanged() { if (!online && !whole) Reset(); }
        void SessionChanged()
        {
            if (online) { Cancel(); ClearHistory(); Reset(); }
        }
        void ClearHistory()
        {
            // 不允许在另一账号或另一检索范围中撤销清空，找回上一次的关键词。
            input.IsUndoEnabled=false;
            input.Clear();
            input.IsUndoEnabled=true;
        }
        void Cancel()
        {
            generation++;
            var request=pending;
            pending=null;
            if (request!=null) request.Cancel();
        }
        void Scope(bool remote,bool all)
        {
            if (online!=remote || whole!=all) { Cancel(); online=remote; whole=all; ClearHistory(); }
            else if (pending!=null) { input.Focus(); return; }
            WidgetPalette.Choose(computer,whole);
            WidgetPalette.Choose(local,!online && !whole);
            WidgetPalette.Choose(library,online);
            Reset();
            input.Focus();
        }
        void Reset()
        {
            results.Children.Clear(); list.ScrollToTop();
            string q=input.Text.Trim();
            go.IsEnabled=q.Length>0;
            if (online)
            {
                if (!desk.Lingxi.Connected)
                {
                    status.Text="未连接灵犀。尚未安装可查看部署指南。";
                    results.Children.Add(View.Button("连接灵犀","\uE71B",delegate { desk.ConnectLingxi(Window.GetWindow(root)); }));
                    go.IsEnabled=false;
                }
                else status.Text="按回车查询资料，点击结果预览正文。";
                return;
            }
            if (whole)
            {
                if (q.Length==0) { status.Text="搜文件名、文件夹或路径，支持 *.pdf。"; return; }
                Lookup(q,0,true);
                return;
            }
            if (q.Length==0) { status.Text="按名称查找桌面项目，点击结果打开。"; return; }
            var found=Find(desk.Items.Values,q);
            status.Text=found.Count==0 ? "没有匹配的桌面项目。" :
                "找到 "+found.Count+" 项"+(found.Count>40 ? "，显示前 40 项" : "");
            foreach (var hit in found.Take(40))
            {
                var item=hit;
                var zone=desk.Model.Find(desk.Model.For(item.Id));
                Result(item.Name,zone==null ? item.Category : zone.Title,item.Icon,delegate {
                    DeskItem present;
                    if (desk.Items.TryGetValue(item.Id,out present)) desk.RunItem(present,DeskItems.Open);
                });
            }
        }

        void Lookup(string q,int offset,bool delay)
        {
            Cancel();
            int ticket=generation;
            // 输入来自离屏预览时，也要在界面调度器内创建异步查询。
            input.Dispatcher.BeginInvoke(new Action(delegate {
                if (ticket==generation && whole && !desk.Closed && input.Text.Trim()==q) LookupPage(q,offset,delay);
            }));
        }

        async void LookupPage(string q,int offset,bool delay)
        {
            Cancel();
            using (var job=new CancellationTokenSource())
            {
                pending=job;
                results.Children.Clear();
                list.ScrollToTop();
                status.Text="正在搜索本机…";
                try
                {
                    if (delay) await Task.Delay(170,job.Token);
                    var page=desk.TestFolder==null ? await EverythingQuery.Search(q,offset,job.Token) : null;
                    job.Token.ThrowIfCancellationRequested();
                    if (desk.Closed || pending!=job) return;
                    bool localIndex=page==null;
                    var index=localIndex ? desk.Names : null;
                    do
                    {
                        if (localIndex) page=await Task.Run(()=>index.Find(q,offset,job.Token),job.Token);
                        job.Token.ThrowIfCancellationRequested();
                        if (pending!=job) return;
                        results.Children.Clear();
                        string provider=page.External ? "Everything" : page.Building ? "索引中" : "本机";
                        status.Text=provider+" · "+page.Total+" 项"+(page.Total>NamePage.Limit ?
                            " · 第 "+(1+offset/NamePage.Limit)+" 页" : page.Total>0 ? " · 右键定位" : "");
                        foreach (var hit in page.Items)
                        {
                            var item=hit;
                            Action open=delegate { HideResults(); desk.RunItem(item,DeskItems.Open); };
                            var b=Result(item.Name,item.Path,null,open,item.IsDirectory);
                            b.ToolTip=item.Path;
                            var menu=new ContextMenu();
                            View.Menu(menu,"打开",open);
                            View.Menu(menu,"打开所在位置",delegate { HideResults(); desk.RunItem(item,DeskItems.Reveal); });
                            View.Menu(menu,"复制完整路径",delegate {
                                try { Clipboard.SetText(item.Path); } catch (Exception) { status.Text="剪贴板忙，请重试。"; }
                            });
                            View.Menu(menu,"属性",delegate { desk.RunItem(item,DeskItems.Properties); });
                            b.ContextMenu=menu;
                        }
                        if (offset>0 || offset+NamePage.Limit<page.Total)
                        {
                            var nav=View.Row();
                            if (offset>0) nav.Children.Add(View.Button("上一页",null,delegate { Lookup(q,offset-NamePage.Limit,false); }));
                            if (offset+NamePage.Limit<page.Total) nav.Children.Add(View.Button("下一页",null,delegate { Lookup(q,offset+NamePage.Limit,false); }));
                            results.Children.Add(nav);
                        }
                        if (!page.Building) break;
                        await Task.Delay(1000,job.Token);
                    } while (pending==job);
                }
                catch (OperationCanceledException) { }
                catch (Exception) { if (pending==job) status.Text="未能完成本机查询，请重试。"; }
                finally { if (pending==job) pending=null; }
            }
        }

        internal static List<DeskItem> Find(IEnumerable<DeskItem> items,string text)
        {
            return items.Where(x=>x.Name.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0)
                .OrderBy(x=>String.Equals(x.Name,text,StringComparison.OrdinalIgnoreCase) ? 0 :
                    x.Name.StartsWith(text,StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                .ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        Button Result(string name,string detail,ImageSource icon,Action open,bool folder=false)
        {
            var button=View.Button(name,null,open,false,true);
            button.Margin=new Thickness(0,0,0,2);
            button.Padding=new Thickness(4,3,4,3);
            button.ToolTip=name;
            var row=new DockPanel();
            if (icon!=null)
                View.Docked(row,new Image { Width=25,Height=25,Source=icon,Margin=new Thickness(0,0,9,0) });
            else View.Docked(row,View.Symbol(folder ? "\uE8B7" : "\uE8A5",19,View.Blue)).Margin=new Thickness(3,0,10,0);
            var data=new StackPanel();
            data.Children.Add(View.Text(name,13,View.Ink,true));
            data.Children.Add(View.Text(detail,11,View.Muted));
            row.Children.Add(data); button.Content=row;
            button.SizeChanged+=delegate { row.Width=Math.Max(1,button.ActualWidth-12); };
            results.Children.Add(button);
            return button;
        }

        async void Submit()
        {
            ShowResults();
            if (pending!=null && !whole) { Cancel(); Reset(); return; }
            string q=input.Text.Trim();
            if (q.Length==0) return;
            if (!online)
            {
                if (results.Children.Count!=0 && results.Children[0] is Button) ((Button)results.Children[0]).Focus();
                else if (whole) Lookup(q,0,false);
                return;
            }
            if (!desk.Lingxi.Connected) { desk.ConnectLingxi(Window.GetWindow(root)); return; }
            using (var job=new CancellationTokenSource())
            {
                pending=job;
                results.Children.Clear();
                var cancel=View.Button("取消搜索",null,delegate { Cancel(); Reset(); });
                results.Children.Add(cancel);
                status.Text="正在查询灵犀资料…";
                try
                {
                    var health=await desk.Lingxi.GetAsync("/health",job.Token);
                    if (pending!=job) return;
                    if (LingxiClient.Field(health,"model_ready")=="False")
                        throw new InvalidOperationException("检索模型正在加载，请稍后再试。");
                    var data=await desk.Lingxi.GetAsync("/api/search?q="+Uri.EscapeDataString(q)+"&top_k=8",job.Token);
                    if (pending!=job) return;
                    results.Children.Clear();
                    object value;
                    if (!data.TryGetValue("results",out value) || !(value is object[])) throw new InvalidOperationException("返回的资料列表无法读取。");
                    foreach (var row in ((object[])value).OfType<Json>().Take(8))
                    {
                        int number;
                        if (!Int32.TryParse(LingxiClient.Field(row,"id"),out number) || number<=0) continue;
                        int id=number;
                        string name=LingxiClient.Field(row,"name");
                        string text=LingxiClient.Field(row,"snippet").Replace("\r"," ").Replace("\n"," ");
                        Result(name,text.Length==0 ? "查看正文" : text,null,delegate {
                            desk.PreviewLingxi(Window.GetWindow(root),id,name);
                        });
                    }
                    status.Text=results.Children.Count==0 ? "没有找到相关资料。" :
                        "显示 "+results.Children.Count+" 条结果，点击预览正文。";
                }
                catch (Exception ex)
                {
                    if (pending==job) status.Text=ex is InvalidOperationException ? ex.Message : "无法读取资料，请稍后重试。";
                }
                finally
                {
                    if (pending==job) { pending=null; results.Children.Remove(cancel); }
                }
            }
        }
    }
}

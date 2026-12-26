using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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
        readonly Button local,library,go;
        readonly ScrollViewer list;
        bool online;
        CancellationTokenSource pending;

        internal static FrameworkElement Build(DeskController c,Zone z,bool preview)
        {
            return new SearchCard(c).root;
        }

        internal SearchCard(DeskController c)
        {
            desk=c;
            var tabs=View.Row();
            local=View.Button("桌面",null,delegate { Scope(false); },false,true);
            library=View.Button("灵犀资料",null,delegate { Scope(true); },false,true);
            foreach (var b in new [] { local,library })
            {
                b.MinHeight=27; b.Padding=new Thickness(10,3,10,3);
                tabs.Children.Add(b);
            }
            View.Docked(root,tabs,Dock.Top);
            var line=View.Docked(root,new DockPanel { Margin=new Thickness(0,8,0,0) },Dock.Top);
            go=View.Button("搜索","\uE721",Submit,true);
            go.Margin=new Thickness(7,0,0,0); go.Padding=new Thickness(9,5,9,5);
            View.Docked(line,go,Dock.Right);
            AutomationProperties.SetName(input,"搜索关键词");
            input.TextChanged+=delegate { Cancel(); Reset(); };
            input.KeyDown+=delegate(object s,KeyEventArgs e) {
                if (e.Key==Key.Enter) { e.Handled=true; Submit(); }
                if (e.Key==Key.Escape) { e.Handled=true; Cancel(); input.Clear(); Reset(); }
            };
            line.Children.Add(input);
            View.Docked(root,status,Dock.Top).Margin=new Thickness(1,7,0,3);
            list=new ScrollViewer { Content=results,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
            root.Children.Add(list);
            root.Loaded+=delegate { c.Lingxi.Changed+=SessionChanged; c.ItemsChanged+=LocalChanged; Reset(); };
            root.Unloaded+=delegate { c.Lingxi.Changed-=SessionChanged; c.ItemsChanged-=LocalChanged; Cancel(); };
            Scope(false);
        }

        internal FrameworkElement Content { get { return root; } }
        void LocalChanged() { if (!online) Reset(); }
        void SessionChanged()
        {
            Cancel();
            if (online) { ClearHistory(); Reset(); }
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
            var request=pending;
            pending=null;
            if (request!=null) request.Cancel();
        }
        void Scope(bool remote)
        {
            if (online!=remote) { Cancel(); online=remote; ClearHistory(); }
            else if (pending!=null) { input.Focus(); return; }
            local.Background=online ? Brushes.Transparent : View.Brush("#CFE6FD");
            library.Background=online ? View.Brush("#CFE6FD") : Brushes.Transparent;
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
                    status.Text="请先连接已有的灵犀服务。";
                    results.Children.Add(View.Button("连接灵犀","\uE71B",delegate { desk.ConnectLingxi(Window.GetWindow(root)); }));
                    go.IsEnabled=false;
                }
                else status.Text="按回车查询资料，点击结果预览正文。";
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

        internal static List<DeskItem> Find(IEnumerable<DeskItem> items,string text)
        {
            return items.Where(x=>x.Name.IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0)
                .OrderBy(x=>String.Equals(x.Name,text,StringComparison.OrdinalIgnoreCase) ? 0 :
                    x.Name.StartsWith(text,StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                .ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        void Result(string name,string detail,ImageSource icon,Action open)
        {
            var button=View.Button(name,null,open,false,true);
            button.Margin=new Thickness(0,0,0,2);
            button.Padding=new Thickness(4,3,4,3);
            button.ToolTip=name;
            var row=new DockPanel();
            if (icon!=null)
                View.Docked(row,new Image { Width=25,Height=25,Source=icon,Margin=new Thickness(0,0,9,0) });
            else View.Docked(row,View.Symbol("\uE8A5",19,View.Blue)).Margin=new Thickness(3,0,10,0);
            var data=new StackPanel();
            data.Children.Add(View.Text(name,13,View.Ink,true));
            data.Children.Add(View.Text(detail,11,View.Muted));
            row.Children.Add(data); button.Content=row;
            button.SizeChanged+=delegate { row.Width=Math.Max(1,button.ActualWidth-12); };
            results.Children.Add(button);
        }

        async void Submit()
        {
            if (pending!=null) { Cancel(); Reset(); return; }
            string q=input.Text.Trim();
            if (q.Length==0) return;
            if (!online)
            {
                if (results.Children.Count!=0) ((Button)results.Children[0]).Focus();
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

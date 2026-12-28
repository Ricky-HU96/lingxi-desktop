using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Json=System.Collections.Generic.Dictionary<string,object>;

namespace LingxiDesk
{
    // 只使用桌面现有会话。组件不保存查询、人员、文件路径或图片，也不发起建库操作。
    internal sealed class LibraryCard
    {
        readonly DeskController desk;
        readonly bool photos,preview;
        readonly DockPanel root=new DockPanel { Margin=new Thickness(13,1,13,13) };
        readonly TextBlock status=View.Text("",12,View.Muted);
        readonly StackPanel body=new StackPanel();
        readonly DockPanel controls=new DockPanel();
        readonly ScrollViewer scroll=new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(45) };
        readonly TextBox query=new TextBox { MaxLength=160,FontSize=14,Padding=new Thickness(7,4,7,4),
            VerticalContentAlignment=VerticalAlignment.Center,AllowDrop=false };
        readonly List<Json> hits=new List<Json>();
        CancellationTokenSource pending;
        bool watch;
        int person;
        string personName="";

        internal static FrameworkElement Build(DeskController c,Zone z,bool preview)
        {
            return new LibraryCard(c,z.Kind=="photos",preview).root;
        }

        LibraryCard(DeskController controller,bool pictures,bool sample)
        {
            desk=controller; photos=pictures; preview=sample;
            View.Docked(root,controls,Dock.Top);
            status.Margin=new Thickness(0,8,0,8);
            status.TextWrapping=TextWrapping.Wrap;
            View.Docked(root,status,Dock.Top);
            root.Children.Add(scroll); scroll.Content=body;
            WidgetPalette.Edit(query);
            query.KeyDown+=delegate(object s,KeyEventArgs e) {
                if (e.Key==Key.Enter && pending==null) { e.Handled=true; Search(); }
            };
            timer.Tick+=delegate { if (pending==null && root.IsVisible && watch) Refresh(); };
            root.Loaded+=delegate { desk.Lingxi.Changed+=Reset; Reset(); };
            root.Unloaded+=delegate { desk.Lingxi.Changed-=Reset; Stop(); Clear(); };
            root.IsVisibleChanged+=delegate {
                if (!root.IsVisible) { Stop(); Clear(); }
                else Reset();
            };
            Reset();
        }

        void Clear()
        {
            hits.Clear(); person=0; personName="";
            query.IsUndoEnabled=false; query.Clear(); query.IsUndoEnabled=true;
            controls.Children.Clear(); body.Children.Clear(); status.Text="";
        }
        void Stop()
        {
            timer.Stop(); watch=false;
            var active=pending; pending=null;
            if (active!=null) active.Cancel();
        }
        void Wipe()
        {
            body.Children.Clear(); scroll.ScrollToTop();
        }
        void Reset()
        {
            Stop(); Clear(); Wipe();
            if (preview)
            {
                body.Children.Add(View.Symbol(photos ? "\uEB9F" : "\uE9D9",28,View.Blue));
                status.Text=photos ? "按关键词或指定人物查找图片" : "查看主库与已授权分库的建库进度";
                Note(photos ? "启用组件后主动搜索，点击文件名才加载图片。" : "只读查看任务。可手动刷新，或每 45 秒更新一次。");
                Note(desk.Lingxi.Connected ? "已连接灵犀，请在桌面卡片中使用。" : "需连接灵犀，可在组件中心设置。");
            }
            else if (!desk.Lingxi.Connected)
            {
                status.Text="需连接灵犀。尚未安装时可查看部署指南。";
                body.Children.Add(View.Button("连接灵犀","\uE71B",delegate { desk.ConnectLingxi(Window.GetWindow(root)); },true));
            }
            else if (photos) { SearchBar(); status.Text="输入关键词，或选择一个人物直接查找。"; }
            else
            {
                ProgressBar();
                status.Text="点击刷新查看任务，不会启动或停止建库。";
                Note("显示主库和手动分库任务。当前接口不提供自动分库的同步状态。");
            }
        }

        void Note(string text)
        {
            var t=View.Text(text,13,View.Muted);
            t.TextWrapping=TextWrapping.Wrap; t.Margin=new Thickness(0,5,0,6);
            body.Children.Add(t);
        }
        Button ActionButton(string name,Action act,bool primary=false)
        {
            var button=View.Button(name,null,act,primary);
            button.Margin=new Thickness(0); button.Padding=new Thickness(9,5,9,5);
            return button;
        }
        void ProgressBar()
        {
            controls.Children.Clear();
            View.Docked(controls,ActionButton("刷新",Refresh,true));
            var auto=View.Docked(controls,ActionButton(watch ? "暂停刷新" : "自动刷新",delegate {
                watch=!watch;
                if (watch) { timer.Start(); Refresh(); }
                else { timer.Stop(); ProgressBar(); status.Text="已暂停自动刷新。"; }
            }));
            auto.Margin=new Thickness(7,0,8,0);
            controls.Children.Add(View.Text(watch ? "每 45 秒" : "手动",12,View.Muted));
        }

        internal static List<Json> Rows(Json data,string key)
        {
            object raw;
            if (!data.TryGetValue(key,out raw) || !(raw is object[]))
                throw new InvalidOperationException("此版本未返回可用列表。");
            return ((object[])raw).OfType<Json>().ToList();
        }
        internal static int Count(Json data,string key)
        {
            int n;
            return Int32.TryParse(LingxiClient.Field(data,key),out n) && n>=0 ? n : 0;
        }
        internal static Json MainStatus(Json data)
        {
            object raw;
            if (!data.TryGetValue("status",out raw) || !(raw is Json))
                throw new InvalidOperationException("主库状态格式不兼容。");
            return (Json)raw;
        }
        internal static List<Json> Accessible(Json data)
        {
            return Rows(data,"kbs").Where(r=>r.ContainsKey("allowed") && Object.Equals(r["allowed"],true) &&
                ValidSlug(LingxiClient.Field(r,"slug"))).ToList();
        }
        static bool ValidSlug(string slug)
        {
            return slug.Length>0 && slug.Length<=120 && slug.All(c=>Char.IsLetterOrDigit(c) || c=='_' || c=='-');
        }
        internal static Border Progress(string title,Json data)
        {
            object state;
            if (!data.TryGetValue("running",out state) || !(state is bool))
                throw new InvalidOperationException("暂时无法读取建库状态。");
            bool active=(bool)state;
            int done=Count(data,"done"),total=Count(data,"total"),errors=Count(data,"errors");
            bool scanning=active && LingxiClient.Field(data,"phase")=="扫描目录";
            var row=new StackPanel();
            var line=new DockPanel();
            View.Docked(line,View.Text(active ? scanning ? "扫描中" : "建库中" : "空闲",12,active ? View.Blue : View.Muted,true),Dock.Right);
            var label=View.Text(title,14,View.Ink,true);
            label.ToolTip=title; line.Children.Add(label); row.Children.Add(line);
            if (active && total>0 && !scanning)
            {
                var track=new Grid { Height=5,Margin=new Thickness(0,10,0,1) };
                var bar=new Border { CornerRadius=new CornerRadius(3),Background=View.Brush("#2687DB"),
                    HorizontalAlignment=HorizontalAlignment.Left };
                track.Children.Add(new Border { CornerRadius=new CornerRadius(3),Background=View.Brush("#557B9AAA") });
                track.Children.Add(bar);
                track.SizeChanged+=delegate { bar.Width=track.ActualWidth*Math.Min(1,(double)done/total); };
                row.Children.Add(track);
            }
            if (active || errors>0 || done>0)
            {
                string count=scanning ? "正在统计文件" : "已处理 "+done+(total>0 ? " / "+total : "")+" 项";
                var desc=View.Text(count+"    异常 "+errors+" 项",12,errors>0 ? "#9C5217" : View.Muted);
                desc.Margin=new Thickness(0,6,0,0); row.Children.Add(desc);
            }
            var frame=new Border { Child=row,CornerRadius=new CornerRadius(10),Padding=new Thickness(11,9,11,9),
                Margin=new Thickness(0,0,4,6) };
            WidgetPalette.Inset(frame);
            return frame;
        }

        void Refresh()
        {
            Run("正在读取建库进度…",async token=>{
                var main=await desk.Lingxi.GetAsync("/api/index/status",token);
                token.ThrowIfCancellationRequested();
                body.Children.Add(Progress("主库",MainStatus(main)));
                int failed=0;
                try
                {
                    var result=await desk.Lingxi.GetAsync("/api/kb",token);
                    foreach (var book in Accessible(result))
                    {
                        token.ThrowIfCancellationRequested();
                        string slug=LingxiClient.Field(book,"slug"),title=LingxiClient.Field(book,"title");
                        try
                        {
                            var state=await desk.Lingxi.GetAsync("/api/kb/"+Uri.EscapeDataString(slug)+"/index",token);
                            token.ThrowIfCancellationRequested();
                            if (LingxiClient.Field(state,"kb")!=slug) { failed++; continue; }
                            body.Children.Add(Progress(String.IsNullOrWhiteSpace(title) ? slug : title,state));
                        }
                        catch (InvalidOperationException) { token.ThrowIfCancellationRequested(); failed++; }
                    }
                }
                catch (InvalidOperationException) { token.ThrowIfCancellationRequested(); failed++; }
                token.ThrowIfCancellationRequested();
                Note("仅含主库和手动分库任务，不含自动同步。");
                status.Text=DateTime.Now.ToString("HH:mm:ss")+" 已刷新"+(failed>0 ? " · 部分分库状态不可用" : "");
                ProgressBar();
            });
        }

        void SearchBar()
        {
            controls.Children.Clear();
            View.Docked(controls,ActionButton("查找",Search,true),Dock.Right);
            var who=View.Docked(controls,ActionButton(person==0 ? "人物" : "取消人物",delegate {
                if (person==0) People();
                else { person=0; personName=""; hits.Clear(); Wipe(); SearchBar(); status.Text="已取消人物筛选。"; }
            }),Dock.Right);
            who.Margin=new Thickness(6,0,6,0);
            var clear=View.Docked(controls,View.Tool("\uE894","清空本次内容",Reset),Dock.Left);
            clear.Margin=new Thickness(0,0,4,0);
            controls.Children.Add(query);
        }
        void People()
        {
            Run("正在读取可选人物…",async token=>{
                var data=await desk.Lingxi.GetAsync("/api/people?kind=person",token);
                token.ThrowIfCancellationRequested();
                var people=Rows(data,"people").Where(r=>Count(r,"id")>0 && LingxiClient.Field(r,"kind")=="person").ToList();
                controls.Children.Clear();
                controls.Children.Add(ActionButton("返回",Results));
                status.Text=people.Count==0 ? "当前账号没有可选人物。" : "选择人物后点击查找，也可以补充关键词。";
                foreach (var item in people)
                {
                    int id=Count(item,"id");
                    string name=LingxiClient.Field(item,"name");
                    if (String.IsNullOrWhiteSpace(name)) name="未命名人物 "+id;
                    var choose=View.Button(name+"   ·   "+Count(item,"n_files")+" 张","\uE77B",delegate {
                        person=id; personName=name; hits.Clear(); Wipe(); SearchBar();
                        status.Text="已选「"+name+"」，点击查找。";
                    },false,true);
                    body.Children.Add(choose);
                }
            });
        }

        const string Formats=".jpg,.jpeg,.png,.webp,.gif,.bmp,.tiff,.tif,.heic,.heif,.avif";
        internal static string SearchPath(string text,int id)
        {
            return "/api/search?top_k=24&exts="+Formats+"&q="+Uri.EscapeDataString(text.Trim())+
                (id>0 ? "&person_mode=filter&persons="+id : "");
        }
        void Search()
        {
            if (pending!=null) return;
            string text=query.Text.Trim();
            if (text.Length==0 && person==0) { status.Text="请先输入关键词或选择人物。"; query.Focus(); return; }
            hits.Clear();
            Run("正在查找图片…",async token=>{
                var data=await desk.Lingxi.GetAsync(SearchPath(text,person),token);
                token.ThrowIfCancellationRequested();
                hits.AddRange(Images(data));
                Results();
            });
        }
        internal static List<Json> Images(Json data)
        {
            return Rows(data,"results").Where(r=>Count(r,"id")>0 &&
                Formats.Split(',').Any(ext=>LingxiClient.Field(r,"name").EndsWith(ext,StringComparison.OrdinalIgnoreCase))).Take(24).ToList();
        }
        void Results()
        {
            Wipe(); SearchBar();
            status.Text=(person==0 ? "" : personName+" · ")+(hits.Count==0 ? "暂无结果，试试其他条件。" : "显示 "+hits.Count+" 张，点击名称查看图片。");
            for (int i=0;i<hits.Count;i++)
            {
                int index=i;
                string name=LingxiClient.Field(hits[i],"name");
                var open=View.Button(name,"\uEB9F",delegate { ShowPhoto(index); },false,true);
                open.ToolTip=name; open.HorizontalAlignment=HorizontalAlignment.Left;
                body.Children.Add(open);
            }
        }
        internal static BitmapSource Decode(byte[] bytes)
        {
            using (var stream=new MemoryStream(bytes,false))
            {
                var decoder=new JpegBitmapDecoder(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
                var image=decoder.Frames[0];
                if (image.PixelWidth>1024 || image.PixelHeight>1024) throw new InvalidDataException();
                var cached=new CachedBitmap(image,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                cached.Freeze(); return cached;
            }
        }
        void ShowPhoto(int index)
        {
            var hit=hits[index];
            Run("正在读取图片…",async token=>{
                var bytes=await desk.Lingxi.PhotoAsync(Count(hit,"id"),token);
                var source=await Task.Run(()=>Decode(bytes),token);
                token.ThrowIfCancellationRequested();
                controls.Children.Clear();
                View.Docked(controls,ActionButton("返回列表",Results));
                View.Docked(controls,View.Tool("\uE76C","下一张",delegate { ShowPhoto(index+1); }),Dock.Right).IsEnabled=index+1<hits.Count;
                View.Docked(controls,View.Tool("\uE76B","上一张",delegate { ShowPhoto(index-1); }),Dock.Right).IsEnabled=index>0;
                var count=View.Text((index+1)+" / "+hits.Count,13,View.Muted);
                count.HorizontalAlignment=HorizontalAlignment.Center; controls.Children.Add(count);
                status.Text=LingxiClient.Field(hit,"name");
                var photo=new Image { Source=source,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,3,0) };
                photo.SetBinding(FrameworkElement.HeightProperty,new System.Windows.Data.Binding("ViewportHeight") { Source=scroll });
                body.Children.Add(photo);
            });
        }

        async void Run(string message,Func<CancellationToken,Task> work)
        {
            if (pending!=null || !desk.Lingxi.Connected) return;
            using (var job=new CancellationTokenSource())
            {
                pending=job; Wipe(); controls.Children.Clear();
                status.Text=message;
                controls.Children.Add(ActionButton("取消",delegate { Stop(); Recover("本次读取已取消。"); }));
                try { await work(job.Token); }
                catch (Exception ex)
                {
                    if (pending==job) Recover(ex is InvalidOperationException ? ex.Message : "未能加载内容，请稍后重试。");
                }
                finally { if (pending==job) pending=null; }
            }
        }
        void Recover(string reason)
        {
            Wipe();
            if (photos) { if (hits.Count>0) Results(); else SearchBar(); }
            else ProgressBar();
            status.Text=reason;
        }
    }
}

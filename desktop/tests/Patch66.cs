using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Threading.Tasks;

namespace LingxiDesk
{
    internal static class Patch66
    {
        static void Check(bool ok,string reason)
        {
            if (!ok) throw new InvalidOperationException("更新与抽屉验证失败，"+reason);
        }

        static bool Has(DependencyObject root,string label)
        {
            var t=root as TextBlock;
            if (t!=null && t.Text==label) return true;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                if (Has(VisualTreeHelper.GetChild(root,i),label)) return true;
            return false;
        }

        static void Reject(Action act)
        {
            try { act(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("未拒绝异常更新包");
        }

        internal static void Pump(Func<Task> test)
        {
            var frame=new DispatcherFrame();
            Exception error=null;
            Dispatcher.CurrentDispatcher.BeginInvoke(new Action(async delegate {
                try { await test(); }
                catch (Exception ex) { error=ex; }
                finally { frame.Continue=false; }
            }));
            Dispatcher.PushFrame(frame);
            if (error!=null) throw error;
        }

        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern bool PostMessage(IntPtr hwnd,int message,IntPtr key,IntPtr data);

        // 仅向隔离的桌面卡片窗口投递输入消息，不移动用户鼠标，不给其他窗口发送按键。
        internal static void FocusSearch(string output)
        {
            string folder=Path.Combine(output,"隔离测试",Guid.NewGuid().ToString("N"));
            string mock=Path.Combine(folder,"模拟桌面");
            Directory.CreateDirectory(mock);
            File.WriteAllText(Path.Combine(mock,"abc中文.txt"),"");
            using (var c=new DeskController(Path.Combine(folder,"布局"),mock))
            {
                c.Accept(DeskItems.Read(mock),true);
                var z=c.Model.AddWidget("search");
                z.Fold=true;
                c.ShowWidgetsOnly();
                var window=c.Windows[z.Key];
                window.Opacity=.01;
                window.Left=SystemParameters.WorkArea.Left+26;
                window.Top=SystemParameters.WorkArea.Top+30;
                window.Topmost=true;
                window.Show();
                window.Activate();
                Pump(async delegate {
                    await Task.Delay(150);
                    var handle=new WindowInteropHelper(window).Handle;
                    var input=First<TextBox>(window);
                    Check(input!=null && !input.IsKeyboardFocused,"首次点击前输入框状态异常");
                    // 系统对未命中窗口的鼠标消息会直接丢弃，将透明测试卡片对准指针。
                    var center=input.TranslatePoint(new Point(18,15),window);
                    for (int i=0;i<5;i++)
                    {
                        var cursor=System.Windows.Forms.Cursor.Position;
                        var dest=PresentationSource.FromVisual(window).CompositionTarget.TransformFromDevice.Transform(new Point(cursor.X,cursor.Y));
                        window.Left=dest.X-center.X;
                        window.Top=dest.Y-center.Y;
                        await Task.Delay(95);
                        if (System.Windows.Forms.Cursor.Position==cursor) break;
                    }
                    int down=0;
                    input.PreviewMouseLeftButtonDown+=delegate { down++; };
                    var point=input.TranslatePoint(new Point(18,15),window);
                    point=PresentationSource.FromVisual(window).CompositionTarget.TransformToDevice.Transform(point);
                    var xy=new IntPtr((int)point.X | ((int)point.Y<<16));
                    Action click=delegate {
                        PostMessage(handle,0x200,IntPtr.Zero,xy);
                        PostMessage(handle,0x201,new IntPtr(1),xy);
                        PostMessage(handle,0x202,IntPtr.Zero,xy);
                    };
                    click();
                    await Task.Delay(140);
                    Console.WriteLine("输入框收到按下 "+down+" 次，焦点 "+input.IsKeyboardFocused+"，鼠标捕获 "+(Mouse.Captured==null ? "无" : Mouse.Captured.GetType().Name));
                    Check(down>=1 && input.IsKeyboardFocused && z.Fold && Mouse.Captured==null,"折叠时单击未聚焦");
                    foreach (char ch in "abc中文") PostMessage(handle,0x102,new IntPtr(ch),new IntPtr(1));
                    await Task.Delay(380);
                    Check(input.Text=="abc中文" && input.IsKeyboardFocused && z.Fold,"输入中焦点或文本丢失");
                    var search=(SearchCard)((Grid)input.Parent).Tag;
                    for (int i=0;i<30 && !Has(search.Content,"abc中文.txt");i++) await Task.Delay(100);
                    Check(search.Content.IsVisible && Has(search.Content,"abc中文.txt"),"浮层没有搜索结果");
                    var before=down;
                    click();
                    await Task.Delay(100);
                    Check(input.IsKeyboardFocused && down>before && !input.IsMouseCaptured && Mouse.Captured==null,"再次点击被浮层捕获");
                    var tabs=(StackPanel)((DockPanel)search.Content).Children[0];
                    Check(tabs.Children.Count==2 && Has(tabs,"极速搜索") && Has(tabs,"灵犀搜索") && !Has(tabs,"桌面"),"折叠卡片搜索范围错误");
                    var library=(Button)tabs.Children[1];
                    library.Focus();
                    library.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Task.Delay(80);
                    Check(input.Text=="" && input.IsKeyboardFocused && search.Content.IsVisible && Has(search.Content,"连接灵犀"),"切换到灵犀搜索后状态错误");
                    var computer=(Button)tabs.Children[0];
                    computer.Focus();
                    computer.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Task.Delay(80);
                    Check(input.IsKeyboardFocused && search.Content.IsVisible,"切回极速搜索后失焦");
                    PostMessage(handle,0x102,new IntPtr('b'),new IntPtr(1));
                    for (int i=0;i<30 && !Has(search.Content,"abc中文.txt");i++) await Task.Delay(100);
                    Check(input.Text=="b" && Has(search.Content,"abc中文.txt"),"切换范围后不能输入");
                    PostMessage(handle,0x100,new IntPtr(27),new IntPtr(1));
                    PostMessage(handle,0x101,new IntPtr(27),new IntPtr(1));
                    await Task.Delay(150);
                    Check(input.Text=="" && !search.Content.IsVisible,"退出键未收起结果");
                    click();
                    await Task.Delay(100);
                    Check(input.IsKeyboardFocused && search.Content.IsVisible,"收起结果后无法再次打开");
                    var outside=new Window { Width=40,Height=40,ShowInTaskbar=false,Opacity=0,WindowStyle=WindowStyle.None };
                    try
                    {
                        outside.Show(); outside.Activate();
                        await Task.Delay(130);
                        Check(!search.Content.IsVisible && z.Fold,"失去激活时未关闭结果");
                    }
                    finally { outside.Close(); }
                    Console.WriteLine("通过：折叠快搜首次点击、连续中英文输入、再次定位、切换范围、退出键、重开与失焦收起。");
                });
            }
        }

        internal static void Names(string instance)
        {
            Pump(async delegate {
                var reply=await EverythingQuery.Search("notepad.exe",0,CancellationToken.None,instance);
                if (reply==null) { Console.WriteLine("未检测到可响应的 Everything 查询窗口。"); return; }
                Check(reply.Items.Count>0 && reply.Items.Any(t=>t.Name.IndexOf("notepad.exe",StringComparison.OrdinalIgnoreCase)>=0),"本机接口未返回系统记事本");
                Console.WriteLine("Everything 实际查询成功，识别到系统记事本。");
            });
        }

        static T First<T>(DependencyObject root) where T:DependencyObject
        {
            if (root is T) return (T)root;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var item=First<T>(VisualTreeHelper.GetChild(root,i));
                if (item!=null) return item;
            }
            return null;
        }

        static void Extras(string folder,string output)
        {
            string drive=Path.Combine(folder,"检索测试");
            string docs=Path.Combine(drive,"私人文档","会议素材");
            Directory.CreateDirectory(docs);
            for (int i=0;i<55;i++) File.WriteAllText(Path.Combine(docs,"样例 "+i+".txt"),"不应读取的内容");
            string path=Path.Combine(docs,"季度计划.pdf");
            File.WriteAllText(path,"");
            using (var c=new DeskController(Path.Combine(folder,"个人布局"),drive))
            {
                c.Accept(DeskItems.Read(drive),true);
                var model=c.Model;
                var z=model.AddWidget("search");
                z.Fold=true;
                var card=ZoneCard.Build(c,z,null);
                Picture(card,output,"折叠快搜",352,48);
                var input=First<TextBox>(card);
                Check(input!=null && z.Fold,"折叠快搜未显示输入框");
                var search=(SearchCard)((Grid)input.Parent).Tag;
                Pump(async delegate {
                    input.Text="不要保留"; input.Text="季度 *.pdf";
                    for (int i=0;i<35;i++)
                    {
                        await Task.Delay(100);
                        search.Content.Measure(new Size(355,300));
                        search.Content.Arrange(new Rect(0,0,355,300));
                        search.Content.UpdateLayout();
                        if (Has(search.Content,"季度计划.pdf")) break;
                    }
                    Check(z.Fold && Has(search.Content,"季度计划.pdf"),"折叠状态全盘索引");
                    Check(c.Names.Find("folder: 会议",0,CancellationToken.None).Total==1,"文件夹匹配");
                    Check(c.Names.Find("样例 ext:txt",40,CancellationToken.None).Items.Count==15,"翻页匹配");
                    Check(c.Names.Find("会议素材\\季度",0,CancellationToken.None).Total==1,"路径匹配");
                    Check(c.Names.Find("不应读取的内容",0,CancellationToken.None).Total==0,"误查正文");
                    File.WriteAllText(Path.Combine(docs,"增量发现.txt"),"");
                    for(int i=0;i<40 && c.Names.Find("增量发现",0,CancellationToken.None).Total==0;i++) await Task.Delay(100);
                    Check(c.Names.Find("增量发现",0,CancellationToken.None).Total==1,"增量文件名");
                });
                model.ApplyTheme("glass",true);
                model.WidgetOpacity=0; model.Opacity=55;
                var a=model.Create("完全透明"); a.OpacityOverride=0;
                var b=model.Create("普通分区");
                Check(model.Alpha(a)==0 && model.Alpha(b)==55 && model.Alpha(z)==0,"独立零透明度");
                var zero=ZoneCard.Build(c,z,null);
                Check(zero.Background.Opacity==0 && zero.BorderThickness.Left>0 && zero.BorderBrush!=null,"零背景与边界");
                Check(GlassSurface.Cover(0)==0 && WallpaperFrost.Radius(0)==0 &&
                    WallpaperFrost.Radius(.1)<WallpaperFrost.Radius(.55) && WallpaperFrost.Radius(.55)<WallpaperFrost.Radius(1),"磨砂强度");
                model.Presets.Add(DeskPreset.Capture("透明布局",model,model.Zones.Concat(model.Widgets)));
                var storage=new LayoutFile(Path.Combine(folder,"验证透明度"));
                storage.Save(model);
                string warning;
                var read=storage.Load(out warning);
                Check(warning=="" && read.Alpha(read.Find(a.Key))==0 && read.Alpha(read.Find(b.Key))==55 &&
                    read.Alpha(true)==0 && read.Presets.Single().WidgetOpacity==0,"零背景未保留");
            }
        }

        // 只创建带隔离目录的整理面板，供跨进程退出测试使用，不启用桌面或加载用户布局。
        internal static int ExitPreview(string output,Application app)
        {
            string temp=Path.Combine(output,"隔离测试",Guid.NewGuid().ToString("N"));
            string mock=Path.Combine(temp,"模拟桌面");
            Directory.CreateDirectory(mock);
            using (var c=new DeskController(Path.Combine(temp,"布局"),mock))
            {
                c.Accept(DeskItems.Read(mock),true);
                c.Model.AddWidget("note").Text="验证正常退出时保存";
                c.Home.ShowActivated=false;
                c.Home.ShowInTaskbar=false;
                c.Home.Opacity=0;
                c.Home.Show();
                var timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(15) };
                timer.Tick+=delegate { app.Shutdown(3); };
                timer.Start();
                int code=app.Run();
                timer.Stop();
                string reloadWarning;
                return code==0 && c.Closed && new LayoutFile(Path.Combine(temp,"布局")).Load(out reloadWarning).Widgets.Any(w=>w.Text=="验证正常退出时保存") ? 0 : 3;
            }
        }

        internal static void Live(string output)
        {
            var next=DeskUpdate.Check(CancellationToken.None).GetAwaiter().GetResult();
            Console.WriteLine("匿名访问成功，当前版本 "+DeskUpdate.Current+"，发布版本 "+next.Version);
            string file=next.Download(Path.Combine(output,"隔离测试"),null,CancellationToken.None).GetAwaiter().GetResult();
            try
            {
                using (var locked=next.Verify(file))
                    Console.WriteLine("已核对发布摘要、产品和文件版本 "+next.Name+"，共 "+locked.Length+" 字节，未运行安装器。");
            }
            finally { DeskUpdate.Discard(file); }
        }

        static void Picture(FrameworkElement content,string output,string label,int w,int h)
        {
            var frame=new Border { Background=Brushes.White,Child=content };
            LayoutTest.Render(frame,w,h,Path.Combine(output,label+".png"));
        }

        internal static void Run(string output,string path,string source)
        {
            string folder=Path.Combine(path,"自动更新");
            Directory.CreateDirectory(folder);
            string v="0.7.10",name="LingxiDesk-"+v+"-x64-Setup.exe";
            string json="{\"draft\":false,\"prerelease\":false,\"tag_name\":\"v"+v+"\",\"assets\":[{\"state\":\"uploaded\","+
                "\"name\":\""+name+"\",\"size\":3,\"digest\":\"sha256:"+new string('a',64)+"\",\"browser_download_url\":\""+
                DeskUpdate.Repository+"/releases/download/v"+v+"/"+name+"\"}]}";
            var test=DeskUpdate.Parse(json);
            Check(test.Version>new Version("0.7.9") && DeskUpdate.Current.ToString()=="0.7.2","数字版本排序");
            Reject(()=>DeskUpdate.Parse(json.Replace("false","true")));
            Reject(()=>DeskUpdate.Parse(json.Replace("github.com","example.invalid")));
            Reject(()=>DeskUpdate.Parse(json.Replace("sha256:","")));
            Reject(()=>DeskUpdate.Parse(json.Replace("v0.7.10","v0.7.10-beta")));
            Check(!DeskUpdate.AssetHost(new Uri("https://release-assets.githubusercontent.com.invalid/demo")) &&
                !DeskUpdate.AssetHost(new Uri("http://release-assets.githubusercontent.com/demo")),"重定向约束");
            foreach (int length in new [] { 2,3,4 })
                Reject(()=>test.Receive(new MemoryStream(new byte[length]),folder,null,CancellationToken.None).GetAwaiter().GetResult());
            using (var cancel=new CancellationTokenSource())
            {
                cancel.Cancel();
                try { test.Receive(new MemoryStream(new byte[3]),folder,null,cancel.Token).GetAwaiter().GetResult(); Check(false,"取消下载"); }
                catch (OperationCanceledException) { }
            }
            Check(!Directory.EnumerateFiles(folder,"*.exe",SearchOption.AllDirectories).Any(),"失败下载未清理");
            Extras(folder,output);
            var oldPath=Path.Combine(folder,"layout.xml");
            const string xml="<Layout><FormatVersion>12</FormatVersion><Opacity>75</Opacity><Zones><Zone><Title>原有分区</Title><Key>old</Key><OpacityOverride>0</OpacityOverride></Zone></Zones></Layout>";
            File.WriteAllText(oldPath,xml);
            using (var c=new DeskController(folder,source))
            {
                c.Accept(DeskItems.Read(source),true);
                Check(File.ReadAllText(oldPath+".v065")==xml && c.Model.FormatVersion==13,"升级备份");
                Check(c.Model.Alpha(c.Model.Find("old"))==75,"旧版的跟随被错误变为透明");
                var help=Home.HelpContent(null);
                Picture(help,output,"独立使用帮助",594,563);
                var settings=c.Home.SettingsContent(null,0);
                Picture(settings,output,"新版设置",714,486);
                Check(Has(help,"使用帮助") && !Has(help,"摆放布局") && !Has(settings,"使用帮助"),"设置与帮助分离");
                var dialog=new Window();
                var about=c.AboutContent(dialog,null);
                Picture(about,output,"关于软件",514,426);
                Check(Has(about,"检查更新") && Has(about,"许可协议 · MITNC-1.1"),"检查更新或许可协议入口");
                test.Notes="示例说明，支持拖放组成抽屉。";
                var prompt=c.AboutContent(dialog,test);
                Picture(prompt,output,"新版提示示例",514,426);
                Check(Has(prompt,"下载并更新"),"发现新版入口");
                dialog.Close();
                var a=c.Model.Create("上层"); var b=c.Model.Create("子层"); var d=c.Model.Create("新增层");
                foreach (var panel in c.VisibleZones()) { panel.Left=495; panel.Top=300; panel.Placed=true; }
                a.Left=9; a.Top=9; a.Columns=4;
                var area=PlacementGrid.Resolve(a);
                var point=new Point(area.Left+14,area.Top+14);
                a.Locked=true;
                Check(!c.DropDrawer(b,area,point),"锁定目标");
                a.Locked=false;
                Check(!c.DropDrawer(b,new Rect(area.Left-area.Width*.7,area.Top,area.Width,area.Height),point),"轻微交叠");
                Check(c.DrawerTarget(b,area,point)==a && a.DrawerId==null && b.DrawerId==null,"拖动预览改变布局");
                Check(c.DropDrawer(b,area,point) && b.DrawerId!=null && b.DrawerId==a.DrawerId &&
                    b.Fold && !a.Fold && b.AutoFit && b.Columns==4 && b.Top>a.Top,"直接组成抽屉");
                Check(!c.DropDrawer(b,area,point),"误拆整组");
                Check(c.DropDrawer(d,PlacementGrid.Resolve(a),point) && c.Model.Drawer(a).SequenceEqual(new [] {a,d,b}),"插入目标正下方");
                c.Undo();
                Check(c.Model.Drawer(c.Model.Find(a.Key)).Count==2 && c.Model.Find(d.Key).DrawerId==null,"撤销拖放");
            }
            Console.WriteLine("通过：0.6.5 迁移、拖放组抽屉、插入和撤销、帮助独立、更新提示、版本比较、取消及损坏下载保护、折叠快搜、增量索引、零背景和磨砂。");
        }
    }
}

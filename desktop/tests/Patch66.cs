using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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

        static void Pump(Func<Task> test)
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
                return code==0 && c.Closed && File.ReadAllText(Path.Combine(temp,"布局","layout.xml")).Contains("验证正常退出时保存") ? 0 : 3;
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
            string v="0.6.10",name="LingxiDesk-"+v+"-x64-Setup.exe";
            string json="{\"draft\":false,\"prerelease\":false,\"tag_name\":\"v"+v+"\",\"assets\":[{\"state\":\"uploaded\","+
                "\"name\":\""+name+"\",\"size\":3,\"digest\":\"sha256:"+new string('a',64)+"\",\"browser_download_url\":\""+
                DeskUpdate.Repository+"/releases/download/v"+v+"/"+name+"\"}]}";
            var test=DeskUpdate.Parse(json);
            Check(test.Version>new Version("0.6.9") && DeskUpdate.Current.ToString()=="0.6.6","数字版本排序");
            Reject(()=>DeskUpdate.Parse(json.Replace("false","true")));
            Reject(()=>DeskUpdate.Parse(json.Replace("github.com","example.invalid")));
            Reject(()=>DeskUpdate.Parse(json.Replace("sha256:","")));
            Reject(()=>DeskUpdate.Parse(json.Replace("v0.6.10","v0.6.10-beta")));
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
                Check(Has(about,"检查更新"),"检查更新入口");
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

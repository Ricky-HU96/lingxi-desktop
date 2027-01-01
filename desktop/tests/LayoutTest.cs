using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LingxiDesk
{
    // 测试只用新建的样例目录，不调用系统桌面显隐，也不安装到当前用户配置。
    internal static class LayoutTest
    {
        static void Check(bool success, string failure)
        {
            if (!success) throw new InvalidOperationException(failure);
        }

        internal static void Render(FrameworkElement element, int w, int h, string path)
        {
            element.Measure(new Size(w,h));
            element.Arrange(new Rect(0,0,w,h));
            element.UpdateLayout();
            var target = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            target.Render(element);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(target));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if(args.Length==1 && args[0]==ReminderJob.Argument) {
                    var alarmPath=System.Reflection.Assembly.GetExecutingAssembly().Location;
                    File.WriteAllText(alarmPath+".fired",DateTime.Now.ToString("O")); return 0;
                }
                if(args.Length==1 && args[0]=="--alarm-test") {
                    Patch72.AlarmTest(); return 0;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                Program.LoadIcon();
                if (args.Length>1 && args[1]=="--patch72") {
                    Patch70.Menus(args[0]);
                    Patch72.Run(args[0],Path.Combine(args[0],"隔离测试",Guid.NewGuid().ToString("N")));
                    app.Shutdown(); return 0;
                }
                if (args.Length>1 && args[1]=="--planner")
                {
                    string tmp=Path.Combine(args[0],"隔离测试",Guid.NewGuid().ToString("N"));
                    string dir=Directory.CreateDirectory(Path.Combine(tmp,"桌面")).FullName;
                    File.WriteAllText(Path.Combine(dir,"文件.txt"),"临时");
                    Patch71.Run(args[0],tmp,dir); app.Shutdown(); return 0;
                }
                if (args.Length>1 && args[1]=="--menus") { Patch70.Menus(args[0]); app.Shutdown(); return 0; }
                if (args.Length>1 && args[1]=="--focus-search") { Patch66.FocusSearch(args[0]); app.Shutdown(); return 0; }
                if (args.Length>1 && args[1]=="--exit-preview") return Patch66.ExitPreview(args[0],app);
                if (args.Length>1 && args[1]=="--live-names") { Patch66.Names(args.Length>2 ? args[2] : null); app.Shutdown(); return 0; }
                if (args.Length>1 && args[1]=="--live-update") { Patch66.Live(args[0]); app.Shutdown(); return 0; }
                if (args.Length>1 && args[1]=="--live-lingxi") { ClientTest.Live(); app.Shutdown(); return 0; }
                if (args.Length>1 && args[1]=="--public-agenda") { AgendaTest.Public(); app.Shutdown(); return 0; }
                if (args.Length>1 && args[1]=="--motion-preview") { Patch64.Sample(args[0]); app.Shutdown(); return 0; }
                if (args.Length>1 && args[1]=="--shell-menu")
                {
                    var temp=Path.Combine(args[0],"隔离测试",Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(Path.Combine(temp,"示例文件夹"));
                    File.WriteAllText(Path.Combine(temp,"临时.txt"),"临时");
                    Patch63.Shell(DeskItems.Read(temp));
                    app.Shutdown(); return 0;
                }
                ClientTest.Run();
                WeatherServiceTest.Run();
                if (args.Length > 1 && args[1]=="--live-weather") WeatherServiceTest.Live();
                BasicWidgetsTest.Run();
                string path = Path.Combine(args[0], "隔离测试",Guid.NewGuid().ToString("N"));
                string source = Path.Combine(path,"模拟桌面");
                string data = Path.Combine(path,"布局");
                Directory.CreateDirectory(source);
                foreach (string file in new [] { "浏览器.lnk", "记事本.lnk", "计算器.lnk", "新建文档.docx",
                    "会议记录.txt", "产品报价.xlsx", "参考图.png", "合同扫描件.jpg", "样品.webp",
                    "活动记录.mp4", "配乐.mp3", "归档.zip" })
                    File.WriteAllText(Path.Combine(source,file),"样例");
                Directory.CreateDirectory(Path.Combine(source,"工作资料"));
                Directory.CreateDirectory(Path.Combine(source,"设计素材"));
                string[] before = Directory.GetFileSystemEntries(source);
                var items = DeskItems.Read(source);
                string id = items.First(x=>x.Category=="图片").Id;
                string zoneId;
                using (var c = new DeskController(data,source))
                {
                    c.Accept(items,true);
                    Check(c.Model.Zones.Count==6 && c.Model.Places.Count==14,"分类不完整");
                    var wrap = new Border { Background = View.Brush(View.Paper) };
                    var main = (FrameworkElement)c.Home.Content;
                    c.Home.Content = null; wrap.Child = main;
                    Render(wrap,976,672,Path.Combine(args[0],"桌面整理预览.png"));
                    wrap.Child = null; c.Home.Content = main;
                    var photo = c.Model.Find(c.Model.For(id));
                    var panel = ZoneCard.Build(c,photo,null);
                    Render(panel,345,218,Path.Combine(args[0],"分区预览.png"));
                    var props = c.ItemOptions(items[0], c.Model.Find(c.Model.For(items[0].Id)));
                    Check(props.Items.Count>=5, "右键菜单缺失");
                    c.Change(delegate { c.Model.Create("项目常用"); });
                    var z = c.Model.Zones.Last(); zoneId=z.Key;
                    c.Change(delegate { c.Model.Move(id,zoneId,null); });
                    c.Change(delegate { c.Model.Sync(items,true); });
                    Check(c.Model.For(id)==zoneId, "自动分类覆盖了手动指定");
                    c.Change(delegate { c.Model.Remove(z); });
                    Check(c.Model.Find(c.Model.For(id)).Type==Layout.Inbox,"移除分区后图标丢失");
                    c.Undo();
                    Check(c.Model.For(id)==zoneId,"撤销失败");
                    c.Arrange();
                    var positions = c.Model.Zones.Select(PlacementGrid.Resolve).ToList();
                    Check(positions.All(r=>r.Width>=206 && r.Height>=132),"窗口大小异常");
                    c.Change(delegate { var current=c.Model.Find(zoneId); current.Locked=true;current.Fold=true;
                        current.Tint=3;c.Model.Auto=false;c.Model.Opacity=75;c.Model.Size=44; });
                    File.WriteAllText(Path.Combine(source,"新资料.md"),"样例");
                    var more = DeskItems.Read(source);
                    c.Accept(more,true);
                    string added = more.Single(x=>x.Name=="新资料.md").Id;
                    Check(c.Model.Find(c.Model.For(added)).Type==Layout.Inbox,"未分类策略错误");
                    c.Change(delegate { c.Model.Sync(more,true); });
                    Check(c.Model.Find(c.Model.For(added)).Type=="文档","一键分类错误");
                }
                using (var c = new DeskController(data,source))
                {
                    var after=DeskItems.Read(source);
                    c.Accept(after,true);
                    var z=c.Model.Find(zoneId);
                    Check(c.Model.For(id)==zoneId && z.Fold && z.Locked && z.Placed && z.Tint==3 &&
                        c.Model.Opacity==75 && c.Model.Size==44,"重启恢复布局失败");
                    Check(c.Model.Zones.Sum(group=>c.In(group).Count)==after.Count,"重启后图标有缺失或重复");
                    Check(!c.Active, "测试意外接管桌面");
                    var window = new ZoneWindow(c,z);
                    Check(new WindowInteropHelper(window).EnsureHandle()!=IntPtr.Zero && !window.IsVisible,"无法创建隐藏测试窗口");
                    Check(window.Height==48,"折叠高度错误");
                    z.Fold=false;window.Bind(z);
                    Check(window.Height>=132,"展开失败");
                    window.Dismiss();
                    Check(!NativeDeskTestSideEffect(c), "测试过程中意外显示窗口");
                }
                PhaseTwo.Run(args[0],path,source,items);
                PhaseThree.Run(args[0],path,source,items);
                GlassTest.Run(args[0]);
                OcrTest.Run(args[0]);
                ConversationTest.Run(args[0]);
                PhaseFour.Run(args[0],path,source,items);
                ParcelTest.Run(args[0],path);
                PhaseFive.Run(args[0],path,source,items);
                Patch51.Run(args[0],path,source,items);
                PhaseSix.Run(args[0],path,source,items);
                AgendaTest.Run(args[0],path,source,items);
                Patch62.Run(args[0],path,source);
                Patch63.Run(args[0],path,source,items);
                Patch64.Run(args[0],path,source);
                Patch65.Run(args[0],path,source);
                Patch66.Run(args[0],path,source);
                Patch68.Run(path);
                Patch70.Run(args[0],path,source);
                Patch71.Run(args[0],path,source);
                Patch72.Run(args[0],path);
                Check(before.All(p=>File.Exists(p)||Directory.Exists(p)) && Directory.GetFiles(source).All(p=>File.ReadAllText(p)=="样例"),"原文件发生变化");
                File.WriteAllText(Path.Combine(data,"layout.xml"),"<意外中断");
                string warning;
                var recovered = new LayoutFile(data).Load(out warning);
                Check(warning.Length>0&&recovered.For(id)==zoneId,"损坏布局未恢复");
                Console.WriteLine("通过：六种分类、手动固定、撤销、移除、重载、折叠、锁定、颜色、布局备份、原文件不变。");
                app.Shutdown();
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.ToString()); return 1; }
        }

        static bool NativeDeskTestSideEffect(DeskController c)
        {
            return c.Active || c.Home.IsVisible || c.Windows.Count!=0;
        }
    }
}

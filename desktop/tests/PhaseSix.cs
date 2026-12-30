using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace LingxiDesk
{
    internal static class PhaseSix
    {
        static void Check(bool ok,string why)
        {
            if (!ok) throw new InvalidOperationException("第六阶段测试失败，"+why);
        }

        static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach (var item in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return item;
        }

        static void Arrange(FrameworkElement e,int w=350,int h=340)
        {
            e.Measure(new Size(w,h)); e.Arrange(new Rect(0,0,w,h)); e.UpdateLayout();
        }
        static void Click(FrameworkElement parent,string label)
        {
            parent.UpdateLayout();
            var button=Find<Button>(parent).FirstOrDefault(b=>AutomationProperties.GetName(b)==label);
            Check(button!=null && button.IsEnabled,"缺少按钮 "+label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            parent.UpdateLayout();
        }
        static void Rules(DeskController c,string output,List<DeskItem> items)
        {
            var project=c.Model.Create("项目交付");
            var sheets=c.Model.Create("财务表格");
            var fixedItem=items.First(i=>i.Name=="会议记录.txt");
            var pinned=c.Model.For(fixedItem.Id);
            c.Model.Move(fixedItem.Id,pinned,null);
            var dialog=new Window();
            var editor=new RuleEditor(c,dialog).Root;
            var frame=new Border { Background=Brushes.White,Child=editor };
            Arrange(frame,660,566);
            var boxes=Find<ComboBox>(frame).ToArray();
            var input=Find<TextBox>(frame).Single();
            Action<string,string,string> add=delegate(string mode,string text,string title) {
                boxes[0].SelectedItem=mode; boxes[1].SelectedItem=title; input.Text=text; Click(frame,"添加");
            };
            add("扩展名",".XLSX，csv",sheets.Title);
            add("名称包含","报价、合同、会议",project.Title);
            add("名称开头","参考",project.Title);
            add("项目类型","音视频",project.Title);
            Check(c.Model.Rules.Count==0 && c.In(project).Count==0,"预览写入布局");
            LayoutTest.Render(frame,660,566,Path.Combine(output,"分类规则预览.png"));
            Click(frame,"保存并分类");
            Check(c.Model.Rules.Count==4 && c.In(sheets).Single().Name=="产品报价.xlsx" && c.In(project).Count==4 &&
                c.Model.For(fixedItem.Id)==pinned,"优先级、关键词或手动固定");
            var quote=c.In(sheets).Single();
            c.Change(delegate { c.Model.Rules[0].Enabled=false; c.Model.Sync(items,true); });
            Check(c.Model.For(quote.Id)==project.Key,"暂停规则");
            c.Undo();
            Check(c.Model.For(quote.Id)==sheets.Key && c.Model.Rules[0].Enabled,"撤销规则");
            var extra=new DeskItem { Id="new",Name="合同附件.PDF",Category="文档" };
            var all=items.Concat(new [] { extra }).ToList();
            c.Accept(all,true);
            Check(c.Model.For(extra.Id)==project.Key,"新文件规则");
            c.Change(delegate { c.Model.Remove(c.Model.Find(project.Key)); });
            Check(c.Model.Rules.Count==1 && c.Model.Find(c.Model.For(extra.Id)).Type==Layout.Inbox,"删除目标后的规则或图标");
            c.Undo();
            Check(c.Model.Rules.Count==4 && c.Model.For(extra.Id)==project.Key,"撤销删除未恢复规则");
            Check(!new SortRule { Mode="扩展名",Value="*.jpg",Target=project.Key }.Valid(c.Model),"未拒绝非法后缀");
        }

        sealed class Service : HttpMessageHandler
        {
            internal List<string> Requests=new List<string>();
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
            {
                var path=req.RequestUri.AbsolutePath;
                Requests.Add(path);
                object data;
                switch (path)
                {
                    case "/health": data=new { status="ok",version="4.0.0",pid=1,model_ready=true }; break;
                    case "/api/auth/status": data=new { user=(string)null,need_bootstrap=false }; break;
                    case "/api/index/status": data=new { status=new { running=false,done=265,errors=0,current="不显示的路径" } }; break;
                    case "/api/kb": data=new { kbs=new [] {
                        new { slug="demo",title="设计参考",allowed=true },
                        new { slug="blocked",title="不可见",allowed=false },
                        new { slug="../other",title="无效路径",allowed=true } } }; break;
                    case "/api/kb/demo/index": data=new { kb="demo",running=true,done=74,total=120,errors=2 }; break;
                    case "/api/people": data=new { people=new [] { new { id=7,name="小林",n_files=2,kind="person" } } }; break;
                    case "/api/search":
                        data=new { results=new [] { new { id=2,name="湖畔的日落.jpg" },new { id=3,name="夏日海岸.png" },
                            new { id=4,name="不应出现.txt" } } };
                        break;
                    default: throw new InvalidOperationException("意外请求 "+path);
                }
                return Task.FromResult(new HttpResponseMessage {
                    Content=new StringContent(new JavaScriptSerializer().Serialize(data),Encoding.UTF8,"application/json") });
            }
        }

        // 离屏测试也使用窗口消息循环，让异步回包在创建控件的线程处理。
        static void Pump(Func<bool> completed)
        {
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(15) };
            var end=DateTime.UtcNow.AddSeconds(6);
            timer.Tick+=delegate { if (completed() || DateTime.UtcNow>end) frame.Continue=false; };
            timer.Start();
            try { Dispatcher.PushFrame(frame); } finally { timer.Stop(); }
            Check(completed(),"等待异步界面超时");
        }

        static void Cards(DeskController desk,Service mock,string output)
        {
            desk.Home.Switch(true);
            var gallery=WidgetCatalog.Gallery(desk);
            Arrange(gallery,960,280);
            Click(gallery,"添加建库进度"); Click(gallery,"添加图片与人物");
            var main=(FrameworkElement)desk.Home.Content;
            desk.Home.Content=null;
            var bg=new Border { Child=main,Background=View.Brush(View.Paper) };
            LayoutTest.Render(bg,1000,780,Path.Combine(output,"第六阶段组件中心.png"));
            bg.Child=null; desk.Home.Content=main;
            desk.ShowWidgetsOnly();
            Check(mock.Requests.Count==0 && desk.Windows.Count==2,"添加或打开卡片时擅自联网");
            var connection=desk.Lingxi.ConnectAsync(LingxiClient.Local,"","",CancellationToken.None);
            Pump(()=>connection.IsCompleted);
            connection.GetAwaiter().GetResult();
            mock.Requests.Clear();
            var row=View.Row();
            foreach (string kind in new [] {"progress","photos"})
            {
                var z=desk.Model.Widgets.Single(w=>w.Kind==kind);
                var panel=LibraryCard.Build(desk,z,false);
                panel.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
                Arrange(panel);
                Check(mock.Requests.Count==0,"未点击就读取了数据");
                if (kind=="progress")
                {
                    Click(panel,"刷新");
                    Pump(()=>Find<TextBlock>(panel).Any(t=>t.Text.Contains("已刷新")));
                    Arrange(panel);
                    Check(mock.Requests.SequenceEqual(new [] {"/api/index/status","/api/kb","/api/kb/demo/index"}),
                        "不应读取未授权的库，或错误跳过主库结束后的分库任务");
                    Check(Find<TextBlock>(panel).Any(t=>t.Text=="建库中") &&
                        Find<TextBlock>(panel).All(t=>!t.Text.Contains("不显示的路径")),"进度内容或隐私");
                }
                else
                {
                    Click(panel,"人物");
                    Pump(()=>Find<TextBlock>(panel).Any(t=>t.Text.Contains("选择人物后")));
                    Arrange(panel);
                    Click(panel,"小林   ·   2 张");
                    var field=Find<TextBox>(panel).Single(); field.Text="夏日";
                    Click(panel,"查找");
                    Pump(()=>Find<TextBlock>(panel).Any(t=>t.Text.Contains("显示 2 张")));
                    Arrange(panel);
                    Check(mock.Requests.SequenceEqual(new [] {"/api/people","/api/search"}) &&
                        Find<Button>(panel).Any(b=>AutomationProperties.GetName(b)=="夏日海岸.png") &&
                        !Find<Button>(panel).Any(b=>AutomationProperties.GetName(b)=="不应出现.txt"),"找图或自动下载");
                    Check(LibraryCard.SearchPath("&a=2",7).Contains("q=%26a%3D2&person_mode=filter&persons=7"),"人物组合筛选");
                }
                mock.Requests.Clear();
                var surface=new Border { Width=362,Height=327,Margin=new Thickness(8),Background=Brushes.White,
                    CornerRadius=new CornerRadius(13),Padding=new Thickness(4,12,4,4) };
                var layout=new DockPanel();
                View.Docked(layout,View.Text(z.Title,16,View.Ink,true),Dock.Top).Margin=new Thickness(13,0,0,14);
                layout.Children.Add(panel); surface.Child=layout; row.Children.Add(surface);
            }
            LayoutTest.Render(new Border { Background=View.Brush(View.Paper),Child=row },756,350,Path.Combine(output,"进度与找图.png"));
            desk.Lingxi.Disconnect();
            row.UpdateLayout();
            Check(!Find<TextBox>(row).Any() && !Find<TextBlock>(row).Any(t=>t.Text.Contains("夏日") || t.Text=="设计参考"),
                "断开后显示了上个账号内容");
            foreach (var panel in Find<DockPanel>(row).Where(d=>d.Margin.Left==13).ToArray())
                panel.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            desk.Restore();
        }

        internal static void Run(string output,string path,string source,List<DeskItem> items)
        {
            string folder=Path.Combine(path,"修订版升级");
            Directory.CreateDirectory(folder);
            var file=Path.Combine(folder,"layout.xml");
            const string old="<Layout><FormatVersion>6</FormatVersion><Theme>glow</Theme><WidgetTheme>linen</WidgetTheme>"+
                "<Opacity>75</Opacity><WidgetOpacity>91</WidgetOpacity></Layout>";
            File.WriteAllText(file,old);
            var mock=new Service();
            using (var desk=new DeskController(folder,source,new LingxiClient(()=>mock)))
            {
                desk.Accept(items,true);
                Check(desk.Model.FormatVersion==12 && File.ReadAllText(file+".v051")==old && desk.Model.WidgetTheme=="linen",
                    "修订版布局迁移或备份");
                Rules(desk,output,items);
                var previous=SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                try { Cards(desk,mock,output); }
                finally { SynchronizationContext.SetSynchronizationContext(previous); }
            }
            string warning;
            var model=new LayoutFile(folder).Load(out warning);
            Check(warning.Length==0 && model.Rules.Count==4 && model.Widgets.Count==2 && model.WidgetOpacity==91 &&
                !File.ReadAllText(file).Contains("夏日"),"规则持久化或检索记录意外写入");
            Console.WriteLine("通过：0.5.1 迁移、四类规则、手动优先、预览与撤销、按需查询、分库权限、人物筛选和断开清理。");
        }
    }
}

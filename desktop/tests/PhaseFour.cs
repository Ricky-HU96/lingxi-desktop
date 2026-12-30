using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LingxiDesk
{
    internal static class PhaseFour
    {
        static void Check(bool ok,string reason)
        {
            if (!ok) throw new InvalidOperationException("第四阶段测试失败，"+reason);
        }

        static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }

        static void Fire(DependencyObject root,string label)
        {
            var b=Find<Button>(root).First(x=>AutomationProperties.GetName(x)==label);
            Check(b.IsEnabled,"按钮不可用 "+label);
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void Place(FrameworkElement root,int w,int h)
        {
            root.Measure(new Size(w,h)); root.Arrange(new Rect(0,0,w,h)); root.UpdateLayout();
        }

        static void CheckSearchScopes(DeskController c,string output)
        {
            var first=new SearchCard(c).Content;
            var second=new SearchCard(c).Content;
            Place(first,330,230); Place(second,330,230);
            var entry=Find<TextBox>(first).Single();
            Check(!Find<Button>(first).Any(b=>AutomationProperties.GetName(b)=="桌面"),"仍有单独的桌面搜索入口");
            Patch66.Pump(async delegate {
                entry.Text="TXT";
                for (int i=0;i<35;i++)
                {
                    await System.Threading.Tasks.Task.Delay(100);
                    Place(first,330,230);
                    if (Find<Button>(first).Any(b=>AutomationProperties.GetName(b)=="会议记录.txt")) break;
                }
            });
            Check(Find<Button>(first).Any(b=>AutomationProperties.GetName(b)=="会议记录.txt") &&
                Find<TextBox>(second).Single().Text.Length==0 && !c.Lingxi.Connected,"离线查找或卡片隔离");
            Fire(first,"灵犀搜索");
            Check(entry.Text=="" && !entry.CanUndo && Find<Button>(first).Any(b=>AutomationProperties.GetName(b)=="连接灵犀"),
                "未连接时引导或清空输入失败");
            entry.SelectedText="临时资料检索词";
            Fire(first,"极速搜索");
            Check(entry.Text=="" && !entry.CanUndo,"切换范围后仍能恢复旧资料检索词");
            entry.Text="资料";
            LayoutTest.Render(first,330,230,Path.Combine(output,"全盘快搜测试.png"));
        }

        static void Capture(DeskController c,string output)
        {
            var content=(FrameworkElement)c.Home.Content;
            c.Home.Content=null;
            var paper=new Border { Background=View.Brush(View.Paper),Child=content };
            try
            {
                Place(paper,1040,1020);
                var search=Find<TextBox>(paper).First(b=>AutomationProperties.GetName(b)=="搜索关键词");
                search.Text="记";
                c.Home.UpdateConnection();
                Place(paper,1040,1020);
                Check(Find<TextBox>(paper).Contains(search) && search.Text=="记","更新连接入口意外重建离线卡片");
                LayoutTest.Render(paper,1040,1020,Path.Combine(output,"第四阶段组件中心.png"));
                LayoutTest.Render(paper,760,730,Path.Combine(output,"第四阶段窄屏.png"));
            }
            finally { paper.Child=null; c.Home.Content=content; }
        }

        internal static void Run(string output,string path,string source,List<DeskItem> items)
        {
            var data=Path.Combine(path,"第三版升级");
            Directory.CreateDirectory(data);
            var file=Path.Combine(data,"layout.xml");
            string before="<Layout><FormatVersion>3</FormatVersion><Theme>glow</Theme><Opacity>55</Opacity>"+
                "<Widgets><Zone><Key>w</Key><Title>常住地</Title><Kind>weather</Kind><Paused>true</Paused>"+
                "<RefreshMinutes>60</RefreshMinutes><Archived>true</Archived><City><Name>北京</Name><Region>中国</Region>"+
                "<Latitude>39.9</Latitude><Longitude>116.4</Longitude></City></Zone></Widgets></Layout>";
            File.WriteAllText(file,before);
            File.WriteAllText(file+".v020","历史备份");
            using (var desk=new DeskController(data,source))
            {
                desk.Accept(items,true);
                Check(desk.Model.Theme=="glow" && desk.Model.Opacity==55 && !desk.Lingxi.Connected,"旧版布局或默认联网");
                desk.Home.Switch(true);
                foreach(var def in WidgetCatalog.Tools.Where(x=>x.Kind!="parcel"))
                {
                    var gallery=WidgetCatalog.Gallery(desk);
                    Place(gallery,960,224);
                    Fire(gallery,"添加"+def.Name);
                }
                Check(desk.Model.Widgets.Count==5 && !desk.Lingxi.Connected,"添加工具意外连接灵犀");
                CheckSearchScopes(desk,output);
                Capture(desk,output);
                desk.ShowWidgetsOnly();
                Check(desk.Windows.Count==4 && !desk.Lingxi.Connected && desk.Windows.Values.All(w=>!w.IsVisible),"工具窗口异常");
                var search=desk.Model.Widgets.Single(w=>w.Kind=="search");
                desk.HideWidget(search);
                Check(desk.Windows.Count==3,"移除一张卡片影响其他卡片");
                desk.RestoreWidget(search);
                desk.Restore();
                Check(!desk.Home.IsVisible && desk.Windows.Count==0,"测试窗口未关闭");
            }
            using (var desk=new DeskController(data,source))
            {
                desk.Accept(items,true);
                var weather=desk.Model.Widgets[0];
                Check(!desk.Lingxi.Connected && desk.Model.Widgets.Count==5 && weather.City.Name=="北京" &&
                    weather.Archived && weather.Paused && weather.RefreshMinutes==60,"升级后丢失城市或设置");
                Check(File.ReadAllText(file+".v030")==before && File.ReadAllText(file+".v020")=="历史备份","原版布局备份被改动");
            }
            Console.WriteLine("通过：0.3.0 布局迁移、离线快搜、四种工具独立显示与移除、未连接时不启动灵犀。");
        }
    }
}

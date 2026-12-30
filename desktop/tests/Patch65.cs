using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace LingxiDesk
{
    internal static class Patch65
    {
        static void Check(bool success,string why)
        {
            if (!success) throw new InvalidOperationException("组件和设置测试失败，"+why);
        }

        static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }

        static void Scroll(ZoneWindow window,string output,string label)
        {
            var card=(Border)window.Content;
            LayoutTest.Render(card,350,label=="月历滚动" ? 390 : 230,Path.Combine(output,label+".png"));
            var view=Descendants<ScrollViewer>(card).First(v=>v.ScrollableHeight>0);
            var bar=(ScrollBar)view.Template.FindName("PART_VerticalScrollBar",view);
            var grip=bar.Template.FindName("Grip",bar) as Thumb;
            Check(grip!=null && bar.ActualWidth==13,label+"未使用分区滑块");
            var line=(Border)((Grid)VisualTreeHelper.GetChild(grip,0)).Children[0];
            double width=view.ViewportWidth;
            Check(line.ActualWidth==3,label+"常态宽度");
            bar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseEnterEvent});
            card.UpdateLayout();
            Check(line.ActualWidth==9 && width==view.ViewportWidth,label+"悬停时正文移位");
            bar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseLeaveEvent});
            view.ScrollToBottom();
            card.UpdateLayout();
            Check(line.ActualWidth==3 && view.VerticalOffset>0,label+"离开或滚动失败");
        }

        internal static void Run(string output,string path,string source)
        {
            // 用内存中的示例验证两种格式，不读取用户的订阅。
            var options=new Dictionary<string,string> {
                { "icsPath[0].path","https://example.invalid/demo.ics" },{ "icsPath[0].colour","red" },
                { "icsPath[1]","local.ics" },{ "customAnniversaries[0].name","示例" },
                { "customAnniversaries[0].date","05-01" }
            };
            Func<string,string> get=key=>options.ContainsKey(key) ? options[key] : "";
            var data=new AgendaData();
            var list=data.Sources(get,true);
            Check(list.Count==2 && list[0].Value=="red" && list[1].Key=="local.ics" && data.Events.Count==0,"公开版来源");
            Check(data.Sources(get,false).Count==2 && data.Events.Single().Title=="示例","农历定制版纪念日");
            string folder=Path.Combine(path,"分组设置");
            Directory.CreateDirectory(folder);
            var file=Path.Combine(folder,"layout.xml");
            const string old="<Layout><FormatVersion>11</FormatVersion><Widgets><Zone><Kind>calendar</Kind><Key>cal</Key><Title>月历</Title><FollowAgenda>true</FollowAgenda></Zone></Widgets></Layout>";
            File.WriteAllText(file,old);
            using (var c=new DeskController(folder,source))
            {
                c.Accept(DeskItems.Read(source),true);
                var calendar=c.Model.Widgets.Single();
                Check(c.Model.FormatVersion==13 && File.ReadAllText(file+".v064")==old &&
                    calendar.FollowAgenda && !calendar.PublicAgenda,"升级或旧月历来源发生变化");
                calendar.FollowAgenda=false;
                var menu=c.ZoneMenu(calendar,c.Home);
                Check(menu.Items.OfType<MenuItem>().Any(item=>(string)item.Header=="日程接入教程…"),"月历教程入口");
                var guide=DeskController.AgendaGuideContent(null,false);
                LayoutTest.Render(new Border { Background=Brushes.White,Child=guide },574,556,Path.Combine(output,"日程接入教程.png"));
                Check(Descendants<Button>(guide).Count(b=>(b.ToolTip as string ?? "").StartsWith("https://windhawk.net/"))==2,"官网或插件链接");
                string[] pages={ "桌面分区","桌面组件","摆放布局","极速搜索" };
                var root=c.Home.SettingsContent(null,0);
                foreach (string title in pages)
                {
                    LayoutTest.Render(root,714,486,Path.Combine(output,"设置-"+title+".png"));
                    Check(Descendants<TextBlock>(root).Count(t=>t.Text==title)==2,"设置导航 "+title);
                    if (title==pages.Last()) break;
                    string next=pages[Array.IndexOf(pages,title)+1];
                    Descendants<Button>(root).Single(b=>Descendants<TextBlock>(b).Any(t=>t.Text==next))
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                foreach (string label in new [] { "优先使用 Everything","仅使用内置引擎","自动识别" })
                {
                    var button=Descendants<Button>(root).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==label);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    root.UpdateLayout();
                    Check(c.Engine==(label=="自动识别" ? SearchMode.Auto :
                        label=="仅使用内置引擎" ? SearchMode.BuiltIn : SearchMode.PreferEverything),"设置未生效 "+label);
                }
                var start=new Point(16,16);
                var size=new Size(320,46);
                Check(ZoneCard.IsTitleTap(start,new Point(17,17),size) &&
                    !ZoneCard.IsTitleTap(start,new Point(24,16),size) &&
                    !ZoneCard.IsTitleTap(new Point(1,16),new Point(-1,16),size),"标题单击与拖动区分");
                var note=c.Model.AddWidget("note");
                note.Text=String.Join("\n",Enumerable.Range(1,35).Select(n=>"第 "+n+" 行便签"));
                c.Home.Switch(true);
                var content=(FrameworkElement)c.Home.Content;
                c.Home.Content=null;
                var preview=new Border { Background=View.Brush(View.Paper),Child=content };
                LayoutTest.Render(preview,976,710,Path.Combine(output,"组件中心新版.png"));
                Check(WidgetCatalog.All.All(w=>Descendants<TextBlock>(content).Any(t=>t.Text==w.Name)),"组件目录缺项");
                preview.Child=null;
                c.Home.Content=content;
                var todo=c.Model.AddWidget("todo");
                for(int i=1;i<=21;i++) todo.Tasks.Add(new DeskTask { Text="待办事项 "+i });
                c.ShowWidgetsOnly();
                Scroll(c.Windows[todo.Key],output,"长待办");
                Scroll(c.Windows[note.Key],output,"长便签");
                Scroll(c.Windows[calendar.Key],output,"月历滚动");
            }
            Console.WriteLine("通过：0.6.4 升级、月历来源与教程、四页设置导航、组件分组、编辑框与列表滑块。");
        }
    }
}

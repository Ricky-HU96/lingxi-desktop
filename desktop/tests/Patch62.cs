using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LingxiDesk
{
    internal static class Patch62
    {
        static void Check(bool ok,string message)
        {
            if (!ok) throw new InvalidOperationException("叠放测试失败，"+message);
        }

        static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }

        static void Click(FrameworkElement root,string label)
        {
            Find<Button>(root).Single(b=>AutomationProperties.GetName(b)==label)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void Overview(string output,string path,string source,int count)
        {
            using (var c=new DeskController(Path.Combine(path,"叠放"+count),source))
            {
                var layout=c.Model;
                layout.WidgetTheme=count==9 ? "night" : "mist";
                foreach (string kind in new [] { "todo","clock","note","calendar","search","weather","parcel","ocr","knowledge" }.Take(count))
                {
                    var item=layout.AddWidget(kind);
                    item.StackId="一组";
                    if (kind=="note") item.Text="周末计划\r\n\r\n去公园散步，带上相机。\r\n整理上次旅行的照片。";
                }
                var front=layout.Widgets[0];
                front.StackFront=true; front.Width=count==9 ? 370 : 340; front.Height=count==9 ? 380 : 300;
                foreach (var title in new [] { "整理资料","寄出包裹","预订车票","准备周会","阅读半小时","散步","超市采购","缴水费","归还图书","打印清单","记录开支" })
                    front.Tasks.Add(new DeskTask { Text=title });
                c.ShowWidgetsOnly();
                var win=c.Windows[front.Key];
                var root=(FrameworkElement)win.Content;
                int width=(int)front.Width,height=(int)front.Height;
                LayoutTest.Render(root,width,height,Path.Combine(output,"叠放待办.png"));
                var scroll=Find<ScrollViewer>(root).First(v=>v.ScrollableHeight>0);
                var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,0,-120) { RoutedEvent=Mouse.PreviewMouseWheelEvent };
                scroll.RaiseEvent(wheel);
                Check(!wheel.Handled && front.StackFront,"正文滚轮被拦截");
                wheel.RoutedEvent=Mouse.MouseWheelEvent;
                scroll.RaiseEvent(wheel);
                scroll.UpdateLayout();
                Check(scroll.VerticalOffset>0 && front.StackFront,"正文不能滚动");
                Click(win.TitleBar,"查看叠放组件");
                LayoutTest.Render(root,width,height,Path.Combine(output,"叠放总览"+count+".png"));
                Check(Find<Button>(root).Count(b=>AutomationProperties.GetName(b).StartsWith("切换到"))==count,"总览缺少成员");
                Click(root,"切换到便签");
                Check(layout.Widgets[2].StackFront && !Find<Button>(root).Any(b=>AutomationProperties.GetName(b)=="关闭总览"),"点击没有切换");
                c.Windows[layout.Widgets[2].Key].TitleBar.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,0,-120) { RoutedEvent=Mouse.PreviewMouseWheelEvent });
                Check(layout.Widgets[3].StackFront && root==win.Content && scroll.VerticalOffset>0,"滚轮切换重建了编辑窗口");
                if (count==9)
                {
                    var extra=layout.AddWidget("clock");
                    var box=PlacementGrid.Resolve(front);
                    bool full;
                    Check(!c.StackAt(extra,box,out full) && full && extra.StackId==null && layout.Members(front).Count==9,"第十个组件误入组");
                    extra.StackId="一组";
                    layout.NormalizeStacks();
                    Check(extra.StackId==null && !extra.Placed && layout.Members(front).Count==9 && layout.Widgets[3].StackFront,"旧版超限布局迁移失败");
                    extra.StackId="另一组"; extra.StackFront=true; extra.Left=10000;
                    layout.Widgets[8].StackId="另一组";
                    Check(!c.StackAt(extra,box,out full) && full && layout.Members(extra).Count==2 && layout.Members(front).Count==8,"合并超限破坏原有组");
                    layout.Widgets[8].StackId=null; layout.Widgets[8].Locked=true;
                    layout.NormalizeStacks();
                    Check(c.StackAt(extra,box) && layout.Members(extra).Count==9,"第九个组件无法入组");
                }
            }
        }

        internal static void Run(string output,string path,string source)
        {
            Overview(output,path,source,4);
            Overview(output,path,source,9);
            string folder=Path.Combine(path,"同名恢复");
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,"layout.xml");
            const string xml="<Layout><FormatVersion>8</FormatVersion></Layout>";
            File.WriteAllText(file,xml);
            using (var c=new DeskController(folder,source))
            {
                Check(File.ReadAllText(file+".v061")==xml,"没有保存升级副本");
                var original=c.Model.AddWidget("note"); original.Text="模拟旧内容";
                c.SavePreset("旧布局");
                c.HideWidget(original);
                var current=c.Model.AddWidget("note"); current.Text="保留内容";
                Check(current.Title==original.Title && !c.Model.NameTaken("便签",current),"已移除仍占用名称");
                c.RestoreWidget(original);
                Check(original.Title=="便签 2" && current.Title=="便签" && original.Text=="模拟旧内容","同名恢复覆盖或混淆内容");
                c.HideWidget(original);
                c.PurgeWidget(current);
                c.PurgeWidget(original);
                Check(c.Model.Widgets.Single()==current && c.Model.Presets.Single().Slots.All(s=>s.Key!=original.Key),"删除其他成员或模板残留");
                string xmlWarning;
                foreach (string p in new [] {file,file+".bak"})
                    Check(!File.ReadAllText(p).Contains(original.Key) && !File.ReadAllText(p).Contains("保留内容") && new LayoutFile(folder).Load(out xmlWarning).Widgets.Single().Text=="保留内容","删除没有持久化");
                while (c.CanUndo)
                {
                    c.Undo();
                    Check(!c.Model.Widgets.Any(w=>w.Key==original.Key),"撤销恢复了已删除组件");
                }
            }
            Console.WriteLine("通过：0.6.1 迁移、标题与正文滚轮、四张与九张总览、叠放上限、同名恢复、彻底删除及撤销隔离。");
        }
    }
}

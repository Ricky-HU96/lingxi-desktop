using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Collections.Generic;

namespace LingxiDesk
{
    internal static class Patch70
    {
        static IEnumerable<Button> Buttons(DependencyObject root)
        {
            if (root is Button) yield return (Button)root;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach (var b in Buttons(VisualTreeHelper.GetChild(root,i))) yield return b;
        }

        static void Click(FrameworkElement root,string label)
        {
            var button=Buttons(root).Single(x=>AutomationProperties.GetName(x)==label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            root.UpdateLayout();
        }

        static MenuItem Find(ItemsControl parent,string name)
        {
            return parent.Items.OfType<MenuItem>().Single(i=>i.Header as string==name);
        }

        static void Submenu(MenuItem item,string output,string label)
        {
            item.ApplyTemplate();
            var pop=(System.Windows.Controls.Primitives.Popup)item.Template.FindName("PART_Popup",item);
            var panel=(Border)pop.Child;
            panel.Measure(new Size(420,650));
            LayoutTest.Render(panel,(int)Math.Ceiling(panel.DesiredSize.Width),(int)Math.Ceiling(panel.DesiredSize.Height),
                Path.Combine(output,(RuntimeOptions.Dark ? "深色" : "浅色")+label+".png"));
            if (panel.ActualHeight<30 || panel.Background!=item.Background)
                throw new InvalidOperationException("子菜单背景错误 "+label);
            foreach (var choice in item.Items.OfType<MenuItem>())
            {
                if (choice.ActualHeight<=0 || choice.Foreground!=item.Foreground)
                    throw new InvalidOperationException("子菜单文字错误 "+label);
                var header=choice.Header as StackPanel;
                if (header!=null && header.Children.OfType<TextBlock>().Any(t=>t.Foreground!=choice.Foreground))
                    throw new InvalidOperationException("主题名称没有跟随菜单颜色");
            }
        }

        internal static void Menus(string output)
        {
            if (SystemParameters.HighContrast) return;
            var folder=Path.Combine(output,"隔离测试",Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            bool original=RuntimeOptions.Dark;
            using (var c=new DeskController(folder,folder))
            {
                var zone=c.Model.Create("常用应用");
                var widget=c.Model.AddWidget("note");
                foreach (bool dark in new [] { false,true })
                {
                    RuntimeOptions.Dark=dark;
                    foreach (var z in new [] { zone,widget })
                    {
                        string kind=z.IsWidget ? "组件" : "分区";
                        var menu=c.ZoneMenu(z,c.Home);
                        var bg=((SolidColorBrush)menu.Background).Color;
                        var fg=((SolidColorBrush)menu.Foreground).Color;
                        if ((dark ? fg.G-bg.G : bg.G-fg.G)<140) throw new InvalidOperationException("菜单对比度不足");
                        var check=View.Menu(menu,"已启用",null,true);
                        menu.Measure(new Size(400,700));
                        LayoutTest.Render(menu,Math.Max(245,(int)Math.Ceiling(menu.DesiredSize.Width)),(int)Math.Ceiling(menu.DesiredSize.Height),Path.Combine(output,(dark ? "深色":"浅色")+kind+"主菜单.png"));
                        var tile=check.Template.FindName("Check",check) as Border;
                        var mark=check.Template.FindName("Tick",check) as System.Windows.Shapes.Path;
                        if(tile==null || mark==null || tile.Visibility!=Visibility.Visible || ((SolidColorBrush)mark.Stroke).Color.G-((SolidColorBrush)tile.Background).Color.G<140)
                            throw new InvalidOperationException("菜单勾选标记对比度不足");
                        var style=Find(menu,"外观");
                        Submenu(style,output,kind+"外观");
                        Submenu(Find(style,kind+"主题"),output,kind+"主题菜单");
                        Submenu(Find(style,kind+"颜色"),output,kind+"颜色菜单");
                        Submenu(Find(style,"背景不透明度"),output,kind+"透明度菜单");
                        Submenu(Find(style,"低不透明度文字"),output,kind+"文字菜单");
                        if (z.IsWidget) Submenu(Find(menu,"便签字号"),output,"便签字号菜单");
                    }
                }
            }
            RuntimeOptions.Dark=original;
            Console.WriteLine("通过：深浅色分区、组件二三级菜单的背景和文字、主题名称、颜色、透明度及字号。");
        }

        internal static void Run(string output,string path,string source)
        {
            Menus(output);
            string folder=Path.Combine(path,"新版外观");
            Directory.CreateDirectory(folder);
            RuntimeOptions.Load(folder);
            RuntimeOptions.Follow=false;
            RuntimeOptions.Dark=false;
            RuntimeOptions.Reduce=true;
            RuntimeOptions.Mode=0;
            RuntimeOptions.Save();
            RuntimeOptions.Mode=2;
            RuntimeOptions.Reduce=false;
            RuntimeOptions.Load(folder);
            if (RuntimeOptions.Animate || !RuntimeOptions.Reduce || RuntimeOptions.Mode!=0 || RuntimeOptions.Dark)
                throw new InvalidOperationException("偏好未恢复");
            using (var c=new DeskController(folder,source))
            {
                c.Accept(DeskItems.Read(source),true);
                var main=(FrameworkElement)c.Home.Content;
                c.Home.Content=null;
                var wrap=new Border { Background=Fluent.Paper,Child=main };
                try
                {
                    LayoutTest.Render(wrap,1100,720,Path.Combine(output,"新版概览.png"));
                    Click(main,"主题外观");
                    Click(main,"深海");
                    Click(main,"组件主题");
                    Click(main,"素织");
                    if (c.Model.StyleId(false)!="glow" || c.Model.StyleId(true)!="linen")
                        throw new InvalidOperationException("两组主题互相影响");
                    Click(main,"分区主题");
                    LayoutTest.Render(wrap,1100,720,Path.Combine(output,"主题画廊.png"));
                    Click(main,"布局管理");
                    LayoutTest.Render(wrap,775,625,Path.Combine(output,"紧凑布局.png"));
                    Click(main,"桌面分区");
                    LayoutTest.Render(wrap,1100,720,Path.Combine(output,"新版分区.png"));
                    var options=c.Home.SettingsContent(null,4);
                    LayoutTest.Render(options,790,552,Path.Combine(output,"性能与资源.png"));
                    Click(options,"界面与动效");
                    Click(options,"已开启");
                    if (RuntimeOptions.Reduce) throw new InvalidOperationException("减少动画开关无效");
                }
                finally { wrap.Child=null; c.Home.Content=main; }
            }
            RuntimeOptions.Dark=true;
            using (var c=new DeskController(folder,source))
            {
                c.Accept(DeskItems.Read(source),true);
                c.Home.Switch(true);
                var main=(FrameworkElement)c.Home.Content;
                c.Home.Content=null;
                var wrap=new Border { Background=Fluent.Paper,Child=main };
                LayoutTest.Render(wrap,1100,720,Path.Combine(output,"深色组件中心.png"));
                Click(main,"主题外观");
                Click(main,"组件主题");
                LayoutTest.Render(wrap,1100,720,Path.Combine(output,"深色主题画廊.png"));
                wrap.Child=null; c.Home.Content=main;
            }
            var dialog=DeskController.ServiceWindow(null,"确认测试",460,340);
            var prompt=View.Confirmation(dialog,"取消后保留原来设置。","确认测试","确定","取消");
            WidgetPalette.Shell(prompt);
            LayoutTest.Render(new Border { Background=Fluent.Paper,Child=prompt },442,214,Path.Combine(output,"确认对话框.png"));
            if (!Buttons(prompt).Single(b=>b.IsDefault).IsCancel) throw new InvalidOperationException("确认默认选项不安全");
            dialog.Close();
            RuntimeOptions.Dark=false;
            RuntimeOptions.Mode=1;
            Console.WriteLine("通过：新版导航、窄屏、主题画廊、分区与组件独立切换、深浅外观、节能及减少动画偏好持久化。");
        }
    }
}

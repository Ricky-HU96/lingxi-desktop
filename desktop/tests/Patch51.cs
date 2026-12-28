using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LingxiDesk
{
    internal static class Patch51
    {
        static void Check(bool ok,string reason)
        {
            if (!ok) throw new InvalidOperationException("修订版测试失败，"+reason);
        }

        static MenuItem Option(ItemsControl control,string name)
        {
            return control.Items.OfType<MenuItem>().Single(m=>m.Header as string==name);
        }

        static void Click(ItemsControl control,string name)
        {
            Option(control,name).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        static void Place(FrameworkElement e,double w,double h)
        {
            e.Measure(new Size(w,h)); e.Arrange(new Rect(0,0,w,h)); e.UpdateLayout();
        }

        static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }

        static void Colors(DeskController desk,Zone zone,Zone note,string output)
        {
            var model=desk.Model;
            note.Theme="night";
            model.ApplyTheme("glow");
            Check(note.Theme=="night" && model.WidgetTheme=="glass","分区主题串到组件");
            zone.Theme="linen";
            model.ApplyTheme("glass",true);
            Check(note.Theme==null && zone.Theme=="linen" && model.Theme=="glow","组件主题串到分区");
            desk.Home.Switch(false);
            Click(Option(desk.Home.SettingsMenu(),"分区背景不透明度"),"10%");
            Check(model.Opacity==10 && model.WidgetOpacity==30,"分区不透明度串到组件");
            desk.Home.Switch(true);
            var win=new ZoneWindow(desk,note);
            foreach (var theme in Appearance.All)
            {
                note.Theme=theme.Id;
                foreach (int value in new [] {10,20,30,40,55,75,91,100})
                {
                    Click(Option(desk.Home.SettingsMenu(),"组件背景不透明度"),value+"%");
                    win.Bind(note);
                    var card=(Border)win.Content;
                    Check(model.Opacity==10 && Math.Abs(card.Background.Opacity*100-value)<.01 && card.Opacity==1,
                        "组件不透明度 "+theme.Name+" "+value);
                }
            }
            note.Theme="night";
            model.WidgetOpacity=20;
            var preview=ZoneCard.Build(desk,note,null);
            Place(preview,350,220);
            Check(((SolidColorBrush)Find<TextBlock>(preview).First(t=>t.Text==note.Text).Foreground).Color.R<100,
                "低不透明度夜幕预览在浅色面板上仍用浅色字");
            note.Theme=null;
            win.Dismiss();
            var sheet=new StackPanel();
            var wall=new DrawingGroup();
            byte[] pixels={16,16,16,0,245,245,245,0};
            wall.Children.Add(new ImageDrawing(BitmapSource.Create(2,1,96,96,PixelFormats.Bgr32,null,pixels,8),
                new Rect(-800,0,1600,300)));
            foreach (bool night in new [] {true,false})
            {
                double tone=WallpaperFrost.Brightness(wall,new Rect(night ? -720 : 10,10,640,260));
                Check((tone<50)==night,"副屏取色");
                var line=View.Row();
                line.Background=View.Brush(night ? "#101724" : "#EEF3FA");
                foreach (var z in new [] {zone,note})
                {
                    var panel=new ZoneWindow(desk,z);
                    var card=(Border)panel.Content;
                    panel.Content=null;
                    panel.Dismiss();
                    card.Margin=new Thickness(14); card.Width=350; card.Height=220;
                    line.Children.Add(card);
                    Place(line,756,248);
                    var theme=Appearance.For(model,z);
                    double alpha=model.Alpha(z.IsWidget)/100.0;
                    WidgetPalette.Contrast(card,theme,alpha,255-tone,null);
                    WidgetPalette.Contrast(card,theme,alpha,tone,null);
                    var fg=z.IsWidget ? Find<TextBox>(card).First().Foreground :
                        Find<TextBlock>(card).First(t=>t.Text==desk.In(zone)[0].Name).Foreground;
                    Check((((SolidColorBrush)fg).Color.R>200)==night,"正文未随壁纸亮度变化 "+z.Title);
                }
                sheet.Children.Add(line);
            }
            LayoutTest.Render(sheet,756,496,Path.Combine(output,"深浅壁纸对照.png"));
            Click(Option(desk.Home.SettingsMenu(),"低不透明度组件文字"),"浅色文字");
            Check(model.LowInk==null && model.WidgetLowInk=="light","手动字色互相影响");
            var manual=new ZoneWindow(desk,note);
            var edit=(Border)manual.Content;
            Place(edit,350,220);
            Check(((SolidColorBrush)Find<TextBox>(edit).First().Foreground).Color.R>200,"组件手动浅色文字未生效");
            manual.Dismiss();
            desk.Home.Switch(false);
        }

        static void Fit(DeskController desk,Zone z)
        {
            var model=desk.Model;
            Click(Option(desk.ZoneMenu(z,desk.Home),"按图标数量自适应大小"),"自动列数");
            Check(z.AutoFit && desk.In(z).Count==24,"自适应入口");
            foreach (int size in new [] {28,36,44,52})
            {
                model.Size=size;
                PanelLayout.Fit(z,24,size,1350,1080);
                var card=ZoneCard.Build(desk,z,null);
                Place(card,z.FitWidth,z.FitHeight);
                var scroll=(ScrollViewer)card.Tag;
                var wrap=(WrapPanel)scroll.Content;
                Check(scroll.ScrollableHeight==0 && z.FitHeight-wrap.ActualHeight<65 &&
                    wrap.Children.Count==24,"格子未装满或图标溢出 "+size);
            }
            model.Size=36;
            PanelLayout.Fit(z,500,36,400,290);
            Check(z.FitHeight<=290 && z.FitWidth<=400,"分区越界");
            desk.Update();
            double large=z.FitHeight;
            desk.MoveItems(desk.In(z).Skip(1).Select(i=>i.Id).ToArray(),null,null);
            Check(z.FitHeight<large && z.FitWidth==z.MinWidth && z.AutoFit,"移出图标未自动缩小");
            desk.ToggleFold(z);
            Check(PlacementGrid.Resolve(z).Height==48,"分区未收起");
            desk.ToggleFold(z);
            Check(PlacementGrid.Resolve(z).Height==z.FitHeight,"分区未恢复");
        }

        static void Stack(DeskController desk,Zone note)
        {
            var model=desk.Model;
            var todo=model.AddWidget("todo");
            var clock=model.AddWidget("clock");
            desk.ShowWidgetsOnly();
            var rect=PlacementGrid.Resolve(todo);
            Check(!desk.StackAt(note,new Rect(-20000,-20000,200,200)),"远离目标时误叠放");
            todo.Locked=true; clock.Locked=true;
            Check(!desk.StackAt(note,rect),"锁定后仍叠放");
            todo.Locked=false;
            Check(desk.StackAt(note,rect),"未叠放");
            clock.Locked=false;
            Check(desk.StackAt(clock,PlacementGrid.Resolve(note)),"未合并第三个");
            desk.Update();
            Check(model.Members(clock).Count==3 && clock.StackFront &&
                model.Widgets.Select(PlacementGrid.Resolve).Distinct().Count()==1,"叠放组尺寸");
            var win=desk.Windows[note.Key];
            var entry=win.Content;
            clock.Left=26; clock.Top=21; clock.Width=390; clock.Height=305;
            PanelLayout.Sync(model.Widgets);
            var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,0,-120) { RoutedEvent=Mouse.PreviewMouseWheelEvent };
            desk.Windows[clock.Key].TitleBar.RaiseEvent(wheel);
            Check(wheel.Handled && note.StackFront && clock.StackHidden,"向下滚轮循环");
            Check(new Rect(win.Left,win.Top,win.Width,win.Height)==PlacementGrid.Resolve(clock),
                "切换组件后未沿用叠放位置和尺寸");
            Check(desk.TurnStack(note,120) && clock.StackFront && entry==win.Content,"向上切换或编辑框重建");
            desk.ToggleFold(clock);
            Check(model.Widgets.All(w=>w.Fold),"叠放折叠不同步");
            desk.ToggleFold(clock);
            desk.SavePreset("三张叠放");
            Click(desk.ZoneMenu(clock,desk.Home),"移出叠放");
            Check(clock.StackId==null && model.Members(todo).Count==2,"移出组件失败");
            desk.HideWidget(todo);
            Check(note.StackId==null && todo.StackId==null,"单张组件残留叠放");
            desk.RestoreWidget(todo);
            desk.UsePreset(model.Presets.Single());
            Check(clock.StackFront && model.Members(clock).Count==3,"模板未恢复叠放");
            desk.TurnStack(clock,-120);
            Check(desk.Windows.Values.All(w=>!w.IsVisible),"意外显示真实窗口");
        }

        internal static void Run(string output,string path,string source,List<DeskItem> items)
        {
            var folder=Path.Combine(path,"第五版升级");
            Directory.CreateDirectory(folder);
            var file=Path.Combine(folder,"layout.xml");
            const string old="<Layout><FormatVersion>5</FormatVersion><Theme>glass</Theme><Opacity>30</Opacity>"+
                "<Widgets><Zone><Key>n</Key><Title>旅行备忘</Title><Kind>note</Kind><Text>周末去看海。&#10;记得带上相机和充电器。</Text></Zone></Widgets></Layout>";
            File.WriteAllText(file,old);
            using (var desk=new DeskController(folder,source))
            {
                var samples=Enumerable.Range(0,24).Select(i=>new DeskItem { Category="应用",Id="项目"+i,
                    Name=items[i%items.Count].Name,Icon=items[i%items.Count].Icon }).ToList();
                desk.Accept(samples,true);
                Check(File.ReadAllText(file+".v050")==old && desk.Model.WidgetTheme=="glass" &&
                    desk.Model.WidgetOpacity==30,"升级未保留原布局");
                var zone=desk.Model.Category("应用");
                var note=desk.Model.Widgets.Single();
                Colors(desk,zone,note,output);
                Fit(desk,zone);
                Stack(desk,note);
            }
            string warning;
            var current=new LayoutFile(folder).Load(out warning);
            Check(warning=="" && current.Widgets.Single(z=>z.StackFront).Text.Contains("带上相机") &&
                current.WidgetOpacity==20 && current.Opacity==10 && current.WidgetTheme=="glass" &&
                current.Theme=="glow" && current.Category("应用").AutoFit && current.WidgetLowInk=="light",
                "重启后布局、外观或文字丢失");
            Console.WriteLine("通过：0.5.0 迁移、两类外观、六主题八档组件背景、深浅壁纸、24 图标收放、折叠、三组件滚轮与叠放恢复。");
        }
    }
}

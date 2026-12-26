using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Threading.Tasks;
using System.Collections.Generic;
using Path = System.IO.Path;

namespace LingxiDesk
{
    internal static class GlassTest
    {
        static void Check(bool ok, string failure)
        {
            if (!ok) throw new InvalidOperationException("分区样式测试失败，" + failure);
        }

        static void Arrange(FrameworkElement element, double width, double height)
        {
            element.Measure(new Size(width,height));
            element.Arrange(new Rect(0,0,width,height));
            element.UpdateLayout();
        }

        static void Scroll(Border card, bool hover, int width, int height)
        {
            Arrange(card,width,height);
            var view = (ScrollViewer)card.Tag;
            var bar = (ScrollBar)view.Template.FindName("PART_VerticalScrollBar",view);
            Check(view.ScrollableHeight>0 && bar!=null && bar.ActualWidth==13,"滚动条热区不正确");
            var track = (Track)bar.Template.FindName("PART_Track",bar);
            var thumb = track.Thumb;
            var line = (Border)((Grid)VisualTreeHelper.GetChild(thumb,0)).Children[0];
            Check(line.ActualWidth==3 && thumb.ActualHeight>0,"初始滑块宽度");
            var wrap = (WrapPanel)view.Content;
            var positions = wrap.Children.Cast<Button>().Select(b=>b.TranslatePoint(new Point(),wrap)).ToArray();
            // 在离屏控件上发送鼠标进入和离开事件，不移动用户的指针。
            bar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseEnterEvent});
            Arrange(card,width,height);
            Check(line.ActualWidth==9 && bar.ActualWidth==13 &&
                wrap.Children.Cast<Button>().Select(b=>b.TranslatePoint(new Point(),wrap)).SequenceEqual(positions),
                "悬停宽度或图标重排");
            ScrollBar.PageDownCommand.Execute(null,track.IncreaseRepeatButton);
            Arrange(card,width,height);
            Check(view.VerticalOffset>0,"点击滚动条空白处未翻页");
            view.ScrollToBottom();
            Arrange(card,width,height);
            Check(view.VerticalOffset>0 && Math.Abs(view.VerticalOffset-bar.Value)<1,"滚动到底部或滑块同步");
            view.ScrollToTop();
            if (!hover)
                bar.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseLeaveEvent});
            Arrange(card,width,height);
            Check(view.VerticalOffset==0 && line.ActualWidth==(hover ? 9 : 3),"复原宽度和偏移量");
        }

        // 预览只使用人工绘制的景色和临时样例文件。
        static Grid Landscape()
        {
            var sky = new LinearGradientBrush { StartPoint=new Point(.25,0),EndPoint=new Point(.69,1) };
            sky.GradientStops.Add(new GradientStop(Color.FromRgb(88,155,210),0));
            sky.GradientStops.Add(new GradientStop(Color.FromRgb(187,212,230),.42));
            sky.GradientStops.Add(new GradientStop(Color.FromRgb(251,205,164),.71));
            var grid = new Grid { Background=sky, ClipToBounds=true };
            var plain = new Canvas();
            grid.Children.Add(plain);
            var sun = new Ellipse { Width=104,Height=104,Fill=View.Brush("#FFF3B2",.9) };
            Canvas.SetLeft(sun,504); Canvas.SetTop(sun,64); plain.Children.Add(sun);
            Action<string,string> hill = delegate(string path,string color) {
                plain.Children.Add(new System.Windows.Shapes.Path { Fill=View.Brush(color),Data=Geometry.Parse(path) });
            };
            hill("M 0 116 Q 122 55 295 156 T 691 135 T 900 118 V 350 H 0 Z","#748FB8");
            hill("M 0 230 Q 192 183 361 191 C 509 181 597 303 900 123 V 350 H 0 Z","#517C9B");
            hill("M 0 139 C 120 159 241 250 453 261 Q 715 279 900 195 V 350 H 0 Z","#306674");
            hill("M 0 228 C 165 275 309 294 422 288 Q 704 267 900 222 V 350 H 0 Z","#145662");
            return grid;
        }

        static ImageDrawing Soften(Grid sky)
        {
            var original=new RenderTargetBitmap(900,320,96,96,PixelFormats.Pbgra32);
            Arrange(sky,900,320);
            original.Render(sky);
            original.Freeze();
            var screen=new Rect(0,0,900,320);
            var drawing=Task.Run(delegate { return WallpaperFrost.Soften(original,screen,screen,4,0); }).GetAwaiter().GetResult();
            var bitmap=(BitmapSource)drawing.ImageSource;
            Check(bitmap.IsFrozen && bitmap.PixelWidth==225 && bitmap.PixelHeight==80,"后台缩图与冻结");
            var bytes=new byte[225*4*80];
            bitmap.CopyPixels(bytes,225*4,0);
            Check(bytes[0]>150 && bytes[(79*225+2)*4]<135,"模糊缓存颜色不符");
            var size=new Size(600,400);
            var secondary=new Rect(-600,0,600,320);
            var both=new Rect(-600,0,1500,320);
            Check(WallpaperFrost.Placement(size,secondary,both,0)==new Rect(-600,-40,600,400) &&
                WallpaperFrost.Placement(size,secondary,both,1)==new Rect(0,0,600,400) &&
                WallpaperFrost.Placement(size,secondary,both,2)==secondary &&
                WallpaperFrost.Placement(size,secondary,both,3)==new Rect(-540,0,480,320) &&
                WallpaperFrost.Placement(size,secondary,both,4)==new Rect(-600,-40,600,400) &&
                WallpaperFrost.Placement(size,secondary,both,5)==new Rect(-600,-340,1500,1000),"多屏壁纸显示方式");
            return drawing;
        }

        static void Backdrop(Border card,ImageDrawing drawing,Rect view)
        {
            var layer=GlassSurface.Backdrop(card);
            layer.Background=new DrawingBrush(drawing) { ViewboxUnits=BrushMappingMode.Absolute, Viewbox=view };
        }

        static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach(var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }

        static void Widgets(DeskController desk,string output)
        {
            var model=desk.Model; model.ApplyTheme("glass",true); model.WidgetOpacity=10;
            var note=model.AddWidget("note");
            note.Text="给明天的自己\n\n整理旅途中的照片，挑出最喜欢的三张。";
            var tasks=model.AddWidget("todo");
            tasks.Tasks.Add(new DeskTask { Text="导入相机里的照片",Done=true });
            tasks.Tasks.Add(new DeskTask { Text="整理旅行日记" });
            tasks.Tasks.Add(new DeskTask { Text="挑选相册封面" });
            var window=new ZoneWindow(desk,note);
            var before=window.Content;
            var menu=new ContextMenu();
            desk.FillThemes(menu,note);
            menu.Items.OfType<MenuItem>().Single(m=>System.Windows.Automation.AutomationProperties.GetName(m)=="夜幕")
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(Appearance.For(model,note).Dark && Appearance.For(model,tasks).Glass,"单独组件主题");
            window.Bind(note);
            var card=(Border)window.Content;
            Arrange(card,338,252);
            var field=Find<TextBox>(card).First();
            Check(card!=before && ((SolidColorBrush)field.Foreground).Color.R>220,"桌面便签未切换主题或文字不清晰");
            var entry=card;
            window.Bind(note);
            Check(window.Content==entry,"无变动却重建输入框");
            model.ApplyTheme("glass",true);
            window.Bind(note);
            Check(window.Content!=entry && note.Theme==null && Appearance.For(model,note).Glass,"统一应用时未清除组件单独主题");
            window.Dismiss();
            foreach (var style in new [] { "night","glass" })
            {
                model.ApplyTheme(style,true);
                model.WidgetOpacity=style=="night" ? 91 : 10;
                foreach (var kind in WidgetCatalog.All)
                {
                    var widget=new Zone { Kind=kind.Kind,Title=kind.Name,Key=Guid.NewGuid().ToString("N") };
                    var sample=ZoneCard.Build(desk,widget,null);
                    Arrange(sample,392,315);
                    Check(Appearance.For(model,widget).Id==style,"组件主题不一致 "+widget.Title);
                    foreach (var input in Find<TextBox>(sample))
                        Check((((SolidColorBrush)input.Foreground).Color.R>220)==(style=="night"),"输入颜色 "+widget.Title);
                }
                var frame=Landscape();
                var drawing=Soften(frame);
                var row=View.Row(); row.HorizontalAlignment=HorizontalAlignment.Center;
                int index=0;
                foreach (var widget in new [] { note,tasks })
                {
                    var preview=ZoneCard.Build(desk,widget,null);
                    preview.Width=410; preview.Height=212; preview.Margin=new Thickness(10,0,10,0);
                    if (style=="glass") Backdrop(preview,drawing,new Rect(30+index*430,54,410,212));
                    row.Children.Add(preview);
                    index++;
                }
                frame.Children.Add(row);
                LayoutTest.Render(frame,900,320,Path.Combine(output,style=="night" ? "夜幕组件预览.png" : "磨砂组件预览.png"));
            }
        }

        static void LowOpacity(DeskController c,Zone docs,string output)
        {
            var sheet=new StackPanel();
            var choices=Appearance.All;
            for (int offset=0;offset<choices.Length;offset+=3)
            {
                var sky=Landscape();
                sky.Width=900; sky.Height=242;
                var row=View.Row(); row.HorizontalAlignment=HorizontalAlignment.Center;
                foreach (var theme in choices.Skip(offset).Take(3))
                {
                    var zone=docs.Copy(); zone.Theme=theme.Id; zone.Title=theme.Name+"   10%";
                    var card=ZoneCard.Build(c,zone,null);
                    card.Width=280; card.Height=202; card.Margin=new Thickness(7,0,7,0);
                    row.Children.Add(card);
                }
                sky.Children.Add(row);
                sheet.Children.Add(sky);
            }
            LayoutTest.Render(sheet,900,484,Path.Combine(output,"六种主题低不透明度.png"));
        }

        internal static void Run(string output)
        {
            string root = Path.Combine(output,"隔离测试",Guid.NewGuid().ToString("N"));
            string source = Path.Combine(root,"图标"), data=Path.Combine(root,"布局");
            Directory.CreateDirectory(source);
            foreach (var file in new [] { "合同.docx", "计划.xlsx", "交接.txt", "方案.docx", "报价.xlsx",
                "日程.xlsx","会议.docx","需求.txt","排期.xlsx","清单.txt","预算.xlsx","协议.docx","备忘.txt",
                "雪山.png","瀑布.jpg","大海.png","星空.jpg","沙漠.png","草原.jpg","峡谷.png","灯塔.jpg",
                "晚霞.png","碧海.jpg","山林.png","云海.jpg","溪流.png","日落.jpg","朝霞.png","树影.jpg" })
                File.WriteAllText(Path.Combine(source,file),"样例");
            using (var c=new DeskController(data,source))
            {
                c.Accept(DeskItems.Read(source),true);
                var menu=new ContextMenu();
                c.FillThemes(menu,null);
                var choose=menu.Items.OfType<MenuItem>().Single(m=>
                    System.Windows.Automation.AutomationProperties.GetName(m)=="液态玻璃");
                choose.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                var docs = c.Model.Category("文档");
                var images = c.Model.Category("图片");
                Check(c.Model.Theme=="glass" && Appearance.For(c.Model,docs).Glass,"全局设置");
                c.Model.Opacity=55;
                docs.Title="项目资料"; images.Title="设计素材";
                var left=ZoneCard.Build(c,docs,null); var right=ZoneCard.Build(c,images,null);
                Scroll(left,false,410,204); Scroll(right,true,410,204);
                var grid=Landscape();
                var softened=Soften(grid);
                Backdrop(left,softened,new Rect(30,58,410,204));
                Backdrop(right,softened,new Rect(460,58,410,204));
                var row=View.Row(); row.HorizontalAlignment=HorizontalAlignment.Center;
                foreach (var card in new [] { left,right })
                {
                    card.Width=410; card.Height=204; card.Margin=new Thickness(10,0,10,0);
                    row.Children.Add(card);
                }
                grid.Children.Add(row);
                LayoutTest.Render(grid,900,320,Path.Combine(output,"液态玻璃预览.png"));
                c.Model.Opacity=10;
                LowOpacity(c,docs,output);
                foreach (var style in Appearance.All)
                {
                    docs.Theme=style.Id;
                    foreach (int opacity in new [] { 10,20,30,40,55,75,91,100 })
                    {
                        c.Model.Opacity=opacity;
                        var panel=ZoneCard.Build(c,docs,null);
                        Arrange(panel,340,204);
                        Check(Find<TextBlock>(panel).All(t=>t.Background==null || t.Background==Brushes.Transparent),
                            style.Name+" 在 "+opacity+"% 时仍有文字底板");
                    }
                    c.Model.Opacity=10;
                    var sample=ZoneCard.Build(c,docs,null);
                    Check(Math.Abs(sample.Background.Opacity-.1)<.001 && sample.Opacity==1,"底色和图标透明度 "+style.Name);
                    Scroll(sample,false,212,132);
                    Scroll(sample,false,528,223);
                    var tile = (Button)((WrapPanel)((ScrollViewer)sample.Tag).Content).Children[0];
                    var label = (TextBlock)((StackPanel)tile.Content).Children[1];
                    c.Pick(((DeskItem)tile.Tag).Id,docs,false,false);
                    Check(label.Background==Brushes.Transparent && label.Effect==null &&
                        tile.Background!=Brushes.Transparent,"选中图标应仅高亮整项");
                    c.ClearPicks();
                    Check(label.Background==Brushes.Transparent && tile.Background==Brushes.Transparent &&
                        (style.Glass || label.Effect!=null),"清除选择后文字底色或阴影异常");
                }
                docs.Theme=null;
                Widgets(c,output);
                c.Model.Validate();
                Check(c.Model.Opacity==10,"低不透明度被错误抬高");
                Check(!c.Home.IsVisible && c.Windows.Count==0 && !c.Active,"测试不应启用桌面");
            }
            string warning;
            var loaded=new LayoutFile(data).Load(out warning);
            Check(warning=="" && loaded.Opacity==10 && loaded.Theme=="glass","重载低不透明度或液态玻璃");
            Console.WriteLine("通过：六种主题八档透明度均无文字底板、选中与取消、磨砂与多屏定位、组件主题、滚动条及图标无重排。");
        }
    }
}

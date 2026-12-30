using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace LingxiDesk
{
    // 标题与正文共用整面的磨砂和透光层，保持所有图标及文字的透明背景。
    internal static class GlassSurface
    {
        static Color Tone(string hex, byte alpha)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            c.A = alpha;
            return c;
        }

        internal static Brush Fill(int tint, double opacity)
        {
            var fill = new LinearGradientBrush { StartPoint=new Point(.14,0), EndPoint=new Point(.87,1),Opacity=opacity };
            fill.GradientStops.Add(new GradientStop(Tone("#E9FAFF",188),0));
            fill.GradientStops.Add(new GradientStop(Tone(View.Tints[tint],124),.36));
            fill.GradientStops.Add(new GradientStop(Tone("#F9FEFF",58),.66));
            fill.GradientStops.Add(new GradientStop(Tone("#B3DCEF",131),1));
            fill.Freeze();
            return fill;
        }

        static void Layer(Grid grid, Brush fill, Brush line, double width, double radius)
        {
            grid.Children.Add(new Border { CornerRadius=new CornerRadius(radius), Background=fill,
                BorderBrush=line,BorderThickness=new Thickness(width),IsHitTestVisible=false });
        }

        // 静态细颗粒只生成一次，避免桌面静止时持续计算。以透明像素覆盖，保留壁纸的颜色。
        static Brush Grain()
        {
            const int size=96;
            var pixels=new byte[size*size*4];
            var random=new Random(53);
            for (int i=0;i<pixels.Length;i+=4)
            {
                byte tone=(byte)(random.Next(2)==0 ? 21 : 255);
                pixels[i]=pixels[i+1]=pixels[i+2]=tone;
                pixels[i+3]=(byte)random.Next(1,12);
            }
            var source=BitmapSource.Create(size,size,96,96,PixelFormats.Bgra32,null,pixels,size*4);
            source.Freeze();
            var grain=new ImageBrush(source) { TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,
                Viewport=new Rect(0,0,size,size) };
            grain.Freeze();
            return grain;
        }
        static readonly Brush Noise=Grain();

        // 将材质放到真实壁纸层之上。主面板和菜单预览不会读取系统壁纸。
        internal static Border Backdrop(Border frame)
        {
            var grid=(Grid)frame.Child;
            var inner=new CornerRadius(frame.CornerRadius.TopLeft-frame.BorderThickness.Left);
            var wallpaper=new Border { CornerRadius=inner, IsHitTestVisible=false };
            grid.Children.Insert(0,wallpaper);
            grid.Children.Insert(1,new Border { Background=frame.Background, CornerRadius=inner, IsHitTestVisible=false });
            frame.Background=Brushes.Transparent;
            return wallpaper;
        }

        // 彩色渐变约有一半覆盖率，叠加柔雾后共同决定文字所处的底色。
        static double Haze(double opacity) { return .32*opacity; }
        internal static double Cover(double opacity) { return 1-(1-Haze(opacity))*(1-.5*opacity); }

        internal static void Decorate(Border frame, Grid grid, int tint, double opacity, double radius, bool interactive)
        {
            frame.CornerRadius=new CornerRadius(radius);
            double inner=radius-frame.BorderThickness.Left;
            var rim=new LinearGradientBrush { StartPoint=new Point(.02,0), EndPoint=new Point(.98,1) };
            rim.GradientStops.Add(new GradientStop(Colors.White,0));
            rim.GradientStops.Add(new GradientStop(Tone("#FFFFFF",132),.29));
            rim.GradientStops.Add(new GradientStop(Tone(View.Colors[tint],74),.53));
            rim.GradientStops.Add(new GradientStop(Tone("#FFFFFF",228),.84));
            rim.GradientStops.Add(new GradientStop(Tone("#FFFFFF",132),1));
            rim.Freeze();
            frame.BorderBrush=rim;
            if (opacity<=0) return;
            Layer(grid,View.Brush("#F0F8FF",Haze(opacity)),null,0,inner);
            Layer(grid,Noise,null,0,inner);
            ((Border)grid.Children[grid.Children.Count-1]).Opacity=opacity;

            var shade=new RadialGradientBrush { Center=new Point(.11,1.28), GradientOrigin=new Point(.11,1.28),
                RadiusX=.86,RadiusY=.72, Opacity=opacity };
            shade.GradientStops.Add(new GradientStop(Tone(View.Colors[tint],64),0));
            shade.GradientStops.Add(new GradientStop(Tone(View.Colors[tint],0),1));
            shade.Freeze();
            var lip=new LinearGradientBrush { StartPoint=new Point(.6,0),EndPoint=new Point(.41,1) };
            lip.GradientStops.Add(new GradientStop(Tone("#FFFFFF",210),0));
            lip.GradientStops.Add(new GradientStop(Tone("#FFFFFF",0),.24));
            lip.GradientStops.Add(new GradientStop(Tone(View.Colors[tint],0),.58));
            lip.GradientStops.Add(new GradientStop(Tone(View.Colors[tint],36),1));
            lip.Freeze();
            Layer(grid,shade,lip,2,inner);
            var edge=new LinearGradientBrush { StartPoint=new Point(.19,1), EndPoint=new Point(.83,0) };
            edge.GradientStops.Add(new GradientStop(Tone("#A3DFFF",188),0));
            edge.GradientStops.Add(new GradientStop(Tone("#FFFFFF",0),.24));
            edge.GradientStops.Add(new GradientStop(Tone("#FFFFFF",0),.76));
            edge.GradientStops.Add(new GradientStop(Tone("#FFFFFF",132),1));
            edge.Freeze();
            Layer(grid,null,edge,1,inner);

            var glint = new RadialGradientBrush { RadiusX=.55, RadiusY=.95,Opacity=opacity };
            var initial=new Point(.86,-.08);
            glint.Center = glint.GradientOrigin = initial;
            glint.GradientStops.Add(new GradientStop(Tone("#FFFFFF",142),0));
            glint.GradientStops.Add(new GradientStop(Tone("#FFFFFF",0),1));
            Layer(grid,glint,null,0,inner);
            // 仅指针移动时更新反光位置，桌面空闲时不持续绘制。
            if (!interactive || SystemParameters.HighContrast || !RuntimeOptions.Animate || RuntimeOptions.Mode==0) return;
            frame.MouseMove += delegate(object sender, MouseEventArgs e) {
                if (frame.ActualWidth <= 0 || frame.ActualHeight <= 0) return;
                var p=e.GetPosition(frame);
                var next=new Point(.06+.88*p.X/frame.ActualWidth,.58*p.Y/frame.ActualHeight-.07);
                if ((glint.Center-next).LengthSquared>.0002)
                    glint.Center = glint.GradientOrigin = next;
            };
            frame.MouseLeave += delegate { glint.Center = glint.GradientOrigin = initial; };
        }

        static DropShadowEffect Glow(Color color)
        {
            var shadow = new DropShadowEffect { Color=color, ShadowDepth=0, BlurRadius=3, Opacity=1 };
            shadow.Freeze();
            return shadow;
        }
        internal static readonly object ShadowKey=new object();
        internal static readonly DropShadowEffect Light = Glow(Colors.White), Dark = Glow(Color.FromRgb(4,12,24));

        internal static void Protect(TextBlock text, Appearance theme, double opacity, Button tile=null)
        {
            // 统一保持字底透明。仅沿笔画添加反差阴影，不改变标签占用的空间。
            text.Background=Brushes.Transparent;
            if (opacity>=.65) return;
            if (tile==null) { text.SetResourceReference(UIElement.EffectProperty,ShadowKey); return; }
            // 高亮整个图标时无需再为文字加阴影，取消选择会自动恢复。
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(UIElement.EffectProperty,new DynamicResourceExtension(ShadowKey)));
            var selected = new DataTrigger { Binding=new Binding { Source=tile,Path=new PropertyPath(AutomationProperties.ItemStatusProperty) },Value="已选择" };
            selected.Setters.Add(new Setter(UIElement.EffectProperty,null));
            style.Triggers.Add(selected);
            text.Style=style;
        }
    }
}

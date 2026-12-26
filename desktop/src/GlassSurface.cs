using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace LingxiDesk
{
    // 只在分区背景绘制透光层。窗口保留原有透明通道，不读取壁纸，也不捕获其他窗口。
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
            fill.GradientStops.Add(new GradientStop(Tone("#FFFFFF",213),0));
            fill.GradientStops.Add(new GradientStop(Tone(View.Tints[tint],159),.36));
            fill.GradientStops.Add(new GradientStop(Tone("#F9FEFF",112),.66));
            fill.GradientStops.Add(new GradientStop(Tone(View.Tints[tint],191),1));
            fill.Freeze();
            return fill;
        }

        static void Layer(Grid grid, Brush fill, Brush line, double width, double radius)
        {
            grid.Children.Add(new Border { CornerRadius=new CornerRadius(radius), Background=fill,
                BorderBrush=line,BorderThickness=new Thickness(width),IsHitTestVisible=false });
        }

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

            var shade=new RadialGradientBrush { Center=new Point(.11,1.28), GradientOrigin=new Point(.11,1.28),
                RadiusX=.86,RadiusY=.72, Opacity=opacity };
            shade.GradientStops.Add(new GradientStop(Tone(View.Colors[tint],85),0));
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
            edge.GradientStops.Add(new GradientStop(Tone("#DBF6FF",152),0));
            edge.GradientStops.Add(new GradientStop(Tone("#FFFFFF",0),.24));
            edge.GradientStops.Add(new GradientStop(Tone("#FFFFFF",0),.76));
            edge.GradientStops.Add(new GradientStop(Tone("#FFFFFF",132),1));
            edge.Freeze();
            Layer(grid,null,edge,1,inner);

            var glint = new RadialGradientBrush { RadiusX=.55, RadiusY=.95,Opacity=opacity };
            var initial=new Point(.86,-.08);
            glint.Center = glint.GradientOrigin = initial;
            glint.GradientStops.Add(new GradientStop(Tone("#FFFFFF",154),0));
            glint.GradientStops.Add(new GradientStop(Tone("#FFFFFF",0),1));
            Layer(grid,glint,null,0,inner);
            // 仅指针移动时更新反光位置，桌面空闲时不持续绘制。
            if (!interactive || SystemParameters.HighContrast || !SystemParameters.ClientAreaAnimation) return;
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
            var shadow = new DropShadowEffect { Color=color, ShadowDepth=0, BlurRadius=4, Opacity=1 };
            shadow.Freeze();
            return shadow;
        }
        static readonly DropShadowEffect Light = Glow(Colors.White), Dark = Glow(Color.FromRgb(4,12,24));

        // 在极浅底色上单独衬托文字，避免把整张背景重新变成不透明色块。
        static Brush Plate(bool dark)
        {
            var fill=View.Brush(dark ? "#12243B" : "#FFFFFF",.74);
            var plate=new DrawingBrush(new GeometryDrawing(fill,null,new RectangleGeometry(new Rect(0,0,60,18),4,4)));
            plate.Freeze();
            return plate;
        }
        static readonly Brush LightPlate = Plate(false), DarkPlate = Plate(true);

        internal static void Protect(TextBlock text, Appearance theme, double opacity, Button tile=null)
        {
            if (opacity > .4)
            {
                if (opacity < .65 || theme.Glass) text.Effect = theme.Dark ? Dark : Light;
                return;
            }
            text.Padding = new Thickness(2,0,2,0);
            var plate = theme.Dark ? DarkPlate : LightPlate;
            if (tile==null) { text.Background=plate; return; }
            // 选中后图标已有浅蓝色底，移除深色衬底以匹配选择时的文字颜色。
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.BackgroundProperty,plate));
            var selected = new DataTrigger { Binding=new Binding { Source=tile,Path=new PropertyPath(AutomationProperties.ItemStatusProperty) },Value="已选择" };
            selected.Setters.Add(new Setter(TextBlock.BackgroundProperty,Brushes.Transparent));
            style.Triggers.Add(selected);
            text.Style=style;
        }
    }
}

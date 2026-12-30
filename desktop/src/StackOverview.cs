using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LingxiDesk
{
    internal sealed partial class ZoneWindow
    {
        internal Border TitleBar { get; private set; }
        Border overview;
        internal void CloseOverview()
        {
            if (overview==null) return;
            ((Grid)overview.Parent).Children.Remove(overview);
            overview=null;
        }

        // 仅在打开总览时缩绘现有组件，不创建新的编辑器、网络请求或磁盘截图。
        ImageSource Thumbnail()
        {
            var surface=(Border)Content;
            if (!surface.IsArrangeValid || surface.ActualWidth<1)
            {
                var bounds=PlacementGrid.Resolve(zone);
                surface.Measure(bounds.Size);
                surface.Arrange(new Rect(bounds.Size));
                surface.UpdateLayout();
            }
            double w=surface.ActualWidth, h=surface.ActualHeight-48;
            if (w<1 || h<1) return null;
            double scale=Math.Min(1,Math.Min(360/w,260/h));
            var image=new RenderTargetBitmap(Math.Max(1,(int)(w*scale)),Math.Max(1,(int)(h*scale)),96,96,PixelFormats.Pbgra32);
            var drawing=new DrawingVisual();
            using (var ctx=drawing.RenderOpen())
            {
                var brush=new VisualBrush(surface) { AutoLayoutContent=false, ViewboxUnits=BrushMappingMode.Absolute,
                    Viewbox=new Rect(0,47,w,h), Stretch=Stretch.Fill };
                ctx.DrawRectangle(brush,null,new Rect(0,0,image.PixelWidth,image.PixelHeight));
            }
            image.Render(drawing);
            image.Freeze();
            return image;
        }

        internal void OpenOverview()
        {
            if (overview!=null || zone.StackId==null || zone.StackHidden || modifying) return;
            if (zone.Fold) controller.ToggleFold(zone);
            var members=controller.Model.Members(zone);
            if (members.Count<2) return;
            var grid=(Grid)((Border)Content).Child;
            bool dark=Appearance.For(controller.Model,zone).Dark;
            var panel=new DockPanel { Margin=new Thickness(7,0,7,7) };
            var bar=View.Docked(panel,new DockPanel { Height=37, Margin=new Thickness(6,0,2,0), Background=Brushes.Transparent },Dock.Top);
            bar.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e) {
                if (Keyboard.Modifiers!=ModifierKeys.None || e.Delta==0) return;
                CloseOverview();
                e.Handled=controller.TurnStack(zone,e.Delta);
            };
            View.Docked(bar,View.Tool("\uE711","关闭总览",CloseOverview),Dock.Right);
            View.Docked(bar,View.Symbol("\uECAA",15,View.Blue)).Margin=new Thickness(0,0,7,0);
            View.Docked(bar,View.Text("叠放组件",14,View.Ink,true));
            bar.Children.Add(new TextBlock { Text="  "+members.Count+" / "+Layout.StackLimit,FontSize=12,Foreground=View.Brush(dark ? "#C2D3E5" : View.Muted),
                VerticalAlignment=VerticalAlignment.Center });
            var tiles=new UniformGrid { Columns=members.Count<=4 ? 2 : 3 };
            panel.Children.Add(tiles);
            Button current=null;
            foreach (var item in members)
            {
                var member=item;
                var tile=View.Button("切换到"+member.Title,null,delegate {
                    CloseOverview();
                    controller.SwitchStack(zone,member);
                },false,true);
                if (member==zone) current=tile;
                tile.Content=null;
                tile.ToolTip=member.Title+(member.City!=null ? " · "+member.City.Name : "");
                tile.Margin=new Thickness(3);
                tile.Padding=new Thickness(0);
                tile.MinHeight=0;
                tile.BorderThickness=new Thickness(0);
                var card=new DockPanel { Margin=new Thickness(5,2,5,4) };
                var row=View.Docked(card,new DockPanel { Height=22 },Dock.Top);
                View.Docked(row,View.Symbol(WidgetCatalog.Get(member.Kind).Icon,12,View.Colors[member.Tint])).Margin=new Thickness(1,0,4,0);
                if (member==zone) View.Docked(row,View.Symbol("\uE73E",11,View.Blue),Dock.Right);
                row.Children.Add(View.Text(member.Title,12,View.Ink,true));
                ZoneWindow source;
                ImageSource preview=controller.Windows.TryGetValue(member.Key,out source) ? source.Thumbnail() : null;
                var picture=new Image { Source=preview,Stretch=Stretch.Uniform,IsHitTestVisible=false };
                RenderOptions.SetBitmapScalingMode(picture,BitmapScalingMode.HighQuality);
                card.Children.Add(picture);
                var frame=new Border { BorderThickness=new Thickness(member==zone ? 2 : 1), CornerRadius=new CornerRadius(9),
                    BorderBrush=View.Brush(member==zone ? dark ? "#85C8FF" : View.Blue : dark ? "#485D75" : "#D4DFEB"),
                    Background=View.Brush(dark ? "#30455F" : "#FFFFFF"), Child=card, IsHitTestVisible=false };
                var cell=new Grid();
                frame.Margin=new Thickness(3);
                cell.Children.Add(frame);
                cell.Children.Add(tile);
                tiles.Children.Add(cell);
            }
            overview=new Border { CornerRadius=new CornerRadius(13),Background=View.Brush(dark ? "#1D2E44" : "#F0F5FB"), Child=panel };
            WidgetPalette.Install(overview,Appearance.All.First(t=>t.Id==(dark ? "night" : "glass")));
            grid.Children.Add(overview);
            if (IsVisible) Fluent.Enter(overview);
            KeyboardNavigation.SetTabNavigation(overview,KeyboardNavigationMode.Cycle);
            if (controller.TestFolder==null && current!=null) current.Focus();
        }
    }
}

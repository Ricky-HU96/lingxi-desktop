using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;

namespace LingxiDesk
{
    // 滑块始终占据完整热区。只调整内部色条宽度，避免悬停时引起图标换行。
    internal static class GlassScroll
    {
        static readonly ControlTemplate Skin = (ControlTemplate)XamlReader.Parse(@"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
  <ControlTemplate.Resources>
    <ControlTemplate x:Key='Page' TargetType='RepeatButton'>
      <Border Background='Transparent'/>
    </ControlTemplate>
  </ControlTemplate.Resources>
  <Grid Background='Transparent'>
    <Border x:Name='Rail' Width='11' CornerRadius='5.5' Opacity='0' Background='{TemplateBinding Foreground}'/>
    <Track x:Name='PART_Track' IsDirectionReversed='True' Orientation='Vertical'>
      <Track.DecreaseRepeatButton>
        <RepeatButton Focusable='False' Command='{x:Static ScrollBar.PageUpCommand}' Template='{StaticResource Page}'/>
      </Track.DecreaseRepeatButton>
      <Track.Thumb>
        <Thumb x:Name='Grip' Foreground='{TemplateBinding Foreground}' Background='{TemplateBinding Background}' Padding='5,1' Opacity='0.6'>
          <Thumb.Template>
            <ControlTemplate TargetType='Thumb'>
              <Grid Background='Transparent'>
                <Border Background='{TemplateBinding Foreground}' CornerRadius='5' Margin='{TemplateBinding Padding}'>
                  <Border BorderBrush='{TemplateBinding Background}' BorderThickness='1' CornerRadius='5' Margin='-1'/>
                </Border>
              </Grid>
            </ControlTemplate>
          </Thumb.Template>
        </Thumb>
      </Track.Thumb>
      <Track.IncreaseRepeatButton>
        <RepeatButton Focusable='False' Command='{x:Static ScrollBar.PageDownCommand}' Template='{StaticResource Page}'/>
      </Track.IncreaseRepeatButton>
    </Track>
  </Grid>
</ControlTemplate>");

        internal static void Apply(FrameworkElement viewer, bool dark, bool reserveCorner, bool outline)
        {
            var style = new Style(typeof(ScrollBar));
            var vertical=new Trigger { Property=ScrollBar.OrientationProperty, Value=Orientation.Vertical };
            vertical.Setters.Add(new Setter(FrameworkElement.WidthProperty,13.0));
            vertical.Setters.Add(new Setter(FrameworkElement.MinWidthProperty,0.0));
            vertical.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(0,0,0,reserveCorner ? 12 : 0)));
            vertical.Setters.Add(new Setter(Control.ForegroundProperty,View.Brush(dark ? "#F1F7FF" : "#344E6A")));
            vertical.Setters.Add(new Setter(Control.BackgroundProperty,View.Brush(dark ? "#12243B" : "#FFFFFF",outline ? .9 : 0)));
            vertical.Setters.Add(new Setter(Control.TemplateProperty,Skin));
            style.Triggers.Add(vertical);
            style.Setters.Add(new EventSetter(Mouse.MouseEnterEvent,new MouseEventHandler(
                delegate(object sender, MouseEventArgs e) { Highlight((ScrollBar)sender,true); })));
            style.Setters.Add(new EventSetter(Mouse.MouseLeaveEvent,new MouseEventHandler(
                delegate(object sender, MouseEventArgs e) { Highlight((ScrollBar)sender,false); })));
            style.Setters.Add(new EventSetter(Thumb.DragCompletedEvent,new DragCompletedEventHandler(
                delegate(object sender, DragCompletedEventArgs e) {
                    var bar = (ScrollBar)sender;
                    Highlight(bar,bar.IsMouseOver);
                })) { HandledEventsToo=true });
            viewer.Resources[typeof(ScrollBar)]=style;
        }

        static void Highlight(ScrollBar bar,bool hover)
        {
            if (bar.Orientation!=Orientation.Vertical || bar.Template==null) return;
            var thumb = bar.Template.FindName("Grip",bar) as Thumb;
            if (thumb == null) return;
            bool wide = hover || thumb.IsDragging;
            thumb.Padding = new Thickness(wide ? 2 : 5,1,wide ? 2 : 5,1);
            thumb.Opacity = wide ? .95 : .6;
            ((Border)bar.Template.FindName("Rail",bar)).Opacity = wide ? .12 : 0;
        }
    }
}

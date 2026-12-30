using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace LingxiDesk
{
    internal static class Fluent
    {
        internal static Brush Paper { get { return View.Brush(RuntimeOptions.Dark ? "#202020" : "#F3F3F3"); } }
        internal static Brush Card { get { return View.Brush(RuntimeOptions.Dark ? "#303030" : "#FDFDFD"); } }
        internal static Brush Edge { get { return View.Brush(RuntimeOptions.Dark ? "#22FFFFFF" : "#18000000"); } }
        internal static Brush Active { get { return View.Brush(RuntimeOptions.Dark ? "#1FFFFFFF" : "#10000000"); } }
        internal static Brush Accent
        {
            get
            {
                Color c=SystemParameters.WindowGlassColor;
                double y=.2126*c.R+.7152*c.G+.0722*c.B;
                if (y<28 || c.A==0) return View.Brush("#0067C0");
                double f=Math.Min(1,111/Math.Max(y,1));
                var brush=new SolidColorBrush(Color.FromRgb((byte)(f*c.R),(byte)(f*c.G),(byte)(f*c.B)));
                brush.Freeze();
                return brush;
            }
        }

        internal static readonly ControlTemplate SliderSkin=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>
 <ControlTemplate.Resources>
  <ControlTemplate x:Key='Segment' TargetType='RepeatButton'>
   <Grid Background='Transparent'><Border CornerRadius='2' Background='{TemplateBinding Background}' Height='4'/></Grid>
  </ControlTemplate>
 </ControlTemplate.Resources>
 <Grid Height='28' Background='Transparent'>
  <Track x:Name='PART_Track' VerticalAlignment='Center'>
   <Track.DecreaseRepeatButton>
    <RepeatButton Command='{x:Static Slider.DecreaseLarge}' Background='{TemplateBinding Foreground}' Template='{StaticResource Segment}' Focusable='False'/>
   </Track.DecreaseRepeatButton>
   <Track.Thumb>
    <Thumb Width='21' Height='21' Background='{TemplateBinding Foreground}'>
     <Thumb.Template>
      <ControlTemplate TargetType='Thumb'>
       <Border CornerRadius='11' Background='#FFFAFAFA' BorderBrush='#40808080' BorderThickness='1'>
        <Ellipse Margin='4' Name='Core' Fill='{TemplateBinding Background}'/>
       </Border>
       <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Core' Property='Margin' Value='2'/></Trigger>
        <Trigger Property='IsDragging' Value='True'><Setter TargetName='Core' Property='Margin' Value='5'/></Trigger>
       </ControlTemplate.Triggers>
      </ControlTemplate>
     </Thumb.Template>
    </Thumb>
   </Track.Thumb>
   <Track.IncreaseRepeatButton>
    <RepeatButton Command='{x:Static Slider.IncreaseLarge}' Background='#88888888' Template='{StaticResource Segment}' Focusable='False'/>
   </Track.IncreaseRepeatButton>
  </Track>
 </Grid>
</ControlTemplate>");

        internal static Button Switch(bool on,Action click)
        {
            var control=View.Button(on ? "已开启" : "已关闭",null,click,false,true);
            var row=(StackPanel)control.Content;
            var dot=new Border { Background=on ? Brushes.White : View.Brush(RuntimeOptions.Dark ? "#DDDDDD" : "#505050"),
                Width=12,Height=12,CornerRadius=new CornerRadius(6),HorizontalAlignment=on ? HorizontalAlignment.Right : HorizontalAlignment.Left };
            row.Children.Add(new Border { Background=on ? Accent : Active,Width=40,Height=20,Padding=new Thickness(3),
                BorderThickness=new Thickness(1),BorderBrush=on ? Accent : View.Brush("#90808080"),CornerRadius=new CornerRadius(10),
                Margin=new Thickness(9,0,0,0),Child=dot });
            return control;
        }

        internal static void Enter(UIElement element,int duration=167,double offset=9)
        {
            if (element==null || !RuntimeOptions.Animate) return;
            var span=TimeSpan.FromMilliseconds(duration);
            var ease=new CubicEase { EasingMode=EasingMode.EaseOut };
            element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.25,1,span) { EasingFunction=ease,FillBehavior=FillBehavior.Stop });
            if (offset==0) return;
            var motion=new TranslateTransform();
            element.RenderTransform=motion;
            motion.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(offset,0,span) { EasingFunction=ease,FillBehavior=FillBehavior.Stop });
        }

        internal static void Hover(Button button,bool on)
        {
            if (!RuntimeOptions.Animate) return;
            var overlay=button.Template.FindName("hover",button) as Border;
            if (overlay!=null) overlay.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(on ? 0 : 1,on ? 1 : 0,TimeSpan.FromMilliseconds(83)) { FillBehavior=FillBehavior.Stop });
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr handle,int attribute,ref int value,int length);
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr handle,ref Margins margins);
        [StructLayout(LayoutKind.Sequential)] struct Margins { public int Left,Right,Top,Bottom; }

        internal static void Paint(Window window)
        {
            WidgetPalette.Shell(window);
            GlassScroll.Apply(window,RuntimeOptions.Dark,false,false);
            window.Background=Paper;
            var handle=new WindowInteropHelper(window).Handle;
            if (handle==IntPtr.Zero) return;
            try
            {
                int dark=RuntimeOptions.Dark ? 1 : 0, corner=2;
                DwmSetWindowAttribute(handle,20,ref dark,4);
                DwmSetWindowAttribute(handle,33,ref corner,4);
                int kind=window is Home ? 2 : 3;
                if (RuntimeOptions.Mode==0 || SystemParameters.HighContrast ||
                    (int)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","EnableTransparency",1)!=1) kind=1;
                if (DwmSetWindowAttribute(handle,38,ref kind,4)!=0 || kind==1) return;
                var margin=new Margins { Left=-1 };
                if (DwmExtendFrameIntoClientArea(handle,ref margin)!=0) return;
                HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor=Colors.Transparent;
                window.Background=View.Brush(RuntimeOptions.Dark ? "#202020" : "#F3F3F3",kind==2 ? .18 : .61);
            }
            catch (Exception) { window.Background=Paper; }
        }

        internal static Window Attach(Window window)
        {
            Paint(window);
            window.SourceInitialized+=delegate { Paint(window); };
            window.ContentRendered+=delegate { Enter(window.Content as UIElement); };
            return window;
        }
    }
}

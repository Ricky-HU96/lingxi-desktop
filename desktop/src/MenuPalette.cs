using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Linq;

namespace LingxiDesk
{
    internal static class MenuPalette
    {
        // 子菜单是独立弹窗。由同一菜单项为文字和子窗口提供配色，避免混用系统浅色底板。
        // 系统默认模板会单独绘制浅色图标栏，深色菜单必须连同该区域一起绘制。
        static readonly ControlTemplate Root=(ControlTemplate)XamlReader.Parse(@"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ContextMenu'>
  <Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
          BorderThickness='1' Padding='{TemplateBinding Padding}' CornerRadius='8' SnapsToDevicePixels='True'>
    <ScrollViewer HorizontalScrollBarVisibility='Disabled' VerticalScrollBarVisibility='Auto' Focusable='False'>
      <ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle' KeyboardNavigation.TabNavigation='Cycle'/>
    </ScrollViewer>
  </Border>
</ControlTemplate>");
        static readonly ControlTemplate Item=(ControlTemplate)XamlReader.Parse(@"
<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                 xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='MenuItem'>
  <Grid Background='Transparent' SnapsToDevicePixels='True'>
    <Border Name='Highlight' CornerRadius='4'/>
    <Grid Name='Row' Margin='5,0' MinHeight='30'>
      <Grid.ColumnDefinitions>
        <ColumnDefinition Width='18'/>
        <ColumnDefinition Width='Auto'/>
        <ColumnDefinition Width='*'/>
        <ColumnDefinition Width='Auto'/>
        <ColumnDefinition Width='15'/>
      </Grid.ColumnDefinitions>
      <Border Name='Check' Background='#005CB8' Width='17' Height='17' CornerRadius='5'
              HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='Collapsed' IsHitTestVisible='False'>
        <Path Name='Tick' Data='M1 5 L4 8 L11 1' Stroke='White' StrokeThickness='2.1' StrokeLineJoin='Round'
              StrokeStartLineCap='Round' StrokeEndLineCap='Round' Width='13' Height='10' HorizontalAlignment='Center' VerticalAlignment='Center'/>
      </Border>
      <ContentPresenter Grid.Column='1' ContentSource='Icon' VerticalAlignment='Center'/>
      <ContentPresenter Name='Label' Grid.Column='2' ContentSource='Header' RecognizesAccessKey='True'
                        Margin='{TemplateBinding Padding}' VerticalAlignment='Center'
                        TextElement.Foreground='{TemplateBinding Foreground}'/>
      <TextBlock Grid.Column='3' VerticalAlignment='Center' Text='{TemplateBinding InputGestureText}' Foreground='{TemplateBinding Foreground}' FontSize='11' Opacity='0.8'/>
      <Path Grid.Column='4' Name='Arrow' Data='M1 1 L5 5 L1 9' Stroke='{TemplateBinding Foreground}'
            StrokeThickness='1.4' VerticalAlignment='Center' HorizontalAlignment='Center' Visibility='Collapsed'/>
    </Grid>
    <Popup Name='PART_Popup' Placement='Right' HorizontalOffset='-2' VerticalOffset='-5' AllowsTransparency='True'
           Focusable='False' IsOpen='{Binding IsSubmenuOpen,RelativeSource={RelativeSource TemplatedParent},Mode=OneWay}'>
      <Border Name='Panel' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
              BorderThickness='1' Padding='4' CornerRadius='7' SnapsToDevicePixels='True'>
        <ScrollViewer HorizontalScrollBarVisibility='Disabled' VerticalScrollBarVisibility='Auto' Focusable='False'>
          <ItemsPresenter Name='ItemsPresenter' KeyboardNavigation.DirectionalNavigation='Cycle'
                          KeyboardNavigation.TabNavigation='Cycle' Grid.IsSharedSizeScope='True'/>
        </ScrollViewer>
      </Border>
    </Popup>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property='HasItems' Value='True'><Setter TargetName='Arrow' Property='Visibility' Value='Visible'/></Trigger>
    <Trigger Property='IsChecked' Value='True'><Setter TargetName='Check' Property='Visibility' Value='Visible'/></Trigger>
    <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='Highlight' Property='Background' Value='#257F8896'/></Trigger>
    <Trigger Property='IsSubmenuOpen' Value='True'><Setter TargetName='Highlight' Property='Background' Value='#257F8896'/></Trigger>
    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='Row' Property='Opacity' Value='0.66'/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>");

        internal static void Apply(ItemsControl parent,MenuItem item)
        {
            var root=parent as ContextMenu;
            bool system=SystemParameters.HighContrast;
            if (root!=null && root.Items.OfType<MenuItem>().FirstOrDefault()==null)
            {
                if (!system) root.Template=Root;
                root.Padding=new Thickness(4);
                root.Background=system ? SystemColors.MenuBrush : Fluent.Card;
                root.Foreground=system ? SystemColors.MenuTextBrush : View.Brush(RuntimeOptions.Dark ? "#FAFAFA" : View.Ink);
                root.BorderBrush=system ? SystemColors.WindowFrameBrush : Fluent.Edge;
                root.Opened+=delegate { Fluent.Enter(root,125,4); };
            }
            if (system) return;
            item.Background=parent.Background;
            item.Foreground=parent.Foreground;
            item.BorderBrush=parent.BorderBrush;
            item.Template=Item;
        }
    }
}

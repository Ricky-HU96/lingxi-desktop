using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LingxiDesk
{
    internal static class View
    {
        internal const string Ink = "#172F46", Muted = "#516981", Blue = "#1768B7", Paper = "#F2F6FB";
        internal static readonly string[] Colors = { "#196DC4", "#078473", "#8B5CB8", "#CD6734", "#BD4F75", "#526682" };
        internal static readonly string[] Tints = { "#E3F0FF", "#DDF5EF", "#EFE6FA", "#FFF0DE", "#FCE6EE", "#E6EBF2" };
        internal static readonly string[] Labels = { "海蓝", "松绿", "藤紫", "杏橙", "莓红", "石灰" };
        internal static readonly FontFamily Font = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
        static readonly FontFamily Symbols = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        internal static ImageSource AppIcon;
        static readonly ControlTemplate ButtonTemplate = (ControlTemplate)XamlReader.Parse(
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>" +
            "<Grid><Border CornerRadius='4' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}'/>" +
            "<Border Name='hover' CornerRadius='4' Opacity='0' Background='#207B91A9'/><ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/></Grid>" +
            "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='hover' Property='Opacity' Value='1'/></Trigger>" +
            "<Trigger Property='IsPressed' Value='True'><Setter TargetName='hover' Property='Background' Value='#457B91A9'/></Trigger>" +
            "<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.5'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");

        internal static SolidColorBrush Brush(string hex, double opacity = 1)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) { Opacity = opacity };
            b.Freeze();
            return b;
        }

        internal static TextBlock Text(string text, double size = 14, string color = Ink, bool bold = false)
        {
            var block = new TextBlock { Text = text, FontSize = size, FontFamily = Font,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            WidgetPalette.Ink(block,color);
            return block;
        }

        internal static TextBlock Symbol(string glyph, double size, string color = Muted)
        {
            TextBlock t = Text(glyph, size, color);
            t.FontFamily = Symbols;
            return t;
        }

        internal static StackPanel Row()
        {
            return new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        }

        internal static T Docked<T>(DockPanel parent, T child, Dock pos = Dock.Left) where T : UIElement
        {
            DockPanel.SetDock(child, pos);
            parent.Children.Add(child);
            return child;
        }

        internal static Button Button(string label, string glyph, Action action, bool primary = false, bool plain = false)
        {
            string ink = primary ? "#FFFFFF" : Ink;
            var row = Row();
            if (!String.IsNullOrEmpty(glyph)) row.Children.Add(Symbol(glyph, 15, primary ? ink : Muted));
            if (!String.IsNullOrEmpty(label))
            {
                var text = Text(label, 13, ink, primary);
                if (!String.IsNullOrEmpty(glyph)) text.Margin = new Thickness(7, 0, 0, 0);
                row.Children.Add(text);
            }
            Button b = new Button { HorizontalContentAlignment=HorizontalAlignment.Center, VerticalContentAlignment=VerticalAlignment.Center, Content = row, Template = ButtonTemplate, Cursor = Cursors.Hand,
                Background = primary ? Fluent.Accent : plain ? Brushes.Transparent : Brushes.White,
                BorderThickness = new Thickness(primary || plain ? 0 : 1), BorderBrush = Brush("#D8E2ED"),
                Padding = new Thickness(12, 8, 12, 8), MinHeight = 34, Margin = new Thickness(0, 0, 8, 0) };
            if (!primary && !plain) WidgetPalette.ButtonFace(b);
            System.Windows.Automation.AutomationProperties.SetName(b, label ?? "");
            b.MouseEnter += delegate { Fluent.Hover(b,true); };
            b.MouseLeave += delegate { Fluent.Hover(b,false); };
            b.Click += delegate(object sender,RoutedEventArgs e) {
                if (Dismissed(b)) { e.Handled=true; return; }
                action();
            };
            return b;
        }

        internal static Button Tool(string glyph, string tip, Action act)
        {
            var b = Button("", glyph, act, false, true);
            b.ToolTip = tip;
            b.Padding = new Thickness(5);
            b.Width = 29; b.Height = 29; b.MinHeight = 0; b.Margin = new Thickness(1, 0, 0, 0);
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            return b;
        }

        internal static MenuItem Menu(ItemsControl parent, string label, Action act, bool tick = false)
        {
            var m = new MenuItem { Header = label, FontFamily = Font, FontSize = 13, Padding = new Thickness(10, 5, 12, 5), IsChecked = tick };
            MenuPalette.Apply(parent,m);
            if (act != null) m.Click += delegate { act(); };
            parent.Items.Add(m);
            return m;
        }

        // 点回原按钮会先关闭菜单，再将同一次按下交给按钮。只拦截这次手势。
        static WeakReference closingAnchor;
        internal static void MarkDismissal(FrameworkElement element,Point point,bool pressed)
        {
            if (!pressed || !new Rect(element.RenderSize).Contains(point)) return;
            if (closingAnchor!=null && closingAnchor.Target==element) return;
            var mark=closingAnchor=new WeakReference(element);
            var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(30) };
            timer.Tick+=delegate {
                if (Mouse.LeftButton==MouseButtonState.Pressed && closingAnchor==mark) return;
                timer.Stop();
                if (closingAnchor==mark) closingAnchor=null;
            };
            timer.Start();
        }
        static bool Dismissed(FrameworkElement element)
        {
            if (closingAnchor==null || closingAnchor.Target!=element) return false;
            closingAnchor=null; return true;
        }
        internal static void Popup(FrameworkElement element, ContextMenu menu)
        {
            if (Dismissed(element)) return;
            Action remember=delegate {
                if (element.IsVisible) MarkDismissal(element,Mouse.GetPosition(element),Mouse.LeftButton==MouseButtonState.Pressed);
            };
            Mouse.AddPreviewMouseDownOutsideCapturedElementHandler(menu,delegate { remember(); });
            menu.Closed+=delegate { remember(); };
            menu.PlacementTarget = element;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        internal static string Input(Window owner, string title, string initial, Func<string, bool> taken,int max=28)
        {
            var dialog = new Window { Title = title, Owner = owner, Width = 380, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                Background = Brushes.White, FontFamily = Font, Icon = AppIcon };
            Fluent.Attach(dialog);
            var content = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
            content.Children.Add(Text(title, 18, Ink, true));
            var box = new TextBox { Text = initial, MaxLength = max, FontSize = 15, Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(0, 14, 0, 6), BorderBrush = Brush("#94ADC8") };
            WidgetPalette.Edit(box);
            content.Children.Add(box);
            var error = Text("最多 "+max+" 个字", 12, Muted);
            content.Children.Add(error);
            var bar = Row();
            bar.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Margin = new Thickness(0, 16, 0, 0);
            var cancel = Button("取消", null, dialog.Close, false, true);
            cancel.IsCancel = true;
            bar.Children.Add(cancel);
            var accept = Button("确定", null, delegate {
                if (box.Text.Trim().Length == 0 || taken(box.Text.Trim()))
                {
                    error.Text = "请填写未使用的名称"; error.Foreground = Brush("#A33625"); box.Focus(); return;
                }
                dialog.DialogResult = true;
            }, true);
            accept.IsDefault = true; accept.Margin = new Thickness(0);
            bar.Children.Add(accept);
            content.Children.Add(bar);
            dialog.Content = content;
            dialog.Loaded += delegate { box.Focus(); box.SelectAll(); };
            return dialog.ShowDialog() == true ? box.Text.Trim() : null;
        }

        internal static bool Confirm(Window owner,string message,string title,string yes,string no="取消")
        {
            var dialog=DeskController.ServiceWindow(owner,title,460,340);
            dialog.ResizeMode=ResizeMode.NoResize;
            dialog.ShowInTaskbar=dialog.Owner==null;
            dialog.SizeToContent=SizeToContent.Height;
            dialog.Content=Confirmation(dialog,message,title,yes,no);
            return dialog.ShowDialog()==true;
        }

        internal static FrameworkElement Confirmation(Window dialog,string message,string title,string yes,string no)
        {
            var content=new StackPanel();
            var head=Text(title,20,Ink,true);
            head.Margin=new Thickness(24,22,24,12);
            content.Children.Add(head);
            var description=Text(message);
            description.TextWrapping=TextWrapping.Wrap;
            description.LineHeight=23;
            description.VerticalAlignment=VerticalAlignment.Top;
            content.Children.Add(new ScrollViewer { Content=description,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                MaxHeight=Math.Max(90,Math.Min(360,SystemParameters.WorkArea.Height-220)),Margin=new Thickness(24,0,24,22) });
            var bar=new System.Windows.Controls.Primitives.UniformGrid { Columns=2 };
            var accept=Button(yes,null,delegate { dialog.DialogResult=true; },true);
            var cancel=Button(no,null,delegate { dialog.DialogResult=false; });
            cancel.IsCancel=true; cancel.IsDefault=true;
            cancel.Margin=new Thickness(0);
            bar.Children.Add(accept); bar.Children.Add(cancel);
            content.Children.Add(new Border { Background=Fluent.Card,BorderBrush=Fluent.Edge,BorderThickness=new Thickness(0,1,0,0),
                Padding=new Thickness(24,18,24,18),Child=bar });
            dialog.Loaded+=delegate { cancel.Focus(); };
            return content;
        }

        internal static void Notice(string text)
        {
            MessageBox.Show(text, "灵犀桌面管家", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}

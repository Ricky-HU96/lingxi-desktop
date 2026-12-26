using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LingxiDesk
{
    public sealed partial class Layout
    {
        internal void ApplyTheme(string id,bool widgets=false)
        {
            if (!Appearance.All.Any(p=>p.Id==id)) throw new ArgumentException("未识别的主题。");
            SplitAppearance();
            if (widgets) WidgetTheme=id; else Theme=id;
            foreach (var section in widgets ? Widgets : Zones) section.Theme=null;
        }
    }

    // 两类面板各自选择默认主题，实例还可单独设置主题和强调色。
    internal sealed class Appearance
    {
        internal readonly string Id, Name;
        internal static readonly Appearance[] All = {
            new Appearance("mist", "柔雾"), new Appearance("glow", "流光"),
            new Appearance("linen", "暖白"), new Appearance("night", "夜幕"),
            new Appearance("glass", "液态玻璃"), new Appearance("classic", "经典分栏")
        };
        Appearance(string id, string name) { Id = id; Name = name; }
        internal static Appearance For(Layout layout, Zone z)
        {
            string key = z.Theme ?? layout.StyleId(z.IsWidget);
            return All.FirstOrDefault(p=>p.Id==key) ?? All[0];
        }
        internal bool Dark { get { return Id=="night"; } }
        internal bool Glass { get { return Id=="glass"; } }

        internal Brush Surface(int tint, double opacity)
        {
            if (Glass) return GlassSurface.Fill(tint,opacity);
            if (Id=="classic") return View.Brush("#FFFFFF", opacity);
            if (Id=="linen") return View.Brush("#FFF9F0",opacity);
            var gradient = new LinearGradientBrush { StartPoint = new Point(0,0), EndPoint = new Point(1,1),
                Opacity = opacity };
            if (Dark)
            {
                string[] deep = { "#243F61", "#164546", "#3B3152", "#493530", "#4A2C44", "#324052" };
                gradient.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(deep[tint]),0));
                gradient.GradientStops.Add(new GradientStop(Color.FromRgb(21,32,49),1));
            }
            else
            {
                var start = (Color)ColorConverter.ConvertFromString(View.Tints[tint]);
                gradient.GradientStops.Add(new GradientStop(start,0));
                gradient.GradientStops.Add(new GradientStop(Colors.White,Id=="glow" ? .51 : 1));
                if (Id=="glow")
                {
                    var end = (Color)ColorConverter.ConvertFromString(View.Tints[(tint+2)%6]);
                    gradient.GradientStops.Add(new GradientStop(end,1));
                }
            }
            gradient.Freeze();
            return gradient;
        }

    }

    internal sealed partial class DeskController
    {
        internal void AddThemeMenu(ItemsControl parent, Zone zone)
        {
            var root = View.Menu(parent,zone == null ? "全局主题" : zone.IsWidget ? "组件主题" : "分区主题",null);
            FillThemes(root,zone);
        }

        internal void FillThemes(ItemsControl menu, Zone zone,bool widgets=false)
        {
            if (zone != null)
            {
                View.Menu(menu, zone.IsWidget ? "跟随组件主题" : "跟随分区主题",delegate { Change(delegate { zone.Theme=null; }); },zone.Theme == null);
                menu.Items.Add(new Separator());
            }
            foreach (var preset in Appearance.All)
            {
                var current = preset;
                var m = View.Menu(menu,current.Name,delegate {
                    Change(delegate {
                        if (zone == null) Model.ApplyTheme(current.Id,widgets);
                        else zone.Theme = current.Id;
                    });
                }, (zone == null ? Model.StyleId(widgets) : zone.Theme) == current.Id);
                var swatch = new Border { Width=94, Height=37, CornerRadius=new CornerRadius(8),
                    BorderThickness=new Thickness(1), BorderBrush=View.Brush("#C9D7E5"),
                    Background=current.Surface(zone == null ? 0 : zone.Tint,1) };
                var chip = new StackPanel();
                chip.Children.Add(new Border { Height=10, CornerRadius=new CornerRadius(7,7,0,0),
                    Background=current.Id=="classic" ? View.Brush(View.Tints[zone==null ? 0 : zone.Tint]) : Brushes.Transparent });
                var dots = View.Row();
                dots.Margin=new Thickness(10,4,0,0);
                foreach (string hex in new [] { "#4186D8","#1DAD92","#EBA363" })
                    dots.Children.Add(new Border { Width=12, Height=12, Margin=new Thickness(0,0,6,0),
                        Background=View.Brush(hex), CornerRadius=new CornerRadius(3) });
                chip.Children.Add(dots);
                if (current.Glass)
                {
                    var layers = new Grid();
                    GlassSurface.Decorate(swatch,layers,zone==null ? 0 : zone.Tint,1,8,false);
                    layers.Children.Add(chip);
                    swatch.Child=layers;
                }
                else swatch.Child=chip;
                var row = View.Row();
                row.Children.Add(swatch);
                var caption = View.Text(current.Name,13);
                caption.Margin = new Thickness(12,0,0,0);
                row.Children.Add(caption); m.Header=row;
                System.Windows.Automation.AutomationProperties.SetName(m,current.Name);
            }
        }
    }
}

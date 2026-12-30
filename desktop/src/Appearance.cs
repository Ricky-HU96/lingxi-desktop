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
        // 持久化标识兼容旧布局及用户保存的模板。
        internal static readonly Appearance[] All = {
            new Appearance("mist","云境"), new Appearance("glow","深海"), new Appearance("glass","晶透"),
            new Appearance("linen","素织"), new Appearance("night","玄岩"), new Appearance("classic","山岚")
        };
        Appearance(string id, string name) { Id = id; Name = name; }
        internal static Appearance For(Layout layout, Zone z)
        {
            string key = z.Theme ?? layout.StyleId(z.IsWidget);
            return All.FirstOrDefault(p=>p.Id==key) ?? All[0];
        }
        internal bool Dark { get { return Id=="night" || Id=="glow"; } }
        internal bool Glass { get { return Id=="glass"; } }

        internal Brush Surface(int tint, double opacity)
        {
            if (Glass) return GlassSurface.Fill(tint,opacity);
            return Materials.Paint(this,tint,opacity);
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
                    Background=Brushes.Transparent });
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
                caption.ClearValue(TextBlock.ForegroundProperty);
                caption.Margin = new Thickness(12,0,0,0);
                row.Children.Add(caption); m.Header=row;
                System.Windows.Automation.AutomationProperties.SetName(m,current.Name);
            }
        }
    }
}

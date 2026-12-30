using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace LingxiDesk
{
    // 模板只记录既有项目的外观与几何位置，独立于图标归属、运单、清单、便签和聊天会话。
    public sealed class PanelSlot
    {
        public string Key, Monitor, Theme;
        public double Left, Top, Width, Height;
        public int Tint;
        public bool Fold, AutoFit, StackFront;
        public string StackId, DrawerId, InkOverride;
        public int DrawerOrder, Columns, OpacityOverride=-1;
        internal PanelSlot Copy() { return (PanelSlot)MemberwiseClone(); }
        internal bool Valid()
        {
            double total=Left+Top+Width+Height;
            return !String.IsNullOrEmpty(Key) && !Double.IsInfinity(total) && !Double.IsNaN(total) &&
                Width>0 && Height>0 && Tint>=0 && Tint<View.Tints.Length;
        }
    }

    public sealed class DeskPreset
    {
        public string Name, Theme;
        public int Opacity, Size, WidgetOpacity=-1;
        public string WidgetTheme, LowInk, WidgetLowInk;
        public List<PanelSlot> Slots=new List<PanelSlot>();
        internal DeskPreset Copy()
        {
            var other=(DeskPreset)MemberwiseClone();
            other.Slots=Slots.Select(s=>s.Copy()).ToList();
            return other;
        }
        internal bool Valid()
        {
            return !String.IsNullOrWhiteSpace(Name) && Slots!=null && Slots.All(s=>s!=null && s.Valid()) &&
                Slots.Select(s=>s.Key).Distinct().Count()==Slots.Count && Opacity>=0 && Opacity<=100 &&
                Size>=24 && Size<=64 && Appearance.All.Any(a=>a.Id==Theme);
        }
        internal static DeskPreset Capture(string name,Layout layout,IEnumerable<Zone> visible)
        {
            var preset=new DeskPreset { Name=name,Theme=layout.Theme,Opacity=layout.Opacity,Size=layout.Size,
                WidgetTheme=layout.StyleId(true),WidgetOpacity=layout.Alpha(true),LowInk=layout.LowInk,WidgetLowInk=layout.WidgetLowInk };
            // 面板预览中的新组件可能还没定位，在副本上排好位置再保存。
            var plan=visible.Select(z=>z.Copy()).ToList();
            PlacementGrid.Assign(plan,false);
            foreach (var z in plan)
                preset.Slots.Add(new PanelSlot { Key=z.Key, Monitor=z.Monitor, Theme=z.Theme, Left=z.Left, Top=z.Top,
                    Width=z.Width, Height=z.Height, Tint=z.Tint, Fold=z.Fold,AutoFit=z.AutoFit,
                    DrawerId=z.DrawerId,DrawerOrder=z.DrawerOrder,Columns=z.Columns,OpacityOverride=z.OpacityOverride,
                    InkOverride=z.InkOverride,StackId=z.StackId,StackFront=z.StackFront });
            return preset;
        }
        internal void Restore(Layout layout,List<Zone> visible)
        {
            layout.Theme=Theme; layout.Opacity=Opacity; layout.Size=Size;
            layout.WidgetTheme=WidgetTheme ?? Theme; layout.WidgetOpacity=WidgetOpacity>=0 ? WidgetOpacity : Opacity;
            layout.LowInk=LowInk; layout.WidgetLowInk=WidgetLowInk;
            var target=Slots.ToDictionary(s=>s.Key);
            foreach (var z in visible)
            {
                PanelSlot s;
                if (!target.TryGetValue(z.Key,out s)) continue;
                z.Theme=s.Theme; z.Tint=s.Tint; z.OpacityOverride=s.OpacityOverride; z.InkOverride=s.InkOverride;
                if (z.Locked) continue;
                z.Fold=s.Fold; z.AutoFit=s.AutoFit; z.Columns=s.Columns; z.DrawerId=s.DrawerId; z.DrawerOrder=s.DrawerOrder;
                z.StackId=s.StackId; z.StackFront=s.StackFront;
                z.Monitor=s.Monitor;
                z.Left=s.Left; z.Top=s.Top; z.Width=s.Width; z.Height=s.Height; z.Placed=true;
            }
            layout.NormalizeStacks();
            // 新添加的组件留在桌面。若占用了模板位置，只为这些未锁定的项目重新找空位。
            var restored=visible.Where(z=>z.Placed && target.ContainsKey(z.Key)).Select(PlacementGrid.Resolve).ToList();
            foreach (var extra in visible.Where(z=>!z.Locked && z.Placed && !target.ContainsKey(z.Key)))
            {
                var area=PlacementGrid.Resolve(extra);
                if (restored.Any(r=>r.IntersectsWith(area))) extra.Placed=false;
            }
            PlacementGrid.Assign(visible,false);
        }
    }

    internal sealed class DeskPack
    {
        internal readonly string Name, Theme, Label;
        internal readonly int Size, Opacity;
        internal readonly string[] Kinds;
        DeskPack(string name,string theme,string label,int size,int opacity,params string[] kinds)
        {
            Name=name; Theme=theme; Label=label; Size=size; Opacity=opacity; Kinds=kinds;
        }
        internal static readonly DeskPack[] All = {
            new DeskPack("专注办公","glass","液态玻璃",36,75,"todo","note"),
            new DeskPack("日常生活","linen","暖白",44,91,"clock","calendar","parcel"),
            new DeskPack("夜间阅读","night","夜幕",36,91,"search","ocr")
        };
        internal void Apply(Layout model,List<Zone> zones)
        {
            model.ApplyTheme(Theme); model.ApplyTheme(Theme,true); model.WidgetOpacity=Opacity;
            model.Size=Size; model.Opacity=Opacity;
            var selected=new List<Zone>();
            foreach (string kind in Kinds)
            {
                var existing=model.Widgets.FirstOrDefault(w=>w.Kind==kind && !w.Archived);
                var z=existing ?? model.AddWidget(kind);
                if (!z.Locked)
                {
                    z.Width=z.Smart ? 346 : 302;
                    z.Height=WidgetCatalog.Get(kind).Height;
                    z.Fold=false;
                }
                selected.Add(z);
            }
            var extras=model.Widgets.Where(w=>!w.Archived && WidgetCatalog.Known(w.Kind) && !selected.Contains(w));
            PlacementGrid.Assign(selected.Concat(zones).Concat(extras).ToList(),true);
        }
    }

    internal sealed partial class DeskController
    {
        internal List<Zone> ForPreset()
        {
            return VisibleZones().Concat(Model.Widgets.Where(w=>!w.Archived && WidgetCatalog.Known(w.Kind))).ToList();
        }

        internal bool SavePreset(string name)
        {
            name=(name??"").Trim();
            if (name.Length==0 || name.Length>28 || Model.Presets.Any(p=>p.Name==name)) return false;
            var preset=DeskPreset.Capture(name,Model,ForPreset());
            Change(delegate { Model.Presets.Add(preset); });
            return true;
        }

        internal void UsePreset(DeskPreset preset)
        {
            Change(delegate { preset.Restore(Model,ForPreset()); });
            Home.Status("已恢复「"+preset.Name+"」，锁定位置保持不变。");
        }

        internal void UsePack(DeskPack pack)
        {
            Change(delegate { pack.Apply(Model,VisibleZones()); });
            Home.Status("已套用「"+pack.Name+"」。可在组件中心查看，点「撤销」恢复原布局。");
        }

        internal void PresetMenu(FrameworkElement origin)
        {
            var dialog=ServiceWindow(Window.GetWindow(origin),"布局模板",595,556);
            dialog.MinWidth=Math.Min(485,dialog.Width);
            dialog.Content=PresetContent(dialog);
            dialog.ShowDialog();
        }

        static Border Miniature(DeskPack pack)
        {
            bool dark=pack.Theme=="night";
            string page=dark ? "#19314B" : pack.Theme=="glass" ? "#CEE4F8" : "#FFE8D5";
            string tile=dark ? "#405E77" : "#EFFFFFFF";
            string mark=dark ? "#A5D5FF" : pack.Theme=="glass" ? "#4088CB" : "#C67939";
            var canvas=new Canvas { Width=81,Height=49 };
            Action<double,double,double,double,string> block=delegate(double x,double y,double w,double h,string bg) {
                var rect=new Border { Width=w,Height=h,CornerRadius=new CornerRadius(Math.Min(4,h/2)),
                    Background=View.Brush(bg) };
                Canvas.SetLeft(rect,x); Canvas.SetTop(rect,y); canvas.Children.Add(rect);
            };
            foreach (int y in new [] { 5,26 })
            {
                block(5,y,39,18,tile);
                block(9,y+3,13,2,mark);
                for(int j=0;j<4;j++) block(9+j*8,y+8,5,5,mark);
            }
            double slot=42.0/pack.Kinds.Length;
            for (int i=0;i<pack.Kinds.Length;i++)
            {
                double y=5+slot*i;
                block(48,y,28,slot-3,tile);
                block(52,y+3,15,2,mark);
                block(52,y+7,10,1.5,mark);
            }
            return new Border { Background=View.Brush(page),CornerRadius=new CornerRadius(7),Child=canvas,
                VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,14,0) };
        }

        internal FrameworkElement PresetContent(Window dialog)
        {
            var page=new DockPanel { Margin=new Thickness(22,18,22,14) };
            var header=View.Docked(page,new DockPanel(),Dock.Top);
            var save=View.Button("保存当前布局","\uE74E",delegate {
                string name=View.Input(dialog,"保存布局模板","",s=>Model.Presets.Any(p=>p.Name==s));
                if (name!=null && SavePreset(name)) dialog.Content=PresetContent(dialog);
            },true);
            save.Margin=new Thickness(0);
            View.Docked(header,save,Dock.Right);
            header.Children.Add(View.Text("布局模板",21,View.Ink,true));
            var foot=View.Docked(page,Hint("应用后可撤销。模板不会移动原文件或改写组件内容。"),Dock.Bottom);
            foot.Margin=new Thickness(0,10,0,0);
            var list=new StackPanel { Margin=new Thickness(0,0,6,0) };
            list.Children.Add(Hint("整套预设会更改两类主题和不透明度、排列未锁定项目并补齐组件。"));
            foreach (var item in DeskPack.All)
            {
                var pack=item;
                var row=new DockPanel();
                View.Docked(row,Miniature(pack));
                var use=View.Button("套用",null,delegate { dialog.Close(); UsePack(pack); });
                use.Margin=new Thickness(6,0,0,0); use.VerticalAlignment=VerticalAlignment.Center;
                System.Windows.Automation.AutomationProperties.SetName(use,"套用"+pack.Name);
                View.Docked(row,use,Dock.Right);
                var title=new StackPanel { VerticalAlignment=VerticalAlignment.Center };
                title.Children.Add(View.Text(pack.Name,15,View.Ink,true));
                var items=String.Join("、",pack.Kinds.Select(k=>WidgetCatalog.Get(k).Name));
                var text=View.Text(pack.Label+"   ·   "+items,12,View.Muted);
                text.Margin=new Thickness(0,4,0,0); title.Children.Add(text);
                row.Children.Add(title);
                list.Children.Add(new Border { Child=row,Padding=new Thickness(12,9,12,9),BorderThickness=new Thickness(1),
                    BorderBrush=View.Brush("#DBE6F0"),CornerRadius=new CornerRadius(11),Margin=new Thickness(0,0,0,7) });
            }
            var mine=View.Text("我的布局",16,View.Ink,true);
            mine.Margin=new Thickness(0,10,0,4); list.Children.Add(mine);
            if (Model.Presets.Count==0) list.Children.Add(Hint("保存当前摆放、主题和不透明度，方便随时切换。"));
            foreach (var item in Model.Presets)
            {
                var entry=item;
                var row=new DockPanel { Margin=new Thickness(0,4,0,4) };
                var remove=View.Tool("\uE74D","删除模板",delegate {
                    if (MessageBox.Show(dialog,"删除布局模板「"+entry.Name+"」？桌面内容会保留。","删除模板",
                        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                    Change(delegate { Model.Presets.Remove(entry); });
                    dialog.Content=PresetContent(dialog);
                });
                View.Docked(row,remove,Dock.Right);
                View.Docked(row,View.Button("恢复",null,delegate { dialog.Close(); UsePreset(entry); }),Dock.Right);
                var label=View.Text(entry.Name,14,View.Ink,true);
                label.ToolTip=entry.Name+" · "+entry.Slots.Count+" 个位置"; row.Children.Add(label);
                list.Children.Add(row);
            }
            page.Children.Add(new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled });
            return page;
        }
    }
}

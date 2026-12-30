using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        internal readonly HashSet<string> Selected = new HashSet<string>();
        readonly List<WeakReference> tiles = new List<WeakReference>();
        internal bool Picking;
        string anchor;

        internal List<Zone> VisibleZones()
        {
            return Model.Zones.Where(z => z.Type != Layout.Inbox || In(z).Count != 0).ToList();
        }

        internal List<Zone> VisiblePanels()
        {
            var widgets = Model.Widgets.Where(w => !w.Archived && WidgetCatalog.Known(w.Kind));
            return WidgetsOnly ? widgets.ToList() : VisibleZones().Concat(widgets).ToList();
        }

        // 切换选择状态时原地更新高亮，保留按钮的鼠标捕获和各分区滚动位置。
        internal void Track(Button button)
        {
            if (tiles.Count > 4 * Items.Count + 128 && tiles.Count % 128 == 0)
                tiles.RemoveAll(reference => !reference.IsAlive);
            tiles.Add(new WeakReference(button));
            Paint(button);
        }

        void Paint(Button b)
        {
            var item = (DeskItem)b.Tag;
            bool on = Selected.Contains(item.Id);
            b.Background = on ? View.Brush("#CDE7FF") : Brushes.Transparent;
            b.BorderBrush = on ? View.Brush("#267AC8") : Brushes.Transparent;
            var label = (TextBlock)((StackPanel)b.Content).Children[1];
            if (on) label.Foreground=View.Brush(View.Ink);
            else WidgetPalette.Ink(label,View.Ink);
            System.Windows.Automation.AutomationProperties.SetItemStatus(b,on ? "已选择" : "");
        }

        internal void PaintPicks()
        {
            for (int i = tiles.Count-1; i >= 0; i--)
            {
                var button = tiles[i].Target as Button;
                if (button == null) tiles.RemoveAt(i);
                else Paint(button);
            }
            Home.UpdatePicks();
        }

        internal void ClearOutsideTile(DependencyObject node)
        {
            while (node!=null)
            {
                var icon=node as Button;
                if (icon!=null && icon.Tag is DeskItem) return;
                node=node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
            }
            ClearPicks();
        }
        internal void ClearPicks()
        {
            var focused=Keyboard.FocusedElement as Button;
            if (focused!=null && focused.Tag is DeskItem) Keyboard.ClearFocus();
            Picking = false;
            anchor = null;
            Selected.Clear();
            PaintPicks();
        }

        internal void SelectGroup(Zone zone)
        {
            Selected.Clear();
            var ids = In(zone).Select(x=>x.Id).ToArray();
            Selected.UnionWith(ids);
            anchor = ids.FirstOrDefault();
            PaintPicks();
        }

        internal void Pick(string id, Zone zone, bool toggle, bool range)
        {
            if (!Items.ContainsKey(id)) return;
            if (range && anchor != null && Model.For(anchor) == zone.Key)
            {
                var order = In(zone).Select(entry=>entry.Id).ToList();
                int x = order.IndexOf(anchor), y = order.IndexOf(id);
                if (x >= 0 && y >= 0)
                {
                    if (!toggle) Selected.Clear();
                    Selected.UnionWith(order.GetRange(Math.Min(x,y),Math.Abs(x-y)+1));
                    PaintPicks(); return;
                }
            }
            if (!toggle) Selected.Clear();
            if (!Selected.Add(id)) Selected.Remove(id);
            anchor = id;
            PaintPicks();
        }

        internal string[] PickedFor(string id)
        {
            if (id != null && !Selected.Contains(id)) return new [] { id };
            // 按可见分区、区内顺序组成批次，与点选的先后顺序无关。
            return Model.Zones.SelectMany(z=>In(z)).Select(i=>i.Id).Where(Selected.Contains).ToArray();
        }

        internal void MoveItems(string[] batch, string target, string before,bool fromDrag=false)
        {
            var ids = batch.Where(Items.ContainsKey).Distinct().ToArray();
            if (ids.Length == 0 || ids.Contains(before)) return;
            if (target != null && Model.Find(target) == null) return;
            Change(delegate {
                var zone = target == null ? Model.Category(Layout.Inbox) : Model.Find(target);
                bool keep=fromDrag && zone.DrawerId!=null && zone.Fold;
                Model.MoveMany(ids, zone.Key, before);
                zone.Fold=keep;
                if (zone.DrawerId!=null) FitDrawers(fromDrag ? null : zone);
                ClearPicks();
            });
        }

        internal void ClassifyItems(string[] batch)
        {
            var chosen = new HashSet<string>(batch);
            Change(delegate {
                foreach (var p in Model.Places.Where(p=>chosen.Contains(p.Item) && Items.ContainsKey(p.Item)))
                {
                    p.Pinned = false;
                    p.Target = Model.Category(Items[p.Item].Category).Key;
                }
                ClearPicks();
            });
        }

        internal void Destinations(ItemsControl parent, string[] ids)
        {
            foreach (var target in Model.Zones.Where(z=>z.Type!=Layout.Inbox))
            {
                string key = target.Key;
                bool same = ids.All(id=>Model.For(id)==key);
                View.Menu(parent,target.Title,delegate { MoveItems(ids,key,null); },same).IsEnabled = !same;
            }
            if (parent.Items.Count > 0) parent.Items.Add(new Separator());
            View.Menu(parent, "未分类",delegate { MoveItems(ids,null,null); });
            View.Menu(parent, "移至新分区…", delegate {
                Show();
                string title = View.Input(Home, "新建分区并移动", "", s=>s==Layout.Inbox || Model.NameTaken(s));
                if (title == null) return;
                Change(delegate {
                    var target = Model.Create(title);
                    Model.MoveMany(ids.Where(Items.ContainsKey),target.Key,null);
                    ClearPicks();
                });
            });
        }

        internal void PickKeys(Zone zone, DeskItem item, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { ClearPicks(); e.Handled = true; }
            if (e.Key == Key.A && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            { SelectGroup(zone); e.Handled = true; }
            if (e.Key == Key.Space)
            { Pick(item.Id,zone,true,false); e.Handled = true; }
        }
    }
}

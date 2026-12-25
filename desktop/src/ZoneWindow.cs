using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Screen = System.Windows.Forms.Screen;

namespace LingxiDesk
{
    internal static class PlacementGrid
    {
        internal static string Signature()
        {
            return String.Join("|", Screen.AllScreens.Select(s => s.DeviceName + s.WorkingArea.ToString()));
        }

        static double scale;
        internal static double Scale
        {
            get
            {
                if (scale == 0) using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96.0;
                return scale;
            }
        }

        internal static Rect Area(Screen screen)
        {
            var r = screen.WorkingArea;
            return new Rect(r.Left / Scale, r.Top / Scale, r.Width / Scale, r.Height / Scale);
        }

        internal static Rect Resolve(Zone z)
        {
            var monitor = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == z.Monitor) ?? Screen.PrimaryScreen;
            Rect area = Area(monitor);
            double w = Math.Max(206, Math.Min(area.Width - 8, z.Width));
            double h = z.Fold ? 48 : Math.Max(132, Math.Min(area.Height - 8, z.Height));
            return new Rect(area.Left + Math.Max(0, Math.Min(z.Left, area.Width - w)),
                area.Top + Math.Max(0, Math.Min(z.Top, area.Height - h)), w, h);
        }

        internal static void Assign(Layout model, bool reset)
        {
            // 每个屏幕单独记住偏移量，拔掉副屏时只临时回到可见区域。
            if (reset) foreach (var z in model.Zones) if (!z.Locked) z.Placed = false;
            var used = model.Zones.Where(z => z.Placed).Select(Resolve).ToList();
            var primary = Screen.PrimaryScreen;
            var a = Area(primary);
            const double gap = 14;
            int columns = Math.Max(1, (int)((a.Width - gap) / 337));
            int rows = Math.Max(1, (int)((a.Height - gap) / 240));
            while (columns * rows < model.Zones.Count)
            {
                if ((a.Height - gap) / (rows+1) >= 171) rows++;
                else if ((a.Width - gap) / (columns+1) >= 232) columns++;
                else break;
            }
            double width = Math.Floor(Math.Min(366, (a.Width-gap)/columns-gap));
            double height = Math.Floor(Math.Min(260, (a.Height-gap)/rows-gap));
            foreach (var z in model.Zones.Where(x => !x.Placed))
            {
                z.Width = width; z.Height = height; z.Monitor = primary.DeviceName;
                bool found = false;
                for (int col = 0; col < columns && !found; col++)
                    for (int r = 0; r < rows && !found; r++)
                    {
                        z.Left = gap + col*(width+gap); z.Top = gap + r*(height+gap);
                        var box = Resolve(z);
                        found = !used.Any(p => p.IntersectsWith(box));
                    }
                if (!found)
                {
                    z.Left = Math.Max(0, a.Width-width-gap-19*(used.Count%6));
                    z.Top = gap + 36*(used.Count%8);
                }
                used.Add(Resolve(z)); z.Placed = true;
            }
        }
    }

    internal sealed class ZoneWindow : Window
    {
        const int Extended = -20, Tool = 0x80;
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint="SetWindowLongW")] static extern int SetLong(IntPtr hwnd, int index, int style);
        readonly DeskController controller;
        Zone zone;
        bool dismissing, modifying;
        IntPtr handle;

        public ZoneWindow(DeskController c, Zone z)
        {
            controller = c;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;
            FontFamily = View.Font;
            SourceInitialized += delegate {
                handle = new WindowInteropHelper(this).Handle;
                SetLong(handle, Extended, GetLong(handle, Extended) | Tool);
            };
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) {
                if (!dismissing) { e.Cancel = true; controller.Show(); }
            };
            StateChanged += delegate {
                if (WindowState != WindowState.Minimized || dismissing) return;
                Dispatcher.BeginInvoke(new Action(delegate {
                    if (!dismissing) { WindowState = WindowState.Normal; SendBack(); }
                }));
            };
            Deactivated += delegate { if (!modifying) SendBack(); };
            Bind(z);
        }

        public void SendBack()
        {
            if (handle != IntPtr.Zero && !dismissing)
                SetWindowPos(handle, new IntPtr(1), 0, 0, 0, 0, 0x0013);
        }
        public void Dismiss() { dismissing = true; Close(); }
        public void Position()
        {
            if (modifying) return;
            var box = PlacementGrid.Resolve(zone);
            Left = box.Left; Top = box.Top; Width = box.Width; Height = box.Height;
        }
        public void Bind(Zone z)
        {
            zone = z; Title = "灵犀桌面 · " + z.Title;
            var old = Content as FrameworkElement;
            double offset = old != null && old.Tag is ScrollViewer ? ((ScrollViewer)old.Tag).VerticalOffset : 0;
            var panel = ZoneCard.Build(controller, zone, this);
            Content = panel;
            if (offset > 0) ((ScrollViewer)panel.Tag).ScrollToVerticalOffset(offset);
            Position();
        }

        void Record()
        {
            var screen = Screen.FromHandle(handle);
            var area = PlacementGrid.Area(screen);
            zone.Monitor = screen.DeviceName;
            zone.Left = Math.Max(0, Math.Min(Left - area.Left, area.Width - ActualWidth));
            zone.Top = Math.Max(0, Math.Min(Top - area.Top, area.Height - ActualHeight));
            zone.Width = Width;
            if (!zone.Fold) zone.Height = Height;
            zone.Placed = true;
            modifying = false;
            Position();
            controller.SaveLater();
        }

        internal void DragTitle(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2) { controller.Change(delegate { zone.Fold = !zone.Fold; }); return; }
            if (zone.Locked || e.LeftButton != MouseButtonState.Pressed) return;
            controller.Remember(); modifying = true;
            try { DragMove(); }
            catch (InvalidOperationException) { }
            finally { Record(); }
        }

        internal Thumb Gripper()
        {
            var grip = new Thumb { Width = 19, Height = 19, Cursor = Cursors.SizeNWSE,
                VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right,
                Background = Brushes.Transparent, Opacity = 0, ToolTip = "拖动调整大小" };
            grip.DragStarted += delegate { controller.Remember(); modifying = true; };
            grip.DragDelta += delegate(object s, DragDeltaEventArgs e) {
                var area = PlacementGrid.Area(Screen.FromHandle(handle));
                Width = Math.Max(206, Math.Min(area.Right-Left, Width + e.HorizontalChange));
                Height = Math.Max(132, Math.Min(area.Bottom-Top, Height + e.VerticalChange));
            };
            grip.DragCompleted += delegate { Record(); };
            return grip;
        }
    }

    internal static class ZoneCard
    {
        // 仅本进程本次会话内传递标识，拒绝外部文件拖放，避免意外移动原文件。
        static readonly string Transfer = "LingxiDesk." + Guid.NewGuid().ToString("N");

        internal static Border Build(DeskController c, Zone z, ZoneWindow host)
        {
            bool desktop = host != null;
            var items = c.In(z);
            double opacity = desktop ? c.Model.Opacity / 100.0 : 1;
            var surface = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
                BorderBrush = View.Brush(desktop ? "#90FFFFFF" : "#DFE7F1"), Background = View.Brush("#FFFFFF", opacity),
                AllowDrop = true, SnapsToDevicePixels = true };
            var grid = new Grid();
            surface.Child = grid;
            var dock = new DockPanel();
            grid.Children.Add(dock);
            var header = new DockPanel { Margin = new Thickness(12, 0, 7, 0), Height = 46, LastChildFill = true };
            var top = new Border { CornerRadius = z.Fold && desktop ? new CornerRadius(13) : new CornerRadius(13,13,0,0),
                Background = View.Brush(View.Tints[z.Tint], desktop ? .78 : .7), Child = header };
            View.Docked(dock, top, Dock.Top);
            var more = View.Tool("\uE712", "分区设置", delegate { });
            more.Click += delegate { c.ZoneOptions(z, more); };
            View.Docked(header, more, Dock.Right);
            View.Docked(header, View.Tool(z.Fold ? "\uE70D" : "\uE70E", z.Fold ? "展开" : "折叠",
                delegate { c.Change(delegate { z.Fold = !z.Fold; }); }), Dock.Right);
            var title = new DockPanel { Background = Brushes.Transparent, ToolTip = desktop && !z.Locked ? "拖动标题移动分区，双击折叠" : z.Title };
            if (desktop)
            {
                title.Cursor = z.Locked ? Cursors.Arrow : Cursors.SizeAll;
                title.MouseLeftButtonDown += host.DragTitle;
            }
            View.Docked(title, View.Symbol(z.Locked ? "\uE72E" : "\uE8B7", 16, View.Colors[z.Tint])).Margin = new Thickness(0,0,8,0);
            View.Docked(title, View.Text(items.Count.ToString(), 12, View.Muted), Dock.Right).Margin = new Thickness(5,0,5,0);
            title.Children.Add(View.Text(z.Title, 14, View.Ink, true));
            header.Children.Add(title);
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(5, 5, 4, 8),
                PanningMode = PanningMode.VerticalOnly };
            surface.Tag = scroll;
            dock.Children.Add(scroll);
            if (z.Fold)
            {
                if (!desktop) scroll.Content = View.Text("已折叠，仍可拖入图标", 12, View.Muted);
                else scroll.Visibility = Visibility.Collapsed;
            }
            else if (items.Count == 0)
            {
                var empty = View.Text("将图标拖到这里", 13, View.Muted);
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Margin = new Thickness(0, 22, 0, 0);
                scroll.Content = empty;
            }
            else
            {
                var wrap = new WrapPanel();
                foreach (var item in items) wrap.Children.Add(Tile(c, z, item));
                scroll.Content = wrap;
            }
            if (desktop && !z.Locked && !z.Fold)
            {
                var mark = View.Symbol("\uE784", 12, View.Muted);
                mark.HorizontalAlignment = HorizontalAlignment.Right; mark.VerticalAlignment = VerticalAlignment.Bottom;
                mark.Margin = new Thickness(0,0,5,4); mark.IsHitTestVisible = false;
                grid.Children.Add(mark); grid.Children.Add(host.Gripper());
            }
            var original = surface.BorderBrush;
            surface.PreviewDragOver += delegate(object sender, DragEventArgs e) {
                bool valid = e.Data.GetDataPresent(Transfer);
                e.Effects = valid ? DragDropEffects.Move : DragDropEffects.None;
                if (valid) surface.BorderBrush = View.Brush(View.Blue);
                e.Handled = true;
            };
            surface.DragLeave += delegate { surface.BorderBrush = original; };
            surface.Drop += delegate(object sender, DragEventArgs e) {
                surface.BorderBrush = original;
                if (!e.Data.GetDataPresent(Transfer)) return;
                string id = e.Data.GetData(Transfer) as string;
                if (id == null || !c.Items.ContainsKey(id)) return;
                string before = null;
                for (var el = e.OriginalSource as DependencyObject; el != null && el != surface; el = VisualTreeHelper.GetParent(el))
                {
                    var target = el as Button;
                    if (target != null && target.Tag is DeskItem) { before = ((DeskItem)target.Tag).Id; break; }
                }
                e.Effects = DragDropEffects.Move; e.Handled = true;
                c.Change(delegate { c.Model.Move(id, z.Key, before); z.Fold = false; });
            };
            return surface;
        }

        static Button Tile(DeskController c, Zone z, DeskItem item)
        {
            int size = c.Model.Size;
            var content = new StackPanel();
            if (item.Icon != null)
            {
                var pic = new Image { Source = item.Icon, Width = size, Height = size, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(pic, BitmapScalingMode.HighQuality);
                content.Children.Add(pic);
            }
            else
            {
                var image = View.Symbol(item.IsDirectory ? "\uE8B7" : "\uE8A5", size, View.Blue);
                image.HorizontalAlignment = HorizontalAlignment.Center;
                content.Children.Add(image);
            }
            var label = View.Text(item.Name, 12);
            label.TextAlignment = TextAlignment.Center;
            label.Margin = new Thickness(0, 5, 0, 0);
            content.Children.Add(label);
            var button = View.Button(item.Name, null, delegate { }, false, true);
            button.Content = content; button.Tag = item;
            button.Margin = new Thickness(1); button.Width = Math.Max(73, size + 38);
            button.Padding = new Thickness(4, 7, 4, 6);
            button.ToolTip = item.Name + (String.IsNullOrEmpty(item.Path) || item.Path.StartsWith("::") ? "" : Environment.NewLine + item.Path);
            button.PreviewMouseRightButtonDown += delegate { button.ContextMenu = c.ItemOptions(item, z); };
            button.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter) { e.Handled = true; c.RunItem(item, DeskItems.Open); }
                if (e.Key == Key.Apps) { e.Handled = true; View.Popup(button, c.ItemOptions(item, z)); }
            };
            Point start = new Point(); bool held = false;
            button.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                start = e.GetPosition(button);
                held = e.ClickCount == 1;
                if (e.ClickCount == 2) { e.Handled = true; c.RunItem(item, DeskItems.Open); }
            };
            button.PreviewMouseLeftButtonUp += delegate { held = false; };
            button.LostMouseCapture += delegate { held = false; };
            button.PreviewMouseMove += delegate(object sender, MouseEventArgs e) {
                if (!held || e.LeftButton != MouseButtonState.Pressed) return;
                if ((e.GetPosition(button) - start).Length < 6) return;
                held = false; button.ReleaseMouseCapture();
                DragDrop.DoDragDrop(button, new DataObject(Transfer, item.Id), DragDropEffects.Move);
            };
            return button;
        }
    }
}

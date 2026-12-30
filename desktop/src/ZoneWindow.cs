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
            double w = Math.Max(z.MinWidth, Math.Min(area.Width - 8, z.AutoFit && z.FitWidth>0 ? z.FitWidth : z.Width));
            double h = z.Fold ? 48 : Math.Max(z.MinHeight, Math.Min(area.Height - 8, z.AutoFit && z.FitHeight>0 ? z.FitHeight : z.Height));
            return new Rect(area.Left + Math.Max(0, Math.Min(z.Left, area.Width - w)),
                area.Top + Math.Max(0, Math.Min(z.Top, area.Height - h)), w, h);
        }

        internal static void Assign(List<Zone> panels, bool reset, Zone appearing = null)
        {
            // 每个屏幕单独记住偏移量，拔掉副屏时只临时回到可见区域。
            var all=panels;
            var drawers=all.Where(z=>z.DrawerId!=null).GroupBy(z=>z.DrawerId)
                .Select(g=>g.OrderBy(p=>p.DrawerOrder).ToList()).ToDictionary(g=>g[0]);
            panels=all.Where(z=>!z.StackHidden && (z.DrawerId==null || drawers.ContainsKey(z))).ToList();
            Func<Zone,Rect> footprint=delegate(Zone z) {
                var rect=Resolve(z);
                if (drawers.ContainsKey(z)) rect.Height=DrawerLayout.Span(drawers[z]);
                return rect;
            };
            if (reset) foreach (var z in panels) if (!z.Locked) z.Placed = false;
            var primary = Screen.PrimaryScreen;
            // 未分类隐藏期间，旧位置可能已被别的组件占用。仅在明显遮挡时重新寻找空位。
            Zone relocate = null;
            if (appearing != null && appearing.DrawerId==null && appearing.Placed && !appearing.Locked && appearing.Monitor == primary.DeviceName)
            {
                var box = Resolve(appearing);
                foreach (var other in panels.Where(z=>z != appearing && z.Placed))
                {
                    var overlap = Rect.Intersect(box, Resolve(other));
                    if (!overlap.IsEmpty && overlap.Width * overlap.Height > box.Width * box.Height * .5)
                    { relocate = appearing; break; }
                }
            }
            var used = panels.Where(z => z.Placed && z!=relocate).Select(footprint).ToList();
            var a = Area(primary);
            const double gap = 14;
            int columns = Math.Max(1, (int)((a.Width - gap) / 337));
            int rows = Math.Max(1, (int)((a.Height - gap) / 240));
            while (columns * rows < panels.Count)
            {
                if ((a.Height - gap) / (rows+1) >= 171) rows++;
                else if ((a.Width - gap) / (columns+1) >= 232) columns++;
                else break;
            }
            double width = Math.Floor(Math.Min(366, (a.Width-gap)/columns-gap));
            double height = Math.Floor(Math.Min(260, (a.Height-gap)/rows-gap));
            foreach (var z in panels.Where(x => !x.Placed || x==relocate))
            {
                z.Monitor = primary.DeviceName;
                if (!z.IsWidget && !z.AutoFit && z!=relocate) { z.Width = width; z.Height = height; }
                double w = footprint(z).Width, h = footprint(z).Height;
                // 借用相邻窗口的边缘定位，组件优先靠右，图标分区优先靠左。
                var xs = new List<double> { gap, a.Width - w - gap };
                var ys = new List<double> { gap, a.Height - h - gap };
                foreach (var r in used)
                {
                    xs.Add(r.Right - a.Left + gap); xs.Add(r.Left - a.Left - w - gap);
                    ys.Add(r.Bottom - a.Top + gap); ys.Add(r.Top - a.Top - h - gap);
                }
                bool found = false;
                var tops = ys.Distinct().Where(y=>y >= 0 && y+h <= a.Height).OrderBy(y=>y).ToList();
                foreach (double left in xs.Distinct().Where(x=>x >= 0 && x+w <= a.Width).OrderBy(x=>z.IsWidget ? -x : x))
                {
                    foreach (double top in tops)
                    {
                        var box = new Rect(a.Left+left, a.Top+top, w, h);
                        if (used.Any(p => p.IntersectsWith(box))) continue;
                        z.Left = left; z.Top = top; found = true;
                        break;
                    }
                    if (found) break;
                }
                if (!found)
                {
                    z.Left = Math.Max(0, a.Width-w-gap-19*(used.Count%6));
                    z.Top = Math.Max(0, Math.Min(a.Height-h, gap + 36*(used.Count%8)));
                }
                used.Add(footprint(z)); z.Placed = true;
            }
            foreach (var pair in drawers) DrawerLayout.Place(pair.Value,pair.Key);
            PanelLayout.Sync(all);
        }
    }

    internal sealed partial class ZoneWindow : Window
    {
        const int Extended = -20, Tool = 0x80;
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetLong(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint="SetWindowLongW")] static extern int SetLong(IntPtr hwnd, int index, int style);
        readonly DeskController controller;
        Zone zone;
        string widgetStyle,surfaceId;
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
            KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape && !zone.IsWidget) { controller.ClearPicks(); e.Handled = true; }
            };
            PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if (e.Key==Key.Escape && overview!=null) { CloseOverview(); e.Handled=true; }
            };
            Bind(z);
        }

        public void SendBack()
        {
            if (handle != IntPtr.Zero && !dismissing)
                SetWindowPos(handle, new IntPtr(1), 0, 0, 0, 0, 0x0013);
        }
        public void Dismiss() { dismissing = true; StopFrames(); Close(); }
        public void Position()
        {
            if (modifying) return;
            if (zone.AutoFit) controller.Refit(zone);
            var box = PlacementGrid.Resolve(controller.DisplayPanel(zone));
            if (InMotion && destination==box) return;
            FinishMotion();
            SetBox(box);
        }
        public void Bind(Zone z)
        {
            // 图标刷新时保留便签和待办的输入焦点、选区以及未完成的输入法组合。
            string style = String.Join("|", z.Kind, z.Tint, z.Locked, z.Fold, controller.Model.Alpha(z),controller.Model.Ink(z),z.StackId,controller.Model.Members(z).Count,
                Appearance.For(controller.Model,z).Id, z.ContentRevision,
                z.Clock12, z.ClockSeconds, z.NoSecondHand, z.NoteSize, z.HideDone, z.FollowAgenda,z.PublicAgenda, z.Title);
            if (z.StackHidden) CloseOverview();
            if (z.IsWidget && z.Kind!="weather" && zone == z && widgetStyle == style) { Position(); return; }
            CloseOverview();
            widgetStyle = style;
            zone = z; Title = "灵犀桌面管家 · " + z.Title;
            var old = Content as FrameworkElement;
            double offset = old != null && old.Tag is ScrollViewer ? ((ScrollViewer)old.Tag).VerticalOffset : 0;
            if (zone.AutoFit) controller.Refit(zone);
            var view=controller.DisplayPanel(zone);
            var panel = ZoneCard.Build(controller, zone, this);
            if (offset > 0 && panel.Tag is ScrollViewer) ((ScrollViewer)panel.Tag).ScrollToVerticalOffset(offset);
            Present(panel,PlacementGrid.Resolve(view),view.Fold);
            var id=Appearance.For(controller.Model,z).Id;
            if (IsVisible && surfaceId!=null && surfaceId!=id) Fluent.Enter(panel,250,0);
            surfaceId=id;
        }

        void Record()
        {
            var screen = Screen.FromHandle(handle);
            var area = PlacementGrid.Area(screen);
            if (zone.DrawerId!=null)
            {
                var head=controller.Model.Drawer(zone)[0];
                head.Top=Math.Max(0,Top-area.Top-(zone.Top-head.Top));
                head.Left=Math.Max(0,Left-area.Left);
                head.Monitor=screen.DeviceName; head.Placed=true;
                modifying=false; controller.Update(); controller.SaveLater();
                return;
            }
            zone.Monitor = screen.DeviceName;
            zone.Left = Math.Max(0, Math.Min(Left - area.Left, area.Width - ActualWidth));
            zone.Top = Math.Max(0, Math.Min(Top - area.Top, area.Height - ActualHeight));
            if (!zone.AutoFit) { zone.Width = Width; if (!zone.Fold) zone.Height = Height; }
            zone.Placed = true;
            PanelLayout.Sync(controller.Model.Members(zone));
            modifying = false;
            Position();
            controller.SaveLater();
        }

        internal void BindTitle(Border header,TextBlock heading)
        {
            TitleBar=header;
            header.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs args) {
                if (!modifying && Keyboard.Modifiers==ModifierKeys.None && controller.TurnStack(zone,args.Delta))
                    args.Handled=true;
            };
            ZoneCard.BindPress(header,zone,delegate { if (!modifying && zone.Kind!="search") controller.ToggleFold(zone); },delegate {
                if (modifying) return;
                if (zone.Locked) return;
                FinishMotion();
                double left=Left,top=Top;
                modifying=true;
                string original=heading.Text;
                EventHandler preview=delegate {
                    var target=(Keyboard.Modifiers & ModifierKeys.Alt)!=0 ? null :
                        controller.DrawerTarget(zone,new Rect(Left,Top,Width,Height),DropPoint());
                    heading.Text=target==null ? original : "松开加入「"+target.Title+"」下方";
                };
                if (!zone.IsWidget && zone.DrawerId==null) LocationChanged+=preview;
                try
                {
                    using (var guides=controller.Model.AlignPanels ? new AlignmentGuides(handle,controller,zone) : null)
                        DragMove();
                }
                catch (InvalidOperationException) { }
                finally
                {
                    LocationChanged-=preview;
                    heading.Text=original;
                    modifying=false;
                    if (left!=Left || top!=Top)
                    {
                        FinishDrop();
                    }
                }
            });
        }

        Point DropPoint()
        {
            var pointer=Mouse.GetPosition(this);
            pointer.Offset(Left,Top);
            return pointer;
        }

        void FinishDrop()
        {
            var drop=new Rect(Left,Top,Width,Height);
            if (!zone.IsWidget && (Keyboard.Modifiers & ModifierKeys.Alt)==0 &&
                controller.DropDrawer(zone,drop,DropPoint())) return;
            bool full;
            if (controller.StackAt(zone,drop,out full)) controller.Update();
            else if (full)
            {
                Position();
                View.Notice("每组最多叠放 9 个组件。合并会超出上限，已回到原位。");
            }
            else { controller.Remember(); Record(); }
        }

        internal Thumb Gripper()
        {
            var grip = new Thumb { Width = 19, Height = 19, Cursor = Cursors.SizeNWSE,
                VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right,
                Background = Brushes.Transparent, Opacity = 0, ToolTip = "拖动调整大小" };
            AlignmentGuides guides=null;
            Point origin=new Point();
            double startWidth=0,startHeight=0,minWidth=0,minHeight=0;
            bool fit=false;
            Action cleanup=delegate { if (guides!=null) guides.Dispose(); guides=null; };
            grip.DragStarted+=delegate {
                FinishMotion(); controller.Remember(); modifying=true;
                var members=controller.Model.Members(zone);
                minWidth=members.Max(m=>m.MinWidth); minHeight=members.Max(m=>m.MinHeight);
                fit=zone.AutoFit; startWidth=Width; startHeight=Height;
                origin=Mouse.GetPosition(this);
                if (controller.Model.AlignPanels) guides=new AlignmentGuides(handle,controller,zone,true);
            };
            grip.DragDelta+=delegate {
                var point=Mouse.GetPosition(this);
                var area=PlacementGrid.Area(Screen.FromHandle(handle));
                zone.AutoFit=false;
                double w=Math.Max(minWidth,Math.Min(area.Right-Left,startWidth+point.X-origin.X));
                double h=Math.Max(minHeight,Math.Min(area.Bottom-Top,startHeight+point.Y-origin.Y));
                var rect=new Rect(Left,Top,w,h);
                if (guides!=null) rect=guides.Apply(rect,area,true,minWidth,minHeight);
                Width=rect.Width; Height=rect.Height;
            };
            grip.DragCompleted+=delegate(object sender,DragCompletedEventArgs args) {
                cleanup();
                if (args.Canceled) { Width=startWidth; Height=startHeight; zone.AutoFit=fit; }
                Record();
            };
            grip.Unloaded+=delegate { cleanup(); };
            return grip;
        }
    }

    internal static class ZoneCard
    {
        // 进程内按标识整理，外部拖放仅匹配已知桌面路径。
        internal static readonly string Transfer = "LingxiDesk." + Guid.NewGuid().ToString("N");

        // 在鼠标抬起时判断单击。拖动、取消捕获及标题栏内的按钮不触发收放。
        internal static void BindPress(Border header,Zone zone,Action tap,Action drag)
        {
            bool pressed=false;
            Point start=new Point();
            header.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e) {
                if (e.LeftButton!=MouseButtonState.Pressed) return;
                if (zone.IsWidget && e.ClickCount==2) { e.Handled=true; return; }
                start=e.GetPosition(header);
                pressed=header.CaptureMouse();
                e.Handled=true;
            };
            header.LostMouseCapture+=delegate { pressed=false; };
            header.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e) {
                if (!pressed) return;
                pressed=false;
                bool click=IsTitleTap(start,e.GetPosition(header),header.RenderSize);
                header.ReleaseMouseCapture();
                if (click) tap();
                e.Handled=true;
            };
            header.MouseMove+=delegate(object sender,MouseEventArgs e) {
                if (!pressed || e.LeftButton!=MouseButtonState.Pressed ||
                    (e.GetPosition(header)-start).Length<5) return;
                pressed=false;
                header.ReleaseMouseCapture();
                if (drag!=null) drag();
            };
        }

        internal static bool IsTitleTap(Point start,Point end,Size size)
        {
            return (end-start).Length<5 && new Rect(size).Contains(end);
        }

        internal static Border Build(DeskController c, Zone z, ZoneWindow host)
        {
            bool desktop = host != null;
            bool folded=desktop ? c.DisplayPanel(z).Fold : z.Fold;
            var items = z.IsWidget ? null : c.In(z);
            var theme = Appearance.For(c.Model,z);
            double opacity = c.Model.Alpha(z) / 100.0;
            var surface = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
                BorderBrush = View.Brush(desktop ? "#90FFFFFF" : "#D6E2EE"), Background = theme.Surface(z.Tint,opacity),
                AllowDrop = !z.IsWidget, SnapsToDevicePixels = true };
            var grid = new Grid();
            surface.Child = grid;
            surface.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e) {
                if (c.Selected.Count!=0 && Keyboard.Modifiers==ModifierKeys.None)
                    c.ClearOutsideTile(e.OriginalSource as DependencyObject);
            };
            WidgetPalette.Install(surface,theme);
            if (z.IsWidget) GlassScroll.Apply(surface,theme.Dark,desktop && !z.Locked,opacity<=.4);
            if (theme.Glass) GlassSurface.Decorate(surface,grid,z.Tint,opacity,20,true);
            if (opacity==0)
            {
                WidgetPalette.ClearBackgrounds(surface);
                surface.BorderBrush=View.Brush("#97607992");
                // 分层窗口会把完全透明像素的点击交给壁纸。仅在桌面保留最低可命中透明度。
                if (desktop) surface.Background=View.Brush("#01000000");
                grid.Children.Add(new Border { CornerRadius=new CornerRadius(surface.CornerRadius.TopLeft-1),
                    BorderBrush=View.Brush("#90FFFFFF"), BorderThickness=new Thickness(1),IsHitTestVisible=false });
            }
            string ink=c.Model.Ink(z);
            Action<double> contrast=null;
            if (opacity<=.55)
            {
                if (!desktop) WidgetPalette.Contrast(surface,theme,opacity,RuntimeOptions.Dark ? 40 : 246,ink);
                else if (ink=="light" || ink=="dark") WidgetPalette.Contrast(surface,theme,opacity,0,ink);
                else contrast=light=>WidgetPalette.Contrast(surface,theme,opacity,light,null);
            }
            if (desktop && c.TestFolder==null && !SystemParameters.HighContrast && (theme.Glass || contrast!=null))
            {
                bool frost=theme.Glass && opacity>0;
                var layer=frost ? GlassSurface.Backdrop(surface) : surface;
                if (frost) layer.Opacity=Math.Sqrt(opacity);
                WallpaperFrost.Attach(host,layer,frost ? opacity : 0,contrast);
            }
            var dock = new DockPanel();
            grid.Children.Add(dock);
            var header = new DockPanel { Margin = new Thickness(12, 0, 7, 0), Height = 46, LastChildFill = true };
            var top = new Border { CornerRadius = folded && desktop ? new CornerRadius(13) : new CornerRadius(13,13,0,0),
                Background = Brushes.Transparent, Child = header };
            View.Docked(dock, top, Dock.Top);
            var more = View.Tool("\uE712", z.IsWidget ? "组件设置" : "分区设置", delegate { });
            more.Click += delegate { c.ZoneOptions(z, more); };
            View.Docked(header, more, Dock.Right);
            var fold = View.Tool(folded ? "\uE70D" : "\uE70E", folded ? "展开" : "折叠",
                delegate { c.ToggleFold(z); });
            View.Docked(header, fold, Dock.Right);
            var title = new DockPanel { Background = Brushes.Transparent, ToolTip = desktop ? (z.IsWidget ? "单击折叠或展开，拖动可移动或叠放" : z.DrawerId==null ? "单击收放，拖到其他分区上组成抽屉，按住 Alt 只移动" : "单击收放，拖动移动整组抽屉") : z.Title };
            if (desktop)
            {
                title.Cursor = z.Locked ? Cursors.Arrow : Cursors.SizeAll;
            }
            else
            {
                title.Cursor=Cursors.Hand;
                title.ToolTip=z.Title+" · 单击折叠或展开";
                if (z.Kind!="search") BindPress(top,z,delegate { c.ToggleFold(z); },null);
            }
            if (z.Kind=="search")
            {
                title.ToolTip=desktop ? "拖动标题或放大镜移动，点右侧箭头收放。折叠后仍可搜索。" : "点右侧箭头收放，折叠后仍可搜索";
                if (!desktop) title.Cursor=Cursors.Arrow;
            }
            string glyph = z.IsWidget ? WidgetCatalog.Get(z.Kind).Icon : "\uE8B7";
            var emblem=View.Docked(title, View.Symbol(z.Locked ? "\uE72E" : glyph, 16, View.Colors[z.Tint]));
            emblem.Margin = new Thickness(0,0,8,0);
            string caption = folded && z.City != null ? z.Title + " · " + z.City.Name : z.Title;
            if (z.StackId!=null)
            {
                var members=c.Model.Members(z);
                var label=View.Text((members.IndexOf(z)+1)+" / "+members.Count,12,View.Muted,true);
                GlassSurface.Protect(label,theme,opacity);
                if (desktop)
                {
                    var tag=View.Docked(title,View.Button("查看叠放组件",null,host.OpenOverview,false,true),Dock.Right);
                    tag.Content=label; tag.Padding=new Thickness(8,3,8,3); tag.Margin=new Thickness(3,0,0,0);
                    tag.MinHeight=0; tag.Height=30;
                    tag.ToolTip="点击查看全部组件，在标题栏滚动切换";
                }
                else View.Docked(title,label,Dock.Right).Margin=new Thickness(5,0,4,0);
            }
            var heading=View.Text(caption, 14, View.Ink, true);
            if (desktop) host.BindTitle(top,heading);
            GlassSurface.Protect(heading,theme,opacity);
            GlassSurface.Protect(emblem,theme,opacity);
            GlassSurface.Protect((TextBlock)((StackPanel)more.Content).Children[0],theme,opacity);
            GlassSurface.Protect((TextBlock)((StackPanel)fold.Content).Children[0],theme,opacity);
            if (!z.IsWidget)
            {
                var count=View.Docked(title, View.Text(items.Count.ToString(), 12, View.Muted), Dock.Right);
                count.Margin = new Thickness(5,0,5,0);
                heading.HorizontalAlignment=HorizontalAlignment.Left;
                GlassSurface.Protect(count,theme,opacity);
            }
            if (folded && z.Kind=="search") title.Children.Add(SearchCard.Compact(c));
            else title.Children.Add(heading);
            header.Children.Add(title);
            if (folded || (!z.IsWidget && items.Count == 0))
            {
                string hint = folded ? (z.IsWidget ? "已折叠" : "已折叠，仍可拖入图标") : "将图标拖到这里";
                var empty = View.Text(hint, 13, View.Muted);
                GlassSurface.Protect(empty,theme,opacity);
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                if (folded && desktop) empty.Visibility = Visibility.Collapsed;
                dock.Children.Add(empty);
            }
            else if (z.Kind=="weather") dock.Children.Add(WeatherCard.Build(c,z,!desktop));
            else if (z.Kind=="search") dock.Children.Add(SearchCard.Build(c,z,!desktop));
            else if (z.Kind=="progress" || z.Kind=="photos") dock.Children.Add(LibraryCard.Build(c,z,!desktop));
            else if (z.Kind=="parcel") dock.Children.Add(ParcelCard.Build(c,z,!desktop,
                delegate(string text) { c.ShareText(more,text,true); }));
            else if (z.Kind=="ocr") dock.Children.Add(OcrCard.Build(c,z,!desktop));
            else if (z.Kind=="chat" || z.Kind=="knowledge") dock.Children.Add(ConversationCard.Build(c,z,!desktop));
            else if (desktop && z.Kind=="note") dock.Children.Add(new NotebookView(c,z).Root);
            else if (desktop && z.Kind=="todo") dock.Children.Add(new TaskView(c,z).Root);
            else if (z.Kind=="calendar") dock.Children.Add(new AgendaCard(z,!desktop,c).Root);
            else if (!desktop && z.Kind=="note" && !String.IsNullOrEmpty(z.SharedPage))
            {
                var copy=z.Copy(); copy.Text=c.Page(z).Body;
                dock.Children.Add(WidgetContent.Build(copy,c.SaveLater,true));
            }
            else if (z.IsWidget) dock.Children.Add(WidgetContent.Build(z, c.SaveLater, !desktop));
            else
            {
                var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(5, 1, 4, 8),
                    PanningMode = PanningMode.VerticalOnly };
                GlassScroll.Apply(scroll,theme.Dark,desktop && !z.Locked,opacity<=.4);
                // 分区内已经滚到边缘时，滚轮继续滚动外层面板。
                if (!desktop) scroll.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e) {
                    if ((e.Delta > 0 && scroll.VerticalOffset > 0) ||
                        (e.Delta < 0 && scroll.VerticalOffset < scroll.ScrollableHeight)) return;
                    e.Handled = true;
                    surface.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice,e.Timestamp,e.Delta) {
                        RoutedEvent = UIElement.MouseWheelEvent, Source = surface });
                };
                surface.Tag = scroll;
                dock.Children.Add(scroll);
                var wrap = new WrapPanel();
                if (z.AutoFit && z.Columns>0) { wrap.MaxWidth=z.Columns*PanelLayout.CellWidth(c.Model.Size); wrap.HorizontalAlignment=HorizontalAlignment.Left; }
                foreach (var item in items) wrap.Children.Add(Tile(c, z, item,theme));
                scroll.Content = wrap;
            }
            if (desktop && !z.Locked && !folded && z.DrawerId==null)
            {
                var mark = View.Symbol("\uE784", 12, View.Muted);
                GlassSurface.Protect(mark,theme,opacity);
                mark.HorizontalAlignment = HorizontalAlignment.Right; mark.VerticalAlignment = VerticalAlignment.Bottom;
                mark.Margin = new Thickness(0,0,5,4); mark.IsHitTestVisible = false;
                grid.Children.Add(mark); grid.Children.Add(host.Gripper());
            }
            if (z.IsWidget) return surface;
            var original = surface.BorderBrush;
            DragEventHandler over=delegate(object sender,DragEventArgs e) {
                string[] ignored;
                e.Effects=c.DragItems(e.Data,e.AllowedEffects,out ignored);
                if (e.Effects!=DragDropEffects.None)
                {
                    if (surface.BorderBrush==original) surface.BorderBrush=View.Brush(View.Blue);
                    if (desktop) c.Hover(z);
                }
                e.Handled=true;
            };
            surface.PreviewDragEnter+=over;
            surface.PreviewDragOver+=over;
            surface.PreviewDragLeave+=delegate {
                surface.BorderBrush=original;
                if (desktop) c.LeaveHover();
            };
            surface.PreviewDrop += delegate(object sender, DragEventArgs e) {
                surface.BorderBrush = original;
                string[] ids;
                e.Effects=c.DragItems(e.Data,e.AllowedEffects,out ids,true);
                e.Handled=true;
                if (e.Effects==DragDropEffects.None) { c.EndHover(); return; }
                string before = null;
                for (var el = e.OriginalSource as DependencyObject; el != null && el != surface; el = VisualTreeHelper.GetParent(el))
                {
                    var target = el as Button;
                    if (target != null && target.Tag is DeskItem) { before = ((DeskItem)target.Tag).Id; break; }
                }
                if (ids.Length==0 || ids.Contains(before)) { c.EndHover(); return; }
                c.EndHover(false);
                c.MoveItems(ids,z.Key,before,true);
            };
            return surface;
        }

        static Button Tile(DeskController c, Zone z, DeskItem item, Appearance theme)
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
                var image = View.Symbol(item.IsDirectory ? "\uE8B7" : "\uE8A5", size, View.Colors[z.Tint]);
                image.HorizontalAlignment = HorizontalAlignment.Center;
                content.Children.Add(image);
            }
            var label = View.Text(item.Name,12,View.Ink);
            label.TextAlignment = TextAlignment.Center;
            label.Margin = new Thickness(0, 5, 0, 0);
            content.Children.Add(label);
            var button = View.Button(item.Name, null, delegate { }, false, true);
            GlassSurface.Protect(label,theme,c.Model.Alpha(z)/100.0,button);
            button.Content = content; button.Tag = item;
            button.FocusVisualStyle=null;
            button.BorderThickness = new Thickness(1);
            c.Track(button);
            button.Margin = new Thickness(1); button.Width = PanelLayout.CellWidth(size)-2;
            if (z.AutoFit) button.Height=PanelLayout.CellHeight(size)-2;
            button.Padding = new Thickness(4, 7, 4, 6);
            button.ToolTip = item.Name + (String.IsNullOrEmpty(item.Path) || item.Path.StartsWith("::") ? "" : Environment.NewLine + item.Path);
            bool systemMenu=false;
            button.PreviewMouseRightButtonDown += delegate {
                if (!c.Selected.Contains(item.Id)) c.Pick(item.Id,z,false,false);
                systemMenu=(Keyboard.Modifiers & ModifierKeys.Shift)!=0;
                button.ContextMenu = systemMenu ? null : c.ItemOptions(item,z,Window.GetWindow(button));
            };
            button.PreviewMouseRightButtonUp+=delegate(object sender,MouseButtonEventArgs e) {
                if (!systemMenu) return;
                systemMenu=false; e.Handled=true;
                c.NativeOptions(c.PickedFor(item.Id),Window.GetWindow(button));
            };
            button.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                c.PickKeys(z,item,e);
                if (e.Key == Key.Enter) { e.Handled = true; c.RunItem(item, DeskItems.Open); }
                if (e.Key == Key.Apps) { e.Handled = true; View.Popup(button, c.ItemOptions(item,z,Window.GetWindow(button))); }
            };
            Point start = new Point(); bool held = false, pending = false, toggle = false;
            button.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                start = e.GetPosition(button);
                toggle = c.Picking || (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                bool range = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                held = true;
                // 先保留已有多选，松开且未开始拖动时再切换当前项。
                pending = !range && c.Selected.Contains(item.Id);
                if (!pending) c.Pick(item.Id,z,toggle,range);
                if (e.ClickCount == 2 && !toggle && !range)
                {
                    held = pending = false;
                    e.Handled = true; c.RunItem(item, DeskItems.Open);
                }
            };
            button.PreviewMouseLeftButtonUp += delegate {
                if (held && pending) c.Pick(item.Id,z,toggle,false);
                held = pending = false;
            };
            button.LostMouseCapture += delegate { held = pending = false; };
            button.PreviewMouseMove += delegate(object sender, MouseEventArgs e) {
                if (!held || e.LeftButton != MouseButtonState.Pressed) return;
                if ((e.GetPosition(button) - start).Length < 6) return;
                held = false; button.ReleaseMouseCapture();
                try { DragDrop.DoDragDrop(button, new DataObject(Transfer, item.Id), DragDropEffects.Move | DragDropEffects.Copy); }
                finally { c.EndHover(); }
            };
            return button;
        }
    }
}

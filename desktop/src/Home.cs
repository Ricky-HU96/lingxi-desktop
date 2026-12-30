using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace LingxiDesk
{
    internal sealed class Home : Window
    {
        readonly DeskController c;
        readonly DockPanel top = new DockPanel();
        readonly TextBlock status = View.Text("", 12, View.Muted);
        readonly UniformGrid groups = new UniformGrid { Columns = 2 };
        readonly WrapPanel commands = new WrapPanel();
        readonly StackPanel picking = View.Row();
        readonly TextBlock picked = View.Text("",13,View.Blue,true);
        readonly Button move, release;
        readonly StackPanel body = new StackPanel();
        Button multi, undo, connection;
        readonly ScrollViewer scroll;
        internal bool ClosingApp, WidgetsPage;
        bool hasInbox;

        internal Home(DeskController controller)
        {
            c = controller;
            Title = "灵犀桌面整理"; Icon = View.AppIcon;
            Width = Math.Min(976, SystemParameters.WorkArea.Width-24);
            Height = Math.Min(710, SystemParameters.WorkArea.Height-28);
            MinWidth = Math.Min(760, Width); MinHeight = Math.Min(470, Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen; FontFamily = View.Font;
            UseLayoutRounding = true;
            Background = View.Brush(View.Paper);
            var root = new DockPanel();
            Content = root;
            View.Docked(root, new Border { Background = Brushes.White, Padding = new Thickness(26,22,26,20), Child = top }, Dock.Top);
            View.Docked(root, commands, Dock.Top).Margin = new Thickness(24,16,24,10);
            var bottom = new DockPanel();
            var exit = View.Button("退出", "\uE7E8", c.Quit, false, true);
            exit.Margin = new Thickness(8,0,0,0);
            View.Docked(bottom, exit, Dock.Right);
            var ver = View.Text("0.6.4", 12, View.Muted);
            View.Docked(bottom, ver, Dock.Right);
            var footer = new Grid();
            footer.Children.Add(status);
            picked.Margin = new Thickness(0,0,14,0);
            picking.Children.Add(picked);
            move = View.Button("移动到…", "\uE8DE", delegate {
                var menu = new ContextMenu();
                c.Destinations(menu,c.PickedFor(null));
                View.Popup(move,menu);
            },true);
            release = View.Button("移出分区", "\uE8A7", delegate { c.MoveItems(c.PickedFor(null),null,null); });
            release.ToolTip = "将已选图标放入「未分类」";
            picking.Children.Add(move); picking.Children.Add(release);
            picking.Children.Add(View.Button("取消选择",null,c.ClearPicks,false,true));
            footer.Children.Add(picking);
            bottom.Children.Add(footer);
            View.Docked(root,new Border { Child = bottom, Background = Brushes.White, BorderBrush = View.Brush("#DFE7F1"),
                BorderThickness = new Thickness(0,1,0,0), Padding = new Thickness(26,7,18,7) }, Dock.Bottom);
            scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(18,0,18,14) };
            root.Children.Add(scroll);
            SizeChanged += delegate { groups.Columns = ActualWidth >= 1330 ? 3 : ActualWidth < 720 ? 1 : 2; };
            KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) { c.ClearPicks(); e.Handled = true; }
                if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && !(e.OriginalSource is TextBoxBase)) { c.Undo(); e.Handled = true; }
            };
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) {
                if (ClosingApp) return;
                e.Cancel = true;
                if (c.Active) Hide();
                else Dispatcher.BeginInvoke(new Action(c.Quit));
            };
        }

        internal void Status(string value) { status.Text = value; status.ToolTip = value; }
        internal void Switch(bool widgets)
        {
            c.ClearPicks();
            WidgetsPage = widgets;
            Refresh();
            scroll.ScrollToTop();
        }

        internal void ScrollLast()
        {
            Dispatcher.BeginInvoke(new Action(scroll.ScrollToEnd),System.Windows.Threading.DispatcherPriority.Loaded);
        }

        internal void UpdatePicks()
        {
            bool show = !WidgetsPage && (c.Picking || c.Selected.Count > 0);
            status.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            picking.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            picked.Text = c.Selected.Count == 0 ? "点击图标进行多选" : "已选 " + c.Selected.Count + " 项";
            move.IsEnabled = c.Selected.Count > 0;
            release.IsEnabled = c.Selected.Any(id => {
                var z = c.Model.Find(c.Model.For(id));
                return z != null && z.Type != Layout.Inbox;
            });
            if (multi != null) multi.Background = c.Picking ? View.Brush("#D4EBFF") : Brushes.White;
        }

        internal void UpdateUndo()
        {
            if (undo != null) undo.IsEnabled = c.CanUndo;
        }

        void Preferences(FrameworkElement origin)
        {
            View.Popup(origin,SettingsMenu());
        }

        internal ContextMenu SettingsMenu()
        {
            var menu = new ContextMenu();
            View.Menu(menu,"摆放模式 · 对齐辅助线",delegate { c.Change(delegate { c.Model.AlignPanels=!c.Model.AlignPanels; }); },c.Model.AlignPanels)
                .ToolTip="拖动标题时对齐边缘和中心，按住 Alt 暂停吸附";
            View.Menu(menu, "自动分类新图标", delegate { c.Change(delegate { c.Model.Auto = !c.Model.Auto; }); }, c.Model.Auto);
            menu.Items.Add(new Separator());
            var sizes = View.Menu(menu, "图标大小", null);
            foreach (int value in new [] { 28,36,44,52 })
            {
                int v = value;
                View.Menu(sizes, v + " 像素", delegate { c.Change(delegate { c.Model.Size = v; }); }, v == c.Model.Size);
            }
            bool widgets=WidgetsPage;
            var opacity = View.Menu(menu, widgets ? "组件背景不透明度" : "分区背景不透明度", null);
            foreach (int value in new [] { 10,20,30,40,55,75,91,100 })
            {
                int v = value;
                View.Menu(opacity, v + "%", delegate { c.Change(delegate { c.Model.SplitAppearance();
                    if (widgets) c.Model.WidgetOpacity=v; else c.Model.Opacity=v;
                }); }, v == c.Model.Alpha(widgets));
            }
            var ink=View.Menu(menu,widgets ? "低不透明度组件文字" : "低不透明度分区文字",null);
            string setting=widgets ? c.Model.WidgetLowInk : c.Model.LowInk;
            foreach (string label in new [] { "自动适应壁纸","浅色文字","深色文字" })
            {
                string mode=label=="浅色文字" ? "light" : label=="深色文字" ? "dark" : null;
                View.Menu(ink,label,delegate { c.Change(delegate {
                    if (widgets) c.Model.WidgetLowInk=mode; else c.Model.LowInk=mode;
                }); },mode==setting);
            }
            View.Menu(menu, "使用说明", delegate {
                View.Notice("双击打开图标，Shift 加右键打开系统菜单。点「多选」或按住 Ctrl 点选，按住 Shift 连选，Ctrl+A 全选当前区，Esc 取消。拖动已选项或右键移动。Ctrl+Z 可在面板撤销整批操作。\n\n「移出分区」或移除分区会把图标送回「未分类」，空时自动隐藏。手动分组优先，右键「按类型归类」可重新分类。\n\n在「组件中心」添加组件。启用后直接在桌面编辑，分区单击标题折叠，拖动标题移动。组件拖到另一张卡片上可叠放，标题栏滚动切换，正文滚动浏览。「…」可换主题、锁定位置或移除。\n\n还原或退出可恢复原桌面。布局和组件内容会保留。");
            });
            return menu;
        }

        // 登录变化只更新入口，各卡片自行清理会话，避免重建整页导致离线取字或搜索中断。
        internal void UpdateConnection()
        {
            int index = connection == null ? -1 : commands.Children.IndexOf(connection);
            if (index >= 0) commands.Children.RemoveAt(index);
            connection = View.Button(c.Lingxi.Connected ? "灵犀已连接" : "连接灵犀", "\uE71B",
                delegate { c.ConnectLingxi(this); });
            connection.ToolTip = c.Lingxi.Connected ? c.Lingxi.Label : "按需连接本机或远程灵犀，桌面快搜和取字可独立使用";
            connection.Margin = new Thickness(0,0,7,5);
            connection.Padding = new Thickness(10,8,10,8);
            commands.Children.Insert(index >= 0 ? index : commands.Children.Count, connection);
        }

        internal void Refresh()
        {
            top.Children.Clear(); commands.Children.Clear(); body.Children.Clear(); groups.Children.Clear();
            var zones = c.VisibleZones();
            var widgets = c.Model.Widgets.Where(w => !w.Archived && WidgetCatalog.Known(w.Kind)).ToList();
            multi = null;
            var action = View.Button(c.WidgetsOnly ? "收起全部组件" : c.Active ? "还原系统桌面" : "启用桌面整理", c.Active ? "\uE7A7" : "\uE8A9", c.Toggle, true);
            action.IsEnabled = c.Ready || c.Active;
            action.Margin = new Thickness(10,0,0,0); action.Padding = new Thickness(17,12,17,12);
            action.VerticalAlignment = VerticalAlignment.Center;
            View.Docked(top, action, Dock.Right);
            if (c.Active)
            {
                var hide = View.Button("收起面板", "\uE73F", Hide);
                hide.VerticalAlignment = VerticalAlignment.Center;
                View.Docked(top, hide, Dock.Right);
            }
            var switcher = View.Button(WidgetsPage ? "返回分区" : "组件中心", WidgetsPage ? "\uE72B" : "\uECAA", delegate { Switch(!WidgetsPage); });
            switcher.VerticalAlignment = VerticalAlignment.Center;
            View.Docked(top,switcher,Dock.Right);
            var mark = new Image { Width = 48, Height = 48, Source = View.AppIcon, Margin = new Thickness(0,0,16,0) };
            View.Docked(top, mark);
            var headings = new StackPanel();
            var headline = View.Row();
            headline.Children.Add(View.Text(WidgetsPage ? "组件中心" : "桌面分区", 23, View.Ink, true));
            headline.Children.Add(new Border { Background = View.Brush(c.Active ? "#DCF6EE" : "#E7F1FD"),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(10,3,10,3), Margin = new Thickness(12,1,0,0),
                VerticalAlignment = VerticalAlignment.Center, Child = View.Text(c.WidgetsOnly ? "仅组件" : c.Active ? "已启用" : "预览中", 12, c.Active ? "#086756" : View.Blue, true) });
            headings.Children.Add(headline);
            var hint = View.Text(c.Ready ? c.Items.Count + " 个图标  ·  " + zones.Count + " 个分区  ·  " +
                widgets.Count + " 个组件" : "正在读取桌面图标…", 13, View.Muted);
            hint.Margin = new Thickness(0,5,0,0);
            headings.Children.Add(hint); top.Children.Add(headings);
            if (!WidgetsPage)
            {
                var classify = View.Button("一键分类", "\uE945", delegate {
                    c.Change(delegate { c.Model.Sync(c.Items.Values.ToList(), true); c.ClearPicks(); });
                    Status("已按规则和类型整理，手动分组已保留。");
                });
                classify.IsEnabled = c.Ready;
                commands.Children.Add(classify);
                commands.Children.Add(View.Button("分类规则","\uE71C",c.EditRules));
                commands.Children.Add(View.Button("新建分区", "\uE8F4", delegate {
                    int prior = c.Model.Zones.Count; c.EditZone(null);
                    if (c.Model.Zones.Count > prior) ScrollLast();
                }));
                multi = View.Button("多选", "\uE762", delegate {
                    if (c.Picking) c.ClearPicks();
                    else { c.Picking = true; UpdatePicks(); }
                });
                multi.ToolTip = "点击多个图标后一起拖动，也可以按住 Ctrl 或 Shift 选择";
                commands.Children.Add(multi);
            }
            else if (!c.Active)
            {
                var only = View.Button("仅显示组件", "\uECAA", c.ShowWidgetsOnly);
                only.ToolTip = "保留系统桌面图标，只在桌面上显示添加的组件";
                only.IsEnabled = widgets.Count > 0;
                commands.Children.Add(only);
            }
            if (WidgetsPage) UpdateConnection();
            var theme = View.Button(WidgetsPage ? "组件主题" : "分区主题", "\uE790", delegate { });
            theme.ToolTip = WidgetsPage ? "统一更改所有组件主题，保留分区主题" : "统一更改所有分区主题，保留组件主题";
            theme.Click += delegate {
                var menu = new ContextMenu();
                c.FillThemes(menu,null,WidgetsPage); View.Popup(theme,menu);
            };
            commands.Children.Add(theme);
            var presets = View.Button("布局模板", "\uE8A9", delegate { });
            presets.ToolTip = "套用预设、保存与恢复自己的桌面布局";
            presets.Click += delegate { c.PresetMenu(presets); };
            commands.Children.Add(presets);
            undo = View.Button("撤销", "\uE7A7", c.Undo);
            UpdateUndo();
            commands.Children.Add(undo);
            var arrange = View.Button("重新排列", "\uE80A", delegate { c.Arrange(); Status("已将未锁定的项目排回主屏幕。"); });
            arrange.ToolTip = c.WidgetsOnly ? "仅排列未锁定的组件" : "将未锁定的分区和组件重新排列到主屏幕";
            commands.Children.Add(arrange);
            if (!WidgetsPage) commands.Children.Add(View.Button("刷新", "\uE72C", delegate { Status("正在刷新…"); c.Read(true); }));
            var cfg = View.Button("设置", "\uE713", delegate { });
            cfg.Click += delegate { Preferences(cfg); }; commands.Children.Add(cfg);
            foreach (Button button in commands.Children)
            {
                button.Margin = new Thickness(0,0,7,5);
                button.Padding = new Thickness(10,8,10,8);
            }
            if (WidgetsPage) body.Children.Add(WidgetCatalog.Gallery(c));
            body.Children.Add(groups);
            bool reveal = IsVisible && !WidgetsPage && !hasInbox;
            hasInbox = zones.Any(z => z.Type == Layout.Inbox);
            int cardHeight = WidgetsPage ? (widgets.Any(w=>w.Smart) ? 284 : 236) : 216;
            foreach (var zone in WidgetsPage ? widgets : zones)
            {
                var card = ZoneCard.Build(c, zone, null);
                card.Margin = new Thickness(6); card.Height = cardHeight;
                groups.Children.Add(card);
                if (reveal && zone.Type == Layout.Inbox)
                    Dispatcher.BeginInvoke(new Action(delegate { if (card.IsVisible) card.BringIntoView(); }),
                        System.Windows.Threading.DispatcherPriority.Loaded);
            }
            if (groups.Children.Count == 0 && c.Ready)
            {
                var empty = View.Text(WidgetsPage ? "还没有组件，点击上方卡片添加。" : "暂时没有图标，可新建分区或添加组件。",14,View.Muted);
                empty.HorizontalAlignment = HorizontalAlignment.Center;
                empty.Margin = new Thickness(0,54,0,0);
                body.Children.Add(empty);
            }
            UpdatePicks();
            Status(!String.IsNullOrEmpty(c.LastMessage) ? c.LastMessage : !c.Ready ? "正在准备桌面…" :
                WidgetsPage ? "桌面快搜与取字可离线使用。查资料、聊天、知识库、建库进度与找图需连接灵犀。" :
                c.WidgetsOnly ? "当前仅显示组件。先收起全部组件，再启用桌面整理，即可一起显示分区和组件。" :
                (c.Model.Auto ? "新图标自动分类" : "新图标进入未分类") + "    ·    Ctrl 点选，Shift 连选，拖动或右键移动。原文件位置保持不变。");
        }
    }
}

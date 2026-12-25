using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LingxiDesk
{
    internal sealed class Home : Window
    {
        readonly DeskController c;
        readonly DockPanel top = new DockPanel();
        readonly TextBlock status = View.Text("", 12, View.Muted);
        readonly UniformGrid groups = new UniformGrid { Columns = 2 };
        readonly StackPanel commands = View.Row();
        readonly ScrollViewer scroll;
        internal bool ClosingApp;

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
            var ver = View.Text("0.1.0", 12, View.Muted);
            View.Docked(bottom, ver, Dock.Right);
            bottom.Children.Add(status);
            View.Docked(root,new Border { Child = bottom, Background = Brushes.White, BorderBrush = View.Brush("#DFE7F1"),
                BorderThickness = new Thickness(0,1,0,0), Padding = new Thickness(26,7,18,7) }, Dock.Bottom);
            scroll = new ScrollViewer { Content = groups, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(18,0,18,14) };
            root.Children.Add(scroll);
            SizeChanged += delegate { groups.Columns = ActualWidth >= 1330 ? 3 : ActualWidth < 720 ? 1 : 2; };
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) {
                if (ClosingApp) return;
                e.Cancel = true;
                if (c.Active) Hide();
                else Dispatcher.BeginInvoke(new Action(c.Quit));
            };
        }

        internal void Status(string value) { status.Text = value; status.ToolTip = value; }

        void Preferences(FrameworkElement origin)
        {
            var menu = new ContextMenu();
            View.Menu(menu, "自动分类新图标", delegate { c.Change(delegate { c.Model.Auto = !c.Model.Auto; }); }, c.Model.Auto);
            menu.Items.Add(new Separator());
            var sizes = View.Menu(menu, "图标大小", null);
            foreach (int value in new [] { 28,36,44,52 })
            {
                int v = value;
                View.Menu(sizes, v + " 像素", delegate { c.Change(delegate { c.Model.Size = v; }); }, v == c.Model.Size);
            }
            var opacity = View.Menu(menu, "分区背景不透明度", null);
            foreach (int value in new [] { 55,75,91,100 })
            {
                int v = value;
                View.Menu(opacity, v + "%", delegate { c.Change(delegate { c.Model.Opacity = v; }); }, v == c.Model.Opacity);
            }
            View.Menu(menu, "使用说明", delegate {
                View.Notice("双击打开图标，右键可移动或按类型重新归类。\n\n手动移动的图标会保留分组。一键分类仅整理未手动指定的图标。关闭自动分类后，新图标会进入「未分类」。\n\n启用后拖动标题栏移动分区，双击标题折叠，拖右下角调整大小。「…」菜单可更改颜色、锁定位置或打开面板。\n\n点击还原或退出即可恢复原桌面。已保存的分区供下次使用。");
            });
            View.Popup(origin, menu);
        }

        internal void Refresh()
        {
            top.Children.Clear(); commands.Children.Clear();
            var action = View.Button(c.Active ? "还原系统桌面" : "启用桌面整理", c.Active ? "\uE7A7" : "\uE8A9", c.Toggle, true);
            action.IsEnabled = c.Ready;
            action.Margin = new Thickness(10,0,0,0); action.Padding = new Thickness(17,12,17,12);
            action.VerticalAlignment = VerticalAlignment.Center;
            View.Docked(top, action, Dock.Right);
            if (c.Active)
            {
                var hide = View.Button("收起面板", "\uE73F", Hide);
                hide.VerticalAlignment = VerticalAlignment.Center;
                View.Docked(top, hide, Dock.Right);
            }
            var mark = new Image { Width = 48, Height = 48, Source = View.AppIcon, Margin = new Thickness(0,0,16,0) };
            View.Docked(top, mark);
            var headings = new StackPanel();
            var headline = View.Row();
            headline.Children.Add(View.Text("桌面分区", 23, View.Ink, true));
            headline.Children.Add(new Border { Background = View.Brush(c.Active ? "#DCF6EE" : "#E7F1FD"),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(10,3,10,3), Margin = new Thickness(12,1,0,0),
                VerticalAlignment = VerticalAlignment.Center, Child = View.Text(c.Active ? "已启用" : "预览中", 12, c.Active ? "#086756" : View.Blue, true) });
            headings.Children.Add(headline);
            var hint = View.Text(c.Ready ? c.Items.Count + " 个图标  ·  " + c.Model.Zones.Count + " 个分区     " +
                (c.Active ? "关闭面板后，分区继续显示。" : "尚未改变系统桌面，拖动图标即可分组。") : "正在读取桌面图标…", 13, View.Muted);
            hint.Margin = new Thickness(0,5,0,0);
            headings.Children.Add(hint); top.Children.Add(headings);
            var classify = View.Button("一键分类", "\uE945", delegate {
                c.Change(delegate { c.Model.Sync(new System.Collections.Generic.List<DeskItem>(c.Items.Values), true); });
                Status("已按类型整理，手动分组已保留。");
            });
            classify.IsEnabled = c.Ready;
            var undo = View.Button("撤销", "\uE7A7", c.Undo);
            undo.IsEnabled = c.CanUndo;
            commands.Children.Add(classify);
            commands.Children.Add(View.Button("新建分区", "\uE8F4", delegate {
                int prior = c.Model.Zones.Count; c.EditZone(null);
                if (c.Model.Zones.Count > prior) scroll.ScrollToEnd();
            }));
            commands.Children.Add(undo);
            var arrange = View.Button("对齐分区", "\uE80A", delegate { c.Arrange(); Status("已对齐未锁定的分区，启用后可查看桌面布局。"); });
            arrange.ToolTip = "将未锁定的分区重新排列到主屏幕";
            commands.Children.Add(arrange);
            commands.Children.Add(View.Button("刷新", "\uE72C", delegate { Status("正在刷新…"); c.Read(true); }));
            var cfg = View.Button("设置", "\uE713", delegate { });
            cfg.Click += delegate { Preferences(cfg); }; commands.Children.Add(cfg);
            groups.Children.Clear();
            foreach (var zone in c.Model.Zones)
            {
                var card = ZoneCard.Build(c, zone, null);
                card.Margin = new Thickness(6); card.Height = 216;
                groups.Children.Add(card);
            }
            Status(!String.IsNullOrEmpty(c.LastMessage) ? c.LastMessage : !c.Ready ? "正在准备桌面…" :
                (c.Model.Auto ? "新图标自动分类" : "新图标进入未分类") + "    ·    双击打开，右键管理。整理不会移动原文件。");
        }
    }
}

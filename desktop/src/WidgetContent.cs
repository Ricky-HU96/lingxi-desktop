using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LingxiDesk
{
    internal static class WidgetContent
    {
        static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

        internal static FrameworkElement Build(Zone z, Action persist, bool preview)
        {
            if (persist == null) persist = delegate { };
            switch (z.Kind)
            {
                case "clock": return Clock(z);
                case "calendar": return Calendar(z, preview);
                case "note": return Note(z, persist, preview);
                case "todo": return Todo(z, persist, preview);
                default: return View.Text("暂不支持此组件", 13, View.Muted);
            }
        }

        // 仅在组件实际显示时计时。切换页面、折叠面板、关闭窗口均停止回调。
        static void WhileVisible(FrameworkElement element, int seconds, Action render)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background, element.Dispatcher)
                { Interval = TimeSpan.FromSeconds(seconds) };
            EventHandler tick = delegate { render(); };
            Action stop = delegate { timer.Stop(); timer.Tick -= tick; };
            Action sync = delegate
            {
                stop();
                if (!element.IsLoaded || !element.IsVisible) return;
                render();
                timer.Tick += tick;
                timer.Start();
            };
            element.Loaded += delegate { sync(); };
            element.Unloaded += delegate { stop(); };
            element.IsVisibleChanged += delegate { sync(); };
            render();
        }

        internal static string ClockText(Zone z, DateTime now)
        {
            return now.ToString((z.Clock12 ? "hh:mm" : "HH:mm") + (z.ClockSeconds ? ":ss" : ""), Chinese);
        }

        static FrameworkElement Clock(Zone z)
        {
            string color = View.Colors[z.Tint];
            var row = View.Row();
            var face = new Canvas { Width = 96, Height = 96, Margin = new Thickness(0, 0, 16, 0) };
            row.Children.Add(face);
            face.Children.Add(new Ellipse { Width = 96, Height = 96, Fill = View.Brush(View.Tints[z.Tint]) });
            for (int i = 0; i < 12; i++)
            {
                var mark = new Line { X1 = 48, Y1 = 7, X2 = 48, Y2 = i % 3 == 0 ? 13 : 10,
                    Stroke = View.Brush(color, i % 3 == 0 ? 1 : .52), StrokeThickness = 2,
                    RenderTransform = new RotateTransform(i * 30, 48, 48) };
                face.Children.Add(mark);
            }
            Func<int, double, string, RotateTransform> hand = delegate(int length, double width, string ink)
            {
                var turn = new RotateTransform(0, 48, 48);
                face.Children.Add(new Line { X1 = 48, Y1 = 50, X2 = 48, Y2 = 48 - length,
                    Stroke = View.Brush(ink), StrokeThickness = width, StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round, RenderTransform = turn });
                return turn;
            };
            var hour = hand(21, 4, View.Ink);
            var minute = hand(31, 3, View.Ink);
            var second = z.NoSecondHand ? null : hand(35, 1.5, color);
            var pin = new Ellipse { Width = 7, Height = 7, Fill = View.Brush(color) };
            Canvas.SetLeft(pin, 44.5); Canvas.SetTop(pin, 44.5); face.Children.Add(pin);
            var detail = new StackPanel { Width = z.ClockSeconds ? 148 : 122, VerticalAlignment = VerticalAlignment.Center };
            var week = View.Text("", 13, color, true);
            var time = View.Text("", z.ClockSeconds ? 32 : 37, View.Ink, true);
            time.FontFamily = new FontFamily("Segoe UI");
            Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            var date = View.Text("", 12.5, View.Muted);
            detail.Children.Add(week); detail.Children.Add(time); detail.Children.Add(date);
            row.Children.Add(detail);
            var box = new Viewbox { Child = row, Margin = new Thickness(16), Stretch = Stretch.Uniform,
                MaxWidth = 428, MaxHeight = 188, HorizontalAlignment = HorizontalAlignment.Center };
            WhileVisible(box, 1, delegate
            {
                DateTime now = DateTime.Now;
                hour.Angle = (now.Hour % 12) * 30 + now.Minute * .5;
                minute.Angle = now.Minute * 6 + now.Second * .1;
                if (second != null) second.Angle = now.Second * 6;
                time.Text = ClockText(z, now);
                week.Text = now.ToString(z.Clock12 ? "dddd · tt" : "dddd", Chinese);
                date.Text = now.ToString("yyyy年M月d日", Chinese);
            });
            return box;
        }

        internal static int FirstWeekday(DateTime month)
        {
            // 与表头一致，星期一为第零列。
            return ((int)new DateTime(month.Year, month.Month, 1).DayOfWeek + 6) % 7;
        }

        static FrameworkElement Calendar(Zone z, bool preview)
        {
            string color = View.Colors[z.Tint];
            var root = new DockPanel { Margin = new Thickness(11, 5, 11, 9) };
            var nav = View.Docked(root, new DockPanel { Height = preview ? 23 : 29 }, Dock.Top);
            var title = View.Text("", 14, View.Ink, true);
            title.Margin = new Thickness(5, 0, 0, 0);
            var days = new UniformGrid { Columns = 7, Rows = 7 };
            DateTime today = DateTime.Today;
            DateTime month = new DateTime(today.Year, today.Month, 1);
            Button back = null, next = null;
            Action draw = delegate
            {
                title.Text = month.ToString("yyyy年M月", Chinese);
                if (!preview)
                {
                    back.IsEnabled = month > DateTime.MinValue;
                    next.IsEnabled = month.Year < 9999 || month.Month < 12;
                }
                days.Children.Clear();
                int first = FirstWeekday(month);
                int count = DateTime.DaysInMonth(month.Year, month.Month);
                for (int i = 0; i < 49; i++)
                {
                    bool heading = i < 7;
                    int day = i - 7 - first + 1;
                    bool inside = day >= 1 && day <= count;
                    bool selected = inside && day == today.Day && month.Month == today.Month && month.Year == today.Year;
                    string text = heading ? "一二三四五六日"[i].ToString() : inside ? day.ToString() : "";
                    string ink = selected ? "#FFFFFF" : i % 7 >= 5 ? color : heading ? View.Muted : View.Ink;
                    var label = View.Text(text, preview ? 11 : 12, ink, selected || heading);
                    label.HorizontalAlignment = HorizontalAlignment.Center;
                    days.Children.Add(new Border { Child = label, MaxWidth = 30, MaxHeight = 26,
                        Background = selected ? View.Brush(color) : null, CornerRadius = new CornerRadius(8) });
                }
            };
            if (!preview)
            {
                next = View.Tool("\uE76C", "下个月", delegate { month = month.AddMonths(1); draw(); });
                back = View.Tool("\uE76B", "上个月", delegate { month = month.AddMonths(-1); draw(); });
                var reset = View.Button("今天", null, delegate
                {
                    today = DateTime.Today;
                    month = new DateTime(today.Year, today.Month, 1);
                    draw();
                }, false, true);
                reset.Padding = new Thickness(6, 1, 6, 1); reset.MinHeight = 0; reset.Margin = new Thickness(0);
                View.Docked(nav, next, Dock.Right);
                View.Docked(nav, reset, Dock.Right);
                View.Docked(nav, back, Dock.Right);
            }
            nav.Children.Add(title);
            root.Children.Add(days);
            draw();
            WhileVisible(root, 30, delegate
            {
                var now = DateTime.Today;
                if (today == now) return;
                if (month.Year == today.Year && month.Month == today.Month) month = new DateTime(now.Year, now.Month, 1);
                today = now;
                draw();
            });
            return root;
        }

        // 用独立文字作空白提示，避免将提示内容写进便签或待办。
        static Grid Editor(TextBox input, string hint, bool multiline, double size = 13)
        {
            var grid = new Grid();
            input.Background = Brushes.Transparent;
            input.BorderThickness = new Thickness(0);
            input.FontFamily = View.Font;
            input.FontSize = size;
            input.Foreground = View.Brush(View.Ink);
            input.VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center;
            input.AcceptsReturn = multiline;
            input.TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap;
            input.VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden;
            input.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            input.AllowDrop = false;
            AutomationProperties.SetName(input, multiline ? "便签内容" : "新增待办");
            grid.Children.Add(input);
            var placeholder = View.Text(hint, input.FontSize, View.Muted);
            placeholder.IsHitTestVisible = false;
            placeholder.VerticalAlignment = input.VerticalContentAlignment;
            placeholder.Margin = new Thickness(3, 0, 0, 0);
            grid.Children.Add(placeholder);
            Action sync = delegate { placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            input.TextChanged += delegate { sync(); };
            sync();
            return grid;
        }

        static FrameworkElement Note(Zone z, Action persist, bool preview)
        {
            var root = new Border { Padding = new Thickness(15, 11, 15, 14), ClipToBounds = true };
            double size = Math.Max(12, Math.Min(32, z.NoteSize));
            double height = Math.Ceiling(size * 1.55);
            if (preview)
            {
                bool empty = String.IsNullOrWhiteSpace(z.Text);
                var body = View.Text(empty ? "还没有内容" : z.Text, size, empty ? View.Muted : View.Ink);
                body.VerticalAlignment = VerticalAlignment.Top;
                body.TextWrapping = TextWrapping.Wrap;
                body.LineHeight = height;
                root.Child = body;
            }
            else
            {
                var input = new TextBox { Text = z.Text ?? "", CaretBrush = View.Brush(View.Colors[z.Tint]) };
                TextBlock.SetLineHeight(input, height);
                root.Child = Editor(input, "写点什么…", true, size);
                // 先更新内存，再由外层合并写盘。重建窗口时不依赖失焦事件。
                input.TextChanged += delegate { z.Text = input.Text; persist(); };
            }
            return root;
        }

        // 编辑器只替换当前行，不借用底部输入框。取消时原任务、完成状态和新增草稿均保持不变。
        static void EditTask(DockPanel line, string original, Action<string> commit)
        {
            var controls = line.Children.Cast<UIElement>().ToArray();
            var input = new TextBox {
                Text = original ?? "", FontSize = 13, FontFamily = View.Font, Foreground = View.Brush(View.Ink),
                TextWrapping = TextWrapping.Wrap, VerticalContentAlignment = VerticalAlignment.Center,
                BorderBrush = View.Brush("#79A9D3"), Padding = new Thickness(4, 2, 4, 2),
                MinHeight = 28, MaxHeight = 80, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                AllowDrop = false, ToolTip = "按回车保存，按 Esc 取消"
            };
            AutomationProperties.SetName(input, "编辑待办内容");
            Action<bool> finish = delegate(bool save)
            {
                string value = input.Text.Trim();
                if (save && value.Length == 0) { input.Focus(); return; }
                line.Children.Clear();
                foreach (var child in controls) line.Children.Add(child);
                if (save && value != original) commit(value);
                controls.Last().Focus();
            };
            var cancel = View.Tool("\uE711", "取消修改", delegate { finish(false); });
            var accept = View.Tool("\uE73E", "保存修改", delegate { finish(true); });
            accept.Background = View.Brush("#DFF3EB");
            accept.IsEnabled = !String.IsNullOrWhiteSpace(input.Text);
            input.TextChanged += delegate { accept.IsEnabled = !String.IsNullOrWhiteSpace(input.Text); };
            input.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Enter && e.Key != Key.Escape) return;
                e.Handled = true;
                finish(e.Key == Key.Enter);
            };
            line.Children.Clear();
            View.Docked(line, cancel, Dock.Right);
            View.Docked(line, accept, Dock.Right);
            line.Children.Add(input);
            input.Focus();
            input.SelectAll();
        }

        static FrameworkElement Todo(Zone z, Action persist, bool preview)
        {
            var tasks = z.Tasks ?? new List<DeskTask>();
            string color = View.Colors[z.Tint];
            var root = new DockPanel { Margin = new Thickness(12, 8, 12, 12) };
            var summary = View.Text("", 12, View.Muted);
            var track = new Grid { Height = 4, Margin = new Thickness(12, 0, 3, 0) };
            var filled = new ColumnDefinition();
            var left = new ColumnDefinition();
            track.ColumnDefinitions.Add(filled); track.ColumnDefinitions.Add(left);
            var baseLine = new Border { Background = View.Brush(View.Tints[z.Tint]), CornerRadius = new CornerRadius(2) };
            Grid.SetColumnSpan(baseLine, 2);
            track.Children.Add(baseLine);
            track.Children.Add(new Border { Background = View.Brush(color), CornerRadius = new CornerRadius(2) });
            var top = View.Docked(root, new DockPanel { Margin = new Thickness(2, 0, 0, 5) }, Dock.Top);
            View.Docked(top, summary); top.Children.Add(track);
            var rows = new StackPanel();
            var empty = View.Text("", 13, View.Muted);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            var body = new Grid { ClipToBounds = true };
            body.Children.Add(empty);
            var scroll = new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = preview ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
                PanningMode = PanningMode.VerticalOnly };
            body.Children.Add(scroll);
            Action count = delegate
            {
                int done = tasks.Count(t => t.Done);
                summary.Text = done + " / " + tasks.Count + " 已完成";
                filled.Width = new GridLength(done, GridUnitType.Star);
                left.Width = new GridLength(Math.Max(1, tasks.Count) - done, GridUnitType.Star);
                empty.Text = tasks.Count > 0 ? "全部完成，已隐藏完成项" : preview ? "暂无待办" : "在下方添加第一项待办";
                empty.Visibility = tasks.Count == 0 || (z.HideDone && done == tasks.Count)
                    ? Visibility.Visible : Visibility.Collapsed;
            };
            Action<DeskTask> append = delegate(DeskTask task)
            {
                var line = new DockPanel { MinHeight = 31 };
                var label = View.Text(task.Text, 13);
                label.Margin = new Thickness(5, 2, 3, 2);
                label.TextWrapping = preview ? TextWrapping.NoWrap : TextWrapping.Wrap;
                Action style = delegate
                {
                    label.TextDecorations = task.Done ? TextDecorations.Strikethrough : null;
                    label.Foreground = View.Brush(task.Done ? View.Muted : View.Ink);
                };
                style();
                if (preview)
                {
                    View.Docked(line, View.Symbol(task.Done ? "\uE73A" : "\uE739", 14, task.Done ? color : View.Muted));
                    line.Children.Add(label);
                }
                else
                {
                    var remove = View.Tool("\uE74D", "删除此项", delegate
                    {
                        tasks.Remove(task); rows.Children.Remove(line); count(); persist();
                    });
                    var check = new CheckBox { Content = label, IsChecked = task.Done, Cursor = Cursors.Hand,
                        VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(2, 0, 0, 0) };
                    Button edit = null;
                    Action describe = delegate
                    {
                        AutomationProperties.SetName(check, task.Text ?? "");
                        AutomationProperties.SetName(remove, "删除待办 " + task.Text);
                        AutomationProperties.SetName(edit, "编辑待办 " + task.Text);
                    };
                    Action begin = delegate
                    {
                        EditTask(line, task.Text, delegate(string value)
                        {
                            task.Text = label.Text = value;
                            describe(); persist();
                        });
                    };
                    edit = View.Tool("\uE70F", "编辑此项", begin);
                    describe();
                    View.Docked(line, remove, Dock.Right);
                    View.Docked(line, edit, Dock.Right);
                    check.KeyDown += delegate(object sender, KeyEventArgs e)
                    {
                        if (e.Key == Key.F2) { e.Handled = true; begin(); }
                    };
                    RoutedEventHandler change = delegate
                    {
                        task.Done = check.IsChecked == true;
                        if (z.HideDone && task.Done) rows.Children.Remove(line);
                        else style();
                        count(); persist();
                    };
                    check.Checked += change; check.Unchecked += change;
                    line.Children.Add(check);
                }
                rows.Children.Add(line);
            };
            var visible = tasks.Where(t => !z.HideDone || !t.Done);
            if (preview)
            {
                foreach (var task in visible.OrderBy(t => t.Done).Take(3)) append(task);
            }
            else
            {
                foreach (var task in visible) append(task);
                // 同一实例的草稿随组件一同保存，与已提交清单分开。
                var input = new TextBox { Text = z.Text ?? "", CaretBrush = View.Brush(color) };
                var field = Editor(input, "添加待办", false);
                bool clearing = false;
                var add = View.Tool("\uE710", "添加待办（回车）", delegate
                {
                    string text = input.Text.Trim();
                    if (text.Length == 0) return;
                    var task = new DeskTask { Text = text };
                    if (z.Tasks == null) z.Tasks = tasks;
                    tasks.Add(task); append(task); count();
                    clearing = true;
                    try { input.Clear(); z.Text = ""; }
                    finally { clearing = false; }
                    persist();
                    scroll.ScrollToEnd();
                    input.Focus();
                });
                add.Background = View.Brush(View.Tints[z.Tint]);
                add.IsEnabled = !String.IsNullOrWhiteSpace(input.Text);
                input.TextChanged += delegate
                {
                    add.IsEnabled = !String.IsNullOrWhiteSpace(input.Text);
                    if (!clearing) { z.Text = input.Text; persist(); }
                };
                input.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key != Key.Enter || !add.IsEnabled) return;
                    e.Handled = true;
                    add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                };
                var entry = new DockPanel { Height = 34, Margin = new Thickness(0, 4, 0, 0) };
                View.Docked(entry, add, Dock.Right);
                entry.Children.Add(field);
                View.Docked(root, new Border { Child = entry, BorderBrush = View.Brush("#DCE6EF"),
                    BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 5, 0, 0) }, Dock.Bottom);
            }
            count();
            root.Children.Add(body);
            return root;
        }
    }
}

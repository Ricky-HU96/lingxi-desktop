using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LingxiDesk
{
    // 只操作离屏控件，验证单张卡片的设置和编辑行为。
    internal static class BasicWidgetsTest
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("基础组件测试失败：" + message);
        }

        static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); ++i)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }

        static T Named<T>(FrameworkElement root, string name) where T : DependencyObject
        {
            return Find<T>(root).Single(x => AutomationProperties.GetName(x) == name);
        }

        static void Measure(FrameworkElement root)
        {
            root.Measure(new Size(258, 196));
            root.Arrange(new Rect(0, 0, 258, 196));
            root.UpdateLayout();
        }

        static void Click(FrameworkElement root, string name)
        {
            var button = Named<Button>(root, name);
            Check(button.IsEnabled, name + "按钮不可用");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Measure(root);
        }

        static void Clock()
        {
            var standard = new Zone { Kind = "clock" };
            var other = new Zone { Kind = "clock", Clock12 = true, ClockSeconds = true };
            var midnight = new DateTime(2026, 1, 2, 0, 5, 8);
            Check(WidgetContent.ClockText(standard, midnight) == "00:05", "默认时钟未保留 24 小时制");
            Check(WidgetContent.ClockText(other, midnight) == "12:05:08" &&
                WidgetContent.ClockText(other, midnight.AddHours(12)) == "12:05:08" &&
                WidgetContent.ClockText(other, midnight.AddHours(23)) == "11:05:08", "12 小时制转换或补零");
            foreach (bool preview in new [] { false, true })
            {
                var root = WidgetContent.Build(other, null, preview);
                Measure(root);
                var labels = Find<TextBlock>(root).ToList();
                Check(labels.Any(t=>t.Text.Length==8 && t.Text[2]==':' && t.Text[5]==':') &&
                    labels.Any(t=>t.Text.Contains("上午") || t.Text.Contains("下午")), "缺少秒数或上下午标识");
            }
        }

        static void Note()
        {
            var note = new Zone { Kind = "note", NoteSize = 20 };
            int saves = 0;
            var root = WidgetContent.Build(note, delegate { saves++; }, false);
            Measure(root);
            var box = Named<TextBox>(root,"便签内容");
            Check(box.FontSize == 20, "编辑器字号错误");
            box.Text = "周六开会\r\n准备文件";
            Check(saves > 0 && note.Text == box.Text, "便签未触发保存");
            var preview = WidgetContent.Build(note, null, true);
            Measure(preview);
            var body = Find<TextBlock>(preview).Single();
            Check(body.Text == note.Text && body.FontSize == 20 && body.LineHeight > 20, "便签预览字号或换行");
        }

        static void Tasks()
        {
            var list = new Zone { Kind = "todo", Text = "还没有提交的草稿" };
            list.Tasks.Add(new DeskTask { Text = "安排会议", Done = true });
            list.Tasks.Add(new DeskTask { Text = "带上笔记本" });
            int saves = 0;
            var root = WidgetContent.Build(list, delegate { saves++; }, false);
            Measure(root);
            Click(root, "编辑待办 安排会议");
            var input = Named<TextBox>(root, "编辑待办内容");
            Check(input.Text == "安排会议" && input.ActualWidth > 100, "编辑框初始内容或最小宽度");
            input.Text = "   ";
            Check(!Named<Button>(root, "保存修改").IsEnabled, "空白待办可保存");
            Click(root, "取消修改");
            Check(saves == 0 && list.Tasks[0].Text == "安排会议", "取消改动写入了清单");
            Click(root, "编辑待办 安排会议");
            Named<TextBox>(root, "编辑待办内容").Text = "  确定会议地点  ";
            Click(root, "保存修改");
            Check(saves == 1 && list.Tasks[0].Text == "确定会议地点" && list.Tasks[0].Done &&
                Named<CheckBox>(root, "确定会议地点").IsChecked == true &&
                list.Text == "还没有提交的草稿" && Named<TextBox>(root, "新增待办").Text == list.Text, "编辑丢失状态或草稿");
            list.HideDone = true;
            var preview = WidgetContent.Build(list, null, true);
            Measure(preview);
            Check(!Find<TextBlock>(preview).Any(t=>t.Text == "确定会议地点") &&
                Find<TextBlock>(preview).Any(t=>t.Text == "带上笔记本"), "预览未过滤已完成项");
            root = WidgetContent.Build(list, delegate { saves++; }, false);
            Measure(root);
            Find<CheckBox>(root).Single().IsChecked = true;
            Measure(root);
            Check(saves == 2 && !Find<CheckBox>(root).Any() && list.Tasks.Count == 2 && list.Tasks.All(t=>t.Done) &&
                Find<TextBlock>(root).Any(t=>t.Text=="2 / 2 已完成"), "隐藏后完成数或保存状态错误");
            list.HideDone = false;
            var restored = WidgetContent.Build(list, null, false);
            Measure(restored);
            Check(Find<CheckBox>(restored).Count() == 2, "重新显示已完成项失败");
            Click(restored, "删除待办 确定会议地点");
            Check(list.Tasks.Single().Text == "带上笔记本", "修改后删除了错误的待办");
        }

        internal static void Run()
        {
            Clock(); Note(); Tasks();
            Console.WriteLine("通过：时钟制式和秒数、便签字号和保存、待办编辑与取消、隐藏完成项和草稿保留。");
        }
    }
}

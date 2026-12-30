using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Collections.Generic;
using System.Xml.Serialization;

namespace LingxiDesk
{
    internal static class Patch71
    {
        static void Check(bool ok,string message) { if (!ok) throw new InvalidOperationException(message); }
        static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
        {
            if (root is T) yield return (T)root;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach(var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }
        static void Click(FrameworkElement root,string label)
        {
            var button=Find<Button>(root).First(b=>AutomationProperties.GetName(b)==label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            root.UpdateLayout();
        }
        internal static void Run(string output,string path,string source)
        {
            int opened=0;
            var anchor=View.Button("下拉",null,delegate { opened++; });
            anchor.Measure(new Size(100,50)); anchor.Arrange(new Rect(0,0,100,50));
            View.MarkDismissal(anchor,new Point(5,5),true);
            Click(anchor,"下拉"); Check(opened==0,"收起后不应重复打开");
            Click(anchor,"下拉"); Check(opened==1,"下一次点击未能打开");
            View.MarkDismissal(anchor,new Point(-5,5),true);
            Click(anchor,"下拉"); Check(opened==2,"点外侧不应影响新点击");
            string app=@"D:\应用 程序\LingxiDesk.exe";
            foreach (var mode in SignIn.Modes.Skip(1))
            {
                string cmd=SignIn.Command(app,mode);
                Check(cmd.StartsWith("\""+app+"\" ") && SignIn.Parse(app,cmd)==Array.IndexOf(SignIn.Modes,mode) &&
                      SignIn.Parse(app,cmd+" 附加参数")==-1 && SignIn.Parse(app+"2",cmd)==-1,"启动命令未精确匹配");
            }
            Check(SignIn.Parse(app,null)==0,"不应默认启用开机启动");
            string folder=Path.Combine(path,"管家");
            Directory.CreateDirectory(folder);
            var original=new Layout { FormatVersion=13 };
            var note=original.AddWidget("note"); note.Text="产品例会\r\n准备演示材料";
            var list=original.AddWidget("todo"); list.Text="未完成的草稿"; list.Tasks.Add(new DeskTask { Text="复核清单",Done=true });
            string file=Path.Combine(folder,"layout.xml");
            using (var stream=File.Create(file)) new XmlSerializer(typeof(Layout)).Serialize(stream,original);
            var prior=File.ReadAllBytes(file);
            RuntimeOptions.Dark=false; RuntimeOptions.Follow=false;
            using (var c=new DeskController(folder,source))
            {
                c.Accept(DeskItems.Read(source),true);
                var item=c.Items.Values.First();
                var area=c.Model.Find(c.Model.For(item.Id));
                c.Pick(item.Id,area,false,false);
                var tile=new Button { Tag=item };
                c.ClearOutsideTile(tile); Check(c.Selected.Contains(item.Id),"点击图标丢失多选");
                c.ClearOutsideTile(new Border()); Check(c.Selected.Count==0,"点击空白没有取消选中");
                note=c.Books("note").Single(); list=c.Books("todo").Single();
                Check(prior.SequenceEqual(File.ReadAllBytes(file+".v070")) && !File.ReadAllText(file).Contains("产品例会") &&
                    list.Tasks.Single().Done && list.Text=="未完成的草稿" && c.Page(note).Body.Contains("准备演示材料"),"旧版内容迁移异常");
                var first=c.Page(note); first.Title="产品例会"; first.Pinned=true; first.Category="工作";
                var view=new NotebookView(c,note);
                var wrap=new Border { Background=Fluent.Card,Child=view.Root,Padding=new Thickness(10) };
                LayoutTest.Render(wrap,535,270,Path.Combine(output,"便签本.png"));
                Click(view.Root,"新建便签");
                var field=Find<TextBox>(view.Root).Single(b=>AutomationProperties.GetName(b)=="便签内容");
                field.Text="整理周报，周五前发送给团队。\r\n\r\n记录本周的进展和下周的安排。";
                var page=c.Page(note);
                Check(page!=first && first.Body.Contains("演示材料") && page.Body==field.Text,"新增便签覆盖旧正文");
                page.Title="每周回顾"; page.Star=true; page.Category="工作";
                var rich=NoteEditor.Document(page); NoteEditor.Capture(rich,page); c.SavePage(note,page);
                var shared=c.Model.AddWidget("note"); shared.SharedPage=page.Id;
                Check(c.Page(shared)==page && page.Format.Length>0,"固定便签未关联");
                var updated=new NotebookView(c,note);
                wrap.Child=updated.Root;
                LayoutTest.Render(wrap,535,270,Path.Combine(output,"便签本.png"));
                Check(Find<RichTextBox>(wrap).Any(),"富文本没有显示");
                var today=DateTime.Today;
                var t=DeskController.ParsePlan("明天下午三点半 评审",today);
                Check(t.Text=="评审" && t.When==today.AddDays(1).AddHours(15.5) && t.Alarm==t.Due,"中文时间识别错误");
                Check(DeskController.ParsePlan("每周一 09:00 总结",today).When.DayOfWeek==DayOfWeek.Monday,"每周日期错误");
                Check(DeskController.ParsePlan("3天后 复查",today).When==today.AddDays(3),"相对日期错误");
                t.Repeat="每周"; t.Steps="☑ 确认场地\n☐ 通知参会人"; t.Priority=1; t.NoteId=page.Id;
                list.Tasks.Add(t);
                c.MovePlan(t,today);
                Check(t.When==today.AddHours(15.5) && c.DueNow(t.When).Contains(t),"改期后提醒错误");
                DeskController.Snooze(t,t.When.AddMinutes(10));
                Check(!c.DueNow(t.When).Any() && c.DueNow(t.When.AddMinutes(10)).Single()==t,"稍后提醒错误");
                c.Complete(t,true); c.Complete(t,false); c.Complete(t,true);
                var next=list.Tasks.Single(i=>i.Previous==t.Id);
                Check(next.When==t.When.AddDays(7) && !next.Steps.Contains("☑") && !next.Done && t.Alarm==0,"重复创建或未重置");
                c.RemovePlan(t);
                var tasks=new TaskView(c,list);
                wrap.Child=tasks.Root; LayoutTest.Render(wrap,358,308,Path.Combine(output,"待办清单.png"));
                var add=Find<TextBox>(tasks.Root).Single();
                add.Text="今天 17:00 发送周报"; Click(tasks.Root,"添加待办");
                Check(list.Tasks.Any(p=>p.Text=="发送周报") && list.Text=="","输入框未正确提交");
                LayoutTest.Render(wrap,358,308,Path.Combine(output,"待办清单.png"));
                var calendar=c.Model.AddWidget("calendar"); calendar.FollowAgenda=false;
                foreach(var mode in new[]{"月","周","列表"})
                {
                    calendar.CalendarMode=mode;
                    var cal=new AgendaCard(calendar,false,c);
                    wrap.Child=cal.Root;
                    LayoutTest.Render(wrap,376,468,Path.Combine(output,"本机"+mode+"历.png"));
                    Check(Find<Button>(cal.Root).Any(b=>AutomationProperties.GetName(b)=="发送周报"),"未接入插件时缺少本地日程");
                }
                var dialog=DeskController.ServiceWindow(null,"编辑",500,655);
                var form=new PlanEditor(c,dialog,next,list);
                wrap.Child=form.Root;
                LayoutTest.Render(wrap,482,615,Path.Combine(output,"编辑待办.png"));
                LayoutTest.Render(c.Home.SettingsContent(null,6),790,557,Path.Combine(output,"开机启动.png"));
                // 退出时统一刷新数据库和布局。
            }
            using (var c=new DeskController(folder,source))
            {
                var page=c.Page(c.Books("note").First());
                Check(c.Page(c.Books("note").Last())==page && page.Format.Length>0 && page.Body.Contains("团队") && page.Body.Contains("\r\n\r\n") &&
                    c.Books("todo").Single().Trash.Single().Text=="评审" && c.Plans().Any(t=>t.NoteId==page.Id),"重启后缺少事项或关联");
                c.Accept(DeskItems.Read(source),true);
                c.BeginLogin("desktop"); c.RestoreOnLogin(); Check(c.Active && !c.WidgetsOnly,"隔离桌面未恢复");
                c.Restore();
                c.BeginLogin("widgets"); c.RestoreOnLogin(); Check(c.Active && c.WidgetsOnly,"独立组件未恢复");
                c.Restore();
            }
            Console.WriteLine("通过：空白取消选择、下拉二次收起、启动命令精确匹配、旧版原文备份、多页与富文本、共享便签、自然时间、改期与稍后提醒、重复去重、回收、三种日历视图、关联重载。");
        }
    }
}

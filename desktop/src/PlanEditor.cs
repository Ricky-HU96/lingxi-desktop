using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        internal IEnumerable<DeskTask> Plans()
        {
            return Books("todo").SelectMany(w=>w.Tasks);
        }
        internal Zone ListOf(DeskTask task)
        {
            return Books("todo").FirstOrDefault(w=>w.Tasks.Contains(task));
        }

        internal void Complete(DeskTask task,bool done)
        {
            var owner=ListOf(task);
            if (owner==null || task.Done==done) return;
            task.Done=done; task.Schedule();
            if (done) Follow(owner,task);
            Publish(null);
        }
        internal void MovePlan(DeskTask task,DateTime day)
        {
            if (ListOf(task)==null) return;
            var date=day.Date.Add(task.Timed ? task.When.TimeOfDay : TimeSpan.Zero);
            if (task.Start>0) task.Start+=date.Ticks-task.Due;
            task.Due=date.Ticks; task.Schedule(); Publish(null);
        }
        internal void RemovePlan(DeskTask task)
        {
            var z=ListOf(task);
            if (z==null) return;
            foreach(var child in PlanRules.Branch(z,task)) { z.Tasks.Remove(child); z.Trash.Add(child); } Publish(null);
        }
        internal void Plan(FrameworkElement source,DeskTask existing,DateTime? day,DeskTask draft=null,Zone prefer=null)
        {
            var owner=existing==null ? prefer : ListOf(existing);
            if (existing!=null && owner==null) return;
            var item=existing==null ? (draft==null ? new DeskTask() : draft.Copy()) : existing.Copy();
            if (day.HasValue) item.Due=day.Value.Date.Ticks;
            var dialog=ServiceWindow(Window.GetWindow(source),existing==null ? "添加待办或日程" : "编辑待办或日程",500,655);
            var view=new PlanEditor(this,dialog,item,owner);
            dialog.Content=view.Root;
            if (dialog.ShowDialog()!=true) return;
            Zone destination=view.Target;
            if (destination!=null && !Books("todo").Contains(destination)) return;
            if (existing!=null && !owner.Tasks.Contains(existing)) return;
            if (destination==null) destination=Model.AddWidget("todo");
            if (destination!=owner) {
                item.Parent="";
                if (existing!=null) foreach(var sub in PlanRules.Branch(owner,existing).Skip(1)) { owner.Tasks.Remove(sub); destination.Tasks.Add(sub); }
            }
            if (existing!=null && owner==destination) owner.Tasks[owner.Tasks.IndexOf(existing)]=item;
            else { if (existing!=null) owner.Tasks.Remove(existing); destination.Tasks.Add(item); }
            if (draft!=null && prefer!=null && String.IsNullOrEmpty(draft.Parent)) { prefer.Text=""; prefer.TaskFilter=""; }
            Publish(null); Save();
            if (view.Target==null) Update();
        }

        internal static string Describe(DeskTask t)
        {
            var parts=new List<string>();
            if (t.Priority>0) parts.Add(t.Priority==2 ? "优先" : "重要");
            if (t.Due>0)
            {
                if (t.Late(DateTime.Now)) parts.Add("逾期");
                string date=t.When.Date==DateTime.Today ? "今天" : t.When.Date==DateTime.Today.AddDays(1) ? "明天" : t.When.ToString("M月d日");
                if (t.Start!=0) date+=" "+new DateTime(t.Start).ToString("HH:mm")+" –";
                parts.Add(date+(t.Timed ? t.When.ToString(" HH:mm") : ""));
                if (!String.IsNullOrEmpty(t.Repeat)) parts.Add(t.Repeat);
                if (t.Alarm>0) parts.Add("提醒 "+new DateTime(t.Alarm).ToString(new DateTime(t.Alarm).Date==t.When.Date ? "HH:mm" : "M/d HH:mm"));
            }
            if (!String.IsNullOrEmpty(t.NoteId)) parts.Add("便签");
            if (!String.IsNullOrWhiteSpace(t.Steps)) parts.Add("子任务 "+t.Steps.Count(c=>c=='☑')+"/"+t.Steps.Split('\n').Length);
            return String.Join(" · ",parts);
        }

        internal static DeskTask ParsePlan(string input,DateTime today)
        {
            string cleaned=input.Trim();
            var item=new DeskTask { Text=cleaned };
            var match=Regex.Match(cleaned,@"^(今天|明天|后天|今晚|每天|每周[一二三四五六日天]|每月\d{1,2}[日号]|[一二三四五六七八九十\d]+天后)\s*(?:(早上|上午|中午|下午|晚上)?\s*([一二三四五六七八九十\d]{1,3})(?:点(半|[0-5]?\d分?)?|[:：]([0-5]\d)))?\s*(.+)$");
            if (!match.Success) return item;
            if (match.Groups[6].Value.Trim().Length==0) return item;
            string day=match.Groups[1].Value,period=match.Groups[2].Value;
            DateTime due=today.Date;
            if (day=="明天") due=due.AddDays(1);
            if (day=="后天") due=due.AddDays(2);
            if (day=="今晚") { period="晚上"; if (!match.Groups[3].Success) { due=due.AddHours(20); item.Timed=true; item.Lead=0; } }
            if (day=="每天") item.Repeat="每天";
            if (day.StartsWith("每周"))
            {
                item.Repeat="每周";
                due=due.AddDays(("日一二三四五六".IndexOf(day.Replace('天','日')[2])-(int)due.DayOfWeek+7)%7);
            }
            if (day.StartsWith("每月"))
            {
                int d=Number(day.Substring(2,day.Length-3));
                if (d<1 || d>31) return item;
                item.Repeat="每月";
                if (due.Day>d) due=due.AddMonths(1);
                due=new DateTime(due.Year,due.Month,Math.Min(d,DateTime.DaysInMonth(due.Year,due.Month)));
            }
            if (day.EndsWith("天后"))
            {
                int delay=Number(day.Substring(0,day.Length-2));
                if (delay<0 || delay>3650) return item;
                due=due.AddDays(delay);
            }
            if (match.Groups[3].Success)
            {
                int h=Number(match.Groups[3].Value);
                if (h<0 || h>23) return new DeskTask { Text=cleaned };
                if ((period=="下午" || period=="晚上" || period=="中午") && h<12) h+=12;
                string m=(match.Groups[4].Value+match.Groups[5].Value).TrimEnd('分');
                due=due.AddHours(h).AddMinutes(m=="" ? 0 : m=="半" ? 30 : Number(m));
                item.Timed=true; item.Lead=0;
            }
            item.Text=match.Groups[6].Value.Trim(); item.Due=due.Ticks; item.Schedule();
            return item;
        }
        static int Number(string s)
        {
            int n;
            if (Int32.TryParse(s,out n)) return n;
            const string digits="零一二三四五六七八九十";
            if (s.Length==1) return digits.IndexOf(s);
            var pair=s.Split('十');
            if (pair.Length!=2) return -1;
            return (pair[0]=="" ? 1 : digits.IndexOf(pair[0]))*10+(pair[1]=="" ? 0 : digits.IndexOf(pair[1]));
        }
    }

    internal sealed class PlanEditor
    {
        internal readonly DockPanel Root=new DockPanel { Margin=new Thickness(20) };
        internal Zone Target;
        static ComboBox Choose(string[] choices,int index)
        {
            return new ComboBox { ItemsSource=choices,SelectedIndex=Math.Max(0,index),Padding=new Thickness(8,6,8,6) };
        }
        static bool Clock(TextBox box,out TimeSpan time)
        {
            return TimeSpan.TryParseExact(box.Text.Trim().Replace('：',':'),new[]{@"h\:mm",@"hh\:mm"},CultureInfo.InvariantCulture,out time);
        }
        internal PlanEditor(DeskController desk,Window dialog,DeskTask task,Zone owner,bool review=false)
        {
            var form=new StackPanel();
            var actions=View.Row(); actions.HorizontalAlignment=HorizontalAlignment.Right;
            View.Docked(Root,actions,Dock.Bottom).Margin=new Thickness(0,14,0,0);
            Root.Children.Add(new ScrollViewer { Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            Action<string,FrameworkElement> field=(s,c)=>DeskController.Field(form,s,c);
            Action<string,FrameworkElement,string,FrameworkElement> pair=(s,a,t,b)=>{
                var line=new UniformGrid { Columns=2 };
                var left=new StackPanel { Margin=new Thickness(0,0,10,0) };
                var right=new StackPanel();
                DeskController.Field(left,s,a); DeskController.Field(right,t,b);
                line.Children.Add(left); line.Children.Add(right); form.Children.Add(line);
            };
            var title=DeskController.Entry("事项",task.Text);
            field("事项",title);
            var lists=desk.Books("todo").ToList();
            var list=Choose(lists.Select(w=>w.Title).Concat(new[]{"新建待办清单"}).ToArray(),lists.IndexOf(owner));
            list.IsEnabled=!review;
            var kind=Choose(new[]{"待办","日程"},task.Event ? 1 : 0);
            pair("保存到",list,"类型",kind);
            var date=new DatePicker { SelectedDate=task.Due>0 ? task.When.Date : (DateTime?)null,DisplayDateStart=new DateTime(1901,1,1),DisplayDateEnd=new DateTime(2100,12,31) };
            var end=DeskController.Entry("截止时间",task.Timed ? task.When.ToString("HH:mm") : "",5);
            var start=DeskController.Entry("开始时间",task.Start>0 ? new DateTime(task.Start).ToString("HH:mm") : "",5);
            var clocks=new UniformGrid { Columns=2 }; clocks.Children.Add(start); clocks.Children.Add(end);
            Action update=delegate {
                bool schedule=kind.SelectedIndex==1;
                clocks.Columns=schedule ? 2 : 1;
                start.Visibility=schedule ? Visibility.Visible : Visibility.Collapsed;
                end.ToolTip=schedule ? "结束时间" : "留空为全天";
                if (schedule && date.SelectedDate==null) date.SelectedDate=DateTime.Today;
            };
            kind.SelectionChanged+=delegate { update(); }; update();
            pair("日期（留空不安排）",date,"时间（时:分，日程填起止）",clocks);
            var leads=new[]{-1,0,5,10,15,30,60,1440};
            if(task.Lead>0 && !leads.Contains(task.Lead)) leads=leads.Concat(new[]{task.Lead}).ToArray();
            var alarm=Choose(leads.Select(n=>n<0 ? "不提醒" : n==0 ? "准时" : n==60 ? "提前 1 小时" : n==1440 ? "提前 1 天" : "提前 "+n+" 分钟").ToArray(),Array.IndexOf(leads,task.Lead));
            var repeats=PlanRules.Names;
            var repeat=Choose(repeats,Array.IndexOf(repeats,task.Repeat));
            pair("提醒（全天按 09:00）",alarm,"重复规则",repeat);
            var rules=new StackPanel();
            form.Children.Add(rules);
            var every=DeskController.Entry("重复间隔",Math.Max(1,task.Every).ToString(),3);
            var times=DeskController.Entry("次数",task.Remaining==0 ? "" : task.Remaining.ToString(),4);
            var days=DeskController.Entry("星期",task.Days,7);
            var until=new DatePicker { SelectedDate=task.Until>0 ? (DateTime?)new DateTime(task.Until) : null };
            var after=new CheckBox { Content=View.Text("完成后按间隔生成（不选则按固定时间生成）",12),IsChecked=task.FromDone,Margin=new Thickness(0,8,0,0) };
            var weekLabel=new StackPanel(); rules.Children.Add(weekLabel);
            DeskController.Field(weekLabel,"每周哪几天（例如 一三五，留空沿用事项星期）",days);
            var row=new UniformGrid { Columns=3 }; rules.Children.Add(row);
            foreach(var pair2 in new[]{new {name="间隔（1–365）",ctrl=(FrameworkElement)every},new {name="含本次总数（可空）",ctrl=(FrameworkElement)times},new {name="截止日期（可空）",ctrl=(FrameworkElement)until}}) {
                var panel=new StackPanel { Margin=new Thickness(0,0,4,0) }; DeskController.Field(panel,pair2.name,pair2.ctrl); row.Children.Add(panel);
            }
            rules.Children.Add(after);
            var warn=View.Text("未加载调休数据的日期将按周一至周五计算。",12,View.Muted); rules.Children.Add(warn);
            Action visible=delegate {
                rules.Visibility=repeat.SelectedIndex==0 ? Visibility.Collapsed : Visibility.Visible;
                weekLabel.Visibility=repeat.SelectedIndex==2 ? Visibility.Visible : Visibility.Collapsed;
                warn.Visibility=repeat.SelectedIndex>=9 ? Visibility.Visible : Visibility.Collapsed;
            };
            repeat.SelectionChanged+=delegate { visible(); }; visible();
            var priority=Choose(new[]{"普通","重要","优先"},task.Priority);
            var notes=desk.Books("note").SelectMany(z=>z.Notes).Where(n=>!n.Deleted).ToList();
            var note=Choose(new[]{"无"}.Concat(notes.Select(n=>n.Caption)).ToArray(),notes.FindIndex(n=>n.Id==task.NoteId)+1);
            pair("优先级",priority,"关联便签",note);
            var steps=DeskController.Entry("子任务",task.Steps);
            var details=DeskController.Entry("备注",task.Details);
            foreach (var b in new[]{steps,details}) { b.Height=70; b.AcceptsReturn=true; b.TextWrapping=TextWrapping.Wrap; b.VerticalScrollBarVisibility=ScrollBarVisibility.Auto; b.VerticalContentAlignment=VerticalAlignment.Top; }
            field("子任务（每行一条）",steps); field("备注",details);
            actions.Children.Add(View.Button("取消",null,dialog.Close));
            actions.Children.Add(View.Button("保存",null,delegate {
                if (String.IsNullOrWhiteSpace(title.Text)) { title.Focus(); return; }
                bool isEvent=kind.SelectedIndex==1;
                bool timed=isEvent || end.Text.Trim()!="";
                if (!date.SelectedDate.HasValue && (timed || alarm.SelectedIndex>0 || repeat.SelectedIndex>0)) { View.Notice("请先选择日期。"); return; }
                var from=TimeSpan.Zero; var to=TimeSpan.Zero;
                if ((timed && !Clock(end,out to)) || (isEvent && (!Clock(start,out from) || from>=to)))
                { View.Notice("请按 09:30 的格式填写时间，日程的开始时间要早于结束时间。"); return; }
                Target=list.SelectedIndex>=0 && list.SelectedIndex<lists.Count ? lists[list.SelectedIndex] : null;
                long due=date.SelectedDate.GetValueOrDefault().Date.Add(to).Ticks;
                long begin=isEvent ? date.SelectedDate.Value.Date.Add(from).Ticks : 0;
                int lead=leads[alarm.SelectedIndex];
                bool reschedule=task.Due!=due || task.Timed!=timed || task.Start!=begin || task.Lead!=lead;
                int gap=1,total=0;
                if (repeat.SelectedIndex>0 && (!Int32.TryParse(every.Text,out gap) || gap<1 || gap>365 ||
                    (times.Text!="" && (!Int32.TryParse(times.Text,out total) || total<1)) ||
                    (repeat.SelectedIndex==2 && !Regex.IsMatch(days.Text,"^[一二三四五六日]*$")) ||
                    (until.SelectedDate.HasValue && until.SelectedDate.Value<date.SelectedDate.Value)))
                { View.Notice("请检查间隔、次数、星期和截止日期。"); return; }
                task.Days=repeat.SelectedIndex==2 ? days.Text : ""; task.Every=gap; task.Remaining=total;
                task.FromDone=after.IsChecked==true; task.Until=until.SelectedDate.GetValueOrDefault().Ticks;
                if (task.Due!=due) task.AnchorDay=0;
                task.Text=title.Text.Trim(); task.Event=isEvent; task.Timed=timed;
                task.Due=due; task.Start=begin; task.Lead=lead;
                task.Repeat=repeat.SelectedIndex==0 ? "" : repeats[repeat.SelectedIndex];
                task.Priority=priority.SelectedIndex; task.Details=details.Text;
                task.NoteId=note.SelectedIndex>0 ? notes[note.SelectedIndex-1].Id : "";
                task.Steps=String.Join("\n",steps.Text.Split('\n').Select(x=>x.Trim()).Where(x=>x!="").Select(x=>x.StartsWith("☐ ") || x.StartsWith("☑ ") ? x : "☐ "+x));
                if (reschedule || !lists.Any(w=>w.Tasks.Any(t=>t.Id==task.Id))) task.Schedule();
                dialog.DialogResult=true;
            },true));
        }
    }
} 
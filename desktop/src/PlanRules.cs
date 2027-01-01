using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace LingxiDesk
{
    internal static class PlanRules
    {
        internal static readonly string[] Names={"不重复","每天","每周","每月","工作日","周末","每年","每月最后一天","每月第几个星期几","法定工作日","每月最后一个工作日"};
        internal static readonly Dictionary<DateTime,bool> Workdays=new Dictionary<DateTime,bool>();
        internal static int Weekday(DateTime d) { return ((int)d.DayOfWeek+6)%7; }
        internal static bool Work(DateTime d,bool official)
        {
            bool yes;
            if (official && Workdays.TryGetValue(d.Date,out yes)) return yes;
            return Weekday(d)<5;
        }
        internal static DateTime ByWeek(DateTime first,int ordinal,int weekday)
        {
            var date=first.AddDays((weekday-Weekday(first)+7)%7+7*(ordinal-1));
            return date.Month==first.Month ? date : date.AddDays(-7);
        }
        internal static DateTime Next(DeskTask t,DateTime previous)
        {
            int n=Math.Max(1,Math.Min(365,t.Every));
            if (t.Repeat=="每年") {
                int year=previous.Year+n;
                return new DateTime(year,previous.Month,Math.Min(t.AnchorDay>0 ? t.AnchorDay : previous.Day,DateTime.DaysInMonth(year,previous.Month))).Add(previous.TimeOfDay);
            }
            if (t.Repeat.StartsWith("每月"))
            {
                var first=new DateTime(previous.Year,previous.Month,1).AddMonths(n);
                int max=DateTime.DaysInMonth(first.Year,first.Month);
                int day=t.AnchorDay>0 ? t.AnchorDay : previous.Day;
                if (t.Repeat=="每月最后一个工作日") return DeskController.MonthEndWork(first).Add(previous.TimeOfDay);
                if (t.Repeat=="每月第几个星期几")
                    return ByWeek(first,(day-1)/7+1,Weekday(previous)).Add(previous.TimeOfDay);
                return first.AddDays((t.Repeat=="每月最后一天" ? max : Math.Min(day,max))-1).Add(previous.TimeOfDay);
            }
            if (t.Repeat=="每周")
            {
                if (String.IsNullOrEmpty(t.Days)) return previous.AddDays(7*n);
                for (int i=1;i<=7;i++)
                {
                    var date=previous.AddDays(i);
                    if (t.Days.Contains("一二三四五六日"[Weekday(date)])) return date.AddDays(Weekday(date)<=Weekday(previous) ? (n-1)*7 : 0);
                }
                return previous.AddDays(7*n);
            }
            if (t.Repeat=="工作日" || t.Repeat=="法定工作日" || t.Repeat=="周末") {
                var date=previous;
                while (n>0) {
                    date=date.AddDays(1);
                    if (t.Repeat=="周末" ? Weekday(date)>=5 : Work(date,t.Repeat=="法定工作日")) n--;
                }
                return date;
            }
            return previous.AddDays(n);
        }
        internal static DeskTask Following(DeskTask t,DateTime now)
        {
            if (t.Due==0 || String.IsNullOrEmpty(t.Repeat) || t.Remaining==1 || t.When.Year>2100) return null;
            var next=t.Copy();
            next.AnchorDay=t.AnchorDay==0 ? t.When.Day : t.AnchorDay;
            var d=Next(next,t.FromDone ? now.Date.Add(t.When.TimeOfDay) : t.When);
            if (d.Year>2100 || (t.Until>0 && d.Date.Ticks>t.Until)) return null;
            if (t.Remaining>1) next.Remaining--;
            next.Id=Guid.NewGuid().ToString("N"); next.Previous=t.Id; next.Done=false;
            next.Due=d.Ticks; if (next.Start>0) next.Start+=next.Due-t.Due;
            next.Steps=(next.Steps??"").Replace("☑ ","☐ ");
            next.Schedule(); return next;
        }
        internal static int Depth(Zone z,DeskTask t)
        {
            int n=0;
            while (t!=null && !String.IsNullOrEmpty(t.Parent) && n<6)
            {
                t=z.Tasks.Find(x=>x.Id==t.Parent);
                if (t!=null) n++;
            }
            return n;
        }
        internal static List<DeskTask> Branch(Zone z,DeskTask t)
        {
            var all=new List<DeskTask>{t};
            for(int i=0;i<all.Count;i++) all.AddRange(z.Tasks.Where(x=>x.Parent==all[i].Id && !all.Contains(x)));
            return all;
        }
        internal static IEnumerable<DeskTask> Order(Zone z,DeskTask parent=null,int level=0)
        {
            var ids=new HashSet<string>(z.Tasks.Select(t=>t.Id));
            var children=z.Tasks.ToLookup(t=>String.IsNullOrEmpty(t.Parent) || !ids.Contains(t.Parent) ? "" : t.Parent);
            return Ordered(children,parent==null ? "" : parent.Id,level);
        }
        static IEnumerable<DeskTask> Ordered(ILookup<string,DeskTask> children,string key,int level)
        {
            if(level>=5) yield break;
            foreach(var t in children[key]) {
                yield return t;
                if(!t.Collapsed && children.Contains(t.Id)) foreach(var child in Ordered(children,t.Id,level+1)) yield return child;
            }
        }
        internal static bool Reparent(Zone z,DeskTask source,DeskTask dest,bool before)
        {
            if (source==null || !z.Tasks.Contains(source) || dest!=null && !z.Tasks.Contains(dest)) return false;
            var subtree=Branch(z,source);
            if (subtree.Contains(dest)) return false;
            int depth=dest==null ? 0 : Depth(z,dest)+(before ? 0 : 1);
            if (depth+subtree.Max(x=>Depth(z,x))-Depth(z,source)>=5) return false;
            source.Parent=dest==null ? "" : before ? dest.Parent : dest.Id;
            if (dest!=null) dest.Collapsed=false;
            z.Tasks.Remove(source);
            z.Tasks.Insert(before && dest!=null ? z.Tasks.IndexOf(dest) : z.Tasks.Count,source);
            return true;
        }
    }

    internal sealed partial class DeskController
    {
        void Follow(Zone owner,DeskTask t,DateTime? catchUp=null)
        {
            if (owner.Tasks.Concat(owner.Trash).Any(x=>x.Previous==t.Id)) return;
            var next=PlanRules.Following(t,DateTime.Now);
            if (next==null) return;
            // 长期离线后保留已有逾期任务，跳过过久的历史空档，避免一次产生数千条提醒。
            if (catchUp.HasValue && next.When<catchUp.Value.Date.AddDays(-31)) {
                while(next.When<catchUp.Value.Date) {
                    var following=PlanRules.Following(next,catchUp.Value);
                    if (following==null) break;
                    next=following;
                }
                next.Previous=t.Id;
            }
            var branch=PlanRules.Branch(owner,t);
            var map=new Dictionary<string,string>{{t.Id,next.Id}};
            owner.Tasks.Add(next);
            foreach(var child in branch.Skip(1))
            {
                var copy=child.Copy();
                copy.Id=Guid.NewGuid().ToString("N"); map[child.Id]=copy.Id;
                copy.Parent=map[child.Parent]; copy.Done=false; copy.Previous="";
                if (copy.Due>0) { copy.Due+=next.Due-t.Due; if(copy.Start>0) copy.Start+=next.Due-t.Due; }
                copy.Schedule(); owner.Tasks.Add(copy);
            }
        }
        internal void AdvanceSeries(DateTime now)
        {
            int count=0;
            foreach(var z in Books("todo"))
            {
                var parents=new HashSet<string>(z.Tasks.Concat(z.Trash).Select(x=>x.Previous));
                foreach(var t in z.Tasks.Where(x=>!String.IsNullOrEmpty(x.Repeat) && !x.FromDone && x.Due>0 && x.When<=now && !parents.Contains(x.Id)).ToList())
                {
                    var current=t;
                    while (current.When<=now && count<366)
                    {
                        Follow(z,current,now);
                        current=z.Tasks.FirstOrDefault(x=>x.Previous==current.Id);
                        if (current==null) break;
                        count++;
                    }
                }
            }
            if (count>0) Publish(null);
        }
        internal IEnumerable<DeskTask> CalendarPlans(DateTime end,DateTime? start=null)
        {
            var all=Plans().ToList();
            var existing=new HashSet<string>(all.Concat(Books("todo").SelectMany(b=>b.Trash)).Select(t=>t.Previous));
            foreach(var task in all)
            {
                if (task.Done || task.Due==0) continue;
                if(task.When>=end) continue;
                if(!start.HasValue || task.When>=start.Value) yield return task;
                if (task.FromDone || String.IsNullOrEmpty(task.Repeat) || existing.Contains(task.Id)) continue;
                var next=task;
                for(int i=0;i<3700 && next.When<end;i++)
                {
                    next=PlanRules.Following(next,DateTime.Today);
                    if (next==null || next.When>=end) break;
                    if (start.HasValue && next.When<start.Value) continue;
                    next.Projection=task;
                    yield return next;
                }
            }
        }
        internal void SetDone(FrameworkElement root,DeskTask task,bool done)
        {
            var z=ListOf(task); if(z==null)return;
            var children=PlanRules.Branch(z,task).Skip(1).Where(t=>!t.Done).ToList();
            if (done && (children.Count>0 || (task.Steps??"").Contains("☐")) && View.Confirm(Window.GetWindow(root),"同时完成未完成的子任务？","完成父任务","一起完成","仅完成父任务"))
            {
                task.Steps=(task.Steps??"").Replace("☐","☑");
                foreach(var child in children) { child.Done=true; child.Schedule(); }
            }
            Complete(task,done);
        }
        internal void ChildMenu(FrameworkElement source,DeskTask task)
        {
            var z=ListOf(task);
            if (z==null) return;
            var menu=new ContextMenu();
            if (PlanRules.Depth(z,task)<4) {
                View.Menu(menu,"添加子任务…",()=>Plan(source,null,null,new DeskTask { Parent=task.Id },z));
                View.Menu(menu,"灵犀智能拆解…",()=>Assist(source,z,task.Text,task,null));
                if (!String.IsNullOrWhiteSpace(task.Steps)) View.Menu(menu,"将清单行转成独立子任务",delegate {
                    foreach(var line in task.Steps.Split('\n')) z.Tasks.Add(new DeskTask { Text=line.TrimStart('☑','☐',' '),Done=line.StartsWith("☑"),Parent=task.Id });
                    task.Steps=""; task.Collapsed=false; Publish(null);
                });
            }
            if (!String.IsNullOrEmpty(task.Parent)) View.Menu(menu,"转为独立任务",delegate { PlanRules.Reparent(z,task,null,false); Publish(null); });
            View.Menu(menu,"移动到…",null);
            var targets=(MenuItem)menu.Items[menu.Items.Count-1];
            foreach(var other in z.Tasks.Except(PlanRules.Branch(z,task)))
                View.Menu(targets,other.Text,delegate { if (!PlanRules.Reparent(z,task,other,false)) View.Notice("最多支持五级。"); Publish(null); });
            View.Menu(menu,"移到最近删除",()=>RemovePlan(task));
            View.Popup(source,menu);
        }
    }
}

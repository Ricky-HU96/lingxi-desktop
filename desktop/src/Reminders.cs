using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        DateTime minute;
        long lastAlarm=-1;
        string ProgramPath { get { return System.Reflection.Assembly.GetExecutingAssembly().Location; } }
        internal void SetAfterExit(bool on)
        {
            if (TestFolder!=null) return;
            ReminderJob.Schedule(ProgramPath,on ? NextAlarm() : null);
            Pref.AfterExit=on;
        }
        DateTime? NextAlarm()
        {
            return Plans().Where(t=>!t.Done && t.Alarm>0).OrderBy(t=>t.Alarm).Select(t=>(DateTime?)new DateTime(t.Alarm)).FirstOrDefault();
        }
        void SyncJob(bool force)
        {
            if (TestFolder!=null || !Pref.AfterExit) return;
            var next=NextAlarm();
            if (!force && lastAlarm==next.GetValueOrDefault().Ticks) return;
            try { ReminderJob.Schedule(ProgramPath,next); lastAlarm=next.GetValueOrDefault().Ticks; }
            catch(Exception ex) { Home.Status("系统提醒登记失败，请保持程序运行。"+ex.Message); }
        }
        internal void CloseAlarm() { if (reminders!=null) reminders.Close(); }
        internal void ReminderOnly()
        {
            if (!Pref.AfterExit) return;
            AdvanceSeries(DateTime.Now);
            var due=DueNow(DateTime.Now);
            foreach(var t in due) { t.Alarm=0; t.Notified=true; }
            if (due.Length==0) { SyncJob(true); return; }
            Save();
            var clock=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromSeconds(2) };
            clock.Tick+=delegate { Remind(DateTime.Now); };
            clock.Start();
            try { ShowReminders(); } finally { clock.Stop(); Save(); }
        }
        internal DeskTask[] DueNow(DateTime now)
        {
            return Plans().Where(t=>!t.Done && t.Alarm>0 && t.Alarm<=now.Ticks).OrderBy(t=>t.Alarm).ToArray();
        }
        void Remind(DateTime now)
        {
            if (tray==null) { if (reminders!=null && DueNow(now).Length>0) { foreach (var t in DueNow(now)) { t.Alarm=0; t.Notified=true; } Save(); if (refreshReminder!=null) refreshReminder(); } return; }
            if (!Ready) return;
            if (minute.Date!=now.Date || minute.Minute!=now.Minute) AdvanceSeries(now);
            var due=DueNow(now);
            if (due.Length>0)
            {
                string message=due[0].Text;
                if (message.Length>90) message=message.Substring(0,90)+"…";
                tray.ShowBalloonTip(12000,"待办与日程提醒",message+(due.Length>1 ? " 等 "+due.Length+" 项" : "")+"\n点击查看或稍后提醒",Forms.ToolTipIcon.Info);
                foreach(var t in due) { t.Alarm=0; t.Notified=true; }
                Save();
            }
            if (due.Length>0 || minute!=now.Date.AddMinutes(now.Hour*60+now.Minute))
            {
                minute=now.Date.AddMinutes(now.Hour*60+now.Minute);
                if (PlannerChanged!=null) PlannerChanged(new Zone { Kind="todo" });
            }
        }
        internal static void Snooze(DeskTask task,DateTime time)
        {
            task.Notified=false; task.Alarm=time.Ticks;
        }
        Window reminders;
        Action refreshReminder;
        void ShowReminders()
        {
            if (reminders!=null) { reminders.Activate(); return; }
            reminders=ServiceWindow(Home.IsVisible ? Home : null,"待办与日程提醒",480,415);
            var rows=new StackPanel { Margin=new Thickness(18) };
            reminders.Content=new ScrollViewer { Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            Action draw=null;
            draw=delegate {
                rows.Children.Clear();
                foreach(var t in Plans().Where(t=>!t.Done && (t.Notified || t.Alarm>0)).OrderByDescending(t=>t.Notified).ThenBy(t=>t.Alarm))
                {
                    var item=View.Text((t.Notified ? "已提醒 · " : "")+t.Text,15,View.Ink,true);
                    item.Margin=new Thickness(0,10,0,4); rows.Children.Add(item);
                    rows.Children.Add(View.Text(Describe(t),12,View.Muted));
                    var tools=View.Row(); tools.Margin=new Thickness(0,6,0,8); rows.Children.Add(tools);
                    tools.Children.Add(View.Button("完成",null,delegate { Complete(t,true); draw(); },true));
                    tools.Children.Add(View.Button("编辑",null,delegate { Plan(rows,t,null); draw(); }));
                    if (!t.Notified) continue;
                    var later=View.Button("稍后提醒 ▾",null,delegate {});
                    later.Click+=delegate {
                        var menu=new ContextMenu();
                        Action<DateTime> postpone=date=>{ Snooze(t,date); Publish(null); draw(); };
                        foreach(int minutes in new[]{5,10,30,60}) View.Menu(menu,minutes+" 分钟后",()=>postpone(DateTime.Now.AddMinutes(minutes)));
                        View.Menu(menu,"明天 09:00",()=>postpone(DateTime.Today.AddDays(1).AddHours(9)));
                        View.Menu(menu,"自定义…",delegate {
                            DateTime value;
                            var result=View.Input(reminders,"稍后提醒时间",DateTime.Now.AddHours(1).ToString("yyyy-MM-dd HH:mm"),s=>!DateTime.TryParse(s,out value) || value<=DateTime.Now);
                            if (DateTime.TryParse(result,out value)) postpone(value);
                        });
                        View.Popup(later,menu);
                    };
                    tools.Children.Add(later);
                }
                if (rows.Children.Count==0) rows.Children.Add(View.Text("暂无待提醒的事项",14,View.Muted));
            };
            draw();
            refreshReminder=draw;
            try { reminders.ShowDialog(); } finally { reminders=null; refreshReminder=null; }
        }
    }
}

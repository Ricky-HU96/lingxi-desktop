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
        internal DeskTask[] DueNow(DateTime now)
        {
            return Plans().Where(t=>!t.Done && t.Alarm>0 && t.Alarm<=now.Ticks).OrderBy(t=>t.Alarm).ToArray();
        }
        void Remind(DateTime now)
        {
            if (tray==null || !Ready) return;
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
                    foreach (int n in new[]{10,60})
                        tools.Children.Add(View.Button(n+" 分钟后",null,delegate { Snooze(t,DateTime.Now.AddMinutes(n)); Publish(null); draw(); }));
                }
                if (rows.Children.Count==0) rows.Children.Add(View.Text("暂无待提醒的事项",14,View.Muted));
            };
            draw();
            try { reminders.ShowDialog(); } finally { reminders=null; }
        }
    }
}

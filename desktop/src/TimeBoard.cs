using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        internal readonly Dictionary<string,AgendaData> Calendars=new Dictionary<string,AgendaData>();
        internal IEnumerable<AgendaEvent> Subscriptions(DateTime start,DateTime end)
        {
            foreach(var pair in Calendars.Where(p=>Books("calendar").Any(z=>z.Key==p.Key && z.FollowAgenda)))
                for(var m=new DateTime(start.Year,start.Month,1);m<end;m=m.AddMonths(1))
                    foreach(var e in pair.Value.Events.SelectMany(e=>e.ForMonth(m)))
                        if (e.Start<end && (e.End>start || e.Start>=start)) yield return e;
        }
        internal static DateTime BeginOf(DeskTask t) { return t.Start>0 ? new DateTime(t.Start) : t.When; }
        internal DateTime EndOf(DeskTask t) { return t.Event ? t.When : t.Timed ? t.When.AddMinutes(Pref.Duration) : t.When.Date.AddDays(1); }
        internal void PlaceTime(DeskTask t,DateTime a,DateTime b)
        {
            if (ListOf(t)==null || a.Date!=b.Date || b<=a) return;
            t.Start=a.Ticks; t.Due=b.Ticks; t.Event=t.Timed=true; t.Schedule(); Publish(null);
        }
        internal IEnumerable<DateTime> Slots(DateTime start,int minutes,bool weekend)
        {
            var end=start.AddDays(7);
            var events=Subscriptions(start,end).Where(x=>!x.AllDay).ToList();
            var plans=CalendarPlans(end,start.Date.AddDays(-1)).Where(t=>t.Timed).ToList();
            var open=TimeSpan.Parse(Pref.Work); var close=TimeSpan.Parse(Pref.Off);
            var lunch=TimeSpan.Parse(Pref.Lunch); var resume=TimeSpan.Parse(Pref.Resume);
            for (var day=start.Date;day<end;day=day.AddDays(1)) {
                if (weekend==PlanRules.Work(day,true)) continue;
                for (var d=day.Add(open);d.AddMinutes(minutes)<=day.Add(close);d=d.AddMinutes(30)) {
                    var b=d.AddMinutes(minutes);
                    if (d<DateTime.Now || d<day.Add(resume) && b>day.Add(lunch)) continue;
                    if (plans.Any(t=>BeginOf(t)<b && EndOf(t)>d) || events.Any(e=>e.Start<b && e.End>d)) continue;
                    yield return d;
                }
            }
        }
        internal void SuggestSlots(FrameworkElement source,Zone z,string text,Action accepted,int skip=0)
        {
            var date=DateTime.Today;
            if (text.Contains("下周")) date=date.AddDays(7-PlanRules.Weekday(date));
            else if(text.Contains("明天")) date=date.AddDays(1);
            else if(text.Contains("后天")) date=date.AddDays(2);
            var amount=Regex.Match(text,@"([两一二三四五六七八九十\d]+)个?(小时|分钟)");
            int minutes=amount.Success ? Num(amount.Groups[1].Value)*(amount.Groups[2].Value=="小时" ? 60 : 1) : Pref.Duration;
            if(minutes<1 || minutes>720) { View.Notice("请使用 1 分钟至 12 小时的时长。"); return; }
            var menu=new ContextMenu();
            View.Menu(menu,"避开午休和已加载的定时日程",null).IsEnabled=false;
            bool specific=text.Contains("今天") || text.Contains("明天") || text.Contains("后天");
            var available=Slots(date,minutes,specific ? !PlanRules.Work(date,true) : text.Contains("周末")).Where(d=>
                (!specific || d.Date==date) && (!text.Contains("下午") || d.Hour>=12) && (!text.Contains("上午") || d.AddMinutes(minutes).TimeOfDay<=TimeSpan.FromHours(12))).GroupBy(d=>d.Date)
                .SelectMany(group=>group.Select((d,n)=>new { d,n })).OrderBy(item=>item.n).Select(item=>item.d).ToList();
            if(skip>=available.Count) skip=0;
            foreach(var slot in available.Skip(skip).Take(3))
                View.Menu(menu,slot.ToString("M月d日 ddd HH:mm")+" – "+slot.AddMinutes(minutes).ToString("HH:mm"),delegate {
                    var draft=new DeskTask { Text=text.Trim()=="" ? "新日程" : text,Start=slot.Ticks,Due=slot.AddMinutes(minutes).Ticks,Event=true,Timed=true,Lead=Pref.Lead };
                    draft.Schedule(); Review(source,z,new List<DeskTask>{draft},null,null,accepted);
                });
            if (available.Count>3) View.Menu(menu,"重新推荐",()=>SuggestSlots(source,z,text,accepted,skip+3));
            if (available.Count==0) View.Menu(menu,"没有匹配的空闲时段",null).IsEnabled=false;
            menu.Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint; menu.IsOpen=true;
        }
        TimeBoard board;
        internal void OpenBoard(DateTime day,string mode)
        {
            if (board==null) { board=new TimeBoard(this,day,mode); board.Window.Closed+=delegate { board=null; }; board.Window.Show(); }
            else { board.Select(day,mode); board.Window.WindowState=WindowState.Normal; board.Window.Activate(); }
        }
    }

    internal sealed class TimeBoard
    {
        readonly DeskController desk;
        internal readonly Window Window;
        internal readonly DockPanel Root=new DockPanel { Margin=new Thickness(16) };
        readonly ScrollViewer scroll=new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto };
        readonly TextBlock title=View.Text("",19,View.Ink,true);
        readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromMinutes(1) };
        DateTime day,first;
        string mode;
        int count;
        const int H=60;
        int W=134;
        readonly ScrollViewer dates=new ScrollViewer { MaxHeight=174,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden };
        internal TimeBoard(DeskController c,DateTime d,string m)
        {
            desk=c; Window=DeskController.ServiceWindow(null,"日历 · 灵犀桌面管家",1080,760);
            Window.Content=Root;
            var top=View.Docked(Root,new DockPanel { Margin=new Thickness(0,0,0,10) },Dock.Top);
            View.Docked(top,View.Tool("\uE76B","上一页",()=>Select(day.AddDays(mode=="日" ? -1 : -7),mode)));
            View.Docked(top,View.Tool("\uE76C","下一页",()=>Select(day.AddDays(mode=="日" ? 1 : 7),mode)));
            var tools=View.Docked(top,View.Row(),Dock.Right);
            tools.Children.Add(View.Button("今天",null,()=>Select(DateTime.Today,mode)));
            foreach(var value in new[]{"日","周","工作周"}) tools.Children.Add(View.Button(value,null,()=>Select(day,value)));
            tools.Children.Add(View.Button("新建","\uE710",()=>desk.Plan(Root,null,day),true));
            title.Margin=new Thickness(8,0,0,0); top.Children.Add(title);
            View.Docked(Root,dates,Dock.Top);
            Root.Children.Add(scroll);
            scroll.ScrollChanged+=delegate(object sender,ScrollChangedEventArgs e) {
                dates.ScrollToHorizontalOffset(scroll.HorizontalOffset);
                Fit();
            };
            timer.Tick+=delegate { Draw(); };
            Window.Loaded+=delegate { desk.PlannerChanged+=Changed; timer.Start(); scroll.ScrollToVerticalOffset(7*H); };
            Window.Closed+=delegate { desk.PlannerChanged-=Changed; timer.Stop(); };
            Select(d,m);
        }
        void Fit()
        {
            if(count==0 || scroll.ViewportWidth<100) return;
            int width=Math.Max(134,(int)(scroll.ViewportWidth-56)/count);
            if(width!=W && !Window.IsMouseCaptureWithin) { W=width; Draw(); }
        }
        void Changed(Zone z) { if (z==null || z.Kind!="note") Draw(); }
        internal void Select(DateTime d,string value)
        {
            if (d.Year<1901 || d.Year>2100) return;
            day=d.Date; mode=value;
            count=value=="日" ? 1 : value=="工作周" ? 5 : 7;
            first=count==1 ? day : day.AddDays(-(count==7 && desk.Pref.Week==1 ? (int)day.DayOfWeek : PlanRules.Weekday(day)));
            Draw();
        }
        static void At(Canvas canvas,FrameworkElement child,double x,double y,double width,double height)
        {
            Canvas.SetLeft(child,x); Canvas.SetTop(child,y); child.Width=width; child.Height=height; canvas.Children.Add(child);
        }
        internal static int Snap(double y) { return Math.Min(1425,Math.Max(0,(int)Math.Round(y/15)*15)); }
        void Draw()
        {
            if (Mouse.Captured!=null && Window.IsMouseCaptureWithin) return;
            title.Text=first.ToString("yyyy年 M月d日")+" · "+mode+"视图";
            var end=first.AddDays(count);
            var tasks=desk.CalendarPlans(end,first).ToList();
            var external=desk.Subscriptions(first,end).ToList();
            var header=new Canvas { Width=56+count*W,Height=66 };
            dates.Content=header;
            var canvas=new Canvas { Width=header.Width,Height=H*24,Background=Fluent.Card,ClipToBounds=true };
            scroll.Content=canvas;
            for(int h=0;h<24;h++)
            {
                At(canvas,View.Text(h.ToString("00")+":00",11,View.Muted),4,h*H+2,46,18);
                At(canvas,new Border { Background=Fluent.Edge,IsHitTestVisible=false },54,h*H,canvas.Width-54,1);
            }
            At(header,View.Text("全天",12,View.Muted),4,31,45,24);
            double max=66;
            for(int n=0;n<count;n++)
            {
                var date=first.AddDays(n); double x=56+n*W;
                At(header,View.Text(date.ToString("M/d ddd"),14,date==DateTime.Today ? View.Blue : View.Ink,true),x+6,3,W-6,23);
                var col=new Border { Background=date==DateTime.Today ? View.Brush(View.Blue,.045) : Brushes.Transparent,BorderBrush=Fluent.Edge,BorderThickness=new Thickness(1,0,0,0),AllowDrop=true };
                At(canvas,col,x,0,W,H*24);
                BindColumn(canvas,col,date,x);
                int y=30;
                var list=tasks.Where(t=>t.When.Date==date).ToList();
                foreach(var t in list.Where(t=>!t.Timed))
                {
                    var chip=View.Button(t.Text,null,()=>desk.Plan(Root,t.Projection??t,null),false,true);
                    chip.Padding=new Thickness(3); chip.Margin=new Thickness(0); chip.MinHeight=0; WidgetPalette.Choose(chip,true);
                    At(header,chip,x+2,y,W-5,24); y+=26;
                }
                foreach(var item in external.Where(e=>e.Start.Date<=date && (date<e.End || e.Start.Date==date)))
                {
                    if (item.AllDay) { At(header,View.Text(item.Title,11,View.Muted),x+4,y,W-6,22); y+=24; continue; }
                    var badge=View.Text(item.Title,11,View.Muted);
                    badge.Background=Fluent.Active; badge.ToolTip="订阅 · 只读 · "+item.Title;
                    At(canvas,badge,x+3,Math.Max(0,(item.Start-date).TotalMinutes),W-6,Math.Max(17,item.Length.TotalMinutes));
                }
                max=Math.Max(max,y+6);
                var timed=list.Where(t=>t.Timed).OrderBy(DeskController.BeginOf).ToList();
                // 重叠的事项分列放置。
                int pos=0;
                while (pos<timed.Count)
                {
                    var current=timed[pos++];
                    var group=new List<DeskTask>{current}; var until=desk.EndOf(current);
                    while (pos<timed.Count && DeskController.BeginOf(timed[pos])<until) {
                        var finish=desk.EndOf(timed[pos]);
                        if (finish>until) until=finish;
                        group.Add(timed[pos++]);
                    }
                    double width=(W-4.0)/group.Count;
                    for(int i=0;i<group.Count;i++) Block(canvas,group[i],x+2+width*i,width);
                }
                if (date==DateTime.Today) At(canvas,new Border { Background=View.Brush("#ED6859"),IsHitTestVisible=false },x,DateTime.Now.TimeOfDay.TotalMinutes,W,2);
            }
            header.Height=max;
        }
        void BindColumn(Canvas canvas,Border col,DateTime date,double x)
        {
            int start=0;
            var mark=new Border { Background=View.Brush(View.Blue,.25),IsHitTestVisible=false,Visibility=Visibility.Hidden };
            At(canvas,mark,x,0,W,15);
            col.MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e) {
                start=Snap(e.GetPosition(col).Y); col.CaptureMouse(); mark.Visibility=Visibility.Visible; Canvas.SetTop(mark,start); mark.Height=15;
            };
            col.MouseMove+=delegate(object s,MouseEventArgs e) {
                if (!col.IsMouseCaptured) return;
                int finish=Snap(e.GetPosition(col).Y);
                Canvas.SetTop(mark,Math.Min(finish,start)); mark.Height=Math.Max(15,Math.Abs(finish-start));
            };
            col.MouseLeftButtonUp+=delegate {
                if (!col.IsMouseCaptured) return;
                col.ReleaseMouseCapture(); mark.Visibility=Visibility.Hidden;
                var begin=date.AddMinutes(Canvas.GetTop(mark)); var end=begin.AddMinutes(mark.Height);
                if (end.Date!=date) end=date.AddMinutes(1439);
                desk.Plan(Root,null,null,new DeskTask { Event=true,Timed=true,Start=begin.Ticks,Due=end.Ticks,Lead=desk.Pref.Lead });
            };
            col.DragOver+=delegate(object s,DragEventArgs e) { e.Effects=e.Data.GetDataPresent(TaskView.Transfer,false) ? DragDropEffects.Move : DragDropEffects.None; e.Handled=true; };
            col.Drop+=delegate(object s,DragEventArgs e) {
                string key=e.Data.GetData(TaskView.Transfer,false) as string;
                var t=desk.Plans().FirstOrDefault(a=>a.Id==key); if(t==null) return;
                var begin=date.AddMinutes(Snap(e.GetPosition(col).Y));
                desk.PlaceTime(t,begin,begin.AddMinutes(Math.Min(desk.Pref.Duration,1439-begin.TimeOfDay.TotalMinutes))); e.Handled=true;
            };
        }
        void Block(Canvas canvas,DeskTask t,double x,double w)
        {
            var start=DeskController.BeginOf(t);
            var duration=Math.Min((desk.EndOf(t)-start).TotalMinutes,1439-start.TimeOfDay.TotalMinutes);
            double y=start.TimeOfDay.TotalMinutes;
            string text=start.ToString("HH:mm")+" "+t.Text;
            var book=desk.ListOf(t.Projection??t);
            string color=book==null ? View.Blue : View.Colors[book.Tint];
            var label=View.Text(text,11,View.Ink,true); label.TextWrapping=TextWrapping.Wrap;
            var box=new Border { Background=View.Brush(color,.22),BorderBrush=View.Brush(color),BorderThickness=new Thickness(3,0,0,0),
                Child=label,CornerRadius=new CornerRadius(5),Padding=new Thickness(3),ToolTip=t.Projection==null ? text : "重复预览 · 点击编辑来源",ClipToBounds=true };
            At(canvas,box,x,y,Math.Max(1,w-1),Math.Max(16,duration-1));
            Point origin=new Point(); int edge=0;
            box.MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e) {
                origin=e.GetPosition(canvas); double offset=e.GetPosition(box).Y;
                edge=offset<5 ? -1 : offset>box.ActualHeight-5 ? 1 : 0;
                box.CaptureMouse(); Panel.SetZIndex(box,10);
            };
            box.MouseMove+=delegate(object s,MouseEventArgs e) {
                double offset=e.GetPosition(box).Y;
                box.Cursor=offset<5 || offset>box.ActualHeight-5 ? Cursors.SizeNS : Cursors.SizeAll;
                if (!box.IsMouseCaptured || t.Projection!=null) return;
                var point=e.GetPosition(canvas);
                double delta=Math.Round((point.Y-origin.Y)/15)*15;
                if (edge==0) Canvas.SetLeft(box,56+W*Math.Max(0,Math.Min(count-1,(int)((point.X-56)/W))));
                double a=edge==1 ? y : Math.Max(0,Math.Min(edge==-1 ? y+duration-5 : 1439-duration,y+delta));
                double b=edge<0 ? y+duration : edge==0 ? a+duration : Math.Min(1439,Math.Max(y+5,y+duration+delta));
                Canvas.SetTop(box,a); box.Height=Math.Max(1,b-a);
            };
            box.MouseLeftButtonUp+=delegate(object s,MouseButtonEventArgs e) {
                if (!box.IsMouseCaptured) return;
                box.ReleaseMouseCapture();
                if (t.Projection!=null || (e.GetPosition(canvas)-origin).Length<5) { desk.Plan(Root,t.Projection??t,null); Draw(); return; }
                var a=first.AddDays((int)((Canvas.GetLeft(box)-56)/W)).AddMinutes(Canvas.GetTop(box));
                desk.PlaceTime(t,a,a.AddMinutes(edge==0 ? duration : box.Height)); Draw();
            };
        }
    }
}

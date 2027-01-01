using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LingxiDesk
{
    internal static class SystemCalendar
    {
        // 桌面程序只构建 64 位版本。仅在用户点击时发送系统日历快捷键，不接管系统窗口。
        [StructLayout(LayoutKind.Explicit,Size=40)]
        struct Input
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public ushort Key;
            [FieldOffset(12)] public uint Flags;
        }
        [DllImport("user32.dll",SetLastError=true)]
        static extern uint SendInput(uint count,Input[] inputs,int size);
        static Input Key(ushort code,bool up) { return new Input { Type=1,Key=code,Flags=(uint)((up ? 2 : 0)+(code==0x5B ? 1 : 0)) }; }
        internal static void Open()
        {
            int build;
            if (!Int32.TryParse(Convert.ToString(Microsoft.Win32.Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuild","")),out build) || build<22000)
            { View.Notice("请点击任务栏右下角的日期打开系统日历。"); return; }
            if (Keyboard.Modifiers!=ModifierKeys.None || Keyboard.IsKeyDown(System.Windows.Input.Key.N))
            { View.Notice("请松开键盘按键后重试，或按 Win + N 打开系统日历。"); return; }
            var keys=new [] { Key(0x5B,false),Key(0x4E,false),Key(0x4E,true),Key(0x5B,true) };
            uint sent=SendInput(4,keys,40);
            if (sent==4) return;
            if (sent>0) SendInput(2,new [] { keys[2],keys[3] },40);
            View.Notice("系统未接受快捷键，请点击任务栏右下角的日期。");
        }
    }

    internal sealed partial class DeskController
    {
        internal void CalendarSettings(ItemsControl menu,Zone z,Window owner)
        {
            View.Menu(menu,"显示本机待办与日程",delegate { Change(delegate { z.HideLocal=!z.HideLocal; z.ContentRevision++; }); },!z.HideLocal);
            View.Menu(menu,"打开系统日历",SystemCalendar.Open);
            View.Menu(menu,"日程接入教程…",delegate { AgendaGuide(owner); });
            View.Menu(menu,"跟随 Windhawk 日程",delegate {
                if (z.FollowAgenda) { Change(delegate { z.FollowAgenda=false; }); return; }
                bool usePublic=!AgendaData.Installed();
                if (usePublic && !AgendaData.Installed(true))
                {
                    if (!AgendaGuide(owner,true)) return;
                    usePublic=!AgendaData.Installed();
                    if (usePublic && !AgendaData.Installed(true)) return;
                }
                string question="允许这张月历读取 "+(usePublic ? "公开版的日历订阅" : "农历定制版的纪念日和日历订阅")+"吗？\n\n"+
                    "显示月历时会直接请求已配置的 HTTPS 日历并读取本地 .ics 文件，日程可能在桌面上可见。"+
                    "不会上传给灵犀，不保存订阅地址或日程内容，也不会改动插件。";
                if (!View.Confirm(owner,question,"跟随日程","允许读取")) return;
                Change(delegate {
                    z.PublicAgenda=usePublic; z.FollowAgenda=true;
                    if (!z.Locked && z.StackId==null)
                    { z.Height=Math.Max(z.Height,476); z.Width=Math.Max(z.Width,344); }
                });
            },z.FollowAgenda);
        }
    }

    internal sealed class AgendaCard
    {
        readonly Zone zone;
        readonly bool preview;
        readonly TextBlock title=View.Text("",14,View.Ink,true);
        readonly TextBlock summary=View.Text("",12,View.Ink,true);
        readonly TextBlock state=View.Text("",11,View.Muted);
        readonly UniformGrid days=new UniformGrid { Rows=6,Columns=7 };
        readonly StackPanel entries=new StackPanel();
        readonly RowDefinition listRow=new RowDefinition();
        readonly Grid agenda=new Grid();
        readonly ScrollViewer scroll=new ScrollViewer { VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(30) };
        readonly Button back,next,refresh;
        internal readonly Grid Root=new Grid { Margin=new Thickness(10,0,10,9) };
        DateTime today=DateTime.Today,selected=DateTime.Today,month;
        bool full,small,busy;
        CancellationTokenSource active;
        AgendaData data=new AgendaData();
        readonly Dictionary<DateTime,List<AgendaEvent>> dates=new Dictionary<DateTime,List<AgendaEvent>>();
        static readonly ChineseLunisolarCalendar lunar=new ChineseLunisolarCalendar();
        internal static string Lunar(DateTime day)
        {
            if (day<lunar.MinSupportedDateTime || day>lunar.MaxSupportedDateTime) return "";
            int n=lunar.GetDayOfMonth(day);
            if (n==1)
            {
                int m=lunar.GetMonth(day),leap=lunar.GetLeapMonth(lunar.GetYear(day));
                bool extra=leap==m;
                if (leap>0 && m>=leap) m--;
                return (extra ? "闰" : "")+"正二三四五六七八九十冬腊"[m-1]+"月";
            }
            return n==10 ? "初十" : n==20 ? "二十" : n==30 ? "三十" :
                (n<10 ? "初" : n<20 ? "十" : "廿")+"一二三四五六七八九"[n%10-1];
        }
        internal static string Dot(string color)
        {
            switch ((color??"").ToLowerInvariant())
            {
                case "none":return null;
                case "red":return "#E54351";
                case "orange":return "#EA8323";
                case "blue":return "#3484E7";
                case "green":return "#0DA677";
                case "pink":return "#E35EA6";
                case "yellow":return "#EAB619";
                default:return View.Blue;
            }
        }
        static Border Pip(string color,double size)
        {
            return new Border { Width=size,Height=size,Background=View.Brush(color),
                CornerRadius=new CornerRadius(size/2),Margin=new Thickness(1,0,1,0),VerticalAlignment=VerticalAlignment.Center };
        }

        readonly DeskController desk;
        bool Week { get { return zone.CalendarMode=="周"; } }
        bool ListMode { get { return zone.CalendarMode=="列表"; } }
        void Changed(Zone changed) { if (changed==null || changed.Kind=="todo") Draw(); }
        IEnumerable<DeskTask> Local()
        {
            return desk==null || zone.HideLocal ? Enumerable.Empty<DeskTask>() :
                desk.CalendarPlans(month.AddMonths(1).AddDays(14),month.AddDays(-7)).OrderBy(t=>t.Start>0 ? t.Start : t.Due);
        }
        internal AgendaCard(Zone z,bool sample,DeskController controller=null)
        {
            zone=z; preview=sample; desk=controller;
            if (desk!=null && !preview) {
                Root.Loaded+=delegate { desk.PlannerChanged-=Changed; desk.PlannerChanged+=Changed; Draw(); };
                Root.Unloaded+=delegate { desk.PlannerChanged-=Changed; };
            }
            Root.RowDefinitions.Add(new RowDefinition { Height=new GridLength(preview ? 22 : 32) });
            Root.RowDefinitions.Add(new RowDefinition { Height=new GridLength(preview ? 17 : 21) });
            Root.RowDefinitions.Add(new RowDefinition());
            Root.RowDefinitions.Add(listRow);
            listRow.Height=new GridLength(0);
            var nav=new DockPanel();
            title.Margin=new Thickness(5,0,0,0);
            Root.Children.Add(nav);
            if (!preview)
            {
                var native=View.Tool("\uE8A7","打开系统日历",SystemCalendar.Open);
                native.ToolTip="打开系统日历和通知中心（Win + N）";
                View.Docked(nav,native,Dock.Right);
                if (zone.FollowAgenda)
                {
                    refresh=View.Tool("\uE72C","刷新日程",Load);
                    View.Docked(nav,refresh,Dock.Right);
                }
                next=View.Tool("\uE76C","下个月",delegate { Select(Week ? selected.AddDays(7) : selected.AddMonths(1)); });
                back=View.Tool("\uE76B","上个月",delegate { Select(Week ? selected.AddDays(-7) : selected.AddMonths(-1)); });
                View.Docked(nav,next,Dock.Right);
                var reset=View.Button("今天",null,delegate { today=DateTime.Today; Select(today); },false,true);
                reset.MinHeight=0; reset.Margin=new Thickness(0); reset.Padding=new Thickness(5,0,5,0);
                View.Docked(nav,reset,Dock.Right); View.Docked(nav,back,Dock.Right);
                title.ToolTip="月历、列表及独立日历时间轴"; title.Cursor=Cursors.Hand;
                title.MouseLeftButtonUp+=delegate {
                    var menu=new ContextMenu();
                    foreach (string mode in new[]{"月","周","列表"})
                        View.Menu(menu,mode+"视图",delegate { zone.CalendarMode=mode; Size(); Draw(); if (desk!=null) desk.SaveLater(); },zone.CalendarMode==mode);
                    if (desk!=null) {
                        menu.Items.Add(new Separator());
                        foreach(string view in new[]{"日","周","工作周"})
                            View.Menu(menu,"独立时间轴 · "+view,()=>desk.OpenBoard(selected,view));
                    }
                    View.Popup(title,menu);
                };
                Root.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                    if (e.Key!=Key.Left && e.Key!=Key.Right) return;
                    Select(selected.AddDays(e.Key==Key.Left ? -1 : 1));
                    int index=(selected-month).Days+WidgetContent.FirstWeekday(month);
                    days.Children[Week || ListMode ? index%7 : index].Focus(); e.Handled=true;
                };
            }
            nav.Children.Add(title);
            var week=new UniformGrid { Rows=1,Columns=7 };
            for (int i=0;i<7;i++)
            {
                var t=View.Text("一二三四五六日"[i].ToString(),11,i>=5 ? View.Colors[z.Tint] : View.Muted,true);
                t.HorizontalAlignment=HorizontalAlignment.Center; week.Children.Add(t);
            }
            Grid.SetRow(week,1); Root.Children.Add(week);
            Grid.SetRow(days,2); Root.Children.Add(days);
            Grid.SetRow(agenda,3); Root.Children.Add(agenda);
            agenda.Margin=new Thickness(4,5,4,0);
            agenda.RowDefinitions.Add(new RowDefinition { Height=new GridLength(24) });
            agenda.RowDefinitions.Add(new RowDefinition());
            var head=new DockPanel();
            if (desk!=null && !preview)
                View.Docked(head,View.Tool("\uE710","当天添加待办或日程",delegate { desk.Plan(Root,null,selected); }),Dock.Right);
            state.Margin=new Thickness(6,0,0,0); View.Docked(head,state,Dock.Right);
            head.Children.Add(summary); agenda.Children.Add(head);
            scroll.Content=entries; Grid.SetRow(scroll,1); agenda.Children.Add(scroll);
            Root.SizeChanged+=delegate { Size(); };
            timer.Tick+=delegate { Tick(); };
            Root.Loaded+=delegate { if (Root.IsVisible) Start(); };
            Root.Unloaded+=delegate { Stop(); };
            Root.IsVisibleChanged+=delegate { if (!Root.IsVisible) Stop(); else if (Root.IsLoaded) Start(); };
            Select(today);
        }
        void Size()
        {
            double h=Root.ActualHeight;
            double extent=preview || h<300 ? 0 : Math.Min(158,Math.Max(55,h-315));
            if (!preview && (Week || ListMode)) extent=Math.Max(0,h-111);
            bool more=h-extent>=232;
            bool compact=h-extent<284;
            listRow.Height=new GridLength(extent);
            agenda.Visibility=extent>0 ? Visibility.Visible : Visibility.Collapsed;
            if (full!=more || small!=compact) { full=more; small=compact; Draw(); }
        }

        void Start()
        {
            timer.Start(); Tick();
        }
        void Stop()
        {
            timer.Stop();
            var job=active; active=null; busy=false;
            if (job!=null) job.Cancel();
            if (refresh!=null) refresh.IsEnabled=true;
        }
        void Tick()
        {
            var now=DateTime.Today;
            if (today!=now) { bool follow=selected==today; today=now; Select(follow ? today : selected); }
            if (preview || !zone.FollowAgenda || busy) return;
            if ((DateTime.Now-data.Updated).TotalMinutes>=data.RefreshMinutes) Load();
            else if (data.HideCompleted && selected==today) Detail();
        }
        async void Load()
        {
            if (busy || preview || !zone.FollowAgenda || !Root.IsVisible) return;
            using (var job=new CancellationTokenSource())
            {
                active=job; busy=true; refresh.IsEnabled=false; Detail();
                try
                {
                    bool usePublic=zone.PublicAgenda;
                    var updated=await Task.Run(()=>AgendaData.Read(job.Token,usePublic),job.Token);
                    if (active!=job) return;
                    data=updated;
                }
                catch (Exception) { if (active==job) data=new AgendaData { Failed=1 }; }
                finally
                {
                    if (active==job)
                    {
                        active=null; busy=false; refresh.IsEnabled=true;
                        data.Updated=DateTime.Now; Display(data,selected);
                    }
                }
            }
        }
        internal void Display(AgendaData updated,DateTime day)
        {
            data=updated;
            if (desk!=null && !preview) {
                desk.Calendars[zone.Key]=updated;
                foreach(var e in data.Events.Where(a=>a.Kind=="work" || a.Kind=="off"))
                    for(var d=e.Start.Date;d<=e.Start.Date.AddDays(31) && (d==e.Start.Date || d<e.End);d=d.AddDays(1))
                        PlanRules.Workdays[d]=e.Kind=="work";
            }
            month=DateTime.MinValue; Select(day);
        }
        void Select(DateTime day)
        {
            if (day.Year<1901 || day.Year>2100) return;
            selected=day.Date;
            var first=new DateTime(day.Year,day.Month,1);
            if (first==month) { Draw(); return; }
            month=first;
            title.Text=month.ToString("yyyy年M月",CultureInfo.InvariantCulture);
            if (!preview)
            {
                back.IsEnabled=month.Year>1901 || month.Month>1;
                next.IsEnabled=month.Year<2100 || month.Month<12;
            }
            dates.Clear();
            DateTime last=month.AddMonths(1);
            foreach (var item in data.Events.SelectMany(e=>e.ForMonth(month)))
            {
                DateTime end=item.End;
                for (DateTime d=item.Start.Date<month ? month : item.Start.Date;d<last && (d<end || d==item.Start.Date);d=d.AddDays(1))
                {
                    if (!dates.ContainsKey(d)) dates[d]=new List<AgendaEvent>();
                    dates[d].Add(item);
                }
            }
            Draw();
        }

        void Draw()
        {
            days.Children.Clear();
            int first=WidgetContent.FirstWeekday(month);
            bool narrow=Week || ListMode;
            days.Rows=narrow ? 1 : 6;
            if (narrow) first=first-7*((first+(selected-month).Days)/7);
            var tasks=Local().ToLookup(t=>t.When.Date);
            title.Text=month.ToString("yyyy年M月")+(narrow ? " · "+zone.CalendarMode : "")+(!preview ? " ▾" : "");
            if (!preview) { back.ToolTip=Week ? "上一周" : "上个月"; next.ToolTip=Week ? "下一周" : "下个月"; }
            for (int i=0;i<(narrow ? 7 : 42);i++)
            {
                DateTime day=month.AddDays(i-first);
                bool inside=day.Month==month.Month;
                bool chosen=day==selected,now=day==today;
                List<AgendaEvent> items;
                if (!dates.TryGetValue(day,out items)) items=new List<AgendaEvent>();
                string ink=inside ? View.Ink : View.Muted;
                string solar=ink,subtitle=View.Muted;
                bool milan=items.Any(e=>e.Kind=="milan");
                string china=items.Any(e=>e.Kind=="work") ? "#AB4805" : items.Any(e=>e.Kind=="off") ? "#BC2537" : null;
                if (inside) { solar=milan ? View.Blue : china ?? ink; subtitle=china ?? (milan ? View.Blue : View.Muted); }
                var dots=items.Select(e=>Dot(e.Color)).Where(c=>c!=null).Distinct().Take(5).ToList();
                if (tasks.Contains(day)) dots.Insert(0,"#0DA677");
                var stack=new StackPanel { VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center };
                var number=View.Text(day.Day.ToString(),full ? small ? 12 : 14 : 12,solar,chosen || now || milan || china!=null);
                if (full && small) { number.LineStackingStrategy=LineStackingStrategy.BlockLineHeight; number.LineHeight=13; }
                number.HorizontalAlignment=HorizontalAlignment.Center;
                stack.Children.Add(number);
                string lunarText=Lunar(day);
                if (full)
                {
                    var note=View.Text(lunarText,small ? 9 : 10,subtitle);
                    if (small) { note.LineStackingStrategy=LineStackingStrategy.BlockLineHeight; note.LineHeight=11; }
                    note.HorizontalAlignment=HorizontalAlignment.Center; stack.Children.Add(note);
                }
                if (full || dots.Count>0)
                {
                    var strip=View.Row(); strip.Height=small ? 4 : 7; strip.HorizontalAlignment=HorizontalAlignment.Center;
                    foreach (var color in dots) strip.Children.Add(Pip(color,small ? 3 : 4));
                    stack.Children.Add(strip);
                }
                var face=new Border { Child=stack,CornerRadius=new CornerRadius(10),Margin=new Thickness(1,0,1,0),
                    BorderBrush=chosen ? View.Brush(View.Colors[zone.Tint]) : Brushes.Transparent,
                    BorderThickness=new Thickness(chosen ? 1 : 0),
                    Background=now ? View.Brush(View.Colors[zone.Tint],.19) : Brushes.Transparent,
                    Opacity=inside ? 1 : .44 };
                if (preview) { days.Children.Add(face); continue; }
                var b=View.Button(day.ToString("M月d日")+" "+lunarText,null,delegate {
                    Select(day); if (listRow.Height.Value==0 && (zone.FollowAgenda || desk!=null)) PopupDay();
                },false,true);
                b.Content=face; b.Margin=new Thickness(0); b.Padding=new Thickness(0); b.MinHeight=0;
                b.IsEnabled=day.Year>=1901 && day.Year<=2100;
                b.SizeChanged+=delegate { face.Width=Math.Max(0,b.ActualWidth-2); face.Height=Math.Max(0,b.ActualHeight-(small ? 0 : 1)); };
                b.ToolTip=day.ToString("M月d日")+"  "+lunarText+(items.Count>0 ? "  ·  "+items.Count+" 项日程" : "");
                if (desk!=null && !zone.HideLocal)
                {
                    if (tasks.Contains(day)) b.ToolTip+=" · "+tasks[day].Count()+" 项本机事项";
                    b.AllowDrop=true;
                    b.DragOver+=delegate(object s,DragEventArgs e) {
                        e.Effects=e.Data.GetDataPresent(TaskView.Transfer,false) ? DragDropEffects.Move : DragDropEffects.None; e.Handled=true;
                    };
                    b.Drop+=delegate(object s,DragEventArgs e) {
                        var id=e.Data.GetData(TaskView.Transfer,false) as string;
                        var task=desk.Plans().FirstOrDefault(t=>t.Id==id);
                        if (task!=null) { Select(day); desk.MovePlan(task,day); }
                        e.Handled=true;
                    };
                }
                days.Children.Add(b);
            }
            Detail();
        }
        void PopupDay()
        {
            var menu=new ContextMenu();
            View.Menu(menu,summary.Text,null);
            if (desk!=null) {
                View.Menu(menu,"添加待办或日程…",delegate { desk.Plan(Root,null,selected); });
                foreach(var t in Local().Where(t=>t.When.Date==selected))
                    View.Menu(menu,t.Text+" · "+DeskController.Describe(t),delegate { desk.Plan(Root,t.Projection??t,null); });
            }
            var list=ForSelectedDay();
            if (list.Count>0)
                foreach (var item in list.OrderBy(e=>e.Start)) View.Menu(menu,Time(item)+"   "+item.Title,null);
            else if (!Local().Any(t=>t.When.Date==selected)) View.Menu(menu,state.Text+"  "+(busy ? "" : "暂无日程"),null);
            View.Popup(Root,menu);
        }
        static string Time(AgendaEvent item)
        {
            if (item.Anniversary) return "纪念日";
            if (item.AllDay) return "全天";
            return item.Start.ToString("HH:mm")+(item.Length>TimeSpan.Zero ? "–"+item.End.ToString("HH:mm") : "");
        }
        List<AgendaEvent> ForSelectedDay()
        {
            List<AgendaEvent> list;
            if (!dates.TryGetValue(selected,out list)) return new List<AgendaEvent>();
            if (!data.HideCompleted) return list;
            var now=DateTime.Now;
            return list.Where(e=>(e.Length==TimeSpan.Zero ? e.Start.Date.AddDays(1) : e.End)>now).ToList();
        }
        void Detail()
        {
            entries.Children.Clear(); scroll.ScrollToTop();
            summary.Text=selected.ToString("M月d日")+"  "+Lunar(selected);
            state.Text="";
            if (!preview && desk!=null)
            {
                foreach (var t in Local().Where(t=>ListMode ? t.When.Year==selected.Year && t.When.Month==selected.Month : t.When.Date==selected))
                {
                    var line=new DockPanel();
                    var check=View.Docked(line,new CheckBox { VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(2) });
                    check.IsEnabled=t.Projection==null;
                    check.Click+=delegate { desk.SetDone(Root,t,true); };
                    var edit=View.Button(t.Text,null,delegate { desk.Plan(Root,t.Projection??t,null); },false,true);
                    edit.MinHeight=25; edit.Padding=new Thickness(5,2,5,2); edit.Margin=new Thickness(0);
                    edit.Content=View.Text((t.Projection!=null ? "预览 · " : "")+DeskController.Describe(t)+"  "+t.Text,12,View.Ink,true);
                    edit.HorizontalContentAlignment=HorizontalAlignment.Left;
                    edit.ToolTip=t.Text+" · "+DeskController.Describe(t);
                    line.Children.Add(edit); entries.Children.Add(line);
                }
                if (!zone.FollowAgenda && entries.Children.Count>0) return;
            }
            if (!zone.FollowAgenda)
            {
                entries.Children.Add(View.Text("农历可直接使用，日程同步可选。",12,View.Muted));
                if (!preview)
                {
                    var links=new WrapPanel();
                    links.Children.Add(View.Button("日程接入教程","\uE8A5",delegate { DeskController.AgendaGuide(Window.GetWindow(Root)); },false,true));
                    links.Children.Add(View.Button("系统日历","\uE8A7",SystemCalendar.Open,false,true));
                    entries.Children.Add(links);
                }
                return;
            }
            var list=ForSelectedDay();
            state.Text=busy ? "正在刷新…" : data.Failed>0 ? data.Failed+" 个来源未更新" :
                !data.Available ? "未找到插件" : list.Count+" 项日程";
            if (list.Count==0)
            {
                entries.Children.Add(View.Text(busy ? "正在读取日历…" : !data.Available ? "未检测到已选插件，请查看「…」中的教程" :
                    data.Failed>0 ? "尚无可显示的日程，点刷新重试" : "当天暂无日程",12,View.Muted));
                return;
            }
            foreach (var item in list.OrderByDescending(e=>e.AllDay).ThenBy(e=>e.Start))
            {
                var row=new DockPanel { Margin=new Thickness(0,4,4,4) };
                View.Docked(row,Pip(Dot(item.Color)??View.Muted,7)).Margin=new Thickness(2,0,8,0);
                var time=View.Docked(row,View.Text(Time(item),11,View.Muted),Dock.Right);
                time.Margin=new Thickness(6,0,0,0);
                var name=View.Text(item.Title,13,View.Ink,true);
                row.Children.Add(name);
                row.ToolTip=String.Join("\n",new [] {item.Title,Time(item),item.Location,item.Description}.Where(t=>!String.IsNullOrEmpty(t)));
                entries.Children.Add(row);
            }
        }
    }
}

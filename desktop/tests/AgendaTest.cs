using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LingxiDesk
{
    internal static class AgendaTest
    {
        static void Check(bool success,string error)
        {
            if (!success) throw new InvalidOperationException("月历验证失败，"+error);
        }

        static IEnumerable<T> Find<T>(DependencyObject item) where T:DependencyObject
        {
            if (item is T) yield return (T)item;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(item);i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(item,i))) yield return child;
        }

        static List<AgendaEvent> Read(string body,string color,string category)
        {
            return AgendaEvent.Parse("BEGIN:VCALENDAR\nBEGIN:VEVENT\n"+body+"\nEND:VEVENT\nEND:VCALENDAR",color,category,CancellationToken.None);
        }

        // 仅测试三个固定的公开日历，不读取用户的订阅内容。
        internal static void Public()
        {
            Console.WriteLine("检测到已启用的本地农历插件 "+AgendaData.Installed());
            using (var http=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false,UseCookies=false })
                { Timeout=TimeSpan.FromSeconds(16),MaxResponseContentBufferSize=4194304 })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("LingxiDesk/0.7.2");
                foreach (string uri in new [] { AgendaData.ChinaOff,AgendaData.ChinaWork,AgendaData.Milan })
                {
                    string kind=AgendaData.Category(uri);
                    var events=Task.Run(()=>AgendaData.ReadSource(http,uri,"red",CancellationToken.None)).GetAwaiter().GetResult();
                    Check(events!=null && events.Any(e=>e.Kind==kind && !String.IsNullOrWhiteSpace(e.Title)),"公开日历 "+kind);
                    Console.WriteLine("已读取公开日历 "+kind+"，共 "+events.Count+" 项");
                }
            }
        }

        static AgendaData Samples()
        {
            var data=new AgendaData { Available=true };
            data.Events.AddRange(Read("DTSTART;VALUE=DATE:20270101\nDTEND;VALUE=DATE:20270104\nSUMMARY:元旦假期","red","off"));
            data.Events.AddRange(Read("DTSTART:20270131T090000\nDTEND:20270131T180000\nSUMMARY:补班","orange","work"));
            data.Events.AddRange(Read("DTSTART;VALUE=DATE:20270101\nSUMMARY;LANGUAGE=it:米兰新年","blue","milan"));
            data.Events.AddRange(Read("DTSTART:20270105T100000\nDTEND:20270105T103000\nSUMMARY:每周例会\nRRULE:FREQ=WEEKLY;BYDAY=TU;COUNT=4\nEXDATE:20270112T100000","green",""));
            AgendaData.Anniversary(data.Events,"旅行纪念日","01-01","pink");
            AgendaData.Anniversary(data.Events,"相册整理","2027-01-17","yellow");
            AgendaData.Anniversary(data.Events,"书展","2027-01-19","none");
            return data;
        }

        static void Picture(DeskController desk,Zone zone,string output)
        {
            var data=Samples();
            var row=View.Row();
            foreach (var theme in new [] {"mist","night"})
            {
                var z=zone.Copy(); z.Theme=theme; z.FollowAgenda=true;
                var w=new ZoneWindow(desk,z);
                var card=(Border)w.Content; w.Content=null; w.Dismiss();
                var dock=((Grid)card.Child).Children.OfType<DockPanel>().Single();
                dock.Children.RemoveAt(dock.Children.Count-1);
                var agenda=new AgendaCard(z,false);
                agenda.Display(data,new DateTime(2027,1,1));
                dock.Children.Add(agenda.Root);
                card.Width=366; card.Height=476; card.Margin=new Thickness(9);
                row.Children.Add(card);
            }
            var frame=new Border { Background=View.Brush("#E7EDF5"),Child=row };
            LayoutTest.Render(frame,768,494,Path.Combine(output,"农历与日程.png"));
            Check(Find<TextBlock>(frame).Count(t=>t.Text=="旅行纪念日")==2,"日程列表");
            Check(Find<Button>(frame).Count(b=>AutomationProperties.GetName(b)=="打开系统日历")==2,"系统入口");
            var first=(Border)row.Children[0];
            Find<Button>(first).First(b=>AutomationProperties.GetName(b).StartsWith("1月31日 ")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            first.UpdateLayout();
            Check(Find<TextBlock>(first).Any(t=>t.Text=="补班") && !Find<TextBlock>(first).Any(t=>t.Text=="旅行纪念日"),"切换日期");
            first.Width=318; first.Height=294; row.Children.RemoveAt(1);
            LayoutTest.Render(frame,336,312,Path.Combine(output,"原尺寸农历.png"));
            first.Width=272; first.Height=252;
            LayoutTest.Render(frame,290,270,Path.Combine(output,"紧凑月历.png"));
        }

        internal static void Run(string output,string path,string source,List<DeskItem> items)
        {
            Check(AgendaCard.Lunar(new DateTime(2024,2,10))=="正月" && AgendaCard.Lunar(new DateTime(2024,2,11))=="初二" &&
                AgendaCard.Lunar(new DateTime(2023,3,22))=="闰二月" && AgendaCard.Lunar(new DateTime(2024,2,24))=="十五","农历或闰月");
            var sample=Samples();
            var jan=new DateTime(2027,1,1);
            var events=sample.Events.SelectMany(e=>e.ForMonth(jan)).ToList();
            Check(events.Count(e=>e.Title=="每周例会")==3 && !events.Any(e=>e.Start.Day==12) &&
                  events.Single(e=>e.Kind=="off").Length.TotalDays==3 && AgendaCard.Dot("none")==null,"每周、排除日、跨日和颜色");
            var multi=Read("DTSTART:20261231T230000\nDTEND:20270101T050000\nSUMMARY:第一段\\,折行\r\n 第二段\nBEGIN:VALARM\nDESCRIPTION:不应展示\nEND:VALARM","blue","").Single();
            Check(multi.ForMonth(jan).Single().Title=="第一段,折行第二段" && multi.Description=="","折行、跨年或提醒泄漏");
            var leap=new List<AgendaEvent>();
            AgendaData.Anniversary(leap,"闰日","02-29","pink");
            AgendaData.Anniversary(leap,"错误日期","02-30","blue");
            Check(leap.Count==1 && leap[0].ForMonth(new DateTime(2028,2,1)).Single().Start.Day==29 &&
                !leap[0].ForMonth(new DateTime(2027,2,1)).Any(),"闰日纪念日");
            var folder=Path.Combine(path,"月历升级"); Directory.CreateDirectory(folder);
            var file=Path.Combine(folder,"layout.xml");
            const string old="<Layout><FormatVersion>7</FormatVersion><Widgets><Zone><Kind>calendar</Kind><Key>cal</Key><Title>月历</Title><Height>294</Height></Zone></Widgets></Layout>";
            File.WriteAllText(file,old);
            using (var desk=new DeskController(folder,source))
            {
                desk.Accept(items,true);
                var z=desk.Model.Widgets.Single();
                Check(!z.FollowAgenda && z.Height==294 && File.ReadAllText(file+".v060")==old,"旧版升级默认联网、尺寸或备份不符");
                Picture(desk,z,output);
                var copy=desk.Model.AddWidget("calendar"); copy.FollowAgenda=true;
                Check(!z.FollowAgenda && copy.Width==366 && copy.Height==476,"重复月历互相影响");
                var menu=new ContextMenu(); desk.WidgetSettings(menu,copy,null);
                var option=menu.Items.OfType<MenuItem>().Single(m=>m.Header as string=="跟随 Windhawk 日程");
                Check(option.IsChecked,"开关状态"); option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Check(!copy.FollowAgenda,"取消跟随失败");
                desk.Undo();
            }
            string warning;
            var model=new LayoutFile(folder).Load(out warning);
            string xml=File.ReadAllText(file);
            Check(warning=="" && model.FormatVersion==13 && model.Widgets.Last().FollowAgenda && !xml.Contains("旅行纪念日") && !xml.Contains("https://"),
                "重载或隐私保护");
            Console.WriteLine("通过：0.6.0 升级、农历闰月、重复与跨日、两地节假日、纪念日、多实例隔离与日程不落盘。");
        }
    }
}

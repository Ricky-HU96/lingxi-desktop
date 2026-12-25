using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace LingxiDesk
{
    internal static class PhaseThree
    {
        static void Assert(bool ok,string reason)
        {
            if (!ok) throw new InvalidOperationException("第三阶段测试失败，"+reason);
        }

        static readonly WeatherCity North = new WeatherCity { Name="北京",Region="中国 · 北京市",Latitude=39.9075, Longitude=116.39723 };
        static readonly WeatherCity South = new WeatherCity { Name="广州",Region="中国 · 广东",Latitude=23.13, Longitude=113.26 };

        static WeatherReport Sample(WeatherCity city)
        {
            bool north = city==North;
            var value = new WeatherReport { LocalTime="2026-12-23T10:45", IsDay=true,
                Temperature=north ? 2 : 21, Feels=north ? -1 : 24, Humidity=north ? 38 : 78,
                Wind=9, Code=north ? 0 : 2 };
            value.Days.Add(new WeatherDay { Date="2026-12-23",Code=value.Code,Low=north ? -6 : 17,High=north ? 5 : 24 });
            value.Days.Add(new WeatherDay { Date="2026-12-24",Code=north ? 2 : 61,Low=north ? -4 : 15,High=north ? 4 : 20 });
            value.Days.Add(new WeatherDay { Date="2026-12-25",Code=north ? 71 : 1,Low=north ? -8 : 16,High=north ? 0 : 22 });
            return value;
        }

        static void Choose(DeskController desk,Zone z,params string[] route)
        {
            ItemsControl menu = new ContextMenu();
            desk.WidgetSettings(menu,z,null);
            foreach (var label in route) menu = menu.Items.OfType<MenuItem>().Single(x=>label.Equals(x.Header));
            Assert(menu.IsEnabled,route.Last()+"不可用");
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        static void Legacy(string folder,string source,List<DeskItem> items)
        {
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder,"layout.xml");
            string before = "<Layout><Theme>night</Theme><Size>44</Size><Zones><Zone><Key>desk</Key><Title>我的项目</Title>"+
                "<Locked>true</Locked><Left>120</Left><Top>80</Top><Placed>true</Placed></Zone></Zones>"+
                "<Widgets><Zone><Key>note</Key><Kind>note</Kind><Title>旅行</Title><Text>第一行&#xD;&#xA;第二行</Text></Zone>"+
                "<Zone><Key>list</Key><Kind>todo</Kind><Title>工作</Title><Text>暂未提交</Text><Tasks>"+
                "<DeskTask><Text>保留已完成</Text><Done>true</Done></DeskTask></Tasks></Zone></Widgets></Layout>";
            File.WriteAllText(file,before);
            File.WriteAllText(file+".v010","首版备份");
            using (var c=new DeskController(folder,source))
            {
                c.Accept(items,true);
                var note=c.Model.Widgets[0];
                var todo=c.Model.Widgets[1];
                Assert(note.NoteSize==14 && note.Text=="第一行\r\n第二行" && c.Model.Theme=="night" &&
                    c.Model.Size==44 && c.Model.Find("desk").Left==120 && c.Model.Find("desk").Locked,"旧配置未保留");
                var clock=c.Model.AddWidget("clock");
                var other=c.Model.AddWidget("clock");
                Choose(c,clock,"使用 12 小时制");
                Choose(c,clock,"显示数字秒数");
                Choose(c,clock,"显示表盘秒针");
                Choose(c,note,"便签字号","18 像素");
                Choose(c,todo,"隐藏已完成");
                Assert(!other.Clock12 && !other.ClockSeconds && !other.NoSecondHand &&
                    clock.Clock12 && clock.ClockSeconds && clock.NoSecondHand,"两张时钟设置互相影响");
            }
            using (var c=new DeskController(folder,source))
            {
                c.Accept(items,true);
                var todo=c.Model.Widgets[1];
                Assert(c.Model.Widgets[0].NoteSize==18 && todo.HideDone && todo.Text=="暂未提交" &&
                    todo.Tasks.Single().Done && c.Model.Widgets[2].ClockSeconds && c.Model.Widgets[2].Clock12,"重启丢失设置或清单");
                Assert(File.ReadAllText(file+".v020")==before && File.ReadAllText(file+".v010")=="首版备份","旧版备份被覆盖");
            }
        }

        static void Drain()
        {
            Dispatcher.CurrentDispatcher.Invoke(new Action(delegate {}),DispatcherPriority.ApplicationIdle);
        }

        static void Requests(DeskController c)
        {
            var first=c.Model.Widgets[0];
            var second=c.Model.Widgets[1];
            int attempts=0;
            var waiting=new TaskCompletionSource<WeatherReport>();
            CancellationToken pending=CancellationToken.None;
            c.GetForecast=delegate(WeatherCity city,CancellationToken token) {
                attempts++; pending=token; return waiting.Task;
            };
            first.UpdatedUtc=DateTime.UtcNow.AddHours(-2).Ticks;
            c.Home.Switch(true);
            c.PollWeather();
            Assert(attempts==0,"浏览预览触发了自动请求");
            c.ShowWidgetsOnly();
            c.PollWeather();
            Assert(c.WeatherBusy(first) && !c.WeatherBusy(second) && attempts==1,"缓存和重复刷新");
            Choose(c,first,"自动更新","暂停自动更新");
            Assert(pending.IsCancellationRequested && !c.WeatherBusy(first),"暂停未取消请求");
            waiting.SetResult(Sample(South));
            Drain();
            Assert(first.Forecast.Temperature==2 && second.Forecast.Temperature==21,"迟到结果覆盖缓存");
            c.GetForecast=delegate { attempts++; throw new TimeoutException(); };
            Choose(c,first,"自动更新","每 15 分钟");
            c.PollWeather();
            Assert(c.WeatherError(first)!=null && first.Forecast.Temperature==2 && attempts==2,"网络超时后丢失缓存或频繁重试");
            c.GetForecast=delegate(WeatherCity city,CancellationToken token) { return Task.FromResult(Sample(city)); };
            Choose(c,first,"立即更新天气");
            Assert(c.WeatherError(first)==null && first.Forecast.Days.Count==3,"手动重试");
            var slow=new TaskCompletionSource<WeatherReport>();
            c.GetForecast=delegate(WeatherCity city,CancellationToken token) { pending=token; return slow.Task; };
            c.RefreshWeather(first);
            c.GetForecast=delegate(WeatherCity city,CancellationToken token) { return Task.FromResult(Sample(city)); };
            c.SetCity(first,South);
            Assert(pending.IsCancellationRequested && first.Forecast.Temperature==21,"换城市未刷新");
            slow.SetResult(Sample(North)); Drain();
            Assert(first.Forecast.Temperature==21,"旧城市结果覆盖新城市");
            c.Undo();
            first=c.Model.Widgets[0]; second=c.Model.Widgets[1];
            Assert(first.City.Name=="北京" && first.Forecast.Temperature==2 && first.RefreshMinutes==15,"换城市撤销错误");
            waiting=new TaskCompletionSource<WeatherReport>();
            c.GetForecast=delegate(WeatherCity city,CancellationToken token) { pending=token; return waiting.Task; };
            c.RefreshWeather(second);
            c.HideWidget(second);
            Assert(pending.IsCancellationRequested && !c.Windows.ContainsKey(second.Key) && c.Windows.ContainsKey(first.Key),"移除天气联动关闭其他卡片");
            waiting.SetResult(Sample(North)); Drain();
            c.RestoreWidget(second);
            Assert(second.Forecast.Temperature==21,"恢复天气卡片时缓存不匹配");
            Choose(c,first,"自动更新","暂停自动更新");
            waiting=new TaskCompletionSource<WeatherReport>();
            c.RefreshWeather(first);
            c.Restore();
            Assert(pending.IsCancellationRequested && !c.Home.IsVisible && !c.Active && c.Windows.Count==0,"隔离窗口未关闭或请求未取消");
            waiting.SetResult(Sample(South)); Drain();
            Assert(first.Forecast.Temperature==2,"关闭后写入了过期结果");
        }

        static void Capture(DeskController c,string output)
        {
            var todo=c.Model.AddWidget("todo");
            todo.Title="今天的安排";
            todo.Tasks.Add(new DeskTask { Text="整理项目文档",Done=true });
            todo.Tasks.Add(new DeskTask { Text="核对新版界面" });
            todo.Tasks.Add(new DeskTask { Text="预约周五会议室" });
            var note=c.Model.AddWidget("note");
            note.Title="灵感便签"; note.NoteSize=16;
            note.Text="周五的设计讨论会\r\n带上两版样稿，确认图标和配色。";
            var clock=c.Model.AddWidget("clock"); clock.ClockSeconds=true;
            c.Model.AddWidget("calendar");
            c.Home.Switch(true);
            var main = (FrameworkElement)c.Home.Content;
            c.Home.Content=null;
            var paper = new Border { Background=View.Brush(View.Paper),Child=main };
            LayoutTest.Render(paper,1024,1070,Path.Combine(output,"第三阶段组件中心.png"));
            LayoutTest.Render(paper,760,672,Path.Combine(output,"第三阶段窄屏.png"));
            paper.Child=null; c.Home.Content=main;
            var picker=new CityPicker(null);
            picker.Lookup=delegate { return Task.FromResult(new List<WeatherCity> { North,
                new WeatherCity { Name="北京",Region="中国 · 四川 · 成都市",Latitude=30.9699, Longitude=103.94 } }); };
            var search=(FrameworkElement)picker.Content;
            picker.Content=null;
            paper.Child=search; paper.Background=Brushes.White;
            ((DockPanel)((DockPanel)search).Children[2]).Children.OfType<TextBox>().Single().Text="北京";
            picker.Find("北京");
            LayoutTest.Render(paper,456,460,Path.Combine(output,"第三阶段城市选择.png"));
            paper.Child=null; picker.Close();
        }

        internal static void Run(string output,string path,string source,List<DeskItem> items)
        {
            Legacy(Path.Combine(path,"旧组件升级"),source,items);
            string folder=Path.Combine(path,"第三阶段");
            using (var c=new DeskController(folder,source))
            {
                c.Accept(items,true);
                c.GetForecast=delegate(WeatherCity city,CancellationToken token) { return Task.FromResult(Sample(city)); };
                c.SetCity(null,North); c.SetCity(null,South);
                Assert(c.Model.Widgets.Count==2 && c.Model.Widgets[0].Forecast.Temperature==2 &&
                       c.Model.Widgets[1].Forecast.Temperature==21,"手选城市未独立查询");
                Capture(c,output);
                Requests(c);
            }
            using (var c=new DeskController(folder,source))
            {
                c.GetForecast=delegate { throw new InvalidOperationException("预览中不应联网"); };
                c.Accept(items,true);
                var a=c.Model.Widgets[0]; var b=c.Model.Widgets[1];
                Assert(a.Paused && a.RefreshMinutes==15 && a.City.Name=="北京" && b.City.Name=="广州" &&
                       b.Forecast.Days.Count==3 && a.UpdatedUtc>0 && a.Forecast!=null,"重启后缓存或设置丢失");
                LayoutTest.Render(ZoneCard.Build(c,a,null),272,236,Path.Combine(output,"第三阶段最小卡片.png"));
            }
            Console.WriteLine("通过：0.2.0 布局升级、时钟和便签设置、多城天气、离线缓存、超时重试、暂停和移除、换城竞态、恢复与重启。");
        }
    }
}

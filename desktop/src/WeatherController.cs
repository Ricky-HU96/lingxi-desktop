using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        // 一个实例只允许一条在途请求。换城市或撤销时，不让旧请求写回新卡片。
        sealed class WeatherRequest
        {
            internal Zone Owner;
            internal WeatherCity City;
            internal CancellationTokenSource Source;
            internal DateTime RetryAfter;
            internal string Error;
            internal bool Automatic;
        }
        readonly Dictionary<string,WeatherRequest> requests = new Dictionary<string,WeatherRequest>();
        internal Func<WeatherCity,CancellationToken,Task<WeatherReport>> GetForecast = WeatherService.ForecastAsync;

        internal void WidgetSettings(ItemsControl menu, Zone z, Window owner)
        {
            if (z.Kind == "weather")
            {
                View.Menu(menu,"更换城市…",delegate { ChooseCity(z,owner); });
                View.Menu(menu,"立即更新天气",delegate { RefreshWeather(z); }).IsEnabled =
                    !z.Fold && z.City!=null && !WeatherBusy(z);
                var frequency = View.Menu(menu,"自动更新",null);
                foreach (int minutes in new [] { 15,30,60 })
                {
                    int value = minutes;
                    View.Menu(frequency,"每 " + value + " 分钟",delegate {
                        Change(delegate { z.RefreshMinutes = value; z.Paused = false; });
                    }, !z.Paused && z.RefreshMinutes == value);
                }
                View.Menu(frequency,"暂停自动更新",delegate { Change(delegate { z.Paused = true; }); },z.Paused);
            }
            else if (z.Kind == "calendar") CalendarSettings(menu,z,owner);
            else if (z.Kind == "clock")
            {
                View.Menu(menu,"使用 12 小时制",delegate { Change(delegate { z.Clock12 = !z.Clock12; }); },z.Clock12);
                View.Menu(menu,"显示数字秒数",delegate { Change(delegate { z.ClockSeconds = !z.ClockSeconds; }); },z.ClockSeconds);
                View.Menu(menu,"显示表盘秒针",delegate { Change(delegate { z.NoSecondHand = !z.NoSecondHand; }); },!z.NoSecondHand);
            }
            else if (z.Kind == "note")
            {
                var sizes = View.Menu(menu,"便签字号",null);
                foreach (int n in new [] { 12,14,16,18,20 })
                {
                    int value = n;
                    View.Menu(sizes,value + " 像素",delegate { Change(delegate { z.NoteSize = value; }); },value == z.NoteSize);
                }
            }
            else if (z.Kind == "todo")
                View.Menu(menu,"隐藏已完成",delegate { Change(delegate { z.HideDone = !z.HideDone; }); },z.HideDone);
        }

        internal void ChooseCity(Zone zone, Window owner)
        {
            var picker = new CityPicker(zone == null ? null : zone.City);
            if (owner != null && owner.IsVisible) picker.Owner = owner;
            if (picker.ShowDialog() == true && !disposed) SetCity(zone,picker.Selection);
        }

        internal void SetCity(Zone zone, WeatherCity city)
        {
            if (!WeatherService.Valid(city) || (zone != null && !Model.Widgets.Contains(zone))) return;
            bool add = zone == null;
            if (!add && !zone.Fold && zone.City!=null && zone.City.Latitude==city.Latitude &&
                zone.City.Longitude==city.Longitude && zone.City.Name==city.Name)
            {
                RefreshWeather(zone);
                return;
            }
            Change(delegate {
                if (add) zone = Model.AddWidget("weather");
                zone.City = city;
                zone.Forecast = null;
                zone.UpdatedUtc = 0;
                zone.Fold = false;
            });
            // 用户手选城市后立即取一次预报。预览页本身不启动轮询。
            if (add) Home.ScrollLast();
            if (!Active || zone.Paused) RefreshWeather(zone);
        }

        internal bool WeatherBusy(Zone z)
        {
            WeatherRequest r;
            return requests.TryGetValue(z.Key,out r) && r.Source!=null;
        }

        internal string WeatherError(Zone z)
        {
            WeatherRequest r;
            return requests.TryGetValue(z.Key,out r) ? r.Error : null;
        }

        void PruneWeather(bool all=false)
        {
            foreach (var r in requests.Values.ToList())
            {
                var z = r.Owner;
                if (!all && !z.Fold && !z.Archived && z.City == r.City && Model.Widgets.Contains(z) &&
                    !(z.Paused && r.Source != null && r.Automatic)) continue;
                requests.Remove(z.Key);
                if (r.Source != null) r.Source.Cancel();
            }
        }

        internal void PollWeather()
        {
            if (!Active || disposed) return;
            foreach (var z in Model.Widgets)
            {
                if (z.Kind!="weather" || z.Archived || z.Fold || z.StackHidden || z.Paused || z.City==null) continue;
                long elapsed = DateTime.UtcNow.Ticks - z.UpdatedUtc;
                if (z.Forecast!=null && elapsed>=0 && elapsed < TimeSpan.FromMinutes(z.RefreshMinutes).Ticks) continue;
                WeatherRequest r;
                if (requests.TryGetValue(z.Key,out r) && (r.Source!=null || r.RetryAfter>DateTime.UtcNow)) continue;
                RefreshWeather(z,true);
            }
        }

        void RenderWeather(Zone z)
        {
            ZoneWindow panel;
            if (Windows.TryGetValue(z.Key,out panel)) panel.Bind(z);
            if (Home.WidgetsPage) Home.Refresh();
        }

        // 同坐标的并发请求复用网络任务。最后一个订阅者退出时才取消传输。
        sealed class ForecastJob
        {
            internal readonly CancellationTokenSource Stop=new CancellationTokenSource();
            internal Task<WeatherReport> Fetch;
            internal int Clients,Waiters;
        }
        readonly Dictionary<Tuple<double,double>,ForecastJob> forecasts=new Dictionary<Tuple<double,double>,ForecastJob>();
        async Task<WeatherReport> Forecast(WeatherCity city,CancellationToken cancel)
        {
            var key=Tuple.Create(city.Latitude,city.Longitude);
            ForecastJob job;
            if (!forecasts.TryGetValue(key,out job) || job.Stop.IsCancellationRequested)
            {
                job=new ForecastJob();
                try { job.Fetch=GetForecast(city,job.Stop.Token); }
                catch { job.Stop.Dispose(); throw; }
                forecasts[key]=job;
            }
            Interlocked.Increment(ref job.Clients);
            job.Waiters++;
            try
            {
                using (cancel.Register(delegate {
                    if (Interlocked.Decrement(ref job.Clients)==0 && !job.Fetch.IsCompleted) job.Stop.Cancel();
                })) return await job.Fetch;
            }
            finally
            {
                ForecastJob active;
                if (forecasts.TryGetValue(key,out active) && active==job) forecasts.Remove(key);
                if (--job.Waiters==0) job.Stop.Dispose();
            }
        }

        internal async void RefreshWeather(Zone z, bool automatic=false)
        {
            if (disposed || z.Archived || z.Fold || z.Kind!="weather" || z.City==null ||
                !Model.Widgets.Contains(z) || WeatherBusy(z)) return;
            using (var source = new CancellationTokenSource())
            {
                var request = new WeatherRequest { Owner=z, City=z.City, Source=source, Automatic=automatic };
                requests[z.Key] = request;
                RenderWeather(z);
                WeatherReport report = null;
                try
                {
                    report = await Forecast(z.City,source.Token);
                    if (!WeatherService.Valid(report)) request.Error = "预报数据不完整";
                }
                catch (OperationCanceledException) { request.Error = "更新已取消"; }
                catch (TimeoutException) { request.Error = "更新超时"; }
                catch (System.IO.InvalidDataException) { request.Error = "预报数据不完整"; }
                catch (Exception) { request.Error = "暂时无法联网"; }

                WeatherRequest current;
                if (source.IsCancellationRequested || disposed || !requests.TryGetValue(z.Key,out current) ||
                    current!=request || z.City!=request.City) return;
                request.Source = null;
                if (request.Error == null)
                {
                    z.Forecast = report;
                    z.UpdatedUtc = DateTime.UtcNow.Ticks;
                    Save();
                }
                else request.RetryAfter = DateTime.UtcNow.AddMinutes(5);
                RenderWeather(z);
            }
        }
    }
}

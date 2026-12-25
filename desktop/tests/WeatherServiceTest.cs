using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace LingxiDesk
{
    internal static class WeatherServiceTest
    {
        const string Forecast = @"{
            ""current"":{""time"":""2024-02-28T23:30"",""is_day"":0,""weather_code"":0,
            ""temperature_2m"":0,""apparent_temperature"":-3.5,""relative_humidity_2m"":87,""wind_speed_10m"":12.3},
            ""daily"":{""time"":[""2024-02-28"",""2024-02-29"",""2024-03-01""],
            ""weather_code"":[3,71,95],""temperature_2m_min"":[-5.7,-6,0],""temperature_2m_max"":[2.3,3,4]}}";

        static void Check(bool ok,string message)
        {
            if (!ok) throw new InvalidOperationException("天气请求测试失败，" + message);
        }

        static void Reject(string json)
        {
            try { WeatherService.ParseForecast(json); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("接受了不完整的天气数据。");
        }

        internal static void Run()
        {
            var cities = WeatherService.ParseCities(@"{""results"":[
                {""name"":""北京"",""country"":""中国"",""admin1"":""北京市"",""admin2"":""北京市"",""latitude"":39.9075,""longitude"":116.39723},
                {""name"":""北京"",""country"":""中国"",""admin1"":""四川"",""admin2"":""成都市"",""latitude"":30.9699,""longitude"":103.94},
                {""name"":""错误"",""latitude"":91,""longitude"":120},
                {""name"":""缺失"",""longitude"":120}]}");
            Check(cities.Count == 2 && cities[0].Region == "中国 · 北京市" && cities[1].Region.Contains("四川"),
                "同名城市或缺失坐标处理有误");
            Check(WeatherService.ParseCities(@"{""generationtime_ms"":0.2}").Count == 0,"无匹配地名");
            Check(!WeatherService.Valid(new WeatherCity { Name = "城市", Latitude = Double.NaN }),"无效纬度");
            var report = WeatherService.ParseForecast(Forecast);
            Check(report.LocalTime == "2024-02-28T23:30" && report.Days.Count == 3 &&
                report.Days[2].Date == "2024-03-01" && report.Temperature == 0 && !report.IsDay &&
                report.Humidity == 87 && report.Feels == -3.5 && report.Wind == 12.3,"跨月日期和零值");
            Reject(Forecast.Replace("2024-02-29","2024-02-28"));
            Reject(Forecast.Replace("-3.5","null"));
            Reject(Forecast.Replace("87","101"));
            Reject(Forecast.Replace("3,71,95","3,71"));
            Reject(Forecast.Replace("2.3,3,4","2.3,3,-1"));
            Reject(Forecast.Replace("3,71,95","3,71,999"));
            Reject(Forecast.Replace("3,71,95","3,71,0.5"));
            Reject("{}"); Reject("<html>"); Reject(new string('x',65537));
            report.Days[2].High = Double.NaN;
            Check(!WeatherService.Valid(report),"无效缓存");
            var cancelled = new CancellationToken(true);
            Check(WeatherService.SearchAsync("北京市",cancelled).IsCanceled &&
                WeatherService.ForecastAsync(cities[0],cancelled).IsCanceled,"取消后仍然发出请求");
            Console.WriteLine("通过：天气解析、城市消歧、异常数据拒绝、闰日和跨月、取消。");
        }

        // 仅在明确指定联网验证时调用，固定使用公开的测试城市。
        internal static void Live()
        {
            var original = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                var cities = WeatherService.SearchAsync("北京市",CancellationToken.None).GetAwaiter().GetResult();
                var beijing = cities.FirstOrDefault(c=>c.Name.Contains("北京") && Math.Abs(c.Latitude-39.9)<0.5 &&
                    Math.Abs(c.Longitude-116.4)<0.5);
                Check(beijing != null,"未找到测试城市北京");
                var report = WeatherService.ForecastAsync(beijing,CancellationToken.None).GetAwaiter().GetResult();
                Check(WeatherService.Valid(report),"三日预报响应不完整");
                Console.WriteLine("联网验证通过，查询到 {0} 项，{1} 天气实况和 {2} 日预报均有效。",
                    cities.Count,beijing.Name,report.Days.Count);
            }
            finally { Thread.CurrentThread.CurrentCulture = original; }
        }
    }
}

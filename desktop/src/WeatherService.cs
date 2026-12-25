using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml;
using Fields = System.Collections.Generic.Dictionary<string,object>;

namespace LingxiDesk
{
    public sealed class WeatherCity
    {
        public string Name, Region;
        public double Latitude, Longitude;
    }

    public sealed class WeatherDay
    {
        public string Date;
        public int Code;
        public double Low, High;
    }

    public sealed class WeatherReport
    {
        public string LocalTime;
        public double Temperature, Feels, Wind;
        public int Code, Humidity;
        public bool IsDay;
        public List<WeatherDay> Days = new List<WeatherDay>();
    }

    internal static class WeatherService
    {
        const int Limit = 64 * 1024;
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        // 不跟随重定向，不存储网站会话。各张卡片独立控制取消，共用连接池。
        static readonly HttpClient Client = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false
        }) { MaxResponseContentBufferSize = Limit, Timeout = TimeSpan.FromSeconds(15) };

        internal static async Task<List<WeatherCity>> SearchAsync(string query, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            query = (query ?? "").Trim();
            if (query.Length < 2 || !SafeText(query,64))
                throw new ArgumentException("请填写 2 到 64 个字符的城市名。");
            // 地名库将「北京」和行政区「北京市」分开记录，优先查找城市。
            if (query.Length > 2 && query.EndsWith("市",StringComparison.Ordinal))
                query = query.Substring(0,query.Length - 1);
            string url = "https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString(query)
                + "&count=10&language=zh&format=json";
            return ParseCities(await ReadAsync(url,token).ConfigureAwait(false));
        }

        internal static async Task<WeatherReport> ForecastAsync(WeatherCity city, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Valid(city)) throw new ArgumentException("请重新选择城市。");
            // 只发送所选城市的公共坐标。日期和预报时间由服务按城市时区返回。
            string url = String.Format(Invariant,
                "https://api.open-meteo.com/v1/forecast?latitude={0:0.#####}&longitude={1:0.#####}",
                city.Latitude,city.Longitude)
                + "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day,wind_speed_10m"
                + "&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=3";
            return ParseForecast(await ReadAsync(url,token).ConfigureAwait(false));
        }

        static async Task<string> ReadAsync(string url, CancellationToken token)
        {
            try
            {
                using (var response = await Client.GetAsync(url,token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    return json;
                }
            }
            catch (OperationCanceledException)
            {
                token.ThrowIfCancellationRequested();
                throw new TimeoutException("天气服务响应超时。");
            }
        }

        static bool SafeText(string text, int length)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > length || text.Any(Char.IsControl)) return false;
            try { XmlConvert.VerifyXmlChars(text); return true; }
            catch (XmlException) { return false; }
        }

        internal static bool Valid(WeatherCity city)
        {
            return city != null && SafeText(city.Name,120) &&
                (String.IsNullOrEmpty(city.Region) || SafeText(city.Region,256)) &&
                city.Latitude >= -90 && city.Latitude <= 90 && city.Longitude >= -180 && city.Longitude <= 180;
        }

        static bool ValidCode(int code)
        {
            switch (code)
            {
                case 0: case 1: case 2: case 3: case 45: case 48:
                case 51: case 53: case 55: case 56: case 57: case 61: case 63: case 65: case 66: case 67:
                case 71: case 73: case 75: case 77: case 80: case 81: case 82: case 85: case 86:
                case 95: case 96: case 99: return true;
                default: return false;
            }
        }

        internal static bool Valid(WeatherReport report)
        {
            DateTime local;
            if (report == null || report.Days == null || report.Days.Count != 3 ||
                !DateTime.TryParseExact(report.LocalTime,"yyyy-MM-dd'T'HH:mm",Invariant,DateTimeStyles.None,out local)
                || local.Year < 1900 || local.Year >= 9999 || !ValidCode(report.Code) ||
                report.Humidity < 0 || report.Humidity > 100 || !(report.Wind >= 0 && report.Wind <= 600) ||
                !(Math.Abs(report.Temperature) <= 120 && Math.Abs(report.Feels) <= 180)) return false;
            for (int i=0; i<3; i++)
            {
                var day = report.Days[i];
                if (day == null || !ValidCode(day.Code) || day.Date != local.AddDays(i).ToString("yyyy-MM-dd",Invariant)
                    || !(day.Low >= -120 && day.High <= 120 && day.Low <= day.High)) return false;
            }
            return true;
        }

        static InvalidDataException Invalid()
        {
            return new InvalidDataException("天气服务返回的数据不完整。");
        }

        static Fields Decode(string json)
        {
            if (String.IsNullOrWhiteSpace(json) || json.Length > Limit) throw Invalid();
            try
            {
                var reader = new JavaScriptSerializer { MaxJsonLength = Limit, RecursionLimit = 10 };
                var data = reader.DeserializeObject(json) as Fields;
                if (data == null || data.ContainsKey("error")) throw Invalid();
                return data;
            }
            catch (ArgumentException) { throw Invalid(); }
            catch (InvalidOperationException) { throw Invalid(); }
        }

        static object Field(Fields obj, string key)
        {
            object raw;
            return obj != null && obj.TryGetValue(key,out raw) ? raw : null;
        }

        // 严格区分零值与缺失数据，避免空温度被显示成 0 度。
        static double Number(object raw)
        {
            if (!(raw is int || raw is long || raw is double || raw is decimal)) throw Invalid();
            return Convert.ToDouble(raw,Invariant);
        }

        static int Integer(object raw)
        {
            double value = Number(raw);
            if (!(value >= 0 && value <= 100 && value == Math.Truncate(value))) throw Invalid();
            return (int)value;
        }

        static object[] Days(Fields daily, string key)
        {
            object[] entries = Field(daily,key) as object[];
            if (entries == null || entries.Length != 3) throw Invalid();
            return entries;
        }

        internal static List<WeatherCity> ParseCities(string json)
        {
            var data = Decode(json);
            var cities = new List<WeatherCity>();
            if (!data.ContainsKey("results")) return cities;
            var rows = data["results"] as object[];
            if (rows == null || rows.Length > 10) throw Invalid();
            foreach (var row in rows.OfType<Fields>())
            {
                try
                {
                    var parts = new [] { "country","admin1","admin2" }.Select(k=>Field(row,k) as string)
                        .Where(s=>!String.IsNullOrWhiteSpace(s)).Distinct();
                    var city = new WeatherCity { Name = Field(row,"name") as string, Region = String.Join(" · ",parts),
                        Latitude = Number(Field(row,"latitude")), Longitude = Number(Field(row,"longitude")) };
                    if (Valid(city)) cities.Add(city);
                }
                catch (InvalidDataException) { /* 跳过坐标缺失的条目，保留其余同名城市。 */ }
            }
            if (cities.Count == 0 && rows.Length > 0) throw Invalid();
            return cities;
        }

        internal static WeatherReport ParseForecast(string json)
        {
            var data = Decode(json);
            var now = Field(data,"current") as Fields;
            var daily = Field(data,"daily") as Fields;
            int dayFlag = Integer(Field(now,"is_day"));
            if (dayFlag > 1) throw Invalid();
            var report = new WeatherReport {
                LocalTime = Field(now,"time") as string, IsDay = dayFlag == 1,
                Temperature = Number(Field(now,"temperature_2m")), Feels = Number(Field(now,"apparent_temperature")),
                Wind = Number(Field(now,"wind_speed_10m")), Humidity = Integer(Field(now,"relative_humidity_2m")),
                Code = Integer(Field(now,"weather_code"))
            };
            var dates = Days(daily,"time");
            var codes = Days(daily,"weather_code");
            var lows = Days(daily,"temperature_2m_min");
            var highs = Days(daily,"temperature_2m_max");
            for (int i=0; i<3; i++)
                report.Days.Add(new WeatherDay { Date = dates[i] as string, Code = Integer(codes[i]),
                    Low = Number(lows[i]), High = Number(highs[i]) });
            if (!Valid(report)) throw Invalid();
            return report;
        }
    }
}

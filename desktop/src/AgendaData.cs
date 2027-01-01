using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace LingxiDesk
{
    // 订阅与日程只属于当前月历实例的内存，不进入布局、撤销历史或日志。
    internal sealed class AgendaData
    {
        internal const string ChinaOff="https://raw.githubusercontent.com/lanceliao/china-holiday-calender/master/holidayCal-HO.ics";
        internal const string ChinaWork="https://raw.githubusercontent.com/lanceliao/china-holiday-calender/master/holidayCal-CO.ics";
        internal const string Milan="https://www.officeholidays.com/ics/italy/milan";
        const string Key=@"SOFTWARE\Windhawk\Engine\Mods\local@agenda-in-calendar-view-native-lunar";
        const string PublicKey=@"SOFTWARE\Windhawk\Engine\Mods\agenda-in-calendar-view";
        const int Limit=4*1024*1024;
        internal readonly List<AgendaEvent> Events=new List<AgendaEvent>();
        internal bool Available;
        internal int Failed;
        internal int RefreshMinutes=60;
        internal bool HideCompleted;
        internal DateTime Updated;
        internal static bool Installed(bool usePublic=false)
        {
            try
            {
                using (var mod=Registry.LocalMachine.OpenSubKey(usePublic ? PublicKey : Key))
                using (var options=mod==null ? null : mod.OpenSubKey("Settings"))
                    return options!=null && Convert.ToInt32(mod.GetValue("Disabled",0))==0;
            }
            catch (Exception) { return false; }
        }
        internal static string Category(string source)
        {
            if (String.Equals(source,ChinaOff,StringComparison.OrdinalIgnoreCase)) return "off";
            if (String.Equals(source,ChinaWork,StringComparison.OrdinalIgnoreCase)) return "work";
            if (String.Equals(source,Milan,StringComparison.OrdinalIgnoreCase)) return "milan";
            return "";
        }

        internal static void Anniversary(List<AgendaEvent> list,string name,string date,string color)
        {
            if (String.IsNullOrWhiteSpace(name) || String.IsNullOrWhiteSpace(date)) return;
            DateTime stamp;
            bool yearly=date.Trim().Length==5;
            if (!DateTime.TryParseExact((yearly ? "2000-" : "")+date.Trim(),"yyyy-MM-dd",
                CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp)) return;
            list.Add(new AgendaEvent { Title=name.Trim(), Start=stamp,Length=TimeSpan.FromDays(1),
                Frequency=yearly ? "YEARLY" : "",AllDay=true,Color=color,Anniversary=true });
        }

        internal List<KeyValuePair<string,string>> Sources(Func<string,string> get,bool usePublic)
        {
            var sources=new List<KeyValuePair<string,string>>();
            for (int i=0;!usePublic && i<256;i++)
            {
                string key="customAnniversaries["+i+"].";
                Anniversary(Events,get(key+"name"),get(key+"date"),get(key+"colour"));
            }
            for (int i=0;i<32;i++)
            {
                string key="icsPath["+i+"]";
                string path=get(key+".path");
                if (path.Length==0) path=get(key);
                if (path.Length>0) sources.Add(new KeyValuePair<string,string>(path,get(key+".colour")));
            }
            if (sources.Count==0 && get("icsPath").Length>0)
                sources.Add(new KeyValuePair<string,string>(get("icsPath"),"default"));
            return sources;
        }

        internal static async Task<AgendaData> Read(CancellationToken token,bool usePublic)
        {
            var result=new AgendaData();
            List<KeyValuePair<string,string>> sources;
            using (var mod=Registry.LocalMachine.OpenSubKey(usePublic ? PublicKey : Key))
            using (var options=mod==null ? null : mod.OpenSubKey("Settings"))
            {
                if (options==null || Convert.ToInt32(mod.GetValue("Disabled",0))!=0) return result;
                result.Available=true;
                result.RefreshMinutes=Math.Max(1,Convert.ToInt32(options.GetValue("minFetchInterval",60)));
                result.HideCompleted=Convert.ToInt32(options.GetValue("hideCompletedEvents",0))!=0;
                Func<string,string> get=key=>(options.GetValue(key,"",RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "").Trim();
                sources=result.Sources(get,usePublic);
            }
            using (var http=new HttpClient(new HttpClientHandler { AllowAutoRedirect=false,UseCookies=false,
                UseDefaultCredentials=false, AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate })
                { Timeout=TimeSpan.FromSeconds(16),MaxResponseContentBufferSize=Limit })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("LingxiDesk/0.7.2");
                for (int i=0;i<sources.Count;i+=5)
                {
                    token.ThrowIfCancellationRequested();
                    var batch=sources.Skip(i).Take(5).Select(s=>ReadSource(http,s.Key,s.Value,token));
                    foreach (var parsed in await Task.WhenAll(batch))
                        if (parsed==null) result.Failed++;
                        else result.Events.AddRange(parsed);
                }
            }
            result.Updated=DateTime.Now;
            return result;
        }

        internal static async Task<List<AgendaEvent>> ReadSource(HttpClient http,string path,string color,CancellationToken token)
        {
            try
            {
                byte[] bytes;
                Uri uri;
                if (Uri.TryCreate(path,UriKind.Absolute,out uri) && uri.Scheme=="https" && uri.UserInfo.Length==0)
                {
                    using (var response=await http.GetAsync(uri,token))
                    {
                        if (!response.IsSuccessStatusCode) return null;
                        bytes=await response.Content.ReadAsByteArrayAsync();
                    }
                }
                else
                {
                    if (path.Length<4 || path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0 ||
                        !path.EndsWith(".ics",StringComparison.OrdinalIgnoreCase) || new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed)
                        return null;
                    var info=new FileInfo(path);
                    for (var dir=info.Directory;dir!=null;dir=dir.Parent)
                        if ((dir.Attributes&FileAttributes.ReparsePoint)!=0) return null;
                    if (!info.Exists || info.Length>Limit || (info.Attributes&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0) return null;
                    bytes=File.ReadAllBytes(path);
                }
                token.ThrowIfCancellationRequested();
                if (bytes.Length>Limit) return null;
                using (var reader=new StreamReader(new MemoryStream(bytes),Encoding.UTF8,true))
                    return AgendaEvent.Parse(reader.ReadToEnd(),color,Category(path),token);
            }
            catch (Exception) { token.ThrowIfCancellationRequested(); return null; }
        }
    }

    internal sealed class AgendaEvent
    {
        internal string Title="",Location="",Description="",Color,Kind,Frequency="";
        internal DateTime Start;
        internal TimeSpan Length;
        internal DateTime End { get { return Length>DateTime.MaxValue-Start ? DateTime.MaxValue : Start+Length; } }
        internal bool AllDay,Anniversary;
        TimeZoneInfo zone;
        DateTime until=DateTime.MaxValue;
        int interval=1,limit;
        string uid="";
        readonly List<string> weekdays=new List<string>();
        readonly HashSet<DateTime> except=new HashSet<DateTime>();
        static readonly string[] DayNames={"SU","MO","TU","WE","TH","FR","SA"};
        static readonly string[] Formats={"yyyyMMdd","yyyyMMdd'T'HHmmss","yyyyMMdd'T'HHmm"};
        static string Text(string s)
        {
            var sb=new StringBuilder();
            for (int i=0;i<s.Length && sb.Length<2048;i++)
            {
                char c=s[i];
                if (c=='\\' && i+1<s.Length) { c=s[++i]; if (c=='n' || c=='N') c='\n'; }
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }
        static bool Stamp(string raw,out DateTime date)
        {
            return DateTime.TryParseExact(raw.Trim().TrimEnd('Z'),Formats,CultureInfo.InvariantCulture,DateTimeStyles.None,out date);
        }
        static TimeZoneInfo ZoneOf(string key,string raw)
        {
            if (raw.EndsWith("Z")) return TimeZoneInfo.Utc;
            var part=key.Split(';').FirstOrDefault(p=>p.StartsWith("TZID=",StringComparison.OrdinalIgnoreCase));
            if (part==null) return null;
            string id=part.Substring(5).Trim('"');
            switch (id)
            {
                case "Europe/Rome": case "Europe/Berlin": id="W. Europe Standard Time"; break;
                case "Europe/Paris": case "Europe/Madrid": id="Romance Standard Time"; break;
                case "Europe/London": id="GMT Standard Time"; break;
                case "Asia/Shanghai": case "Asia/Hong_Kong": id="China Standard Time"; break;
                case "Asia/Tokyo": id="Tokyo Standard Time"; break;
                case "America/New_York": id="Eastern Standard Time"; break;
                case "America/Los_Angeles": id="Pacific Standard Time"; break;
            }
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { return null; }
            catch (InvalidTimeZoneException) { return null; }
        }
        DateTime Local(DateTime date)
        {
            if (zone==null || AllDay || zone.IsInvalidTime(date)) return date;
            return TimeZoneInfo.ConvertTime(date,zone,TimeZoneInfo.Local);
        }
        void Rule(string raw)
        {
            foreach (var cell in raw.ToUpperInvariant().Split(';'))
            {
                var kv=cell.Split('=');
                if (kv.Length!=2) continue;
                int n; DateTime t;
                switch (kv[0])
                {
                    case "FREQ": Frequency=kv[1]; break;
                    case "INTERVAL": if (Int32.TryParse(kv[1],out n) && n>0) interval=n; break;
                    case "COUNT": if (Int32.TryParse(kv[1],out n) && n>0) limit=n; break;
                    case "UNTIL": if (Stamp(kv[1],out t)) until=kv[1].Length==8 ? t.AddDays(1).AddTicks(-1) : t; break;
                    case "BYDAY": weekdays.AddRange(kv[1].Split(',')); break;
                }
            }
        }

        // 仅解析日程，跳过提醒、附件和嵌套内容。展开折行后再拆键值，保留标题里的冒号。
        internal static List<AgendaEvent> Parse(string raw,string color,string kind,CancellationToken token)
        {
            var result=new List<AgendaEvent>();
            var replacements=new Dictionary<string,HashSet<DateTime>>();
            AgendaEvent e=null;
            bool cancelled=false,calendar=false;
            DateTime end=DateTime.MinValue,original=DateTime.MinValue;
            int depth=0;
            raw=raw.Replace("\r\n","\n").Replace("\n ","").Replace("\n\t","");
            using (var reader=new StringReader(raw))
            {
                string line;
                while ((line=reader.ReadLine())!=null)
                {
                    token.ThrowIfCancellationRequested();
                    if (line=="BEGIN:VCALENDAR") calendar=true;
                    if (line=="BEGIN:VEVENT")
                    {
                        e=new AgendaEvent { Color=color,Kind=kind }; cancelled=false; depth=0;
                        end=original=DateTime.MinValue; continue;
                    }
                    if (e==null) continue;
                    if (line=="END:VEVENT")
                    {
                        if (original!=DateTime.MinValue && e.uid.Length>0)
                        {
                            if (!replacements.ContainsKey(e.uid)) replacements[e.uid]=new HashSet<DateTime>();
                            replacements[e.uid].Add(original.Date);
                        }
                        if (!cancelled && e.Start!=DateTime.MinValue)
                        {
                            e.Length=end>e.Start ? end-e.Start : e.AllDay ? TimeSpan.FromDays(1) : TimeSpan.Zero;
                            if (e.Title.Length==0) e.Title="未命名日程";
                            result.Add(e);
                        }
                        e=null; continue;
                    }
                    if (line.StartsWith("BEGIN:")) { depth++; continue; }
                    if (line.StartsWith("END:")) { depth--; continue; }
                    int colon=line.IndexOf(':');
                    if (depth!=0 || colon<1) continue;
                    string key=line.Substring(0,colon),v=line.Substring(colon+1);
                    switch (key.Split(';')[0].ToUpperInvariant())
                    {
                        case "UID": e.uid=v; break;
                        case "SUMMARY": e.Title=Text(v); break;
                        case "DESCRIPTION": e.Description=Text(v); break;
                        case "LOCATION": e.Location=Text(v); break;
                        case "STATUS": cancelled=v=="CANCELLED"; break;
                        case "DTSTART":
                            if (Stamp(v,out e.Start)) { e.AllDay=v.Length==8; e.zone=ZoneOf(key,v); }
                            break;
                        case "DTEND": Stamp(v,out end); break;
                        case "RECURRENCE-ID": Stamp(v,out original); break;
                        case "EXDATE":
                            foreach (string value in v.Split(',')) { DateTime t; if (Stamp(value,out t)) e.except.Add(t.Date); }
                            break;
                        case "RRULE": e.Rule(v); break;
                    }
                }
            }
            if (!calendar) throw new InvalidDataException();
            foreach (var item in result)
                if (item.Frequency!="" && replacements.ContainsKey(item.uid)) item.except.UnionWith(replacements[item.uid]);
            return result;
        }

        bool Occurs(DateTime d)
        {
            if (d<Start.Date || d>until || except.Contains(d)) return false;
            int days=(d-Start.Date).Days;
            if (days==0) return true;
            if (Frequency=="DAILY") return days%interval==0 && (limit==0 || days/interval<limit);
            if (Frequency=="WEEKLY")
            {
                int offset=((int)Start.DayOfWeek+6)%7;
                int weeks=(days+offset)/7;
                if (weeks%interval!=0) return false;
                if (weekdays.Count==0) return days%7==0 && (limit==0 || weeks/interval<limit);
                if (!weekdays.Contains(DayNames[(int)d.DayOfWeek])) return false;
                int index=((int)d.DayOfWeek+6)%7;
                int count=weeks/interval*weekdays.Count;
                for (int k=0;k<7;k++)
                    if (weekdays.Contains(DayNames[(k+1)%7])) count+=(k<=index ? 1 : 0)-(k<offset ? 1 : 0);
                return limit==0 || count<=limit;
            }
            int delta=Frequency=="YEARLY" ? d.Year-Start.Year :
                Frequency=="MONTHLY" ? (d.Year-Start.Year)*12+d.Month-Start.Month : -1;
            return delta>=0 && delta%interval==0 && (limit==0 || delta/interval<limit) &&
                d.Day==Start.Day && (Frequency!="YEARLY" || d.Month==Start.Month);
        }

        internal IEnumerable<AgendaEvent> ForMonth(DateTime month)
        {
            DateTime last=month.AddMonths(1);
            if (Anniversary && Frequency=="YEARLY")
            {
                if (month.Month==Start.Month && Start.Day<=DateTime.DaysInMonth(month.Year,month.Month))
                {
                    var copy=(AgendaEvent)MemberwiseClone(); copy.Start=month.AddDays(Start.Day-1);
                    yield return copy;
                }
                yield break;
            }
            if (Frequency=="")
            {
                DateTime stamp=Local(Start);
                if (stamp<last && (stamp>=month || Length>month-stamp) && !except.Contains(Start.Date))
                {
                    var copy=(AgendaEvent)MemberwiseClone(); copy.Start=stamp;
                    yield return copy;
                }
                yield break;
            }
            var begin=month.AddDays(-Math.Min(367,Length.Days+2));
            if (until<begin || Start>=last.AddDays(2)) yield break;
            for (var d=begin;d<=last.AddDays(1);d=d.AddDays(1))
            {
                if (!Occurs(d)) continue;
                var copy=(AgendaEvent)MemberwiseClone();
                copy.Start=Local(d+Start.TimeOfDay);
                if (copy.Start<last && (copy.Start>=month || copy.End>month)) yield return copy;
            }
        }
    }
}

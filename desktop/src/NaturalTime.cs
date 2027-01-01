using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        const string Digits=@"[零一二两三四五六七八九十\d]{1,3}";
        static int Num(string text) { return Number(text.Replace('两','二')); }
        static readonly Regex TimeExpr=new Regex(@"(早上|上午|中午|下午|晚上|凌晨)?\s*("+Digits+@")(?:点(半|[0-5]?\d分?)?|[:：]([0-5]\d))");
        static int Minutes(Match match,string period)
        {
            int h=Num(match.Groups[2].Value);
            if (h<0 || h>23) throw new FormatException();
            if (match.Groups[1].Success) period=match.Groups[1].Value;
            if (h<12 && (period=="下午" || period=="晚上" || period=="中午" && h<6)) h+=12;
            if (h==12 && period=="凌晨") h=0;
            string m=(match.Groups[3].Value+match.Groups[4].Value).TrimEnd('分');
            return h*60+(m=="半" ? 30 : m=="" ? 0 : Int32.Parse(m));
        }
        internal static DeskTask Natural(string raw,DateTime now,DeskPreferences prefs)
        {
            var plain=new DeskTask { Text=raw.Trim() };
            if (!prefs.Parsing || raw.Length>1200) return plain;
            try {
                string s=Regex.Replace(plain.Text,@"(下个?月|这个月|本月|每个?月)底","$1最后一天");
                s=Regex.Replace(s,@"每周([一二三四五六日天])(?:、|和|及|，)(?:周)?([一二三四五六日天])(?:[、和及，](?:周)?([一二三四五六日天]))?","每周$1$2$3");
                var t=new DeskTask();
                var d=now.Date;
                bool dated=false;
                Func<string,Match> take=pattern=>{
                    var m=Regex.Match(s,pattern);
                    if (m.Success) s=s.Remove(m.Index,m.Length).Trim();
                    return m;
                };
                if (take(@"[，, ]*(重要|优先)[！!]?$").Success) t.Priority=1;
                var lead=take(@"[，, ]*提前(半|"+Digits+@")(小时|分钟|天)(?:提醒我?)?");
                int advance=lead.Success ? (lead.Groups[1].Value=="半" ? 30 : Num(lead.Groups[1].Value)*(lead.Groups[2].Value=="天" ? 1440 : lead.Groups[2].Value=="小时" ? 60 : 1)) : -1;
                if (advance>525600) return plain;
                var delay=take(@"(半|"+Digits+@")(分钟|小时|天)后");
                if (delay.Success) {
                    int n=Num(delay.Groups[1].Value);
                    d=delay.Groups[2].Value=="天" ? d.AddDays(n) : now.AddMinutes(delay.Groups[1].Value=="半" ? 30 : n*(delay.Groups[2].Value=="小时" ? 60 : 1));
                    dated=true; t.Timed=d!=d.Date;
                }
                bool nextWeek=take(@"(?:从)?下周开始").Success;
                if(nextWeek) { d=now.Date.AddDays(7-PlanRules.Weekday(now)); dated=true; }
                var each=take(@"每(?:隔("+Digits+@"))?(?:个)?(法定工作日|工作日|周末|天|日|周|星期|月|年)");
                if (each.Success) {
                    dated=true;
                    t.Every=each.Groups[1].Success ? Num(each.Groups[1].Value) : 1;
                    if (t.Every<1 || t.Every>365) return plain;
                    string kind=each.Groups[2].Value;
                    t.Repeat=kind=="星期" ? "每周" : kind=="天" || kind=="日" ? "每天" : kind=="月" || kind=="周" || kind=="年" ? "每"+kind : kind;
                    if (t.Repeat=="每周") {
                        var direct=Regex.Match(each.Index<=s.Length ? s.Substring(each.Index) : "",@"^(?:的)?(?:周|星期)?([一二三四五六日天]+)");
                        t.Days=direct.Groups[1].Value.Replace('天','日');
                        if(direct.Success) s=s.Remove(each.Index,direct.Length).Trim();
                        if (t.Days=="") {
                            var weekdays=take(@"周([一二三四五六日天]+)");
                            if (weekdays.Success) t.Days=weekdays.Groups[1].Value.Replace('天','日');
                        }
                        if(t.Days!="") while (!t.Days.Contains("一二三四五六日"[PlanRules.Weekday(d)])) d=d.AddDays(1);
                    }
                    if (kind=="工作日" || kind=="法定工作日") while (!PlanRules.Work(d,kind=="法定工作日")) d=d.AddDays(1);
                    if (kind=="周末" && PlanRules.Weekday(d)<5) d=d.AddDays(5-PlanRules.Weekday(d));
                }
                var week=take(@"(下下|下|这|本)?(?:周|星期)([一二三四五六天日])");
                if (week.Success) {
                    var prefix=week.Groups[1].Value;
                    int delta="一二三四五六日".IndexOf(week.Groups[2].Value.Replace('天','日'))-PlanRules.Weekday(now);
                    d=now.Date.AddDays(delta+(prefix=="下下" ? 14 : prefix=="下" || prefix=="" && delta<0 ? 7 : 0));
                    dated=true;
                }
                var month=take(@"下个?月|本月|这个月");
                if (month.Success && month.Value.StartsWith("下")) d=d.AddMonths(1);
                var lastWork=take(@"(?:的)?最后(?:一|1)个(?:法定)?工作日(?:之前|前)?");
                if(lastWork.Success) {
                    d=MonthEndWork(d); dated=true;
                    if(t.Repeat=="每月") {
                        t.Repeat="每月最后一个工作日";
                        if(d<now.Date) d=MonthEndWork(d.AddMonths(1));
                    }
                }
                var specific=take(@"(?:(\d{4})年)?(?:(\d{1,2})月)?(\d{1,2})[号日](之前|前)?");
                if (specific.Success) {
                    int year=specific.Groups[1].Success ? Int32.Parse(specific.Groups[1].Value) : d.Year;
                    int m=specific.Groups[2].Success ? Int32.Parse(specific.Groups[2].Value) : d.Month;
                    int day=t.AnchorDay=Int32.Parse(specific.Groups[3].Value);
                    if (day<1 || day>31 || year<1901 || year>2100) return plain;
                    d=new DateTime(year,m,t.Repeat=="每月" ? Math.Min(day,DateTime.DaysInMonth(year,m)) : day);
                    if (!specific.Groups[1].Success && d<now.Date) d=specific.Groups[2].Success ? d.AddYears(1) : d.AddMonths(1);
                    dated=true;
                }
                if (take(@"(?:月底|最后一天)(?:之前|前)?").Success) {
                    d=new DateTime(d.Year,d.Month,DateTime.DaysInMonth(d.Year,d.Month)); dated=true;
                    if (t.Repeat=="每月") t.Repeat="每月最后一天";
                }
                var payday=take(@"(?:发工资|发薪日)(?:的)?(第二天|次日)?");
                if (payday.Success) {
                    d=new DateTime(d.Year,d.Month,1);
                    if (now.Day>prefs.PayDay+(payday.Groups[1].Success ? 1 : 0)) d=d.AddMonths(1);
                    d=d.AddDays(Math.Min(prefs.PayDay,DateTime.DaysInMonth(d.Year,d.Month))-1+(payday.Groups[1].Success ? 1 : 0)); dated=true;
                }
                var rel=take(@"今天|明天|后天|今晚|明早|明晚");
                if(rel.Success) { d=now.Date.AddDays(rel.Value=="后天" ? 2 : rel.Value.StartsWith("明") ? 1 : 0); dated=true; }
                var pref=take(@"(起床|上班|午休结束|午休|下班|睡觉)(?:以后|之后|后|前)?");
                if (pref.Success) {
                    var name=pref.Groups[1].Value;
                    d=d.Date.Add(TimeSpan.Parse(name=="起床" ? prefs.Wake : name=="上班" ? prefs.Work : name=="午休" ? prefs.Lunch : name=="午休结束" ? prefs.Resume : name=="下班" ? prefs.Off : prefs.Sleep));
                    t.Timed=true;
                }
                var times=TimeExpr.Matches(s);
                if (times.Count>0) {
                    var first=times[0];
                    string part=first.Groups[1].Success ? first.Groups[1].Value : rel.Value.EndsWith("晚") ? "晚上" : "";
                    var start=d.Date.AddMinutes(Minutes(first,part));
                    d=start;
                    int length=first.Length;
                    if (times.Count>1) {
                        var second=times[1];
                        if (!Regex.IsMatch(s.Substring(first.Index+first.Length,second.Index-first.Index-first.Length),@"^\s*(至|到|[-—~])\s*$")) return plain;
                        d=d.Date.AddMinutes(Minutes(second,part));
                        if (d<=start) return plain;
                        t.Start=start.Ticks; t.Event=true; length=second.Index+second.Length-first.Index;
                    }
                    s=s.Remove(first.Index,length); t.Timed=true;
                }
                else if (dated && Regex.IsMatch(s,@"^(?:早上|上午|下午|晚上)(?:进行|安排)?")) {
                    string part=take(@"^(?:早上|上午|下午|晚上)(?:进行|安排)?").Value.Substring(0,2);
                    d=d.Date.AddHours(part=="下午" ? 14 : part=="晚上" ? 20 : 9);
                    t.Timed=true; t.Details="仅提供了时段，建议时刻请确认";
                }
                else if (rel.Value.EndsWith("晚")) { d=d.AddHours(20); t.Timed=true; }
                if (!dated && !t.Timed) return plain;
                if (each.Success && t.Timed && d<now && d.Date==now.Date) {
                    var next=PlanRules.Next(t,d);
                    if (t.Start>0) t.Start+=next.Ticks-d.Ticks;
                    d=next;
                }
                if (!dated && d<now) { d=d.AddDays(1); if(t.Start>0) t.Start+=TimeSpan.TicksPerDay; }
                if (advance>=0 && (!t.Timed && advance<1440)) return plain;
                t.Text=Regex.Replace(s,@"^(?:记得|提醒我|等我|在|请帮我|请|顺便)+","").Trim(' ','，',',','。');
                if (t.Text=="") return plain;
                t.Due=d.Ticks; t.Lead=advance>=0 ? advance : t.Timed ? prefs.Lead : -1; t.Schedule();
                return t;
            } catch (Exception) { return plain; }
        }
        internal List<DeskTask> Suggestions(string input)
        {
            var now=DateTime.Now;
            var parts=Pref.Split && Pref.Parsing ? Regex.Split(input,@"[；;\n]|[，,](?=\s*(?:今天|明天|今晚|后天|早上|上午|下午|晚上|顺便))") : new[]{input};
            if (parts.Length>50) return new List<DeskTask>{new DeskTask { Text=input }};
            var result=new List<DeskTask>();
            foreach(string part in parts.Where(p=>!String.IsNullOrWhiteSpace(p)))
            {
                var t=ResolvePlan(part,now);
                if (result.Count>0 && Regex.IsMatch(part.Trim(),@"^(上午|下午|晚上|早上)") && t.Due>0 && result.Last().Due>0)
                {
                    long diff=(result.Last().When.Date-t.When.Date).Ticks; t.Due+=diff; if (t.Start>0)t.Start+=diff; t.Schedule();
                }
                result.Add(t);
            }
            return result;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        internal static DateTime MonthEndWork(DateTime d)
        {
            var last=new DateTime(d.Year,d.Month,DateTime.DaysInMonth(d.Year,d.Month));
            while(last.Month==d.Month && !PlanRules.Work(last,true)) last=last.AddDays(-1);
            return last;
        }
        // 只利用已加载的本机数据推算日期。找不到可靠参照时保留原文，让用户补充。
        internal DeskTask ResolvePlan(string raw,DateTime now)
        {
            if (!Pref.Parsing || raw.Length>1200) return new DeskTask { Text=raw.Trim() };
            var meet=Regex.Match(raw,@"(今天|明天|后天)?(?:开会|会议|例会|周会)(?:之)?前(?:(半|"+Digits+@")(小时|分钟))?");
            if (meet.Success)
            {
                DateTime date=now.Date.AddDays(meet.Groups[1].Value=="明天" ? 1 : meet.Groups[1].Value=="后天" ? 2 : 0);
                DateTime end=date.AddDays(1);
                var matches=new List<DateTime>();
                foreach(var t in CalendarPlans(end,date).Where(t=>t.Timed && t.When.Date==date && Regex.IsMatch(t.Text??"","开会|会议|例会|周会|评审会|讨论会")))
                    matches.Add(BeginOf(t));
                foreach(var e in Subscriptions(date,end).Where(e=>!e.AllDay && e.Start.Date==date && Regex.IsMatch(e.Title,"会议|开会|例会|周会|评审会|讨论会")))
                    matches.Add(e.Start);
                matches=matches.Where(d=>d>now).Distinct().OrderBy(d=>d).ToList();
                if (matches.Count!=1) return new DeskTask { Text=raw.Trim(),Details=matches.Count==0 ? "未找到对应会议，请补充时间" : "有多场会议，请确认具体时间" };
                int gap=!meet.Groups[2].Success ? (Pref.Lead>0 ? Pref.Lead : 15) : meet.Groups[2].Value=="半" ? 30 :
                    Num(meet.Groups[2].Value)*(meet.Groups[3].Value=="小时" ? 60 : 1);
                if (gap<1 || gap>1440) return new DeskTask { Text=raw.Trim(),Details="请确认会前提醒间隔" };
                string name=Regex.Replace(raw.Remove(meet.Index,meet.Length).Trim(),@"^(?:记得|提醒我|把|请)+","").Trim('，','。',' ');
                var draft=new DeskTask { Text=name=="" ? raw.Trim() : name,Due=matches[0].AddMinutes(-gap).Ticks,Timed=true,Lead=0,
                    Details="根据 "+matches[0].ToString("M月d日 HH:mm")+" 的会议提前 "+gap+" 分钟推算，请确认" };
                draft.Schedule(); return draft;
            }
            var holiday=Regex.Match(raw,@"(五一|劳动节|十一|国庆节?|春节|中秋节?|元旦|清明节?|端午节?)(?:假期|放假)?(?:结束)?后(?:的)?第[一1]个(?:法定)?工作日");
            if (holiday.Success)
            {
                string key=holiday.Groups[1].Value.Replace("五一","劳动").Replace("十一","国庆").TrimEnd('节');
                if(key=="春") key="春节";
                var off=Subscriptions(now.Date.AddDays(-15),now.Date.AddYears(1)).Where(e=>e.Kind=="off" &&
                    (e.Title.Contains(key) || key=="劳动" && e.Title.Contains("五一") || key=="国庆" && e.Title.Contains("十一"))).OrderBy(e=>e.Start);
                foreach(var e in off) {
                    var date=e.End.Date>e.Start.Date ? e.End.Date : e.Start.Date.AddDays(1);
                    for(int i=0;i<31 && !PlanRules.Work(date,true);i++) date=date.AddDays(1);
                    if (date<now.Date || !PlanRules.Work(date,true)) continue;
                    var item=Natural(raw.Remove(holiday.Index,holiday.Length).Insert(holiday.Index,date.ToString("yyyy年M月d日")),now,Pref);
                    item.Details="依据已加载的放假和调休数据推算，请确认"; return item;
                }
                return new DeskTask { Text=raw.Trim(),Details="未加载对应假期，无法确定节后工作日，请选择日期" };
            }
            var result=Natural(raw,now,Pref);
            if(result.Due==0 && raw.Contains("提前")) result.Details="请补充具体时间和提醒";
            if(result.Due>0 && raw.Contains("最后一个工作日")) result.Details="按现有调休数据计算，未标记时按周一至周五，请确认";
            return result;
        }
    }
}

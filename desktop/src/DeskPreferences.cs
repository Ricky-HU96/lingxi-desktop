using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace LingxiDesk
{
    internal sealed class DeskPreferences
    {
        public bool CommonMenu=true,FolderDrop=true,Peek=true,ConfirmDelete=true,LinksOnly,AfterExit,Parsing=true,External,Split=true,Free=true;
        public int CalendarDefault;
        public int Delay=800,Import,Smart=2,Duration=60,Lead=0,PayDay=15,Week;
        public string Wake="07:30",Work="09:00",Lunch="12:00",Resume="14:00",Off="18:00",Sleep="23:00",Model="";
        internal string Folder;
        internal static DeskPreferences Load(string dir)
        {
            var p=new DeskPreferences();
            string file=Path.Combine(dir,"preferences72.json");
            try { if (File.Exists(file)) p=new JavaScriptSerializer().Deserialize<DeskPreferences>(File.ReadAllText(file))??p; }
            catch(Exception) { p=new DeskPreferences(); }
            p.Folder=dir;
            if (p.Delay<300 || p.Delay>5000) p.Delay=800;
            if (p.Import<0 || p.Import>2) p.Import=0;
            if (p.Smart<0 || p.Smart>3) p.Smart=2;
            if (!new[]{500,800,1200,1600}.Contains(p.Delay)) p.Delay=800;
            if (!new[]{15,30,45,60,90,120}.Contains(p.Duration)) p.Duration=60;
            if (p.PayDay<1 || p.PayDay>31) p.PayDay=15;
            if (p.CalendarDefault<0 || p.CalendarDefault>2) p.CalendarDefault=0;
            if (p.Week!=1) p.Week=0;
            if (p.Model==null) p.Model="";
            Func<string,string,string> safe=(s,fallback)=>{
                TimeSpan time;
                return TimeSpan.TryParseExact(s,@"hh\:mm",System.Globalization.CultureInfo.InvariantCulture,out time) ? s : fallback;
            };
            p.Wake=safe(p.Wake,"07:30"); p.Work=safe(p.Work,"09:00"); p.Lunch=safe(p.Lunch,"12:00");
            p.Resume=safe(p.Resume,"14:00"); p.Off=safe(p.Off,"18:00"); p.Sleep=safe(p.Sleep,"23:00");
            return p;
        }
        internal void Save()
        {
            string file=Path.Combine(Folder,"preferences72.json");
            File.WriteAllText(file+".tmp",new JavaScriptSerializer().Serialize(this));
            if (File.Exists(file)) File.Replace(file+".tmp",file,null); else File.Move(file+".tmp",file);
        }
    }
    internal sealed partial class Home
    {
        void ExtraSettings(StackPanel page,int index,Window owner,Action refresh)
        {
            var p=c.Pref;
            Action<Action> apply=act=>c.FileTry(delegate { act(); p.Save(); refresh(); });
            Action<string,string,bool,Action> toggle=(name,hint,on,act)=>Setting(page,name,hint,Fluent.Switch(on,()=>apply(act)));
            Action<string,string,string[],int,Action<int>> choice=(name,hint,names,selected,change)=>{
                Setting(page,name,hint,Choice(names[Math.Max(0,selected)],delegate {
                    var menu=new ContextMenu();
                    for(int i=0;i<names.Length;i++) { int value=i; View.Menu(menu,names[i],()=>apply(()=>change(value)),i==selected); }
                    return menu;
                },delegate {}));
            };
            if (index==7)
            {
                toggle("常用右键操作","直接显示复制、剪切、删除等。Shift + 右键打开系统菜单。",p.CommonMenu,()=>p.CommonMenu=!p.CommonMenu);
                choice("拖入外部文件","仅影响拖到分区空白处的文件。移动会改变原路径。",new[]{"创建快捷方式","复制到桌面","移动到桌面"},p.Import,i=>p.Import=i);
                toggle("拖入文件夹","拖到图标中央操作真实文件。拖向边缘调整排序。",p.FolderDrop,()=>p.FolderDrop=!p.FolderDrop);
                toggle("悬停浏览文件夹","拖动时临时显示子目录。",p.Peek,()=>p.Peek=!p.Peek);
                var delays=new[]{500,800,1200,1600};
                choice("悬停时间","文件夹临时窗口的打开延时。",delays.Select(n=>n+" 毫秒").ToArray(),Array.IndexOf(delays,p.Delay),i=>p.Delay=delays[i]);
                toggle("删除前确认","系统可能另行确认是否永久删除。",p.ConfirmDelete,()=>p.ConfirmDelete=!p.ConfirmDelete);
                return;
            }
            toggle("附件仅保留链接","关闭时复制到本机便签目录。链接的源文件移动后将无法打开。",p.LinksOnly,()=>p.LinksOnly=!p.LinksOnly);
            toggle("退出后仍允许提醒","为当前账户注册下一次提醒任务，届时仅打开提醒窗口。关闭后移除任务。",p.AfterExit,()=>c.SetAfterExit(!p.AfterExit));
            toggle("自然语言识别","输入后可预览时间，点识别结果进行修正。",p.Parsing,()=>p.Parsing=!p.Parsing);
            choice("识别方式",c.Lingxi.Connected ? "已连接灵犀。混合或优先模式会自动提交当前输入并产生独立聊天记录。" : "尚未连接灵犀，当前使用本地算法。",new[]{"智能混合","仅本地算法","手动调用灵犀","优先使用灵犀"},p.Smart,i=>{
                if ((i==0 || i==3) && !View.Confirm(owner,"允许将当前待办文字自动发送给已连接的灵犀？解析会产生独立聊天记录，可在灵犀中管理。","自动辅助识别","允许")) return;
                p.Smart=i;
            });
            toggle("允许使用外部模型","仅可调用明确选定的模型。文本可能发送给第三方。",p.External,()=>{ p.External=!p.External; p.Model=""; });
            Setting(page,"辅助识别模型","默认使用灵犀服务的本地模型。",View.Button(p.Model=="" ? "服务本地模型" : "更换模型",null,delegate { c.ChooseAssistant(owner,refresh); }));
            toggle("拆分多个待办","逐项预览后再保存。",p.Split,()=>p.Split=!p.Split);
            toggle("推荐空闲时间","只分析本机日历的已知安排。",p.Free,()=>p.Free=!p.Free);
            var durations=new[]{15,30,45,60,90,120};
            choice("默认日程时长","用于空闲时间推荐。",durations.Select(x=>x+" 分钟").ToArray(),Array.IndexOf(durations,p.Duration),i=>p.Duration=durations[i]);
            var leads=new[]{-1,0,5,10,15,30,60,1440};
            choice("默认提醒","用于新识别的定时事项。",leads.Select(x=>x<0 ? "不提醒" : x==0 ? "准时" : "提前 "+x+" 分钟").ToArray(),Array.IndexOf(leads,p.Lead),i=>p.Lead=leads[i]);
            choice("日历默认视图","用于新建的日历组件，不覆盖已有组件的视图。",new[]{"月","周","列表"},p.CalendarDefault,i=>p.CalendarDefault=i);
            choice("时间轴每周开始","工作周固定从星期一开始。",new[]{"星期一","星期日"},p.Week,i=>p.Week=i);
            Action<string,string,Action<string>> clock=(title,value,set)=>Setting(page,title,"使用 24 小时制",View.Button(value,null,delegate {
                DateTime t;
                var text=View.Input(owner,title,value,s=>!DateTime.TryParseExact(s,"HH:mm",null,System.Globalization.DateTimeStyles.None,out t),5);
                if (text!=null) apply(()=>set(text));
            }));
            clock("起床",p.Wake,s=>p.Wake=s); clock("上班",p.Work,s=>p.Work=s); clock("午休",p.Lunch,s=>p.Lunch=s);
            clock("午休结束",p.Resume,s=>p.Resume=s); clock("下班",p.Off,s=>p.Off=s); clock("睡觉",p.Sleep,s=>p.Sleep=s);
            choice("发薪日","当月不足时使用最后一天。",Enumerable.Range(1,31).Select(n=>n+" 日").ToArray(),p.PayDay-1,i=>p.PayDay=i+1);
        }
    }
}

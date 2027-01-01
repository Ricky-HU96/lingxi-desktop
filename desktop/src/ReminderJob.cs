using System;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Runtime.InteropServices;

namespace LingxiDesk
{
    // 仅在用户开启后，以该账户的交互权限登记一个到点执行的任务。
    internal static class ReminderJob
    {
        internal const string Argument="--reminder";
        internal static void Schedule(string app,DateTime? next)
        {
            Configure(app,next,"");
        }
        internal static void Configure(string app,DateTime? next,string suffix)
        {
            string sid=WindowsIdentity.GetCurrent().User.Value;
            string name="LingxiDesk.Reminder."+sid+suffix;
            dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
            service.Connect();
            dynamic folder=service.GetFolder("\\");
            dynamic old=null;
            try { old=folder.GetTask(name); }
            catch(COMException ex) { if ((uint)ex.ErrorCode!=0x80070002) throw; }
            catch(FileNotFoundException) {}
            if (old!=null)
            {
                dynamic actions=old.Definition.Actions;
                if (actions.Count!=1 || !String.Equals((string)actions.Item(1).Path,app,StringComparison.OrdinalIgnoreCase) || actions.Item(1).Arguments!=Argument)
                    throw new IOException("同名系统任务不属于此安装，已保留。");
            }
            if (!next.HasValue) { if (old!=null) folder.DeleteTask(name,0); return; }
            dynamic job=service.NewTask(0);
            job.RegistrationInfo.Description="灵犀桌面管家 · 仅在待办到期时打开提醒";
            job.Principal.UserId=sid; job.Principal.LogonType=3; job.Principal.RunLevel=0;
            job.Settings.Enabled=true; job.Settings.StartWhenAvailable=true;
            job.Settings.DisallowStartIfOnBatteries=false; job.Settings.StopIfGoingOnBatteries=false;
            job.Settings.ExecutionTimeLimit="PT0S";
            dynamic trigger=job.Triggers.Create(1);
            DateTime date=next.Value<DateTime.Now.AddSeconds(5) ? DateTime.Now.AddSeconds(5) : next.Value;
            trigger.StartBoundary=date.AddSeconds(1).ToString("yyyy-MM-dd'T'HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
            dynamic action=job.Actions.Create(0);
            action.Path=app; action.Arguments=Argument; action.WorkingDirectory=Path.GetDirectoryName(app);
            folder.RegisterTaskDefinition(name,job,6,sid,null,3);
        }
    }
}

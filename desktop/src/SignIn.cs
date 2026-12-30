using System;
using System.IO;
using Microsoft.Win32;

namespace LingxiDesk
{
    internal static class SignIn
    {
        internal const string PathKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name="LingxiDesk";
        static readonly string App=System.Reflection.Assembly.GetExecutingAssembly().Location;
        internal static readonly string[] Modes={"off","desktop","widgets","panel"};
        internal static readonly string[] Labels={"关闭","恢复我的桌面","只显示组件","打开管理面板"};
        internal static string Command(string app,string mode)
        {
            if (Array.IndexOf(Modes,mode)<1) throw new ArgumentException("无法识别的启动模式。");
            return "\""+app+"\" --startup "+mode;
        }
        internal static int Parse(string app,string value)
        {
            if (value==null) return 0;
            for (int i=1;i<Modes.Length;i++)
                if (String.Equals(Command(app,Modes[i]),value,StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }
        internal static int Current()
        {
            try {
                using (var key=Registry.CurrentUser.OpenSubKey(PathKey))
                    return key==null ? 0 : Parse(App,key.GetValue(Name) as string);
            } catch (Exception) { return -1; }
        }
        internal static void Set(int index)
        {
            using (var key=Registry.CurrentUser.CreateSubKey(PathKey))
            {
                object value=key.GetValue(Name);
                if (value!=null && (!(value is string) || Parse(App,(string)value)<0))
                    throw new IOException("同名启动项由其他程序管理，已保留原设置。");
                if (index==0) key.DeleteValue(Name,false);
                else {
                    string cmd=Command(App,Modes[index]);
                    if (cmd.Length>=260) throw new IOException("路径过长，请缩短安装路径后重试。");
                    key.SetValue(Name,cmd,RegistryValueKind.String);
                }
            }
        }
        internal static string Requested(string[] args)
        {
            if (args.Length!=2 || args[0]!="--startup") return null;
            int mode=Current();
            return mode>0 && Modes[mode]==args[1] ? args[1] : null;
        }
    }

    internal sealed partial class DeskController
    {
        string loginMode;
        int retries;
        internal void BeginLogin(string login)
        {
            loginMode=login=="desktop" || login=="widgets" ? login : null;
            if (loginMode==null) Home.Show();
        }
        internal void RestoreOnLogin()
        {
            if (loginMode==null || disposed) return;
            if (Active || !String.IsNullOrEmpty(LastMessage)) { loginMode=null; if (!Active) Show(); return; }
            if (!Ready) return;
            bool widgets=loginMode=="widgets";
            if (!widgets && TestFolder==null && (!NativeDesk.Available || (Items.Count==0 && NativeDesk.IconsVisible)))
            {
                if (++retries<15) { if (!busy) Read(false); return; }
                loginMode=null; LastMessage="系统桌面还没有就绪，已保留原图标。请稍后刷新重试。";
                Show(); return;
            }
            loginMode=null;
            if (widgets && !Model.Widgets.Exists(z=>!z.Archived && WidgetCatalog.Known(z.Kind))) { Show(); return; }
            StartPanels(widgets);
        }
    }
}

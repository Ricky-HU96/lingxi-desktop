using System;
using System.IO;
using System.Windows;

namespace LingxiDesk
{
    internal static class RuntimeOptions
    {
        internal static int Mode=1;
        internal static bool StartEverything,Reduce;
        internal static bool Animate { get { return !Reduce && SystemParameters.ClientAreaAnimation; } }
        internal static bool Dark,Follow=true;
        static string file;
        internal static bool SystemDark()
        {
            if (SystemParameters.HighContrast) return SystemColors.WindowColor.R<128;
            try { return (int)Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)==0; }
            catch (Exception) { return false; }
        }
        internal static void Load(string folder)
        {
            file=Path.Combine(folder,"preferences.txt");
            try
            {
                var values=File.ReadAllLines(file);
                if (values.Length>=4)
                {
                    Mode=values[0]=="low" ? 0 : values[0]=="fast" ? 2 : 1;
                    StartEverything=values[1]=="yes";
                    Reduce=values[2]=="yes";
                    Follow=values[3]!="dark" && values[3]!="light";
                    Dark=values[3]=="dark";
                }
            }
            catch (Exception) { /* 首次运行使用均衡模式。 */ }
            if (Follow) Dark=SystemDark();
        }
        internal static void Save()
        {
            if (file==null) return;
            try
            {
                string temp=file+".tmp";
                File.WriteAllLines(temp,new [] { Mode==0 ? "low" : Mode==2 ? "fast" : "balanced",
                    StartEverything ? "yes" : "no", Reduce ? "yes" : "no",Follow ? "system" : Dark ? "dark" : "light" });
                if (File.Exists(file)) File.Replace(temp,file,null);
                else File.Move(temp,file);
            }
            catch (Exception) { View.Notice("设置本次已生效，但写入本机偏好文件失败。"); }
        }
    }
}

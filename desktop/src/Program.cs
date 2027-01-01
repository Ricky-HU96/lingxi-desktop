using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle("灵犀桌面管家")]
[assembly: AssemblyProduct("灵犀桌面管家")]
[assembly: AssemblyCompany("Ricky-HU96")]
[assembly: AssemblyVersion("0.7.2.0")]
[assembly: AssemblyFileVersion("0.7.2.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace LingxiDesk
{
    internal static class Program
    {
        internal static void LoadIcon()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Desk.ico"))
            {
                var image = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                View.AppIcon = image.Frames[image.Frames.Count-1];
                View.AppIcon.Freeze();
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length==1 && (args[0]=="--shell-popup" || args[0]=="--shell-count"))
                return ShellMenu.Worker(args[0]=="--shell-count");
            if (NativeDesk.RunGuard(args)) return 0;
            bool reminder=args.Length==1 && args[0]==ReminderJob.Argument;
            bool first;
            using (var instance = new Mutex(true, @"Local\LingxiDesk.Phase1", out first))
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\LingxiDesk.OpenManager"))
            {
                if (!first) { if (!reminder) activate.Set(); return 0; }
                DeskController desk = null;
                try
                {
                    if (!reminder) NativeDesk.RecoverPrevious();
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    LoadIcon();
                    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LingxiDesk");
                    desk = new DeskController(folder, null);
                    app.Deactivated+=delegate { if (!desk.Closed && desk.Selected.Count>0) desk.ClearPicks(); };
                    if (reminder) {
                        // 到期弹窗显示期间，正常启动请求也要能进入主程序。
                        var poll=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(350) };
                        bool launch=false;
                        poll.Tick+=delegate {
                            if (!activate.WaitOne(0)) return;
                            launch=true; poll.Stop(); desk.CloseAlarm();
                        };
                        poll.Start();
                        try { desk.ReminderOnly(); } finally { poll.Stop(); }
                        if (!launch && !activate.WaitOne(0)) { app.Shutdown(); return 0; }
                        NativeDesk.RecoverPrevious();
                    }
                    app.SessionEnding += delegate { desk.Dispose(); };
                    app.Exit += delegate { desk.Dispose(); };
                    app.DispatcherUnhandledException += delegate(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e) {
                        e.Handled = true;
                        desk.Dispose();
                        View.Notice("遇到异常，已请求恢复系统桌面。\n" + e.Exception.Message);
                        app.Shutdown(1);
                    };
                    var wait = ThreadPool.RegisterWaitForSingleObject(activate, delegate {
                        if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(desk.Show));
                    }, null, Timeout.Infinite, false);
                    try { desk.Start(SignIn.Requested(args)); return app.Run(); }
                    finally { wait.Unregister(null); }
                }
                catch (Exception ex)
                {
                    if (desk != null) desk.Dispose();
                    View.Notice("桌面整理未能启动。\n" + ex.Message);
                    return 1;
                }
                finally { if (desk != null) desk.Dispose(); instance.ReleaseMutex(); }
            }
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

[assembly: AssemblyCompany("Ricky-HU96")]
// 旧版更新器用安装包资源中的这两个字符串校验产品身份，保留其兼容标识。
#if UNINSTALL
[assembly: AssemblyProduct("灵犀桌面管家")]
#else
[assembly: AssemblyProduct("灵犀桌面整理")]
#endif
[assembly: AssemblyVersion(LingxiDesk.Setup.SetupEngine.VersionText + ".0")]
[assembly: AssemblyFileVersion(LingxiDesk.Setup.SetupEngine.VersionText + ".0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
#if UNINSTALL
[assembly: AssemblyTitle("灵犀桌面管家卸载程序")]
#else
[assembly: AssemblyTitle("灵犀桌面整理安装程序")]
#endif

namespace LingxiDesk.Setup
{
    internal static class Program
    {
#if UNINSTALL
        private static readonly bool Remove = true;

        // 运行中的程序文件不能直接移除。由临时副本接管窗口，原进程立即退出。
        private static bool HandOff(SetupEngine engine, string[] args)
        {
            string here = Assembly.GetExecutingAssembly().Location;
            if (args.Length == 0 && String.Equals(here, engine.Uninstaller, StringComparison.OrdinalIgnoreCase))
            {
                string copy = Path.Combine(Path.GetTempPath(), "LingxiDesk-Uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(here, copy, false);
                Process.Start(new ProcessStartInfo(copy, "--remove")
                {
                    UseShellExecute = false, WorkingDirectory = Path.GetTempPath()
                });
                return true;
            }
            if (args.Length != 1 || args[0] != "--remove" ||
                !String.Equals(Path.GetDirectoryName(here), Path.GetTempPath().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
                !File.ReadAllBytes(here).SequenceEqual(File.ReadAllBytes(engine.Uninstaller)))
                throw new IOException("请从开始菜单或系统设置中的「已安装的应用」打开卸载程序。");
            return false;
        }
#else
        private static readonly bool Remove = false;
#endif

        [STAThread]
        private static int Main(string[] args)
        {
            bool previewUpdate = !Remove && args.Length == 2 && args[0] == "--preview-upgrade";
            bool preview = previewUpdate || (args.Length == 2 && args[0] == "--preview");
            bool upgradeTest = args.Length == 2 && args[0] == "--upgrade-test";
            bool test = upgradeTest || (args.Length == 1 && args[0] == "--self-test");
            try
            {
                if (test || preview)
                {
                    var utf8 = new UTF8Encoding(false);
                    Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
                    Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true });
                }
#if UNINSTALL
                if (test) return 2;
#else
                if (test)
                {
                    if (upgradeTest) SetupEngine.UpgradeTest(args[1]);
                    else SetupEngine.SelfTest();
                    return 0;
                }
                if (args.Length==1 && args[0]=="--auto-update")
                {
                    var automatic=new SetupEngine();
                    automatic.AutoUpgrade();
                    Process.Start(new ProcessStartInfo(automatic.App) { WorkingDirectory=automatic.Root,UseShellExecute=false });
                    return 0;
                }
                if (!preview && args.Length != 0) return 2;
#endif
                var engine = new SetupEngine();
#if UNINSTALL
                if (!preview && HandOff(engine, args)) return 0;
#endif
                var application = new Application();
                var window = MakeWindow(engine, preview, previewUpdate);
                if (preview)
                {
                    Preview((FrameworkElement)window.Content, args[1]);
                    return 0;
                }
                return application.Run(window);
            }
            catch (Exception ex)
            {
                if (test || preview) Console.Error.WriteLine(ex.ToString());
                else MessageBox.Show(ex.Message, SetupEngine.Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return 1;
            }
        }

        private static Window MakeWindow(SetupEngine engine, bool preview, bool previewUpdate)
        {
            Window window;
            using (var stream = new MemoryStream(SetupEngine.Resource("Setup.xaml")))
                window = (Window)XamlReader.Load(stream);
            using (var stream = new MemoryStream(SetupEngine.Resource("Setup.ico")))
            {
                var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                window.Icon = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
                ((Image)window.FindName("Logo")).Source = window.Icon;
            }
            var panel=(FrameworkElement)window.Content;
            try
            {
                bool dark=(int)Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)==0;
                if (dark)
                {
                    panel.Resources["Canvas"]=new SolidColorBrush(Color.FromRgb(32,32,32));
                    panel.Resources["Sheet"]=new SolidColorBrush(Color.FromRgb(46,46,46));
                    panel.Resources["Ink"]=Brushes.WhiteSmoke;
                    panel.Resources["Muted"]=Brushes.LightGray;
                    panel.Resources["Edge"]=new SolidColorBrush(Color.FromArgb(34,255,255,255));
                }
            }
            catch (Exception) { /* 无法读取系统设置时保留默认浅色。 */ }
            if (!preview && SystemParameters.ClientAreaAnimation)
                window.ContentRendered+=delegate {
                    panel.BeginAnimation(UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(
                        .35,1,TimeSpan.FromMilliseconds(167)) { FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop });
                };
            bool upgrade = !Remove && (preview ? previewUpdate : engine.Installed);
            string action = Remove ? "卸载" : (upgrade ? "更新" : "安装");
            window.Title = action + SetupEngine.Title;
            var heading = (TextBlock)window.FindName("Heading");
            var description = (TextBlock)window.FindName("Description");
            var folder = (TextBlock)window.FindName("Folder");
            var pathTitle = (TextBlock)window.FindName("PathTitle");
            var confirm = (Button)window.FindName("Confirm");
            var cancel = (Button)window.FindName("Cancel");
            var launch = (CheckBox)window.FindName("Launch");
            heading.Text = window.Title;
            ((TextBlock)window.FindName("Subtitle")).Text = "版本 " + SetupEngine.VersionText + "    ·    仅当前用户";
            folder.Text = preview ? @"C:\Users\示例\AppData\Local\Programs\LingxiDesk" : engine.Root;
            description.Text = Remove
                ? "将移除程序和开始菜单快捷方式。\n桌面文件、分组、组件内容和个人设置都会保留。"
                : (upgrade ? "将在原位置更新程序，保留分组、组件内容和个人设置。" : "安装完成后，可从开始菜单打开应用。") +
                  "\n登录后自动恢复桌面可在「设置 → 开机启动」中开启。";
            if (Remove) launch.Visibility = Visibility.Collapsed;
            confirm.Content = "确认" + action;
            cancel.Click += delegate { window.Close(); };
            bool exiting=false;
            window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e) { if (exiting) e.Cancel=true; };
            confirm.Click += async delegate
            {
                confirm.IsEnabled = false;
                try
                {
                    if (upgrade && !preview && engine.AppRunning())
                    {
                        if (MessageBox.Show(window,"更新需要退出灵犀桌面管家。是否现在退出应用并开始更新？\n\n选择「是」会保存布局并正常退出，选择「否」将暂停更新。",
                            "退出并更新",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
                        {
                            heading.Text="更新已暂停";
                            confirm.Content="继续更新";
                            confirm.IsEnabled=true;
                            return;
                        }
                        heading.Text="正在退出灵犀桌面管家…";
                        exiting=true; cancel.IsEnabled=false;
                        try { await System.Threading.Tasks.Task.Run((Action)engine.ExitForUpgrade); }
                        finally { exiting=false; cancel.IsEnabled=true; heading.Text=window.Title; }
                    }
                    engine.Apply(Remove);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(window, ex.Message, action + "未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
                    confirm.IsEnabled = true;
                    return;
                }
                if (!Remove && launch.IsChecked == true)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(engine.App) { WorkingDirectory = engine.Root, UseShellExecute = false });
                        window.Close();
                        return;
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(window, "已完成安装，请稍后从开始菜单打开应用。\n" + ex.Message,
                            "暂时无法启动", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                heading.Text = action + "完成";
                confirm.Visibility = Visibility.Collapsed;
                launch.Visibility = Visibility.Collapsed;
                cancel.Margin = new Thickness(0);
                cancel.Content = "完成";
                cancel.Focus();
                if (Remove)
                {
                    pathTitle.Text = "已保留个人设置";
                    folder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LingxiDesk");
                    description.Text = "程序已卸载。重新安装后可以继续使用已有设置。";
                }
                else description.Text = "现在可以在开始菜单搜索「灵犀桌面管家」打开应用。";
            };
            return window;
        }

        private static void Preview(FrameworkElement content, string path)
        {
            if (!Path.IsPathRooted(path) || !String.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请传入新图片的绝对路径。");
            content.Measure(new Size(content.Width, Double.PositiveInfinity));
            content.Arrange(new Rect(content.DesiredSize));
            content.UpdateLayout();
            var image = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight),
                96, 96, PixelFormats.Pbgra32);
            image.Render(content);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) encoder.Save(file);
        }
    }
}

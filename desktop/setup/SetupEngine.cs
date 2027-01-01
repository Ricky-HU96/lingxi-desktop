using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using System.Windows.Automation;

namespace LingxiDesk.Setup
{
    // 所有目的文件名都在程序内固定。清单只记录版本和文件摘要，不接受外部传入安装路径。
    internal sealed class SetupEngine
    {
        internal const string Title = "灵犀桌面管家";
        private const string OldTitle = "灵犀桌面整理";
        internal const string VersionText = "0.7.2";
        private const string Owner = "LingxiDesk-547eb2c4-ecb7-44b5-9417-432958ba450a";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LingxiDesk";
        private const string AppName = "LingxiDesk.exe";
        private const string UninstallName = "Uninstall.exe";
        private readonly bool isolated;
        internal readonly string Root;
        private string Receipt { get { return Path.Combine(Root, "LingxiDesk.install"); } }
        internal string App { get { return Path.Combine(Root, AppName); } }
        internal string Uninstaller { get { return Path.Combine(Root, UninstallName); } }
        internal bool Installed { get { return File.Exists(Receipt); } }

        internal SetupEngine()
        {
            isolated = false;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(local)) throw new IOException("找不到当前用户的应用目录。");
            Root = Path.Combine(local, "Programs", "LingxiDesk");
        }

        internal static byte[] Resource(string name)
        {
            return Resource(Assembly.GetExecutingAssembly(), name);
        }

        private static byte[] Resource(Assembly source, string name)
        {
            var info = source.GetManifestResourceInfo(name);
            if (info == null || (info.ResourceLocation & ResourceLocation.Embedded) == 0)
                throw new IOException("安装包缺少内嵌文件。" + name);
            using (var stream = source.GetManifestResourceStream(name))
            using (var memory = new MemoryStream())
            {
                if (stream == null) throw new IOException("安装文件不完整，请重新获取安装包。");
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }

        private static string Digest(byte[] bytes)
        {
            using (var hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(bytes));
        }

        private static void CheckPath(string path)
        {
            if ((Directory.Exists(path) || File.Exists(path)) &&
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("目标包含链接或重定向，已停止操作。\n" + path);
        }

        private static void CheckFile(string path, string digest)
        {
            CheckPath(path);
            if (Directory.Exists(path) || (File.Exists(path) &&
                (String.IsNullOrEmpty(digest) || Digest(File.ReadAllBytes(path)) != digest)))
                throw new IOException("发现同名文件或原程序已被更改，为保护现有文件已停止操作。\n" + path);
        }

        private void Validate(bool remove)
        {
            CheckPath(Path.GetDirectoryName(Root));
            CheckPath(Root);
            CheckPath(Receipt);
            if (Directory.Exists(Receipt)) throw new IOException("安装记录位置已有同名文件夹，未更改已有文件。");
            if (!Installed)
            {
                if (remove) throw new IOException("未找到本用户的安装记录，未移除任何文件。");
                CheckFile(App, null);
                CheckFile(Uninstaller, null);
                return;
            }
            string[] lines = File.ReadAllLines(Receipt, Encoding.UTF8);
            Version prior;
            if (lines.Length != 4 || lines[0] != Owner || !Version.TryParse(lines[1], out prior))
                throw new IOException("安装记录不匹配，未更改已有文件。");
            if (!remove && prior > new Version(VersionText))
                throw new IOException("电脑上已有较新版本，请使用相同或更新的安装包。");
            CheckFile(App, lines[2]);
            CheckFile(Uninstaller, lines[3]);
        }

        internal bool AppRunning()
        {
            // 桌面恢复进程也使用主程序，但会先于单实例检查启动。只按完整路径核对，不终止进程。
            bool running = false;
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(AppName)))
            {
                using (process)
                {
                    try
                    {
                        if (!process.HasExited && String.Equals(process.MainModule.FileName, App, StringComparison.OrdinalIgnoreCase))
                            running = true;
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }
            return running;
        }

        // 先把将被替换的自有文件改名保存。任一步骤失败，恢复先前的文件。
        private sealed class Changes : IDisposable
        {
            private readonly Stack<Action> undo = new Stack<Action>();
            private readonly List<string> backups = new List<string>();
            internal void Change(string target, byte[] next)
            {
                if (File.Exists(target))
                {
                    if ((File.GetAttributes(target) & FileAttributes.ReadOnly) != 0)
                        throw new IOException("目标文件为只读，请检查后重试。\n" + target);
                    string saved = target + "." + Guid.NewGuid().ToString("N") + ".bak";
                    File.Move(target, saved);
                    undo.Push(delegate { File.Move(saved, target); });
                    backups.Add(saved);
                }
                if (next != null)
                {
                    using (var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        undo.Push(delegate { File.Delete(target); });
                        file.Write(next, 0, next.Length);
                    }
                }
            }

            internal void Commit()
            {
                undo.Clear();
                foreach (string file in backups) File.Delete(file);
            }

            public void Dispose()
            {
                Exception failure = null;
                while (undo.Count > 0)
                {
                    try { undo.Pop()(); }
                    catch (Exception ex) { failure = ex; }
                }
                if (failure != null)
                    throw new IOException("部分文件暂时无法恢复，已保留原文件的备份。\n" + failure.Message, failure);
            }
        }

        private void MenuLink(Changes changes, bool remove, string label, string target, string group=Title)
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if (String.IsNullOrEmpty(folder)) throw new IOException("找不到当前用户的开始菜单。");
            folder = Path.Combine(folder, group);
            CheckPath(folder);
            string path = Path.Combine(folder, label + ".lnk");
            if (remove && !File.Exists(path)) return;
            CheckPath(path);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            if (File.Exists(path))
            {
                dynamic original = shell.CreateShortcut(path);
                if (!String.Equals((string)original.TargetPath, target, StringComparison.OrdinalIgnoreCase) ||
                    !String.Equals((string)original.Description, label, StringComparison.Ordinal) ||
                    !String.IsNullOrEmpty((string)original.Arguments))
                {
                    if (remove) return;
                    throw new IOException("开始菜单中有其他同名快捷方式，已停止安装。\n" + path);
                }
            }
            if (remove)
            {
                changes.Change(path, null);
                return;
            }
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".lnk");
            try
            {
                dynamic link = shell.CreateShortcut(temp);
                link.TargetPath = target;
                link.WorkingDirectory = Root;
                link.Description = label;
                link.Save();
                changes.Change(path, File.ReadAllBytes(temp));
            }
            finally { File.Delete(temp); }
        }

        private void Register(bool remove)
        {
            var values = new Dictionary<string, object> {
                { "LingxiOwner", Owner }, { "DisplayName", Title }, { "DisplayVersion", VersionText },
                { "Publisher", "Ricky-HU96" }, { "InstallLocation", Root }, { "DisplayIcon", App },
                { "UninstallString", "\"" + Uninstaller + "\"" }, { "NoModify", 1 }, { "NoRepair", 1 }
            };
            using (var existing = Registry.CurrentUser.OpenSubKey(UninstallKey))
            {
                if (existing == null && remove) return;
                if (existing != null && (!Object.Equals(existing.GetValue("LingxiOwner"), Owner) ||
                    !String.Equals(existing.GetValue("InstallLocation") as string, Root, StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("此用户已有其他安装记录，未覆盖原记录。");
            }
            bool empty;
            using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                var previous = new Dictionary<string, object>();
                try
                {
                    foreach (var pair in values)
                    {
                        previous[pair.Key] = key.GetValue(pair.Key);
                        if (remove) key.DeleteValue(pair.Key, false);
                        else key.SetValue(pair.Key, pair.Value);
                    }
                }
                catch
                {
                    foreach (var pair in previous)
                    {
                        if (pair.Value == null) key.DeleteValue(pair.Key, false);
                        else key.SetValue(pair.Key, pair.Value);
                    }
                    throw;
                }
                empty = key.ValueCount == 0 && key.SubKeyCount == 0;
            }
            if (remove && empty) Registry.CurrentUser.DeleteSubKey(UninstallKey, false);
        }

        private static void RemoveIfEmpty(string path)
        {
            if (Directory.Exists(path) && Directory.GetFileSystemEntries(path).Length == 0)
                Directory.Delete(path, false);
        }

        internal static bool TryExitPanel(int processId)
        {
            // 同一进程还可能拥有多个桌面卡片窗口，不能依赖第一个顶层窗口。
            var main=AutomationElement.RootElement.FindFirst(TreeScope.Children,new AndCondition(
                new PropertyCondition(AutomationElement.ProcessIdProperty,processId),
                new OrCondition(new PropertyCondition(AutomationElement.NameProperty,Title),new PropertyCondition(AutomationElement.NameProperty,OldTitle))));
            if (main==null || !main.Current.IsEnabled) return false;
            var exit=main.FindFirst(TreeScope.Descendants,new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
                new PropertyCondition(AutomationElement.NameProperty,"退出")));
            if (exit==null || !exit.Current.IsEnabled) return false;
            var invoke=(InvokePattern)exit.GetCurrentPattern(InvokePattern.Pattern);
            invoke.Invoke();
            return true;
        }

        // 兼容没有更新接口的旧版。唤醒整理面板，仅调用本账户安装目录下主程序的「退出」按钮。
        internal void ExitForUpgrade()
        {
            Validate(false);
            if (!Installed || isolated) throw new IOException("请先确认本机安装记录。");
            EventWaitHandle wake;
            if (EventWaitHandle.TryOpenExisting(@"Local\LingxiDesk.OpenManager",out wake))
                using (wake) wake.Set();
            var timer=Stopwatch.StartNew();
            bool requested=false;
            while (AppRunning())
            {
                if (timer.Elapsed.TotalSeconds>18)
                    throw new IOException("未能正常退出灵犀桌面管家，请先关闭正在编辑的弹窗后重试。没有强制结束任何进程。");
                Thread.Sleep(180);
                if (requested) continue;
                foreach (var proc in Process.GetProcessesByName("LingxiDesk"))
                using (proc)
                {
                    try
                    {
                        if (proc.HasExited || !String.Equals(proc.MainModule.FileName,App,StringComparison.OrdinalIgnoreCase)) continue;
                        if (!TryExitPanel(proc.Id)) continue;
                        requested=true;
                        break;
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                    catch (System.Windows.Automation.ElementNotAvailableException) { }
                }
            }
        }

        // 自动更新只允许从已安装的较早版本升级。等待桌面和守护进程自行退出。
        internal void AutoUpgrade()
        {
            if (!isolated)
            {
                var timer=Stopwatch.StartNew();
                while (AppRunning())
                {
                    if (timer.Elapsed.TotalSeconds>=25)
                        throw new IOException("灵犀桌面管家尚未退出，已取消更新，请稍后重试。");
                    Thread.Sleep(180);
                }
            }
            Apply(false,true);
        }

        internal void Apply(bool remove,bool upgradeOnly=false)
        {
            // 与主程序共用同一个名称。操作期间阻止主程序启动，也不结束任何运行中的进程。
            bool fresh;
            string mutex = isolated ? null : @"Local\LingxiDesk.Phase1";
            using (var guard = new Mutex(false, mutex, out fresh))
            {
                if (!fresh || (!isolated && AppRunning()))
                    throw new InvalidOperationException("请先在主面板点击「退出」，或在托盘菜单选择「还原桌面并退出」，然后重试。");
                Validate(remove);
                if (upgradeOnly && (!Installed || !File.Exists(App) ||
                    new Version(File.ReadAllLines(Receipt)[1])>=new Version(VersionText)))
                    throw new IOException("自动更新仅适用于此账户已安装的较早版本。");
                Directory.CreateDirectory(Root);
                using (var changes = new Changes())
                {
                    byte[] app = remove ? null : Resource(AppName);
                    byte[] helper = remove ? null : Resource(UninstallName);
                    byte[] record = remove ? null : Encoding.UTF8.GetBytes(String.Join("\n",
                        Owner, VersionText, Digest(app), Digest(helper)));
                    // 卸载时先核对快捷方式，避免系统跟踪改名后的目标而误判链接已被修改。
                    if (!isolated && Installed)
                    {
                        MenuLink(changes,true,OldTitle,App,OldTitle);
                        MenuLink(changes,true,"卸载"+OldTitle,Uninstaller,OldTitle);
                    }
                    if (!isolated && remove)
                    {
                        MenuLink(changes, true, Title, App);
                        MenuLink(changes, true, "卸载" + Title, Uninstaller);
                    }
                    changes.Change(App, app);
                    changes.Change(Uninstaller, helper);
                    changes.Change(Receipt, record);
                    if (!isolated && !remove)
                    {
                        MenuLink(changes, false, Title, App);
                        MenuLink(changes, false, "卸载" + Title, Uninstaller);
                    }
                    if (!isolated) Register(remove);
                    changes.Commit();
                }
                if (!isolated)
                {
                    RemoveIfEmpty(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),OldTitle));
                    if (remove)
                    {
                        try { LingxiDesk.ReminderJob.Schedule(App,null); } catch (Exception) { }
                        using (var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true))
                        {
                            string command=key==null ? null : key.GetValue("LingxiDesk") as string;
                            if (new[]{"desktop","widgets","panel"}.Any(mode=>String.Equals(command,"\""+App+"\" --startup "+mode,StringComparison.OrdinalIgnoreCase)))
                                key.DeleteValue("LingxiDesk",false);
                        }
                    }
                }
                if (remove)
                {
                    RemoveIfEmpty(Root);
                    if (!isolated) RemoveIfEmpty(Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.Programs), Title));
                }
            }
        }

#if !UNINSTALL
        // 测试只接受旧包的只读来源。安装位置始终由程序随机生成，不使用真实用户目录。
        private readonly string testRoot;
        private SetupEngine(bool test)
        {
            if (!test) throw new InvalidOperationException();
            isolated = true;
            testRoot = Path.Combine(Path.GetTempPath(), "LingxiDesk-Test-" + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(testRoot)) throw new IOException("测试目录已存在。");
            Root = Path.Combine(testRoot, "Programs", "LingxiDesk");
            Directory.CreateDirectory(Root);
        }

        internal static void SelfTest()
        {
            VerifyCycle(Owner, "0.0.1", Encoding.UTF8.GetBytes("仅供临时目录模拟旧版"), Resource(UninstallName));
        }

        internal static void UpgradeTest(string package)
        {
            if (String.IsNullOrEmpty(package) || !Path.IsPathRooted(package) || Path.GetPathRoot(package).Length < 3)
                throw new ArgumentException("请传入旧版原安装包的绝对路径。");
            var file = FileVersionInfo.GetVersionInfo(package);
            if (file.ProductName != OldTitle || (file.CompanyName != "Ricky-HU96" && file.CompanyName != "宇之语") ||
                file.FileDescription != "灵犀桌面整理安装程序" ||
                !new [] { "0.1.0.0","0.2.0.0","0.3.0.0","0.4.0.0","0.5.0.0","0.5.1.0","0.6.0.0","0.6.1.0","0.6.2.0","0.6.3.0","0.6.4.0","0.6.5.0","0.6.6.0","0.6.7.0","0.6.8.0","0.7.0.0","0.7.1.0","0.7.2.0" }.Contains(file.FileVersion))
                throw new InvalidDataException("升级验证需要灵犀桌面整理 0.1.0 至 0.7.2 的原安装包。");

            // 只读反射读取旧程序的常量和内嵌文件，不能执行旧安装器的任何方法。
            var source = Assembly.ReflectionOnlyLoad(File.ReadAllBytes(package));
            var type = source.GetType("LingxiDesk.Setup.SetupEngine", true);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            string owner = (string)type.GetField("Owner", flags).GetRawConstantValue();
            string version = (string)type.GetField("VersionText", flags).GetRawConstantValue();
            if (owner != Owner || file.FileVersion != version + ".0")
                throw new InvalidDataException("旧安装包的安装标识或版本不一致。");
            byte[] app = Resource(source, AppName);
            byte[] helper = Resource(source, UninstallName);
            if (app.SequenceEqual(Resource(AppName)) || (version!=VersionText && helper.SequenceEqual(Resource(UninstallName))))
                throw new InvalidDataException("新旧程序文件相同，不能验证覆盖升级。");
            VerifyCycle(owner, version, app, helper);
            Console.WriteLine("原包升级验证通过，{0} → {1}，旧版主程序 {2} 字节，卸载器 {3} 字节。",
                version, VersionText, app.Length, helper.Length);
        }

        private static void VerifyCycle(string owner, string version, byte[] oldApp, byte[] oldHelper)
        {
            var test = new SetupEngine(true);
            string keep = Path.Combine(test.Root, "保留用户资料.txt");
            string settings = Path.Combine(test.testRoot, "LingxiDesk");
            string layout = Path.Combine(settings, "layout.xml");
            const string groups = "<Zones><Zone><Key>1</Key><Title>常用软件</Title><Locked>true</Locked></Zone></Zones>" +
                "<Places><Placement><Item>资料</Item><Target>1</Target><Pinned>true</Pinned></Placement></Places>";
            const string widgets = "<Widgets>" +
                "<Zone><Key>n</Key><Title>记录</Title><Kind>note</Kind><Text>第一行&#xD;\n第二行</Text></Zone>" +
                "<Zone><Key>t</Key><Title>清单</Title><Kind>todo</Kind><Text>未提交的草稿</Text>" +
                "<Tasks><DeskTask><Text>核对样稿</Text><Done>true</Done></DeskTask></Tasks></Zone>" +
                "<Zone><Key>c</Key><Title>时钟</Title><Kind>clock</Kind><Archived>true</Archived></Zone>" +
                "<Zone><Key>d</Key><Title>月历</Title><Kind>calendar</Kind><Placed>true</Placed><Left>72</Left></Zone>" +
                "</Widgets>";
            byte[] first = Encoding.UTF8.GetBytes("<Layout>" + groups + "</Layout>");
            byte[] initial = version == "0.1.0" ? first :
                Encoding.UTF8.GetBytes("<Layout><Theme>night</Theme>" + groups + widgets + "</Layout>");
            var preserved = new Dictionary<string, byte[]> {
                { layout, initial }, { layout + ".bak", Encoding.UTF8.GetBytes("<Layout><Auto>false</Auto></Layout>") }
            };
            if (version != "0.1.0") preserved.Add(layout + ".v010", first);
            if (version == "0.3.0" || version == "0.4.0" || version == "0.5.0" || version == "0.5.1" || version == "0.6.0" || version == "0.6.1" || version == "0.6.2" || version == "0.6.3" || version == "0.6.4" || version == "0.6.5" || version == "0.6.6" || version == "0.6.7" || version == "0.6.8" || version == "0.7.0" || version == "0.7.1" || version == "0.7.2")
            {
                preserved.Add(layout + ".v020", initial);
                preserved[layout] = Encoding.UTF8.GetBytes("<Layout><FormatVersion>3</FormatVersion>" + groups +
                    widgets.Replace("</Widgets>","<Zone><Key>w</Key><Title>天气</Title><Kind>weather</Kind>" +
                        "<RefreshMinutes>15</RefreshMinutes><Paused>true</Paused></Zone></Widgets>") + "</Layout>");
            }
            if (version == "0.4.0" || version == "0.5.0" || version == "0.5.1" || version == "0.6.0" || version == "0.6.1" || version == "0.6.2" || version == "0.6.3" || version == "0.6.4" || version == "0.6.5" || version == "0.6.6" || version == "0.6.7" || version == "0.6.8" || version == "0.7.0" || version == "0.7.1" || version == "0.7.2")
            {
                preserved.Add(layout + ".v030", preserved[layout]);
                preserved[layout] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(preserved[layout])
                    .Replace(">3</FormatVersion>",">4</FormatVersion><Theme>glass</Theme><Opacity>20</Opacity>")
                    .Replace("</Widgets>","<Zone><Key>q</Key><Title>快搜</Title><Kind>search</Kind></Zone></Widgets>"));
            }
            if (version == "0.5.0" || version == "0.5.1" || version == "0.6.0" || version == "0.6.1" || version == "0.6.2" || version == "0.6.3" || version == "0.6.4" || version == "0.6.5" || version == "0.6.6" || version == "0.6.7" || version == "0.6.8" || version == "0.7.0" || version == "0.7.1" || version == "0.7.2")
            {
                preserved.Add(layout + ".v040", preserved[layout]);
                preserved[layout] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(preserved[layout])
                    .Replace(">4</FormatVersion>",">5</FormatVersion>")
                    .Replace("</Widgets>","<Zone><Key>p</Key><Title>运单</Title><Kind>parcel</Kind></Zone></Widgets>"));
            }
            if (version == "0.5.1" || version == "0.6.0" || version == "0.6.1" || version == "0.6.2" || version == "0.6.3" || version == "0.6.4" || version == "0.6.5" || version == "0.6.6" || version == "0.6.7" || version == "0.6.8" || version == "0.7.0" || version == "0.7.1" || version == "0.7.2")
            {
                preserved.Add(layout + ".v050",preserved[layout]);
                preserved[layout]=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(preserved[layout])
                    .Replace(">5</FormatVersion>",">6</FormatVersion><WidgetTheme>night</WidgetTheme><WidgetOpacity>30</WidgetOpacity>")
                    .Replace("<Locked>true","<AutoFit>true</AutoFit><Locked>true"));
            }
            if (version == "0.6.0" || version == "0.6.1" || version == "0.6.2" || version == "0.6.3" || version == "0.6.4" || version == "0.6.5" || version == "0.6.6" || version == "0.6.7" || version == "0.6.8" || version == "0.7.0" || version == "0.7.1" || version == "0.7.2")
            {
                preserved.Add(layout + ".v051",preserved[layout]);
                preserved[layout]=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(preserved[layout])
                    .Replace(">6</FormatVersion>",">7</FormatVersion><Rules><SortRule><Mode>名称包含</Mode><Value>文档</Value><Target>1</Target></SortRule></Rules>"));
            }
            if (version == "0.6.1" || version == "0.6.2" || version == "0.6.3" || version == "0.6.4" || version == "0.6.5" || version == "0.6.6" || version == "0.6.7" || version == "0.6.8" || version == "0.7.0" || version == "0.7.1" || version == "0.7.2")
            {
                preserved.Add(layout + ".v060",preserved[layout]);
                preserved[layout]=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(preserved[layout])
                    .Replace(">7</FormatVersion>",">8</FormatVersion>"));
            }
            if (version == "0.6.2" || version == "0.6.3" || version == "0.6.4" || version == "0.6.5" || version == "0.6.6" || version == "0.6.7" || version == "0.6.8" || version == "0.7.0" || version == "0.7.1" || version == "0.7.2")
            {
                preserved.Add(layout + ".v061",preserved[layout]);
                preserved[layout]=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(preserved[layout])
                    .Replace(">8</FormatVersion>",">9</FormatVersion>"));
            }
            if (version == "0.6.3" || version == "0.6.4" || version == "0.6.5" || version == "0.6.6" || version == "0.6.7" || version == "0.6.8" || version == "0.7.0" || version == "0.7.1" || version == "0.7.2")
            {
                preserved.Add(layout + ".v062",preserved[layout]);
                preserved[layout]=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(preserved[layout])
                    .Replace(">9</FormatVersion>",">10</FormatVersion>"));
            }
            if (version == "0.6.4" || version == "0.6.5" || version == "0.6.6" || version == "0.6.7" || version == "0.6.8" || version == "0.7.0" || version == "0.7.1" || version == "0.7.2")
            {
                preserved.Add(layout + ".v063",preserved[layout]);
                preserved[layout]=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(preserved[layout])
                    .Replace(">10</FormatVersion>",">11</FormatVersion>"));
            }
            if (version == "0.6.5" || version == "0.6.6" || version == "0.6.7" || version == "0.6.8" || version == "0.7.0" || version == "0.7.1" || version == "0.7.2")
            {
                preserved.Add(layout + ".v064",preserved[layout]);
                preserved[layout]=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(preserved[layout])
                    .Replace(">11</FormatVersion>",">12</FormatVersion>"));
            }
            if (version == "0.6.6" || version == "0.6.7" || version == "0.6.8" || version == "0.7.0" || version == "0.7.1" || version == "0.7.2")
            {
                preserved.Add(layout + ".v065",preserved[layout]);
                preserved[layout]=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(preserved[layout])
                    .Replace(">12</FormatVersion>",">13</FormatVersion>"));
            }
            if(version=="0.7.1" || version=="0.7.2") preserved.Add(Path.Combine(settings,"planner.db"),Encoding.UTF8.GetBytes("事务库内容不得修改"));
            if(version=="0.7.2") preserved.Add(Path.Combine(settings,"preferences72.json"),Encoding.UTF8.GetBytes("{\"Smart\":1}"));
            const string sample = "不可覆盖";
            Action verifyData = delegate {
                if (Directory.GetFileSystemEntries(settings).Length != preserved.Count ||
                    preserved.Any(p => !File.ReadAllBytes(p.Key).SequenceEqual(p.Value)))
                    throw new IOException("布局、组件或历史备份发生了变化。");
            };
            Action verifyAll = delegate {
                verifyData();
                if (File.ReadAllText(keep) != sample) throw new IOException("原有用户资料发生了变化。");
            };
            try
            {
                Directory.CreateDirectory(settings);
                foreach (var pair in preserved) File.WriteAllBytes(pair.Key, pair.Value);
                File.WriteAllText(keep, sample);
                File.WriteAllText(test.App, sample);
                bool refused = false;
                try { test.Apply(false); }
                catch (IOException) { refused = true; }
                if (!refused || File.ReadAllText(test.App) != sample) throw new IOException("同名文件保护失败。");
                File.Delete(test.App);
                // 沿用首版的四行记录格式，不写字节顺序标记和末尾换行。
                byte[] receipt = Encoding.UTF8.GetBytes(String.Join("\n", owner, version, Digest(oldApp), Digest(oldHelper)));
                File.WriteAllBytes(test.App, oldApp);
                File.WriteAllBytes(test.Uninstaller, oldHelper);
                File.WriteAllBytes(test.Receipt, receipt);
                if (version != "0.0.1") VerifyProgramVersions(test, version, true);
                test.Validate(false);
                // 锁定最后一步的安装记录，使前两个程序已经替换后才失败，核对两个文件和记录都能恢复。
                refused = false;
                using (var locked = File.Open(test.Receipt, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    try { test.Apply(false); }
                    catch (IOException) { refused = true; }
                }
                if (!refused || !File.ReadAllBytes(test.App).SequenceEqual(oldApp) ||
                    !File.ReadAllBytes(test.Uninstaller).SequenceEqual(oldHelper) ||
                    !File.ReadAllBytes(test.Receipt).SequenceEqual(receipt) ||
                    Directory.GetFileSystemEntries(test.Root).Length != 4)
                    throw new IOException("未能在升级失败后恢复旧版。");
                verifyAll();
                // 同版本通过手动覆盖安装，自动升级只接受更高版本。
                if (version == VersionText) test.Apply(false);
                else test.AutoUpgrade();
                VerifyInstalled(test);
                verifyAll();
                refused=false;
                try { test.AutoUpgrade(); }
                catch (IOException) { refused=true; }
                if (!refused) throw new IOException("自动更新允许重复安装。");
                test.Apply(false);
                VerifyInstalled(test);
                verifyAll();
                File.WriteAllText(test.App, sample);
                refused = false;
                try { test.Apply(true); }
                catch (IOException) { refused = true; }
                if (!refused || File.ReadAllText(test.App) != sample) throw new IOException("已修改文件保护失败。");
                File.WriteAllBytes(test.App, Resource(AppName));
                test.Apply(true);
                verifyAll();
                if (Directory.GetFileSystemEntries(test.Root).Length != 1)
                    throw new IOException("卸载后的目录内容异常。");
                File.Delete(keep);
                test.Apply(false);
                VerifyInstalled(test);
                test.Apply(true);
                if (Directory.Exists(test.Root)) throw new IOException("空安装目录清理失败。");
                verifyData();
                Console.WriteLine("隔离验证通过，同名保护、安装、逐字节比对、升级失败回滚、重复升级和卸载均符合预期。布局、历史备份和无关文件保持原样。");
            }
            finally
            {
                foreach (var file in new[] { test.App, test.Uninstaller, test.Receipt, keep }.Concat(preserved.Keys))
                    if (File.Exists(file)) File.Delete(file);
                RemoveIfEmpty(test.Root);
                RemoveIfEmpty(Path.GetDirectoryName(test.Root));
                RemoveIfEmpty(settings);
                RemoveIfEmpty(test.testRoot);
            }
        }

        private static void VerifyInstalled(SetupEngine test)
        {
            test.Validate(false);
            VerifyProgramVersions(test, VersionText);
            if (!test.Installed || File.ReadAllLines(test.Receipt)[1] != VersionText ||
                !Resource(AppName).SequenceEqual(File.ReadAllBytes(test.App)) ||
                !Resource(UninstallName).SequenceEqual(File.ReadAllBytes(test.Uninstaller)))
                throw new IOException("安装后的文件与安装包内容不一致。");
        }

        // 仅升级测试的旧输入允许早期测试包署名，新安装文件必须使用桌面版发布者。
        private static void VerifyProgramVersions(SetupEngine test, string version, bool previous = false)
        {
            foreach (string path in new[] { test.App, test.Uninstaller })
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                if (info.ProductName != (previous && version!="0.7.1" && version!="0.7.2" ? OldTitle : Title) || (info.CompanyName != "Ricky-HU96" && !(previous && info.CompanyName == "宇之语")) || info.FileVersion != version + ".0")
                    throw new InvalidDataException("安装程序中的文件版本或产品名称不匹配。" + Path.GetFileName(path));
            }
        }
#endif
    }
}

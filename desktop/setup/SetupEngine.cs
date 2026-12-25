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

namespace LingxiDesk.Setup
{
    // 所有目的文件名都在程序内固定。清单只记录版本和文件摘要，不接受外部传入安装路径。
    internal sealed class SetupEngine
    {
        internal const string Title = "灵犀桌面整理";
        internal const string VersionText = "0.1.0";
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
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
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

        private bool AppRunning()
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

        private void MenuLink(Changes changes, bool remove, string label, string target)
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if (String.IsNullOrEmpty(folder)) throw new IOException("找不到当前用户的开始菜单。");
            folder = Path.Combine(folder, Title);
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
                { "Publisher", "宇之语" }, { "InstallLocation", Root }, { "DisplayIcon", App },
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

        internal void Apply(bool remove)
        {
            // 与主程序共用同一个名称。操作期间阻止主程序启动，也不结束任何运行中的进程。
            bool fresh;
            string mutex = isolated ? null : @"Local\LingxiDesk.Phase1";
            using (var guard = new Mutex(false, mutex, out fresh))
            {
                if (!fresh || (!isolated && AppRunning()))
                    throw new InvalidOperationException("请先在主面板点击「退出」，或在托盘菜单选择「还原桌面并退出」，然后重试。");
                Validate(remove);
                Directory.CreateDirectory(Root);
                using (var changes = new Changes())
                {
                    byte[] app = remove ? null : Resource(AppName);
                    byte[] helper = remove ? null : Resource(UninstallName);
                    byte[] record = remove ? null : Encoding.UTF8.GetBytes(String.Join("\n",
                        Owner, VersionText, Digest(app), Digest(helper)));
                    // 卸载时先核对快捷方式，避免系统跟踪改名后的目标而误判链接已被修改。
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
                if (remove)
                {
                    RemoveIfEmpty(Root);
                    if (!isolated) RemoveIfEmpty(Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.Programs), Title));
                }
            }
        }

#if !UNINSTALL
        // 验证模式没有路径参数，也不会经过开始菜单、注册表、主程序启动等系统集成步骤。
        private SetupEngine(bool test)
        {
            if (!test) throw new InvalidOperationException();
            isolated = true;
            Root = Path.Combine(Path.GetTempPath(), "LingxiDesk-Test-" + Guid.NewGuid().ToString("N"));
            if (Directory.Exists(Root)) throw new IOException("测试目录已存在。");
            Directory.CreateDirectory(Root);
        }

        internal static void SelfTest()
        {
            var test = new SetupEngine(true);
            string keep = Path.Combine(test.Root, "保留用户资料.txt");
            const string sample = "不可覆盖";
            try
            {
                File.WriteAllText(keep, sample);
                File.WriteAllText(test.App, sample);
                bool refused = false;
                try { test.Apply(false); }
                catch (IOException) { refused = true; }
                if (!refused || File.ReadAllText(test.App) != sample) throw new IOException("同名文件保护失败。");
                File.Delete(test.App);
                test.Apply(false);
                VerifyInstalled(test);
                // 模拟有效的旧版，再锁住第二个文件，核对升级中途失败时第一个文件确实被恢复。
                byte[] old = Encoding.UTF8.GetBytes("仅供临时目录模拟旧版");
                File.WriteAllBytes(test.App, old);
                string[] info = File.ReadAllLines(test.Receipt);
                info[1] = "0.0.1";
                info[2] = Digest(old);
                File.WriteAllLines(test.Receipt, info);
                refused = false;
                using (var locked = File.Open(test.Uninstaller, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    try { test.Apply(false); }
                    catch (IOException) { refused = true; }
                }
                if (!refused || !File.ReadAllBytes(test.App).SequenceEqual(old) ||
                    Directory.GetFileSystemEntries(test.Root).Length != 4)
                    throw new IOException("未能在升级失败后恢复旧版。");
                test.Apply(false);
                VerifyInstalled(test);
                test.Apply(false);
                VerifyInstalled(test);
                File.WriteAllText(test.App, sample);
                refused = false;
                try { test.Apply(true); }
                catch (IOException) { refused = true; }
                if (!refused || File.ReadAllText(test.App) != sample) throw new IOException("已修改文件保护失败。");
                File.WriteAllBytes(test.App, Resource(AppName));
                test.Apply(true);
                if (File.ReadAllText(keep) != sample || Directory.GetFileSystemEntries(test.Root).Length != 1)
                    throw new IOException("卸载后的目录内容异常。");
                File.Delete(keep);
                test.Apply(false);
                test.Apply(true);
                if (Directory.Exists(test.Root)) throw new IOException("空安装目录清理失败。");
                Console.WriteLine("隔离验证通过：同名保护、安装、逐字节比对、升级失败回滚、重复升级、卸载、保留其他文件。");
            }
            finally
            {
                foreach (var file in new[] { test.App, test.Uninstaller, test.Receipt, keep })
                    if (File.Exists(file)) File.Delete(file);
                RemoveIfEmpty(test.Root);
            }
        }

        private static void VerifyInstalled(SetupEngine test)
        {
            if (!test.Installed || !Resource(AppName).SequenceEqual(File.ReadAllBytes(test.App)) ||
                !Resource(UninstallName).SequenceEqual(File.ReadAllBytes(test.Uninstaller)))
                throw new IOException("安装后的文件与安装包内容不一致。");
        }
#endif
    }
}

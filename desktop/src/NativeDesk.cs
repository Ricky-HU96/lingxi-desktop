using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace LingxiDesk
{
#if NATIVE_DESK_TEST
    using DeskApi = SimulatedDesktop;
#else
    using DeskApi = DesktopWindows;
#endif

    // 只临时改变桌面列表的显示状态。窗口销毁时系统自动丢弃其属性，
    // 即使新窗口复用了同一个句柄，也不会继承我们的恢复标记。
    internal sealed class NativeDesk : IDisposable
    {
        private const string GuardFlag = "--lingxi-icon-guard";
        private const string PropertyName = "LingxiDesk.IconOwner.38CC509F17A146169D3C";
        private const string LockName = @"Local\LingxiDesk.IconLock.38CC509F17A146169D3C";
        private const long Signature = 0x4C44000000000000L;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private Target current;
        private IntPtr token;
        private Process guard;
        private EventWaitHandle stop;

        private sealed class Target
        {
            public IntPtr Shell, Host, View, List;
            public uint Pid;

            public bool Same(Target other)
            {
                return other != null && Shell == other.Shell && Host == other.Host &&
                    View == other.View && List == other.List && Pid == other.Pid;
            }

            public bool Visible
            {
                get { return (DeskApi.Style(List) & 0x10000000L) != 0; }
            }

            public IntPtr Owner
            {
                get { return DeskApi.GetProp(List, PropertyName); }
            }

            public bool ValidList()
            {
                return DeskApi.Pid(List) == Pid && DeskApi.Pid(View) == Pid &&
                    DeskApi.Parent(List) == View && DeskApi.ClassName(List) == "SysListView32" &&
                    DeskApi.ClassName(View) == "SHELLDLL_DefView" &&
                    (DeskApi.Style(List) & 0x40000000L) != 0;
            }
        }

        private static Target Find()
        {
            try
            {
                IntPtr shell = DeskApi.GetShellWindow();
                if (shell == IntPtr.Zero || DeskApi.ClassName(shell) != "Progman") return null;
                uint pid = DeskApi.Pid(shell);
                if (!DeskApi.SystemExplorer(pid)) return null;
                Target result = null;
                IntPtr host = shell;
                IntPtr worker = IntPtr.Zero;
                // 只找桌面或资源管理器自己的顶层工作窗口。绝不遍历普通文件夹。
                for (int i = 0; i < 256; i++)
                {
                    if (DeskApi.Pid(host) == pid)
                    {
                        IntPtr view = DeskApi.FindWindowEx(host, IntPtr.Zero, "SHELLDLL_DefView", null);
                        if (view != IntPtr.Zero)
                        {
                            IntPtr list = DeskApi.FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
                            if (result != null || list == IntPtr.Zero ||
                                DeskApi.FindWindowEx(host, view, "SHELLDLL_DefView", null) != IntPtr.Zero ||
                                DeskApi.FindWindowEx(view, list, "SysListView32", null) != IntPtr.Zero)
                                return null;
                            result = new Target { Shell = shell, Pid = pid, Host = host, View = view, List = list };
                            if (!result.ValidList() || DeskApi.Parent(view) != host ||
                                !DeskApi.IsWindowVisible(view)) return null;
                        }
                    }
                    worker = DeskApi.FindWindowEx(IntPtr.Zero, worker, "WorkerW", null);
                    if (worker == IntPtr.Zero) return result;
                    host = worker;
                }
            }
            catch (Exception) { }
            return null;
        }

        public static bool Available { get { return Find() != null; } }
        public static bool IconsVisible
        {
            get { Target t = Find(); return t != null && t.Visible; }
        }
        public bool IsManaging { get { return current != null; } }

        private static IntPtr Marker(int pid, Guid nonce)
        {
            return new IntPtr(Signature | ((long)BitConverter.ToUInt16(nonce.ToByteArray(), 0) << 32) | (uint)pid);
        }

        private static string EventName(Guid nonce)
        {
            return @"Local\LingxiDesk.IconGuard." + nonce.ToString("N");
        }

        private static bool Locked(Func<bool> operation)
        {
            using (Mutex gate = new Mutex(false, LockName))
            {
                try { if (!gate.WaitOne(1200)) return false; }
                catch (AbandonedMutexException) { }
                try { return operation(); }
                finally { gate.ReleaseMutex(); }
            }
        }

        private static bool Restore(Target t, IntPtr owner)
        {
            if (t == null || owner == IntPtr.Zero) return true;
            try
            {
                return Locked(delegate
                {
                    if (t.Owner != owner) return true;
                    // 资源管理器可能刚刚重挂了桌面。仅恢复原进程里的原列表。
                    if (!t.ValidList()) return false;
                    IntPtr host = DeskApi.Parent(t.View);
                    if (DeskApi.Pid(host) != t.Pid ||
                        (host != t.Shell && DeskApi.ClassName(host) != "WorkerW")) return false;
                    if (!t.Visible)
                    {
                        if (!DeskApi.Responsive(t.List) || t.Owner != owner) return false;
                        DeskApi.ShowWindow(t.List, 8); // 显示但不抢占用户正在操作的窗口。
                    }
                    if (!t.Visible || t.Owner != owner) return false;
                    return DeskApi.RemoveProp(t.List, PropertyName) == owner;
                });
            }
            catch (Exception) { return false; }
        }

        public static void RecoverPrevious()
        {
            try
            {
                Target t = Find();
                if (t == null) return;
                IntPtr owner = t.Owner;
                long raw = owner.ToInt64();
                if ((raw >> 48) != (Signature >> 48)) return;
                int pid = unchecked((int)raw);
                if (pid <= 0) return;
                // 进程号复用、拒绝访问等情况均保守处理。只有确认已退出才恢复。
                try
                {
                    using (Process old = Process.GetProcessById(pid))
                        if (!old.HasExited) return;
                }
                catch (ArgumentException) { }
                Restore(t, owner);
            }
            catch (Exception) { }
        }

        // 必须在应用的单实例检查之前调用。守护进程只能恢复，不能隐藏。
        public static bool RunGuard(string[] args)
        {
            if (args == null || args.Length == 0 || args[0] != GuardFlag) return false;
            Target t = null;
            IntPtr owner = IntPtr.Zero;
            try
            {
                if (args.Length != 5) return true;
                int pid = int.Parse(args[1], Inv);
                long birth = long.Parse(args[2], Inv);
                IntPtr list = new IntPtr(long.Parse(args[3], Inv));
                Guid nonce = Guid.ParseExact(args[4], "N");
                string prefix = EventName(nonce);
                using (Process self = Process.GetCurrentProcess())
                using (Process parent = Process.GetProcessById(pid))
                using (EventWaitHandle ready = EventWaitHandle.OpenExisting(prefix + ".ready"))
                using (EventWaitHandle done = EventWaitHandle.OpenExisting(prefix + ".stop"))
                {
                    if (parent.Handle == IntPtr.Zero || pid == self.Id ||
                        parent.SessionId != self.SessionId || parent.StartTime.ToUniversalTime().Ticks != birth ||
                        !string.Equals(self.MainModule.FileName, parent.MainModule.FileName,
                                       StringComparison.OrdinalIgnoreCase)) return true;
                    t = Find();
                    if (t == null || t.List != list || !t.Visible || t.Owner != IntPtr.Zero) return true;
                    owner = Marker(pid, nonce);
                    ready.Set();
                    while (!done.WaitOne(500) && !parent.HasExited) { }
                }
            }
            catch (Exception) { }
            finally
            {
                // 正常退出由主进程先恢复。异常退出或首次恢复失败，再由这里兜底。
                for (int i = 0; i < 12 && !Restore(t, owner); i++) Thread.Sleep(250);
            }
            return true;
        }

        public bool Begin(out string error)
        {
            error = "";
            if (IsManaging && Check()) return true;
            try
            {
                Target t = Find();
                if (t == null) throw new InvalidOperationException("未能唯一确认系统桌面，已保留原桌面。");
                if (t.Owner != IntPtr.Zero) throw new InvalidOperationException("桌面图标已有接管标记，请先恢复原桌面。");
                // 原本关闭了“显示桌面图标”时，不领取所有权，也不在退出时改变用户偏好。
                if (!t.Visible) { current = t; return true; }
                Guid nonce = Guid.NewGuid();
                string prefix = EventName(nonce);
                stop = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + ".stop");
                using (EventWaitHandle ready = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + ".ready"))
                using (Process self = Process.GetCurrentProcess())
                {
                    string args = string.Format(Inv, "{0} {1} {2} {3} {4:N}", GuardFlag, self.Id,
                        self.StartTime.ToUniversalTime().Ticks, t.List.ToInt64(), nonce);
                    guard = Process.Start(new ProcessStartInfo(self.MainModule.FileName, args)
                    {
                        UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
                    });
                    if (guard == null || !ready.WaitOne(5000) || guard.HasExited)
                        throw new InvalidOperationException("桌面恢复进程未就绪，已取消接管。");
                    token = Marker(self.Id, nonce);
                }
                current = t;
                bool ok = Locked(delegate
                {
                    if (!t.Same(Find()) || !t.Visible || t.Owner != IntPtr.Zero ||
                        !DeskApi.Responsive(t.List) || guard.HasExited) return false;
                    if (!DeskApi.SetProp(t.List, PropertyName, token) || t.Owner != token) return false;
                    if (!t.ValidList() || !t.Visible || !DeskApi.ShowWindow(t.List, 0))
                    {
                        // 窗口原本已隐藏或在切换瞬间被用户隐藏，不应该代用户重新显示。
                        if (t.Owner == token) DeskApi.RemoveProp(t.List, PropertyName);
                        return false;
                    }
                    return !t.Visible && t.Owner == token && !guard.HasExited;
                });
                if (ok && Check()) return true;
                error = "未能安全接管系统图标，已停止接管。";
            }
            catch (Exception ex) { error = "无法启动桌面分区。" + ex.Message; }
            Dispose();
            return false;
        }

        public bool Check()
        {
            try
            {
                if (current != null && current.Same(Find()) && !current.Visible &&
                    current.Owner == token && (token == IntPtr.Zero || (guard != null && !guard.HasExited)))
                    return true;
            }
            catch (Exception) { }
            Dispose();
            return false;
        }

        public void Dispose()
        {
            Restore(current, token);
            current = null;
            token = IntPtr.Zero;
            if (stop != null)
            {
                try { stop.Set(); } catch (Exception) { }
                stop.Dispose();
                stop = null;
            }
            if (guard != null)
            {
                guard.Dispose();
                guard = null;
            }
        }
    }

#if !NATIVE_DESK_TEST
    internal static class DesktopWindows
    {
        [DllImport("user32.dll")] internal static extern IntPtr GetShellWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
        [DllImport("user32.dll", EntryPoint = "GetParent")] internal static extern IntPtr Parent(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr hwnd, int command);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr GetProp(IntPtr hwnd, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern bool SetProp(IntPtr hwnd, string name, IntPtr value);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr RemoveProp(IntPtr hwnd, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hwnd, StringBuilder cls, int size);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, UIntPtr wp, IntPtr lp,
            uint flags, uint milliseconds, out UIntPtr result);

        internal static bool Responsive(IntPtr hwnd)
        {
            UIntPtr result;
            return SendMessageTimeout(hwnd, 0, UIntPtr.Zero, IntPtr.Zero, 2, 400, out result) != IntPtr.Zero;
        }
        internal static long Style(IntPtr hwnd) { return GetWindowLongPtr(hwnd, -16).ToInt64(); }
        internal static string ClassName(IntPtr hwnd)
        {
            StringBuilder sb = new StringBuilder(128);
            return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
        }
        internal static uint Pid(IntPtr hwnd)
        {
            uint pid;
            return GetWindowThreadProcessId(hwnd, out pid) == 0 ? 0 : pid;
        }
        internal static bool SystemExplorer(uint pid)
        {
            if (pid == 0) return false;
            using (Process self = Process.GetCurrentProcess())
            using (Process shell = Process.GetProcessById((int)pid))
            {
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                return self.SessionId == shell.SessionId &&
                    string.Equals(shell.MainModule.FileName, explorer, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
#endif
}

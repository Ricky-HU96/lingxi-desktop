#if NATIVE_DESK_TEST
using System;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Threading;

namespace LingxiDesk
{
    // 测试版仅链接内存中的三层模拟窗口，不引用真实桌面接口。
    internal static class SimulatedDesktop
    {
        internal static MemoryMappedViewAccessor State;
        public static IntPtr GetShellWindow() { return new IntPtr(1); }
        public static uint Pid(IntPtr window) { return 7; }
        public static bool SystemExplorer(uint pid) { return pid == 7; }
        public static bool Responsive(IntPtr window) { return true; }
        public static bool IsWindowVisible(IntPtr window) { return true; }
        public static IntPtr Parent(IntPtr child) { return new IntPtr(child.ToInt32()-1); }
        public static string ClassName(IntPtr id)
        {
            return new[] { "", "Progman", "SHELLDLL_DefView", "SysListView32" }[id.ToInt32()];
        }
        public static IntPtr FindWindowEx(IntPtr parent, IntPtr prev, string name, string title)
        {
            if (prev != IntPtr.Zero || parent == IntPtr.Zero || parent.ToInt32() >= 3) return IntPtr.Zero;
            var next = new IntPtr(parent.ToInt32()+1);
            return ClassName(next)==name ? next : IntPtr.Zero;
        }
        public static long Style(IntPtr id) { return State.ReadBoolean(0) ? 0x50000000 : 0x40000000; }
        public static IntPtr GetProp(IntPtr id,string key) { return new IntPtr(State.ReadInt64(8)); }
        public static bool SetProp(IntPtr id,string key,IntPtr token) { State.Write(8,token.ToInt64()); return true; }
        public static IntPtr RemoveProp(IntPtr id,string key) { var old=GetProp(id,key);SetProp(id,key,IntPtr.Zero);return old; }
        public static bool ShowWindow(IntPtr id,int mode)
        {
            if (id.ToInt32()!=3) throw new Exception("窗口不匹配");
            bool original=State.ReadBoolean(0);
            State.Write(0,mode!=0);
            return original;
        }
        static int Main(string[] args)
        {
            string key=Environment.GetEnvironmentVariable("LINGXI_GUARD_SMOKE");
            if (args.Length==0)
            {
                key="LingxiDesk.Simulation."+Guid.NewGuid().ToString("N");
                Environment.SetEnvironmentVariable("LINGXI_GUARD_SMOKE",key);
            }
            using (var map = args.Length==0 ? MemoryMappedFile.CreateNew(key,64) : MemoryMappedFile.OpenExisting(key))
            using (State=map.CreateViewAccessor())
            {
                if (NativeDesk.RunGuard(args)) return 0;
                string error;
                if (args.Length!=0)
                {
                    var c=new NativeDesk();
                    if (!c.Begin(out error) || !c.Check() || NativeDesk.IconsVisible) return 9;
                    // 特意跳过释放，让独立守护进程检测到父进程结束。
                    return 0;
                }
                using (var c=new NativeDesk())
                {
                    if (!c.Begin(out error) || !c.Check()) return 1;
                }
                if (NativeDesk.IconsVisible) return 2;
                State.Write(0,true);
                using (var c=new NativeDesk())
                {
                    if (!c.Begin(out error) || !c.Check() || NativeDesk.IconsVisible)
                    { Console.Error.WriteLine(error); return 3; }
                }
                if (!NativeDesk.IconsVisible || State.ReadInt64(8)!=0) return 4;
                using (var proc = Process.Start(new ProcessStartInfo(typeof(NativeDesk).Assembly.Location,"--interrupted")
                    { UseShellExecute=false, CreateNoWindow=true }))
                {
                    if (!proc.WaitForExit(9000) || proc.ExitCode!=0) return 5;
                }
                if (!SpinWait.SpinUntil(()=> NativeDesk.IconsVisible && State.ReadInt64(8)==0,5500)) return 6;
                Console.WriteLine("通过：模拟桌面原已隐藏、正常还原、主程序意外退出后守护进程还原。");
                return 0;
            }
        }
    }
}
#endif

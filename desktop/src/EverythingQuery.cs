using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;

namespace LingxiDesk
{
    internal sealed class NamePage
    {
        internal const int Limit=40;
        internal readonly List<DeskItem> Items=new List<DeskItem>();
        internal int Total;
        internal bool Building,External;
    }

    // 使用 Everything 公布的本机宽字符查询接口。每次只请求一页，不改变其窗口及搜索框。
    internal static class EverythingQuery
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Packet { public IntPtr Code; public int Size; public IntPtr Data; }
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr FindWindow(string type,string title);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr handle,out uint pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr receiver,int msg,IntPtr sender,ref Packet data,uint flags,uint timeout,out IntPtr reply);

        static string Read(byte[] data,int pos,int start)
        {
            if (pos<start || pos>=data.Length || pos%2!=0) throw new InvalidDataException();
            int end=pos;
            while (end+1<data.Length && (data[end]!=0 || data[end+1]!=0)) end+=2;
            if (end+1>=data.Length) throw new InvalidDataException();
            return Encoding.Unicode.GetString(data,pos,end-pos);
        }

        internal static NamePage Decode(byte[] data,int offset)
        {
            if (data.Length<28) throw new InvalidDataException();
            var page=new NamePage { Total=BitConverter.ToInt32(data,8),External=true };
            int n=BitConverter.ToInt32(data,20);
            if (n<0 || n>NamePage.Limit || page.Total<n || 28+12*n>data.Length ||
                BitConverter.ToInt32(data,24)!=offset) throw new InvalidDataException();
            for (int i=0;i<n;i++)
            {
                int pos=28+i*12,start=28+12*n;
                string name=Read(data,BitConverter.ToInt32(data,pos+4),start);
                string parent=Read(data,BitConverter.ToInt32(data,pos+8),start);
                string path=Path.Combine(parent,name);
                if (path.Length==2 && path[1]==':') path+="\\";
                if (path.Length<3 || path[1]!=':' || path[2]!='\\' || !Char.IsLetter(path[0])) continue;
                page.Items.Add(new DeskItem { Name=name,Path=path,IsDirectory=(data[pos]&3)!=0 });
            }
            return page;
        }

        static bool Send(IntPtr app,IntPtr receiver,int key,string term,int offset,int timeout)
        {
            byte[] query;
            using (var buffer=new MemoryStream())
            using (var writer=new BinaryWriter(buffer))
            {
                writer.Write(unchecked((int)receiver.ToInt64()));
                writer.Write(key); writer.Write(0); writer.Write(offset); writer.Write(NamePage.Limit);
                writer.Write(Encoding.Unicode.GetBytes(term+"\0"));
                query=buffer.ToArray();
            }
            var pinned=GCHandle.Alloc(query,GCHandleType.Pinned);
            try
            {
                var packet=new Packet { Code=new IntPtr(2),Size=query.Length,Data=pinned.AddrOfPinnedObject() };
                IntPtr reply;
                return SendMessageTimeout(app,0x4a,receiver,ref packet,2,(uint)Math.Min(900,timeout),out reply)!=IntPtr.Zero && reply!=IntPtr.Zero;
            }
            finally { pinned.Free(); }
        }

        internal static bool Available()
        {
            return FindWindow("EVERYTHING_TASKBAR_NOTIFICATION",null)!=IntPtr.Zero ||
                FindWindow("EVERYTHING_TASKBAR_NOTIFICATION_(1.5a)",null)!=IntPtr.Zero;
        }

        internal static async Task<NamePage> Search(string term,int offset,CancellationToken cancel,string instance=null,int timeout=1600)
        {
            IntPtr app=FindWindow("EVERYTHING_TASKBAR_NOTIFICATION"+(instance==null ? "" : "_("+instance+")"),null);
            if (app==IntPtr.Zero && instance==null) app=FindWindow("EVERYTHING_TASKBAR_NOTIFICATION_(1.5a)",null);
            uint pid;
            if (app==IntPtr.Zero || GetWindowThreadProcessId(app,out pid)==0) return null;
            try
            {
                using (var proc=Process.GetProcessById((int)pid))
                    if (!proc.ProcessName.StartsWith("Everything",StringComparison.OrdinalIgnoreCase)) return null;
                using (var receiver=new HwndSource(new HwndSourceParameters("灵犀桌面管家本机查找")
                    { ParentWindow=new IntPtr(-3),WindowStyle=0,Width=0,Height=0 }))
                {
                    var ready=new TaskCompletionSource<NamePage>(TaskCreationOptions.RunContinuationsAsynchronously);
                    int key=Guid.NewGuid().GetHashCode() & Int32.MaxValue;
                    receiver.AddHook(delegate(IntPtr h,int msg,IntPtr from,IntPtr l,ref bool handled) {
                        if (msg!=0x4a || l==IntPtr.Zero) return IntPtr.Zero;
                        var packet=(Packet)Marshal.PtrToStructure(l,typeof(Packet));
                        if (packet.Code!=new IntPtr(key) || packet.Size<28 || packet.Size>4*1024*1024 || packet.Data==IntPtr.Zero)
                            return IntPtr.Zero;
                        try
                        {
                            byte[] bytes=new byte[packet.Size];
                            Marshal.Copy(packet.Data,bytes,0,bytes.Length);
                            ready.TrySetResult(Decode(bytes,offset));
                        }
                        catch (Exception) { ready.TrySetResult(null); }
                        handled=true;
                        return new IntPtr(1);
                    });
                    var handle=receiver.Handle;
                    var timer=Stopwatch.StartNew();
                    if (!await Task.Run(()=>Send(app,handle,key,term,offset,timeout),cancel)) return null;
                    int remaining=(int)Math.Max(0,timeout-timer.ElapsedMilliseconds);
                    if (await Task.WhenAny(ready.Task,Task.Delay(remaining,cancel))==ready.Task) return await ready.Task;
                }
            }
            catch (Exception) { cancel.ThrowIfCancellationRequested(); }
            return null;
        }
    }
}

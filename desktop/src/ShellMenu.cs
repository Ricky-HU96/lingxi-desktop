using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace LingxiDesk
{
    // 使用系统外壳返回的项目标识和菜单命令。仅在用户明确点选时调用命令。
    internal static class ShellMenu
    {
        [ComImport,Guid("000214E6-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFolder
        {
            void ParseDisplayName(); void EnumObjects(); void BindToObject(); void BindToStorage();
            void CompareIDs(); void CreateViewObject(); void GetAttributesOf();
            [PreserveSig] int GetUIObjectOf(IntPtr owner,uint count,
                [MarshalAs(UnmanagedType.LPArray,SizeParamIndex=1)] IntPtr[] children,ref Guid iid,IntPtr reserved,
                [MarshalAs(UnmanagedType.Interface)] out IMenu menu);
        }

        [ComImport,Guid("000214E4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMenu
        {
            [PreserveSig] int QueryContextMenu(IntPtr menu,uint index,uint first,uint last,uint flags);
            [PreserveSig] int InvokeCommand(ref Command command);
        }

        [ComImport,Guid("000214F4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMenu2
        {
            void QueryContextMenu(); void InvokeCommand(); void GetCommandString();
            [PreserveSig] int HandleMenuMsg(uint msg,IntPtr w,IntPtr l);
        }

        [ComImport,Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMenu3
        {
            void QueryContextMenu(); void InvokeCommand(); void GetCommandString(); void HandleMenuMsg();
            [PreserveSig] int HandleMenuMsg2(uint msg,IntPtr w,IntPtr l,out IntPtr result);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Command
        {
            internal uint Size,Mask;
            internal IntPtr Owner,Verb,Parameters,Directory;
            internal int Show;
            internal uint HotKey;
            internal IntPtr Icon;
        }

        [DllImport("shell32.dll")] static extern int SHBindToParent(IntPtr id,ref Guid iid,out IFolder folder,out IntPtr tail);
        [DllImport("shell32.dll")] static extern IntPtr ILFindLastID(IntPtr id);
        [DllImport("shell32.dll")] static extern bool ILIsParent(IntPtr parent,IntPtr child,bool immediate);
        [DllImport("shell32.dll")] static extern IntPtr ILClone(IntPtr id);
        [DllImport("shell32.dll")] static extern bool ILRemoveLastID(IntPtr id);
        [DllImport("shell32.dll")] static extern void ILFree(IntPtr id);
        [DllImport("user32.dll",SetLastError=true)] static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
        [DllImport("user32.dll")] static extern uint TrackPopupMenuEx(IntPtr menu,uint flags,int x,int y,IntPtr owner,IntPtr param);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr owner);

        // 第三方菜单扩展在独立进程加载。路径只经过本次启动的匿名管道，不拼进命令行。
        internal static Process Start(DeskItem[] items,bool inspect)
        {
            if (items.Length==0 || items.Length>4096) throw new InvalidOperationException("请选择 1 至 4096 个项目。");
            string exe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"LingxiDesk.exe");
            var point=System.Windows.Forms.Cursor.Position;
            var worker=Process.Start(new ProcessStartInfo(exe,inspect ? "--shell-count" : "--shell-popup") {
                CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true });
            try
            {
                using (var stream=new BinaryWriter(worker.StandardInput.BaseStream))
                {
                    stream.Write(point.X); stream.Write(point.Y); stream.Write(items.Length);
                    foreach (var item in items) stream.Write(item.Path);
                }
                return worker;
            }
            catch { worker.Dispose(); throw; }
        }

        internal static int Worker(bool inspect)
        {
            try
            {
                DeskItem[] items;
                int x,y;
                using (var stream=new BinaryReader(Console.OpenStandardInput()))
                {
                    x=stream.ReadInt32(); y=stream.ReadInt32();
                    int count=stream.ReadInt32();
                    if (count<=0 || count>4096) return -1;
                    items=new DeskItem[count];
                    for (int i=0;i<count;i++) items[i]=new DeskItem { Path=stream.ReadString() };
                }
                if (inspect) return Open(items,IntPtr.Zero,true,x,y);
                var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
                var window=new Window { Width=1,Height=1,ShowInTaskbar=false,WindowStyle=WindowStyle.None,
                    ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,Opacity=0,WindowStartupLocation=WindowStartupLocation.Manual,
                    Left=x/PlacementGrid.Scale,Top=y/PlacementGrid.Scale };
                window.Show();
                try { Open(items,new WindowInteropHelper(window).Handle,false,x,y); }
                finally { window.Close(); app.Shutdown(); }
                return 0;
            }
            catch (Exception ex)
            {
                if (!inspect) MessageBox.Show("无法完成系统菜单操作。可用「打开所在位置」在资源管理器中操作。\n"+ex.Message,
                    "系统右键菜单",MessageBoxButton.OK,MessageBoxImage.Information);
                return inspect ? -1 : 0;
            }
        }

        static int Open(DeskItem[] items,IntPtr owner,bool inspect,int x,int y)
        {
            if (items.Length==0 || (!inspect && owner==IntPtr.Zero)) throw new ArgumentException("请重新选中桌面图标。");
            var ids=new List<IntPtr>();
            IntPtr popup=IntPtr.Zero, parent=IntPtr.Zero;
            IFolder folder=null;
            IMenu menu=null;
            try
            {
                foreach (var item in items) ids.Add(DeskItems.Parse(item));
                var children=new IntPtr[ids.Count];
                Guid iid=typeof(IFolder).GUID;
                Marshal.ThrowExceptionForHR(SHBindToParent(ids[0],ref iid,out folder,out children[0]));
                if (ids.Count>1)
                {
                    parent=ILClone(ids[0]);
                    if (parent==IntPtr.Zero || !ILRemoveLastID(parent)) throw new InvalidOperationException("无法识别图标所在位置。");
                    for (int i=1;i<ids.Count;i++)
                    {
                        if (!ILIsParent(parent,ids[i],true))
                            throw new InvalidOperationException("所选图标来自不同文件夹，请按所在文件夹分别选择。");
                        children[i]=ILFindLastID(ids[i]);
                    }
                }
                iid=typeof(IMenu).GUID;
                Marshal.ThrowExceptionForHR(folder.GetUIObjectOf(owner,(uint)ids.Count,children,ref iid,IntPtr.Zero,out menu));
                popup=CreatePopupMenu();
                if (popup==IntPtr.Zero) throw new Win32Exception();
                Marshal.ThrowExceptionForHR(menu.QueryContextMenu(popup,0,1,0x7fff,0));
                int count=GetMenuItemCount(popup);
                if (count<=0) throw new InvalidOperationException("此项目未提供系统菜单。");
                if (inspect) return count;
                var source=HwndSource.FromHwnd(owner);
                var third=menu as IMenu3;
                var second=menu as IMenu2;
                // 动态子菜单、键盘助记键和由扩展自行绘制的菜单依赖窗口消息转发。
                HwndSourceHook hook=delegate(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled) {
                    IntPtr result=IntPtr.Zero;
                    if (message==0x117 || message==0x120 || ((message==0x2b || message==0x2c) && w==IntPtr.Zero))
                    {
                        if (third!=null) handled=third.HandleMenuMsg2((uint)message,w,l,out result)==0;
                        else if (second!=null && message!=0x120) handled=second.HandleMenuMsg((uint)message,w,l)==0;
                    }
                    return result;
                };
                source.AddHook(hook);
                uint choice;
                try
                {
                    SetForegroundWindow(owner);
                    choice=TrackPopupMenuEx(popup,0x102,x,y,owner,IntPtr.Zero);
                }
                finally { if (!source.IsDisposed) source.RemoveHook(hook); }
                if (choice>0 && choice<=0x7fff)
                {
                    var command=new Command { Size=(uint)Marshal.SizeOf(typeof(Command)),Owner=owner,
                        Verb=new IntPtr((int)choice-1),Show=1,Mask=0x100 };
                    Marshal.ThrowExceptionForHR(menu.InvokeCommand(ref command));
                }
                return count;
            }
            finally
            {
                if (popup!=IntPtr.Zero) DestroyMenu(popup);
                if (menu!=null) Marshal.ReleaseComObject(menu);
                if (folder!=null) Marshal.ReleaseComObject(folder);
                if (parent!=IntPtr.Zero) ILFree(parent);
                foreach (var id in ids) Marshal.FreeCoTaskMem(id);
            }
        }
    }

    internal sealed partial class DeskController
    {
        internal void NativeOptions(string[] ids,Window owner)
        {
            if (TestFolder!=null) return;
            Home.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate {
                if (disposed || owner==null || !owner.IsVisible) return;
                try
                {
                    if (ids.Any(id=>!Items.ContainsKey(id))) throw new InvalidOperationException("图标已变更，请重新选择。");
                    var worker=ShellMenu.Start(ids.Select(id=>Items[id]).ToArray(),false);
                    Task.Run(delegate {
                        using (worker)
                        {
                            worker.WaitForExit();
                            if (worker.ExitCode!=0 && !Home.Dispatcher.HasShutdownStarted)
                                Home.Dispatcher.BeginInvoke(new Action(delegate {
                                    if (!disposed) View.Notice("系统菜单意外退出。可用「打开所在位置」在资源管理器中操作。");
                                }));
                        }
                    });
                }
                catch (Exception ex) { View.Notice("无法完成系统菜单操作。可用「打开所在位置」在资源管理器中操作。\n"+ex.Message); }
            }));
        }
    }
}

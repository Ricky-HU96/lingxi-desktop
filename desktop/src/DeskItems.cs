using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LingxiDesk
{
    internal sealed class DeskItem
    {
        public string Id, Name, Path, Category;
        public bool IsDirectory;
        public ImageSource Icon;
    }

    internal static class DeskItems
    {
        // 列表和图标可在后台单线程单元读取。仅缓存冻结的图像，不跨线程保存外壳对象。
        private sealed class CachedIcon
        {
            public ImageSource Image;
            public DateTime Until;
        }

        private static readonly Dictionary<string, CachedIcon> Icons =
            new Dictionary<string, CachedIcon>(StringComparer.OrdinalIgnoreCase);

        public static List<DeskItem> Read(string testFolder)
        {
            // 测试目录不存在或不可读时直接报错，不能转向用户的真实桌面。
            if (!String.IsNullOrEmpty(testFolder))
                return ReadFolders(new[] { testFolder }, true);

            try
            {
                List<DeskItem> items = ReadView();
                if (items.Count > 0) return items;
            }
            catch (COMException) { }
            catch (InvalidCastException) { }
            catch (UnauthorizedAccessException) { }

            // 资源管理器未就绪或正在重启时，仍可显示重定向后的个人和公共桌面。
            return ReadFolders(new[] {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory,
                    Environment.SpecialFolderOption.DoNotVerify),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory,
                    Environment.SpecialFolderOption.DoNotVerify)
            }, false);
        }

        private static List<DeskItem> ReadFolders(string[] folders, bool test)
        {
            List<DeskItem> items = new List<DeskItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Exception failure = null;
            bool readAny = false;
            foreach (string folder in folders)
            {
                if (String.IsNullOrEmpty(folder)) continue;
                FileSystemInfo[] files;
                try
                {
                    files = new DirectoryInfo(folder).GetFileSystemInfos();
                    readAny = true;
                }
                catch (Exception ex)
                {
                    if (test || !(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    failure = ex;
                    continue;
                }
                foreach (FileSystemInfo file in files)
                {
                    if ((file.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 ||
                        file.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                        !seen.Add(file.FullName)) continue;
                    bool dir = (file.Attributes & FileAttributes.Directory) != 0;
                    string name = file.Name;
                    if (!dir && (file.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) ||
                                 file.Extension.Equals(".url", StringComparison.OrdinalIgnoreCase)))
                        name = Path.GetFileNameWithoutExtension(name);
                    items.Add(MakeItem(file.FullName, name, dir, IntPtr.Zero, test));
                }
            }
            if (!readAny) throw new IOException("无法读取桌面目录。", failure);
            return items;
        }

        // 直接读取桌面视图的项目，保留回收站、此电脑等虚拟项目和系统显示名称。
        private static List<DeskItem> ReadView()
        {
            Guid windowsClass = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
            Guid topBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
            Guid browserId = typeof(IShellBrowser).GUID;
            object windows = null, desktop = null, browser = null, view = null;
            try
            {
                windows = Activator.CreateInstance(Type.GetTypeFromCLSID(windowsClass));
                object location = 0, root = null;
                int window;
                desktop = ((IShellWindows)windows).FindWindowSW(ref location, ref root,
                    8 /* 桌面 */, out window, 1 /* 需要调度接口 */);
                if (desktop == null) throw new COMException("未找到桌面窗口。");
                ((IServiceProvider)desktop).QueryService(ref topBrowser, ref browserId, out browser);
                ((IShellBrowser)browser).QueryActiveShellView(out view);
                IFolderView folder = (IFolderView)view;
                int count;
                folder.ItemCount(2 /* 全部项目 */, out count);
                List<DeskItem> items = new List<DeskItem>(count);
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < count; i++)
                {
                    IntPtr id = IntPtr.Zero;
                    try
                    {
                        // 桌面是外壳命名空间的根，因此子项目标识也可作绝对标识使用。
                        if (folder.Item(i, out id) != 0 || id == IntPtr.Zero) continue;
                        string file = ShellName(id, 0x80058000); // 文件系统路径
                        string path = file ?? ShellName(id, 0x80028000); // 系统解析名
                        if (String.IsNullOrEmpty(path) || !seen.Add(path)) continue;
                        string name = ShellName(id, 0) ?? Path.GetFileName(path);
                        items.Add(MakeItem(path, name, file == null || Directory.Exists(file), id, false));
                    }
                    finally { Marshal.FreeCoTaskMem(id); }
                }
                return items;
            }
            finally
            {
                Release(view);
                Release(browser);
                Release(desktop);
                Release(windows);
            }
        }

        private static void Release(object value)
        {
            if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
        }

        private static string ShellName(IntPtr id, uint format)
        {
            IntPtr result;
            int hr = SHGetNameFromIDList(id, format, out result);
            try { return hr < 0 ? null : Marshal.PtrToStringUni(result); }
            finally { Marshal.FreeCoTaskMem(result); }
        }

        private static DeskItem MakeItem(string path, string name, bool directory, IntPtr id, bool test)
        {
            // 不解析快捷方式的目标。两个指向同一程序的不同快捷方式也能各自分组。
            string key;
            using (SHA256 hash = SHA256.Create())
                key = Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
            return new DeskItem {
                Id = key, Name = name, Path = path, IsDirectory = directory,
                Category = directory ? "文件夹" : Category(Path.GetExtension(path).ToLowerInvariant()),
                Icon = ReadIcon(path, directory, id, test)
            };
        }

        private static string Category(string suffix)
        {
            switch (suffix)
            {
                case ".lnk": case ".url": case ".appref-ms": case ".exe": case ".msi":
                case ".msix": case ".appx": case ".cmd": case ".bat": case ".ps1":
                case ".com": case ".vbs": case ".msc": case ".cpl": case ".jar":
                    return "应用";
                case ".txt": case ".md": case ".rtf": case ".pdf": case ".epub":
                case ".doc": case ".docx": case ".docm": case ".xls": case ".xlsx":
                case ".xlsm": case ".ppt": case ".pptx": case ".pptm": case ".csv":
                case ".wps": case ".et": case ".dps": case ".odt": case ".ods":
                case ".odp": case ".html": case ".htm":
                    return "文档";
                case ".jpg": case ".jpeg": case ".png": case ".bmp": case ".gif":
                case ".webp": case ".svg": case ".ico": case ".tif": case ".tiff":
                case ".heic": case ".heif": case ".avif": case ".psd":
                    return "图片";
                case ".mp3": case ".m4a": case ".wav": case ".aac": case ".flac":
                case ".ogg": case ".wma": case ".mp4": case ".m4v": case ".mkv":
                case ".mov": case ".avi": case ".wmv": case ".webm": case ".flv":
                    return "音视频";
                default: return "其他";
            }
        }

        private const uint SHGFI_ICON = 0x100, SHGFI_PIDL = 8, SHGFI_USEFILEATTRIBUTES = 0x10;

        private static ImageSource ReadIcon(string path, bool directory, IntPtr id, bool test)
        {
            // 测试只按扩展名取系统通用图标，不加载测试文件中的代码或快捷方式。
            string generic = directory ? "folder" : "file" + Path.GetExtension(path);
            string key = test ? "test:" + generic : path;
            CachedIcon cached;
            lock (Icons)
                if (Icons.TryGetValue(key, out cached) && cached.Until > DateTime.UtcNow)
                    return cached.Image;

            ShellFileInfo info = new ShellFileInfo();
            uint size = (uint)Marshal.SizeOf(typeof(ShellFileInfo));
            if (!test)
            {
                if (id != IntPtr.Zero)
                    SHGetFileInfo(id, 0, out info, size, SHGFI_ICON | SHGFI_PIDL);
                else
                    SHGetFileInfo(path, 0, out info, size, SHGFI_ICON);
            }
            if (info.Icon == IntPtr.Zero)
                SHGetFileInfo(generic, directory ? 0x10U : 0x80U, out info, size,
                    SHGFI_ICON | SHGFI_USEFILEATTRIBUTES);
            if (info.Icon == IntPtr.Zero) return null;
            try
            {
                BitmapSource image = Imaging.CreateBitmapSourceFromHIcon(info.Icon,
                    Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                lock (Icons)
                {
                    if (Icons.Count >= 384) foreach (var stale in Icons.OrderBy(x=>x.Value.Until).Take(64).Select(x=>x.Key).ToList()) Icons.Remove(stale);
                    Icons[key] = new CachedIcon { Image = image, Until = DateTime.UtcNow.AddMinutes(2) };
                }
                return image;
            }
            finally { DestroyIcon(info.Icon); }
        }

        public static void Open(DeskItem item) { Invoke(item, null); }

        public static void OpenWith(DeskItem item) { Invoke(item,"openas"); }
        public static void Properties(DeskItem item) { Invoke(item, "properties"); }

        public static void Reveal(DeskItem item)
        {
            IntPtr id = Parse(item);
            try { Marshal.ThrowExceptionForHR(SHOpenFolderAndSelectItems(id, 0, IntPtr.Zero, 0)); }
            finally { Marshal.FreeCoTaskMem(id); }
        }

        internal static IntPtr Parse(DeskItem item)
        {
            if (item == null || String.IsNullOrEmpty(item.Path))
                throw new ArgumentException("没有选中桌面项目。");
            IntPtr id;
            uint attributes;
            Marshal.ThrowExceptionForHR(SHParseDisplayName(item.Path, IntPtr.Zero, out id, 0, out attributes));
            return id;
        }

        private static void Invoke(DeskItem item, string verb)
        {
            IntPtr id = Parse(item);
            try
            {
                // 使用系统项目标识和默认动作，路径不交给命令解释器。
                ShellExecuteInfo info = new ShellExecuteInfo();
                info.Size = Marshal.SizeOf(typeof(ShellExecuteInfo));
                info.Mask = 0x0000000C | 0x00000400; // 调用外壳菜单，错误由调用者提示
                info.ItemId = id;
                info.Verb = verb;
                info.Show = 1;
                if (!ShellExecuteEx(ref info)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally { Marshal.FreeCoTaskMem(id); }
        }

        // 仅声明需要的接口前缀，未调用的方法仍须按系统虚表顺序占位。
        [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IShellWindows
        {
            void Count(); void Item(); void NewEnum(); void Register(); void RegisterPending();
            void Revoke(); void OnNavigate(); void OnActivated();
            [return: MarshalAs(UnmanagedType.IDispatch)]
            object FindWindowSW(ref object location, ref object root, int windowClass, out int window, int options);
        }

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProvider
        {
            void QueryService(ref Guid service, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object value);
        }

        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellBrowser
        {
            void GetWindow(); void ContextSensitiveHelp(); void InsertMenusSB(); void SetMenuSB();
            void RemoveMenusSB(); void SetStatusTextSB(); void EnableModelessSB(); void TranslateAcceleratorSB();
            void BrowseObject(); void GetViewStateStream(); void GetControlWindow(); void SendControlMsg();
            void QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object view);
        }

        [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFolderView
        {
            void GetCurrentViewMode(); void SetCurrentViewMode(); void GetFolder();
            [PreserveSig] int Item(int index, out IntPtr id);
            void ItemCount(uint flags, out int count);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShellFileInfo
        {
            public IntPtr Icon;
            public int Index;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShellExecuteInfo
        {
            public int Size;
            public uint Mask;
            public IntPtr Window;
            public string Verb, File, Parameters, Directory;
            public int Show;
            public IntPtr Instance, ItemId;
            public string ClassName;
            public IntPtr ClassKey;
            public uint HotKey;
            public IntPtr Icon, Process;
        }

        [DllImport("shell32.dll")]
        private static extern int SHGetNameFromIDList(IntPtr id, uint format, out IntPtr result);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr id, uint mask, out uint attributes);
        [DllImport("shell32.dll")]
        private static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr items, uint flags);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW", ExactSpelling = true)]
        private static extern IntPtr SHGetFileInfo(string path, uint attributes, out ShellFileInfo info, uint size, uint flags);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfoW", ExactSpelling = true)]
        private static extern IntPtr SHGetFileInfo(IntPtr id, uint attributes, out ShellFileInfo info, uint size, uint flags);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ShellExecuteEx(ref ShellExecuteInfo info);
        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);
    }
}

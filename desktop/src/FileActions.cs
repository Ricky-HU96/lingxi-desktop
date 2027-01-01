using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace LingxiDesk
{
    internal static class FileActions
    {
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct Operation
        {
            public IntPtr owner;
            public uint action;
            public string from,to;
            public ushort flags;
            public int aborted;
            public IntPtr mapping,title;
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern int SHFileOperation(ref Operation op);
        internal static bool Real(string p)
        {
            return !String.IsNullOrEmpty(p) && p.Length>3 && (p[1]==':' && p[2]=='\\' || p.StartsWith(@"\\",StringComparison.Ordinal) && !p.StartsWith(@"\\.\") && !p.StartsWith(@"\\?\")) && p.IndexOfAny(Path.GetInvalidPathChars())<0 && !p.Contains("*") && !p.Contains("?");
        }
        internal static bool Link(string p) { return p.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase); }
        internal static string Target(string p)
        {
            if (!Link(p)) return p;
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            return shell.CreateShortcut(p).TargetPath;
        }
        internal static bool Exists(string file) { return File.Exists(file) || Directory.Exists(file); }
        internal static bool Equal(string a,string b) { return String.Equals(a,b,StringComparison.OrdinalIgnoreCase); }
        internal static bool Inside(string folder,string source)
        {
            return (Path.GetFullPath(folder).TrimEnd('\\')+"\\").StartsWith(Path.GetFullPath(source).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);
        }
        internal static string Unique(string folder,string name)
        {
            string path=Path.Combine(folder,name);
            for (int i=2;Exists(path);i++)
                path=Path.Combine(folder,Path.GetFileNameWithoutExtension(name)+" ("+i+")"+Path.GetExtension(name));
            return path;
        }
        internal static void Shortcut(string source,string dest)
        {
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
            dynamic link=shell.CreateShortcut(dest);
            link.TargetPath=source;
            link.WorkingDirectory=Path.GetDirectoryName(source);
            link.Save();
        }
        // 系统负责冲突、进度、取消与回收站提示。只把明确选择的绝对路径交给系统。
        internal static bool Run(Window window,uint action,string[] paths,string dest)
        {
            if (paths.Length==0 || paths.Any(p=>!Real(p) || !Exists(p))) throw new IOException("源项目已经变化，请刷新后重试。");
            if (action!=3 && !Real(dest) && !(action<=2 && !String.IsNullOrEmpty(dest) && Path.GetPathRoot(dest)==dest && Directory.Exists(dest))) throw new IOException("无效的目标路径。");
            var op=new Operation { owner=window==null ? IntPtr.Zero : new WindowInteropHelper(window).Handle,
                action=action,from=String.Join("\0",paths)+"\0\0",to=dest==null ? null : dest+"\0\0",flags=(ushort)(action==3 ? 0x4040 : 0x40) };
            int code=SHFileOperation(ref op);
            if (op.aborted!=0) return false;
            if (code!=0) throw new IOException("系统未完成文件操作，已刷新实际结果。错误码 "+code);
            return true;
        }
        internal static bool LegalName(string name)
        {
            string root=name.Split('.')[0].TrimEnd().ToUpperInvariant();
            return !String.IsNullOrWhiteSpace(name) && name.Length<=240 && name.IndexOfAny(Path.GetInvalidFileNameChars())<0 &&
                !name.EndsWith(".") && !name.EndsWith(" ") && !System.Text.RegularExpressions.Regex.IsMatch(root,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$");
        }
        static void AddZip(ZipArchive zip,string source,string name)
        {
            if ((File.GetAttributes(source)&FileAttributes.ReparsePoint)!=0) throw new IOException("请单独处理符号链接和联机占位文件。");
            if (File.Exists(source)) { zip.CreateEntryFromFile(source,name); return; }
            zip.CreateEntry(name+"/");
            foreach(string part in Directory.EnumerateFileSystemEntries(source)) AddZip(zip,part,name+"/"+Path.GetFileName(part));
        }
        internal static void Archive(string[] paths,string target,bool unpack)
        {
            if (!unpack)
            {
                using(var zip=ZipFile.Open(target,ZipArchiveMode.Create))
                    foreach(var p in paths) AddZip(zip,p,Path.GetFileName(p));
                return;
            }
            using(var zip=ZipFile.OpenRead(paths[0]))
            {
                foreach(var e in zip.Entries)
                {
                    if (e.FullName.Contains(":") || Path.IsPathRooted(e.FullName) || e.FullName.Replace('\\','/').Split('/').Any(s=>s!="" && !LegalName(s)))
                        throw new IOException("压缩包包含不安全的路径。");
                }
            }
            ZipFile.ExtractToDirectory(paths[0],target);
        }
    }

    internal sealed partial class DeskController
    {
        internal readonly DeskPreferences Pref;
        readonly Dictionary<string,string> arrivals=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal string DesktopDir { get { return TestFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); } }
        void PlaceArrivals(List<DeskItem> list)
        {
            foreach(var item in list)
            {
                string key;
                if (item.Path==null || !arrivals.TryGetValue(item.Path,out key)) continue;
                if (Model.Find(key)!=null) Model.Move(item.Id,key,null);
                arrivals.Remove(item.Path);
            }
        }
        void Arrived(string path,Zone zone)
        {
            if (zone!=null && FileActions.Equal(Path.GetDirectoryName(path),DesktopDir)) arrivals[path]=zone.Key;
        }
        internal void FileTry(Action act)
        {
            try { act(); }
            catch(Exception ex) { View.Notice("未完成操作。\n"+ex.Message); }
        }
        internal bool TransferFiles(string[] paths,string folder,DragDropEffects how,Zone zone,Window owner)
        {
            if (paths==null || paths.Length==0 || how==DragDropEffects.None) return false;
            if (!Directory.Exists(folder)) throw new IOException("目标文件夹不存在或无法访问。");
            if (paths.Any(p=>!FileActions.Real(p) || !FileActions.Exists(p) || FileActions.Inside(folder,p)))
                throw new IOException("无法把文件夹放进自身或子目录，请检查目标。");
            if (how==DragDropEffects.Move && paths.Any(p=>FileActions.Equal(folder,Path.GetDirectoryName(p)))) throw new IOException("项目已位于目标目录。");
            var moves=how==DragDropEffects.Move ? paths.Select(p=>MoveHistory.Remember(p,Path.Combine(folder,Path.GetFileName(p)))).Where(m=>m!=null).ToArray() : null;
            try
            {
                if (how==DragDropEffects.Link)
                {
                    foreach(var p in paths)
                    {
                        string target=FileActions.Unique(folder,(FileActions.Link(p) ? Path.GetFileNameWithoutExtension(p) : Path.GetFileName(p))+".lnk");
                        if (FileActions.Link(p)) File.Copy(p,target); else FileActions.Shortcut(p,target);
                        Arrived(target,zone);
                    }
                    return true;
                }
                bool done=true;
                foreach(var group in paths.GroupBy(p=>FileActions.Equal(Path.GetDirectoryName(p),folder)))
                {
                    if (group.Key)
                    {
                        foreach(string p in group)
                        {
                            var target=FileActions.Unique(folder,Path.GetFileName(p));
                            if (!FileActions.Run(owner,2,new[]{p},target)) { done=false; break; }
                            Arrived(target,zone);
                        }
                    }
                    else
                    {
                        done=FileActions.Run(owner,how==DragDropEffects.Move ? 1u : 2u,group.ToArray(),folder);
                        if (done) foreach(string p in group)
                        {
                            var target=Path.Combine(folder,Path.GetFileName(p));
                            if (FileActions.Exists(target)) Arrived(target,zone);
                        }
                    }
                    if (!done) break;
                }
                return done;
            }
            finally {
                if (moves!=null) {
                    lastMove.Clear();
                    lastMove.AddRange(moves.Where(m=>m.CanRestore()));
                }
                Read(true);
            }
        }
        static void CopyFiles(string[] paths,bool cut)
        {
            var data=new DataObject(DataFormats.FileDrop,paths);
            data.SetData("Preferred DropEffect",new MemoryStream(BitConverter.GetBytes(cut ? 2 : 1)));
            Clipboard.SetDataObject(data,true);
        }
        void PasteTo(Zone z,Window owner,string folder=null,bool link=false)
        {
            var paths=Clipboard.GetFileDropList().Cast<string>().ToArray();
            if (paths.Length==0) return;
            var bytes=Clipboard.GetData("Preferred DropEffect") as MemoryStream;
            bool cut=!link && bytes!=null && bytes.Length>=4 && BitConverter.ToInt32(bytes.ToArray(),0)==2;
            if (folder==null && DesktopPaths(paths)!=null && cut) { MoveItems(DesktopPaths(paths),z.Key,null); return; }
            var op=link ? DragDropEffects.Link : cut ? DragDropEffects.Move : DragDropEffects.Copy;
            TransferFiles(paths,folder??DesktopDir,op,folder==null ? z : null,owner);
        }
        void ChangeName(string p,Window owner)
        {
            var old=Path.GetFileName(p);
            var name=View.Input(owner,"重命名",old,n=>!FileActions.LegalName(n) || (!FileActions.Equal(n,old) && FileActions.Exists(Path.Combine(Path.GetDirectoryName(p),n))),240);
            if (name==null || name==old) return;
            var target=Path.Combine(Path.GetDirectoryName(p),name);
            var rename=MoveHistory.Remember(p,target);
            if (FileActions.Run(owner,4,new[]{p},target)) {
                renames[target]=p; lastMove.Clear();
                if (rename!=null && rename.CanRestore()) lastMove.Add(rename);
            }
            Read(true);
        }
        void DeleteFiles(string[] paths,Window owner)
        {
            bool removable=paths.Any(p=>p.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(p)).DriveType!=DriveType.Fixed);
            if ((Pref.ConfirmDelete || removable) && !View.Confirm(owner,"删除选中的 "+paths.Length+" 个磁盘项目？快捷方式只删除链接。回收站不可用时文件可能被永久删除。","删除文件","继续")) return;
            FileActions.Run(owner,3,paths,null); Read(true);
        }
        async void Compress(string[] paths,bool unpack,Zone z)
        {
            string target=FileActions.Unique(DesktopDir,Path.GetFileNameWithoutExtension(paths[0])+(unpack ? " 解压" : ".zip"));
            try {
                await Task.Run(()=>FileActions.Archive(paths,target,unpack));
                if (!disposed) Arrived(target,z);
            }
            catch(Exception ex) { View.Notice("压缩操作未完成，请检查目标目录。\n"+ex.Message); }
            finally { if (!disposed) Read(true); }
        }
        void FileCommands(ContextMenu menu,string[] ids,Zone z,Window owner)
        {
            if (!Pref.CommonMenu || ids.Length==0) return;
            var paths=ids.Select(i=>Items[i].Path).ToArray();
            if (!paths.All(FileActions.Real)) return;
            var path=paths[0];
            bool single=paths.Length==1;
            Action<string,string,Action> add=(title,key,act)=>View.Menu(menu,title,delegate { FileTry(act); }).InputGestureText=key;
            string folder=null;
            if (single)
            {
                bool link=FileActions.Link(path);
                string target=path;
                if(link) { try { target=FileActions.Target(path); } catch { target=null; } }
                bool valid=FileActions.Real(target);
                bool exe=valid && FileActions.Equal(Path.GetExtension(target),".exe");
                if (valid && (link ? Directory.Exists(target) : Items[ids[0]].IsDirectory)) folder=target;
                if (exe) add("以管理员身份运行","",delegate {
                    if (link && !FileActions.Equal(FileActions.Target(path),target)) throw new IOException("快捷方式已更改，请重新选择。");
                    Process.Start(new ProcessStartInfo(path) { UseShellExecute=true,Verb="runas" });
                });
                if (link && valid) add("打开快捷方式目标位置","",delegate { DeskItems.Reveal(new DeskItem { Path=target }); });
                if (valid && folder==null && !exe && (!link || File.Exists(target))) add("打开方式…","",delegate { DeskItems.OpenWith(new DeskItem { Path=target }); });
                if (folder!=null) add("粘贴到此文件夹","Ctrl+V",delegate { PasteTo(z,owner,folder); });
            }
            menu.Items.Add(new Separator());
            if (!SystemParameters.HighContrast) FileBar(menu,z,owner,paths,folder);
            else {
                add("剪切","Ctrl+X",delegate { CopyFiles(paths,true); });
                add("复制","Ctrl+C",delegate { CopyFiles(paths,false); });
                if(single) add("重命名","F2",delegate { ChangeName(path,owner); });
                add("删除","Delete",delegate { DeleteFiles(paths,owner); });
            }
            add("复制路径","Ctrl+Shift+C",delegate { Clipboard.SetText(String.Join(Environment.NewLine,paths)); });
            add("创建快捷方式","",delegate { TransferFiles(paths,DesktopDir,DragDropEffects.Link,z,owner); });
            add("压缩为 ZIP 文件","",delegate { Compress(paths,false,z); });
            if (single && FileActions.Equal(Path.GetExtension(path),".zip")) add("解压到新文件夹","",delegate { Compress(paths,true,z); });
            var send=View.Menu(menu,"发送到",null);
            View.Menu(send,"桌面快捷方式",delegate { FileTry(delegate { TransferFiles(paths,DesktopDir,DragDropEffects.Link,z,owner); }); });
            View.Menu(send,"选择文件夹…",delegate { FileTry(delegate {
                using(var dialog=new System.Windows.Forms.FolderBrowserDialog())
                    if (dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK) TransferFiles(paths,dialog.SelectedPath,DragDropEffects.Copy,null,owner);
            }); });
            UndoFileMenu(menu,owner);
            menu.Items.Add(new Separator());
        }
        internal ContextMenu BlankMenu(Zone z,Window owner)
        {
            var menu=new ContextMenu();
            var add=View.Menu(menu,"新建",null);
            foreach(string ext in new[]{"",".txt"})
            {
                View.Menu(add,ext=="" ? "文件夹" : "文本文档",delegate { FileTry(delegate {
                    string name=View.Input(owner,"新建",ext=="" ? "新建文件夹" : "新建文本文档",n=>!FileActions.LegalName(n) || FileActions.Exists(Path.Combine(DesktopDir,n+ext)),180);
                    if (name==null) return;
                    string path=Path.Combine(DesktopDir,name+ext);
                    if (ext=="") Directory.CreateDirectory(path); else File.Open(path,FileMode.CreateNew).Dispose();
                    Arrived(path,z); Read(true);
                }); });
            }
            View.Menu(menu,"粘贴",delegate { FileTry(delegate { PasteTo(z,owner); }); }).InputGestureText="Ctrl+V";
            View.Menu(menu,"粘贴快捷方式",delegate { FileTry(delegate { PasteTo(z,owner,null,true); }); });
            View.Menu(menu,"刷新",delegate { Read(true); }).InputGestureText="F5";
            UndoFileMenu(menu,owner);
            var sort=View.Menu(menu,"排序方式",null);
            foreach(var key in new[]{"名称","类型","修改时间"})
                View.Menu(sort,key,delegate { FileTry(delegate {
                    var all=In(z);
                    var sorted=key=="名称" ? all.OrderBy(i=>i.Name) : key=="类型" ? all.OrderBy(i=>i.Category).ThenBy(i=>i.Name) : all.OrderByDescending(i=>File.GetLastWriteTime(i.Path));
                    var batch=sorted.Select(i=>i.Id).ToArray(); Change(delegate { Model.MoveMany(batch,z.Key,null); });
                }); });
            View.Menu(menu,"全选本区图标",delegate { SelectGroup(z); });
            FitMenu(menu,z);
            View.Menu(menu,"分区设置…",delegate { View.Popup(owner,ZoneMenu(z,owner)); });
            View.Menu(menu,"打开桌面文件夹",delegate { FileTry(delegate { Process.Start(new ProcessStartInfo(DesktopDir){ UseShellExecute=true }); }); });
            return menu;
        }
        internal void FileKey(Zone z,DeskItem item,KeyEventArgs e,Window owner)
        {
            var mods=Keyboard.Modifiers; var key=e.Key==Key.System ? e.SystemKey : e.Key;
            if (key==Key.F5) { Read(true); e.Handled=true; return; }
            if (key==Key.V && mods==ModifierKeys.Control) {
                FileTry(delegate {
                    string to=item==null ? null : item.IsDirectory ? item.Path : FileActions.Real(item.Path) && FileActions.Link(item.Path) ? FileActions.Target(item.Path) : null;
                    PasteTo(z,owner,Directory.Exists(to) ? to : null);
                }); e.Handled=true; return;
            }
            if (item==null) return;
            if (mods==ModifierKeys.Alt && key==Key.Enter) { e.Handled=true; RunItem(item,DeskItems.Properties); return; }
            var batch=PickedFor(item.Id).Select(x=>Items[x].Path).ToArray();
            if (!batch.All(FileActions.Real)) return;
            Action act=null;
            if (key==Key.C && mods==(ModifierKeys.Control|ModifierKeys.Shift)) act=()=>Clipboard.SetText(String.Join(Environment.NewLine,batch));
            if ((key==Key.C || key==Key.X) && mods==ModifierKeys.Control) act=()=>CopyFiles(batch,key==Key.X);
            if (key==Key.F2 && batch.Length==1) act=()=>ChangeName(batch[0],owner);
            if (key==Key.Delete && mods==ModifierKeys.None) act=()=>DeleteFiles(batch,owner);
            if (act!=null) { e.Handled=true; FileTry(act); }
        }
    }
}

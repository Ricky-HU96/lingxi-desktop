using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace LingxiDesk
{
    // 仅索引文件名、路径和目录时间。磁盘读写与变更核对都在后台进行。
    internal sealed partial class LocalIndex : IDisposable
    {
        sealed class Folder
        {
            internal string Path;
            internal string[] Names;
            internal int DirectoryCount;
            internal long Stamp;
        }
        readonly object gate=new object();
        Dictionary<string,Folder> map=new Dictionary<string,Folder>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> changed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<FileSystemWatcher> watchers=new List<FileSystemWatcher>();
        readonly string isolated;
        readonly AutoResetEvent signal=new AutoResetEvent(false);
        volatile bool stopped,building=true;
        bool started;
        volatile bool rebuild;
        Thread worker;
        string[] drives;
        internal LocalIndex(string folder,string cache)
        {
            isolated=folder;
            cacheDir=cache;
        }

        string[] Roots()
        {
            if (isolated!=null) return new [] { isolated };
            var roots=new List<string>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if ((drive.DriveType==DriveType.Fixed || drive.DriveType==DriveType.Removable) && drive.IsReady)
                        roots.Add(drive.RootDirectory.FullName);
                }
                catch (Exception) { /* 驱动器正在离线。 */ }
            }
            return roots.ToArray();
        }

        void Changed(string path)
        {
            lock (gate)
            {
                if (stopped) return;
                if (IsCache(path)) return;
                string parent=Path.GetDirectoryName(path);
                if (parent!=null) changed.Add(parent);
                signal.Set();
            }
        }

        void Watch(string root)
        {
            try
            {
                var watch=new FileSystemWatcher(root) { IncludeSubdirectories=true,
                    NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName, InternalBufferSize=32768 };
                watchers.Add(watch);
                watch.Created+=delegate(object unused,FileSystemEventArgs e) { Changed(e.FullPath); };
                watch.Deleted+=delegate(object unused,FileSystemEventArgs e) { Changed(e.FullPath); };
                watch.Renamed+=delegate(object unused,RenamedEventArgs e) { Changed(e.OldFullPath); Changed(e.FullPath); };
                watch.Error+=delegate { lock (gate) { if (!stopped) { rebuild=true; signal.Set(); } } };
                watch.EnableRaisingEvents=true;
            }
            catch (Exception) { /* 对不支持通知的卷仍保留可读目录的结果。 */ }
        }

        bool IsCache(string path)
        {
            return path.Equals(cacheDir,StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(cacheDir+"\\",StringComparison.OrdinalIgnoreCase);
        }

        // 用目录树移除失效分支，避免每删除一个目录就遍历整个索引。
        void RemoveBranch(string path)
        {
            var pending=new Stack<string>();
            pending.Push(path);
            while (pending.Count>0)
            {
                string key=pending.Pop();
                Folder old;
                lock (gate)
                {
                    if (!map.TryGetValue(key,out old)) continue;
                    map.Remove(key);
                }
                dirty.Add(key);
                for (int i=0;i<old.DirectoryCount;i++) pending.Push(Path.Combine(key,old.Names[i]));
            }
        }

        void Scan(IEnumerable<string> paths,bool verify)
        {
            var queue=new Queue<string>(paths);
            var checkpoint=System.Diagnostics.Stopwatch.StartNew();
            var seen=verify ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
            while (!stopped && queue.Count!=0)
            {
                if (rebuild) return;
                if (verify && dirty.Count>0 && checkpoint.ElapsedMilliseconds>=30000)
                {
                    SaveCache();
                    checkpoint.Restart();
                }
                string dir=queue.Dequeue();
                if (IsCache(dir) || (verify && !seen.Add(dir))) continue;
                Folder prior;
                lock (gate) map.TryGetValue(dir,out prior);
                try
                {
                    var info=new DirectoryInfo(dir);
                    if (!info.Exists || (info.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)
                    {
                        if (prior!=null) RemoveBranch(dir);
                        continue;
                    }
                    // 文件的新增、删除、改名会改变直接父目录的时间。子目录仍需逐级核对。
                    long stamp=info.LastWriteTimeUtc.Ticks;
                    if (verify && prior!=null && prior.Path==dir && stamp>0 && prior.Stamp==stamp)
                    {
                        Reused++;
                        for (int i=0;i<prior.DirectoryCount;i++) queue.Enqueue(Path.Combine(dir,prior.Names[i]));
                        continue;
                    }
                    var folders=new List<string>();
                    var files=new List<string>();
                    var children=new List<string>();
                    Scanned++;
                    foreach (var item in info.EnumerateFileSystemInfos())
                    {
                        if (stopped || rebuild) return;
                        if ((item.Attributes&FileAttributes.Directory)==0) files.Add(item.Name);
                        else if (!IsCache(item.FullName))
                        {
                            folders.Add(item.Name);
                            if ((item.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0)
                                children.Add(item.FullName);
                        }
                    }
                    if (prior!=null && !verify)
                    {
                        var now=new HashSet<string>(children,StringComparer.Ordinal);
                        for (int i=0;i<prior.DirectoryCount;i++)
                        {
                            string old=Path.Combine(dir,prior.Names[i]);
                            if (!now.Contains(old)) RemoveBranch(old);
                        }
                    }
                    var entry=new Folder { Path=dir,Stamp=stamp,DirectoryCount=folders.Count,Names=folders.Concat(files).ToArray() };
                    lock (gate)
                    {
                        map[dir]=entry;
                        foreach (string child in children)
                            if (verify || !map.ContainsKey(child)) queue.Enqueue(child);
                    }
                    dirty.Add(dir);
                }
                catch (Exception e)
                {
                    if (!(e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException ||
                        e is ArgumentException || e is NotSupportedException)) throw;
                    if (prior!=null) RemoveBranch(dir);
                }
            }
            if (verify && !stopped && !rebuild)
            {
                foreach (string path in map.Keys.Where(k=>!seen.Contains(k)).ToArray()) RemoveBranch(path);
            }
        }

        internal bool Busy { get { return building; } }

        internal string Summary
        {
            get
            {
                lock (gate)
                {
                    if (SaveFailed) return "索引未能保存，请检查本机可用空间和目录权限。";
                    if (building && Restored) return "正在核对变化，已复用 "+Reused.ToString("N0")+" 个目录。";
                    if (building) return "正在准备索引，已读取 "+map.Count.ToString("N0")+" 个目录。";
                    return "索引就绪 · "+map.Count.ToString("N0")+" 个目录"+
                        (Restored ? " · 启动时复用 "+Reused.ToString("N0")+" 个" : "");
                }
            }
        }

        internal void Start()
        {
            lock (gate)
            {
                if (started || stopped) return;
                started=true;
                worker=new Thread(Run) { IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="本机名称索引" };
                worker.Start();
            }
        }

        internal void Rebuild()
        {
            lock (gate)
            {
                if (stopped) return;
                building=true;
                rebuild=true;
                signal.Set();
            }
            Start();
        }

        void Run()
        {
            try
            {
                while (!stopped)
                {
                    building=true;
                    foreach (var w in watchers) w.Dispose();
                    watchers.Clear();
                    drives=Roots();
                    IdentifyDrives();
                    Scanned=0; Reused=0;
                    bool force;
                    lock (gate)
                    {
                        force=rebuild;
                        rebuild=false;
                        changed.Clear();
                    }
                    foreach (string root in drives) Watch(root);
                    if (!force) LoadCache();
                    else
                    {
                        Restored=false;
                        dirty.Clear();
                        compact=true;
                        lock (gate) map.Clear();
                    }
                    if (stopped) return;
                    Scan(drives,true);
                    if (rebuild) continue;
                    // 初次扫描中途退出也可继续使用已完成的目录，未扫描的分支下次补齐。
                    if (stopped && Restored) return;
                    SaveCache();
                    if (rebuild) continue;
                    building=false;
                    var saved=System.Diagnostics.Stopwatch.StartNew();
                    while (!stopped)
                    {
                        signal.WaitOne(12000);
                        if (stopped || rebuild) break;
                        if (!drives.SequenceEqual(Roots())) break;
                        Thread.Sleep(150);
                        string[] work;
                        lock (gate)
                        {
                            work=changed.Where(map.ContainsKey).ToArray();
                            changed.Clear();
                        }
                        if (work.Length>0) Scan(work,false);
                        if (saved.ElapsedMilliseconds>=10000)
                        {
                            SaveCache();
                            saved.Restart();
                        }
                    }
                    if (!rebuild) SaveCache();
                }
            }
            catch (Exception) { SaveFailed=true; }
            finally
            {
                building=false;
                foreach (var w in watchers) w.Dispose();
                lock (gate) { stopped=true; signal.Dispose(); }
            }
        }

        // 匹配通配符，避免将用户关键词作为正则表达式执行。
        static bool Glob(string value,string pattern)
        {
            int p=0,i=0,star=-1,retry=0;
            while (i<value.Length)
            {
                if (p<pattern.Length && pattern[p]=='*') { star=p++; retry=i; }
                else if (p<pattern.Length && (pattern[p]=='?' || Char.ToUpperInvariant(pattern[p])==Char.ToUpperInvariant(value[i]))) { p++; i++; }
                else if (star>=0) { p=star+1; i=++retry; }
                else return false;
            }
            while (p<pattern.Length && pattern[p]=='*') p++;
            return p==pattern.Length;
        }

        static Func<string,string,bool,bool> Term(string part)
        {
            bool invert=part.StartsWith("!");
            string word=(invert ? part.Substring(1) : part).Replace("\"","").Replace('/','\\');
            Func<string,string,bool,bool> test;
            if (word.Equals("folder:",StringComparison.OrdinalIgnoreCase)) test=(d,n,f)=>f;
            else if (word.Equals("file:",StringComparison.OrdinalIgnoreCase)) test=(d,n,f)=>!f;
            else if (word.StartsWith("ext:",StringComparison.OrdinalIgnoreCase))
            {
                string[] extensions=word.Substring(4).Split(';').Select(s=>"."+s.TrimStart('.')).ToArray();
                test=(d,n,f)=>!f && extensions.Any(s=>n.EndsWith(s,StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                bool full=word.Contains("\\") || word.Contains(":");
                bool wildcard=word.Contains("*") || word.Contains("?");
                test=delegate(string d,string n,bool f) {
                    string value=full ? Path.Combine(d,n) : n;
                    return wildcard ? Glob(value,word) : value.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0;
                };
            }
            if (!invert) return test;
            return (d,n,f)=>!test(d,n,f);
        }

        internal NamePage Find(string text,int offset,CancellationToken cancel)
        {
            var terms=Regex.Matches(text,"(?:\"[^\"]*\"|[^\\s\"]+)+").Cast<Match>().Select(m=>Term(m.Value)).ToArray();
            var page=new NamePage();
            Start();
            Folder[] snapshot;
            lock (gate)
            {
                page.Building=building;
                snapshot=map.Values.ToArray();
            }
            foreach (var row in snapshot)
            {
                cancel.ThrowIfCancellationRequested();
                for (int i=0;i<row.Names.Length;i++)
                {
                    if ((i&255)==0) cancel.ThrowIfCancellationRequested();
                    string name=row.Names[i];
                    bool directory=i<row.DirectoryCount,match=true;
                    foreach (var filter in terms) if (!filter(row.Path,name,directory)) { match=false; break; }
                    if (!match || page.Total++<offset || page.Items.Count>=NamePage.Limit) continue;
                    page.Items.Add(new DeskItem { Name=name,Path=Path.Combine(row.Path,name),IsDirectory=directory });
                }
            }
            return page;
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (stopped) return;
                stopped=true;
                if (started) signal.Set(); else signal.Dispose();
            }
            // 正常退出时等待最近的目录变更落盘，上限避免慢盘阻塞关闭。
            if (worker!=null) worker.Join(1500);
        }
    }
}

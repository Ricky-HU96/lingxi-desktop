using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace LingxiDesk
{
    // 未使用外部索引时，第一次输入后才枚举本机文件名。索引不读取正文、不落盘。
    internal sealed class LocalIndex : IDisposable
    {
        sealed class Folder
        {
            internal string Path;
            internal string[] Names;
            internal int DirectoryCount;
        }
        readonly object gate=new object();
        readonly Dictionary<string,Folder> map=new Dictionary<string,Folder>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> changed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly List<FileSystemWatcher> watchers=new List<FileSystemWatcher>();
        readonly string isolated;
        readonly AutoResetEvent signal=new AutoResetEvent(false);
        volatile bool stopped,building=true;
        bool started,rebuild;
        string[] drives;
        internal LocalIndex(string folder) { isolated=folder; }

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

        void Scan(IEnumerable<string> paths)
        {
            var queue=new Queue<string>(paths);
            while (!stopped && queue.Count!=0)
            {
                string dir=queue.Dequeue();
                Folder prior;
                lock (gate) map.TryGetValue(dir,out prior);
                var folders=new List<string>();
                var files=new List<string>();
                var children=new List<string>();
                try
                {
                    var info=new DirectoryInfo(dir);
                    if ((info.Attributes&FileAttributes.ReparsePoint)!=0) continue;
                    foreach (var item in info.EnumerateFileSystemInfos())
                    {
                        if (stopped) return;
                        if ((item.Attributes&FileAttributes.Directory)==0) files.Add(item.Name);
                        else
                        {
                            folders.Add(item.Name);
                            if ((item.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))==0)
                                children.Add(item.FullName);
                        }
                    }
                }
                catch (Exception e)
                {
                    if (!(e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException ||
                        e is ArgumentException || e is NotSupportedException)) throw;
                }
                if (prior!=null)
                {
                    var now=new HashSet<string>(folders,StringComparer.OrdinalIgnoreCase);
                    foreach (string old in prior.Names.Take(prior.DirectoryCount).Where(n=>!now.Contains(n)))
                    {
                        string removed=Path.Combine(dir,old);
                        lock (gate)
                        {
                            foreach (string key in map.Keys.Where(k=>k.Equals(removed,StringComparison.OrdinalIgnoreCase) ||
                                k.StartsWith(removed+"\\",StringComparison.OrdinalIgnoreCase)).ToList()) map.Remove(key);
                        }
                    }
                }
                var entry=new Folder { Path=dir,DirectoryCount=folders.Count,Names=folders.Concat(files).ToArray() };
                lock (gate)
                {
                    map[dir]=entry;
                    foreach (string child in children)
                        if (!map.ContainsKey(child)) queue.Enqueue(child);
                }
            }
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
                    lock (gate) { map.Clear(); changed.Clear(); rebuild=false; }
                    foreach (string root in drives) Watch(root);
                    Scan(drives);
                    building=false;
                    while (!stopped)
                    {
                        signal.WaitOne(12000);
                        if (stopped) return;
                        if (!drives.SequenceEqual(Roots())) break;
                        Thread.Sleep(150);
                        string[] work;
                        lock (gate)
                        {
                            if (rebuild) break;
                            work=changed.Where(map.ContainsKey).ToArray();
                            changed.Clear();
                        }
                        if (work.Length>0) Scan(work);
                    }
                }
            }
            catch (Exception) { /* 卷被移除时仍可查询已经完成的部分。 */ }
            finally
            {
                building=false;
                foreach (var w in watchers) w.Dispose();
                lock (gate) { stopped=true; map.Clear(); signal.Dispose(); }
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
            Folder[] snapshot;
            var page=new NamePage();
            lock (gate)
            {
                if (!started && !stopped)
                {
                    started=true;
                    new Thread(Run) { IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="本机名称索引" }.Start();
                }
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
        }
    }

    internal sealed partial class DeskController
    {
        LocalIndex names;
        internal LocalIndex Names { get { return names ?? (names=new LocalIndex(TestFolder)); } }
    }
}

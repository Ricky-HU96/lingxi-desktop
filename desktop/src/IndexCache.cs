using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace LingxiDesk
{
    // 由索引线程独占读写。首次写完整快照，以后只追加发生变化的目录和删除标记。
    internal sealed partial class LocalIndex
    {
        const int CacheVersion=0x4C580001;
        const int MaxBlock=64*1024*1024;
        readonly string cacheDir;
        readonly HashSet<string> dirty=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,uint> volumes=new Dictionary<string,uint>(StringComparer.OrdinalIgnoreCase);
        long cacheLength;
        long recorded;
        bool compact;
        internal volatile bool Restored,SaveFailed;
        internal int Scanned,Reused;
        internal static string CachePath(string folder) { return Path.Combine(folder,"names.bin"); }

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern bool GetVolumeInformation(string root,IntPtr label,int length,out uint serial,
            out uint component,out uint flags,IntPtr format,int formatLength);

        void IdentifyDrives()
        {
            volumes.Clear();
            foreach (string root in drives)
            {
                uint serial=0,component,flags;
                // 盘符复用时不显示上一次接入的磁盘内容。无法确认卷标识时只在内存中使用。
                if (isolated!=null || GetVolumeInformation(root,IntPtr.Zero,0,out serial,out component,out flags,IntPtr.Zero,0))
                    volumes.Add(root,serial);
            }
        }

        string Volume(string path)
        {
            if (isolated==null) return Path.GetPathRoot(path);
            return path.Equals(isolated,StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(isolated+"\\",StringComparison.OrdinalIgnoreCase) ? isolated : "";
        }

        static void WriteBlock(BinaryWriter output,MemoryStream buffer,SHA256 sha)
        {
            if (buffer.Length==0) return;
            int length=checked((int)buffer.Length);
            if (length>MaxBlock) throw new InvalidDataException();
            byte[] data=buffer.GetBuffer();
            output.Write(length);
            output.Write(sha.ComputeHash(data,0,length));
            output.Write(data,0,length);
            buffer.SetLength(0);
        }

        void WriteRows(BinaryWriter output,IEnumerable<string> paths,List<PendingRow> commit)
        {
            using (var cursor=new Cursor(this,false))
            using (var buffer=new MemoryStream())
            using (var data=new BinaryWriter(buffer,Encoding.UTF8,true))
            using (var sha=SHA256.Create())
            {
                Block block=null;
                foreach (string path in paths)
                {
                    recorded++;
                    uint serial;
                    if (!volumes.TryGetValue(Volume(path),out serial)) continue;
                    if (block==null) block=new Block { Start=output.BaseStream.Position+36 };
                    data.Write(path);
                    data.Write(serial);
                    Folder row;
                    if (!map.TryGetValue(path,out row)) data.Write(-1);
                    else
                    {
                        data.Write(row.Count);
                        data.Write(row.DirectoryCount);
                        data.Write(row.Stamp);
                        int start=(int)buffer.Position;
                        if (row.Names!=null) foreach (string name in row.Names) data.Write(name);
                        else
                        {
                            var old=row.Address;
                            data.Write(cursor.Get(old.Block),old.Start,old.End-old.Start);
                        }
                        int end=(int)buffer.Position;
                        commit.Add(new PendingRow { Row=row, Address=new Address { Start=start, End=end, Block=block,
                            Mask=Bits(buffer.GetBuffer(),start,end) } });
                    }
                    block.Size=(int)buffer.Length;
                    if (buffer.Length>=512*1024) { WriteBlock(output,buffer,sha); block=null; }
                }
                WriteBlock(output,buffer,sha);
            }
        }

        void ReadBlock(byte[] bytes,Dictionary<string,Folder> rows,Block block)
        {
            using (var data=new BinaryReader(new MemoryStream(bytes,false)))
            {
                while (data.BaseStream.Position<bytes.Length)
                {
                    recorded++;
                    string path=data.ReadString();
                    if (path.Length<3 || path[1]!=':' || path[2]!='\\' ||
                        !String.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException();
                    uint serial=data.ReadUInt32(),current;
                    bool keep=volumes.TryGetValue(Volume(path),out current) && serial==current && !IsCache(path);
                    if (!keep) compact=true;
                    int count=data.ReadInt32();
                    if (count==-1) { rows.Remove(path); continue; }
                    int dirs=data.ReadInt32();
                    long stamp=data.ReadInt64();
                    if (count<0 || count>bytes.Length/2 || dirs<0 || dirs>count) throw new InvalidDataException();
                    int start=(int)data.BaseStream.Position,end=start;
                    for (int i=0;i<count;i++)
                    {
                        int length=Length(bytes,ref end,bytes.Length);
                        if ((length==1 && bytes[end]==46) || (length==2 && bytes[end]==46 && bytes[end+1]==46))
                            throw new InvalidDataException();
                        int limit=end+length;
                        for (;end<limit;end++)
                            if (bytes[end]==92 || bytes[end]==47 || bytes[end]==58 || bytes[end]==0)
                                throw new InvalidDataException();
                    }
                    data.BaseStream.Position=end;
                    if (keep) rows[path]=new Folder { Path=path,Stamp=stamp,DirectoryCount=dirs,Count=count,
                        Address=new Address { Block=block,Start=start,End=end,Mask=Bits(bytes,start,end) } };
                }
            }
        }

        void LoadCache()
        {
            cacheLength=0;
            recorded=0;
            Restored=false;
            dirty.Clear();
            compact=false;
            var rows=new Dictionary<string,Folder>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var file=new FileStream(CachePath(cacheDir),FileMode.Open,FileAccess.Read,FileShare.Read,65536))
                using (var reader=new BinaryReader(file))
                using (var sha=SHA256.Create())
                {
                    if (reader.ReadInt32()!=CacheVersion) throw new InvalidDataException();
                    while (file.Position<file.Length)
                    {
                        if (stopped) return;
                        int length=reader.ReadInt32();
                        if (length<=0 || length>MaxBlock || length+32>file.Length-file.Position) throw new InvalidDataException();
                        byte[] hash=reader.ReadBytes(32);
                        byte[] bytes=reader.ReadBytes(length);
                        if (!hash.SequenceEqual(sha.ComputeHash(bytes))) throw new InvalidDataException();
                        ReadBlock(bytes,rows,new Block { Start=file.Position-length,Size=length });
                    }
                    cacheLength=file.Length;
                }
                Restored=rows.Count!=0;
            }
            catch (Exception)
            {
                // 不使用损坏、版本不匹配或未完整写入的内容，扫描完成后原子替换。
                rows.Clear();
            }
            lock (cacheGate) { Trim(0); lock (gate) { map=rows; snapshot=null; } }
        }

        void SaveCache() { lock (cacheGate) CommitCache(); }

        void CommitCache()
        {
            var commit=new List<PendingRow>();
            if (dirty.Count==0 && !compact && cacheLength>0) return;
            string file=CachePath(cacheDir);
            string temp=null;
            try
            {
                Directory.CreateDirectory(cacheDir);
                bool full=compact || cacheLength==0 || recorded>Math.Max(4096,2L*map.Count) || !File.Exists(file) ||
                    new FileInfo(file).Length!=cacheLength;
                if (full) temp=file+"."+Guid.NewGuid().ToString("N");
                using (var stream=new FileStream(temp ?? file,full ? FileMode.CreateNew : FileMode.Append,
                    FileAccess.Write,FileShare.None,65536))
                using (var output=new BinaryWriter(stream))
                {
                    if (full) { output.Write(CacheVersion); recorded=0; }
                    WriteRows(output,full ? (IEnumerable<string>)map.Keys : dirty,commit);
                    output.Flush();
                    stream.Flush(true);
                    cacheLength=stream.Position;
                }
                if (full)
                {
                    if (File.Exists(file)) File.Replace(temp,file,null);
                    else File.Move(temp,file);
                    temp=null;
                    Trim(0);
                }
                foreach (var item in commit) { item.Row.Address=item.Address; item.Row.Names=null; }
                dirty.Clear();
                compact=false;
                SaveFailed=false;
            }
            catch (Exception)
            {
                // 缓存失败不阻塞本机搜索。下次改用完整快照，避免继续追加到中断的文件。
                SaveFailed=true;
                compact=true;
                if (temp!=null) try { File.Delete(temp); } catch (Exception) { }
            }
        }
    }
}

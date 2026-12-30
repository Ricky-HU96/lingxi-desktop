using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Text.RegularExpressions;

namespace LingxiDesk
{
    // 0.6.8 二进制格式不变。只保存目录记录和块偏移，文件名在命中时解码。
    internal sealed partial class LocalIndex
    {
        sealed class Block
        {
            internal long Start;
            internal int Size;
            internal byte[] Hot;
        }
        struct Address
        {
            internal Block Block;
            internal int Start,End;
            internal ulong Mask;
        }
        struct PendingRow
        {
            internal Folder Row;
            internal Address Address;
        }
        readonly object cacheGate=new object();
        readonly Queue<Block> hot=new Queue<Block>();
        int hotBytes;
        internal volatile int Profile=1;
        Folder[] snapshot;
        long lastQuery;
        bool lowMemory;
        void Trim(int limit)
        {
            while (hot.Count>0 && hotBytes>limit)
            {
                var old=hot.Dequeue();
                hotBytes-=old.Size;
                old.Hot=null;
            }
        }

        // 查询和缓存提交共用此锁。文件监视与窗口线程均无需等待磁盘读取。
        sealed class Cursor : IDisposable
        {
            readonly LocalIndex owner;
            readonly int limit;
            FileStream file;
            byte[] scratch;
            Block current;
            byte[] currentData;
            internal Cursor(LocalIndex index,bool search)
            {
                owner=index;
                limit=!search || index.lowMemory ? 0 : (index.Profile==0 ? 2 : index.Profile==2 ? 48 : 12)*1024*1024;
            }

            internal byte[] Get(Block block)
            {
                if (block==current) return currentData;
                var saved=block.Hot;
                if (saved!=null) return saved;
                if (file==null) file=new FileStream(CachePath(owner.cacheDir),FileMode.Open,FileAccess.Read,
                    FileShare.ReadWrite|FileShare.Delete,4096,FileOptions.RandomAccess);
                file.Position=block.Start;
                if (scratch==null || scratch.Length<block.Size) scratch=new byte[Math.Max(640*1024,block.Size)];
                int n=0;
                while (n<block.Size)
                {
                    int read=file.Read(scratch,n,block.Size-n);
                    if (read==0) throw new EndOfStreamException();
                    n+=read;
                }
                // 每次只保留预算以内的热块，连续扫过全盘时复用同一读缓冲区。
                if (limit>0 && owner.hotBytes+block.Size<=limit)
                {
                    block.Hot=new byte[block.Size];
                    Buffer.BlockCopy(scratch,0,block.Hot,0,block.Size);
                    owner.hot.Enqueue(block);
                    owner.hotBytes+=block.Size;
                }
                current=block;
                currentData=scratch;
                return scratch;
            }
            internal void Reset() { if (file!=null) file.Dispose(); file=null; current=null; currentData=null; }
            public void Dispose() { Reset(); }
        }

        static int Length(byte[] bytes,ref int pos,int end)
        {
            int value=0;
            for (int shift=0;shift<28 && pos<end;shift+=7)
            {
                byte part=bytes[pos++];
                value|=(part&127)<<shift;
                if (part<128 && value>0 && value<=end-pos) return value;
                if (part<128) break;
            }
            throw new InvalidDataException();
        }

        static int Lower(int b) { return b>=65 && b<=90 ? b+32 : b; }

        // 二字节片段的位图只能排除不可能命中的目录，最终仍使用原匹配规则核对。
        static ulong Bits(byte[] bytes,int start,int end)
        {
            ulong mask=0;
            if (start>=end) return 0;
            int last=Lower(bytes[start]);
            for (int i=start+1;i<end && mask!=ulong.MaxValue;i++)
            {
                int next=Lower(bytes[i]);
                mask|=1UL<<((last*31+next*17+(last>>2))&63);
                last=next;
            }
            return mask;
        }

        static byte[] Literal(string[] parts)
        {
            string best="";
            foreach (string part in parts)
            {
                string word=part.Replace("\"","");
                if (word.StartsWith("!") || word.Contains(":") || word.Contains("/") || word.Contains("\\")) continue;
                foreach (string piece in word.Split('*','?'))
                    if (piece.Length>best.Length && piece.All(c=>c<128 || (c>=0x4e00 && c<=0x9fff))) best=piece;
            }
            return Encoding.UTF8.GetBytes(best.ToLowerInvariant());
        }

        static bool Contains(byte[] bytes,int pos,int count,byte[] key)
        {
            if (key.Length==0) return true;
            int end=pos+count-key.Length;
            for (;pos<=end;pos++)
            {
                if (Lower(bytes[pos])!=key[0]) continue;
                int j=1;
                while (j<key.Length && Lower(bytes[pos+j])==key[j]) j++;
                if (j==key.Length) return true;
            }
            return false;
        }

        IEnumerable<string> Children(Folder folder,Cursor cursor)
        {
            string[] pending=folder.Names;
            if (pending!=null) return pending.Take(folder.DirectoryCount);
            if (folder.DirectoryCount==0) return new string[0];
            var addr=folder.Address;
            byte[] data=cursor.Get(addr.Block);
            var names=new string[folder.DirectoryCount];
            int pos=addr.Start;
            for (int i=0;i<names.Length;i++)
            {
                int size=Length(data,ref pos,addr.End);
                names[i]=Encoding.UTF8.GetString(data,pos,size);
                pos+=size;
            }
            return names;
        }

        internal NamePage Find(string text,int offset,CancellationToken cancel)
        {
            var words=Regex.Matches(text,"(?:\"[^\"]*\"|[^\\s\"]+)+").Cast<Match>().Select(m=>m.Value).ToArray();
            var terms=words.Select(Term).ToArray();
            var key=Literal(words);
            // 单个扩展名查询直接检查字节后缀，全盘计数时不必为每个命中项创建字符串。
            bool suffix=words.Length==1 && words[0].StartsWith("*.") && key.Length>=2 &&
                words[0].Substring(1)==Encoding.UTF8.GetString(key) && words[0].All(c=>c<128);
            bool plain=words.Length==1 && key.Length>0 && words[0].ToLowerInvariant()==Encoding.UTF8.GetString(key);
            ulong mask=Bits(key,0,key.Length);
            var page=new NamePage();
            Start();
            lock (cacheGate)
            using (var cursor=new Cursor(this,true))
            {
                cancel.ThrowIfCancellationRequested();
                lastQuery=DateTime.UtcNow.Ticks;
                Folder[] rows;
                lock (gate)
                {
                    page.Building=building;
                    rows=snapshot ?? (snapshot=map.Values.ToArray());
                }
                foreach (var row in rows)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (stopped) return page;
                    var pending=row.Names;
                    var addr=row.Address;
                    if (pending==null && ((addr.Mask&mask)!=mask || addr.Start==addr.End)) continue;
                    byte[] data=pending==null ? cursor.Get(addr.Block) : null;
                    int pos=addr.Start;
                    for (int i=0;i<row.Count;i++)
                    {
                        if ((i&255)==0) cancel.ThrowIfCancellationRequested();
                        string name;
                        if (pending!=null) name=pending[i];
                        else
                        {
                            int size=Length(data,ref pos,addr.End);
                            int start=pos;
                            pos+=size;
                            if (suffix ? size<key.Length || !Contains(data,pos-key.Length,key.Length,key) : !Contains(data,start,size,key)) continue;
                            if ((suffix || plain) && (page.Total<offset || page.Items.Count>=NamePage.Limit)) { page.Total++; continue; }
                            name=Encoding.UTF8.GetString(data,start,size);
                        }
                        bool directory=i<row.DirectoryCount,match=true;
                        foreach (var filter in terms) if (!filter(row.Path,name,directory)) { match=false; break; }
                        if (!match || page.Total++<offset || page.Items.Count>=NamePage.Limit) continue;
                        page.Items.Add(new DeskItem { Name=name,Path=Path.Combine(row.Path,name),IsDirectory=directory });
                    }
                }
            }
            return page;
        }

        void Housekeeping()
        {
            lock (cacheGate)
            {
                var state=new MemoryState { Length=64 };
                lowMemory=GlobalMemoryStatusEx(ref state) && state.Load>=85;
                var minutes=TimeSpan.FromTicks(Math.Max(0,DateTime.UtcNow.Ticks-lastQuery)).TotalMinutes;
                if (lowMemory || minutes>=(Profile==0 ? 1 : Profile==2 ? 30 : 15))
                {
                    Trim(0);
                    lock (gate) snapshot=null;
                }
                else if (minutes>=5) Trim((Profile==2 ? 16 : 3)*1024*1024);
                else Trim((Profile==0 ? 2 : Profile==2 ? 48 : 12)*1024*1024);
            }
        }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential,Size=64)]
        struct MemoryState { internal uint Length,Load; }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern bool GlobalMemoryStatusEx(ref MemoryState state);
    }
}

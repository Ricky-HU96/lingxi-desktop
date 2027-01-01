using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace LingxiDesk
{
    public sealed class NotePage
    {
        public string Id=Guid.NewGuid().ToString("N"),Title="",Body="",Category="",Format="";
        public long Created=DateTime.UtcNow.Ticks,Updated=DateTime.UtcNow.Ticks;
        public bool Pinned,Star,Deleted;
        internal string Caption
        {
            get {
                if (!String.IsNullOrWhiteSpace(Title)) return Title;
                var first=(Body??"").Trim().Split(new[]{'\n','\r'},2)[0];
                return first.Length==0 ? "新便签" : first.Length>50 ? first.Substring(0,50)+"…" : first;
            }
        }
        public List<NoteAsset> Assets=new List<NoteAsset>();
        public List<NoteRevision> History=new List<NoteRevision>();
        internal NotePage Copy()
        {
            var n=(NotePage)MemberwiseClone();
            n.Assets=Assets.Select(a=>a.Copy()).ToList();
            n.History=History.ToList();
            return n;
        }
        internal void Checkpoint(bool force=false)
        {
            if (History.Count>0 && !force && DateTime.UtcNow.Ticks-History[0].Taken<TimeSpan.TicksPerMinute*3) return;
            if (String.IsNullOrEmpty(Body) && Assets.Count==0 && Title=="") return;
            History.Insert(0,new NoteRevision { Title=Title,Category=Category,Body=Body,Format=Format,Assets=Assets.Select(x=>x.Copy()).ToList() });
            if (History.Count>15) History.RemoveRange(15,History.Count-15);
        }
    }

    public sealed class PlannerBook
    {
        public List<NotePage> Notes=new List<NotePage>();
        public List<DeskTask> Tasks=new List<DeskTask>(),Trash=new List<DeskTask>();
        public string Active="",Draft="",Kind="",Name="";
    }

    public sealed partial class Zone
    {
        public bool LocalBook;
        public string NoteView="",NoteFilter="",TaskFilter="",SharedPage="";
        public bool AllLists,HideLocal;
        internal List<NotePage> Notes=new List<NotePage>();
        internal List<DeskTask> Trash=new List<DeskTask>();
        internal string PageId="";
        internal bool Organizer { get { return Kind=="note" || Kind=="todo"; } }

        internal NotePage CurrentPage()
        {
            var current=Notes.Find(n=>n.Id==PageId && !n.Deleted);
            if (current==null)
            {
                current=Notes.Find(n=>!n.Deleted);
                if (current==null) { current=new NotePage { Body=Text??"" }; Notes.Add(current); }
                PageId=current.Id; Text=current.Body;
            }
            if (current.Body!=(Text??""))
            {
                current.Body=Text??""; current.Format=""; current.Updated=DateTime.UtcNow.Ticks;
            }
            return current;
        }

        internal void ChoosePage(NotePage page)
        {
            SharedPage="";
            PageId=page.Id; Text=page.Body;
        }

        internal void CopyBook(Zone from)
        {
            Notes=from.Notes.Select(n=>n.Copy()).ToList();
            Trash=from.Trash.Select(t=>t.Copy()).ToList();
            PageId=from.PageId;
        }
    }

    // 每个本地便签本或清单独立保存，布局文件只保存视图设置和关联标识。
    internal sealed class PlannerStore : IDisposable
    {
        const string Native="winsqlite3.dll";
        [DllImport(Native,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int sqlite3_open16(string path,out IntPtr db);
        [DllImport(Native)] static extern int sqlite3_close(IntPtr db);
        [DllImport(Native)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
        [DllImport(Native,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int sqlite3_prepare16_v2(IntPtr db,string sql,int bytes,out IntPtr stmt,IntPtr tail);
        [DllImport(Native,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int sqlite3_bind_text16(IntPtr stmt,int index,string data,int bytes,IntPtr dispose);
        [DllImport(Native)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Native)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int index);
        [DllImport(Native)] static extern int sqlite3_finalize(IntPtr stmt);
        IntPtr db;
        readonly JavaScriptSerializer json=new JavaScriptSerializer { MaxJsonLength=Int32.MaxValue };
        PlannerStore(string path)
        {
            try
            {
                Check(sqlite3_open16(path,out db));
                Run("PRAGMA secure_delete=ON");
                Run("CREATE TABLE IF NOT EXISTS books (id TEXT PRIMARY KEY, content TEXT NOT NULL)");
            }
            catch { Dispose(); throw; }
        }
        public void Dispose() { if (db!=IntPtr.Zero) sqlite3_close(db); db=IntPtr.Zero; }
        void Check(int result)
        {
            if (result!=0) throw new IOException("个人事务库读取或保存失败。"+(db==IntPtr.Zero ? "" : Marshal.PtrToStringUni(sqlite3_errmsg16(db))));
        }
        string Run(string sql,params string[] parameters)
        {
            IntPtr statement;
            Check(sqlite3_prepare16_v2(db,sql,-1,out statement,IntPtr.Zero));
            try
            {
                for (int i=0;i<parameters.Length;i++)
                    Check(sqlite3_bind_text16(statement,i+1,parameters[i],-1,new IntPtr(-1)));
                int code=sqlite3_step(statement);
                if (code==100) return Marshal.PtrToStringUni(sqlite3_column_text16(statement,0));
                if (code!=101) Check(code);
                return null;
            }
            finally { sqlite3_finalize(statement); }
        }
        static string PathFor(string file) { return Path.Combine(Path.GetDirectoryName(file),"planner.db"); }

        internal static void Read(string file,Layout layout)
        {
            var widgets=layout.Widgets.Where(w=>w.Organizer && w.LocalBook).ToArray();
            if (widgets.Length==0) return;
            if (!File.Exists(PathFor(file))) throw new IOException("缺少 planner.db，请将事务库与布局一起恢复。原文件未修改。");
            using (var storage=new PlannerStore(PathFor(file)))
            {
                foreach (var w in widgets)
                {
                    var value=storage.Run("SELECT content FROM books WHERE id=?",w.Key);
                    PlannerBook book=null;
                    try { if (value!=null) book=storage.json.Deserialize<PlannerBook>(value); }
                    catch (Exception ex) { throw new IOException("个人事务数据异常，已保留原文件。",ex); }
                    if (book==null || book.Kind!=w.Kind || book.Notes==null || book.Tasks==null || book.Trash==null)
                        throw new IOException("找不到匹配的个人事务数据，请检查 planner.db。");
                    w.Notes=book.Notes; w.Tasks=book.Tasks; w.Trash=book.Trash; w.PageId=book.Active;
                    w.Text=book.Draft??"";
                    if (w.Kind=="note")
                    {
                        var page=w.Notes.Find(p=>p.Id==w.PageId);
                        w.Text=page==null ? "" : page.Body;
                        w.CurrentPage();
                    }
                }
            }
        }

        internal static Layout Prepare(string file,Layout model)
        {
            if (!model.Widgets.Any(w=>w.Organizer)) return model;
            var slim=model.Copy();
            using (var storage=new PlannerStore(PathFor(file)))
            {
                storage.Run("BEGIN IMMEDIATE");
                foreach (var w in model.Widgets.Where(z=>z.Organizer))
                {
                    if (w.Kind=="note") w.CurrentPage();
                    string content=storage.json.Serialize(new PlannerBook { Kind=w.Kind,Name=w.Title,Notes=w.Notes,
                        Active=w.PageId,Tasks=w.Tasks,Trash=w.Trash,Draft=w.Kind=="note" ? "" : w.Text });
                    if (storage.Run("SELECT content FROM books WHERE id=?",w.Key)!=content)
                        storage.Run("INSERT OR REPLACE INTO books(id,content) VALUES(?,?)",w.Key,content);
                    var copy=slim.Widgets.Find(z=>z.Key==w.Key);
                    copy.Text=""; copy.Tasks.Clear(); copy.LocalBook=true;
                }
                storage.Run("COMMIT");
            }
            return slim;
        }
        internal static void Forget(string file,string key)
        {
            if (File.Exists(PathFor(file))) using (var storage=new PlannerStore(PathFor(file)))
                storage.Run("DELETE FROM books WHERE id=?",key);
        }
    }
}

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace LingxiDesk
{
    internal enum SearchMode { Auto, PreferEverything, BuiltIn }

    // 搜索偏好属于本机，不随布局撤销、模板切换或连接灵犀而改变。
    internal sealed partial class DeskController
    {
        LocalIndex names;
        string searchFolder;
        internal SearchMode Engine { get; private set; }
        internal event Action EngineChanged;

        internal LocalIndex Names
        {
            get { return names ?? (names=new LocalIndex(TestFolder,searchFolder)); }
        }

        void LoadSearchOptions(string folder)
        {
            searchFolder=Path.Combine(folder,"Search");
            try
            {
                string path=Path.Combine(searchFolder,"engine.txt");
                if (!File.Exists(path)) return;
                string value=File.ReadAllText(path).Trim();
                if (value=="builtin") Engine=SearchMode.BuiltIn;
                if (value=="everything") Engine=SearchMode.PreferEverything;
            }
            catch (Exception) { /* 配置不可读时使用默认模式。 */ }
        }

        internal void WarmSearch()
        {
            if (!disposed && (Engine==SearchMode.BuiltIn || File.Exists(LocalIndex.CachePath(searchFolder))))
                Names.Start();
        }

        internal bool SetEngine(SearchMode mode)
        {
            if (mode==Engine) return true;
            string path=Path.Combine(searchFolder,"engine.txt");
            string temp=path+"."+Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(searchFolder);
                File.WriteAllText(temp,mode==SearchMode.BuiltIn ? "builtin" :
                    mode==SearchMode.PreferEverything ? "everything" : "auto");
                if (File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            catch (Exception)
            {
                try { File.Delete(temp); } catch (Exception) { }
                return false;
            }
            Engine=mode;
            if (mode==SearchMode.BuiltIn) Names.Start();
            if (EngineChanged!=null) EngineChanged();
            return true;
        }

        internal bool IndexBusy { get { return names!=null && names.Busy; } }

        internal string IndexSummary
        {
            get
            {
                if (names==null) return "尚未建立索引。首次使用内置搜索时自动建立。";
                return names.Summary;
            }
        }

        internal void RebuildSearch()
        {
            Names.Rebuild();
            if (EngineChanged!=null) EngineChanged();
        }

        // 自动识别限制等待时间，优先模式给客户端更多时间处理复杂查询。
        internal static async Task<NamePage> SelectSource(SearchMode mode,Func<int,Task<NamePage>> query,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (mode==SearchMode.BuiltIn) return null;
            var page=await query(mode==SearchMode.PreferEverything ? 1600 : 350);
            cancel.ThrowIfCancellationRequested();
            return page;
        }

        internal Task<NamePage> TryExternal(string q,int offset,CancellationToken token)
        {
            if (TestFolder!=null) return Task.FromResult<NamePage>(null);
            return SelectSource(Engine,timeout=>EverythingQuery.Search(q,offset,token,null,timeout),token);
        }
    }
}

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
            get { return names ?? (names=new LocalIndex(TestFolder,searchFolder) { Profile=RuntimeOptions.Mode }); }
        }

        void LoadSearchOptions(string folder)
        {
            searchFolder=Path.Combine(folder,"Search");
            if (TestFolder==null) RuntimeOptions.Load(folder);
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
            if (disposed) return;
            if (Engine==SearchMode.BuiltIn) Names.Start();
            else StartEverythingIfRequested();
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
            externalSuccess=DateTime.MinValue;
            Engine=mode;
            if (mode==SearchMode.BuiltIn) Names.Start();
            else StartEverythingIfRequested();
            if (EngineChanged!=null) EngineChanged();
            return true;
        }

        internal bool IndexBusy { get { return names!=null && names.Busy; } }

        internal string IndexSummary
        {
            get
            {
                if (names==null) return File.Exists(LocalIndex.CachePath(searchFolder)) ? "内置索引已保存，需要时自动载入。" : "尚未建立索引。首次使用内置搜索时自动建立。";
                return names.Summary;
            }
        }

        internal void RebuildSearch()
        {
            externalSuccess=DateTime.MinValue;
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

        internal void StartEverythingIfRequested()
        {
            if (TestFolder!=null || !RuntimeOptions.StartEverything || Engine!=SearchMode.PreferEverything ||
                EverythingQuery.Available()) return;
            foreach (var location in new [] { Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86 })
            {
                string dir=Environment.GetFolderPath(location);
                if (String.IsNullOrEmpty(dir)) continue;
                string path=Path.Combine(dir,"Everything","Everything.exe");
                if (!File.Exists(path)) continue;
                try
                {
                    using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path,"-startup")
                        { UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(path) })) { }
                }
                catch (Exception) { /* 不影响内置搜索。 */ }
                return;
            }
        }

        internal void ApplyProfile()
        {
            if (names!=null) names.Profile=RuntimeOptions.Mode;
            timer.Interval=TimeSpan.FromSeconds(RuntimeOptions.Mode==0 ? 3 : 2);
            WallpaperFrost.ProfileChanged();
        }

        DateTime externalSuccess;
        void ReleaseIdleIndex()
        {
            if (Engine==SearchMode.BuiltIn || names==null || names.Busy || TestFolder!=null ||
                externalSuccess==DateTime.MinValue || (DateTime.UtcNow-externalSuccess).TotalSeconds<15) return;
            if (EverythingQuery.Available())
            {
                names.Retire();
                names=null;
            }
            externalSuccess=DateTime.MinValue;
        }

        internal async Task<NamePage> TryExternal(string q,int offset,CancellationToken token)
        {
            if (TestFolder!=null) return null;
            var result=await SelectSource(Engine,timeout=>EverythingQuery.Search(q,offset,token,null,timeout),token);
            if (result==null) externalSuccess=DateTime.MinValue;
            else if (externalSuccess==DateTime.MinValue) externalSuccess=DateTime.UtcNow;
            return result;
        }
    }
}

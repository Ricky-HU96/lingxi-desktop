using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LingxiDesk
{
    internal static class Patch68
    {
        static void Check(bool ok,string reason)
        {
            if (!ok) throw new InvalidOperationException("极速搜索测试失败，"+reason);
        }

        static NamePage Ready(LocalIndex index,string q)
        {
            for (int i=0;i<400;i++)
            {
                var page=index.Find(q,0,CancellationToken.None);
                if (!page.Building) return page;
                Thread.Sleep(20);
            }
            throw new TimeoutException("目录核对超时");
        }

        static void Routing()
        {
            Patch66.Pump(async delegate {
                int calls=0,budget=0;
                var empty=new NamePage { External=true };
                Func<int,Task<NamePage>> lookup=delegate(int limit) {
                    calls++;
                    budget=limit;
                    return Task.FromResult(empty);
                };
                var token=CancellationToken.None;
                Check(await DeskController.SelectSource(SearchMode.BuiltIn,lookup,token)==null && calls==0,"仅内置模式调用了外部接口");
                Check(await DeskController.SelectSource(SearchMode.Auto,lookup,token)==empty && calls==1,"外部零结果不应再次查询");
                int quick=budget;
                Check(await DeskController.SelectSource(SearchMode.PreferEverything,lookup,token)==empty && calls==2 && budget>quick,"优先模式等待策略");
                foreach (var mode in new [] { SearchMode.Auto,SearchMode.PreferEverything })
                    Check(await DeskController.SelectSource(mode,n=>Task.FromResult<NamePage>(null),token)==null,"接口不可用未回退");
            });
        }

        internal static void Run(string root)
        {
            string folder=Path.Combine(root,"搜索偏好"),drive=Path.Combine(root,"索引盘");
            string cache=Path.Combine(folder,"Search"),file=LocalIndex.CachePath(cache);
            string hot=Path.Combine(drive,"变化"),removed=Path.Combine(drive,"旧分支");
            Directory.CreateDirectory(hot);
            Directory.CreateDirectory(Path.Combine(removed,"子层"));
            File.WriteAllText(Path.Combine(removed,"子层","旧路径.txt"),"");
            File.WriteAllText(Path.Combine(hot,"旧名.txt"),"不应进入索引的正文");
            File.WriteAllText(Path.Combine(hot,"将删除.txt"),"");
            for (int i=0;i<100;i++)
            {
                string dir=Path.Combine(drive,"稳定"+i);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir,"保留文件.txt"),"");
            }
            Routing();
            using (var c=new DeskController(folder,drive))
            {
                Check(c.Engine==SearchMode.Auto && !File.Exists(file),"默认选择或提前扫描");
                Check(c.SetEngine(SearchMode.BuiltIn),"保存设置");
                Check(Ready(c.Names,"保留文件").Total==100 && !c.Names.SaveFailed && File.Exists(file),"首次扫描");
                Check(c.Names.Scanned==104,"首次目录数");
            }
            var baseline=File.ReadAllBytes(file);
            Check(!Encoding.UTF8.GetString(baseline).Contains("不应进入索引的正文"),"缓存中出现文件正文");
            using (var c=new DeskController(folder,drive))
            {
                Check(c.Engine==SearchMode.BuiltIn,"重启丢失设置");
                c.WarmSearch();
                Check(Ready(c.Names,"保留文件").Total==100 && c.Names.Restored && c.Names.Reused==104 && c.Names.Scanned==0,"未变化时重复枚举");
                Check(c.SetEngine(SearchMode.PreferEverything),"偏好保存");
            }
            Check(baseline.SequenceEqual(File.ReadAllBytes(file)),"未变化时重写缓存");
            Thread.Sleep(35);
            File.Move(Path.Combine(hot,"旧名.txt"),Path.Combine(hot,"新名.txt"));
            File.Delete(Path.Combine(hot,"将删除.txt"));
            File.WriteAllText(Path.Combine(hot,"新增.txt"),"");
            Directory.Move(removed,Path.Combine(drive,"新分支"));
            using (var c=new DeskController(folder,drive))
            {
                Check(c.Engine==SearchMode.PreferEverything && c.SetEngine(SearchMode.Auto),"引擎切换");
                c.WarmSearch();
                var index=c.Names;
                Check(Ready(index,"新增").Total==1 && Ready(index,"新名").Total==1 &&
                    Ready(index,"旧名").Total==0 && Ready(index,"将删除").Total==0,"离线增删改名");
                Check(Ready(index,"旧路径").Items.Single().Path.Contains("新分支") && Ready(index,"旧分支").Total==0,"移动目录残留");
                Check(index.Reused==100 && index.Scanned==4 && !index.SaveFailed,"不必要的重新扫描");
                Console.WriteLine("通过：104 个目录无变化时复用 104 个，离线增删改名和移动后复用 "+index.Reused+" 个，仅枚举 "+index.Scanned+" 个。");
            }
            Check(File.ReadAllBytes(file).Take(baseline.Length).SequenceEqual(baseline),"未追加增量记录");
            using (var index=new LocalIndex(drive,cache))
            {
                Check(Ready(index,"旧路径").Items.Single().Path.Contains("新分支") && index.Scanned==0,"重放增量记录失败");
                File.WriteAllText(Path.Combine(hot,"在线新增.txt"),"");
                for (int i=0;i<60 && Ready(index,"在线新增").Total==0;i++) Thread.Sleep(50);
                Check(Ready(index,"在线新增").Total==1,"文件监听未生效");
            }
            using (var index=new LocalIndex(drive,cache))
                Check(Ready(index,"在线新增").Total==1 && index.Scanned==0,"退出未保存增量");
            var bytes=File.ReadAllBytes(file);
            bytes[bytes.Length-1]^=1;
            File.WriteAllBytes(file,bytes);
            using (var index=new LocalIndex(drive,cache))
            {
                Check(Ready(index,"保留文件").Total==100 && !index.Restored && index.Scanned==104,"缓存损坏后未自动重建");
                index.Rebuild();
                Check(Ready(index,"新名").Total==1 && index.Scanned==104 && !index.Restored,"手动重建");
            }
            using (var index=new LocalIndex(drive,cache))
                Check(Ready(index,"在线新增").Total==1 && index.Scanned==0,"重建后恢复");
            string blocked=Path.Combine(root,"不可写缓存");
            File.WriteAllText(blocked,"不要覆盖");
            using (var index=new LocalIndex(drive,blocked))
                Check(Ready(index,"保留文件").Total==100 && index.SaveFailed && File.ReadAllText(blocked)=="不要覆盖","缓存写入失败影响搜索");
            Console.WriteLine("通过：三种引擎路由、设置持久化、缓存追加、退出保存、损坏恢复、手动重建和写入失败保护。");
        }
    }
}

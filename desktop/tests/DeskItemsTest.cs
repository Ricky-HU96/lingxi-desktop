using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace LingxiDesk
{
    internal static class DeskItemsTest
    {
        private static void Check(bool success, string failure)
        {
            if (!success) throw new InvalidOperationException(failure);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (args.Length == 1 && args[0] == "--check-view")
                {
                    // 显式选择后才读取真实桌面视图。仅计数，不打印名称和路径。
                    MethodInfo read = typeof(DeskItems).GetMethod("ReadView",
                        BindingFlags.NonPublic | BindingFlags.Static);
                    List<DeskItem> items = (List<DeskItem>)read.Invoke(null, null);
                    Check(items.All(x => x.Icon != null && x.Icon.IsFrozen), "系统图标不可用");
                    Console.WriteLine("桌面视图可读，共 {0} 项，其中虚拟项目 {1} 项。",
                        items.Count, items.Count(x => x.Path.StartsWith("::", StringComparison.Ordinal)));
                    return 0;
                }
                TestDirectory();
                Console.WriteLine("已验证隔离目录、分类、稳定标识、图标复用和跨线程读取。");
                return 0;
            }
            catch (Exception ex)
            {
                Exception error = ex.GetBaseException();
                Console.Error.WriteLine("检查失败，{0}，错误码 {1:X8}", error.GetType().Name, error.HResult);
                if (error is InvalidOperationException) Console.Error.WriteLine(error.Message);
                return 1;
            }
        }

        private static void TestDirectory()
        {
            string root = Path.Combine(Path.GetTempPath(), "deskitems-" + Guid.NewGuid().ToString("N"));
            string[] names = { "应用.lnk", "文档.Pdf", "图片.png", "视频.MP4", "压缩包.zip",
                "另一个.lnk", "desktop.ini", "隐藏.txt" };
            string folder = Path.Combine(root, "目录.pdf");
            Directory.CreateDirectory(folder);
            try
            {
                Check(DeskItems.Read(root).Single().IsDirectory, "测试目录被其他项目污染");
                foreach (string name in names) File.WriteAllText(Path.Combine(root, name), "测试");
                File.SetAttributes(Path.Combine(root, "隐藏.txt"), FileAttributes.Hidden);
                List<DeskItem> first = null;
                Exception failure = null;
                Thread thread = new Thread(delegate()
                {
                    try { first = DeskItems.Read(root); }
                    catch (Exception ex) { failure = ex; }
                });
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                thread.Join();
                if (failure != null) throw failure;
                List<DeskItem> second = DeskItems.Read(root);
                Check(first.Count == 7 && first.Select(x => x.Id).Distinct().Count() == 7, "数量或标识异常");
                Check(first.Select(x => x.Category).Distinct().Count() == 6, "分类异常");
                Check(first.Single(x => x.IsDirectory).Category == "文件夹", "带扩展名的目录分类错误");
                Check(first.Any(x => x.Name == "应用" && x.Category == "应用"), "快捷方式显示异常");
                foreach (DeskItem item in first)
                {
                    DeskItem same = second.Single(x => x.Id == item.Id);
                    Check(item.Path == same.Path && Path.GetDirectoryName(item.Path) == root, "路径或标识不稳定");
                    Check(item.Icon != null && item.Icon.IsFrozen && Object.ReferenceEquals(item.Icon, same.Icon),
                        "图标未冻结或未复用");
                }
                try { DeskItems.Read(Path.Combine(root, "不存在")); }
                catch (DirectoryNotFoundException) { return; }
                throw new InvalidOperationException("缺失的测试目录不应回落到真实桌面");
            }
            finally
            {
                // 只清理本次测试创建的文件和空目录，不递归删除。
                foreach (string name in names) File.Delete(Path.Combine(root, name));
                Directory.Delete(folder);
                Directory.Delete(root);
            }
        }
    }
}

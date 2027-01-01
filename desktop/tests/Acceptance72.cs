using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OleData=System.Runtime.InteropServices.ComTypes.IDataObject;

namespace LingxiDesk
{
    internal static class Acceptance72
    {
        static void Check(bool ok,string message) { if(!ok) throw new InvalidOperationException(message); }
        [ComImport,Guid("000214E6-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFolder
        {
            void ParseDisplayName(); void EnumObjects(); void BindToObject(); void BindToStorage();
            void CompareIDs(); void CreateViewObject(); void GetAttributesOf();
            void GetUIObjectOf(IntPtr owner,uint count,ref IntPtr child,ref Guid iid,IntPtr reserved,[MarshalAs(UnmanagedType.Interface)] out ITarget target);
        }
        [ComImport,Guid("00000122-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ITarget
        {
            void DragEnter([MarshalAs(UnmanagedType.Interface)] OleData data,uint state,long point,ref uint effect);
            void DragOver(uint state,long point,ref uint effect);
            void DragLeave();
            void Drop([MarshalAs(UnmanagedType.Interface)] OleData data,uint state,long point,ref uint effect);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SHParseDisplayName(string name,IntPtr reserved,out IntPtr id,uint flags,IntPtr output);
        [DllImport("shell32.dll")] static extern int SHBindToParent(IntPtr id,ref Guid iid,out IFolder folder,out IntPtr child);
        // 调用系统文件夹自己的拖放接收器，不操纵用户的鼠标，不操作真实桌面。
        internal static void Drop(DataObject data,string temp)
        {
            var dir=Directory.CreateDirectory(Path.Combine(temp,"系统文件夹接收器")).FullName;
            IntPtr id,child;
            Marshal.ThrowExceptionForHR(SHParseDisplayName(dir,IntPtr.Zero,out id,0,IntPtr.Zero));
            IFolder folder=null; ITarget target=null;
            try {
                var iid=typeof(IFolder).GUID;
                Marshal.ThrowExceptionForHR(SHBindToParent(id,ref iid,out folder,out child));
                iid=typeof(ITarget).GUID;
                folder.GetUIObjectOf(IntPtr.Zero,1,ref child,ref iid,IntPtr.Zero,out target);
                uint effect=1;
                target.DragEnter((OleData)data,9,0,ref effect);
                Check((effect&1)!=0,"系统文件夹拒绝多选拖放");
                effect=1; target.Drop((OleData)data,8,0,ref effect);
                for(int i=0;i<60 && Directory.GetFiles(dir).Length<2;i++) System.Threading.Thread.Sleep(50);
                Check(File.ReadAllText(Path.Combine(dir,"文档.txt"))=="桌面测试" && File.ReadAllText(Path.Combine(dir,"第二份.txt"))=="另一份","系统文件夹没有收到两个文件");
                Console.WriteLine("通过：系统原生文件夹接收器实际接收两份文件，源文件保留。");
            } finally {
                if(target!=null) Marshal.ReleaseComObject(target);
                if(folder!=null) Marshal.ReleaseComObject(folder);
                Marshal.FreeCoTaskMem(id);
            }
        }
        internal static void Run(string temp)
        {
            string root=Directory.CreateDirectory(Path.Combine(temp,"负载验证")).FullName;
            var db=new LayoutFile(root);
            using(var c=new DeskController(root,root))
            {
                var notes=c.Model.AddWidget("note");
                var page=c.Page(notes);
                var w=NoteEditor.Editor(null,page,c);
                var form=(DockPanel)w.Content;
                var text=form.Children.OfType<RichTextBox>().Single();
                text.AppendText("自动保存测试");
                var frame=new DispatcherFrame();
                var wait=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(1550) };
                wait.Tick+=delegate { wait.Stop(); frame.Continue=false; }; wait.Start();
                Dispatcher.PushFrame(frame);
                string warning;
                Check(db.Load(out warning).Widgets.Single().CurrentPage().Body.Contains("自动保存测试"),"编辑器自动落盘失败");
                w.Close();
                var todo=c.Model.AddWidget("todo");
                for(int n=0;n<500;n++) notes.Notes.Add(new NotePage { Title="笔记"+n,Body=new string('稿',500) });
                for(int n=0;n<2000;n++) {
                    var item=new DeskTask { Text="事项 "+n,Due=DateTime.Today.AddDays(n%28).Ticks,Repeat=n<150 ? "每天" : "" };
                    if(n>=1000) item.Parent=todo.Tasks[n-1000].Id;
                    todo.Tasks.Add(item);
                }
                var sw=Stopwatch.StartNew();
                Check(PlanRules.Order(todo).Count()==2000,"多级列表遗漏");
                var view=new TaskView(c,todo);
                view.Root.Measure(new Size(330,350));
                var rows=(StackPanel)view.Root.Children.OfType<ScrollViewer>().Single().Content;
                Check(rows.Children.Count<=61,"未按需显示");
                var listMs=sw.ElapsedMilliseconds; sw.Restart();
                int count=c.CalendarPlans(DateTime.Today.AddDays(31),DateTime.Today).Count();
                Check(count>4000,"未来重复日程未生成");
                var calendarMs=sw.ElapsedMilliseconds; sw.Restart();
                db.Save(c.Model);
                var reload=db.Load(out warning);
                Check(reload.Widgets.First(z=>z.Kind=="note").Notes.Count==501 && reload.Widgets.First(z=>z.Kind=="todo").Tasks.Count==2000,"大清单重载缺项");
                Console.WriteLine("通过：自动保存，501 条便签，2000 项待办，首次构建列表 {0} 毫秒，{1} 条日程计算 {2} 毫秒，保存及重载 {3} 毫秒，测试进程托管堆 {4} 兆字节。",listMs,count,calendarMs,sw.ElapsedMilliseconds,GC.GetTotalMemory(true)/1048576);
            }
            var src=Directory.CreateDirectory(Path.Combine(root,"批量源")).FullName;
            var dest=Directory.CreateDirectory(Path.Combine(root,"批量目标")).FullName;
            for(int i=0;i<120;i++) File.WriteAllText(Path.Combine(src,"文件"+i+".txt"),i.ToString());
            var paths=Directory.GetFiles(src);
            Check(FileActions.Run(null,2,paths,dest) && paths.All(p=>File.ReadAllText(p)==File.ReadAllText(Path.Combine(dest,Path.GetFileName(p)))),"批量复制不完整");
            var first=paths[0];
            var rec=MoveHistory.Remember(first,Path.Combine(root,"改动.txt"));
            File.Move(first,rec.Target); File.AppendAllText(rec.Target,"已修改");
            Check(!rec.CanRestore(),"不得撤销已改动文件");
            bool missing=false;
            try { FileActions.Run(null,2,paths,dest); } catch(IOException) { missing=true; }
            Check(missing && Directory.GetFiles(dest).Length==120,"部分源失效保护");
            Console.WriteLine("通过：120 个文件批量复制与内容比对、拒绝变更后撤销、部分源丢失。");
        }
    }
}

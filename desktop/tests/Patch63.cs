using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Controls;

namespace LingxiDesk
{
    internal static class Patch63
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr handle,int message,IntPtr w,IntPtr l);

        static void VerifyMoving(DeskController c,Zone moving,Zone target)
        {
            var handle=new WindowInteropHelper(c.Windows[moving.Key]).EnsureHandle();
            double scale=PlacementGrid.Scale;
            var anchor=PlacementGrid.Resolve(target);
            int x=(int)Math.Round(anchor.Left*scale),y=(int)Math.Round(anchor.Top*scale);
            IntPtr buffer=Marshal.AllocHGlobal(16);
            try
            {
                Marshal.Copy(new [] {x+3,y+3,x+203,y+203},0,buffer,4);
                using (var guides=new AlignmentGuides(handle,c,moving))
                {
                    var ok=SendMessage(handle,0x216,IntPtr.Zero,buffer);
                    Check(ok!=IntPtr.Zero && Marshal.ReadInt32(buffer)==x && Marshal.ReadInt32(buffer,4)==y &&
                        Marshal.ReadInt32(buffer,8)==x+200,"实际窗口移动未吸附");
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        static void Check(bool success,string why)
        {
            if (!success) throw new InvalidOperationException("桌面布局验证失败，"+why);
        }

        static MenuItem Find(ItemsControl root,string name)
        {
            return root.Items.OfType<MenuItem>().Single(m=>m.Header as string==name);
        }
        static void Pick(ItemsControl root,params string[] path)
        {
            foreach (var name in path) root=Find(root,name);
            root.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        static void Preview(DeskController c,List<Zone> list,string path)
        {
            double top=8;
            var panel=new Canvas { Background=View.Brush("#32465C") };
            foreach (var z in list)
            {
                var win=new ZoneWindow(c,z);
                var card=(Border)win.Content;
                win.Content=null; win.Dismiss();
                card.Width=z.FitWidth; card.Height=DrawerLayout.Height(z);
                Canvas.SetTop(card,top); Canvas.SetLeft(card,8);
                panel.Children.Add(card);
                top+=card.Height+8;
            }
            LayoutTest.Render(panel,(int)list[0].FitWidth+16,(int)top,path);
        }

        internal static void Shell(List<DeskItem> samples)
        {
            var txt=samples.Single(s=>s.Path.EndsWith(".txt"));
            var folderItem=samples.First(s=>s.IsDirectory);
            Func<DeskItem[],int> query=items=>{
                using (var worker=ShellMenu.Start(items,true))
                {
                    Check(worker.WaitForExit(30000),"系统菜单未响应");
                    return worker.ExitCode;
                }
            };
            int single=query(new []{txt});
            int multi=query(new []{txt,folderItem});
            Check(single>0 && multi>0,"未获得系统菜单");
            Console.WriteLine("系统实际返回菜单项，单选 "+single+"，多选 "+multi+"，未执行命令。");
        }

        internal static void Run(string output,string path,string source,List<DeskItem> samples)
        {
            string folder=Path.Combine(path,"新版抽屉");
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,"layout.xml");
            const string old="<Layout><FormatVersion>9</FormatVersion></Layout>";
            File.WriteAllText(file,old);
            using (var c=new DeskController(folder,source))
            {
                var items=Enumerable.Range(1,49).Select(i=>new DeskItem { Name="常用工具 "+i,Id="工具"+i,Category="应用" }).ToList();
                c.Accept(items,true);
                var m=c.Model;
                Check(Find(c.ItemOptions(items[0],m.Category("应用")),"系统右键菜单…")!=null,"缺少系统菜单入口");
                Check(File.ReadAllText(file+".v062")==old && m.FormatVersion==13,"旧版升级");
                var a=m.Category("应用"); a.Title="常用软件";
                var b=m.Create("其他软件"); m.MoveMany(items.Skip(24).Select(t=>t.Id),b.Key,null);
                var w=m.AddWidget("note"); var second=m.AddWidget("note");
                a.Left=20; a.Top=14; a.Placed=true;
                Pick(c.ZoneMenu(a,c.Home),"外观","背景不透明度","30%");
                Pick(c.ZoneMenu(a,c.Home),"外观","低不透明度文字","浅色文字");
                Pick(c.ZoneMenu(w,c.Home),"外观","背景不透明度","20%");
                Pick(c.ZoneMenu(w,c.Home),"外观","低不透明度文字","深色文字");
                Check(m.Alpha(a)==30 && m.Ink(a)=="light" && m.Alpha(w)==20 && m.Ink(w)=="dark" &&
                    m.Alpha(b)==91 && m.Alpha(second)==91 && m.Ink(second)==null,"单独外观互相影响");
                Pick(c.ZoneMenu(w,c.Home),"外观","低不透明度文字","跟随组件设置");
                Check(m.Ink(w)==null,"默认文字恢复");
                c.Home.ToggleAlignment();
                double x,y;
                var snapped=AlignmentGuides.Snap(new Rect(104,199,200,230),new [] { new Rect(100,50,100,380) },out x,out y);
                Check(m.AlignPanels && snapped.Left==100 && snapped.Bottom==430 && x==100 && y==430,"边缘吸附");
                snapped=AlignmentGuides.Snap(new Rect(151,102,100,100),new [] { new Rect(100,50,200,200) },out x,out y);
                Check(snapped.Left==150 && snapped.Top==100,"中心吸附");
                snapped=AlignmentGuides.Snap(new Rect(40,40,90,90),new [] { new Rect(100,100,120,120) },out x,out y);
                Check(Double.IsNaN(x) && Double.IsNaN(y),"远处误吸附");
                var work=new Rect(0,0,1200,900);
                var reference=new [] { new Rect(10,10,300,222) };
                var sizingBox=new Rect(500,500,304,226);
                Check(AlignmentGuides.Match(sizingBox,reference,work,true,true,250,Double.NaN).Value==300 &&
                    AlignmentGuides.Match(sizingBox,reference,work,false,true,180,Double.NaN).Value==222,"缩放等宽等高");
                Check(AlignmentGuides.Match(sizingBox,reference,work,true,true,303,Double.NaN).Value==304,"禁止越过最小宽度");
                var resized=new Rect(0,0,309,200);
                Check(AlignmentGuides.Match(resized,reference,work,true,true,200,300).Value==300,"解除吸附容差");
                var neighbors=new [] { new Rect(0,0,200,200),new Rect(500,0,200,200) };
                Check(AlignmentGuides.Match(new Rect(249,0,200,200),neighbors,work,true,false,0,Double.NaN).Value==250 &&
                    AlignmentGuides.Match(new Rect(250,0,197,200),neighbors,work,true,true,100,Double.NaN).Value==200,"移动与缩放等距");
                Pick(c.ZoneMenu(a,c.Home),"按图标数量自适应大小","每排 5 个");
                Check(a.AutoFit && a.Columns==5,"自选列数");
                PanelLayout.Fit(a,24,36,1200,900);
                var card=ZoneCard.Build(c,a,null);
                card.Measure(new Size(a.FitWidth,a.FitHeight)); card.Arrange(new Rect(0,0,a.FitWidth,a.FitHeight)); card.UpdateLayout();
                var wrap=(WrapPanel)((ScrollViewer)card.Tag).Content;
                Check(wrap.Children[4].TranslatePoint(new Point(),wrap).Y<10 &&
                    wrap.Children[5].TranslatePoint(new Point(),wrap).Y>50,"实际每排图标数有误");
                Pick(c.ZoneMenu(a,c.Home),"抽屉模式",b.Title,"每排 5 个");
                var group=m.Drawer(a);
                Check(group.SequenceEqual(new []{a,b}) && a.Fold && b.Fold && a.AutoFit && b.AutoFit && b.Top==a.Top+56,"创建抽屉");
                Check(!c.ZoneMenu(w,c.Home).Items.OfType<MenuItem>().Any(s=>(string)s.Header=="抽屉模式"),"组件出现抽屉");
                a.Theme=b.Theme="night"; a.OpacityOverride=b.OpacityOverride=75;
                Preview(c,group,Path.Combine(output,"抽屉收起.png"));
                c.ToggleFold(a);
                Check(!a.Fold && b.Fold && a.FitWidth==b.FitWidth && b.Top==a.Top+a.FitHeight+8,"上方展开未避让");
                Preview(c,group,Path.Combine(output,"抽屉展开.png"));
                b.Fold=false;
                DrawerLayout.Fit(group,a,new Rect(0,0,1200,1100),36,p=>c.In(p).Count,b);
                Check(!a.Fold && !b.Fold,"空间够用却折叠");
                DrawerLayout.Fit(group,a,new Rect(0,0,1200,600),36,p=>c.In(p).Count,b);
                Check(a.Fold && !b.Fold && b.Top+b.FitHeight<=600,"空间不足时未收起上方");
                c.ToggleFold(a);
                Check(!a.Fold && b.Fold,"展开上方未收起下方");
                c.SavePreset("抽屉布局");
                c.LeaveDrawer(b);
                Check(a.DrawerId==null && b.DrawerId==null,"移出后残留");
                c.UsePreset(m.Presets.Single());
                Check(m.Drawer(a).Count==2 && b.Columns==5,"模板恢复抽屉");
                c.Toggle();
                Check(c.Windows.Count==4 && c.Windows[b.Key].Top>=c.Windows[a.Key].Top+c.Windows[a.Key].Height,"窗口重叠");
                VerifyMoving(c,w,a);
                c.Arrange();
                Check(b.Left==a.Left && b.Top==a.Top+DrawerLayout.Height(a)+8,"重新排列拆散抽屉");
                c.ToggleFold(a);
                Check(c.Windows[b.Key].Top==c.Windows[a.Key].Top+56,"折叠未同步窗口");
                c.Restore();
            }
            string warning;
            var restored=new LayoutFile(folder).Load(out warning);
            Check(warning=="" && restored.AlignPanels && restored.Drawer(restored.Zones[0]).Count==2 &&
                restored.Widgets[0].OpacityOverride==20 && restored.Zones[0].InkOverride=="light","重启未保留设置");
            Console.WriteLine("通过：0.6.2 升级、独立外观、系统菜单入口、对齐、列数、抽屉避让、互斥、重新排列及模板恢复。");
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LingxiDesk
{
    internal static class PhaseFive
    {
        static void Check(bool ok,string reason)
        {
            if (!ok) throw new InvalidOperationException("第五阶段测试失败，"+reason);
        }

        static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach (var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }

        static void Picture(FrameworkElement panel,string output,string name,int width,int height)
        {
            LayoutTest.Render(new Border { Background=Brushes.White,Child=panel },width,height,Path.Combine(output,name+".png"));
        }

        internal static void Run(string output,string path,string source,List<DeskItem> items)
        {
            var folder=Path.Combine(path,"第四版升级");
            Directory.CreateDirectory(folder);
            var file=Path.Combine(folder,"layout.xml");
            string old="<Layout><FormatVersion>4</FormatVersion><Theme>glass</Theme><Opacity>30</Opacity>"+
                "<Widgets><Zone><Key>n</Key><Title>项目</Title><Kind>note</Kind><Text>旧记录</Text><Left>24</Left>"+
                "<Placed>true</Placed><Theme>linen</Theme></Zone><Zone><Key>t</Key><Title>清单</Title><Kind>todo</Kind>"+
                "<Text>未提交的草稿</Text></Zone></Widgets></Layout>";
            File.WriteAllText(file,old); File.WriteAllText(file+".v030","旧版归档");
            using (var desk=new DeskController(folder,source))
            {
                desk.Accept(items,true);
                var note=desk.Model.Widgets.Single(w=>w.Key=="n");
                var todo=desk.Model.Widgets.Single(w=>w.Key=="t");
                Check(desk.Model.FormatVersion==10 && desk.Model.Opacity==30 && desk.Model.Theme=="glass" &&
                    note.Text=="旧记录" && note.Theme=="linen" && todo.Text=="未提交的草稿","升级内容或主题丢失");
                Check(desk.SavePreset("我的工作台") && !desk.SavePreset("我的工作台"),"模板命名检查失败");
                var saved=desk.Model.Presets.Single();
                var titles=desk.Model.Places.Select(p=>p.Item+p.Target).ToArray();
                note.Locked=true;
                foreach (var pack in DeskPack.All)
                {
                    desk.UsePack(pack);
                    int prior=desk.Model.Widgets.Count;
                    desk.UsePack(pack);
                    Check(desk.Model.Widgets.Count==prior && pack.Kinds.All(k=>desk.Model.Widgets.Count(w=>w.Kind==k)==1) &&
                        desk.Model.Theme==pack.Theme && desk.ForPreset().All(z=>z.Theme==null) && note.Left==24 &&
                        !desk.Lingxi.Connected,"预设重复添加、主题或锁定位置异常");
                }
                Check(desk.Model.Places.Select(p=>p.Item+p.Target).SequenceEqual(titles),"模板更改了图标归属");
                note.Locked=false; note.Left=200;
                var parcel=desk.Model.Widgets.Single(w=>w.Kind=="parcel");
                ParcelItem.Store(parcel.Parcels,null,"顺丰速运","SF0000012345","模拟运单");
                desk.TransferText(parcel.Parcels.Single().Reminder,"todo",todo);
                desk.TransferText("识别样例","note",note);
                desk.UsePreset(saved);
                Check(note.Left==24 && note.Theme=="linen" && desk.Model.Opacity==30 && todo.Tasks.Single().Text.Contains("2345")
                    && !todo.Tasks.Single().Text.Contains("SF0000") && note.Text=="旧记录"+Environment.NewLine+"识别样例" &&
                    todo.Text=="未提交的草稿" && !parcel.Archived && !desk.Lingxi.Connected,"恢复破坏内容或样式");
                var links=DeskController.DeploymentHint();
                Picture(links,output,"部署提示",450,160);
                Check(Find<Button>(links).Select(b=>b.ToolTip as string).SequenceEqual(new [] {
                    "https://github.com/yqdnsjs-qq/lingxi/releases/latest","https://github.com/yqdnsjs-qq/lingxi/blob/main/docs/部署手册.md",
                    "https://github.com/yqdnsjs-qq/lingxi" }),
                    "未提供正确的仓库和说明链接");
                Picture(desk.PresetContent(null),output,"布局模板",560,548);
                desk.ShowWidgetsOnly();
                var window=desk.Windows[note.Key];
                var before=window.Content;
                desk.TransferText("新回复","note",note);
                Check(window.Content!=before && Find<TextBox>((DependencyObject)window.Content).Single().Text.Contains("新回复"),
                    "内容未在目标窗口刷新");
                desk.Undo();
                Check(desk.Model.Theme=="night" && desk.Model.Widgets.Single(w=>w.Key=="n").Text.Contains("新回复") &&
                    desk.Model.Widgets.Single(w=>w.Key=="t").Tasks.Count==1,"撤销回滚了后续内容");
                desk.TransferText("作为新清单","todo",null);
                desk.Undo();
                Check(desk.Model.Widgets.Any(w=>w.Archived && w.Tasks.Any(t=>t.Text=="作为新清单")),"撤销丢失新建清单");
                desk.Restore();
                desk.Home.Switch(true);
                var panel=(FrameworkElement)desk.Home.Content; desk.Home.Content=null;
                try
                {
                    var frame=new Border { Background=View.Brush(View.Paper),Child=panel };
                    LayoutTest.Render(frame,1040,1020,Path.Combine(output,"第五阶段组件中心.png"));
                    LayoutTest.Render(frame,760,740,Path.Combine(output,"第五阶段窄屏.png"));
                    Check(Find<Button>(frame).Count(b=>AutomationProperties.GetName(b)=="添加快递查询")==1,"快递组件没有注册");
                    frame.Child=null;
                }
                finally { desk.Home.Content=panel; }
            }
            string warning;
            var loaded=new LayoutFile(folder).Load(out warning);
            Check(warning=="" && loaded.Presets.Count==1 && loaded.Presets[0].Slots.Single(s=>s.Key=="n").Left==24 &&
                loaded.Widgets.Single(w=>w.Kind=="parcel").Parcels.Single().Note=="模拟运单" &&
                File.ReadAllText(file+".v040")==old && File.ReadAllText(file+".v030")=="旧版归档","模板、运单或历史备份重载失败");
            Console.WriteLine("通过：0.4.0 迁移、三套预设、保存并切换布局、锁定、撤销保留、部署入口、转存与取件提醒。");
        }
    }
}

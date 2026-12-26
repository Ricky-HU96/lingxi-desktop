using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LingxiDesk
{
    // 复用布局测试创建的模拟图标，独立读写本轮的临时布局，始终在离屏控件上操作。
    internal static class PhaseTwo
    {
        const string Note = "周五 · 设计讨论会\r\n确认配色和图标尺寸，带上两版原型。";
        const string Draft = "会后发送记录";

        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("第二阶段测试失败：" + message);
        }

        static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (T child in Children<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }

        static void Arrange(FrameworkElement element, int w, int h)
        {
            element.Measure(new Size(w,h));
            element.Arrange(new Rect(0,0,w,h));
            element.UpdateLayout();
        }

        static void Click(FrameworkElement root, string name)
        {
            var button = Children<Button>(root).SingleOrDefault(b=>AutomationProperties.GetName(b)==name);
            Check(button != null && button.IsEnabled, "按钮不可用：" + name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void Choose(ContextMenu menu, string name)
        {
            var option = menu.Items.OfType<MenuItem>().SingleOrDefault(m=>
                (m.Header as string)==name || AutomationProperties.GetName(m)==name);
            Check(option!=null && option.IsEnabled,"菜单不可用：" + name);
            option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        static void Legacy(string path)
        {
            var storage = new LayoutFile(path);
            string file = Path.Combine(path,"layout.xml");
            File.WriteAllText(file,
                "<Layout><Auto>false</Auto><Size>44</Size><Opacity>75</Opacity>" +
                "<Zones><Zone><Key>old</Key><Title>常用资料</Title><Left>37</Left><Top>99</Top>" +
                "<Tint>3</Tint><Locked>true</Locked><Placed>true</Placed></Zone></Zones>" +
                "<Places><Placement><Item>sample</Item><Target>old</Target><Pinned>true</Pinned></Placement></Places></Layout>");
            byte[] original = File.ReadAllBytes(file);
            string warning;
            var model = storage.Load(out warning);
            var zone = model.Find("old");
            Check(warning=="" && model.Widgets.Count==0 && model.Theme=="mist" && model.For("sample")=="old" &&
                model.Places.Single().Pinned && !model.Auto && model.Size==44 && model.Opacity==75 &&
                zone.Locked && zone.Placed && zone.Left==37 && zone.Top==99 && zone.Tint==3,"旧布局字段丢失");
            model.AddWidget("note").Text = "首次升级";
            storage.Save(model);
            storage.Save(storage.Load(out warning));
            Check(File.ReadAllBytes(file+".v010").SequenceEqual(original),"原版备份被覆盖");
        }

        static void Batches(DeskController c)
        {
            var docs = c.Model.Category("文档");
            var photos = c.Model.Category("图片");
            var folders = c.Model.Category("文件夹");
            var a = c.In(docs).Select(x=>x.Id).ToArray();
            var b = c.In(photos).Select(x=>x.Id).ToArray();
            var dest = c.In(folders).Select(x=>x.Id).ToArray();
            c.Pick(a[2],docs,false,false);
            c.Pick(a[0],docs,false,true);
            Check(c.PickedFor(null).SequenceEqual(a.Take(3)), "反向连续选择");
            c.Pick(a[1],docs,true,false);
            c.Pick(b[1],photos,true,false);
            var batch = c.PickedFor(a[2]);
            Check(batch.SequenceEqual(new [] {a[0],a[2],b[1]}) &&
                c.PickedFor(dest[0]).SequenceEqual(new [] {dest[0]}), "跨分区多选顺序或取消单项");
            c.MoveItems(batch,folders.Key,dest[1]);
            Check(c.Selected.Count==0 && c.In(folders).Select(x=>x.Id).SequenceEqual(
                dest.Take(1).Concat(batch).Concat(dest.Skip(1))),"批量插入位置错误");
            c.MoveItems(batch,folders.Key,dest[0]);
            c.MoveItems(batch,folders.Key,batch[1]);
            Check(c.In(folders).Select(x=>x.Id).SequenceEqual(batch.Concat(dest)), "区内排序或落在已选项上");
            c.Undo();
            Check(c.In(folders)[0].Id==dest[0] && c.In(folders).Count==batch.Length+dest.Length,"排序撤销");
            c.Undo();
            Check(c.In(docs).Select(x=>x.Id).SequenceEqual(a) && c.In(photos).Select(x=>x.Id).SequenceEqual(b) &&
                c.In(folders).Select(x=>x.Id).SequenceEqual(dest), "整批撤销未还原每个源分区");

            docs = c.Model.Find(docs.Key);
            Choose(c.ItemOptions(c.Items[a[0]],docs),"全选本区图标");
            Check(c.Selected.SetEquals(a),"右键全选本区");
            Choose(c.ItemOptions(c.Items[a[0]],docs),"移出分区（放入未分类）");
            var inbox = c.VisibleZones().Single(z=>z.Type==Layout.Inbox);
            Check(c.In(inbox).Select(x=>x.Id).SequenceEqual(a),"移出分区顺序错误");
            c.SelectGroup(inbox);
            Choose(c.ItemOptions(c.Items[a[0]],inbox),"按类型归类");
            Check(!c.VisibleZones().Contains(inbox) && c.In(docs).Count==a.Length,"未分类清空后仍显示");
            inbox.Fold = true;
            c.Change(delegate { c.Model.Remove(docs); });
            Check(c.Model.Find(docs.Key)==null && c.VisibleZones().Contains(inbox) && !inbox.Fold &&
                c.In(inbox).Count==a.Length,"移除分区未展开未分类");
            c.Undo();
            Check(c.Model.Find(docs.Key)!=null && !c.VisibleZones().Any(z=>z.Type==Layout.Inbox) &&
                c.In(docs).Select(x=>x.Id).SequenceEqual(a),"撤销移除后分区内容丢失");
        }

        static void Offline(DeskController c, List<DeskItem> items)
        {
            string id = items.First().Id;
            c.MoveItems(new [] { id },null,null);
            var inbox = c.VisibleZones().Single(z=>z.Type==Layout.Inbox);
            c.SelectGroup(inbox);
            var saved = c.Model.Places.Select(p=>p.Item).ToArray();
            c.Accept(new List<DeskItem>(),true);
            Check(c.Items.Count==0 && c.Selected.Count==0 && !c.VisibleZones().Contains(inbox) &&
                c.Model.For(id)==inbox.Key && c.Model.Places.Select(p=>p.Item).SequenceEqual(saved),
                "桌面暂时为空时丢失离线图标或仍显示空的未分类");
            c.Accept(items,true);
            Check(c.VisibleZones().Contains(inbox) && c.In(inbox).Single().Id==id &&
                c.Model.Places.Select(p=>p.Item).SequenceEqual(saved),"离线后找回的图标位置错误");
            c.Undo();
        }

        // 仅取出主窗体内的控件树进行排版，始终不调用显示或桌面接管。
        static void Preview(DeskController c, string file, bool widgets)
        {
            var content = (FrameworkElement)c.Home.Content;
            c.Home.Content = null;
            var paper = new Border { Background = View.Brush(View.Paper), Child = content, UseLayoutRounding = true };
            try
            {
                LayoutTest.Render(paper,1040,widgets ? 840 : 930,file);
                if (widgets)
                {
                    Check(!Children<TextBox>(paper).Any() && Children<TextBlock>(paper).Any(t=>t.Text==Note),
                        "组件中心未显示只读便签");
                }
                else
                {
                    var tiles = Children<Button>(paper).Where(b=>b.Tag is DeskItem).ToList();
                    Check(tiles.Count==c.Items.Count && tiles.All(b=>
                        (AutomationProperties.GetItemStatus(b)=="已选择")==c.Selected.Contains(((DeskItem)b.Tag).Id)),
                        "多选高亮与实际选择不一致");
                }
            }
            finally { paper.Child = null; c.Home.Content = content; }
        }

        static void SetTheme(DeskController c, Zone zone, string name)
        {
            var menu = new ContextMenu();
            c.FillThemes(menu,zone);
            Choose(menu,name);
        }

        static void Themes(DeskController c, string output)
        {
            c.Home.Switch(false);
            foreach (var theme in Appearance.All)
            {
                SetTheme(c,null,theme.Name);
                Check(c.Model.Theme==theme.Id && c.VisibleZones().All(z=>Appearance.For(c.Model,z)==theme),
                    "全局主题：" + theme.Name);
            }
            SetTheme(c,null,"柔雾");
            var apps = c.Model.Category("应用");
            var docs = c.Model.Category("文档");
            SetTheme(c,apps,"夜幕");
            SetTheme(c,c.Model.Category("文件夹"),"流光");
            SetTheme(c,c.Model.Category("图片"),"暖白");
            SetTheme(c,c.Model.Category("音视频"),"经典分栏");
            SetTheme(c,docs,"夜幕");
            SetTheme(c,docs,"跟随分区主题");
            Check(Appearance.For(c.Model,apps).Dark && Appearance.For(c.Model,docs).Id=="mist","分区主题互相影响");
            Click((FrameworkElement)c.Home.Content,"多选");
            Check(c.Picking,"多选按钮未生效");
            c.Pick(c.In(apps)[0].Id,apps,false,false);
            c.Pick(c.In(docs)[0].Id,docs,true,false);
            c.Pick(c.In(docs)[1].Id,docs,true,false);
            Preview(c,Path.Combine(output,"分区主题预览.png"),false);
            c.ClearPicks();
        }

        static FrameworkElement Editor(DeskController c, Zone z)
        {
            var panel = WidgetContent.Build(z,c.SaveLater,false);
            Arrange(panel,258,196);
            return panel;
        }

        static void HiddenNote(DeskController c, Zone note)
        {
            var window = new ZoneWindow(c,note);
            try
            {
                var panel = (FrameworkElement)window.Content;
                Arrange(panel,318,256);
                var editor = Children<TextBox>(panel).Single();
                editor.Text = Note;
                editor.Select(1,3);
                window.Bind(note);
                Check(window.Content==panel && editor.SelectionStart==1 && editor.SelectionLength==3,
                    "普通刷新重建了输入框或丢掉选区");
                Click(panel,"折叠");
                window.Bind(note);
                Check(note.Fold && window.Height==48 && note.Text==Note,"折叠丢失便签或高度错误");
                Click((FrameworkElement)window.Content,"展开");
                window.Bind(note);
                panel = (FrameworkElement)window.Content;
                Arrange(panel,318,256);
                Check(!window.IsVisible && !note.Fold && window.Height>=note.MinHeight &&
                    Children<TextBox>(panel).Single().Text==Note,"展开后未恢复便签");
            }
            finally { window.Dismiss(); }
        }

        static void TestTodo(DeskController c, Zone todo)
        {
            var root = Editor(c,todo);
            var entry = Children<TextBox>(root).Single();
            entry.Text = "  ";
            Check(!Children<Button>(root).Single(b=>AutomationProperties.GetName(b)=="添加待办（回车）").IsEnabled,
                "纯空格被允许提交");
            foreach (string text in new [] { "整理会议资料", "提交项目方案", "核对演示文件", "临时项" })
            {
                entry.Text = text;
                Click(root,"添加待办（回车）");
                Arrange(root,258,196);
            }
            var check = Children<CheckBox>(root).First();
            check.IsChecked = true;
            check.IsChecked = false;
            Check(!todo.Tasks[0].Done && entry.Text=="","待办取消完成或清空输入失败");
            check.IsChecked = true;
            Click(root,"删除待办 临时项");
            entry.Text = Draft;
            Check(todo.Tasks.Count==3 && todo.Tasks[0].Done && todo.Tasks[2].Text=="核对演示文件" &&
                Children<TextBox>(Editor(c,todo)).Single().Text==Draft,"勾选、删除或草稿重绑失败");
        }

        static void Widgets(DeskController c, string output)
        {
            c.Home.Switch(true);
            var gallery = WidgetCatalog.Gallery(c);
            Arrange(gallery,990,140);
            foreach (var def in WidgetCatalog.Basic.Where(d=>d.Kind!="weather")) Click(gallery,"添加"+def.Name);
            Check(c.Model.Widgets.Count==4 && c.VisiblePanels().Count==c.VisibleZones().Count+4,"组件未进入布局");
            var note = c.Model.Widgets.Single(w=>w.Kind=="note");
            var todo = c.Model.Widgets.Single(w=>w.Kind=="todo");
            var calendar = Editor(c,c.Model.Widgets.Single(w=>w.Kind=="calendar"));
            var month = Children<TextBlock>(calendar).Single(t=>t.Text.Contains("年"));
            string initial = month.Text;
            Click(calendar,"下个月");
            Check(month.Text!=initial,"切换下月");
            Click(calendar,"上个月");
            Check(month.Text==initial,"切换上月");
            Click(calendar,"上个月"); Click(calendar,"今天");
            Check(month.Text==initial && WidgetContent.FirstWeekday(new DateTime(2024,2,29))==3,"返回今天或闰月错位");
            var clock = Editor(c,c.Model.Widgets.Single(w=>w.Kind=="clock"));
            Check(Children<TextBlock>(clock).Any(t=>t.Text.Length==5 && t.Text[2]==':'),"时钟没有显示时间");
            HiddenNote(c,note);
            c.Change(delegate { note.Tint=2; });
            Children<TextBox>(Editor(c,note)).Single().Text = Note+"。";
            TestTodo(c,todo);
            c.Undo();
            note = c.Model.Widgets.Single(w=>w.Key==note.Key);
            todo = c.Model.Widgets.Single(w=>w.Key==todo.Key);
            Check(note.Text==Note+"。" && todo.Tasks.Count==3 && todo.Text==Draft,"撤销布局回滚了组件编辑");
            Children<TextBox>(Editor(c,note)).Single().Text = Note;
            c.Arrange();
            Check(c.VisiblePanels().All(w=>w.Placed && PlacementGrid.Resolve(w).Width>=w.MinWidth &&
                PlacementGrid.Resolve(w).Height>=w.MinHeight),"组件和分区未按最小尺寸摆放");
            c.Home.Switch(true);
            Preview(c,Path.Combine(output,"组件中心预览.png"),true);

            foreach (var def in WidgetCatalog.Basic.Where(d=>d.Kind!="weather")) Click(gallery,"添加"+def.Name);
            Check(c.Model.Widgets.Select(w=>w.Title).Distinct().Count()==8 &&
                c.Model.Widgets.GroupBy(w=>w.Kind).All(g=>g.Count()==2),"重复添加的组件不独立");
            var second = c.Model.Widgets.Last(w=>w.Kind=="todo");
            var editor = Editor(c,second);
            Children<TextBox>(editor).Single().Text = "取快递";
            Click(editor,"添加待办（回车）");
            Check(second.Tasks.Count==1 && todo.Tasks.Count==3 && todo.Text==Draft,"多个清单内容串联");
            c.Undo();
            Check(c.Model.Widgets.Any(w=>w.Key==second.Key && w.Archived && w.Tasks.Count==1),
                "撤销新增组件后已写内容不可找回");
            note = c.Model.Widgets.Single(w=>w.Key==note.Key);
            c.HideWidget(note);
            Check(!c.VisiblePanels().Contains(note) && note.Text==Note,"移除便签丢失内容");
        }

        static void PanelModes(DeskController c)
        {
            // 测试目录模式下只创建隐藏窗口，不改变资源管理器的图标状态。
            c.Home.Switch(true);
            Click((FrameworkElement)c.Home.Content,"仅显示组件");
            Check(c.WidgetsOnly && c.Active && c.Windows.Count==8 && c.Windows.Values.All(w=>!w.IsVisible)
                  && c.Model.Zones.All(z=>!c.Windows.ContainsKey(z.Key)), "仅组件模式意外创建了图标窗口");
            var single = c.VisiblePanels().First();
            c.HideWidget(single);
            Check(c.Windows.Count==7 && !c.Windows.ContainsKey(single.Key),"移除组件未关闭对应窗口");
            c.RestoreWidget(single);
            Check(c.Windows.Count==8 && c.Windows.ContainsKey(single.Key),"恢复组件未重建窗口");
            c.Toggle();
            Check(!c.WidgetsOnly && !c.Active && c.Windows.Count==0,"结束组件模式后有窗口残留");
            c.Home.Switch(false);
            c.Toggle();
            var inbox = c.Model.Category(Layout.Inbox);
            Check(c.Active && !c.WidgetsOnly && c.Windows.Count==c.VisibleZones().Count+8 &&
                !c.Windows.ContainsKey(inbox.Key), "完整模式窗口组成错误");
            var group = c.Model.Category("图片");
            c.SelectGroup(group);
            Click((FrameworkElement)c.Home.Content,"移出分区");
            Check(c.Windows.ContainsKey(inbox.Key) && c.In(inbox).Count==3,"批量移出未显示未分类窗口");
            c.Undo();
            Check(!c.Windows.ContainsKey(inbox.Key) && c.In(group).Count==3,"撤销后空未分类窗口未隐藏");
            c.Toggle();
        }

        internal static void Run(string output, string path, string source, List<DeskItem> items)
        {
            Legacy(Path.Combine(path,"升级前布局"));
            string folder = Path.Combine(path,"第二阶段");
            using (var c = new DeskController(folder,source))
            {
                c.Accept(items,true);
                Batches(c);
                Offline(c,items);
                Themes(c,output);
                Widgets(c,output);
                Check(!c.Active && !c.Home.IsVisible && c.Windows.Count==0,"离屏测试意外启用桌面");
            }
            using (var c = new DeskController(folder,source))
            {
                c.Accept(items,true);
                Check(c.Model.Theme=="mist" && c.Model.Category("应用").Theme=="night" &&
                    c.Model.Category("文件夹").Theme=="glow","主题重启后丢失");
                var note = c.Model.Widgets.Single(w=>w.Kind=="note" && w.Archived);
                var todo = c.Model.Widgets.Single(w=>w.Kind=="todo" && !w.Archived);
                var extra = c.Model.Widgets.Single(w=>w.Kind=="todo" && w.Archived);
                c.RestoreWidget(note); c.RestoreWidget(extra);
                Check(note.Text==Note,"重载时多行便签内容或回车换行序列发生变化");
                Check(c.VisiblePanels().Count==c.VisibleZones().Count+8 && note.Placed &&
                    todo.Tasks.Count==3 && todo.Tasks[0].Done && todo.Text==Draft && extra.Tasks.Single().Text=="取快递",
                    "重新启动后未能恢复便签或待办");
                PanelModes(c);
                Check(!c.Active && !c.Home.IsVisible && c.Windows.Count==0,"测试重载意外启用桌面");
            }
            Console.WriteLine("通过：旧版备份、多选与批量排序、撤销、未分类、五种主题、四类组件、重复实例、草稿与内容恢复。");
        }
    }
}

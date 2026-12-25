using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace LingxiDesk
{
    internal sealed class DeskController : IDisposable
    {
        internal Layout Model;
        internal readonly Dictionary<string, DeskItem> Items = new Dictionary<string, DeskItem>();
        internal readonly Dictionary<string, ZoneWindow> Windows = new Dictionary<string, ZoneWindow>();
        internal readonly Home Home;
        internal readonly string TestFolder;
        internal bool Active { get; private set; }
        internal bool Ready { get; private set; }
        internal string LastMessage = "";
        internal bool CanUndo { get { return history.Count != 0; } }
        readonly LayoutFile storage;
        readonly List<Layout> history = new List<Layout>();
        readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
        readonly Dictionary<string,string> renames = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        readonly DispatcherTimer schedule = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        readonly DispatcherTimer flush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        NativeDesk native;
        Forms.NotifyIcon tray;
        bool busy, again, disposed;
        int ticks;
        string screens;

        internal DeskController(string folder, string test)
        {
            TestFolder = test;
            storage = new LayoutFile(folder);
            Model = storage.Load(out LastMessage);
            Home = new Home(this);
            Home.Refresh();
            flush.Tick += delegate { flush.Stop(); Save(); };
            schedule.Tick += delegate { schedule.Stop(); Read(false); };
            timer.Tick += delegate {
                if (Active && native != null && !native.Check())
                {
                    Restore();
                    Show();
                    View.Notice("系统桌面状态发生变化，已停止分区显示。请检查原图标，再重新启用整理。");
                }
                if (Active && screens != PlacementGrid.Signature())
                {
                    screens = PlacementGrid.Signature();
                    foreach (var panel in Windows.Values) panel.Position();
                }
                if (++ticks % 15 == 0) Read(false);
            };
        }

        internal void Start()
        {
            if (TestFolder == null)
            {
                tray = new Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location),
                    Text = "灵犀桌面整理", Visible = true };
                tray.DoubleClick += delegate { Show(); };
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("打开整理面板", null, delegate { Show(); });
                menu.Items.Add("刷新图标", null, delegate { Read(true); });
                menu.Items.Add("还原系统桌面", null, delegate { Restore(); Show(); });
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("还原桌面并退出", null, delegate { Quit(); });
                tray.ContextMenuStrip = menu;
                foreach (var dir in new [] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) }.Distinct(StringComparer.OrdinalIgnoreCase))
                    Watch(dir);
            }
            Home.Show();
            timer.Start();
            Read(true);
        }

        internal void Show()
        {
            if (disposed) return;
            if (!Home.IsVisible) Home.Show();
            if (Home.WindowState == WindowState.Minimized) Home.WindowState = WindowState.Normal;
            Home.Activate();
        }

        void Watch(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                var watch = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Attributes };
                FileSystemEventHandler changed = delegate(object s, FileSystemEventArgs e) {
                    Home.Dispatcher.BeginInvoke(new Action(delegate {
                        if (disposed) return;
                        var rename = e as RenamedEventArgs;
                        if (rename != null)
                        {
                            string origin;
                            if (!renames.TryGetValue(rename.OldFullPath, out origin)) origin = rename.OldFullPath;
                            renames[rename.FullPath] = origin;
                        }
                        schedule.Stop(); schedule.Start();
                    }));
                };
                watch.Created += changed; watch.Deleted += changed; watch.Changed += changed;
                watch.Renamed += delegate(object s, RenamedEventArgs e) { changed(s, e); };
                watch.EnableRaisingEvents = true;
                watchers.Add(watch);
            }
            catch (Exception) { LastMessage = "部分目录无法实时监测，已改用定期刷新。"; }
        }

        internal void Read(bool force)
        {
            if (disposed) return;
            if (busy) { again = true; return; }
            busy = true;
            var thread = new Thread(new ThreadStart(delegate {
                List<DeskItem> list = null;
                Exception error = null;
                try { list = DeskItems.Read(TestFolder); }
                catch (Exception ex) { error = ex; }
                if (Home.Dispatcher.HasShutdownStarted) return;
                Home.Dispatcher.BeginInvoke(new Action(delegate {
                    if (disposed) return;
                    busy = false;
                    if (error != null)
                    {
                        if (Active) { Restore(); Show(); }
                        LastMessage = "无法读取桌面，请刷新重试。";
                        Ready = false;
                        Home.Refresh();
                        if (force) View.Notice(LastMessage + Environment.NewLine + error.Message);
                    }
                    else Accept(list, force);
                    if (again) { again = false; Read(true); }
                }));
            }));
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
        }

        internal void Accept(List<DeskItem> list, bool force)
        {
            bool same = Ready && Items.Count == list.Count && list.All(i=>Items.ContainsKey(i.Id) &&
                Items[i.Id].Name == i.Name && Items[i.Id].Category == i.Category);
            if (same && !force && renames.Count == 0) return;
            foreach (var item in list)
            {
                string old;
                if (String.IsNullOrEmpty(item.Path) || !renames.TryGetValue(item.Path, out old)) continue;
                var prior = Items.Values.FirstOrDefault(x => String.Equals(x.Path, old, StringComparison.OrdinalIgnoreCase));
                if (prior == null || item.Id == prior.Id || list.Any(x=>x.Id == prior.Id)) continue;
                foreach (var l in history.Concat(new [] { Model }))
                {
                    var p = l.Places.FirstOrDefault(x => x.Item == prior.Id);
                    if (p == null) continue;
                    l.Places.RemoveAll(x => x.Item == item.Id);
                    p.Item = item.Id;
                }
            }
            renames.Clear();
            Items.Clear();
            foreach (var item in list) Items[item.Id] = item;
            Model.Sync(list, false);
            Ready = true;
            if (LastMessage.StartsWith("无法读取桌面")) LastMessage = "";
            Save();
            Update();
        }

        internal List<DeskItem> In(Zone z)
        {
            return Model.Places.Where(p => p.Target == z.Key && Items.ContainsKey(p.Item)).Select(p=>Items[p.Item]).ToList();
        }

        internal void Remember()
        {
            if (history.Count >= 30) history.RemoveAt(0);
            history.Add(Model.Copy());
        }

        internal void Change(Action change)
        {
            Remember();
            change();
            Save(); Update();
        }

        internal void Undo()
        {
            if (!CanUndo) return;
            Model = history.Last();
            history.RemoveAt(history.Count - 1);
            Model.Sync(Items.Values.ToList(), false);
            Save(); Update();
        }

        internal void SaveLater() { flush.Stop(); flush.Start(); }

        void Save()
        {
            try
            {
                storage.Save(Model);
                if (LastMessage.StartsWith("保存失败")) LastMessage = "";
            }
            catch (Exception ex)
            {
                LastMessage = "保存失败，当前布局暂留内存。";
                Home.Status(LastMessage + ex.Message);
            }
        }

        internal void Update()
        {
            Home.Refresh();
            if (!Active) return;
            foreach (var key in Windows.Keys.ToList())
            {
                if (Model.Find(key) != null) continue;
                Windows[key].Dismiss(); Windows.Remove(key);
            }
            PlacementGrid.Assign(Model, false);
            foreach (var z in Model.Zones)
            {
                ZoneWindow w;
                if (!Windows.TryGetValue(z.Key, out w))
                {
                    Windows[z.Key] = w = new ZoneWindow(this, z);
                    w.Position();
                    w.Show();
                    w.SendBack();
                }
                else w.Bind(z);
            }
            SaveLater();
        }

        internal void Arrange()
        {
            Change(delegate { PlacementGrid.Assign(Model, true); });
        }

        internal void Toggle()
        {
            if (Active) { Restore(); Show(); return; }
            if (!Ready) return;
            if (TestFolder == null)
            {
                if (!NativeDesk.Available) { View.Notice("暂时无法识别系统桌面，已保留预览。请等待资源管理器就绪后重试。"); return; }
                if (Items.Count == 0 && NativeDesk.IconsVisible)
                { View.Notice("暂未读到可整理的桌面项目。请添加图标后点刷新。"); return; }
                if (MessageBox.Show(Home, "将显示整理后的分区，临时隐藏原有桌面图标。文件位置保持不变。\n\n从任一分区的「…」或托盘菜单可随时还原。退出程序也会还原。\n\n现在启用吗？",
                    "启用桌面整理", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            }
            try
            {
                // 先准备好每个分区窗口，最后才更改系统桌面的显示状态。
                Active = true;
                screens = PlacementGrid.Signature();
                Update();
                if (TestFolder == null)
                {
                    string error;
                    native = new NativeDesk();
                    if (!native.Begin(out error)) throw new InvalidOperationException(error);
                }
                Home.Hide();
            }
            catch (Exception ex) { Restore(); Show(); View.Notice("启用失败，已返回预览。\n" + ex.Message); }
        }

        internal void Restore()
        {
            Active = false;
            if (native != null) { native.Dispose(); native = null; }
            foreach (var w in Windows.Values.ToList()) w.Dismiss();
            Windows.Clear();
            if (!disposed) Home.Refresh();
        }

        internal void EditZone(Zone z)
        {
            Show();
            string value = View.Input(Home, z == null ? "新建分区" : "重命名分区", z == null ? "" : z.Title,
                s => Model.Zones.Any(other => other != z && other.Title == s));
            if (value == null) return;
            Change(delegate { if (z == null) Model.Create(value); else z.Title = value; });
        }

        internal void ZoneOptions(Zone z, FrameworkElement target)
        {
            var menu = new ContextMenu();
            View.Menu(menu, "重命名", delegate { EditZone(z); });
            View.Menu(menu, z.Locked ? "解锁位置" : "锁定位置", delegate { Change(delegate { z.Locked = !z.Locked; }); });
            View.Menu(menu, z.Fold ? "展开分区" : "折叠分区", delegate { Change(delegate { z.Fold = !z.Fold; }); });
            var colors = View.Menu(menu, "分区颜色", null);
            for (int j = 0; j < View.Labels.Length; j++)
            {
                int k = j;
                var option = View.Menu(colors, View.Labels[j], delegate { Change(delegate { z.Tint = k; }); }, j == z.Tint);
                option.Foreground = View.Brush(View.Colors[j]);
            }
            menu.Items.Add(new Separator());
            View.Menu(menu, "新建分区", delegate { EditZone(null); });
            if (z.Type != Layout.Inbox)
                View.Menu(menu, "移除分区", delegate {
                    if (MessageBox.Show("移除「" + z.Title + "」？其中的图标将回到「未分类」，原文件保持不变。",
                        "移除分区", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                        Change(delegate { Model.Remove(z); });
                });
            if (Active)
            {
                menu.Items.Add(new Separator());
                View.Menu(menu, "打开整理面板", Show);
                View.Menu(menu, "还原系统桌面", delegate { Restore(); Show(); });
            }
            View.Popup(target, menu);
        }

        internal void RunItem(DeskItem item, Action<DeskItem> action)
        {
            if (TestFolder != null) return;
            try { action(item); }
            catch (Exception ex) { View.Notice("没有完成这次操作。\n" + ex.Message); }
        }

        internal ContextMenu ItemOptions(DeskItem item, Zone z)
        {
            var menu = new ContextMenu();
            View.Menu(menu, "打开", delegate { RunItem(item, DeskItems.Open); });
            var sub = View.Menu(menu, "移至分区", null);
            foreach (var zone in Model.Zones)
            {
                var to = zone;
                View.Menu(sub, zone.Title, delegate { Change(delegate { Model.Move(item.Id, to.Key, null); }); }, zone == z);
            }
            View.Menu(menu, "按类型归类", delegate {
                Change(delegate {
                    var p = Model.Places.First(x => x.Item == item.Id);
                    p.Pinned = false; p.Target = Model.Category(item.Category).Key;
                });
            });
            menu.Items.Add(new Separator());
            if (!String.IsNullOrEmpty(item.Path) && Path.IsPathRooted(item.Path))
                View.Menu(menu, "打开所在位置", delegate { RunItem(item, DeskItems.Reveal); });
            View.Menu(menu, "属性", delegate { RunItem(item, DeskItems.Properties); });
            return menu;
        }

        internal void Quit()
        {
            if (disposed) return;
            Dispose();
            Application.Current.Shutdown();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Restore();
            timer.Stop(); schedule.Stop(); flush.Stop();
            foreach (var w in watchers) w.Dispose();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            if (Ready) Save();
            Home.ClosingApp = true;
        }
    }
}

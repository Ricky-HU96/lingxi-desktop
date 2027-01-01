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
    internal sealed partial class DeskController : IDisposable
    {
        internal Layout Model;
        internal readonly Dictionary<string, DeskItem> Items = new Dictionary<string, DeskItem>();
        internal readonly Dictionary<string, ZoneWindow> Windows = new Dictionary<string, ZoneWindow>();
        internal readonly Home Home;
        internal readonly LingxiClient Lingxi;
        internal readonly string TestFolder;
        internal bool Active { get; private set; }
        internal bool WidgetsOnly { get; private set; }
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
        internal bool Closed { get { return disposed; } }
        int ticks;
        string screens;

        internal DeskController(string folder, string test,LingxiClient client=null)
        {
            Lingxi=client ?? new LingxiClient();
            TestFolder = test;
            updateFolder=folder;
            Pref=DeskPreferences.Load(folder);
            storage = new LayoutFile(folder);
            LoadSearchOptions(folder);
            Model = storage.Load(out LastMessage);
            Home = new Home(this);
            hoverTimer.Tick+=delegate { ShowHover(); };
            Lingxi.Changed += delegate {
                if (!disposed && Home.WidgetsPage) Home.UpdateConnection();
            };
            Home.Refresh();
            flush.Tick += delegate {
                flush.Stop(); Save();
                if (Home.IsVisible && Home.WidgetsPage) Home.Refresh();
            };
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
                    Update();
                }
                RestoreOnLogin();
                ReleaseIdleIndex();
                Remind(DateTime.Now);
                if (++ticks % 15 == 0) { Read(false); PollWeather(); }
            };
        }

        internal void Start(string login=null)
        {
            if (TestFolder == null)
            {
                tray = new Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location),
                    Text = "灵犀桌面管家", Visible = true };
                tray.BalloonTipClicked+=delegate { ShowReminders(); };
                tray.DoubleClick += delegate { Show(); };
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("打开整理面板", null, delegate { Show(); });
                menu.Items.Add("组件中心", null, delegate { OpenWidgets(); });
                menu.Items.Add("待办与日程提醒",null,delegate { ShowReminders(); });
                menu.Items.Add("刷新图标", null, delegate { Read(true); });
                menu.Items.Add("关于软件", null, delegate { About(); });
                ScheduleUpdates();
                menu.Items.Add("还原系统桌面", null, delegate { Restore(); Show(); });
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("还原桌面并退出", null, delegate { Quit(); });
                tray.ContextMenuStrip = menu;
                foreach (var dir in new [] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) }.Distinct(StringComparer.OrdinalIgnoreCase))
                    Watch(dir);
            }
            BeginLogin(login);
            ApplyProfile();
            WarmSearch();
            timer.Start();
            Read(true);
        }

        internal void Show()
        {
            if (disposed) return;
            loginMode=null;
            if (!Home.IsVisible) { Home.Refresh(); Home.Show(); }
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
                        if (Active && !WidgetsOnly) { Restore(); Show(); }
                        LastMessage = "无法读取桌面，请刷新重试。";
                        Ready = false;
                        if (loginMode!=null) { loginMode=null; Show(); }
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
                if (Selected.Remove(prior.Id)) Selected.Add(item.Id);
                if (anchor == prior.Id) anchor = item.Id;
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
            Selected.RemoveWhere(id => !Items.ContainsKey(id));
            Model.Sync(list, false);
            PlaceArrivals(list);
            Ready = true;
            if (LastMessage.StartsWith("无法读取桌面")) LastMessage = "";
            Save();
            Update();
            if (loginMode!=null && retries==0) RestoreOnLogin();
        }

        internal List<DeskItem> In(Zone z)
        {
            return Model.Places.Where(p => p.Target == z.Key && Items.ContainsKey(p.Item)).Select(p=>Items[p.Item]).ToList();
        }

        internal void Remember()
        {
            if (history.Count >= 30) history.RemoveAt(0);
            history.Add(Model.Copy());
            Home.UpdateUndo();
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
            var latest = Model;
            Model = history.Last();
            history.RemoveAt(history.Count - 1);
            Model.KeepContent(latest);
            ClearPicks();
            Model.Sync(Items.Values.ToList(), false);
            Save(); Update();
        }

        internal void SaveLater() { flush.Stop(); flush.Start(); }

        void Save()
        {
            try
            {
                storage.Save(Model);
                SyncJob(false);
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
            Model.NormalizeStacks();
            FitDrawers();
            foreach (var panel in Model.Zones) if (panel.AutoFit || panel.FitWidth>0) Refit(panel);
            PruneWeather();
            Home.Refresh();
            if (!Active) return;
            var visible = VisiblePanels();
            if (WidgetsOnly && visible.Count == 0)
            {
                Restore();
                if (TestFolder == null) Show();
                return;
            }
            foreach (var key in Windows.Keys.ToList())
            {
                if (visible.Any(z=>z.Key == key)) continue;
                Windows[key].Dismiss(); Windows.Remove(key);
            }
            // 仅显示组件也预留已摆放的分区，切回完整桌面时尽量避免互相遮挡。
            var occupied = WidgetsOnly ? VisibleZones().Where(z=>z.Placed).Concat(visible).ToList() : visible;
            var appearing = Windows.Count == 0 ? null :
                visible.FirstOrDefault(z=>z.Type == Layout.Inbox && !Windows.ContainsKey(z.Key));
            PlacementGrid.Assign(occupied, false, appearing);
            FitDrawers();
            foreach (var z in visible)
            {
                ZoneWindow w;
                if (!Windows.TryGetValue(z.Key, out w))
                {
                    Windows[z.Key] = w = new ZoneWindow(this, z);
                    w.Position();
                }
                else w.Bind(z);
                if (TestFolder==null)
                {
                    if (z.StackHidden && w.IsVisible) w.Hide();
                    if (!z.StackHidden && !w.IsVisible) { w.Show(); w.SendBack(); if (z.StackId!=null) Fluent.Enter(w.Content as UIElement,167,0); }
                }
            }
            PollWeather();
            SaveLater();
        }

        internal void Arrange()
        {
            Change(delegate { PlacementGrid.Assign(VisiblePanels(), true); });
        }

        internal void Toggle()
        {
            if (Active) { Restore(); if (TestFolder == null) Show(); return; }
            if (!Ready) return;
            if (TestFolder == null)
            {
                if (!NativeDesk.Available) { View.Notice("暂时无法识别系统桌面，已保留预览。请等待资源管理器就绪后重试。"); return; }
                if (Items.Count == 0 && NativeDesk.IconsVisible)
                { View.Notice("暂未读到可整理的桌面项目。请添加图标后点刷新。"); return; }
                if (!View.Confirm(Home, "将显示整理后的分区，临时隐藏原有桌面图标。文件位置保持不变。\n\n从任一分区的「…」或托盘菜单可随时还原。退出程序也会还原。\n\n现在启用吗？",
                    "启用桌面整理", "立即启用")) return;
            }
            StartPanels(false);
        }

        internal void ShowWidgetsOnly()
        {
            if (Active || !Model.Widgets.Any(w => !w.Archived && WidgetCatalog.Known(w.Kind))) return;
            StartPanels(true);
        }

        void StartPanels(bool widgetsOnly)
        {
            try
            {
                // 先准备好每个分区窗口，最后才更改系统桌面的显示状态。
                WidgetsOnly = widgetsOnly;
                Active = true;
                screens = PlacementGrid.Signature();
                Update();
                // 仅显示组件时，既不启动桌面恢复进程，也不改变系统图标的可见性。
                if (!widgetsOnly && TestFolder == null)
                {
                    string error;
                    native = new NativeDesk();
                    if (!native.Begin(out error)) throw new InvalidOperationException(error);
                }
                if (TestFolder == null) Home.Hide();
            }
            catch (Exception ex)
            {
                Restore();
                if (TestFolder != null) throw;
                Show(); View.Notice("启用失败，已返回预览。\n" + ex.Message);
            }
        }

        internal void Restore()
        {
            EndHover(false);
            Active = false;
            WidgetsOnly = false;
            PruneWeather(true);
            if (native != null) { native.Dispose(); native = null; }
            foreach (var w in Windows.Values.ToList()) w.Dismiss();
            Windows.Clear();
            if (!disposed) Home.Refresh();
        }

        internal void EditZone(Zone z)
        {
            Show();
            string value = View.Input(Home, z == null ? "新建分区" : z.IsWidget ? "重命名组件" : "重命名分区", z == null ? "" : z.Title,
                s => Model.NameTaken(s,z)
                    || (s == Layout.Inbox && (z == null || z.Type != Layout.Inbox)));
            if (value == null) return;
            Change(delegate { if (z == null) Model.Create(value); else z.Title = value; });
        }

        internal void ZoneOptions(Zone z, FrameworkElement target)
        {
            View.Popup(target,ZoneMenu(z,target));
        }

        internal ContextMenu ZoneMenu(Zone z, FrameworkElement target)
        {
            var menu = new ContextMenu();
            if (z.IsWidget)
            {
                WidgetSettings(menu,z,Window.GetWindow(target));
                if (z.Kind=="note")
                    View.Menu(menu,"把便签转为待办",delegate { ShareText(target,Page(z).Body,true); }).IsEnabled=!String.IsNullOrWhiteSpace(Page(z).Body);
                if (menu.Items.Count>0 && !(menu.Items[menu.Items.Count-1] is Separator)) menu.Items.Add(new Separator());
            }
            View.Menu(menu, "重命名", delegate { EditZone(z); });
            View.Menu(menu, z.Locked ? "解锁位置" : "锁定位置", delegate { Change(delegate { bool next=!z.Locked; foreach (var part in z.DrawerId==null ? Model.Members(z) : Model.Drawer(z)) part.Locked=next; }); });
            View.Menu(menu, (z.Fold ? "展开" : "折叠") + (z.IsWidget ? "组件" : "分区"), delegate { ToggleFold(z); });
            if (!z.IsWidget)
            {
                DrawerMenu(menu,z);
            }
            else StackMenu(menu,z);
            var appearance=View.Menu(menu,"外观",null);
            AddThemeMenu(appearance,z);
            LocalAppearance(appearance,z);
            var colors = View.Menu(appearance, z.IsWidget ? "组件颜色" : "分区颜色", null);
            for (int j = 0; j < View.Labels.Length; j++)
            {
                int k = j;
                var option = View.Menu(colors, View.Labels[j], delegate { Change(delegate { z.Tint = k; }); }, j == z.Tint);
                option.Icon = new Border { Width=12,Height=12,CornerRadius=new CornerRadius(6),
                    Background=View.Brush(View.Colors[j]),BorderBrush=Fluent.Edge,BorderThickness=new Thickness(1) };
            }
            menu.Items.Add(new Separator());
            if (z.IsWidget)
            {
                View.Menu(menu, "添加组件", OpenWidgets);
                View.Menu(menu, "移除组件", delegate { HideWidget(z); });
            }
            else
            {
                View.Menu(menu, "全选本区图标", delegate { SelectGroup(z); }).IsEnabled = In(z).Count > 0;
                View.Menu(menu, "新建分区", delegate { EditZone(null); });
            }
            if (!z.IsWidget && z.Type != Layout.Inbox)
                View.Menu(menu, "移除分区", delegate {
                    string rules=Model.Rules.Any(r=>r.Target==z.Key) ? "指向本区的分类规则也将移除。" : "";
                    if (View.Confirm(Window.GetWindow(target),"移除「" + z.Title + "」？其中的图标将回到「未分类」，原文件保持不变。"+rules,
                        "移除分区", "移除"))
                        Change(delegate { Model.Remove(z); ClearPicks(); });
                });
            if (Active)
            {
                menu.Items.Add(new Separator());
                View.Menu(menu, "打开整理面板", Show);
                View.Menu(menu, WidgetsOnly ? "收起全部组件" : "还原系统桌面", delegate { Restore(); Show(); });
            }
            return menu;
        }

        internal void RunItem(DeskItem item, Action<DeskItem> action)
        {
            if (TestFolder != null) return;
            try { action(item); }
            catch (Exception ex) { View.Notice("没有完成这次操作。\n" + ex.Message); }
        }

        internal ContextMenu ItemOptions(DeskItem item, Zone z,Window owner=null)
        {
            var menu = new ContextMenu();
            string[] ids = PickedFor(item.Id);
            if (ids.Length == 1) View.Menu(menu, "打开", delegate { RunItem(item, DeskItems.Open); });
            else View.Menu(menu, "已选 " + ids.Length + " 项", null).IsEnabled = false;
            FileCommands(menu,ids,z,owner ?? Home);
            View.Menu(menu,"系统右键菜单…",delegate { NativeOptions(ids,owner ?? Home); }).InputGestureText="Shift + 右键";
            menu.Items.Add(new Separator());
            Destinations(View.Menu(menu, "移至分区", null), ids);
            if (ids.Any(id=>Model.Find(Model.For(id)).Type != Layout.Inbox))
                View.Menu(menu,"移出分区（放入未分类）",delegate { MoveItems(ids,null,null); });
            View.Menu(menu, "按类型归类", delegate { ClassifyItems(ids); });
            View.Menu(menu, "全选本区图标", delegate { SelectGroup(z); });
            if (ids.Length > 1)
            {
                View.Menu(menu,"取消选择", ClearPicks);
                return menu;
            }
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
            updateTimer.Stop();
            updateLifetime.Cancel();
            if (names!=null) names.Dispose();
            Lingxi.Disconnect();
            Restore();
            timer.Stop(); schedule.Stop(); flush.Stop();
            foreach (var w in watchers) w.Dispose();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            if (Ready) Save();
            if (Pref.AfterExit) SyncJob(true);
            Home.ClosingApp = true;
        }
    }
}

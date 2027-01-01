using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Serialization;

namespace LingxiDesk
{
    public sealed class DeskTask
    {
        public string Text;
        public bool Done;
        public string Id=Guid.NewGuid().ToString("N"),Details="",NoteId="",Repeat="",Steps="",Previous="";
        public long Due,Start,Alarm,Until;
        public string Parent="",Days="";
        public int Every=1,Remaining,AnchorDay;
        public bool Collapsed,FromDone;
        internal DeskTask Projection;
        public int Priority,Lead=-1;
        public bool Timed,Event,Notified;
        internal DateTime When { get { return Due==0 ? DateTime.MaxValue : new DateTime(Due); } }
        internal bool Late(DateTime now) { return !Done && Due>0 && (Timed ? When<now : When.Date<now.Date); }
        internal void Schedule()
        {
            Notified=false;
            Alarm=Done || Due==0 || Lead<0 ? 0 : (Event && Start>0 ? new DateTime(Start) : Timed ? When : When.Date.AddHours(9)).AddMinutes(-Lead).Ticks;
        }
        internal DeskTask Copy() { return (DeskTask)MemberwiseClone(); }
    }

    public sealed partial class Zone
    {
        public string Key, Title, Type, Monitor;
        public int Tint;
        public bool Fold, Locked, Placed, AutoFit, StackFront;
        public string StackId, DrawerId, InkOverride;
        public int DrawerOrder, Columns, OpacityOverride=-1;
        internal double FitWidth, FitHeight;
        internal bool StackHidden { get { return !String.IsNullOrEmpty(StackId) && !StackFront; } }
        public double Left, Top, Width = 336, Height = 228;

        public string Theme, Kind;
        public bool Archived;
        public string Text = "";
        public List<DeskTask> Tasks = new List<DeskTask>();
        public List<ParcelItem> Parcels = new List<ParcelItem>();
        internal int ContentRevision;
        public bool Clock12, ClockSeconds, NoSecondHand, HideDone;
        public string CalendarMode="月";
        public bool FollowAgenda, PublicAgenda;
        public int NoteSize = 14;
        public WeatherCity City;
        public WeatherReport Forecast;
        public long UpdatedUtc;
        public bool Paused;
        public int RefreshMinutes = 30;
        internal bool IsWidget { get { return !String.IsNullOrEmpty(Kind); } }
        internal bool Smart { get { return Kind=="chat" || Kind=="knowledge" || Kind=="search" || Kind=="ocr" || Kind=="parcel" || Kind=="progress" || Kind=="photos"; } }
        internal double MinWidth { get { return Smart ? 328 : IsWidget ? 272 : 206; } }
        internal double MinHeight { get { return Smart ? 290 : IsWidget ? (Kind == "clock" ? 202 : Kind == "weather" ? 270 : 252) : 132; } }
        public Zone Copy()
        {
            var zone = (Zone)MemberwiseClone();
            zone.CopyBook(this);
            zone.Tasks = Tasks.Select(t => t.Copy()).ToList();
            zone.Parcels = Parcels.Select(p => p.Copy()).ToList();
            return zone;
        }
    }

    public sealed class Placement
    {
        public string Item, Target;
        public bool Pinned;
        public Placement Copy() { return (Placement)MemberwiseClone(); }
    }

    // 图标只保存稳定标识与分区关系。组件文字保存在本机布局内，原文件不参与写入。
    public sealed partial class Layout
    {
        public int FormatVersion;
        public bool EnhancedPlanner;
        public bool Auto = true;
        public bool AlignPanels;
        internal int Alpha(Zone z) { return z.OpacityOverride>=0 ? z.OpacityOverride : Alpha(z.IsWidget); }
        internal string Ink(Zone z) { return z.InkOverride ?? (z.IsWidget ? WidgetLowInk : LowInk); }
        public int Size = 36;
        public int Opacity = 91;
        public string Theme = "mist";
        public string WidgetTheme;
        public int WidgetOpacity=-1;
        public string LowInk, WidgetLowInk;
        internal int Alpha(bool widgets) { return widgets && WidgetOpacity>=0 ? WidgetOpacity : Opacity; }
        internal string StyleId(bool widgets) { return widgets ? WidgetTheme ?? Theme : Theme; }
        internal void SplitAppearance()
        {
            if (WidgetTheme==null) WidgetTheme=Theme;
            if (WidgetOpacity<0) WidgetOpacity=Opacity;
        }
        public List<Zone> Zones = new List<Zone>();
        public List<Placement> Places = new List<Placement>();
        public List<Zone> Widgets = new List<Zone>();
        public List<DeskPreset> Presets = new List<DeskPreset>();
        internal const string Inbox = "未分类";
        static readonly string[] Types = { "应用", "文件夹", "文档", "图片", "音视频", "其他", Inbox };

        internal Layout Copy()
        {
            Layout c = (Layout)MemberwiseClone();
            c.Zones = Zones.Select(z => z.Copy()).ToList();
            c.Places = Places.Select(p => p.Copy()).ToList();
            c.Rules = Rules.Select(r=>r.Copy()).ToList();
            c.Widgets = Widgets.Select(z => z.Copy()).ToList();
            c.Presets = Presets.Select(p => p.Copy()).ToList();
            return c;
        }

        // 撤销布局不应回滚其间写下的便签和待办。撤销新增操作时，有内容的组件仍可找回。
        internal void KeepContent(Layout latest)
        {
            foreach (var w in latest.Widgets)
            {
                var previous = Widgets.FirstOrDefault(x => x.Key == w.Key);
                if (previous != null)
                {
                    previous.Text = w.Text;
                    previous.CopyBook(w);
                    previous.Tasks = w.Tasks.Select(t => t.Copy()).ToList();
                    previous.Parcels = w.Parcels.Select(p => p.Copy()).ToList();
                    // 城市与预报对象只整体替换。撤销其他布局变更时保留同一城市的新预报。
                    if (previous.City != null && previous.City == w.City && previous.UpdatedUtc < w.UpdatedUtc)
                    {
                        previous.UpdatedUtc = w.UpdatedUtc;
                        previous.Forecast = w.Forecast;
                    }
                }
                else if (w.Notes.Count>0 || w.Trash.Count>0 || w.Tasks.Count > 0 || w.Parcels.Count > 0 || !String.IsNullOrEmpty(w.Text))
                {
                    var copy = w.Copy(); copy.Archived = true; Widgets.Add(copy);
                }
            }
        }

        internal bool NameTaken(string title,Zone except=null)
        {
            return Zones.Concat(Widgets).Any(w=>w!=except && !w.Archived && w.Title==title);
        }

        internal void ForgetWidget(string key)
        {
            Widgets.RemoveAll(w=>w.Key==key);
            foreach (var preset in Presets) preset.Slots.RemoveAll(s=>s.Key==key);
            NormalizeStacks();
        }

        internal Zone AddWidget(string kind)
        {
            var def = WidgetCatalog.Get(kind);
            string title = def.Name;
            int seq = 1;
            while (NameTaken(title)) title = def.Name + " " + (++seq);
            var widget = new Zone { Kind = kind, Key = Guid.NewGuid().ToString("N"), Title = title,
                Tint = def.Tint, Width = 318, Height = def.Height };
            if (widget.Smart) widget.Width=370;
            if (kind=="calendar") widget.Width=366;
            Widgets.Add(widget);
            return widget;
        }

        internal Zone Find(string key) { return Zones.FirstOrDefault(z => z.Key == key); }
        internal string For(string id)
        {
            Placement p = Places.FirstOrDefault(x => x.Item == id);
            return p == null ? null : p.Target;
        }

        internal Zone Create(string title)
        {
            var zone = new Zone { Title = title.Trim(), Key = Guid.NewGuid().ToString("N"), Tint = Zones.Count % 6 };
            Zones.Add(zone);
            return zone;
        }

        internal Zone Category(string type)
        {
            if (!Types.Contains(type)) type = "其他";
            Zone zone = Zones.FirstOrDefault(z => z.Type == type);
            if (zone != null) return zone;
            string title = type == "应用" ? "常用软件" : type == "文档" ? "文档资料" : type;
            string unique = title;
            int n = 1;
            while (Zones.Any(z => z.Title == unique)) unique = title + " " + (++n);
            zone = Create(unique);
            zone.Type = type;
            zone.Tint = Array.IndexOf(Types, type) % 6;
            return zone;
        }

        internal bool Sync(List<DeskItem> items, bool classify)
        {
            bool changed = false;
            var old = Places.ToDictionary(p => p.Item);
            // 先按类别顺序建立分区，再保留桌面原始顺序。离线项目暂存，重新出现时回到原处。
            foreach (var item in items.OrderBy(i => Array.IndexOf(Types, i.Category)))
            {
                Placement p;
                bool exists = old.TryGetValue(item.Id, out p);
                if (exists && Find(p.Target) != null && (!classify || p.Pinned)) continue;
                var target = Auto || classify ? Match(item) ?? Category(item.Category) : Category(Inbox);
                if (!exists) { p = new Placement { Item = item.Id }; Places.Add(p); old[item.Id] = p; }
                if (p.Target != target.Key) { p.Target = target.Key; changed = true; }
            }
            return changed;
        }

        internal void Move(string item, string target, string before)
        {
            MoveMany(new [] { item }, target, before);
        }

        internal void MoveMany(IEnumerable<string> ordered, string target, string before)
        {
            var zone = Find(target);
            if (zone == null) return;
            var index = Places.ToDictionary(p=>p.Item);
            var batch = ordered.Distinct().Where(index.ContainsKey).Select(id=>index[id]).ToList();
            if (batch.Count == 0 || batch.Any(p=>p.Item == before)) return;
            var selected = new HashSet<Placement>(batch);
            Places.RemoveAll(selected.Contains);
            foreach (var p in batch) { p.Target = target; p.Pinned = true; }
            int slot = Places.FindIndex(x=>x.Item == before && x.Target == target);
            Places.InsertRange(slot < 0 ? Places.Count : slot, batch);
            if (zone.Type == Inbox) zone.Fold = false;
        }

        internal void Remove(Zone zone)
        {
            if (zone.Type == Inbox || !Zones.Contains(zone)) return;
            var batch = Places.Where(p=>p.Target == zone.Key).Select(p=>p.Item).ToList();
            if (batch.Count != 0) MoveMany(batch, Category(Inbox).Key, null);
            Rules.RemoveAll(rule=>rule.Target==zone.Key);
            Zones.Remove(zone);
        }

        internal void Validate()
        {
            if (Zones == null || Places == null || Widgets == null || Zones.Concat(Widgets).Any(z => z == null || String.IsNullOrEmpty(z.Key) ||
                String.IsNullOrWhiteSpace(z.Title) || Double.IsNaN(z.Top + z.Left + z.Width + z.Height) ||
                Double.IsInfinity(z.Top + z.Left + z.Width + z.Height)) ||
                Zones.Concat(Widgets).Select(z => z.Key).Distinct().Count() != Zones.Count + Widgets.Count ||
                Zones.Any(z=>z.IsWidget) || Widgets.Any(z=>!z.IsWidget || z.Tasks == null || z.Tasks.Any(t=>t==null)) ||
                Places.Any(p => p == null || String.IsNullOrEmpty(p.Item)) ||
                Places.Select(p => p.Item).Distinct().Count() != Places.Count)
                throw new InvalidDataException("布局内容不完整");
            Size = Math.Max(24, Math.Min(Size, 64));
            Opacity = Math.Max(0, Math.Min(Opacity, 100));
            SplitAppearance();
            WidgetOpacity = Math.Max(0,Math.Min(WidgetOpacity,100));
            NormalizeStacks();
            foreach (var panel in Zones.Concat(Widgets))
            {
                if (panel.OpacityOverride<0 || panel.OpacityOverride>100) panel.OpacityOverride=-1;
                if (panel.InkOverride!="auto" && panel.InkOverride!="dark" && panel.InkOverride!="light") panel.InkOverride=null;
                panel.Columns=Math.Max(0,Math.Min(40,panel.Columns));
            }
            NormalizeDrawers();
            if (Rules==null) Rules=new List<SortRule>();
            Rules.RemoveAll(r=>r==null || !r.Valid(this));
            if (Presets==null) Presets=new List<DeskPreset>();
            Presets.RemoveAll(p=>p==null || !p.Valid());
            foreach (var z in Zones.Concat(Widgets)) z.Tint = Math.Max(0, Math.Min(5, z.Tint));
            foreach (var w in Widgets)
            {
                if (w.Parcels==null) w.Parcels=new List<ParcelItem>();
                ParcelItem.Validate(w.Parcels);
                if (!new [] { 12,14,16,18,20 }.Contains(w.NoteSize)) w.NoteSize = 14;
                if (w.Kind != "weather") continue;
                if (w.RefreshMinutes != 15 && w.RefreshMinutes != 30 && w.RefreshMinutes != 60) w.RefreshMinutes = 30;
                if (w.City != null && !WeatherService.Valid(w.City)) w.City = null;
                if (w.City == null || w.Forecast == null || !WeatherService.Valid(w.Forecast) ||
                    w.UpdatedUtc <= 0 || w.UpdatedUtc > DateTime.MaxValue.Ticks)
                { w.Forecast = null; w.UpdatedUtc = 0; }
            }
        }
    }

    internal sealed class LayoutFile
    {
        readonly string file;
        static readonly XmlSerializer Format = new XmlSerializer(typeof(Layout));
        public LayoutFile(string dir)
        {
            Directory.CreateDirectory(dir);
            file = Path.Combine(dir, "layout.xml");
        }

        internal Layout Load(out string warning)
        {
            warning = "";
            foreach (var path in new [] { file, file + ".bak" })
            {
                if (!File.Exists(path)) continue;
                try
                {
                    using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16000000 }))
                    {
                        var result = (Layout)Format.Deserialize(reader);
                        // 旧版本用零表示跟随。新格式用负一表示跟随，零专指透明背景。
                        if (result.FormatVersion<13)
                        {
                            if (result.WidgetOpacity==0) result.WidgetOpacity=-1;
                            if (result.Zones!=null && result.Widgets!=null)
                                foreach (var panel in result.Zones.Concat(result.Widgets))
                                    if (panel!=null && panel.OpacityOverride==0) panel.OpacityOverride=-1;
                            foreach (var preset in result.Presets ?? new List<DeskPreset>())
                            {
                                if (preset==null) continue;
                                if (preset.WidgetOpacity==0) preset.WidgetOpacity=-1;
                                foreach (var slot in preset.Slots ?? new List<PanelSlot>())
                                    if (slot!=null && slot.OpacityOverride==0) slot.OpacityOverride=-1;
                            }
                        }
                        result.Validate();
                        // 首次升级另存旧版原始布局，轮换备份不会覆盖此文件。
                        if (result.FormatVersion==13 && !result.Widgets.Any(w=>w.LocalBook) && !File.Exists(file+".v070"))
                            File.Copy(path,file+".v070",false);
                        else if (result.FormatVersion == 12 && !File.Exists(file + ".v065"))
                            File.Copy(path,file + ".v065",false);
                        else if (result.FormatVersion == 11 && !File.Exists(file + ".v064"))
                            File.Copy(path,file + ".v064",false);
                        else if (result.FormatVersion == 10 && !File.Exists(file + ".v063"))
                            File.Copy(path,file + ".v063",false);
                        else if (result.FormatVersion == 9 && !File.Exists(file + ".v062"))
                            File.Copy(path,file + ".v062",false);
                        else if (result.FormatVersion == 8 && !File.Exists(file + ".v061"))
                            File.Copy(path,file + ".v061",false);
                        else if (result.FormatVersion == 7 && !File.Exists(file + ".v060"))
                            File.Copy(path,file + ".v060",false);
                        else if (result.FormatVersion == 6 && !File.Exists(file + ".v051"))
                            File.Copy(path,file + ".v051",false);
                        else if (result.FormatVersion == 5 && !File.Exists(file + ".v050"))
                            File.Copy(path,file + ".v050",false);
                        else if (result.FormatVersion == 4 && !File.Exists(file + ".v040"))
                            File.Copy(path,file + ".v040",false);
                        else if (result.FormatVersion == 3 && !File.Exists(file + ".v030"))
                            File.Copy(path,file + ".v030",false);
                        else if (result.FormatVersion == 0)
                        {
                            string original = file + (File.ReadAllText(path).Contains("<Widgets") ? ".v020" : ".v010");
                            if (!File.Exists(original)) File.Copy(path, original, false);
                        }
                        PlannerStore.Read(file,result);
                        if (!result.EnhancedPlanner && result.FormatVersion==13 && result.Widgets.Any(w=>w.Organizer && w.LocalBook)) {
                            // 本地事务库与布局必须成对保留。完整复制后一次改名，避免留下半套备份。
                            string dir=Path.GetDirectoryName(file), backup=Path.Combine(dir,"升级前-0.7.1");
                            if (!Directory.Exists(backup)) {
                                var stage=Directory.CreateDirectory(backup+"-"+Guid.NewGuid().ToString("N")).FullName;
                                File.Copy(Path.Combine(dir,"planner.db"),Path.Combine(stage,"planner.db"));
                                File.Copy(path,Path.Combine(stage,"layout.xml"));
                                Directory.Move(stage,backup);
                            }
                        }
                        if (path != file) warning = "上次布局损坏，已读取备份。";
                        return result;
                    }
                }
                catch (Exception ex)
                {
                    if (!(ex is InvalidOperationException || ex is InvalidDataException || ex is XmlException)) throw;
                    File.Move(path, path + ".invalid-" + Guid.NewGuid().ToString("N"));
                    warning = "布局文件损坏，已单独保留原文件。";
                }
            }
            return new Layout();
        }

        internal void ForgetBook(string key) { PlannerStore.Forget(file,key); }

        internal void Save(Layout model,bool purge=false)
        {
            model.Validate();
            model.FormatVersion = 13;
            model.EnhancedPlanner=true;
            string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var s = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    // 将回车转为字符引用，避免读取时多行便签的换行符被自动改写。
                    using (var writer = XmlWriter.Create(s, new XmlWriterSettings {
                        Encoding = new UTF8Encoding(false), Indent = true, NewLineHandling = NewLineHandling.Entitize }))
                        Format.Serialize(writer, PlannerStore.Prepare(file,model));
                    s.Flush(true);
                }
                // 彻底删除后，自动恢复用的副本同样不能带回此组件。版本升级快照单独保留。
                if (purge) File.Copy(tmp,file+".bak",true);
                if (File.Exists(file)) File.Replace(tmp, file, purge ? null : file + ".bak", true);
                else File.Move(tmp, file);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}

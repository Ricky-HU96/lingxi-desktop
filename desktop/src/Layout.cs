using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Serialization;

namespace LingxiDesk
{
    public sealed class Zone
    {
        public string Key, Title, Type, Monitor;
        public int Tint;
        public bool Fold, Locked, Placed;
        public double Left, Top, Width = 336, Height = 228;

        public Zone Copy() { return (Zone)MemberwiseClone(); }
    }

    public sealed class Placement
    {
        public string Item, Target;
        public bool Pinned;
        public Placement Copy() { return (Placement)MemberwiseClone(); }
    }

    // 只保存图标的稳定标识与分区关系。原文件的路径和内容均不参与写入。
    public sealed class Layout
    {
        public bool Auto = true;
        public int Size = 36;
        public int Opacity = 91;
        public List<Zone> Zones = new List<Zone>();
        public List<Placement> Places = new List<Placement>();
        internal const string Inbox = "未分类";
        static readonly string[] Types = { "应用", "文件夹", "文档", "图片", "音视频", "其他", Inbox };

        internal Layout Copy()
        {
            Layout c = (Layout)MemberwiseClone();
            c.Zones = Zones.Select(z => z.Copy()).ToList();
            c.Places = Places.Select(p => p.Copy()).ToList();
            return c;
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
                var target = Category(Auto || classify ? item.Category : Inbox);
                if (!exists) { p = new Placement { Item = item.Id }; Places.Add(p); old[item.Id] = p; }
                if (p.Target != target.Key) { p.Target = target.Key; changed = true; }
            }
            if (Zones.Count == 0) { Category(Inbox); changed = true; }
            return changed;
        }

        internal void Move(string item, string target, string before)
        {
            if (Find(target) == null || item == before) return;
            var p = Places.FirstOrDefault(x => x.Item == item);
            if (p == null) return;
            p.Target = target;
            p.Pinned = true;
            Places.Remove(p);
            int slot = Places.FindIndex(x => x.Item == before && x.Target == target);
            if (slot < 0) Places.Add(p); else Places.Insert(slot, p);
        }

        internal void Remove(Zone zone)
        {
            if (zone.Type == Inbox) return;
            var target = Category(Inbox);
            foreach (var p in Places.Where(p => p.Target == zone.Key)) { p.Target = target.Key; p.Pinned = true; }
            Zones.Remove(zone);
        }

        internal void Validate()
        {
            if (Zones == null || Places == null || Zones.Any(z => z == null || String.IsNullOrEmpty(z.Key) ||
                String.IsNullOrWhiteSpace(z.Title) || Double.IsNaN(z.Top + z.Left + z.Width + z.Height) ||
                Double.IsInfinity(z.Top + z.Left + z.Width + z.Height)) ||
                Zones.Select(z => z.Key).Distinct().Count() != Zones.Count ||
                Places.Any(p => p == null || String.IsNullOrEmpty(p.Item)) ||
                Places.Select(p => p.Item).Distinct().Count() != Places.Count)
                throw new InvalidDataException("布局内容不完整");
            Size = Math.Max(24, Math.Min(Size, 64));
            Opacity = Math.Max(50, Math.Min(Opacity, 100));
            foreach (var z in Zones) z.Tint = Math.Max(0, Math.Min(5, z.Tint));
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
                        result.Validate();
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

        internal void Save(Layout model)
        {
            model.Validate();
            string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var s = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    Format.Serialize(s, model);
                    s.Flush(true);
                }
                if (File.Exists(file)) File.Replace(tmp, file, file + ".bak", true);
                else File.Move(tmp, file);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}

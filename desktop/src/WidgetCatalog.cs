using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace LingxiDesk
{
    internal sealed class WidgetCatalog
    {
        internal readonly string Kind, Name, Icon, Description;
        internal readonly int Tint, Height;
        WidgetCatalog(string kind, string name, string icon, string description, int tint, int height)
        {
            Kind = kind; Name = name; Icon = icon; Description = description; Tint = tint; Height = height;
        }
        internal static readonly WidgetCatalog[] Basic = {
            new WidgetCatalog("weather","天气","\uE706","选城市看三日预报",0,300),
            new WidgetCatalog("clock","时钟","\uE823","切换 12 / 24 小时制",4,206),
            new WidgetCatalog("calendar","月历","\uE787","农历、日程与系统日历",1,476),
            new WidgetCatalog("note","便签","\uE70B","多条便签、分类和收藏",3,256),
            new WidgetCatalog("todo","待办清单","\uE9D5","时间提醒与月历联动",2,286)
        };
        internal static readonly WidgetCatalog[] Tools = {
            new WidgetCatalog("search","全盘快搜","\uE721","极速搜索与灵犀搜索",0,342),
            new WidgetCatalog("ocr","拖图取字","\uE8A5","本机离线文字识别",1,315),
            new WidgetCatalog("chat","灵犀聊天","\uE8BD","提问与连续对话",2,376),
            new WidgetCatalog("knowledge","知识库","\uE736","指定资料库问答",3,386),
            new WidgetCatalog("parcel","快递查询","\uE7B8","查物流与取件待办",3,340)
        };
        internal static readonly WidgetCatalog[] Library = {
            new WidgetCatalog("progress","建库进度","\uE9D9","查看主库与分库任务",1,355),
            new WidgetCatalog("photos","图片与人物","\uEB9F","按关键词或人物找图",2,392)
        };
        internal static readonly WidgetCatalog[] All = Basic.Concat(Tools).Concat(Library).ToArray();
        internal static bool Known(string kind) { return All.Any(w=>w.Kind == kind); }
        internal static WidgetCatalog Get(string kind) { return All.First(w=>w.Kind == kind); }

        static UniformGrid Buttons(DeskController c, WidgetCatalog[] definitions)
        {
            var gallery = new UniformGrid { Columns = 4, Margin = new Thickness(-5,0,-5,5) };
            foreach (var descriptor in definitions)
            {
                var def = descriptor;
                var button = View.Button("添加"+def.Name, null, delegate {
                    if (def.Kind == "weather") c.ChooseCity(null,c.Home);
                    else c.AddWidget(def.Kind);
                });
                button.Margin = new Thickness(5,0,5,7);
                button.Padding = new Thickness(5,7,5,7);
                var content = new StackPanel();
                var row = View.Row();
                row.HorizontalAlignment = HorizontalAlignment.Center;
                row.Children.Add(new Border { Background = View.Brush(View.Tints[def.Tint]), Padding = new Thickness(6),
                    CornerRadius = new CornerRadius(9), Child = View.Symbol(def.Icon,17,View.Colors[def.Tint]) });
                WidgetPalette.LightPopup((FrameworkElement)row.Children[0]);
                var title = View.Text(def.Name,14,View.Ink,true);
                title.Margin = new Thickness(7,0,8,0);
                row.Children.Add(title);
                row.Children.Add(View.Symbol("\uE710",12,View.Blue));
                content.Children.Add(row);
                var hint = View.Text(def.Description,11,View.Muted);
                hint.HorizontalAlignment = HorizontalAlignment.Center;
                hint.Margin = new Thickness(0,5,0,0);
                content.Children.Add(hint);
                button.Content = content;
                gallery.Children.Add(button);
            }
            return gallery;
        }

        internal static FrameworkElement Gallery(DeskController c)
        {
            var shell = new StackPanel { Margin = new Thickness(6,0,6,6) };
            Action<string,string[]> section=delegate(string label,string[] kinds) {
                var heading=View.Text(label,13,View.Muted,true);
                heading.Margin=new Thickness(1,0,0,6);
                shell.Children.Add(heading);
                shell.Children.Add(Buttons(c,kinds.Select(Get).ToArray()));
            };
            section("日常生活",new [] { "weather","clock","calendar","parcel" });
            section("效率工具",new [] { "note","todo","search","ocr" });
            section("灵犀服务  ·  需连接灵犀",new [] { "chat","knowledge","progress","photos" });
            var line = new DockPanel();
            var removed = c.Model.Widgets.Where(w=>w.Archived && Known(w.Kind)).ToList();
            if (removed.Count > 0)
            {
                Button show = View.Button("已移除（" + removed.Count + "）","\uE81C",delegate { },false,true);
                show.Click += delegate {
                    var menu = new ContextMenu();
                    foreach (var item in removed)
                    {
                        var widget = item;
                        string place = widget.City == null ? "" : " · " + widget.City.Name;
                        string hint=widget.Kind=="note" ? widget.Text :
                            widget.Kind=="todo" && widget.Tasks.Count>0 ? widget.Tasks[0].Text :
                            widget.Kind=="parcel" ? widget.Parcels.Count+" 条运单" : "";
                        if (!String.IsNullOrWhiteSpace(hint))
                        {
                            hint=hint.Trim().Replace("\r"," ").Replace("\n"," ");
                            place+=" · "+(hint.Length>16 ? hint.Substring(0,16)+"…" : hint);
                        }
                        string name=widget.Title+place+"  #"+(removed.IndexOf(widget)+1);
                        var parent=View.Menu(menu,name,null);
                        View.Menu(parent,"恢复",delegate { c.RestoreWidget(widget); });
                        View.Menu(parent,"彻底删除…",delegate {
                            if (View.Confirm(c.Home,"彻底删除「"+name+"」及其保存在本机的组件内容？\n\n删除后无法撤销。升级前的历史备份会保留。",
                                "彻底删除组件","彻底删除"))
                                c.PurgeWidget(widget);
                        }).Foreground=SystemParameters.HighContrast ? SystemColors.MenuTextBrush : View.Brush(RuntimeOptions.Dark ? "#FFAAA8" : "#AD1A30");
                    }
                    View.Popup(show,menu);
                };
                View.Docked(line,show,Dock.Right);
            }
            line.Children.Add(View.Text(c.Active ? "点击上方组件即可添加。直接在桌面编辑，拖动标题栏摆放。" :
                "可重复添加同类组件。选「仅显示组件」可保留系统图标，直接在桌面编辑。",13,View.Muted));
            shell.Children.Add(line);
            return shell;
        }
    }

    internal sealed partial class DeskController
    {
        internal void OpenWidgets()
        {
            Show();
            Home.Switch(true);
        }
        internal void AddWidget(string kind)
        {
            Change(delegate { var z=Model.AddWidget(kind); if(kind=="calendar") z.CalendarMode=new[]{"月","周","列表"}[Pref.CalendarDefault]; });
            Home.ScrollLast();
        }
        internal void HideWidget(Zone z)
        {
            Change(delegate {
                if (z.StackId!=null) z.Placed=false;
                z.Archived=true;
            });
            if (z.Organizer) Publish(null);
            Home.Status("已移除「"+z.Title+"」，可在组件中心的「已移除」中恢复。");
        }
        internal void RestoreWidget(Zone z)
        {
            if (!z.Archived || !Model.Widgets.Contains(z)) return;
            Change(delegate {
                string name=z.Title;
                int n=1;
                while (Model.NameTaken(z.Title,z)) z.Title=name+" "+(++n);
                z.Archived=false; z.Fold=false;
            });
            if (z.Organizer) Publish(null);
        }

        internal void PurgeWidget(Zone z)
        {
            if (!z.Archived || !Model.Widgets.Contains(z)) return;
            var clean=Model.Copy();
            clean.ForgetWidget(z.Key);
            try { storage.Save(clean,true); }
            catch (Exception ex) { Home.Status("删除失败，已保留组件。"+ex.Message); return; }
            if (z.Organizer)
            {
                try { storage.ForgetBook(z.Key); }
                catch (Exception ex) { Home.Status("未能清除个人事务数据。"+ex.Message); return; }
            }
            Model.ForgetWidget(z.Key);
            foreach (var state in history) state.ForgetWidget(z.Key);
            Update();
            if (z.Organizer) Publish(null);
            Home.Status("已彻底删除「"+z.Title+"」。");
        }
    }
}

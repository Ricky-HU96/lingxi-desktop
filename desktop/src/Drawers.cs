using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Screen=System.Windows.Forms.Screen;

namespace LingxiDesk
{
    public sealed partial class Layout
    {
        internal List<Zone> Drawer(Zone z)
        {
            if (z.DrawerId==null) return new List<Zone>{z};
            return Zones.Where(p=>p.DrawerId==z.DrawerId).OrderBy(p=>p.DrawerOrder).ToList();
        }

        internal void NormalizeDrawers()
        {
            foreach (var group in Zones.Where(p=>p.DrawerId!=null).GroupBy(p=>p.DrawerId))
            {
                var parts=group.OrderBy(p=>p.DrawerOrder).ToList();
                if (parts.Count<2) { parts[0].DrawerId=null; parts[0].DrawerOrder=0; continue; }
                var head=parts[0];
                for (int i=0;i<parts.Count;i++)
                {
                    var p=parts[i];
                    p.DrawerOrder=i; p.AutoFit=true; p.Locked=head.Locked;
                    p.Columns=head.Columns>0 ? head.Columns : 5;
                }
            }
        }
    }

    internal static class DrawerLayout
    {
        internal const double Gap=8;
        internal static double Height(Zone z) { return z.Fold ? 48 : Math.Max(z.MinHeight,z.FitHeight); }
        internal static double Span(List<Zone> group) { return group.Sum(z=>Height(z))+Gap*(group.Count-1); }

        // 为每个标题预留空间。上方展开时收起下方，向下展开时仅按需收起前面各层。
        internal static void Fit(List<Zone> group,Zone origin,Rect work,int size,Func<Zone,int> count,Zone opening,bool hovering=false)
        {
            if (group.Count==0) return;
            double capacity=Math.Max(132,work.Height-8-(group.Count-1)*(48+Gap));
            int cols=Math.Max(1,Math.Min(origin.Columns,(int)((work.Width-35)/PanelLayout.CellWidth(size))));
            double width=Math.Min(work.Width-8,Math.Max(origin.MinWidth,cols*PanelLayout.CellWidth(size)+27));
            foreach (var z in group)
            {
                z.FitWidth=width;
                int rows=(count(z)+cols-1)/cols;
                z.FitHeight=Math.Min(capacity,Math.Max(z.MinHeight,60+rows*PanelLayout.CellHeight(size)));
            }
            if (!hovering && opening!=null && group.Contains(opening))
                foreach (var below in group.Skip(group.IndexOf(opening)+1)) below.Fold=true;
            double top=Math.Max(0,origin.Top);
            // 拖放预览可暂借上方空间，先尝试整组上移，再考虑收起其他层。
            double available=hovering ? work.Height-4 : Math.Max(0,work.Height-4-top);
            // 落下图标可能增加行数。普通刷新保留展开状态，超高的正文可滚动。
            if (opening==null)
            {
                double excess=Span(group)-Math.Max(available,group.Sum(z=>z.Fold ? 48 : z.MinHeight)+Gap*(group.Count-1));
                foreach (var part in group.Where(z=>!z.Fold).OrderByDescending(z=>z.FitHeight))
                {
                    if (excess<=0) break;
                    double trim=Math.Min(excess,part.FitHeight-part.MinHeight);
                    part.FitHeight-=trim; excess-=trim;
                }
                available=work.Height-4;
            }
            var candidates=group.Where(z=>!z.Fold && z!=opening);
            if (hovering) candidates=candidates.OrderByDescending(z=>z.FitHeight);
            foreach (var z in candidates.ToList())
            {
                if (Span(group)<=available || group.Count(w=>!w.Fold)<=1) break;
                z.Fold=true;
            }
            origin.Top=Math.Max(0,Math.Min(top,work.Height-Span(group)-4));
            origin.Left=Math.Max(0,Math.Min(origin.Left,work.Width-width-4));
            Place(group,origin);
        }

        internal static void Place(List<Zone> group,Zone origin)
        {
            double top=origin.Top;
            foreach (var part in group)
            {
                part.Top=top; part.Left=origin.Left; part.Placed=origin.Placed; part.Monitor=origin.Monitor;
                top+=Height(part)+Gap;
            }
        }
    }

    internal sealed partial class DeskController
    {
        internal static Rect WorkArea(Zone z)
        {
            return PlacementGrid.Area(Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==z.Monitor) ?? Screen.PrimaryScreen);
        }

        internal void FitDrawers(Zone opening=null)
        {
            Model.NormalizeDrawers();
            var visible=new HashSet<Zone>(VisibleZones());
            foreach (var g in Model.Zones.Where(z=>z.DrawerId!=null).GroupBy(z=>z.DrawerId))
            {
                var parts=g.OrderBy(z=>z.DrawerOrder).ToList();
                Zone first=parts[0];
                DrawerLayout.Fit(parts.Where(visible.Contains).ToList(),first,WorkArea(first),Model.Size,z=>In(z).Count,opening);
            }
        }

        // 只让独立分区加入。已有抽屉拖动任意标题时仍移动整组。
        internal Zone DrawerTarget(Zone moving,Rect drop,Point pointer)
        {
            if (moving.IsWidget || moving.Locked || moving.DrawerId!=null || drop.Width<=0 || drop.Height<=0) return null;
            Zone target=null;
            double best=.5;
            foreach (var other in VisibleZones())
            {
                if (other==moving || other.Locked || other.IsWidget) continue;
                var area=PlacementGrid.Resolve(other);
                var part=Rect.Intersect(drop,area);
                if (part.IsEmpty) continue;
                double ratio=part.Width*part.Height/Math.Min(drop.Width*drop.Height,area.Width*area.Height);
                if (ratio<.5) continue;
                // 同时覆盖多层时优先插到指针所在层下方。
                if (area.Contains(pointer)) ratio+=1;
                if (ratio<best) continue;
                target=other; best=ratio;
            }
            return target;
        }

        internal bool DropDrawer(Zone moving,Rect drop,Point pointer)
        {
            var target=DrawerTarget(moving,drop,pointer);
            if (target==null) return false;
            int columns=target.Columns>0 ? target.Columns : 5;
            JoinDrawer(target,moving,columns,true);
            if (moving.DrawerId==null && Windows.ContainsKey(moving.Key)) Windows[moving.Key].Position();
            return true;
        }

        internal void JoinDrawer(Zone z,Zone lower,int columns,bool insertBelow=false)
        {
            var group=Model.Drawer(z);
            if (z==lower || z.IsWidget || lower.IsWidget || z.Locked || lower.Locked || lower.DrawerId!=null) return;
            if (132+group.Count*(48+DrawerLayout.Gap)>WorkArea(group[0]).Height-8)
            {
                if (TestFolder==null) View.Notice("当前屏幕无法同时容纳更多抽屉标题。");
                return;
            }
            Change(delegate {
                string key=z.DrawerId ?? Guid.NewGuid().ToString("N");
                if (insertBelow) group.Insert(group.IndexOf(z)+1,lower);
                else group.Add(lower);
                for (int i=0;i<group.Count;i++)
                {
                    var p=group[i];
                    p.DrawerId=key; p.DrawerOrder=i; p.AutoFit=true; p.Columns=columns;
                    if (!insertBelow || p==lower) p.Fold=true;
                }
                FitDrawers();
            });
        }

        internal void LeaveDrawer(Zone z)
        {
            Change(delegate {
                z.DrawerId=null; z.DrawerOrder=0; z.Placed=false;
                FitDrawers();
                PlacementGrid.Assign(ForPreset(),false);
            });
        }

        void ColumnsMenu(MenuItem root,Zone z,Action<int> choose,bool joining)
        {
            if (!joining && z.DrawerId==null)
            {
                View.Menu(root,"关闭自适应",delegate { choose(-1); },!z.AutoFit);
                View.Menu(root,"自动列数",delegate { choose(0); },z.AutoFit && z.Columns==0);
                root.Items.Add(new Separator());
            }
            int max=Math.Min(40,Math.Max(1,(int)((WorkArea(z).Width-35)/PanelLayout.CellWidth(Model.Size))));
            ItemsControl list=root;
            for (int i=1;i<=max;i++)
            {
                int n=i;
                if (i==11) list=View.Menu(root,"更多列数",null);
                View.Menu(list,"每排 "+n+" 个",delegate { choose(n); },z.AutoFit && z.Columns==n);
            }
        }

        internal void DrawerMenu(ContextMenu menu,Zone z)
        {
            FitMenu(menu,z);
            DrawerOptions(menu,z);
        }
        internal void FitMenu(ContextMenu menu,Zone z)
        {
            var fit=View.Menu(menu,"按图标数量自适应大小",null,z.AutoFit);
            fit.ToolTip=z.DrawerId==null ? "先选每排列数，手动缩放可退出自适应" : "同一抽屉组共用列数，移出后可关闭自适应";
            ColumnsMenu(fit,z,n=>Change(delegate {
                foreach (var p in Model.Drawer(z))
                {
                    if (n<0 && p.FitWidth>0) { p.Width=p.FitWidth; p.Height=p.FitHeight; }
                    p.Columns=Math.Max(0,n); p.AutoFit=n>=0;
                }
            }),false);
        }
        void DrawerOptions(ContextMenu menu,Zone z)
        {
            var menuRoot=View.Menu(menu,"抽屉模式",null,z.DrawerId!=null);
            if (z.DrawerId!=null)
            {
                var group=Model.Drawer(z);
                View.Menu(menuRoot,"第 "+(group.IndexOf(z)+1)+" 层，共 "+group.Count+" 层",null).IsEnabled=false;
                View.Menu(menuRoot,"全部收起",delegate { Change(delegate { foreach (var p in group) p.Fold=true; }); });
                View.Menu(menuRoot,"移出抽屉",delegate { LeaveDrawer(z); }).IsEnabled=!z.Locked;
                menuRoot.Items.Add(new Separator());
            }
            View.Menu(menuRoot,z.Locked ? "请先解锁位置" : "添加到下方 · 自动开启自适应",null).IsEnabled=false;
            if (z.Locked) return;
            var options=VisibleZones().Where(t=>t!=z && !t.Locked && t.DrawerId==null).ToList();
            if (options.Count==0) View.Menu(menuRoot,"暂无可添加的未锁定分区",null).IsEnabled=false;
            foreach (var other in options)
            {
                var target=other;
                if (z.DrawerId!=null) View.Menu(menuRoot,target.Title,delegate { JoinDrawer(z,target,z.Columns); });
                else ColumnsMenu(View.Menu(menuRoot,target.Title,null),z,n=>JoinDrawer(z,target,n),true);
            }
        }

        void LocalAppearance(ItemsControl menu,Zone z)
        {
            string follow=z.IsWidget ? "跟随组件设置" : "跟随分区设置";
            var alpha=View.Menu(menu,"背景不透明度",null);
            View.Menu(alpha,follow,delegate { Change(delegate { z.OpacityOverride=-1; }); },z.OpacityOverride<0);
            foreach (int value in new [] {0,10,20,30,40,55,75,91,100})
            {
                int v=value;
                View.Menu(alpha,v+"%",delegate { Change(delegate { z.OpacityOverride=v; }); },z.OpacityOverride==v);
            }
            var ink=View.Menu(menu,"低不透明度文字",null);
            ink.ToolTip="背景不透明度为 55% 或更低时生效";
            foreach (string mode in new [] {null,"auto","light","dark"})
            {
                string m=mode;
                string label=m==null ? follow : m=="auto" ? "自动适应壁纸" : m=="light" ? "浅色文字" : "深色文字";
                View.Menu(ink,label,delegate { Change(delegate { z.InkOverride=m; }); },z.InkOverride==m);
            }
        }
    }
}

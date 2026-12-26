using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Screen=System.Windows.Forms.Screen;

namespace LingxiDesk
{
    internal static class PanelLayout
    {
        internal static double CellWidth(int size) { return Math.Max(73,size+38)+2; }
        internal static double CellHeight(int size) { return size+42; }

        // 与分区的边距、标题高度和图标格共用尺寸。手动宽度作为首选列数，图标变少时收回空列。
        internal static void Fit(Zone z,int count,int size,double availableWidth,double availableHeight)
        {
            z.FitWidth=z.FitHeight=0;
            if (!z.AutoFit || z.IsWidget) return;
            double w=CellWidth(size),h=CellHeight(size);
            double limitW=Math.Max(z.MinWidth,availableWidth-4),limitH=Math.Max(z.MinHeight,availableHeight-4);
            int maxCols=Math.Max(1,(int)Math.Floor((limitW-14)/w));
            int maxRows=Math.Max(1,(int)Math.Floor((limitH-60)/h));
            int preferred=Math.Max(1,(int)Math.Floor((Math.Min(z.Width,limitW)-12)/w));
            int cols=Math.Max(1,Math.Min(maxCols,Math.Min(count,Math.Max(preferred,(count+maxRows-1)/maxRows))));
            int rows=(count+cols-1)/cols;
            z.FitWidth=Math.Min(limitW,Math.Max(z.MinWidth,14+cols*w+(rows>maxRows ? 13 : 0)));
            z.FitHeight=Math.Min(limitH,Math.Max(z.MinHeight,60+rows*h));
        }

        internal static void Sync(IEnumerable<Zone> panels)
        {
            foreach (var group in panels.Where(w=>w.IsWidget && !w.Archived && !String.IsNullOrEmpty(w.StackId)).GroupBy(w=>w.StackId))
            {
                var top=group.FirstOrDefault(w=>w.StackFront) ?? group.First();
                top.Width=Math.Max(top.Width,group.Max(w=>w.MinWidth));
                top.Height=Math.Max(top.Height,group.Max(w=>w.MinHeight));
                foreach (var w in group)
                {
                    w.Monitor=top.Monitor; w.Placed=top.Placed; w.Left=top.Left; w.Top=top.Top;
                    w.Width=top.Width; w.Height=top.Height; w.Locked=top.Locked; w.Fold=top.Fold;
                }
            }
        }
    }

    public sealed partial class Layout
    {
        internal List<Zone> Members(Zone z)
        {
            if (String.IsNullOrEmpty(z.StackId)) return new List<Zone> { z };
            return Widgets.Where(w=>!w.Archived && w.StackId==z.StackId).ToList();
        }

        internal void NormalizeStacks()
        {
            foreach (var w in Widgets.Where(w=>w.Archived || !WidgetCatalog.Known(w.Kind) || String.IsNullOrEmpty(w.StackId)))
            { w.StackId=null; w.StackFront=false; }
            foreach (var g in Widgets.Where(w=>w.StackId!=null).GroupBy(w=>w.StackId))
            {
                var front=g.FirstOrDefault(w=>w.StackFront) ?? g.First();
                if (g.Count()==1) { front.StackId=null; front.StackFront=false; continue; }
                foreach (var member in g) member.StackFront=member==front;
            }
            PanelLayout.Sync(Widgets);
        }

        internal void BringForward(Zone z)
        {
            if (String.IsNullOrEmpty(z.StackId)) return;
            foreach (var member in Members(z)) member.StackFront=member==z;
        }
    }

    internal sealed partial class DeskController
    {
        internal void Refit(Zone z)
        {
            var screen=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==z.Monitor) ?? Screen.PrimaryScreen;
            var area=PlacementGrid.Area(screen);
            PanelLayout.Fit(z,In(z).Count,Model.Size,area.Width-Math.Max(0,z.Left),area.Height-Math.Max(0,z.Top));
        }

        internal void ToggleFold(Zone z)
        {
            Change(delegate {
                bool value=!z.Fold;
                foreach (var w in Model.Members(z)) w.Fold=value;
            });
        }

        internal bool StackAt(Zone moving,Rect drop)
        {
            if (!moving.IsWidget || moving.Locked || moving.Archived || moving.Fold) return false;
            var others=Model.Widgets.Where(w=>w!=moving && !w.Archived && !w.StackHidden && !w.Locked && !w.Fold &&
                WidgetCatalog.Known(w.Kind) && (moving.StackId==null || moving.StackId!=w.StackId));
            Zone target=null;
            double best=.50;
            foreach (var candidate in others)
            {
                var area=PlacementGrid.Resolve(candidate);
                var part=Rect.Intersect(drop,area);
                if (part.IsEmpty) continue;
                double share=part.Width*part.Height/Math.Min(area.Width*area.Height,drop.Width*drop.Height);
                if (share<best) continue;
                best=share; target=candidate;
            }
            if (target==null) return false;
            string id=target.StackId ?? Guid.NewGuid().ToString("N");
            var members=Model.Members(target).Concat(Model.Members(moving)).ToList();
            foreach (var w in members) { w.StackId=id; w.StackFront=w==target; }
            PanelLayout.Sync(members);
            Model.BringForward(moving);
            return true;
        }

        internal bool TurnStack(Zone z,int delta)
        {
            if (delta==0 || z.StackId==null || z.StackHidden) return false;
            var group=Model.Members(z);
            if (group.Count<2) return false;
            var next=group[(group.IndexOf(z)+(delta<0 ? 1 : -1)+group.Count)%group.Count];
            Model.BringForward(next);
            // 切换只改变窗口可见性，保留未提交的输入、滚动位置和进行中的对话。
            ZoneWindow oldWindow,newWindow;
            if (Active && Windows.TryGetValue(next.Key,out newWindow))
            {
                // 之前在背面的组件可能尚未跟随整组移动，显示前先更新位置和尺寸。
                newWindow.Position();
                if (TestFolder==null)
                {
                    newWindow.Show(); newWindow.SendBack();
                    if (Windows.TryGetValue(z.Key,out oldWindow)) oldWindow.Hide();
                }
            }
            SaveLater();
            return true;
        }

        internal void Separate(Zone z)
        {
            Change(delegate {
                z.StackId=null; z.StackFront=false; z.Placed=false;
                Model.NormalizeStacks();
                PlacementGrid.Assign(ForPreset(),false);
            });
        }

        internal void StackMenu(ContextMenu menu,Zone z)
        {
            if (z.StackId==null) return;
            var list=View.Menu(menu,"切换叠放组件",null);
            foreach (var member in Model.Members(z))
            {
                var dest=member;
                View.Menu(list,dest.Title,delegate { Model.BringForward(dest); Update(); SaveLater(); },dest.StackFront);
            }
            View.Menu(menu,"移出叠放",delegate { Separate(z); }).IsEnabled=!z.Locked;
        }
    }
}

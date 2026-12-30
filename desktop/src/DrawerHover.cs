using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        internal bool ManualFrames { get; set; }
        readonly DispatcherTimer hoverTimer=new DispatcherTimer(DispatcherPriority.Input);
        readonly Dictionary<string,Zone> temporary=new Dictionary<string,Zone>();
        Zone pendingDrawer,hoveredDrawer;

        internal Zone DisplayPanel(Zone z)
        {
            Zone copy;
            return temporary.TryGetValue(z.Key,out copy) ? copy : z;
        }

        internal void Hover(Zone z)
        {
            if (z.DrawerId==null || !z.Fold)
            {
                if (hoveredDrawer!=null || pendingDrawer!=null) LeaveHover();
                return;
            }
            if (pendingDrawer==z) return;
            hoverTimer.Stop();
            pendingDrawer=z;
            if (hoveredDrawer==z) return;
            hoverTimer.Interval=TimeSpan.FromMilliseconds(180);
            hoverTimer.Start();
        }

        internal void LeaveHover()
        {
            if (pendingDrawer==null) return;
            hoverTimer.Stop(); pendingDrawer=null;
            // 跨过标题、图标或组内间隔，会先收到离开再收到进入。
            if (hoveredDrawer==null) return;
            hoverTimer.Interval=TimeSpan.FromMilliseconds(120);
            hoverTimer.Start();
        }

        void RefreshHover(IEnumerable<string> keys)
        {
            foreach (var key in keys.Distinct())
            {
                ZoneWindow w;
                Zone panel=Model.Find(key);
                if (panel!=null && Windows.TryGetValue(key,out w)) w.Bind(panel);
            }
        }

        internal void ShowHover()
        {
            hoverTimer.Stop();
            var z=pendingDrawer;
            if (!Active || z==null || !z.Fold || z.DrawerId==null || Model.Find(z.Key)!=z || !Windows.ContainsKey(z.Key))
            { EndHover(); return; }
            var changed=temporary.Keys.ToList();
            temporary.Clear();
            // 预览只在副本上计算。模型、撤销历史、布局文件始终保留原始开合状态。
            var group=Model.Drawer(z).Where(p=>Windows.ContainsKey(p.Key)).Select(p=>p.Copy()).ToList();
            var target=group.Single(p=>p.Key==z.Key);
            var head=group[0];
            var area=WorkArea(head);
            target.Fold=false;
            DrawerLayout.Fit(group,head,area,Model.Size,p=>In(p).Count,target,true);
            // 上层因空间不足收起后，尽可能让原来的落点还在目标分区内。
            if (target.Top<z.Top)
            {
                head.Top+=Math.Min(z.Top-target.Top,Math.Max(0,area.Height-4-head.Top-DrawerLayout.Span(group)));
                DrawerLayout.Place(group,head);
            }
            foreach (var part in group) temporary.Add(part.Key,part);
            hoveredDrawer=z;
            RefreshHover(changed.Concat(temporary.Keys).ToArray());
        }

        internal void EndHover(bool refresh=true)
        {
            hoverTimer.Stop(); pendingDrawer=hoveredDrawer=null;
            if (temporary.Count==0) return;
            var keys=temporary.Keys.ToArray();
            temporary.Clear();
            if (refresh && Active) RefreshHover(keys);
        }

        // 资源管理器仅可拖入已经登记的桌面项目。只调整分区，不向来源回报文件被移动。
        internal string[] DesktopPaths(string[] paths)
        {
            if (paths==null || paths.Length==0 || paths.Length>Items.Count) return null;
            var index=Items.Values.Where(i=>!String.IsNullOrEmpty(i.Path)).ToLookup(i=>i.Path,StringComparer.OrdinalIgnoreCase);
            var ids=new List<string>();
            foreach (string path in paths)
            {
                var entries=index[path];
                if (entries.Count()!=1) return null;
                ids.Add(entries.First().Id);
            }
            return ids.Distinct().ToArray();
        }

        internal DragDropEffects DragItems(IDataObject data,DragDropEffects allowed,out string[] ids,bool dropping=false)
        {
            ids=null;
            try
            {
                if (data.GetDataPresent(ZoneCard.Transfer,false))
                {
                    var id=data.GetData(ZoneCard.Transfer,false) as string;
                    if (id!=null && Items.ContainsKey(id) && (allowed & DragDropEffects.Move)!=0)
                    {
                        if (dropping) ids=PickedFor(id);
                        return DragDropEffects.Move;
                    }
                }
                else if (data.GetDataPresent(DataFormats.FileDrop,false))
                {
                    ids=DesktopPaths(data.GetData(DataFormats.FileDrop,false) as string[]);
                    if (ids!=null)
                        return (allowed & DragDropEffects.Link)!=0 ? DragDropEffects.Link : allowed & DragDropEffects.Copy;
                }
            }
            catch (System.Runtime.InteropServices.COMException) { }
            catch (System.IO.IOException) { }
            return DragDropEffects.None;
        }
    }
}

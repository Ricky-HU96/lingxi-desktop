using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        internal DataObject DragPayload(string id)
        {
            var data=new DataObject(ZoneCard.Transfer,id);
            var paths=PickedFor(id).Select(i=>Items[i].Path).ToArray();
            if (paths.Length>0 && paths.All(FileActions.Real)) data.SetData(DataFormats.FileDrop,paths);
            return data;
        }
        internal static DragDropEffects Effect(string[] paths,string target,DragDropKeyStates keys,DragDropEffects allowed,bool blank,int mode)
        {
            if (paths==null || paths.Length==0 || paths.Any(p=>!FileActions.Real(p) || FileActions.Inside(target,p) || (blank && FileActions.Equal(Path.GetDirectoryName(p),target) && !FileActions.Exists(p)))) return DragDropEffects.None;
            bool ctrl=(keys&DragDropKeyStates.ControlKey)!=0, shift=(keys&DragDropKeyStates.ShiftKey)!=0;
            var kind=(keys&DragDropKeyStates.AltKey)!=0 || ctrl && shift ? DragDropEffects.Link :
                ctrl ? DragDropEffects.Copy : shift ? DragDropEffects.Move :
                blank ? new[]{DragDropEffects.Link,DragDropEffects.Copy,DragDropEffects.Move}[mode] :
                paths.All(p=>FileActions.Equal(Path.GetPathRoot(p),Path.GetPathRoot(target))) ? DragDropEffects.Move : DragDropEffects.Copy;
            return kind&allowed;
        }
        internal static void BeginFiles(Button source,DeskController desk,DeskItem item)
        {
            try { DragDrop.DoDragDrop(source,desk.DragPayload(item.Id),DragDropEffects.Move|DragDropEffects.Copy|DragDropEffects.Link); }
            finally { desk.EndHover(); if (desk.TestFolder==null) desk.Read(true); }
        }
    }

    internal sealed class FileDrops
    {
        readonly DeskController c;
        readonly Zone zone;
        readonly Border surface;
        readonly Brush edge;
        readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(50) };
        readonly Popup fly=new Popup { AllowsTransparency=true,StaysOpen=true,Placement=PlacementMode.Right };
        readonly ToolTip hint=new ToolTip { IsHitTestVisible=false,Placement=PlacementMode.Bottom };
        Button hover;
        int elapsed,away;
        string folder,opened;
        bool middle,right,ready;
        Brush previous;
        Thickness oldEdge;
        static Button Hit(object source)
        {
            for (var el=source as DependencyObject;el!=null;el=el is Visual ? VisualTreeHelper.GetParent(el) : null)
                if (el is Button && ((Button)el).Tag is DeskItem) return (Button)el;
            return null;
        }
        internal FileDrops(DeskController desk,Zone z,Border panel,bool desktop)
        {
            c=desk; zone=z; surface=panel; edge=panel.BorderBrush;
            panel.Focusable=true;
            panel.PreviewMouseRightButtonDown+=delegate(object s,MouseButtonEventArgs e) {
                panel.ContextMenu=Hit(e.OriginalSource)==null ? c.BlankMenu(z,Window.GetWindow(panel)) : null;
            };
            panel.PreviewMouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e) { if (Hit(e.OriginalSource)==null) panel.Focus(); };
            panel.PreviewKeyDown+=delegate(object s,KeyEventArgs e) {
                if (panel.IsKeyboardFocused) c.FileKey(z,null,e,Window.GetWindow(panel));
            };
            panel.PreviewDragOver+=Over; panel.PreviewDragEnter+=Over; panel.PreviewDrop+=Drop;
            panel.PreviewDragLeave+=delegate { away=1; if (desktop) c.LeaveHover(); };
            panel.Unloaded+=delegate { Clear(); };
            timer.Tick+=delegate {
                if (away>0 && (away+=50)>300) { Clear(); return; }
                if (away>0 || hover==null || !middle) return;
                elapsed+=50;
                if (!ready && elapsed==250)
                {
                    var path=((DeskItem)hover.Tag).Path;
                    try { folder=FileActions.Target(path); if (!Directory.Exists(folder)) folder=null; }
                    catch { folder=null; }
                    if (folder!=null) {
                        ready=true; hover.BorderBrush=View.Brush(View.Blue); hover.BorderThickness=new Thickness(2);
                        hover.RenderTransformOrigin=new Point(.5,.5); hover.RenderTransform=new ScaleTransform(1.05,1.05);
                        hint.PlacementTarget=hover; hint.Content="放入 "+folder; hint.IsOpen=true;
                    }
                }
                if (ready && c.Pref.Peek && elapsed>=c.Pref.Delay && opened!=folder)
                {
                    opened=folder; hint.IsOpen=false; Browse(folder);
                }
            };
        }
        void Browse(string dir)
        {
            var rows=new StackPanel();
            var root=new DockPanel { Width=230,MaxHeight=330,Background=Fluent.Card,AllowDrop=true };
            WidgetPalette.Shell(root);
            var head=View.Docked(root,View.Text(Path.GetFileName(dir),14,View.Ink,true),Dock.Top);
            head.Margin=new Thickness(9);
            root.Children.Add(new ScrollViewer { Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            try {
                var parent=Directory.GetParent(dir);
                if (parent!=null && parent.FullName.Length>3) BrowseRow(rows,parent.FullName,"↑ 上一级");
                foreach(var path in Directory.EnumerateDirectories(dir).Take(200)) BrowseRow(rows,path,Path.GetFileName(path));
                foreach(var path in Directory.EnumerateFiles(dir).Take(50))
                    rows.Children.Add(new TextBlock { Text=Path.GetFileName(path),Foreground=View.Brush(View.Muted),Margin=new Thickness(10,4,10,4),TextTrimming=TextTrimming.CharacterEllipsis });
            } catch (Exception) { return; }
            root.PreviewDragOver+=Over; root.PreviewDragEnter+=Over; root.PreviewDrop+=Drop;
            root.PreviewDragLeave+=delegate { away=1; };
            fly.PlacementTarget=surface; fly.Child=new Border { BorderThickness=new Thickness(1),BorderBrush=Fluent.Edge,Child=root };
            fly.IsOpen=true;
        }
        void BrowseRow(StackPanel rows,string path,string name)
        {
            var b=View.Button(name,"\uE8B7",delegate {},false,true);
            b.Tag=new DeskItem { Path=path,Name=name,IsDirectory=true };
            b.HorizontalContentAlignment=HorizontalAlignment.Left; b.Margin=new Thickness(1); rows.Children.Add(b);
        }
        void Reset()
        {
            if (hover!=null) { hover.BorderBrush=previous; hover.BorderThickness=oldEdge; hover.RenderTransform=Transform.Identity; }
            hint.IsOpen=false; elapsed=0; hover=null; folder=null; ready=false;
        }
        void Clear()
        {
            Reset(); timer.Stop(); fly.IsOpen=false; fly.Child=null; opened=null;
            surface.BorderBrush=edge; right=false;
        }
        string[] Paths(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop,false)) return null;
            return e.Data.GetData(DataFormats.FileDrop,false) as string[];
        }
        internal static bool InCenter(double x,double y) { return x>.18 && x<.82 && y>.1 && y<.89; }
        void Over(object sender,DragEventArgs e)
        {
            e.Handled=true; away=0; timer.Start();
            if ((e.KeyStates&DragDropKeyStates.RightMouseButton)!=0) right=true;
            var b=Hit(e.OriginalSource);
            var item=b==null ? null : b.Tag as DeskItem;
            double x=b==null ? 0 : e.GetPosition(b).X/Math.Max(1,b.ActualWidth);
            double y=b==null ? 0 : e.GetPosition(b).Y/Math.Max(1,b.ActualHeight);
            bool center=item!=null && c.Pref.FolderDrop && FileActions.Real(item.Path) && (item.IsDirectory || FileActions.Link(item.Path)) && (sender!=surface || InCenter(x,y));
            if (hover!=b || center!=middle)
            {
                Reset(); hover=b; middle=center;
                if (b!=null)
                {
                    previous=b.BorderBrush; oldEdge=b.BorderThickness;
                    if (!center) {
                        b.BorderBrush=View.Brush(View.Blue);
                        b.BorderThickness=x<.5 ? new Thickness(3,0,0,0) : new Thickness(0,0,3,0);
                    }
                }
            }
            string target=ready ? folder : sender==surface ? null : opened;
            string[] ids;
            var layout=c.DragItems(e.Data,e.AllowedEffects,out ids);
            e.Effects=layout;
            if (target!=null || layout==DragDropEffects.None)
            {
                try { e.Effects=DeskController.Effect(Paths(e),target??c.DesktopDir,e.KeyStates,e.AllowedEffects,target==null,c.Pref.Import); }
                catch { e.Effects=DragDropEffects.None; }
                if (target!=null || b==null)
                {
                    if (fly.IsOpen && sender==surface && opened==target) { hint.IsOpen=false; return; }
                    hint.Content=e.Effects==DragDropEffects.None ? "无法放入此处" : Label(e.Effects)+(target??"桌面");
                    hint.PlacementTarget=b??(FrameworkElement)surface; hint.IsOpen=true;
                }
            }
            if (e.Effects!=DragDropEffects.None) { surface.BorderBrush=View.Brush(View.Blue); if (c.Active && !fly.IsOpen) c.Hover(zone); }
        }
        static string Label(DragDropEffects kind) { return kind==DragDropEffects.Link ? "创建快捷方式到 " : kind==DragDropEffects.Copy ? "复制到 " : "移动到 "; }
        void Drop(object sender,DragEventArgs e)
        {
            e.Handled=true;
            string target=ready && hover==Hit(e.OriginalSource) ? folder : sender==surface ? null : opened;
            bool ask=right;
            var owner=Window.GetWindow(surface);
            try
            {
                string[] ids;
                var layout=c.DragItems(e.Data,e.AllowedEffects,out ids,true);
                if (middle && hover!=null && hover==Hit(e.OriginalSource) && !ready && elapsed<250 && (sender!=surface || layout==DragDropEffects.None)) {
                    e.Effects=DragDropEffects.None; return;
                }
                if (target==null && layout!=DragDropEffects.None && ids!=null)
                {
                    var b=Hit(e.OriginalSource);
                    var before=b==null ? null : ((DeskItem)b.Tag).Id;
                    e.Effects=layout;
                    if (ids.Contains(before)) return;
                    if (b!=null && e.GetPosition(b).X>b.ActualWidth/2) before=c.In(zone).SkipWhile(i=>i.Id!=before).Skip(1).Where(i=>!ids.Contains(i.Id)).Select(i=>i.Id).FirstOrDefault();
                    Clear(); c.EndHover(false); c.MoveItems(ids,zone.Key,before,true); return;
                }
                e.Effects=DragDropEffects.None;
                var paths=Paths(e);
                var dest=target??c.DesktopDir;
                var op=DeskController.Effect(paths,dest,e.KeyStates,e.AllowedEffects,target==null,c.Pref.Import);
                if (op==DragDropEffects.None) return;
                Clear(); c.EndHover();
                if (ask)
                {
                    var menu=new ContextMenu();
                    foreach(var action in new[]{DragDropEffects.Copy,DragDropEffects.Move,DragDropEffects.Link})
                    {
                        var selected=action;
                        if ((e.AllowedEffects&selected)!=0) View.Menu(menu,Label(selected)+dest,delegate { c.FileTry(delegate { c.TransferFiles(paths,dest,selected,target==null ? zone : null,owner); }); });
                    }
                    View.Menu(menu,"取消",null);
                    menu.Placement=PlacementMode.MousePoint; menu.IsOpen=true; return;
                }
                if (c.TransferFiles(paths,dest,op,target==null ? zone : null,owner) && op!=DragDropEffects.Move) e.Effects=op;
            }
            catch(Exception ex) { View.Notice("未完成拖放。\n"+ex.Message); }
            finally { Clear(); c.EndHover(); }
        }
    }
}

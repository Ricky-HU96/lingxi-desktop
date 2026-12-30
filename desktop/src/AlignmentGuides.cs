using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Screen=System.Windows.Forms.Screen;

namespace LingxiDesk
{
    // 坐标与窗口布局共用单位，仅在读写系统移动矩形时换算为像素。
    internal sealed class AlignmentGuides : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect { public int Left,Top,Right,Bottom; }

        readonly HwndSource source;
        readonly Rect[] targets;
        readonly bool preview;
        readonly Window vertical=Line(),horizontal=Line(),badge=Line();
        readonly System.Windows.Controls.TextBlock caption=View.Text("",12,"#FFFFFF",true);
        readonly double groupHeight,groupOffset;
        double lastX=Double.NaN,lastY=Double.NaN;
        bool closed;

        internal AlignmentGuides(IntPtr handle,DeskController controller,Zone moving,bool resize=false)
        {
            preview=controller.TestFolder!=null;
            var refs=new List<Rect>();
            foreach (var panel in controller.VisiblePanels().Where(p=>p!=moving && p.Placed && !p.StackHidden &&
                (moving.DrawerId==null || moving.DrawerId!=p.DrawerId) && (moving.StackId==null || moving.StackId!=p.StackId)))
            {
                Rect bounds=PlacementGrid.Resolve(panel);
                refs.Add(bounds);
                if (panel.DrawerId!=null && panel.DrawerOrder==0)
                    refs.Add(new Rect(bounds.Left,bounds.Top,bounds.Width,DrawerLayout.Span(controller.Model.Drawer(panel))));
            }
            targets=refs.ToArray();
            if (moving.DrawerId!=null)
            {
                var group=controller.Model.Drawer(moving);
                groupOffset=moving.Top-group[0].Top;
                groupHeight=DrawerLayout.Span(group);
            }
            badge.Background=System.Windows.Media.Brushes.Transparent;
            badge.Content=new System.Windows.Controls.Border { Child=caption, Background=View.Brush("#E61A2434"),
                CornerRadius=new CornerRadius(5),Padding=new Thickness(9,4,9,4) };
            if (!resize)
            {
                source=HwndSource.FromHwnd(handle);
                source.AddHook(Moving);
            }
        }

        static Window Line()
        {
            return new Window { ShowInTaskbar=false,ShowActivated=false,Topmost=true,WindowStyle=WindowStyle.None,
                WindowStartupLocation=WindowStartupLocation.Manual,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
                IsHitTestVisible=false,Focusable=false,Background=Fluent.Accent };
        }

        internal sealed class Axis
        {
            internal double Value,Line=Double.NaN,From,To;
            internal string Text="";
            readonly double raw,prior,min,max;
            double distance=6.01;
            internal Axis(double input,double previous,double lower,double upper)
            {
                Value=raw=input; prior=previous; min=lower; max=upper;
            }
            internal void Try(double value,double line,double a,double b,string text)
            {
                if (value<min || value>max) return;
                double diff=Math.Abs(value-raw);
                if (Math.Abs(value-prior)<.1 && diff<=10) diff=-1;
                if (diff>=distance) return;
                distance=diff; Value=value; Line=line; From=a; To=b; Text=text;
            }
        }

        // 移动时以左上角为变量，缩放时仅改变右边或下边，另一侧始终固定。
        internal static Axis Match(Rect box,IEnumerable<Rect> others,Rect area,bool x,bool sizing,double minimum,double previous)
        {
            double origin=x ? box.Left : box.Top,size=x ? box.Width : box.Height;
            double a=x ? box.Top : box.Left,b=x ? box.Bottom : box.Right;
            double low=x ? area.Left : area.Top,high=x ? area.Right : area.Bottom;
            var hit=new Axis(sizing ? size : origin,previous,sizing ? minimum : low,high-(sizing ? origin : size));
            if (!area.IsEmpty)
            {
                if (!sizing) hit.Try(low,low,a,b,"");
                hit.Try(high-(sizing ? origin : size),high,a,b,"");
            }
            var neighbors=new List<Rect>();
            foreach (var target in others)
            {
                double left=x ? target.Left : target.Top,width=x ? target.Width : target.Height;
                double c=x ? target.Top : target.Left,d=x ? target.Bottom : target.Right;
                double start=Math.Min(a,c),end=Math.Max(b,d);
                if (sizing)
                {
                    hit.Try(left+width-origin,left+width,start,end,"");
                    hit.Try(left-origin,left,start,end,"");
                    hit.Try(2*(left+width/2-origin),left+width/2,start,end,"居中");
                    hit.Try(width,origin+width,start,end,x ? "等宽" : "等高");
                }
                else for (int i=0;i<3;i++)
                {
                    double fraction=i*.5,line=left+width*fraction;
                    hit.Try(line-size*fraction,line,start,end,"");
                }
                if (Math.Min(b,d)>Math.Max(a,c)) neighbors.Add(target);
            }
            var sorted=neighbors.OrderBy(r=>x ? r.Left : r.Top).ToList();
            for (int i=1;i<sorted.Count;i++)
            {
                var one=sorted[i-1]; var two=sorted[i];
                double l=x ? one.Right : one.Bottom,r=x ? two.Left : two.Top;
                double gap=r-l;
                if (gap<=0) continue;
                double lo=Math.Min(a,x ? one.Top : one.Left),hi=Math.Max(b,x ? two.Bottom : two.Right);
                if (sizing && origin>=l)
                {
                    double w=r-origin-(origin-l);
                    hit.Try(w,origin+w,lo,hi,"间距 "+Math.Round(origin-l));
                }
                else if (!sizing && gap>=size)
                {
                    double pos=l+(gap-size)/2;
                    hit.Try(pos,pos,lo,hi,"间距 "+Math.Round(pos-l));
                }
                double after=(x ? two.Right : two.Bottom)+gap;
                double before=(x ? one.Left : one.Top)-gap;
                if (!sizing) hit.Try(after,after,lo,hi,"间距 "+Math.Round(gap));
                hit.Try(before-(sizing ? origin : size),before,lo,hi,"间距 "+Math.Round(gap));
            }
            return hit;
        }

        internal static Rect Snap(Rect box,IEnumerable<Rect> others,out double x,out double y)
        {
            var area=new Rect(-100000,-100000,200000,200000);
            var h=Match(box,others,area,true,false,0,Double.NaN);
            var v=Match(box,others,area,false,false,0,Double.NaN);
            x=h.Line; y=v.Line;
            return new Rect(h.Value,v.Value,box.Width,box.Height);
        }

        static void SetLine(Window line,Axis hit,bool upright)
        {
            if (Double.IsNaN(hit.Line)) { if (line.IsVisible) line.Hide(); return; }
            line.Left=upright ? hit.Line : hit.From;
            line.Top=upright ? hit.From : hit.Line;
            line.Width=upright ? 1 : Math.Max(1,hit.To-hit.From);
            line.Height=upright ? Math.Max(1,hit.To-hit.From) : 1;
            if (!line.IsVisible) line.Show();
        }

        internal Rect Apply(Rect box,Rect area,bool sizing,double minWidth,double minHeight)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Alt)!=0)
            {
                if (!preview) { vertical.Hide(); horizontal.Hide(); badge.Hide(); }
                lastX=lastY=Double.NaN;
                return box;
            }
            var refs=targets.Where(r=>area.IntersectsWith(r)).ToArray();
            var x=Match(box,refs,area,true,sizing,minWidth,lastX);
            var y=Match(box,refs,area,false,sizing,minHeight,lastY);
            lastX=Double.IsNaN(x.Line) ? Double.NaN : x.Value;
            lastY=Double.IsNaN(y.Line) ? Double.NaN : y.Value;
            var result=sizing ? new Rect(box.Left,box.Top,x.Value,y.Value) : new Rect(x.Value,y.Value,box.Width,box.Height);
            if (!preview)
            {
                SetLine(vertical,x,true); SetLine(horizontal,y,false);
                string hints=(x.Text+" "+y.Text).Trim();
                if (sizing || hints.Length!=0)
                {
                    caption.Text=(sizing ? Math.Round(result.Width)+" × "+Math.Round(result.Height)+"   " : "")+hints;
                    badge.Width=Math.Max(88,caption.Text.Length*9+22); badge.Height=28;
                    badge.Left=Math.Max(area.Left,Math.Min(result.Right+10,area.Right-badge.Width));
                    badge.Top=Math.Max(area.Top,Math.Min(result.Bottom+10,area.Bottom-32));
                    if (!badge.IsVisible) badge.Show();
                }
                else if (badge.IsVisible) badge.Hide();
            }
            return result;
        }

        IntPtr Moving(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled)
        {
            if (message!=0x0216 || l==IntPtr.Zero) return IntPtr.Zero;
            var raw=(NativeRect)Marshal.PtrToStructure(l,typeof(NativeRect));
            int width=raw.Right-raw.Left,height=raw.Bottom-raw.Top;
            var area=PlacementGrid.Area(Screen.FromRectangle(new System.Drawing.Rectangle(raw.Left,raw.Top,width,height)));
            double scale=PlacementGrid.Scale;
            var box=Apply(new Rect(raw.Left/scale,raw.Top/scale-groupOffset,width/scale,
                groupHeight>0 ? groupHeight : height/scale),area,false,0,0);
            if (Double.IsNaN(lastX) && Double.IsNaN(lastY)) return IntPtr.Zero;
            raw.Left=(int)Math.Round(box.Left*scale); raw.Top=(int)Math.Round((box.Top+groupOffset)*scale);
            raw.Right=raw.Left+width; raw.Bottom=raw.Top+height;
            Marshal.StructureToPtr(raw,l,false);
            handled=true;
            return new IntPtr(1);
        }

        public void Dispose()
        {
            if (closed) return;
            closed=true;
            if (source!=null && !source.IsDisposed) source.RemoveHook(Moving);
            foreach (var window in new [] { vertical,horizontal,badge })
            {
                if (!window.IsVisible || !RuntimeOptions.Animate) { window.Close(); continue; }
                var fade=new System.Windows.Media.Animation.DoubleAnimation(0,TimeSpan.FromMilliseconds(83));
                fade.Completed+=delegate { window.Close(); };
                window.BeginAnimation(UIElement.OpacityProperty,fade);
            }
        }
    }
}

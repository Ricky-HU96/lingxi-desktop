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
        readonly Window vertical=Line(),horizontal=Line();
        internal AlignmentGuides(IntPtr handle,DeskController controller,Zone moving)
        {
            preview=controller.TestFolder!=null;
            targets=controller.VisiblePanels().Where(p=>p!=moving && p.Placed && !p.StackHidden &&
                (moving.DrawerId==null || moving.DrawerId!=p.DrawerId)).Select(PlacementGrid.Resolve).ToArray();
            source=HwndSource.FromHwnd(handle);
            source.AddHook(Moving);
        }

        static Window Line()
        {
            return new Window { ShowInTaskbar=false,ShowActivated=false,Topmost=true,WindowStyle=WindowStyle.None,
                WindowStartupLocation=WindowStartupLocation.Manual,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
                IsHitTestVisible=false,Focusable=false,Background=View.Brush("#209BFF") };
        }

        internal static Rect Snap(Rect box,IEnumerable<Rect> others,out double x,out double y)
        {
            x=y=Double.NaN;
            double dx=0,dy=0,bestX=6.01,bestY=6.01;
            foreach (var other in others)
            {
                for (int i=0;i<3;i++)
                {
                    double fraction=i*.5;
                    double targetX=other.Left+other.Width*fraction,targetY=other.Top+other.Height*fraction;
                    double offsetX=targetX-box.Left-box.Width*fraction,offsetY=targetY-box.Top-box.Height*fraction;
                    if (Math.Abs(offsetX)<bestX) { bestX=Math.Abs(offsetX); dx=offsetX; x=targetX; }
                    if (Math.Abs(offsetY)<bestY) { bestY=Math.Abs(offsetY); dy=offsetY; y=targetY; }
                }
            }
            box.Offset(dx,dy);
            return box;
        }

        static void SetLine(Window line,double pos,Rect area,bool upright)
        {
            if (Double.IsNaN(pos)) { if (line.IsVisible) line.Hide(); return; }
            line.Left=upright ? pos-1 : area.Left;
            line.Top=upright ? area.Top : pos-1;
            line.Width=upright ? 2 : area.Width;
            line.Height=upright ? area.Height : 2;
            if (!line.IsVisible) line.Show();
        }

        IntPtr Moving(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled)
        {
            if (message!=0x0216 || l==IntPtr.Zero) return IntPtr.Zero;
            var raw=(NativeRect)Marshal.PtrToStructure(l,typeof(NativeRect));
            int width=raw.Right-raw.Left,height=raw.Bottom-raw.Top;
            var area=PlacementGrid.Area(Screen.FromRectangle(new System.Drawing.Rectangle(raw.Left,raw.Top,width,height)));
            double scale=PlacementGrid.Scale;
            double x,y;
            var box=Snap(new Rect(raw.Left/scale,raw.Top/scale,width/scale,height/scale),
                targets.Where(r=>(Keyboard.Modifiers & ModifierKeys.Alt)==0 && area.IntersectsWith(r)),out x,out y);
            if (!preview) { SetLine(vertical,x,area,true); SetLine(horizontal,y,area,false); }
            if (Double.IsNaN(x) && Double.IsNaN(y)) return IntPtr.Zero;
            raw.Left=(int)Math.Round(box.Left*scale); raw.Top=(int)Math.Round(box.Top*scale);
            raw.Right=raw.Left+width; raw.Bottom=raw.Top+height;
            Marshal.StructureToPtr(raw,l,false);
            handled=true;
            return new IntPtr(1);
        }

        public void Dispose()
        {
            if (!source.IsDisposed) source.RemoveHook(Moving);
            vertical.Close(); horizontal.Close();
        }
    }
}

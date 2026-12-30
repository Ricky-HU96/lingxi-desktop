using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LingxiDesk
{
    internal sealed partial class ZoneWindow
    {
        // 所有同一帧启动的抽屉共用渲染时间，标题间隔在展开与避让期间也保持一致。
        internal const double MotionMs=220;
        Rect destination;
        double startHeight,startTop;
        TimeSpan? firstFrame;
        Border finalPanel;
        DockPanel fixedBody;
        bool shownFold;
        internal bool InMotion { get { return finalPanel!=null; } }
        internal double VisibleHeight
        {
            get { return InMotion ? ((Border)Content).Height : Height; }
        }

        void Present(Border panel,Rect box,bool folded)
        {
            var old=Content as Border;
            bool animate=old!=null && !modifying && !zone.StackHidden &&
                (controller.ManualFrames || (IsVisible && SystemParameters.ClientAreaAnimation)) &&
                (shownFold!=folded || InMotion || (zone.DrawerId!=null && Left==box.Left)) &&
                (Math.Abs(VisibleHeight-box.Height)>.1 || Math.Abs(Top-box.Top)>.1);
            shownFold=folded;
            double prior=VisibleHeight;
            StopFrames();
            if (!animate)
            {
                Content=panel;
                if (!modifying) SetBox(box);
                return;
            }
            startHeight=prior; startTop=Top; destination=box;
            finalPanel=panel;
            firstFrame=null;
            // 收起时留下旧正文到末帧，展开时一次排好正文，仅改变可见高度。
            var shown=folded && prior>48 ? old : panel;
            var grid=(Grid)shown.Child;
            grid.ClipToBounds=true;
            fixedBody=grid.Children.OfType<DockPanel>().First();
            fixedBody.VerticalAlignment=VerticalAlignment.Top;
            fixedBody.Height=Math.Max(46,Math.Max(prior,box.Height)-2);
            shown.VerticalAlignment=VerticalAlignment.Top;
            shown.Height=prior;
            Content=shown;
            Left=box.Left; Width=box.Width; Height=Math.Max(prior,box.Height);
            if (!controller.ManualFrames) CompositionTarget.Rendering+=RenderFrame;
        }

        void SetBox(Rect box)
        {
            Left=box.Left; Top=box.Top; Width=box.Width; Height=box.Height;
        }

        void RenderFrame(object sender,EventArgs args)
        {
            var now=((RenderingEventArgs)args).RenderingTime;
            if (!firstFrame.HasValue) firstFrame=now;
            Advance((now-firstFrame.Value).TotalMilliseconds);
        }

        internal void Advance(double elapsed)
        {
            if (!InMotion) return;
            if (elapsed>=MotionMs) { FinishMotion(); return; }
            double t=Math.Max(0,elapsed/MotionMs);
            double progress=t*t*(3-2*t);
            Top=startTop+(destination.Top-startTop)*progress;
            ((Border)Content).Height=startHeight+(destination.Height-startHeight)*progress;
        }

        void StopFrames()
        {
            if (!InMotion) return;
            CompositionTarget.Rendering-=RenderFrame;
            var shown=(Border)Content;
            shown.ClearValue(HeightProperty);
            shown.ClearValue(VerticalAlignmentProperty);
            fixedBody.ClearValue(HeightProperty);
            fixedBody.ClearValue(VerticalAlignmentProperty);
            ((Grid)shown.Child).ClipToBounds=false;
            fixedBody=null; finalPanel=null;
        }

        internal void FinishMotion()
        {
            if (!InMotion) return;
            var panel=finalPanel;
            StopFrames();
            Content=panel;
            SetBox(destination);
        }
    }
}

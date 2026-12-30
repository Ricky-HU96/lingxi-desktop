using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LingxiDesk
{
    // 只读取系统指明的本地静态壁纸。各窗口共用一张小尺寸模糊图，不读取屏幕或其它窗口内容。
    internal static class WallpaperFrost
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Bounds
        {
            internal int Left,Top,Right,Bottom;
            internal Rect Area { get { return new Rect(Left,Top,Right-Left,Bottom-Top); } }
        }

        [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDesktopWallpaper
        {
            // 只声明所需方法，其余槽位占位，不调用更改壁纸的方法。
            void UnusedSetWallpaper();
            void GetWallpaper([MarshalAs(UnmanagedType.LPWStr)]string id,[MarshalAs(UnmanagedType.LPWStr)]out string file);
            void GetMonitorDevicePathAt(uint index,[MarshalAs(UnmanagedType.LPWStr)]out string id);
            void GetMonitorDevicePathCount(out uint count);
            void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)]string id,out Bounds area);
            void UnusedSetBackgroundColor();
            void GetBackgroundColor(out uint color);
            void UnusedSetPosition();
            void GetPosition(out int position);
        }

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hwnd,out Bounds box);

        static DrawingGroup cache;
        static readonly Dictionary<int,DrawingGroup> levels=new Dictionary<int,DrawingGroup>();
        static readonly HashSet<int> building=new HashSet<int>();

        internal static int Radius(double opacity) { return (int)Math.Round(opacity*10); }

        // 每档只在首次使用时生成一次。各卡片共享同一份缩图，原始图片不保留。
        static async void Prepare(DrawingGroup original,int radius)
        {
            if (!building.Add(radius)) return;
            DrawingGroup result=null;
            try
            {
                result=await Task.Run(delegate {
                    var group=new DrawingGroup();
                    foreach (ImageDrawing part in original.Children)
                        group.Children.Add(Blur((BitmapSource)part.ImageSource,part.Rect,radius));
                    group.Freeze();
                    return group;
                });
            }
            catch (Exception) { result=original; }
            finally { building.Remove(radius); }
            if (cache==original) levels[radius]=result;
            if (Changed!=null) Changed();
        }
        static event Action Changed;
        static bool ready,pending,retry;

        // 取当前卡片覆盖区域的亮度，支持副屏负坐标。纯色桌面和不可读取的壁纸使用系统桌面色。
        internal static double Brightness(DrawingGroup wall,Rect box)
        {
            double sum=0;
            int count=0;
            var pixel=new byte[4];
            if (wall!=null) foreach (ImageDrawing part in wall.Children)
            {
                var screen=part.Rect;
                var sample=Rect.Intersect(screen,box);
                if (sample.IsEmpty || sample.Width<=0 || sample.Height<=0) continue;
                var image=(BitmapSource)part.ImageSource;
                for (int i=0;i<5;i++) for (int j=0;j<5;j++)
                {
                    int x=(int)((sample.X-screen.X+(i+.5)*sample.Width/5)*image.PixelWidth/screen.Width);
                    int y=(int)((sample.Y-screen.Y+(j+.5)*sample.Height/5)*image.PixelHeight/screen.Height);
                    image.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
                    sum+=.2126*pixel[2]+.7152*pixel[1]+.0722*pixel[0];
                    count++;
                }
            }
            var color=System.Drawing.SystemColors.Desktop;
            return count==0 ? .2126*color.R+.7152*color.G+.0722*color.B : sum/count;
        }

        internal static void Attach(ZoneWindow window,Border layer,double opacity,Action<double> contrast)
        {
            var brush=new DrawingBrush { ViewboxUnits=BrushMappingMode.Absolute, Stretch=Stretch.Fill };
            HwndSource source=null;
            Action align=delegate {
                Bounds rect;
                if (source==null || source.IsDisposed || !GetWindowRect(source.Handle,out rect) ||
                    rect.Right<=rect.Left || rect.Bottom<=rect.Top) return;
                if (opacity>0)
                {
                    brush.Viewbox=rect.Area;
                    DrawingGroup soft;
                    int radius=Radius(opacity);
                    if (RuntimeOptions.Mode==0) radius=radius<=3 ? 2 : radius<=7 ? 5 : 9;
                    if (cache!=null && levels.TryGetValue(radius,out soft))
                    { brush.Drawing=soft; layer.Background=brush; }
                    else
                    {
                        layer.Background=null;
                        if (cache!=null) Prepare(cache,radius);
                    }
                }
                if (contrast!=null) contrast(Brightness(cache,rect.Area));
            };
            EventHandler moved=delegate { align(); };
            SizeChangedEventHandler sized=delegate { align(); };
            layer.Loaded+=delegate {
                source=PresentationSource.FromVisual(window) as HwndSource;
                if (source==null) return;
                window.LocationChanged+=moved;
                window.SizeChanged+=sized;
                source.AddHook(Watch);
                Changed+=align;
                align();
                if (!ready && !pending) Refresh();
            };
            layer.Unloaded+=delegate {
                window.LocationChanged-=moved;
                window.SizeChanged-=sized;
                if (source!=null && !source.IsDisposed) source.RemoveHook(Watch);
                source=null; brush.Drawing=null;
                Changed-=align;
                // 切换布局会先卸下旧卡片再加载新卡片，等本次刷新完毕再清掉共享缓存。
                layer.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate {
                    if (Changed==null) { cache=null; levels.Clear(); ready=false; }
                }));
            };
        }

        static IntPtr Watch(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled)
        {
            // 系统调整显示器或切换壁纸时主动更新。一次广播会到达多个窗口，合并其重复请求。
            if (message==0x007E || (message==0x001A && wParam==new IntPtr(20))) Refresh();
            return IntPtr.Zero;
        }

        internal static void ProfileChanged()
        {
            if (Changed!=null) Refresh();
        }

        static async void Refresh()
        {
            if (pending) { retry=true; return; }
            pending=true;
            try
            {
                do
                {
                    await Task.Delay(180);
                    retry=false;
                    var blurred=await Task.Run((Func<DrawingGroup>)ReadLocal);
                    if (Changed==null) { cache=null; levels.Clear(); ready=false; return; }
                    if (retry) continue;
                    levels.Clear(); cache=blurred;
                    ready=true;
                    Changed();
                } while (retry);
            }
            finally { pending=false; }
        }

        static DrawingGroup ReadLocal()
        {
            IDesktopWallpaper wallpapers=null;
            try
            {
                var cls=Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"));
                wallpapers=(IDesktopWallpaper)Activator.CreateInstance(cls);
                uint count,background;
                int position;
                wallpapers.GetMonitorDevicePathCount(out count);
                wallpapers.GetPosition(out position);
                wallpapers.GetBackgroundColor(out background);
                var areas=new List<KeyValuePair<Rect,string>>();
                var all=Rect.Empty;
                for (uint i=0;i<count;i++)
                {
                    try
                    {
                        string id,path;
                        Bounds screen;
                        wallpapers.GetMonitorDevicePathAt(i,out id);
                        wallpapers.GetMonitorRECT(id,out screen);
                        if (screen.Left>=screen.Right || screen.Top>=screen.Bottom) continue;
                        all.Union(screen.Area);
                        wallpapers.GetWallpaper(id,out path);
                        if (!String.IsNullOrEmpty(path)) areas.Add(new KeyValuePair<Rect,string>(screen.Area,path));
                    }
                    catch (COMException) { /* 系统还可能保留拔出的显示器条目。 */ }
                }
                var wall=new DrawingGroup();
                foreach (var unit in areas)
                {
                    try
                    {
                        var image=ReadImage(unit.Value,unit.Key,all,position,background);
                        if (image!=null) wall.Children.Add(image);
                    }
                    catch (Exception) { /* 壁纸损坏或已被删除时，此屏使用纯柔雾材质。 */ }
                }
                wall.Freeze();
                return wall.Children.Count>0 ? wall : null;
            }
            catch (Exception) { return null; }
            finally { if (wallpapers!=null) Marshal.ReleaseComObject(wallpapers); }
        }

        static ImageDrawing ReadImage(string path,Rect screen,Rect all,int position,uint background)
        {
            if (path.Length<4 || path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0 ||
                new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed) return null;
            // 跳过网络位置、目录联接及需要下载的云端占位文件。
            const FileAttributes skip=FileAttributes.ReparsePoint|FileAttributes.Offline|(FileAttributes)0x440000;
            var info=new FileInfo(path);
            for (var parent=info.Directory;parent!=null;parent=parent.Parent)
                if ((parent.Attributes&skip)!=0) return null;
            if (!info.Exists || (info.Attributes&skip)!=0 || info.Length>48*1024*1024) return null;
            using (var stream=info.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            {
                var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.IgnoreColorProfile,
                    BitmapCacheOption.None);
                if (!(decoder is JpegBitmapDecoder || decoder is PngBitmapDecoder || decoder is BmpBitmapDecoder)) return null;
                var picture=decoder.Frames[0];
                if (picture.PixelWidth>16384 || picture.PixelHeight>16384 ||
                    (long)picture.PixelWidth*picture.PixelHeight>40000000) return null;
                return Soften(picture,screen,all,position,background,0);
            }
        }

        internal static Rect Placement(Size original,Rect screen,Rect all,int mode)
        {
            if (mode==1) return new Rect(0,0,original.Width,original.Height);
            if (mode==2) return screen;
            var area=mode==5 ? all : screen;
            double x=area.Width/original.Width,y=area.Height/original.Height;
            double factor=mode==0 ? 1 : mode==3 ? Math.Min(x,y) : Math.Max(x,y);
            double w=original.Width*factor,h=original.Height*factor;
            return new Rect(area.X+(area.Width-w)/2,area.Y+(area.Height-h)/2,w,h);
        }

        // 先按系统填充方式缩至四分之一，再沿横纵方向分别做两遍滑动平均。
        internal static ImageDrawing Soften(BitmapSource original,Rect screen,Rect all,int mode,uint background,int radius=5)
        {
            var photo=new ImageBrush(original) { Stretch=Stretch.Fill,ViewportUnits=BrushMappingMode.Absolute,
                TileMode=mode==1 ? TileMode.Tile : TileMode.None,
                Viewport=Placement(new Size(original.PixelWidth,original.PixelHeight),screen,all,mode) };
            double scale=Math.Min(.25,(RuntimeOptions.Mode==0 ? 480 : RuntimeOptions.Mode==2 ? 1200 : 800)/Math.Max(screen.Width,screen.Height));
            int w=Math.Max(1,(int)Math.Ceiling(screen.Width*scale)),h=Math.Max(1,(int)Math.Ceiling(screen.Height*scale));
            var canvas=new DrawingVisual();
            using (var dc=canvas.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(w/screen.Width,h/screen.Height));
                dc.PushTransform(new TranslateTransform(-screen.X,-screen.Y));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb((byte)background,(byte)(background>>8),
                    (byte)(background>>16))),null,screen);
                dc.DrawRectangle(photo,null,screen);
                dc.Pop(); dc.Pop();
            }
            var reduced=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            reduced.Render(canvas);
            return Blur(reduced,screen,radius);
        }

        internal static ImageDrawing Blur(BitmapSource reduced,Rect screen,int radius)
        {
            int w=reduced.PixelWidth,h=reduced.PixelHeight;
            var pixels=new byte[w*h*4];
            reduced.CopyPixels(pixels,w*4,0);
            var temp=new byte[pixels.Length];
            for (int pass=0;radius>0 && pass<2;pass++)
            {
                Sweep(pixels,temp,w,h,radius);
                Sweep(temp,pixels,h,w,radius);
            }
            var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,pixels,w*4);
            var drawing=new ImageDrawing(bitmap,screen);
            drawing.Freeze();
            return drawing;
        }

        // 写出时交换横纵坐标，第二遍即可用同一算法处理纵列并复原坐标。
        static void Sweep(byte[] src,byte[] dst,int width,int height,int radius)
        {
            for (int row=0;row<height;row++)
                for (int channel=0;channel<3;channel++)
                {
                    int first=row*width*4+channel,total=0,left=0,right=0;
                    for (int i=0;i<width;i++)
                    {
                        while (right<width && right<=i+radius) total+=src[first+4*right++];
                        if (left<i-radius) total-=src[first+4*left++];
                        dst[(i*height+row)*4+channel]=(byte)(total/(right-left));
                    }
                }
        }
    }
}

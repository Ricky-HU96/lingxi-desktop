using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LingxiDesk
{
    internal static class Patch64
    {
        static void Check(bool success,string why)
        {
            if (!success) throw new InvalidOperationException("抽屉预览测试失败，"+why);
        }

        // 向隔离窗口投递拖放路由事件，不抓取用户的鼠标。
        static DragDropEffects Send(ZoneWindow window,RoutedEvent type,IDataObject data)
        {
            var surface=(Border)window.Content;
            var args=(DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),BindingFlags.Instance|BindingFlags.NonPublic,
                null,new object[]{data,DragDropKeyStates.LeftMouseButton,DragDropEffects.All|DragDropEffects.Link,surface,new Point(12,9)},null);
            args.RoutedEvent=type;
            surface.RaiseEvent(args);
            return args.Effects;
        }

        static void WaitForHover()
        {
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(280) };
            timer.Tick+=delegate { timer.Stop(); frame.Continue=false; };
            timer.Start(); Dispatcher.PushFrame(frame);
        }

        static void Step(DeskController c,double fraction)
        {
            foreach (var w in c.Windows.Values) w.Advance(ZoneWindow.MotionMs*fraction);
        }

        // 用与桌面相同的卡片和插值函数生成示例，使用隔离目录中的模拟文件。
        internal static void Sample(string output)
        {
            string root=Path.Combine(output,"隔离测试",Guid.NewGuid().ToString("N"));
            string source=Path.Combine(root,"模拟桌面");
            Directory.CreateDirectory(source);
            var names=new [] {"周会.docx","日程.xlsx","简报.pptx","方案.pdf","说明.txt","清单.xlsx","计划.docx","附件.zip",
                "日出.jpg","草地.jpg","旅行.png","壁纸.png"};
            foreach (string name in names) File.WriteAllText(Path.Combine(source,name),"样例");
            using (var c=new DeskController(Path.Combine(root,"布局"),source))
            {
                var files=DeskItems.Read(source);
                c.Accept(files,true);
                var a=c.Model.Create("项目资料");
                var b=c.Model.Create("旅行照片");
                c.Model.MoveMany(files.Where(f=>f.Category!="图片").Select(f=>f.Id),a.Key,null);
                c.Model.MoveMany(files.Where(f=>f.Category=="图片").Select(f=>f.Id),b.Key,null);
                a.Tint=0; b.Tint=1; a.Top=12; a.Left=12; a.Placed=true;
                c.JoinDrawer(a,b,4); c.Toggle(); c.ManualFrames=true;
                var gif=new GifBitmapEncoder();
                var delays=new System.Collections.Generic.List<int>();
                Action<int> frame=delay=>{
                    var drawing=new DrawingVisual();
                    using (var dc=drawing.RenderOpen())
                    {
                        dc.DrawRectangle(View.Brush("#32465C"),null,new Rect(0,0,355,414));
                        foreach (var panel in new [] {a,b})
                        {
                            var win=c.Windows[panel.Key];
                            var card=(Border)win.Content;
                            card.Width=win.Width;
                            double h=Math.Round(win.VisibleHeight);
                            var size=new Size(win.Width,h);
                            card.Measure(size); card.Arrange(new Rect(size)); card.UpdateLayout();
                            var brush=new VisualBrush(card) { AutoLayoutContent=false,ViewboxUnits=BrushMappingMode.Absolute,
                                Viewbox=new Rect(size),Stretch=Stretch.Fill };
                            dc.DrawRectangle(brush,null,new Rect(12,Math.Round(win.Top),size.Width,size.Height));
                        }
                    }
                    var target=new RenderTargetBitmap(355,414,96,96,PixelFormats.Pbgra32);
                    target.Render(drawing);
                    delays.Add(delay);
                    var indexed=new FormatConvertedBitmap(target,PixelFormats.Indexed8,new BitmapPalette(target,255),0);
                    gif.Frames.Add(BitmapFrame.Create(indexed));
                };
                Action transition=delegate {
                    for (int i=1;i<=11;i++) { Step(c,i/11.0); frame(i==11 ? 70 : 2); }
                };
                frame(50);
                c.ToggleFold(a); transition();
                c.Hover(b); c.ShowHover(); transition();
                c.EndHover(); transition();
                c.ToggleFold(a); transition();
                // 系统编码器忽略帧延迟。沿数据块边界写入时间与循环标记，保留原始图像数据。
                using (var stream=new MemoryStream())
                {
                    gif.Save(stream);
                    var data=stream.ToArray();
                    var offsets=new System.Collections.Generic.List<int>();
                    int start=13+PaletteBytes(data[10]),pos=start,index=0;
                    while (data[pos]!=0x3B)
                    {
                        if (data[pos]==0x21)
                        {
                            if (data[pos+1]==0xF9) data[pos+4]=(byte)delays[index];
                            pos+=2;
                        }
                        else if (data[pos]==0x2C)
                        {
                            if (pos<8 || data[pos-8]!=33 || data[pos-7]!=249 || data[pos-6]!=4) offsets.Add(pos);
                            else offsets.Add(-1);
                            pos+=11+PaletteBytes(data[pos+9]); index++;
                        }
                        else throw new InvalidDataException("无法识别动图数据块");
                        while (data[pos]!=0) pos+=1+data[pos];
                        pos++;
                    }
                    Check(index==delays.Count,"动图帧数");
                    using (var file=File.Create(Path.Combine(output,"抽屉联动示例.gif")))
                    {
                        file.Write(data,0,start);
                        var loop=new byte[]{33,255,11,78,69,84,83,67,65,80,69,50,46,48,3,1,0,0,0};
                        file.Write(loop,0,loop.Length);
                        for (int i=0;i<offsets.Count;i++)
                        {
                            if (offsets[i]<0) continue;
                            file.Write(data,start,offsets[i]-start);
                            file.Write(new byte[]{33,249,4,0,(byte)delays[i],0,0,0},0,8);
                            start=offsets[i];
                        }
                        file.Write(data,start,data.Length-start);
                    }
                }
            }
        }

        static int PaletteBytes(byte flags)
        {
            return (flags & 128)==0 ? 0 : 6<<(flags & 7);
        }

        static void Space()
        {
            var a=new Zone { Columns=4,Top=15 }; var b=new Zone(); var d=new Zone();
            var parts=new System.Collections.Generic.List<Zone>{a,b,d};
            DrawerLayout.Fit(parts,a,new Rect(0,0,1200,1100),36,p=>10,a,true);
            Check(!a.Fold && !b.Fold && !d.Fold,"空间够用却收起其他抽屉");
            DrawerLayout.Fit(parts,a,new Rect(0,0,1200,690),36,p=>10,a,true);
            Check(!a.Fold && b.Fold && !d.Fold && d.Top+d.FitHeight<=690,"应仅收起必要的层");
            b.Fold=false; a.Top=320;
            DrawerLayout.Fit(parts,a,new Rect(0,0,1200,960),36,p=>10,a,true);
            Check(!a.Fold && !b.Fold && !d.Fold && d.Top+d.FitHeight<=960,"未利用上方空间");
            a.Top=12;
            DrawerLayout.Fit(parts,a,new Rect(0,0,1200,710),36,p=>p==b ? 1 : p==d ? 20 : 10,a,true);
            Check(!a.Fold && !b.Fold && d.Fold,"应优先收起足以腾出空间的一层");
            d.Fold=false;
            DrawerLayout.Fit(parts,a,new Rect(0,0,1200,620),36,p=>40,null);
            Check(parts.All(z=>!z.Fold) && d.Top+d.FitHeight<=620,"新增图标导致原先打开的层被收起");
        }

        internal static void Run(string output,string path,string source)
        {
            Space();
            string folder=Path.Combine(path,"临时展开");
            Directory.CreateDirectory(folder);
            string file=Path.Combine(folder,"layout.xml");
            const string old="<Layout><FormatVersion>10</FormatVersion></Layout>";
            File.WriteAllText(file,old);
            var items=Enumerable.Range(1,36).Select(i=>new DeskItem { Id="演示"+i,Name="文件 "+i,Category="文档",
                Path=Path.Combine(source,"样例"+i+".txt") }).ToList();
            string first,second,third;
            using (var c=new DeskController(folder,source))
            {
                c.Accept(items,true);
                var m=c.Model;
                Check(m.FormatVersion==11 && File.ReadAllText(file+".v063")==old,"升级备份");
                var a=m.Category("文档"); var b=m.Create("合同"); var d=m.Create("资料"); var e=m.Create("图纸");
                first=a.Key; second=b.Key; third=d.Key;
                m.MoveMany(items.Skip(18).Select(i=>i.Id),b.Key,null);
                var note=m.AddWidget("note"); note.Text="保留这段内容";
                a.Placed=true; a.Left=a.Top=12;
                c.JoinDrawer(a,b,5);
                c.JoinDrawer(d,e,4);
                c.Toggle();
                c.ManualFrames=true;
                var wa=c.Windows[a.Key]; var wb=c.Windows[b.Key]; var wd=c.Windows[d.Key]; var wn=c.Windows[note.Key];
                c.ToggleFold(a);
                Check(wa.InMotion && wb.InMotion,"抽屉未同步启动");
                Step(c,.5);
                Check(wa.VisibleHeight>48 && wa.VisibleHeight<a.FitHeight && Math.Abs(wa.Top+wa.VisibleHeight+8-wb.Top)<.1,"半程标题间隙");
                LayoutTest.Render((Border)wa.Content,(int)wa.Width,(int)wa.VisibleHeight,Path.Combine(output,"抽屉中间帧.png"));
                double half=wa.VisibleHeight;
                c.ToggleFold(a);
                Check(Math.Abs(wa.VisibleHeight-half)<.01,"连续反向出现跳变");
                Step(c,1);
                Check(!wa.InMotion && wa.Height==48 && wb.Top==wa.Top+56,"收起结束位置");
                c.ToggleFold(note); Step(c,.45);
                Check(wn.InMotion && wn.VisibleHeight>48 && wn.VisibleHeight<note.Height,"组件收起没有过渡");
                Step(c,1); c.ToggleFold(note); Step(c,1);
                Check(wn.Height==note.Height && note.Text=="保留这段内容","组件展开尺寸或内容");
                c.ToggleFold(a); Step(c,1);
                var transfer=new DataObject(ZoneCard.Transfer,items[0].Id);
                c.Pick(items[0].Id,a,false,false); c.Pick(items[1].Id,a,true,false);
                var foreign=new DataObject(DataFormats.FileDrop,new[]{Path.Combine(source,"未登记.txt")});
                Check(Send(wb,DragDrop.PreviewDragEnterEvent,foreign)==DragDropEffects.None,"接收外部未知文件");
                var paths=new DataObject(DataFormats.FileDrop,new[]{items[0].Path,items[1].Path});
                Check(Send(wb,DragDrop.PreviewDragEnterEvent,paths)==DragDropEffects.Link,"已知文件路径未识别");
                Send(wb,DragDrop.PreviewDragLeaveEvent,paths); WaitForHover();
                Check(c.DisplayPanel(b)==b,"快速掠过误展开");
                double originalTop=b.Top;
                Check(Send(wb,DragDrop.PreviewDragOverEvent,transfer)==DragDropEffects.Move,"分区拖动未识别");
                WaitForHover(); Step(c,1);
                var peek=c.DisplayPanel(b);
                Check(peek!=b && !peek.Fold && !a.Fold && b.Fold && wb.Height>48,"临时展开污染模型");
                Check(wb.Top<=originalTop && wb.Top+wb.Height>=originalTop+48,"目标逃离指针");
                string warning;
                new LayoutFile(folder).Save(m);
                var persisted=new LayoutFile(folder).Load(out warning);
                Check(!persisted.Find(first).Fold && persisted.Find(second).Fold,"自动保存写入临时状态");
                Send(wb,DragDrop.PreviewDragLeaveEvent,transfer);
                Send(wd,DragDrop.PreviewDragEnterEvent,transfer);
                c.ShowHover(); Step(c,1);
                Check(wb.Height==48 && wd.Height>48 && c.DisplayPanel(b)==b,"跨组悬停残留");
                c.EndHover(); Step(c,1);
                Check(wd.Height==48 && e.Fold && d.Fold && m.For(items[0].Id)==first,"取消拖动改变原布局");
                Send(wb,DragDrop.PreviewDragEnterEvent,transfer); c.ShowHover(); Step(c,1);
                Send(wb,DragDrop.PreviewDragLeaveEvent,transfer); WaitForHover(); Step(c,1);
                Check(wb.Height==48 && b.Top==originalTop,"离开没有还原");
                Send(wb,DragDrop.PreviewDragEnterEvent,transfer); c.ShowHover(); Step(c,.35);
                Check(Send(wb,DragDrop.PreviewDropEvent,transfer)==DragDropEffects.Move,"落下失败");
                c.EndHover(); Step(c,1);
                Check(m.For(items[0].Id)==second && m.For(items[1].Id)==second && !a.Fold && b.Fold &&
                    wb.Height==48 && wa.Height>48 && !wb.InMotion,"批量移动或还原失败");
                c.Undo(); Step(c,1);
                Check(c.Model.For(items[0].Id)==first && c.Model.Find(second).Fold && !c.Model.Find(first).Fold,"撤销混入预览记录");
                Send(c.Windows[second],DragDrop.PreviewDropEvent,paths); Step(c,1);
                Check(c.Model.For(items[0].Id)==second && c.Model.Find(second).Fold,"快速放下改变折叠状态");
                c.Restore();
            }
            string error;
            var restored=new LayoutFile(folder).Load(out error);
            Check(error=="" && restored.For(items[1].Id)==second && restored.Find(second).Fold &&
                !restored.Find(first).Fold && restored.Find(third).Fold,"重启后状态不一致");
            Console.WriteLine("通过：0.6.3 升级、分区与组件动画、反向切换、抽屉联动、悬停避让、跨组取消、批量落下、撤销及重启。");
        }
    }
}

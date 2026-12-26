using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Drawing = System.Drawing;

namespace LingxiDesk
{
    internal static class OcrTest
    {
        static void Assert(bool ok,string reason)
        {
            if (!ok) throw new InvalidOperationException("取字测试失败，"+reason);
        }

        static string Example(string folder,bool transparent)
        {
            string path=Path.Combine(folder,transparent ? "透明截图.png" : "识别样例.png");
            using (var image=new Drawing.Bitmap(860,205))
            using (var surface=Drawing.Graphics.FromImage(image))
            using (var font=new Drawing.Font("Microsoft YaHei",32))
            {
                surface.Clear(transparent ? Drawing.Color.Transparent : Drawing.Color.White);
                surface.DrawString("灵犀桌面 测试文字 12345\nLingxi Desk 67890",font,Drawing.Brushes.Black,20,16);
                image.Save(path,Drawing.Imaging.ImageFormat.Png);
            }
            return path;
        }

        static void Wait(Task task)
        {
            if (!task.IsCompleted)
            {
                var frame=new DispatcherFrame();
                var dispatcher=Dispatcher.CurrentDispatcher;
                var timeout=new DispatcherTimer { Interval=TimeSpan.FromSeconds(55) };
                timeout.Tick+=delegate { frame.Continue=false; };
                task.ContinueWith(done=>dispatcher.BeginInvoke(new Action(delegate { frame.Continue=false; })));
                timeout.Start();
                try { Dispatcher.PushFrame(frame); }
                finally { timeout.Stop(); }
            }
            Assert(task.IsCompleted,"异步识别未完成");
            task.GetAwaiter().GetResult();
        }

        internal static void Run(string output)
        {
            var ambient=SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            try { Exercise(output); }
            finally { SynchronizationContext.SetSynchronizationContext(ambient); }
        }

        static void Exercise(string output)
        {
            Assert(OcrText.CleanText("\t第\u200b一\u0001行\r\n \r\n......  8\n\n 🌟\uD83C ")=="第一行\n\n🌟","过滤控制字符、噪声和孤立代理");
            Assert(OcrText.Display(" 灵 犀 桌 面\n\nHello World ")=="灵犀桌面"+Environment.NewLine+Environment.NewLine+"Hello World","中英文分词");
            string folder=Path.Combine(output,"隔离测试","取字-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string paper=Example(folder,false), clear=Example(folder,true);
            string bad=Path.Combine(folder,"损坏.png");
            File.WriteAllText(bad,"内容不是图片");
            var original=File.ReadAllBytes(paper);
            var model=new Zone { Kind="ocr",Title="拖图取字",Tint=1 };
            var card=(OcrCard)OcrCard.Build(null,model,false);
            var peer=(OcrCard)OcrCard.Build(null,new Zone { Kind="ocr" },true);
            var preview=new System.Windows.Controls.Primitives.UniformGrid { Columns=2,Background=View.Brush("#E6F6F2") };
            preview.Children.Add(card); preview.Children.Add(peer);
            var data=new DataObject(DataFormats.FileDrop,new [] { paper });
            Assert(card.GetPath(data)==paper && card.GetPath(new DataObject(DataFormats.FileDrop,new [] { paper,clear }))==null,
                "外部拖放未限制为单张图片");
            Assert(!OcrService.Supported(@"\\remote\share\demo.png") && !OcrService.Supported(@"C:\demo.lnk"),"接受了网络路径或快捷方式");
            using (var c=new DeskController(Path.Combine(folder,"布局"),folder))
            {
                var single=new DeskItem { Id="synthetic", Path=clear, Category="图片",Name="透明截图.png" };
                c.Items[single.Id]=single;
                var bound=(OcrCard)OcrCard.Build(c,new Zone { Kind="ocr" },true);
                Assert(bound.GetPath(new DataObject(ZoneCard.Transfer,single.Id))==clear &&
                    bound.GetPath(new DataObject(ZoneCard.Transfer,"not-here"))==null,"分区图标拖放判定");
            }
            var stopped=OcrService.ReadAsync(paper,null,new CancellationToken(true));
            Assert(stopped.IsCanceled,"取消后仍启动识别");
            var languages=OcrService.Languages();
            if (languages.Length==0)
            {
                Wait(card.Read(paper));
                Assert(card.Result=="" && card.Message.Contains("系统语言"),"无语言包时没有提示");
                Console.WriteLine("本机无识别语言，已验证缺少语言包时的提示。");
                return;
            }
            var chinese=languages.FirstOrDefault(x=>x.StartsWith("zh-Hans",StringComparison.OrdinalIgnoreCase));
            string lang=chinese ?? languages.FirstOrDefault(x=>x.StartsWith("en-",StringComparison.OrdinalIgnoreCase));
            string text=OcrService.ReadAsync(clear,lang,CancellationToken.None).GetAwaiter().GetResult();
            if (lang!=null) Assert(text.Contains("67890"),"透明截图未识别出测试数字");
            if (chinese!=null) Assert(text.Contains("灵犀桌面"),"未识别出中文");
            Wait(card.Read(bad));
            Assert(card.Result=="" && !String.IsNullOrEmpty(card.Message),"损坏图片未提示");
            Wait(card.Read(paper));
            Assert(!String.IsNullOrEmpty(card.Result) && peer.Result=="" && model.Text=="","跨卡片泄漏结果或写入布局");
            Assert(File.ReadAllBytes(paper).SequenceEqual(original),"修改了原图");
            LayoutTest.Render(preview,548,200,Path.Combine(output,"离线取字预览.png"));
            Console.WriteLine("通过：真实离线取字、透明截图、语言选择、分区及外部拖图、损坏恢复、文本清洗与实例隔离。");
        }
    }
}

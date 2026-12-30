using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

class MakeIcon
{
    static void Round(Graphics g, Brush b, int x, int y, int w, int h, int r)
    {
        int d = r * 2;
        using (var p = new GraphicsPath())
        {
            p.AddArc(x,y,d,d,180,90); p.AddArc(x+w-d,y,d,d,270,90);
            p.AddArc(x+w-d,y+h-d,d,d,0,90); p.AddArc(x,y+h-d,d,d,90,90);
            p.CloseFigure(); g.FillPath(b,p);
        }
    }
    static byte[] Render(int size)
    {
        using (var bmp = new Bitmap(size,size))
        using (var g = Graphics.FromImage(bmp))
        using (var bg = new LinearGradientBrush(new Point(0,0),new Point(256,256),Color.FromArgb(21,174,255),Color.FromArgb(54,41,187)))
        using (var mint = new LinearGradientBrush(new Point(60,36),new Point(60,185),Color.FromArgb(144,255,231),Color.FromArgb(15,209,187)))
        using (var gold = new LinearGradientBrush(new Point(157,36),new Point(157,134),Color.FromArgb(255,244,148),Color.FromArgb(255,152,45)))
        using (var pocket = new LinearGradientBrush(new Point(128,96),new Point(128,258),Color.FromArgb(219,254,255),Color.FromArgb(61,188,255)))
        using (var shade = new SolidBrush(Color.FromArgb(52,0,23,115)))
        using (var bytes = new MemoryStream())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.ScaleTransform(size/256f,size/256f);
            // 错落的两列卡片放入同一个收纳袋，托盘尺寸省略卡片细节。
            Round(g,bg,9,10,238,236,56);
            Round(g,shade,36,45,103,143,18);
            Round(g,mint,36,39,103,141,18);
            Round(g,gold,151,39,69,65,17);
            Round(g,Brushes.White,151,116,69,63,16);
            if (size>=48)
            {
                Round(g,Brushes.White,52,59,57,9,4);
                Round(g,Brushes.White,52,79,38,9,4);
            }
            using (var flap=new GraphicsPath())
            {
                flap.AddLine(9,110,69,110);
                flap.AddBezier(69,110,94,110,96,145,124,145);
                flap.AddLine(124,145,247,145);
                flap.AddLine(247,145,247,190);
                flap.AddArc(135,134,112,112,0,90);
                flap.AddLine(191,246,65,246);
                flap.AddArc(9,134,112,112,90,90);
                flap.CloseFigure();
                g.TranslateTransform(0,-8); g.FillPath(shade,flap); g.TranslateTransform(0,8);
                g.FillPath(pocket,flap);
            }
            Round(g,bg,88,179,80,17,8);
            bmp.Save(bytes,ImageFormat.Png); return bytes.ToArray();
        }
    }
    static void Main(string[] args)
    {
        int[] sizes = { 16,24,32,48,64,128,256 };
        var frames = new List<byte[]>();
        using (var file = new BinaryWriter(File.Create(args[0])))
        {
            file.Write((short)0); file.Write((short)1); file.Write((short)sizes.Length);
            int offset = 6+16*sizes.Length;
            foreach (var size in sizes)
            {
                var data = Render(size); frames.Add(data);
                file.Write((byte)size); file.Write((byte)size); file.Write((short)0);
                file.Write((short)1); file.Write((short)32); file.Write(data.Length); file.Write(offset);
                offset += data.Length;
            }
            foreach (var bytes in frames) file.Write(bytes);
        }
    }
}

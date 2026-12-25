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
        using (var bg = new LinearGradientBrush(new Point(18,18),new Point(198,250),Color.FromArgb(51,155,253),Color.FromArgb(14,68,162)))
        using (var sky = new SolidBrush(Color.FromArgb(166,224,255)))
        using (var mint = new SolidBrush(Color.FromArgb(110,239,205)))
        using (var bytes = new MemoryStream())
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.ScaleTransform(size/256f,size/256f);
            Round(g,bg,4,4,248,248,60);
            Round(g,Brushes.White,46,53,71,150,15);
            Round(g,mint,133,53,77,57,14);
            Round(g,sky,133,126,77,77,14);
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

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LingxiDesk
{
    // 仅在首次使用时解码缩图。整套卡片共享冻结后的画笔与纹理。
    internal static class Materials
    {
        static readonly Dictionary<string,BitmapSource> textures=new Dictionary<string,BitmapSource>();
        static readonly Dictionary<string,DrawingGroup> surfaces=new Dictionary<string,DrawingGroup>();
        static BitmapSource Texture(string id)
        {
            BitmapSource image;
            if (textures.TryGetValue(id,out image)) return image;
            using (var stream=typeof(Materials).Assembly.GetManifestResourceStream(id+".jpg"))
            {
                var picture=new BitmapImage();
                picture.BeginInit();
                picture.DecodePixelWidth=id=="Mountain" ? 600 : 320;
                picture.CacheOption=BitmapCacheOption.OnLoad;
                picture.StreamSource=stream;
                picture.EndInit(); picture.Freeze();
                textures.Add(id,picture);
                return picture;
            }
        }
        static Color Hue(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        static void Light(DrawingContext dc,string color,double x,double y,double rx,double ry)
        {
            var a=Hue(color);
            var brush=new RadialGradientBrush(a,Color.FromArgb(0,a.R,a.G,a.B));
            dc.DrawEllipse(brush,null,new Point(x,y),rx,ry);
        }
        static void Shape(DrawingContext dc,string hex,string data)
        {
            dc.DrawGeometry(View.Brush(hex),null,Geometry.Parse(data));
        }
        internal static Brush Paint(Appearance theme,int tint,double alpha)
        {
            string key=theme.Id+tint;
            DrawingGroup group;
            if (!surfaces.TryGetValue(key,out group))
            {
                group=new DrawingGroup();
                var rect=new Rect(0,0,360,220);
                using (var dc=group.Open())
                {
                    dc.PushClip(new RectangleGeometry(rect));
                    string start="#EAF5FF",end="#C9DDF7";
                    switch (theme.Id)
                    {
                        case "glow": start="#153C59"; end="#0B162E"; break;
                        case "linen": start="#FFFAF1"; end="#E4D4B9"; break;
                        case "night": start="#373B42"; end="#1B1D21"; break;
                        case "classic": start="#F1F4EC"; end="#C8D6CD"; break;
                    }
                    dc.DrawRectangle(new LinearGradientBrush(Hue(start),Hue(end),55),null,rect);
                    if (theme.Id=="mist")
                    {
                        Light(dc,"#A080BAFA",284,20,180,118);
                        Light(dc,"#F7FFFFFF",352,155,111,85);
                        Light(dc,"#DFFFFFFF",251,180,110,68);
                        Light(dc,"#BBFFFFFF",210,230,138,88);
                        Shape(dc,"#4AFFFFFF","M0,185 Q118,96 205,166 Q310,226 360,164 L360,220 L0,220 Z");
                    }
                    if (theme.Id=="glow")
                    {
                        Light(dc,"#8025BBD0",48,0,214,124);
                        Light(dc,"#73306FCA",316,170,130,124);
                        Shape(dc,"#384EC7E5","M0,166 C90,218 202,212 360,115 L360,220 L0,220 Z");
                        Shape(dc,"#85102946","M0,165 C120,135 215,257 360,158 L360,220 L0,220 Z");
                        Shape(dc,"#6F08132A","M0,204 Q74,172 180,204 T360,175 L360,220 L0,220 Z");
                    }
                    if (theme.Id=="linen" || theme.Id=="night")
                    {
                        bool linen=theme.Id=="linen";
                        var weave=new ImageBrush(Texture(linen ? "rough_linen" : "dark_rock")) {
                            TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,
                            Viewport=new Rect(0,0,linen ? 110 : 360,linen ? 110 : 360),Opacity=linen ? .14 : .29 };
                        dc.DrawRectangle(weave,null,rect);
                        Light(dc,linen ? "#82FFF9E1" : "#404C5362",50,24,310,204);
                    }
                    if (theme.Id=="classic")
                    {
                        dc.PushOpacity(.40);
                        dc.DrawImage(Texture("Mountain"),new Rect(0,24,360,224));
                        dc.Pop();
                        dc.DrawRectangle(new LinearGradientBrush(Hue("#F5EFF4EB"),Hue("#22DAE4D5"),73),null,rect);
                        Shape(dc,"#25537068","M0 204 L40 181 52 192 88 177 144 202 205 210 273 184 302 194 360 163 360 220 0 220 Z");
                    }
                    Light(dc,(theme.Dark ? "#4A" : "#29")+View.Colors[tint].Substring(1),15,4,210,182);
                    dc.Pop();
                }
                group.Freeze();
                surfaces.Add(key,group);
            }
            var paint=new DrawingBrush(group) { Stretch=Stretch.Fill,Opacity=alpha,
                ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,360,220) };
            paint.Freeze();
            return paint;
        }
    }
}

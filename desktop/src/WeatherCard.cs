using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace LingxiDesk
{
    internal static class WeatherCard
    {
        static string Degrees(double c)
        {
            return ((int)Math.Round(c,MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)+"°";
        }

        internal static string Condition(int code)
        {
            switch (code)
            {
                case 0: return "晴";
                case 1: return "少云";
                case 2: return "多云";
                case 3: return "阴";
                case 45: case 48: return "雾";
                case 51: case 53: case 55: return "毛毛雨";
                case 56: case 57: case 66: case 67: return "冻雨";
                case 61: return "小雨";
                case 63: return "中雨";
                case 65: return "大雨";
                case 71: return "小雪";
                case 73: return "中雪";
                case 75: return "大雪";
                case 77: return "雪粒";
                case 80: case 81: case 82: return "阵雨";
                case 85: case 86: return "阵雪";
                case 95: return "雷雨";
                case 96: case 99: return "雷雨伴冰雹";
                default: return "未知";
            }
        }

        // 图形共用同一套轮廓，按卡片和日预报的实际大小缩放。
        static FrameworkElement Icon(int code, bool daylight, int size)
        {
            var canvas = new Canvas { Width=80,Height=80 };
            Action<string,string> shape = delegate(string paths, string ink) {
                canvas.Children.Add(new Path { Data=Geometry.Parse(paths), Fill=View.Brush(ink) });
            };
            if (code <= 2)
            {
                double x=code==0 ? 40 : 29, y=code==0 ? 40 : 31;
                if (daylight)
                {
                    double r = code==0 ? 21 : 16;
                    for (int i=0;i<8;i++) canvas.Children.Add(new Line {
                        X1=x,Y1=y-r-6,X2=x,Y2=y-r-12,Stroke=View.Brush("#F7A322"),StrokeThickness=4.3,
                        StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
                        RenderTransform=new RotateTransform(i*45,x,y) });
                    var sun = new Ellipse { Width=2*r,Height=2*r,
                        Fill=new LinearGradientBrush(Color.FromRgb(255,213,96),Color.FromRgb(255,146,29),90) };
                    Canvas.SetLeft(sun,x-r); Canvas.SetTop(sun,y-r); canvas.Children.Add(sun);
                }
                else
                {
                    shape("M 42 9 A 30 30 0 1 0 70 49 A 28 28 0 0 1 42 9 Z","#516CBD");
                    shape("M 57 9 L 60 18 69 21 60 24 57 33 54 24 45 21 54 18 Z","#EBA234");
                }
            }
            if (code>0)
            {
                var cloud = new Path { Data=Geometry.Parse("M 19 52 A 14 14 0 0 1 19 24 A 21 21 0 0 1 59 20 A 16 16 0 0 1 60 52 Z"),
                    Fill = new LinearGradientBrush(Color.FromRgb(151,201,237),Color.FromRgb(67,127,192),90),
                    RenderTransform = code<3 ? (Transform)new MatrixTransform(.79,0,0,.79,16,24) :
                        new TranslateTransform(0,code==3 ? 9 : 0) };
                canvas.Children.Add(cloud);
                if (code>=95) shape("M 38 41 H 53 L 42 56 H 52 L 30 79 35 62 H 25 Z","#F7A322");
                else if (code==45 || code==48) shape("M 7 58 H 61 V 63 H 7 Z M 21 69 H 72 V 74 H 21 Z","#7494AC");
                else if (code>=51)
                {
                    bool snow = (code>=71 && code<=77) || code==85 || code==86;
                    for (int i=0; i<3; i++) canvas.Children.Add(new Line { X1=23+i*18,Y1=61,
                        X2=23+i*18-(snow ? 0 : 5),Y2=snow ? 62 : 71, Stroke=View.Brush("#2D8BCB"),
                        StrokeThickness=snow ? 8 : 5, StrokeStartLineCap=PenLineCap.Round, StrokeEndLineCap=PenLineCap.Round });
                }
            }
            var box = new Viewbox { Width=size,Height=size,Child=canvas,ToolTip=Condition(code) };
            System.Windows.Automation.AutomationProperties.SetName(box,Condition(code));
            return box;
        }

        static FrameworkElement Day(WeatherDay day)
        {
            var block = new StackPanel { VerticalAlignment=VerticalAlignment.Center, HorizontalAlignment=HorizontalAlignment.Center };
            var row = View.Row(); row.HorizontalAlignment = HorizontalAlignment.Center;
            var date = DateTime.ParseExact(day.Date,"yyyy-MM-dd",CultureInfo.InvariantCulture);
            row.Children.Add(View.Text(date.ToString("M/d",CultureInfo.InvariantCulture),12,View.Muted));
            var symbol = Icon(day.Code,true,21); symbol.Margin = new Thickness(4,0,0,0);
            row.Children.Add(symbol); block.Children.Add(row);
            var range = View.Text(Degrees(day.Low)+" / "+Degrees(day.High),12,View.Ink,true);
            range.HorizontalAlignment=HorizontalAlignment.Center;
            block.Children.Add(range);
            block.ToolTip = date.ToString("M月d日") + " · " + Condition(day.Code) + " · " + range.Text;
            return block;
        }

        internal static FrameworkElement Build(DeskController c, Zone z, bool preview)
        {
            var root = new DockPanel { Margin = new Thickness(12,0,12,preview ? 7 : 12) };
            bool busy = c.WeatherBusy(z);
            var error = c.WeatherError(z);
            var report = z.Forecast;
            var city = z.City;
            var line = View.Docked(root,new DockPanel { Height=27 },Dock.Top);
            var update = View.Tool("\uE72C","立即更新天气",delegate { c.RefreshWeather(z); });
            update.IsEnabled = !busy && city!=null;
            View.Docked(line,update,Dock.Right);
            var change = View.Button(city==null ? "选择城市" : city.Name,"\uE707",
                delegate { c.ChooseCity(z,Window.GetWindow(root)); },false,true);
            change.ToolTip = city == null ? "选择天气城市" : city.Name + " · " + city.Region + "（点击更换）";
            change.Padding = new Thickness(3,1,5,1);
            change.MinHeight=0; change.MaxWidth=155; change.Margin=new Thickness(0);
            var name = ((StackPanel)change.Content).Children[1] as TextBlock;
            name.MaxWidth=120; name.FontWeight=FontWeights.SemiBold;
            View.Docked(line,change);
            var sub = View.Text(city == null ? "" : city.Region,11,View.Muted);
            sub.ToolTip=city==null ? "" : city.Region;
            line.Children.Add(sub);

            var bottom = View.Docked(root,new DockPanel { Height=19,Margin=new Thickness(2,5,4,0) },Dock.Bottom);
            var link = View.Button("Open-Meteo",null,delegate {
                try { Process.Start(new ProcessStartInfo("https://open-meteo.com/") { UseShellExecute=true }); }
                catch (Exception) { View.Notice("无法打开天气来源页面。"); }
            },false,true);
            link.Content=View.Text("Open-Meteo",10.5,View.Blue);
            link.ToolTip="天气数据来自 Open-Meteo，点击访问数据来源";
            link.Padding=new Thickness(2,0,2,0); link.Margin=new Thickness(0); link.MinHeight=0;
            View.Docked(bottom,link,Dock.Right);
            string state = busy ? "正在更新…" : z.Paused ? "已暂停" : "";
            string tip = state;
            if (report != null)
            {
                var saved = new DateTime(z.UpdatedUtc,DateTimeKind.Utc).ToLocalTime();
                var age = DateTime.UtcNow - saved.ToUniversalTime();
                bool cached = error!=null || age.TotalMinutes >= z.RefreshMinutes || age.Ticks<0;
                if (error != null) state = "更新失败 · 缓存";
                else if (!busy && !z.Paused) state = cached ? "缓存" : "已更新";
                state += " " + saved.ToString(saved.Date==DateTime.Today ? "HH:mm" : "M/d HH:mm");
                tip = (error == null ? "" : error + "。") + "上次成功获取于本机 " + saved.ToString("M月d日 HH:mm") +
                    "，预报对应城市当地 " + report.LocalTime.Replace('T',' ') + "。";
            }
            var stamp = View.Text(state,11,error==null ? View.Muted : "#9C5217");
            stamp.ToolTip=tip;
            bottom.Children.Add(stamp);
            if (report == null)
            {
                var empty = new StackPanel { VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center };
                var prompt = View.Text(busy ? "正在获取三日预报…" : error ?? (city==null ? "请先选择城市" : "尚未获取天气"),14,View.Ink,true);
                prompt.HorizontalAlignment=HorizontalAlignment.Center;
                empty.Children.Add(prompt);
                if (!busy)
                {
                    var retry = View.Button(city==null ? "选择城市" : "重新获取",null,delegate {
                        if (city==null) c.ChooseCity(z,Window.GetWindow(root));
                        else c.RefreshWeather(z);
                    });
                    retry.Margin=new Thickness(0,10,0,0); empty.Children.Add(retry);
                }
                root.Children.Add(empty);
                return root;
            }
            var days = new UniformGrid { Columns=3 };
            foreach (var d in report.Days) days.Children.Add(Day(d));
            var forecast=View.Docked(root,new Border { Height=preview ? 49 : 59,CornerRadius=new CornerRadius(10),
                Child=days },Dock.Bottom);
            WidgetPalette.Inset(forecast);
            var now = View.Row();
            now.Children.Add(Icon(report.Code,report.IsDay,64));
            var temp = View.Text(Degrees(report.Temperature),43,View.Ink,true);
            temp.FontFamily = new FontFamily("Segoe UI");
            temp.Margin=new Thickness(6,0,12,0);
            temp.ToolTip="气温（摄氏度）";
            now.Children.Add(temp);
            var detail = new StackPanel { VerticalAlignment=VerticalAlignment.Center };
            detail.Children.Add(View.Text(Condition(report.Code)+"  ·  体感 "+Degrees(report.Feels),14,View.Ink,true));
            var secondary = View.Text("湿度 "+report.Humidity+"%   风速 "+Math.Round(report.Wind)+" 公里/时",11,View.Muted);
            secondary.Margin=new Thickness(0,5,0,0);
            detail.Children.Add(secondary);
            now.Children.Add(detail);
            root.Children.Add(new Viewbox { Child=now,Stretch=Stretch.Uniform,Margin=new Thickness(0,2,0,4),MaxWidth=405,MaxHeight=136 });
            return root;
        }
    }
}

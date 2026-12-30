using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LingxiDesk
{
    internal sealed class CityPicker : Window
    {
        internal WeatherCity Selection { get; private set; }
        internal Func<string,CancellationToken,Task<List<WeatherCity>>> Lookup = WeatherService.SearchAsync;
        readonly TextBox input = new TextBox { MaxLength=64, FontSize=15, Padding=new Thickness(9,7,9,7),
            BorderBrush=View.Brush("#A4BCD4"), VerticalContentAlignment=VerticalAlignment.Center };
        readonly StackPanel matches = new StackPanel();
        readonly TextBlock status = View.Text("",13,View.Muted);
        readonly Button search;
        readonly ScrollViewer scroll;
        CancellationTokenSource pending;

        internal CityPicker(WeatherCity current)
        {
            Title = "选择天气城市";
            FontFamily = View.Font; Icon = View.AppIcon;
            Width = Math.Min(472,SystemParameters.WorkArea.Width - 18);
            Height = Math.Min(510,SystemParameters.WorkArea.Height - 20);
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Fluent.Attach(this);
            WidgetPalette.Edit(input);
            var root = new DockPanel { Margin = new Thickness(22,19,22,16) };
            Content = root;
            var heading = View.Row();
            heading.Children.Add(View.Symbol("\uE706",22,"#C8730C"));
            var title = View.Text(current == null ? "添加城市天气" : "更换城市",20,View.Ink,true);
            title.Margin=new Thickness(9,0,0,0);
            heading.Children.Add(title);
            View.Docked(root,heading,Dock.Top);
            var caption = View.Text("搜索会发送输入的地名，选中后按城市坐标查询天气。不会自动定位。",12,View.Muted);
            caption.TextWrapping = TextWrapping.Wrap;
            caption.Margin = new Thickness(0,6,0,13);
            View.Docked(root,caption,Dock.Top);
            var line = new DockPanel();
            search = View.Button("搜索","\uE721",Submit,true);
            search.Margin = new Thickness(8,0,0,0);
            View.Docked(line,search,Dock.Right);
            input.Text = current == null ? "" : current.Name;
            System.Windows.Automation.AutomationProperties.SetName(input,"城市名称");
            input.KeyDown += delegate(object s, KeyEventArgs e) {
                if (e.Key == Key.Enter) { e.Handled = true; Submit(); }
            };
            input.TextChanged += delegate { CancelLookup(); ResetList(); };
            line.Children.Add(input);
            View.Docked(root,line,Dock.Top);
            var cities = new WrapPanel { Margin = new Thickness(0,10,0,12) };
            foreach (string name in new [] { "北京","上海","广州","深圳","杭州","成都" })
            {
                string place = name;
                var pick = View.Button(place,null,delegate { input.Text = place; Submit(); },false,true);
                pick.Padding = new Thickness(10,4,10,4); pick.MinHeight = 26;
                pick.Background = Fluent.Card; pick.Margin = new Thickness(0,0,7,4);
                cities.Children.Add(pick);
            }
            View.Docked(root,cities,Dock.Top);
            View.Docked(root,status,Dock.Top).Margin = new Thickness(0,0,0,8);
            var bottom = new DockPanel { Margin = new Thickness(0,9,0,0) };
            var cancel = View.Button("取消",null,Close);
            cancel.IsCancel = true; cancel.Margin = new Thickness(0);
            View.Docked(bottom,cancel,Dock.Right);
            bottom.Children.Add(View.Text("地名来自 GeoNames，天气来自 Open-Meteo",11,View.Muted));
            View.Docked(root,bottom,Dock.Bottom);
            scroll = new ScrollViewer { Content=matches, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            root.Children.Add(scroll);
            ResetList();
            Loaded += delegate { input.Focus(); input.SelectAll(); };
            Closed += delegate { CancelLookup(); };
        }

        void ResetList()
        {
            matches.Children.Clear();
            status.Text = "输入中文、拼音或外文城市名，按回车搜索。";
        }
        void CancelLookup()
        {
            var prior = pending;
            pending = null;
            if (prior != null) prior.Cancel();
            search.IsEnabled = true;
        }
        void Submit()
        {
            if (pending == null) Find(input.Text);
        }
        internal async void Find(string value)
        {
            CancelLookup();
            matches.Children.Clear();
            string text = (value ?? "").Trim();
            if (text.Length < 2) { status.Text = "请输入至少两个字符。"; return; }
            using (var source = new CancellationTokenSource())
            {
                pending = source;
                search.IsEnabled = false;
                status.Text = "正在查找城市…";
                try
                {
                    var list = await Lookup(text,source.Token);
                    if (pending != source) return;
                    status.Text = list.Count == 0 ? "没有找到这个城市，试试拼音或附近城市。" : "请核对地区，点击一项确认。";
                    foreach (var found in list)
                    {
                        var city = found;
                        string info = String.Join(" · ",new [] { city.Name,city.Region }.Where(s=>!String.IsNullOrEmpty(s)));
                        var button = View.Button(info,null,delegate { Selection = city; DialogResult = true; });
                        button.ToolTip = info;
                        button.Margin = new Thickness(0,0,4,6);
                        var row = new DockPanel { Width = Math.Max(172,Width-118) };
                        View.Docked(row,View.Symbol("\uE76C",14,View.Blue),Dock.Right);
                        var label = new StackPanel();
                        label.Children.Add(View.Text(city.Name,14,View.Ink,true));
                        label.Children.Add(View.Text(city.Region,12,View.Muted));
                        row.Children.Add(label); button.Content = row;
                        matches.Children.Add(button);
                    }
                    scroll.ScrollToTop();
                }
                catch (Exception ex)
                {
                    if (pending == source)
                        status.Text = ex is TimeoutException ? "搜索超时，请重试。" : "暂时无法查询城市，请检查网络后重试。";
                }
                finally
                {
                    if (pending == source) { pending = null; search.IsEnabled = true; }
                }
            }
        }
    }
}

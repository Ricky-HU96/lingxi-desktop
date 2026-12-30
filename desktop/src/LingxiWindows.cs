using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        Window connection;
        internal static Window ServiceWindow(Window owner,string title,int width,int height)
        {
            var window=new Window { Title=title, Icon=View.AppIcon, FontFamily=View.Font,
                Width=Math.Min(width,SystemParameters.WorkArea.Width-20),
                Height=Math.Min(height,SystemParameters.WorkArea.Height-20),
                Background=View.Brush("#FFFFFF"), WindowStartupLocation=WindowStartupLocation.CenterScreen };
            if (owner!=null && owner.IsVisible)
            { window.Owner=owner; window.WindowStartupLocation=WindowStartupLocation.CenterOwner; }
            return Fluent.Attach(window);
        }

        static TextBlock Hint(string text)
        {
            var hint=View.Text(text,13,View.Muted);
            hint.TextWrapping=TextWrapping.Wrap;
            hint.Margin=new Thickness(0,8,0,8);
            return hint;
        }

        static Button DeploymentLink(string title,string icon,string site,bool primary=false)
        {
            var link=View.Button(title,icon,delegate {
                try { Process.Start(new ProcessStartInfo(site) { UseShellExecute=true }); }
                catch { View.Notice("请在浏览器中打开 "+site); }
            },primary,!primary);
            link.ToolTip=site;
            link.Padding=new Thickness(9,5,9,5);
            link.Margin=new Thickness(0,0,4,0);
            return link;
        }

        internal static FrameworkElement DeploymentHint()
        {
            var panel=new StackPanel();
            panel.Children.Add(View.Text("还没有安装灵犀？",14,View.Ink,true));
            var intro=Hint("请从发布页下载安装包，按指南部署并启动服务。也可连接已有服务。只使用本机组件可跳过。");
            intro.Margin=new Thickness(0,4,0,6);
            panel.Children.Add(intro);
            var links=new WrapPanel();
            links.Children.Add(DeploymentLink("下载灵犀","\uE896",LingxiClient.Releases,true));
            links.Children.Add(DeploymentLink("部署指南","\uE8A5",LingxiClient.Deployment));
            links.Children.Add(DeploymentLink("GitHub 仓库","\uE8A7",LingxiClient.Repository));
            panel.Children.Add(links);
            return new Border { Background=Fluent.Card,CornerRadius=new CornerRadius(12),
                Padding=new Thickness(14,11,14,10),Child=panel,Margin=new Thickness(0,12,0,4) };
        }

        internal void ConnectLingxi(Window owner)
        {
            if (connection!=null) { connection.Activate(); return; }
            var window=ServiceWindow(owner,"灵犀连接",500,Lingxi.Connected ? 430 : 594);
            connection=window;
            window.ResizeMode=ResizeMode.NoResize;
            var page=new DockPanel { Margin=new Thickness(24,18,24,18) };
            var stack=new StackPanel();
            var actions=View.Row(); actions.HorizontalAlignment=HorizontalAlignment.Right;
            View.Docked(page,actions,Dock.Bottom);
            page.Children.Add(new ScrollViewer { Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled });
            window.Content=page;
            bool connected=Lingxi.Connected;
            stack.Children.Add(View.Text(connected ? "管理连接" : "连接已有灵犀",21,View.Ink,true));
            if (!connected) stack.Children.Add(DeploymentHint());
            var url=new TextBox { Text=Lingxi.Address,Padding=new Thickness(8),FontSize=14,IsReadOnly=connected };
            stack.Children.Add(Hint("服务地址 · 远程连接需要 HTTPS"));
            stack.Children.Add(url);
            var name=new TextBox { Padding=new Thickness(8),FontSize=14 };
            var password=new PasswordBox { Padding=new Thickness(8),FontSize=14 };
            WidgetPalette.Edit(url); WidgetPalette.Edit(name);
            password.Background=Fluent.Card;
            password.Foreground=View.Brush(RuntimeOptions.Dark ? "#FFFFFF" : View.Ink);
            password.BorderBrush=Fluent.Edge;
            if (!connected)
            {
                stack.Children.Add(Hint("账号 · 支持访客的服务可留空")); stack.Children.Add(name);
                stack.Children.Add(Hint("密码 · 仅用于这次登录")); stack.Children.Add(password);
            }
            else
            {
                stack.Children.Add(Hint("当前身份    "+Lingxi.Label));
                stack.Children.Add(Hint("断开后，桌面上的灵犀搜索结果、预览和对话会清空。服务端已有记录和浏览器中的登录状态不受影响。"));
            }
            var state=Hint(connected ? "" : "请核对服务地址。账号、密码和会话不会保存到布局。");
            stack.Children.Add(state);
            var close=View.Button("关闭",null,window.Close,false,true); close.IsCancel=true;
            actions.Children.Add(close);
            var submit=View.Button(connected ? "断开连接" : "连接",null,delegate {},true);
            submit.IsDefault=true;
            actions.Children.Add(submit);
            var stop=new CancellationTokenSource();
            window.Closed+=delegate { connection=null; stop.Cancel(); password.Clear(); };
            submit.Click+=async delegate {
                if (connected) { Lingxi.Disconnect(); window.Close(); return; }
                state.Text="正在检查灵犀服务…";
                submit.IsEnabled=url.IsEnabled=name.IsEnabled=password.IsEnabled=false;
                try
                {
                    await Lingxi.ConnectAsync(url.Text,name.Text,password.Password,stop.Token);
                    if (stop.IsCancellationRequested) return;
                    window.Close();
                    Home.Status(Lingxi.ModelReady ? "已连接灵犀，可在桌面使用资料检索和对话。" : "已连接灵犀，检索模型还在加载。");
                }
                catch (Exception ex)
                {
                    if (stop.IsCancellationRequested) return;
                    state.Text=ex is InvalidOperationException ? ex.Message : "无法建立会话，请检查账号或服务状态。";
                    state.Foreground=View.Brush(RuntimeOptions.Dark ? "#FFA191" : "#A33D26");
                    state.BringIntoView();
                    submit.IsEnabled=url.IsEnabled=name.IsEnabled=password.IsEnabled=true;
                    password.Clear();
                }
            };
            window.ShowDialog();
        }

        internal async void PreviewLingxi(Window owner,int fileId,string name)
        {
            if (!Lingxi.Connected || fileId<=0) return;
            var window=ServiceWindow(owner,"灵犀资料预览",710,608);
            var root=new DockPanel { Margin=new Thickness(22) };
            window.Content=root;
            View.Docked(root,View.Text(name,18,View.Ink,true),Dock.Top);
            var status=View.Docked(root,Hint("正在读取授权范围内的正文…"),Dock.Top);
            var body=new TextBox { TextWrapping=TextWrapping.Wrap,FontSize=15,IsReadOnly=true,Padding=new Thickness(12),
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto, BorderBrush=View.Brush("#DBE7F2") };
            WidgetPalette.Edit(body);
            root.Children.Add(body);
            var cancel=new CancellationTokenSource();
            Action clear=delegate { body.Clear(); window.Close(); };
            Lingxi.Changed+=clear;
            window.Closed+=delegate { Lingxi.Changed-=clear; cancel.Cancel(); body.Clear(); };
            window.Show();
            try
            {
                var data=await Lingxi.GetAsync("/api/preview/"+fileId+"/text?limit=120000",cancel.Token);
                if (cancel.IsCancellationRequested) return;
                body.Text=LingxiClient.Field(data,"text");
                status.Text=body.Text.Length==0 ? "没有可预览的文字。" :
                    LingxiClient.Field(data,"truncated")=="True" ? "仅显示前 12 万个字符。" : "正文预览";
            }
            catch (Exception ex)
            {
                if (!cancel.IsCancellationRequested) status.Text=ex is InvalidOperationException ? ex.Message : "无法预览这份资料。";
            }
        }
    }
}

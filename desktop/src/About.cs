using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        readonly string updateFolder;
        readonly CancellationTokenSource updateLifetime=new CancellationTokenSource();
        readonly DispatcherTimer updateTimer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(12) };
        Window aboutWindow;
        Version notified;
        bool polling;

        void ScheduleUpdates()
        {
            updateTimer.Tick+=async delegate {
                updateTimer.Interval=TimeSpan.FromHours(6);
                if (disposed || aboutWindow!=null || polling) return;
                polling=true;
                try
                {
                    var next=await DeskUpdate.Check(updateLifetime.Token);
                    if (disposed || aboutWindow!=null || next.Version<=DeskUpdate.Current || next.Version==notified) return;
                    // 拖动、编辑弹窗期间推迟提示，不打断正在进行的操作。
                    if (Mouse.LeftButton==MouseButtonState.Pressed || !Home.IsEnabled ||
                        (Home.IsVisible && !Home.IsActive && Home.OwnedWindows.Count>0))
                    {
                        updateTimer.Interval=TimeSpan.FromMinutes(3);
                        return;
                    }
                    notified=next.Version;
                    OpenAbout(next);
                }
                catch (Exception) { /* 后台检查失败时不弹窗，用户可在关于页重试。 */ }
                finally { polling=false; }
            };
            updateTimer.Start();
        }

        internal void About() { OpenAbout(null); }

        void OpenAbout(DeskUpdate next)
        {
            if (disposed) return;
            if (aboutWindow!=null) { aboutWindow.Activate(); return; }
            var owner=Home.IsVisible && Home.WindowState!=WindowState.Minimized ? Home : null;
            var window=ServiceWindow(owner,next==null ? "关于软件" : "灵犀桌面管家 · 发现新版本",530,465);
            aboutWindow=window;
            try
            {
                window.Content=AboutContent(window,next);
                window.ShowDialog();
            }
            finally { aboutWindow=null; }
        }

        internal FrameworkElement AboutContent(Window window,DeskUpdate initial)
        {
            var pending=initial;
            string paused=null;
            var tokenSource=CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
            var token=tokenSource.Token;
            window.Closed+=delegate {
                tokenSource.Cancel(); tokenSource.Dispose();
                if (paused!=null) DeskUpdate.Discard(paused);
            };
            var root=new DockPanel { Margin=new Thickness(25,23,25,17) };
            var header=new DockPanel();
            View.Docked(header,new Image { Source=View.AppIcon,Width=54,Height=54,Margin=new Thickness(0,0,14,0) });
            var brand=new StackPanel();
            brand.Children.Add(View.Text("灵犀桌面管家",21,View.Ink,true));
            brand.Children.Add(Hint("版本 "+DeskUpdate.Current+"    ·    64 位 Windows    ·    Ricky-HU96"));
            header.Children.Add(brand);
            View.Docked(root,header,Dock.Top);
            var foot=new DockPanel { Margin=new Thickness(0,14,0,0) };
            var action=View.Button(initial==null ? "检查更新" : "下载并更新","\uE72C",delegate { },true);
            var close=View.Button(initial==null ? "关闭" : "稍后",null,window.Close);
            View.Docked(foot,action,Dock.Right);
            View.Docked(foot,close,Dock.Right).Margin=new Thickness(0,0,9,0);
            foot.Children.Add(DeploymentLink("版本历史","\uE8A7",DeskUpdate.Repository+"/releases"));
            View.Docked(root,foot,Dock.Bottom);
            var body=new StackPanel();
            root.Children.Add(new ScrollViewer { Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            body.Children.Add(Hint("用分区整理图标，按需搭配桌面组件。桌面整理可独立运行。"));
            var panel=new StackPanel();
            var state=View.Text("",16,View.Ink,true);
            state.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(state);
            var notes=Hint("");
            panel.Children.Add(notes);
            var bar=new ProgressBar { Height=5,Maximum=100,Visibility=Visibility.Collapsed };
            panel.Children.Add(bar);
            body.Children.Add(new Border { Background=Fluent.Card,CornerRadius=new CornerRadius(10),
                Margin=new Thickness(0,9,0,7),Padding=new Thickness(16,15,16,10),Child=panel });
            body.Children.Add(Hint("启动后及每 6 小时自动检查 GitHub 正式版。有新版会提示，确认更新后会保存布局、退出并重新打开软件。"));
            var links=View.Row();
            links.Children.Add(DeploymentLink("查看项目主页","\uE8A7",DeskUpdate.Repository));
            links.Children.Add(View.Button("许可协议 · MITNC-1.1",null,delegate {
                using (var stream=typeof(DeskController).Assembly.GetManifestResourceStream("LICENSE"))
                using (var reader=new StreamReader(stream))
                {
                    var text=new TextBox { Text=reader.ReadToEnd(), IsReadOnly=true, TextWrapping=TextWrapping.Wrap,
                        VerticalScrollBarVisibility=ScrollBarVisibility.Auto, Padding=new Thickness(16) };
                    WidgetPalette.Edit(text);
                    Fluent.Attach(new Window { Owner=window, Title="许可协议 · MITNC-1.1", Width=660, Height=500,
                        WindowStartupLocation=WindowStartupLocation.CenterOwner, Content=text }).ShowDialog();
                }
            },false,true));
            body.Children.Add(links);
            body.Children.Add(Hint("素织、玄岩纹理来自 Poly Haven（CC0）。山岚采用大都会艺术博物馆开放馆藏（公有领域）。"));
            Action describe=delegate {
                state.Text=pending==null ? "软件更新" : "发现新版本 "+pending.Version;
                notes.Text=pending==null ? "点击「检查更新」查看最新版本。有新版时会自动下载并校验，安装前会请你确认。" :
                    (pending.Notes.Length>0 ? pending.Notes : "新版已可下载，更新后保留分区和组件设置。");
            };
            describe();
            action.Click+=async delegate {
                if (!action.IsEnabled || token.IsCancellationRequested) return;
                action.IsEnabled=false;
                close.Content=View.Text("取消",13);
                bar.Visibility=Visibility.Visible; bar.IsIndeterminate=true;
                string file=null;
                try
                {
                    if (pending==null)
                    {
                        state.Text="正在检查更新…"; notes.Text="正在获取正式版本信息。";
                        var result=await DeskUpdate.Check(token);
                        token.ThrowIfCancellationRequested();
                        if (result.Version<=DeskUpdate.Current)
                        {
                            state.Text=result.Version==DeskUpdate.Current ? "已是最新版本" : "当前版本高于公开版";
                            notes.Text="当前版本 "+DeskUpdate.Current+"   ·   GitHub 正式版 "+result.Version+"。无需更新。";
                            return;
                        }
                        pending=result;
                        notified=result.Version;
                    }
                    describe();
                    bar.IsIndeterminate=false; bar.Value=0;
                    var progress=new Progress<int>(value=>{
                        if (!token.IsCancellationRequested && bar.Visibility==Visibility.Visible)
                        { bar.Value=value; state.Text="正在下载 "+pending.Version+"    "+value+"%"; }
                    });
                    if (paused!=null) { file=paused; paused=null; }
                    else file=await pending.Download(updateFolder,progress,token);
                    token.ThrowIfCancellationRequested();
                    bar.Visibility=Visibility.Collapsed;
                    state.Text="已校验安装包 "+pending.Version;
                    string summary=pending.Notes.Length>220 ? pending.Notes.Substring(0,220)+"…" : pending.Notes;
                    if (!View.Confirm(window,"更新到 "+pending.Version+" 需要退出灵犀桌面管家。是否现在退出应用并开始更新？\n\n"+
                        "选择「是」将保存布局、退出并在更新后重新打开。选择「否」将暂停更新。\n\n"+summary,"退出并更新",
                        "是，退出并更新","否，暂停更新"))
                    {
                        paused=file; file=null;
                        state.Text="更新已暂停"; notes.Text="灵犀桌面管家继续运行。点「继续更新」可使用已下载的安装包，关闭窗口将清除本次下载。";
                        action.Content=View.Text("继续更新",13,"#FFFFFF",true);
                        return;
                    }
                    token.ThrowIfCancellationRequested();
                    if (!Ready || TestFolder!=null) throw new InvalidDataException("桌面尚未就绪，已停止安装。");
                    try { storage.Save(Model); }
                    catch (Exception) { throw new InvalidDataException("未能保存布局，已停止更新，请检查磁盘空间。"); }
                    pending.Launch(file);
                    file=null;
                    Quit();
                }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested) return;
                    state.Text="更新未完成";
                    notes.Text=ex is InvalidDataException ? ex.Message : "请检查网络、磁盘空间或文件权限。也可以从「版本历史」手动下载安装包。";
                    pending=initial;
                    action.Content=View.Text(initial==null ? "检查更新" : "下载并更新",13,"#FFFFFF",true);
                }
                finally
                {
                    if (file!=null) DeskUpdate.Discard(file);
                    if (!token.IsCancellationRequested)
                    {
                        action.IsEnabled=true; bar.Visibility=Visibility.Collapsed;
                        close.Content=View.Text("关闭",13);
                    }
                }
            };
            return root;
        }
    }
}

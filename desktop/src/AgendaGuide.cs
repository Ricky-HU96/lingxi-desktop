using System;
using System.Windows;
using System.Windows.Controls;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        internal static bool AgendaGuide(Window owner,bool connect=false)
        {
            var dialog=ServiceWindow(owner,"月历 · 日程接入教程",590,595);
            dialog.Content=AgendaGuideContent(dialog,connect);
            return dialog.ShowDialog()==true;
        }

        internal static FrameworkElement AgendaGuideContent(Window dialog,bool connect)
        {
            var root=new DockPanel { Margin=new Thickness(25,20,25,16) };
            var foot=new DockPanel { Margin=new Thickness(0,14,0,0) };
            var finish=View.Button(connect ? "继续授权" : "完成",null,delegate {
                if (connect) dialog.DialogResult=true;
                else dialog.Close();
            },true);
            View.Docked(foot,finish,Dock.Right);
            var state=Hint("");
            Action detect=delegate {
                bool native=AgendaData.Installed(), standard=AgendaData.Installed(true);
                state.Text=native ? "已检测到农历定制版配置" : standard ? "已检测到公开版配置" : "尚未检测到插件配置";
                state.Foreground=View.Brush(native || standard ? "#08705D" : View.Muted);
                finish.IsEnabled=!connect || native || standard;
            };
            View.Docked(foot,View.Button("重新检测","\uE72C",detect,false,true),Dock.Right);
            foot.Children.Add(state);
            View.Docked(root,foot,Dock.Bottom);
            var stack=new StackPanel();
            root.Children.Add(new ScrollViewer { Content=stack, VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            stack.Children.Add(View.Text("在月历里查看日程",21,View.Ink,true));
            stack.Children.Add(Hint("月历自带农历。想把 Windows 11 右下角日历和桌面月历接到同一份日程时，才需要 Windhawk 这款系统定制工具。"));
            Action<string,string> step=delegate(string title,string body) {
                var heading=View.Text(title,15,View.Ink,true);
                heading.Margin=new Thickness(0,11,0,0);
                stack.Children.Add(heading);
                stack.Children.Add(Hint(body));
            };
            step("01   安装工具和日历插件","从官网下载并安装 Windhawk 标准版。在「探索」搜索 Agenda in Calendar View，安装并启用。已使用 Native Lunar 农历定制版可跳过这一步。");
            var links=new WrapPanel();
            links.Children.Add(DeploymentLink("Windhawk 官网","\uE8A7","https://windhawk.net/",true));
            links.Children.Add(DeploymentLink("查看日历插件","\uE8A7","https://windhawk.net/mods/agenda-in-calendar-view"));
            stack.Children.Add(links);
            step("02   添加日历来源","在插件设置中填入 HTTPS 日历订阅地址或本机 .ics 文件路径，保存。点右下角的系统时间，确认日历中已有日程，再回到这里点「重新检测」。");
            step("03   给一张月历授权",connect ? "点「继续授权」并确认。两版同时存在时优先使用农历定制版。" :
                "打开月历右上角「…」，勾选「跟随 Windhawk 日程」并确认。每张月历单独授权，再点一次可关闭。两版共存时优先使用农历定制版。");
            stack.Children.Add(new Border { Background=View.Brush("#EFF5FC"),CornerRadius=new CornerRadius(8),
                Padding=new Thickness(12,2,12,2),Margin=new Thickness(0,6,0,0),
                Child=Hint("检测只检查插件配置是否存在。授权后，月历会直接读取文件或请求订阅，日程可能在桌面可见。布局不保存订阅地址或日程内容。") });
            detect();
            return root;
        }
    }
}

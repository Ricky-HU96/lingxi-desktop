using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace LingxiDesk
{
    internal sealed partial class Home
    {
        void Preferences(int page)
        {
            var window=DeskController.ServiceWindow(this,"灵犀桌面管家 · 设置",810,590);
            window.MinWidth=Math.Min(610,window.Width);
            window.Content=SettingsContent(window,page);
            window.ShowDialog();
        }

        internal ContextMenu OpacityChoices(bool widgets)
        {
            var menu=new ContextMenu();
            foreach (int value in new [] { 0,10,20,30,40,55,75,91,100 })
            {
                int v=value;
                View.Menu(menu,v+"%",delegate { c.Change(delegate {
                    c.Model.SplitAppearance();
                    if (widgets) c.Model.WidgetOpacity=v; else c.Model.Opacity=v;
                }); },v==c.Model.Alpha(widgets));
            }
            return menu;
        }

        internal ContextMenu InkChoices(bool widgets)
        {
            var menu=new ContextMenu();
            string setting=widgets ? c.Model.WidgetLowInk : c.Model.LowInk;
            foreach (string label in new [] { "自动适应壁纸","浅色文字","深色文字" })
            {
                string mode=label=="浅色文字" ? "light" : label=="深色文字" ? "dark" : null;
                View.Menu(menu,label,delegate { c.Change(delegate {
                    if (widgets) c.Model.WidgetLowInk=mode; else c.Model.LowInk=mode;
                }); },mode==setting);
            }
            return menu;
        }

        ContextMenu SizeChoices()
        {
            var menu=new ContextMenu();
            foreach (int value in new [] { 28,36,44,52 })
            {
                int v=value;
                View.Menu(menu,v+" 像素",delegate { c.Change(delegate { c.Model.Size=v; }); },v==c.Model.Size);
            }
            return menu;
        }

        internal void ToggleAlignment()
        {
            c.Change(delegate { c.Model.AlignPanels=!c.Model.AlignPanels; });
        }

        static void Setting(StackPanel page,string title,string hint,Button control=null)
        {
            double gap=control==null ? 7 : 12;
            var row=new DockPanel { Margin=new Thickness(0,gap,0,gap) };
            if (control!=null)
            {
                control.VerticalAlignment=VerticalAlignment.Center;
                control.MinWidth=106;
                control.Margin=new Thickness(12,0,0,0);
                View.Docked(row,control,Dock.Right);
            }
            var labels=new StackPanel();
            labels.Children.Add(View.Text(title,14,View.Ink,true));
            var summary=View.Text(hint,12,View.Muted);
            summary.TextWrapping=TextWrapping.Wrap;
            summary.Margin=new Thickness(0,4,0,0);
            labels.Children.Add(summary);
            row.Children.Add(labels);
            page.Children.Add(new Border { Background=Fluent.Card,BorderBrush=Fluent.Edge,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),Padding=new Thickness(14,0,14,0),Margin=new Thickness(0,3,0,0),Child=row });
        }

        static Button Choice(string label,Func<ContextMenu> build,Action refresh)
        {
            var button=View.Button(label+"   ▾",null,delegate { });
            button.Click+=delegate {
                var menu=build();
                menu.AddHandler(MenuItem.ClickEvent,new RoutedEventHandler(delegate { button.Dispatcher.BeginInvoke(refresh,System.Windows.Threading.DispatcherPriority.Background); }),true);
                View.Popup(button,menu);
            };
            return button;
        }

        internal FrameworkElement SettingsContent(Window window,int initial)
        {
            string[] names={ "桌面分区","桌面组件","摆放布局","极速搜索","性能与资源","界面与动效","开机启动","文件操作","便签与日程" };
            string[] icons={ "\uE8B7","\uECAA","\uE8A9","\uE721","\uE9D9","\uE790","\uE7E8","\uE8B7","\uE787" };
            string[] subtitles={ "统一设置分区。单独调整请打开分区的「…」→「外观」。",
                "统一设置组件。单独调整请打开组件的「…」→「外观」。",
                "分区和组件共用。位置已锁定的项目不会参与重新排列。",
                "所有快搜组件共用此设置，灵犀搜索不受影响。","按设备内存和搜索频率分配缓存。","仅调整管理窗口，桌面卡片使用各自的主题。","仅对当前用户生效，登录系统后按所选方式启动。","拖到分区空白处整理图标，拖到文件夹中央操作文件。","识别、提醒和附件设置对所有清单和便签生效。" };
            var root=new DockPanel { Background=Fluent.Paper };
            WidgetPalette.Shell(root);
            GlassScroll.Apply(root,RuntimeOptions.Dark,false,false);
            var rail=new StackPanel { Width=156, Background=Fluent.Paper };
            var heading=View.Text("设置",21,View.Ink,true);
            heading.Margin=new Thickness(24,22,0,18);
            rail.Children.Add(heading);
            View.Docked(root,rail);
            var body=new DockPanel { Margin=new Thickness(26,22,22,14) };
            root.Children.Add(body);
            var bottom=new DockPanel { Margin=new Thickness(0,12,0,0) };
            View.Docked(bottom,View.Button("完成",null,delegate { window.Close(); },true),Dock.Right);
            var tip=View.Text("",12,View.Muted);
            bottom.Children.Add(tip);
            View.Docked(body,bottom,Dock.Bottom);
            var page=new StackPanel { Margin=new Thickness(0,0,5,0) };
            var scroll=new ScrollViewer { Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            body.Children.Add(scroll);
            int current=initial;
            var tabs=new Button[names.Length];
            Action refresh=delegate {
                for (int i=0;i<tabs.Length;i++)
                    tabs[i].Background=i==current ? Fluent.Active : System.Windows.Media.Brushes.Transparent;
                tip.Text=current>=3 ? "选择后立即生效，重启后保留。" : "更改即时生效，可在整理面板撤销。";
                page.Children.Clear();
                page.Children.Add(View.Text(names[current],20,View.Ink,true));
                var intro=View.Text(subtitles[current],13,View.Muted);
                intro.TextWrapping=TextWrapping.Wrap;
                intro.Margin=new Thickness(0,6,0,10);
                page.Children.Add(intro);
                SettingsRows(page,current,window);
            };
            for (int i=0;i<names.Length;i++)
            {
                int index=i;
                tabs[i]=View.Button(names[i],icons[i],delegate { current=index; refresh(); scroll.ScrollToTop(); if (scroll.IsVisible) Fluent.Enter(scroll); },false,true);
                tabs[i].Margin=new Thickness(12,0,12,6);
                tabs[i].Height=40;
                rail.Children.Add(tabs[i]);
            }
            refresh();
            return root;
        }

        void SettingsRows(StackPanel page,int index,Window window)
        {
            Action refresh=delegate {
                while (page.Children.Count>2) page.Children.RemoveAt(page.Children.Count-1);
                SettingsRows(page,index,window);
            };
            Func<bool,Action,Button> toggle=(on,apply)=>Fluent.Switch(on,delegate {
                apply(); refresh();
            });
            var m=c.Model;
            if (index<2)
            {
                bool widgets=index==1;
                string ink=widgets ? m.WidgetLowInk : m.LowInk;
                var theme=Appearance.All.FirstOrDefault(a=>a.Id==m.StyleId(widgets)) ?? Appearance.All[0];
                Setting(page,"主题","更换会覆盖这类项目单独设置的主题。",
                    Choice(theme.Name,delegate { var menu=new ContextMenu(); c.FillThemes(menu,null,widgets); return menu; },refresh));
                Setting(page,"背景不透明度","晶透随数值增加磨砂。0% 仅保留轮廓和内容。",Choice(m.Alpha(widgets)+"%",()=>OpacityChoices(widgets),refresh));
                Setting(page,"低不透明度文字","背景不透明度为 55% 或更低时生效。",
                    Choice(ink=="light" ? "浅色文字" : ink=="dark" ? "深色文字" : "自动适应壁纸",()=>InkChoices(widgets),refresh));
                if (!widgets)
                {
                    Setting(page,"图标大小","调整分区中图标的显示尺寸。",Choice(m.Size+" 像素",SizeChoices,refresh));
                    Setting(page,"自动分类新图标","按分类规则和文件类型整理新增图标。",
                        toggle(m.Auto,delegate { c.Change(delegate { m.Auto=!m.Auto; }); }));
                }
                else
                {
                    Setting(page,"月历日程","农历可直接使用。接入日程需配置 Windhawk。",
                        View.Button("接入教程",null,delegate { DeskController.AgendaGuide(window); }));
                    Setting(page,"组件专属选项","点组件右上角「…」切换天气城市、调整便签字号或设置时钟。");
                }
            }
            else if (index==3)
            {
                Action<SearchMode,string,string> engine=delegate(SearchMode mode,string label,string hint) {
                    bool selected=c.Engine==mode;
                    var button=View.Button(selected ? "使用中" : "选用",selected ? "\uE73E" : null,delegate {
                        if (c.SetEngine(mode)) refresh();
                        else View.Notice("无法保存搜索设置，请检查本机用户目录的写入权限。");
                    },selected);
                    System.Windows.Automation.AutomationProperties.SetName(button,label);
                    Setting(page,label,hint,button);
                };
                engine(SearchMode.Auto,"自动识别","优先查询正在运行的 Everything，响应慢时快速切换到内置引擎。");
                engine(SearchMode.PreferEverything,"优先使用 Everything","为复杂查询等待更久。客户端不可用时自动用内置引擎。");
                engine(SearchMode.BuiltIn,"仅使用内置引擎","只查本机索引，关键词不会发送给 Everything。");
                Setting(page,"尝试启动 Everything","仅在优先模式下尝试启动默认安装目录中的客户端。",toggle(RuntimeOptions.StartEverything,delegate {
                    RuntimeOptions.StartEverything=!RuntimeOptions.StartEverything;
                    RuntimeOptions.Save(); c.StartEverythingIfRequested();
                }));
                var state=View.Text("",12,View.Muted);
                state.TextWrapping=TextWrapping.Wrap;
                var rebuild=View.Button("重建索引",null,delegate { c.RebuildSearch(); });
                Setting(page,"内置索引","文件名和路径保存在本机，按需加载并增量更新。结果不全时可重建。",rebuild);
                state.Margin=new Thickness(10,9,10,9);
                page.Children.Add(new Border { Background=Fluent.Active,CornerRadius=new CornerRadius(7),
                    Margin=new Thickness(0,10,0,0),Child=state });
                Action show=delegate {
                    state.Text=c.IndexSummary;
                    rebuild.IsEnabled=!c.IndexBusy;
                };
                rebuild.Click+=delegate { show(); };
                var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromSeconds(1) };
                timer.Tick+=delegate { show(); };
                state.Loaded+=delegate { show(); timer.Start(); };
                state.Unloaded+=delegate { timer.Stop(); };
                show();
            }
            else if (index==4)
            {
                string[] labels={"节能","均衡","性能"};
                string[] tips={"文件名缓存上限 2 MB，降低后台检查频率和磨砂采样分辨率。",
                    "文件名缓存上限 12 MB，适合日常使用。","文件名缓存上限 48 MB，适合频繁搜索，使用更精细的磨砂采样。"};
                for (int i=0;i<3;i++)
                {
                    int choice=i;
                    bool on=i==RuntimeOptions.Mode;
                    Setting(page,labels[i],tips[i],View.Button(on ? "使用中" : "选用",null,delegate {
                        RuntimeOptions.Mode=choice;
                        RuntimeOptions.Save();
                        c.ApplyProfile();
                        if (window!=null) Fluent.Paint(window);
                        Fluent.Paint(this);
                        refresh();
                    },on));
                }
                Setting(page,"当前索引",c.IndexSummary+"。缓存上限仅指常用文件名数据，不包括目录、界面等内存。");
            }
            else if (index>=7) ExtraSettings(page,index,window,refresh);
            else if (index==6)
            {
                int mode=c.TestFolder==null ? SignIn.Current() : 0;
                string[] descriptions={"登录后不自动运行。","恢复上次保存的分区、图标位置和组件，临时隐藏原桌面图标。退出时还原。","保留系统图标，仅显示已添加的组件。","登录后打开面板，由你手动启用分区。"};
                for(int i=0;i<SignIn.Modes.Length;i++)
                {
                    int next=i;
                    var button=View.Button(mode==i ? "已选择" : "选择",null,delegate {
                        if (c.TestFolder!=null) return;
                        try { SignIn.Set(next); refresh(); }
                        catch(Exception ex) { View.Notice("无法更改开机启动。"+ex.Message); }
                    },mode==i);
                    Setting(page,SignIn.Labels[i],descriptions[i],button);
                }
                Setting(page,"登录后没有启动？","请在系统设置的「应用 → 启动」中确认允许灵犀桌面管家启动。");
            }
            else if (index==5)
            {
                string[] modes={"跟随系统","浅色","深色"};
                Setting(page,"窗口外观","更改导航、设置和对话框的配色。",Choice(modes[RuntimeOptions.Follow ? 0 : RuntimeOptions.Dark ? 2 : 1],delegate {
                    var menu=new ContextMenu();
                    for (int i=0;i<3;i++)
                    {
                        int option=i;
                        View.Menu(menu,modes[i],delegate {
                            RuntimeOptions.Follow=option==0;
                            RuntimeOptions.Dark=option==0 ? RuntimeOptions.SystemDark() : option==2;
                            RuntimeOptions.Save();
                            Repaint();
                            if (window!=null) { Fluent.Paint(window); window.Content=SettingsContent(window,index); }
                        },RuntimeOptions.Follow ? i==0 : i==(RuntimeOptions.Dark ? 2 : 1));
                    }
                    return menu;
                },refresh));
                Setting(page,"减少动画","关闭页面切换、悬停、抽屉和收放过渡。始终尊重系统关闭动画的设置。",
                    toggle(RuntimeOptions.Reduce,delegate { RuntimeOptions.Reduce=!RuntimeOptions.Reduce; RuntimeOptions.Save(); }));
            }
            else if (index==2)
            {
                Setting(page,"对齐辅助线","移动与缩放时对齐边缘、中心、尺寸和间距。按住 Alt 暂停。",toggle(m.AlignPanels,ToggleAlignment));
                Setting(page,"布局模板","保存当前桌面、恢复布局或套用预设。",
                    View.Button("管理模板",null,delegate { c.PresetMenu(page); refresh(); }));
                Setting(page,"重新排列",c.WidgetsOnly ? "将未锁定的组件放回主屏幕。" : "将未锁定的分区与组件放回主屏幕。",
                    View.Button("重新排列",null,delegate { c.Arrange(); Status("已将未锁定的项目排回主屏幕。"); if (window!=this) window.Close(); }));
                Setting(page,"抽屉与叠放","拖动独立分区覆盖另一分区即可组成抽屉。把一个组件拖到另一个上面，最多可叠放 9 个。");
            }
        }

        void Help()
        {
            var window=DeskController.ServiceWindow(this,"灵犀桌面管家 · 使用帮助",610,602);
            window.Content=HelpContent(window);
            window.ShowDialog();
        }

        internal static FrameworkElement HelpContent(Window window)
        {
            var root=new DockPanel { Background=Fluent.Paper,Margin=new Thickness(26,20,22,14) };
            var foot=new DockPanel { Margin=new Thickness(0,10,0,0) };
            View.Docked(foot,View.Button("知道了",null,delegate { window.Close(); },true),Dock.Right);
            foot.Children.Add(View.Button("月历日程接入教程",null,delegate { DeskController.AgendaGuide(window); },false,true));
            View.Docked(root,foot,Dock.Bottom);
            var page=new StackPanel { Margin=new Thickness(0,0,6,0) };
            root.Children.Add(new ScrollViewer { Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            page.Children.Add(View.Text("使用帮助",21,View.Ink,true));
            Setting(page,"整理图标","在「桌面分区」点「一键分类」或「新建分区」，检查预览后点「启用桌面整理」。移出分区的图标会回到「未分类」，空时自动隐藏。");
            Setting(page,"登录后恢复桌面","打开「设置 → 开机启动」，选择「恢复我的桌面」。只用组件也可以单独启动。");
            Setting(page,"便签本","点＋添加多条，点左上角查看和搜索。点标题设置格式与分类，点正文上方的「…」收藏或置顶。");
            Setting(page,"待办和月历","输入「明天 9:00 开会」后回车，或点日历图标设置时间、提醒、重复和子任务。拖到月历可改期，点年月切换视图。程序运行时发送提醒，托盘右键可回看。");
            Setting(page,"灵犀聊天","按回车发送，按 Alt + 回车换行。中文输入法选字时不会发送。");
            Setting(page,"只想用组件","到「组件中心」点卡片添加，再选「仅显示组件」保留系统图标。只有「灵犀服务」一组必须连接灵犀。");
            Setting(page,"操作桌面卡片","单击普通卡片标题收放，拖动标题移动。叠放后在标题栏滚动可切换，点序号可选卡，在正文滚动可浏览内容。");
            Setting(page,"全盘快搜","在「设置 → 极速搜索」选择引擎。输入文件名或 *.pdf 查本机，右键定位。「灵犀搜索」连接后按回车查资料。点箭头收放，折叠后仍能输入。拖放大镜可移动。");
            Setting(page,"组成抽屉","将独立分区拖到另一分区上，覆盖较小一方至少一半，松手后插到它下方。按住 Alt 可只移动。「… → 抽屉模式」可移出。");
            Setting(page,"批量移动与右键","按住 Ctrl 多选、Shift 连选，Ctrl+A 全选本区，Esc 取消。拖动已选图标可一起移动，Shift 加右键打开系统菜单。");
            Setting(page,"撤销与还原","整理面板按 Ctrl+Z 撤销。点「还原系统桌面」或退出可恢复系统图标，保留布局和组件内容。");
            Setting(page,"文件放在哪里","拖到另一个分区的空白处只改分组。拖到文件夹中央时同盘移动、跨盘复制，按住 Ctrl 复制。拖到资源管理器时以目标窗口提示为准。布局撤销不恢复磁盘文件。");
            Setting(page,"便签、待办与日历","点便签标题编辑格式、附件和历史。待办输入框左侧可辅助识别或推荐空闲时间。拖到另一条待办上建立子任务。点日历年月打开时间轴。");
            Setting(page,"获取新版","在主面板左下角或托盘菜单打开「关于软件」，点「检查更新」。");
            return root;
        }
    }
}

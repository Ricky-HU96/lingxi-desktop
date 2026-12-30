using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LingxiDesk
{
    internal sealed partial class Home
    {
        static readonly string[] pages={"概览","桌面分区","组件中心","主题外观","布局管理","设置","使用帮助","关于软件"};
        static readonly string[] icons={"\uE80F","\uE8B7","\uECAA","\uE790","\uE8A9","\uE713","\uE897","\uE946"};
        readonly Button[] links=new Button[pages.Length];
        readonly Border[] markers=new Border[pages.Length];
        readonly Border workspace=new Border();
        int section;
        bool forWidgets;

        void BuildShell(DockPanel root)
        {
            var shell=new DockPanel();
            Content=shell;
            var rail=new DockPanel { Width=184,Margin=new Thickness(9,12,9,10) };
            View.Docked(shell,rail);
            var brand=View.Row();
            brand.Margin=new Thickness(9,6,0,24);
            brand.Children.Add(new Image { Width=32,Height=32,Source=View.AppIcon });
            var name=View.Text("灵犀桌面管家",16,View.Ink,true);
            name.Margin=new Thickness(12,0,0,0);
            brand.Children.Add(name);
            View.Docked(rail,brand,Dock.Top);
            var tools=new StackPanel();
            var main=new StackPanel();
            View.Docked(rail,tools,Dock.Bottom);
            rail.Children.Add(main);
            for (int i=0;i<links.Length;i++)
            {
                int choice=i;
                var link=links[i]=View.Button(pages[i],icons[i],delegate {
                    if (choice==5) Preferences(WidgetsPage ? 1 : section==4 ? 2 : 0);
                    else if (choice==6) Help();
                    else if (choice==7) c.About();
                    else Navigate(choice);
                },false,true);
                link.ToolTip=pages[i];
                link.HorizontalContentAlignment=HorizontalAlignment.Left;
                link.Margin=new Thickness(0);
                link.Padding=new Thickness(17,0,0,0);
                link.Height=41;
                ((TextBlock)((Panel)link.Content).Children[1]).Margin=new Thickness(14,0,0,0);
                var item=new Grid { Margin=new Thickness(0,0,0,4) };
                item.Children.Add(link);
                markers[i]=new Border { Width=3,Height=18,CornerRadius=new CornerRadius(2),IsHitTestVisible=false,
                    HorizontalAlignment=HorizontalAlignment.Left };
                item.Children.Add(markers[i]);
                (i<5 ? main : tools).Children.Add(item);
            }
            shell.SizeChanged+=delegate {
                bool narrow=shell.ActualWidth<915;
                rail.Width=narrow ? 50 : 173;
                name.Visibility=narrow ? Visibility.Collapsed : Visibility.Visible;
                foreach (var b in links) ((Panel)b.Content).Children[1].Visibility=name.Visibility;
            };
            workspace.Child=root;
            workspace.CornerRadius=new CornerRadius(8,0,0,0);
            workspace.BorderThickness=new Thickness(1,1,0,0);
            workspace.Margin=new Thickness(0,8,0,0);
            shell.Children.Add(workspace);
            Activated+=delegate {
                if (RuntimeOptions.Follow && RuntimeOptions.Dark!=RuntimeOptions.SystemDark())
                {
                    RuntimeOptions.Dark=RuntimeOptions.SystemDark();
                    Repaint();
                }
            };
            RepaintShell();
        }

        void RepaintShell()
        {
            WidgetPalette.Shell((FrameworkElement)Content);
            GlassScroll.Apply(workspace,RuntimeOptions.Dark,false,false);
            workspace.Background=View.Brush(RuntimeOptions.Dark ? "#282828" : "#F8F9FB");
            workspace.BorderBrush=Fluent.Edge;
        }

        void Repaint()
        {
            Fluent.Paint(this);
            if (Content!=null) RepaintShell();
            Refresh();
        }

        void Highlight()
        {
            for (int i=0;i<links.Length;i++)
            {
                links[i].Background=i==section ? Fluent.Active : Brushes.Transparent;
                markers[i].Background=i!=section ? Brushes.Transparent : RuntimeOptions.Dark ? View.Brush("#8FD1FF") : Fluent.Accent;
            }
        }

        internal void Navigate(int page)
        {
            c.ClearPicks();
            section=page;
            WidgetsPage=page==2;
            Refresh();
            scroll.ScrollToTop();
            if (IsVisible) Fluent.Enter(scroll);
        }

        void SpecialPage(List<Zone> zones,List<Zone> widgets)
        {
            if (section==3) { Themes(); return; }
            commands.Children.Add(View.Button("管理模板","\uE8B9",delegate { c.PresetMenu(this); }));
            if (section==4)
            {
                commands.Children.Clear();
                var options=new StackPanel { Margin=new Thickness(6,0,6,0) };
                options.Children.Add(View.Text("位置与排列",17,View.Ink,true));
                options.Children.Add(View.Text("锁定的项目会保留原位。",13,View.Muted));
                SettingsRows(options,2,this);
                body.Children.Add(options);
                Status("按住 Alt 移动或缩放时，暂时关闭吸附。");
            }
            else
            {
                if (!c.Active)
                {
                    var only=View.Button("仅显示组件","\uECAA",c.ShowWidgetsOnly);
                    only.IsEnabled=widgets.Count>0;
                    commands.Children.Add(only);
                }
                var cards=new UniformGrid { Columns=3 };
                cards.Children.Add(Stat("桌面图标",c.Items.Count,1,"\uE8A5"));
                cards.Children.Add(Stat("可见分区",zones.Count,1,icons[1]));
                cards.Children.Add(Stat("已添加组件",widgets.Count,2,icons[2]));
                body.Children.Add(cards);
                Status("先预览，再启用整理。图标的原文件位置保持不变。");
            }
            var line=new DockPanel { Margin=new Thickness(7,15,0,8) };
            View.Docked(line,View.Button(section==0 ? "调整布局" : "更换主题","\uE72A",delegate { Navigate(section==0 ? 4 : 3); },false,true),Dock.Right);
            line.Children.Add(View.Text("桌面预览",17,View.Ink,true));
            body.Children.Add(line);
            body.Children.Add(Preview((c.WidgetsOnly ? widgets : zones.Concat(widgets)).Select(z=>z.Copy()).ToList()));
        }

        Button Stat(string label,int value,int page,string icon)
        {
            var button=View.Button(label,null,delegate { Navigate(page); });
            button.Padding=new Thickness(14,11,14,11);
            button.Background=Fluent.Card;
            button.BorderBrush=Fluent.Edge;
            button.Margin=new Thickness(5,0,5,0);
            var row=new DockPanel();
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            View.Docked(row,View.Symbol("\uE76C",12),Dock.Right);
            View.Docked(row,View.Symbol(icon,21,View.Blue)).Margin=new Thickness(0,0,14,0);
            var pair=new StackPanel();
            pair.Children.Add(View.Text(label,13,View.Muted));
            pair.Children.Add(View.Text(value.ToString(),25,View.Ink,true));
            row.Children.Add(pair);
            button.Content=row;
            return button;
        }

        static Brush Sky()
        {
            var sky=new LinearGradientBrush { StartPoint=new Point(0,.1),EndPoint=new Point(.95,1) };
            sky.GradientStops.Add(new GradientStop(Color.FromRgb(113,169,220),0));
            sky.GradientStops.Add(new GradientStop(Color.FromRgb(190,211,239),.42));
            sky.GradientStops.Add(new GradientStop(Color.FromRgb(159,153,221),.7));
            sky.GradientStops.Add(new GradientStop(Color.FromRgb(90,112,174),1));
            return sky;
        }

        FrameworkElement Preview(List<Zone> panels)
        {
            PlacementGrid.Assign(panels,false);
            var bounds=PlacementGrid.Area(System.Windows.Forms.Screen.PrimaryScreen);
            foreach (var z in panels) bounds.Union(PlacementGrid.Resolve(z));
            var map=new Canvas { Width=bounds.Width,Height=bounds.Height,ClipToBounds=true };
            foreach (var z in panels.Where(z=>!z.StackHidden))
            {
                var rect=PlacementGrid.Resolve(z);
                var theme=Appearance.For(c.Model,z);
                int alpha=c.Model.Alpha(z);
                var card=new Border { Width=rect.Width,Height=rect.Height,CornerRadius=new CornerRadius(15),
                    BorderThickness=new Thickness(2),BorderBrush=View.Brush("#AFFFFFFF"),
                    Background=theme.Surface(z.Tint,alpha/100.0),Padding=new Thickness(15,6,15,6),ClipToBounds=true };
                var stack=new StackPanel();
                WidgetPalette.Install(card,theme);
                WidgetPalette.Contrast(card,theme,alpha/100.0,170,c.Model.Ink(z));
                stack.Children.Add(View.Text(z.Title,24,View.Ink,true));
                if (!z.Fold && z.IsWidget) stack.Children.Add(View.Symbol(WidgetCatalog.Get(z.Kind).Icon,45,View.Blue));
                else if (!z.Fold)
                {
                    var list=new WrapPanel { Margin=new Thickness(0,9,0,0) };
                    foreach (var item in c.In(z).Take(24))
                        list.Children.Add(new Image { Source=item.Icon,Width=c.Model.Size,Height=c.Model.Size,Margin=new Thickness(10) });
                    stack.Children.Add(list);
                }
                card.Child=stack;
                Canvas.SetLeft(card,rect.Left-bounds.Left);
                Canvas.SetTop(card,rect.Top-bounds.Top);
                map.Children.Add(card);
            }
            return new Border { Background=Sky(),CornerRadius=new CornerRadius(9),Margin=new Thickness(6,0,6,0),
                Child=new Viewbox { Child=map,Stretch=Stretch.Uniform,MaxHeight=334 } };
        }

        void Themes()
        {
            bool widget=forWidgets;
            commands.Children.Add(View.Button("分区主题",icons[1],delegate { forWidgets=false; Navigate(3); },!widget));
            commands.Children.Add(View.Button("组件主题",icons[2],delegate { forWidgets=true; Navigate(3); },widget));
            undo=View.Button("撤销","\uE7A7",c.Undo);
            UpdateUndo();
            commands.Children.Add(undo);
            var gallery=new UniformGrid { Columns=3 };
            string[] captions={"天光与薄雾","潮汐与微光","透亮磨砂","天然亚麻","深色岩纹","水墨远山"};
            int i=0;
            foreach (var theme in Appearance.All)
            {
                var current=theme;
                bool selected=c.Model.StyleId(widget)==theme.Id;
                var button=View.Button(theme.Name,null,delegate {
                    c.Change(delegate { c.Model.ApplyTheme(current.Id,widget); });
                    if (IsVisible) Fluent.Enter(body,250,0);
                });
                button.VerticalContentAlignment=VerticalAlignment.Stretch;
                button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                button.Margin=new Thickness(5);
                button.Padding=new Thickness(4);
                button.Background=Fluent.Card;
                button.BorderThickness=new Thickness(2);
                button.BorderBrush=selected ? Fluent.Accent : Fluent.Edge;
                var sample=new StackPanel();
                var frame=new Border { Background=theme.Surface(0,1),CornerRadius=new CornerRadius(5),Height=102 };
                var picture=new Grid();
                frame.Child=picture;
                WidgetPalette.Install(frame,theme);
                if (theme.Glass)
                {
                    frame.Background=Sky();
                    frame.BorderThickness=new Thickness(1);
                    picture.Children.Add(new Border { Background=theme.Surface(0,.8),CornerRadius=new CornerRadius(4) });
                    GlassSurface.Decorate(frame,picture,0,.8,5,false);
                }
                var demo=new StackPanel { Margin=new Thickness(15,12,10,5) };
                var head=View.Row();
                head.Children.Add(View.Symbol(widget ? "\uE823" : "\uE8B7",14,View.Blue));
                head.Children.Add(View.Text(widget ? "   时钟" : "   常用软件",13,View.Ink,true));
                demo.Children.Add(head);
                if (widget) demo.Children.Add(View.Text("10:08",28,View.Ink,true));
                else
                {
                    var mini=View.Row();
                    mini.Margin=new Thickness(0,15,0,0);
                    foreach (var glyph in new [] { "\uE774","\uE715","\uE8B9","\uE91B" })
                    {
                        var icon=View.Symbol(glyph,17,"#FFFFFF");
                        icon.HorizontalAlignment=HorizontalAlignment.Center;
                        mini.Children.Add(new Border { Background=View.Brush(View.Colors[mini.Children.Count]),Width=29,Height=29,
                            CornerRadius=new CornerRadius(7),Margin=new Thickness(0,0,11,0),Child=icon });
                    }
                    demo.Children.Add(mini);
                }
                picture.Children.Add(demo);
                sample.Children.Add(frame);
                var info=new DockPanel { Margin=new Thickness(8,9,8,7) };
                if (selected) View.Docked(info,View.Symbol("\uE73E",16,View.Blue),Dock.Right);
                View.Docked(info,View.Text(theme.Name,14,View.Ink,true)).Margin=new Thickness(0,0,10,0);
                info.Children.Add(View.Text(captions[i++],12,View.Muted));
                sample.Children.Add(info);
                button.Content=sample;
                gallery.Children.Add(button);
            }
            body.Children.Add(gallery);
            var settings=new StackPanel { Margin=new Thickness(5,9,5,0) };
            body.Children.Add(settings);
            var row=new DockPanel { Margin=new Thickness(15,12,15,12) };
            var value=View.Text("",13,View.Muted);
            var slider=new Slider { Template=Fluent.SliderSkin,Foreground=Fluent.Accent,IsMoveToPointEnabled=true,Minimum=0,Maximum=100,TickFrequency=1,IsSnapToTickEnabled=true,
                Value=c.Model.Alpha(widget),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(22,0,16,0) };
            value.Text=slider.Value+"%";
            value.Width=45;
            View.Docked(row,View.Text("背景不透明度",14,View.Ink,true));
            View.Docked(row,value,Dock.Right);
            row.Children.Add(slider);
            settings.Children.Add(new Border { Child=row,CornerRadius=new CornerRadius(6),Background=Fluent.Card });
            slider.ValueChanged+=delegate { value.Text=slider.Value+"%"; };
            Action apply=delegate {
                int v=(int)slider.Value;
                if (c.Model.Alpha(widget)==v || !slider.IsLoaded) return;
                c.Change(delegate { c.Model.SplitAppearance(); if (widget) c.Model.WidgetOpacity=v; else c.Model.Opacity=v; });
            };
            slider.AddHandler(UIElement.MouseUpEvent,new System.Windows.Input.MouseButtonEventHandler(delegate { apply(); }),true);
            slider.AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler(delegate { apply(); }),true);
            slider.KeyUp+=delegate { apply(); };
            slider.LostKeyboardFocus+=delegate { apply(); };
            string ink=widget ? c.Model.WidgetLowInk : c.Model.LowInk;
            Setting(settings,"低不透明度文字","不透明度不超过 55% 时生效。晶透的磨砂强度随不透明度增加。",
                Choice(ink=="light" ? "浅色文字" : ink=="dark" ? "深色文字" : "自动适应壁纸",()=>InkChoices(widget),delegate { }));
            Status("选择主题将统一替换所有"+(widget ? "组件" : "分区")+"的主题。单项不透明度和文字设置保留。");
        }
    }
}

using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace LingxiDesk
{
    internal sealed class ParcelCard : Border
    {
        readonly Zone zone;
        readonly DeskController desk;
        readonly bool preview;
        readonly Action<string> toTodo;
        bool archived;

        internal static FrameworkElement Build(DeskController c,Zone z,bool preview,Action<string> toTodo)
        {
            return new ParcelCard(c,z,preview,toTodo);
        }

        ParcelCard(DeskController c,Zone z,bool sample,Action<string> share)
        {
            zone=z; desk=c; preview=sample; toTodo=share;
            Margin=new Thickness(12,0,12,12);
            ShowList(false);
        }

        static Button Small(string text,Action click,bool primary=false,bool plain=false)
        {
            var button=View.Button(text,null,click,primary,plain);
            button.Padding=new Thickness(7,4,7,4);
            button.Margin=new Thickness(0,0,3,0);
            button.MinHeight=28;
            return button;
        }

        void ShowList(bool history)
        {
            archived=history;
            var root=new DockPanel();
            var tools=View.Docked(root,new DockPanel { Margin=new Thickness(0,0,0,7) },Dock.Top);
            if (!preview) View.Docked(tools,Small("＋ 添加",delegate { Edit(null); },true),Dock.Right);
            int count=zone.Parcels.Count(x=>x.Archived);
            var current=Small("关注中 "+(zone.Parcels.Count-count),delegate { ShowList(false); },false,true);
            var past=Small("已归档 "+count,delegate { ShowList(true); },false,true);
            WidgetPalette.Choose(current,!history); WidgetPalette.Choose(past,history);
            View.Docked(tools,current); View.Docked(tools,past);
            tools.LastChildFill=false;
            var hint=View.Docked(root,View.Text("查件时复制单号，打开官网后粘贴查询",11,View.Muted),Dock.Bottom);
            hint.Margin=new Thickness(2,6,0,0);
            var list=new StackPanel();
            foreach (var item in zone.Parcels.Where(x=>x.Archived==history)) list.Children.Add(Row(item,hint));
            if (list.Children.Count==0)
            {
                var empty=View.Text(history ? "还没有归档记录" :
                    preview ? "启用组件后，在桌面添加运单" : "点击「＋ 添加」记录第一件快递",13,View.Muted);
                empty.HorizontalAlignment=HorizontalAlignment.Center;
                root.Children.Add(empty);
            }
            else
            {
                var scroll=new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,PanningMode=PanningMode.VerticalOnly };
                GlassScroll.Apply(scroll,Appearance.For(desk.Model,zone).Dark,false,false);
                root.Children.Add(scroll);
            }
            Child=root;
        }

        Border Row(ParcelItem item,TextBlock hint)
        {
            var row=new DockPanel();
            if (!preview)
            {
                var more=View.Docked(row,View.Tool("\uE712","运单选项",delegate {}),Dock.Right);
                more.Click+=delegate { View.Popup(more,Options(item,hint)); };
            }
            bool ready=ParcelItem.Sites.ContainsKey(item.Carrier);
            if (ready)
            {
                var lookup=View.Docked(row,Small("复制查件",delegate {
                    if (desk.TestFolder!=null) return;
                    hint.Text=item.Lookup(Clipboard.SetText,delegate(string url) {
                        Process.Start(new ProcessStartInfo(url) { UseShellExecute=true });
                    });
                }),Dock.Right);
                lookup.ToolTip="复制完整单号并打开"+item.Company+"官网，在网页上粘贴查询\n"+ParcelItem.Sites[item.Carrier];
            }
            else if (!preview) View.Docked(row,Small("选公司",delegate { Edit(item); }),Dock.Right);
            var labels=new StackPanel { Margin=new Thickness(1,0,5,0) };
            var name=View.Text(String.IsNullOrEmpty(item.Note) ? item.Company : item.Note,13,View.Ink,true);
            name.ToolTip=name.Text;
            labels.Children.Add(name);
            var detail=View.Text((String.IsNullOrEmpty(item.Note) ? "" : item.Company+" · ")+item.Tail,11,View.Muted);
            detail.ToolTip=detail.Text;
            labels.Children.Add(detail);
            row.Children.Add(labels);
            var tile=new Border { Child=row,Padding=new Thickness(8,7,3,7),Margin=new Thickness(0,0,2,5),
                CornerRadius=new CornerRadius(9) };
            WidgetPalette.Inset(tile);
            return tile;
        }

        internal ContextMenu Options(ParcelItem item,TextBlock hint)
        {
            var menu=new ContextMenu();
            View.Menu(menu,"编辑运单",delegate { Edit(item); });
            View.Menu(menu,"复制单号",delegate {
                if (desk.TestFolder!=null) return;
                try { Clipboard.SetText(item.Number); hint.Text="单号已复制"; }
                catch (Exception) { hint.Text="复制失败，请重试"; }
            });
            if (toTodo!=null) View.Menu(menu,"生成取件待办",delegate { toTodo(item.Reminder); });
            View.Menu(menu,item.Archived ? "恢复关注" : "归档运单",delegate {
                item.Archived=!item.Archived;
                desk.SaveLater(); ShowList(archived);
            });
            if (item.Archived) View.Menu(menu,"删除运单",delegate {
                if (desk.TestFolder!=null) return;
                if (MessageBox.Show("从本机清单删除「"+item.Company+" · "+item.Tail+"」？历史布局备份可能保留此记录。",
                    "删除运单",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                zone.Parcels.Remove(item);
                desk.SaveLater(); ShowList(true);
            });
            return menu;
        }

        static TextBox Field(Panel panel,string label,string value,int limit)
        {
            var row=new DockPanel { Margin=new Thickness(0,6,0,0) };
            View.Docked(row,View.Text(label,12,View.Muted)).Width=72;
            var box=new TextBox { Text=value,MaxLength=limit,Padding=new Thickness(6,4,6,4),
                FontFamily=View.Font,FontSize=13,AllowDrop=false,VerticalContentAlignment=VerticalAlignment.Center };
            AutomationProperties.SetName(box,label);
            WidgetPalette.Edit(box);
            row.Children.Add(box);
            panel.Children.Add(row);
            return box;
        }

        void Edit(ParcelItem item)
        {
            var form=new StackPanel();
            var line=new DockPanel();
            View.Docked(line,View.Text("快递公司",12,View.Muted)).Width=72;
            string chosen=item==null || !ParcelItem.Sites.ContainsKey(item.Carrier) ? "" : item.Carrier;
            var select=Small("",delegate {});
            Action redraw=delegate {
                select.Content=View.Text((chosen.Length==0 ? "暂不选择" : chosen)+"  ▾",13);
                AutomationProperties.SetName(select,"选择快递公司");
            };
            select.Click+=delegate {
                var menu=new ContextMenu();
                foreach (string option in new [] { "" }.Concat(ParcelItem.Sites.Keys))
                {
                    string company=option;
                    View.Menu(menu,company=="" ? "暂不选择" : company,
                        delegate { chosen=company; redraw(); },company==chosen);
                }
                View.Popup(select,menu);
            };
            redraw();
            line.Children.Add(select);
            form.Children.Add(line);
            var number=Field(form,"运单号",item==null ? "" : item.Number,128);
            var note=Field(form,"备注（选填）",item==null ? "" : item.Note,40);
            var message=View.Text("单号与备注以明文保存在本机布局中",11,View.Muted);
            message.Margin=new Thickness(0,6,0,7);
            message.TextWrapping=TextWrapping.Wrap;
            form.Children.Add(message);
            Action submit=delegate {
                string error=ParcelItem.Store(zone.Parcels,item,chosen,number.Text,note.Text);
                if (error!=null) { message.Text=error; return; }
                desk.SaveLater(); ShowList(item!=null && item.Archived);
            };
            var actions=View.Row();
            actions.HorizontalAlignment=HorizontalAlignment.Right;
            actions.Children.Add(Small("取消",delegate { ShowList(archived); },false,true));
            actions.Children.Add(Small("保存运单",submit,true));
            form.Children.Add(actions);
            form.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if (e.Key==Key.Escape) { e.Handled=true; ShowList(archived); }
                else if (e.Key==Key.Enter && e.OriginalSource is TextBox) { e.Handled=true; submit(); }
            };
            Child=new ScrollViewer { Content=form,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
            number.Focus();
        }
    }
}

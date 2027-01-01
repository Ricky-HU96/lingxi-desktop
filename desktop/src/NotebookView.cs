using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        internal event Action<Zone> PlannerChanged;
        internal void Publish(Zone sender)
        {
            SaveLater();
            if (PlannerChanged!=null) PlannerChanged(sender);
        }

        internal IEnumerable<Zone> Books(string kind)
        {
            return Model.Widgets.Where(w=>w.Kind==kind && !w.Archived);
        }

        internal NotePage Page(Zone z)
        {
            var own=z.CurrentPage();
            if (String.IsNullOrEmpty(z.SharedPage)) return own;
            var shared=Model.Widgets.Where(w=>w.Kind=="note").SelectMany(w=>w.Notes)
                .FirstOrDefault(n=>!n.Deleted && n.Id==z.SharedPage);
            return shared ?? own;
        }
        internal void SavePage(Zone view,NotePage page)
        {
            page.Updated=DateTime.UtcNow.Ticks;
            foreach (var owner in Model.Widgets.Where(w=>w.Kind=="note" && w.PageId==page.Id)) owner.Text=page.Body;
            Publish(view);
        }

        internal static TextBox Entry(string name,string value,int limit=0)
        {
            var box=new TextBox { Text=value??"",FontSize=14,FontFamily=View.Font,Padding=new Thickness(9,6,9,6),
                VerticalContentAlignment=VerticalAlignment.Center,MaxLength=limit,AllowDrop=false };
            WidgetPalette.Edit(box);
            AutomationProperties.SetName(box,name);
            return box;
        }
        internal static void Field(Panel form,string name,FrameworkElement input)
        {
            var label=View.Text(name,12,View.Muted);
            label.Margin=new Thickness(0,10,0,4);
            form.Children.Add(label);
            form.Children.Add(input);
        }
    }

    internal sealed class NotebookView
    {
        readonly DeskController desk;
        readonly Zone zone;
        internal readonly Grid Root=new Grid { Margin=new Thickness(10,0,10,10) };
        readonly DockPanel library=new DockPanel(),editor=new DockPanel();
        readonly StackPanel rows=new StackPanel();
        readonly TextBox search=DeskController.Entry("搜索便签","",200);
        readonly TextBlock name=View.Text("",13,View.Ink,true);
        readonly TextBlock meta=View.Text("",11,View.Muted);
        readonly Button scope,back;
        NotePage page;
        TextBox box;
        RichTextBox rich;
        bool browsing,split;

        internal NotebookView(DeskController controller,Zone z)
        {
            desk=controller; zone=z;
            Root.ColumnDefinitions.Add(new ColumnDefinition());
            Root.ColumnDefinitions.Add(new ColumnDefinition());
            Root.Children.Add(library); Root.Children.Add(editor);
            browsing=z.NoteView=="list";
            var tools=View.Docked(library,new DockPanel(),Dock.Top);
            View.Docked(tools,View.Tool("\uE710","新建便签",NewPage),Dock.Right);
            scope=View.Button("",null,Filter,false,true);
            scope.Margin=new Thickness(0); scope.Padding=new Thickness(4);
            scope.HorizontalContentAlignment=HorizontalAlignment.Left;
            tools.Children.Add(scope);
            search.ToolTip="按标题、正文或分类搜索";
            search.Padding=new Thickness(5,3,5,3);
            search.Margin=new Thickness(1,2,1,6);
            search.TextChanged+=delegate { List(); };
            var filter=View.Docked(library,new Grid(),Dock.Top);
            filter.Children.Add(search);
            var hint=View.Text("搜索标题、正文或分类",12,View.Muted);
            hint.IsHitTestVisible=false; hint.Margin=new Thickness(8,0,0,0);
            search.TextChanged+=delegate { hint.Visibility=search.Text=="" ? Visibility.Visible : Visibility.Collapsed; };
            filter.Children.Add(hint);
            library.Children.Add(new ScrollViewer { Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            var bar=View.Docked(editor,new DockPanel { Margin=new Thickness(0,0,0,6) },Dock.Top);
            back=View.Docked(bar,View.Tool("\uE8FD","全部便签",delegate { browsing=true; zone.NoteView="list"; Layout(); desk.SaveLater(); }));
            View.Docked(bar,View.Tool("\uE712","当前便签选项",Options),Dock.Right);
            View.Docked(bar,View.Tool("\uE710","新建便签",NewPage),Dock.Right);
            View.Docked(bar,View.Tool("\uE9D5","选中文字或当前行转待办",ToTask),Dock.Right);
            name.Cursor=Cursors.Hand; name.ToolTip="编辑标题、分类和格式";
            name.MouseLeftButtonUp+=delegate { Edit(); };
            name.Margin=new Thickness(4,0,4,0); bar.Children.Add(name);
            View.Docked(editor,meta,Dock.Bottom).Margin=new Thickness(4,6,4,0);
            Root.SizeChanged+=delegate { Layout(); };
            Root.Loaded+=delegate { desk.PlannerChanged-=Refresh; desk.PlannerChanged+=Refresh; Refresh(null); };
            Root.Unloaded+=delegate { desk.PlannerChanged-=Refresh; };
            Load(); Layout();
        }

        void Layout()
        {
            split=Root.ActualWidth>=490 && zone.NoteView!="single";
            bool list=split || browsing;
            if (!list) Root.Children.Remove(library);
            else if (!Root.Children.Contains(library)) Root.Children.Add(library);
            editor.Visibility=!split && browsing ? Visibility.Collapsed : Visibility.Visible;
            back.Visibility=split ? Visibility.Collapsed : Visibility.Visible;
            library.Margin=new Thickness(0,0,split ? 12 : 0,0);
            Root.ColumnDefinitions[0].Width=split ? new GridLength(.39,GridUnitType.Star) :
                new GridLength(list ? 1 : 0,GridUnitType.Star);
            Root.ColumnDefinitions[1].Width=new GridLength(split ? .61 : list ? 0 : 1,GridUnitType.Star);
            Grid.SetColumn(editor,1);
            if (list) List();
        }

        void Refresh(Zone changed)
        {
            if (changed==zone || (changed!=null && changed.Kind!="note")) return;
            var target=desk.Page(zone);
            if (page!=target || (rich==null ? box.Text!=target.Body || !String.IsNullOrEmpty(target.Format) : changed==null || changed.Kind=="note")) Load();
            else Info();
            if (split || browsing) List();
        }
        void Pick(NotePage n)
        {
            if (zone.Notes.Contains(n)) zone.ChoosePage(n);
            else zone.SharedPage=n.Id;
            if (zone.NoteView=="list" && !split) zone.NoteView="";
            browsing=false; Load(); Layout(); desk.SaveLater();
            if (rich!=null) rich.Focus(); else { box.Focus(); box.CaretIndex=box.Text.Length; }
        }

        void NewPage()
        {
            var n=new NotePage();
            if ((zone.NoteFilter??"").StartsWith("分类 · ")) n.Category=zone.NoteFilter.Substring(5);
            zone.Notes.Insert(0,n);
            search.Clear();
            if (zone.NoteFilter=="最近删除" || zone.NoteFilter=="收藏") zone.NoteFilter="";
            Pick(n); desk.Publish(zone);
        }

        void Info()
        {
            name.Text=(page.Assets.Count>0 ? "附件 "+page.Assets.Count+" · " : "")+(page.Pinned ? "置顶 · " : page.Star ? "★ " : "")+page.Caption;
            meta.Text=(String.IsNullOrWhiteSpace(page.Category) ? "未分类" : page.Category)+"   ·   "+
                new DateTime(page.Updated,DateTimeKind.Utc).ToLocalTime().ToString("MM/dd HH:mm")+" 编辑";
            meta.ToolTip="创建于 "+new DateTime(page.Created,DateTimeKind.Utc).ToLocalTime().ToString("g");
        }

        void Load()
        {
            page=desk.Page(zone);
            if (box!=null) editor.Children.Remove(box);
            if (rich!=null) { editor.Children.Remove(rich); rich=null; }
            box=DeskController.Entry("便签内容",page.Body);
            box.AcceptsReturn=true; box.TextWrapping=TextWrapping.Wrap;
            box.FontSize=zone.NoteSize; box.VerticalContentAlignment=VerticalAlignment.Top;
            box.Padding=new Thickness(4,2,4,2);
            box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            box.BorderThickness=new Thickness(0); box.Background=Brushes.Transparent;
            TextBlock.SetLineHeight(box,Math.Ceiling(zone.NoteSize*1.55));
            box.TextChanged+=delegate {
                page.Checkpoint(); page.Body=box.Text; page.Format="";
                desk.SavePage(zone,page);
                Info();
                if (split) List();
            };
            if (!String.IsNullOrEmpty(page.Format))
            {
                rich=NoteEditor.Document(page);
                rich.FontSize=zone.NoteSize;
                rich.Background=Brushes.Transparent; rich.BorderThickness=new Thickness(0);
                WidgetPalette.FieldInk(rich);
                rich.TextChanged+=delegate { page.Checkpoint(); NoteEditor.Capture(rich,page); desk.SavePage(zone,page); Info(); if(split) List(); };
                editor.Children.Add(rich);
            }
            else editor.Children.Add(box);
            Info();
        }

        IEnumerable<NotePage> Collection()
        {
            return desk.Books("note").SelectMany(z=>z.Notes);
        }
        void Filter()
        {
            var menu=new ContextMenu();
            foreach (var value in new [] { "本便签本","全部便签","收藏","置顶","最近删除" }.Concat(
                Collection().Select(n=>n.Category).Where(x=>!String.IsNullOrWhiteSpace(x)).Distinct().Select(x=>"分类 · "+x)))
            {
                string key=value=="本便签本" ? "" : value;
                View.Menu(menu,value,delegate { zone.NoteFilter=key; List(); desk.SaveLater(); },zone.NoteFilter==key);
            }
            View.Popup(scope,menu);
        }
        void List()
        {
            rows.Children.Clear();
            string mode=zone.NoteFilter??"";
            string q=search.Text.Trim();
            var items=(mode.Length==0 ? zone.Notes : Collection()).Where(n=>n.Deleted==(mode=="最近删除"));
            if (mode=="收藏") items=items.Where(n=>n.Star);
            if (mode=="置顶") items=items.Where(n=>n.Pinned);
            if (mode.StartsWith("分类 · ")) items=items.Where(n=>n.Category==mode.Substring(5));
            var matches=items.Where(n=>(n.Title+" "+n.Body+" "+n.Category).IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0)
                .OrderByDescending(n=>n.Pinned).ThenByDescending(n=>n.Updated).ToList();
            scope.Content=View.Text((mode.Length==0 ? "本便签本" : mode)+"  "+matches.Count+" ▾",13,View.Blue,true);
            foreach (var note in matches)
            {
                var current=note;
                var tile=View.Button(note.Caption,null,delegate {
                    if (current.Deleted) { current.Deleted=false; desk.Publish(zone); List(); }
                    else Pick(current);
                },false,true);
                var stack=new StackPanel();
                stack.Children.Add(View.Text((note.Deleted ? "恢复 · " : note.Pinned ? "置顶 · " : note.Star ? "★ " : "")+note.Caption,13,View.Ink,true));
                var detail=View.Text((note.Category=="" ? "" : note.Category+" · ")+note.Body.Replace("\r"," ").Replace("\n"," "),11,View.Muted);
                detail.Margin=new Thickness(0,3,0,0); stack.Children.Add(detail);
                tile.Content=stack; tile.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                tile.Padding=new Thickness(8,7,8,7); tile.Margin=new Thickness(0,1,0,2);
                WidgetPalette.Choose(tile,current==page);
                rows.Children.Add(tile);
            }
            if (matches.Count==0) rows.Children.Add(View.Text("没有匹配的便签",12,View.Muted));
        }

        void ToTask()
        {
            string text=rich!=null ? rich.Selection.Text : box.SelectedText;
            if (String.IsNullOrWhiteSpace(text) && rich==null) {
                int i=box.CaretIndex;
                int start=i==0 ? 0 : box.Text.LastIndexOf('\n',i-1)+1;
                int end=box.Text.IndexOf('\n',i);
                text=box.Text.Substring(start,(end<0 ? box.Text.Length : end)-start);
            }
            if (String.IsNullOrWhiteSpace(text)) text=page.Body;
            if (String.IsNullOrWhiteSpace(text)) return;
            desk.Plan(Root,null,null,new DeskTask { Text=text.Trim(),NoteId=page.Id });
        }
        void Edit()
        {
            if (NoteEditor.Open(Window.GetWindow(Root),page,desk))
            {
                desk.SavePage(zone,page); Load(); if (split) List();
            }
        }
        void Options()
        {
            var menu=new ContextMenu();
            View.Menu(menu,"编辑标题、分类与正文…",Edit);
            View.Menu(menu,"附件、历史与导出…",Edit);
            View.Menu(menu,"提取待办…",()=>desk.Assist(Root,desk.Books("todo").FirstOrDefault(),page.Body,null,page));
            View.Menu(menu,page.Pinned ? "取消置顶" : "置顶",delegate { page.Pinned=!page.Pinned; desk.SavePage(zone,page); Info(); List(); });
            View.Menu(menu,page.Star ? "取消收藏" : "收藏",delegate { page.Star=!page.Star; desk.SavePage(zone,page); Info(); List(); });
            View.Menu(menu,"单条显示",delegate { zone.NoteView="single"; browsing=false; Layout(); desk.SaveLater(); },zone.NoteView=="single");
            View.Menu(menu,"自动双栏",delegate { zone.NoteView=""; browsing=false; Layout(); desk.SaveLater(); },zone.NoteView=="");
            View.Menu(menu,"固定为独立组件",delegate {
                desk.Change(delegate { var target=desk.Model.AddWidget("note"); target.SharedPage=page.Id; target.NoteView="single"; });
            });
            View.Menu(menu,"插入日期时间",delegate { string value=DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                if (rich!=null) { rich.Selection.Text=value; rich.Focus(); } else { box.SelectedText=value; box.Focus(); } });
            View.Menu(menu,"移到最近删除",delegate {
                if (!View.Confirm(Window.GetWindow(Root),"所有引用这条便签的组件都会停止显示它。可以从最近删除恢复。","移除便签","移除")) return;
                page.Deleted=true;
                var owner=desk.Model.Widgets.First(w=>w.Notes.Contains(page));
                if (owner.PageId==page.Id) { owner.Text=""; owner.PageId=""; owner.CurrentPage(); }
                zone.SharedPage="";
                Load(); Layout(); desk.Publish(zone);
            });
            View.Popup(name,menu);
        }
    }
}

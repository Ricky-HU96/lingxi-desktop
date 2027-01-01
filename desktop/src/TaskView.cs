using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LingxiDesk
{
    internal sealed partial class TaskView
    {
        internal readonly DockPanel Root=new DockPanel { Margin=new Thickness(10,0,10,9) };
        readonly DeskController desk;
        readonly Zone zone;
        readonly Button scope;
        int visibleRows=60;
        readonly TextBox input;
        readonly StackPanel rows=new StackPanel();
        internal static readonly string Transfer="LingxiDesk.Plan."+Guid.NewGuid().ToString("N");
        internal TaskView(DeskController controller,Zone z)
        {
            desk=controller; zone=z;
            var bar=View.Docked(Root,new DockPanel(),Dock.Top);
            View.Docked(bar,View.Tool("\uE787","设置日期、提醒和重复",Edit),Dock.Right);
            scope=View.Button("",null,Filter,false,true);
            scope.Margin=new Thickness(0); scope.Padding=new Thickness(4); scope.MinHeight=28;
            scope.HorizontalContentAlignment=HorizontalAlignment.Left;
            bar.Children.Add(scope);
            var bottom=View.Docked(Root,new DockPanel(),Dock.Bottom);
            View.Docked(bottom,View.Tool("\uE710","添加待办",Submit),Dock.Right);
            input=new TextBox { Text=z.Text??"",ToolTip="试试「明天下午三点 开会」或「每周一 09:00 周报」。指定时刻时默认准时提醒。" };
            InitAssistant(bottom);
            bottom.Children.Add(WidgetContent.Editor(input,"添加待办，如 明天 9:00 开会",false));
            input.TextChanged+=delegate { z.Text=input.Text; desk.SaveLater(); Analyze(); };
            input.PreviewKeyDown+=delegate(object s,KeyEventArgs e) {
                if (e.Key==Key.Enter) { e.Handled=true; if (Keyboard.Modifiers==ModifierKeys.Control) Edit(); else Submit(); }
            };
            Root.Children.Add(new ScrollViewer { Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            Root.Loaded+=delegate { desk.PlannerChanged-=Refresh; desk.PlannerChanged+=Refresh; Refresh(null); };
            Root.Unloaded+=delegate { Cancel(); desk.PlannerChanged-=Refresh; };
            Analyze(); pause.Stop();
            Refresh(null);
        }
        DeskTask Draft()
        {
            var task=desk.ResolvePlan(input.Text,DateTime.Now);
            if (task.Due==0 && zone.TaskFilter=="今天") task.Due=DateTime.Today.Ticks;
            if (zone.TaskFilter=="重要") task.Priority=1;
            return task;
        }
        void Submit()
        {
            if (String.IsNullOrWhiteSpace(input.Text)) return;
            Cancel(); if (suggestions!=null && (ai || suggestions.Count>1 || suggestions.Any(t=>!String.IsNullOrEmpty(t.Details)))) { Review(); return; }
            var task=Draft();
            if(zone.Tasks.Count>=60) zone.Tasks.Insert(0,task); else zone.Tasks.Add(task);
            zone.TaskFilter=""; input.Clear(); input.Focus(); desk.Publish(null);
            if (!Root.IsLoaded) Refresh(null);
        }
        void Edit() { desk.Plan(Root,null,null,Draft(),zone); }
        void Filter()
        {
            var menu=new ContextMenu();
            View.Menu(menu,"汇总全部清单",delegate { zone.AllLists=!zone.AllLists; visibleRows=60; Refresh(null); desk.SaveLater(); },zone.AllLists);
            foreach (var name in new[]{"全部","今天","未来七天","已逾期","重要","未安排","已完成","最近删除"})
            {
                string key=name=="全部" ? "" : name;
                View.Menu(menu,name,delegate { zone.TaskFilter=key; visibleRows=60; Refresh(null); desk.SaveLater(); },zone.TaskFilter==key);
            }
            View.Popup(scope,menu);
        }
        internal static bool Match(DeskTask t,Zone z,DateTime now)
        {
            switch(z.TaskFilter)
            {
                case "已完成": return t.Done;
                case "最近删除": return true;
                case "已逾期": return t.Late(now);
            }
            if (t.Done && z.HideDone) return false;
            switch(z.TaskFilter)
            {
                case "今天": return t.When.Date==now.Date;
                case "未来七天": return t.When.Date>=now.Date && t.When.Date<now.Date.AddDays(7);
                case "重要": return t.Priority>0;
                case "未安排": return t.Due==0;
                default: return true;
            }
        }
        void Refresh(Zone changed)
        {
            if (changed!=null && changed.Kind=="note") return;
            if (input.Text!=zone.Text) input.Text=zone.Text??"";
            rows.Children.Clear();
            bool trash=zone.TaskFilter=="最近删除";
            var lists=zone.AllLists ? desk.Books("todo") : new[]{zone};
            var now=DateTime.Now;
            bool tree=String.IsNullOrEmpty(zone.TaskFilter);
            var items=(from book in lists from t in (trash ? book.Trash : tree ? PlanRules.Order(book) : book.Tasks.OrderBy(x=>x.Done).ThenByDescending(x=>x.Priority).ThenBy(x=>x.When).AsEnumerable())
                where Match(t,zone,now) select new { book,t }).ToList();
            scope.Content=View.Text((zone.AllLists ? "全部清单" : "本清单")+" · "+(zone.TaskFilter=="" ? "全部" : zone.TaskFilter)+"  "+items.Count+" ▾",13,View.Blue,true);
            if (items.Count==0) rows.Children.Add(View.Text(trash ? "最近删除为空" : "暂无事项",12,View.Muted));
            var branches=lists.ToDictionary(b=>b,b=>b.Tasks.ToLookup(t=>t.Parent));
            foreach (var item in items.Take(visibleRows))
            {
                var t=item.t;
                if (trash)
                {
                    rows.Children.Add(View.Button("恢复 · "+t.Text,null,delegate {
                        if (item.book.Trash.Remove(t)) {
                            if (!item.book.Tasks.Any(x=>x.Id==t.Parent)) t.Parent="";
                            item.book.Tasks.Add(t);
                            bool restoring=true;
                            while(restoring) {
                                restoring=false;
                                foreach(var sub in item.book.Trash.Where(x=>item.book.Tasks.Any(a=>a.Id==x.Parent)).ToList()) {
                                    item.book.Trash.Remove(sub); item.book.Tasks.Add(sub); restoring=true;
                                }
                            }
                        }
                        desk.Publish(null);
                    },false,true));
                    continue;
                }
                var line=new DockPanel { Margin=new Thickness(tree ? 12*PlanRules.Depth(item.book,t) : 0,0,0,0) };
                var branch=branches[item.book][t.Id].ToList();
                if (branch.Count>0) View.Docked(line,View.Tool(t.Collapsed ? "\uE76C" : "\uE70D","收放子任务",delegate { t.Collapsed=!t.Collapsed; desk.Publish(null); })).Width=19;
                var check=View.Docked(line,new CheckBox { IsChecked=t.Done,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4) });
                check.Click+=delegate { desk.SetDone(Root,t,check.IsChecked==true); };
                var more=View.Docked(line,View.Tool("\uE712","子任务、移动与删除",delegate {}),Dock.Right);
                more.Click+=delegate { desk.ChildMenu(more,t); };
                var tile=View.Button(t.Text,null,delegate { desk.Plan(Root,t,null); },false,true);
                tile.Margin=new Thickness(0); tile.Padding=new Thickness(4,5,4,5);
                tile.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                var stack=new StackPanel();
                var name=View.Text(t.Text,13,t.Done ? View.Muted : View.Ink,t.Priority>0);
                if (t.Done) name.TextDecorations=TextDecorations.Strikethrough;
                stack.Children.Add(name);
                string info=(zone.AllLists ? item.book.Title+"  " : "")+DeskController.Describe(t);
                if (branch.Count>0) {
                    int completed=branch.Count(x=>x.Done);
                    info=("已完成 "+completed+"/"+branch.Count+" · "+Math.Round(100.0*completed/branch.Count)+"%  "+info).Trim();
                    stack.Children.Add(new ProgressBar { Height=4,Maximum=branch.Count,Value=completed,Foreground=View.Brush(View.Blue),
                        Background=View.Brush(View.Blue,.16),BorderThickness=new Thickness(0),Margin=new Thickness(0,4,0,1) });
                }
                if (info!="") {
                    var detail=View.Text(info,11,t.Late(now) ? "#D85146" : View.Muted);
                    detail.TextWrapping=TextWrapping.Wrap; detail.Margin=new Thickness(0,2,0,0);
                    stack.Children.Add(detail);
                }
                var linked=String.IsNullOrEmpty(t.NoteId) ? null : desk.Books("note").SelectMany(b=>b.Notes).FirstOrDefault(n=>!n.Deleted && n.Id==t.NoteId);
                if (linked!=null)
                {
                    var link=View.Tool("\uE70B","查看关联便签 · "+linked.Caption,delegate {
                        if (NoteEditor.Open(Window.GetWindow(Root),linked,desk)) { desk.SavePage(null,linked); Refresh(null); }
                    });
                    DockPanel.SetDock(link,Dock.Right); line.Children.Add(link);
                }
                tile.PreviewKeyDown+=delegate(object s,KeyEventArgs e) {
                    if (e.Key==Key.F2) { e.Handled=true; desk.Plan(Root,t,null); }
                };
                tile.ToolTip=(t.Text+"\n"+info+"\n"+t.Details).Trim();
                tile.Content=stack; line.Children.Add(tile); rows.Children.Add(line);
                tile.AllowDrop=true;
                tile.DragOver+=delegate(object s,DragEventArgs e) {
                    e.Effects=e.Data.GetDataPresent(Transfer,false) ? DragDropEffects.Move : DragDropEffects.None;
                    if (e.Effects!=DragDropEffects.None) tile.BorderBrush=View.Brush(View.Blue);
                    tile.BorderThickness=e.GetPosition(tile).Y<tile.ActualHeight*.32 ? new Thickness(0,2,0,0) : new Thickness(1);
                    e.Handled=true;
                };
                tile.DragLeave+=delegate { tile.BorderThickness=new Thickness(0); };
                tile.Drop+=delegate(object s,DragEventArgs e) {
                    tile.BorderThickness=new Thickness(0); e.Handled=true;
                    var id=e.Data.GetData(Transfer,false) as string;
                    var from=item.book.Tasks.Find(x=>x.Id==id);
                    if (PlanRules.Reparent(item.book,from,t,e.GetPosition(tile).Y<tile.ActualHeight*.32)) desk.Publish(null);
                    else if (id!=null) View.Notice("请在同一清单内调整，最多五级，不能拖入自己的子任务。");
                };
                Point begin=new Point();
                tile.PreviewMouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e) { begin=e.GetPosition(tile); };
                tile.PreviewMouseMove+=delegate(object s,MouseEventArgs e) {
                    if (tile.IsMouseCaptured && e.LeftButton==MouseButtonState.Pressed && (e.GetPosition(tile)-begin).Length>7)
                    {
                        tile.ReleaseMouseCapture();
                        DragDrop.DoDragDrop(tile,new DataObject(Transfer,t.Id),DragDropEffects.Move);
                    }
                };
                if (String.IsNullOrWhiteSpace(t.Steps) || t.Done) continue;
                var steps=t.Steps.Split('\n');
                for (int i=0;i<steps.Length;i++)
                {
                    int k=i;
                    var tick=new CheckBox { IsChecked=steps[i].StartsWith("☑"),Margin=new Thickness(29,1,1,2),
                        Content=View.Text(steps[i].TrimStart('☑','☐',' '),12,View.Muted) };
                    tick.Click+=delegate {
                        steps[k]=(tick.IsChecked==true ? "☑ " : "☐ ")+steps[k].TrimStart('☑','☐',' ');
                        t.Steps=String.Join("\n",steps); desk.Publish(null);
                    };
                    rows.Children.Add(tick);
                }
            }
            if(items.Count>visibleRows) rows.Children.Add(View.Button("继续显示 · 还有 "+(items.Count-visibleRows)+" 项",null,delegate {
                visibleRows+=60; Refresh(null);
            },false,true));
        }
    }
}

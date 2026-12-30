using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace LingxiDesk
{
    public sealed class SortRule
    {
        public string Mode,Value,Target;
        public bool Enabled=true;
        internal static readonly string[] Modes={"名称包含","名称开头","扩展名","项目类型"};
        internal static readonly string[] Types={"应用","文档","图片","音视频","文件夹","其他"};
        internal SortRule Copy() { return (SortRule)MemberwiseClone(); }
        internal string[] Terms()
        {
            return (Value??"").Split(new [] {',','，','、',';','；'},StringSplitOptions.RemoveEmptyEntries)
                .Select(s=>Mode=="扩展名" ? s.Trim().TrimStart('.').Trim() : s.Trim()).Where(s=>s.Length>0).ToArray();
        }
        internal bool Valid(Layout layout)
        {
            var target=layout.Find(Target);
            if (target==null || target.Type==Layout.Inbox || !Modes.Contains(Mode) ||
                String.IsNullOrWhiteSpace(Value) || Value.Length>120) return false;
            var terms=Terms();
            return terms.Length>0 && (Mode!="项目类型" || terms.All(Types.Contains)) &&
                (Mode!="扩展名" || terms.All(s=>s.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !s.Contains(".")));
        }
        internal bool Matches(DeskItem item)
        {
            if (!Enabled) return false;
            var name=item.Name??"";
            var compare=StringComparison.OrdinalIgnoreCase;
            if (Mode=="扩展名")
            {
                if (item.IsDirectory || (item.Path??"").StartsWith("::")) return false;
                string path=String.IsNullOrEmpty(item.Path) ? name : item.Path;
                int dot=path.LastIndexOf('.');
                return dot>=0 && Terms().Any(t=>path.Substring(dot+1).Equals(t,compare));
            }
            if (Mode=="项目类型") return Terms().Contains(item.Category);
            return Terms().Any(t=>Mode=="名称开头" ? name.StartsWith(t,compare) : name.IndexOf(t,compare)>=0);
        }
    }

    public sealed partial class Layout
    {
        public List<SortRule> Rules=new List<SortRule>();
        internal Zone Match(DeskItem item)
        {
            foreach (var rule in Rules)
                if (rule.Matches(item))
                {
                    var target=Find(rule.Target);
                    if (target!=null && target.Type!=Inbox) return target;
                }
            return null;
        }
    }

    internal sealed partial class DeskController
    {
        internal void EditRules()
        {
            var dialog=ServiceWindow(Home,"分类规则",690,650);
            dialog.MinWidth=Math.Min(540,dialog.Width);
            dialog.Content=new RuleEditor(this,dialog).Root;
            dialog.ShowDialog();
        }
    }

    // 所有增删和排序都在副本完成。预览和正式应用使用相同的分类方法。
    internal sealed class RuleEditor
    {
        readonly DeskController desk;
        readonly Window owner;
        readonly List<SortRule> rules;
        readonly List<Zone> zones;
        readonly ComboBox mode=new ComboBox(),target=new ComboBox();
        readonly TextBox value=new TextBox { MaxLength=120,Padding=new Thickness(7,4,7,4),FontSize=14 };
        readonly TextBlock hint=View.Text("",12,View.Muted),summary=View.Text("",13,View.Ink,true);
        readonly Button add,save,apply;
        readonly StackPanel list=new StackPanel(),preview=new StackPanel();
        SortRule editing;
        internal readonly DockPanel Root=new DockPanel { Margin=new Thickness(20,16,20,18) };

        internal RuleEditor(DeskController controller,Window dialog)
        {
            desk=controller; owner=dialog;
            WidgetPalette.Edit(value);
            rules=desk.Model.Rules.Select(r=>r.Copy()).ToList();
            zones=desk.Model.Zones.Where(z=>z.Type!=Layout.Inbox).ToList();
            var bottom=View.Row();
            bottom.HorizontalAlignment=HorizontalAlignment.Right;
            bottom.Margin=new Thickness(0,12,0,0);
            View.Docked(Root,bottom,Dock.Bottom);
            bottom.Children.Add(View.Button("取消",null,owner.Close,false,true));
            bottom.Children.Add(save=View.Button("仅保存规则",null,delegate { Commit(false); }));
            bottom.Children.Add(apply=View.Button("保存并分类","\uE73E",delegate { Commit(true); },true));
            var head=View.Docked(Root,new StackPanel(),Dock.Top);
            head.Children.Add(View.Text("自动分类",19,View.Ink,true));
            var intro=View.Text("手动分组优先。规则从上到下匹配，未命中时按类型分类。",13,View.Muted);
            intro.Margin=new Thickness(0,5,0,15); head.Children.Add(intro);
            var line=new DockPanel();
            head.Children.Add(line);
            mode.ItemsSource=SortRule.Modes;
            mode.SelectedIndex=0;
            target.ItemsSource=zones.Select(z=>z.Title).ToList();
            target.SelectedIndex=0;
            mode.Width=108; target.Width=132;
            foreach (var pick in new [] {mode,target})
            { pick.FontSize=13; pick.Padding=new Thickness(6); pick.VerticalContentAlignment=VerticalAlignment.Center; }
            View.Docked(line,mode);
            add=View.Docked(line,View.Button("添加",null,Add,true),Dock.Right);
            add.Margin=new Thickness(8,0,0,0);
            View.Docked(line,target,Dock.Right);
            View.Docked(line,View.Symbol("\uE72A",14),Dock.Right).Margin=new Thickness(4,0,10,0);
            value.Margin=new Thickness(8,0,5,0);
            value.VerticalContentAlignment=VerticalAlignment.Center;
            line.Children.Add(value);
            var tips=new DockPanel {Margin=new Thickness(0,4,0,9)};
            var reset=View.Docked(tips,View.Button("清空输入",null,Clear,false,true),Dock.Right);
            reset.Padding=new Thickness(4);
            tips.Children.Add(hint); head.Children.Add(tips);
            mode.SelectionChanged+=delegate { Tips(); };
            value.TextChanged+=delegate { Tips(); };
            value.KeyDown+=delegate(object s,System.Windows.Input.KeyEventArgs e) {
                if (e.Key==System.Windows.Input.Key.Enter) { e.Handled=true; Add(); }
            };
            var footer=View.Docked(Root,new StackPanel(),Dock.Bottom);
            summary.Margin=new Thickness(0,14,0,7); footer.Children.Add(summary);
            footer.Children.Add(new ScrollViewer { Content=preview,Height=112,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            footer.Children.Add(View.Text(desk.Model.Auto ? "仅保存规则会用于后续新增图标。保存并分类会立即整理当前桌面。" :
                "新图标自动分类已关闭。可在设置中开启，或选择保存并分类。",12,View.Muted));
            Root.Children.Add(new ScrollViewer { Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });
            Clear(); Draw();
        }

        void Tips()
        {
            hint.Text=mode.SelectedIndex==2 ? "例如 pdf, docx, xlsx，多个扩展名用逗号隔开" :
                mode.SelectedIndex==3 ? "可填应用、文档、图片、音视频、文件夹、其他" : "例如 报价, 合同，匹配任意一个关键词";
            bool ready=editing==null && value.Text.Trim().Length==0;
            save.IsEnabled=apply.IsEnabled=ready;
        }

        void Clear()
        {
            editing=null; value.Clear(); ((TextBlock)((StackPanel)add.Content).Children[0]).Text="添加"; Tips();
        }

        void Add()
        {
            if (target.SelectedIndex<0) { hint.Text="请先在桌面分区页新建一个分区。"; return; }
            var rule=new SortRule { Mode=(string)mode.SelectedItem,Value=value.Text.Trim(),
                Target=zones[target.SelectedIndex].Key,Enabled=editing==null || editing.Enabled };
            if (!rule.Valid(desk.Model)) { hint.Text="请检查条件。扩展名只填后缀，项目类型请按提示填写。"; return; }
            if (editing==null) rules.Add(rule);
            else rules[rules.IndexOf(editing)]=rule;
            Clear(); Draw();
        }

        void Shift(SortRule r,int offset)
        {
            int index=rules.IndexOf(r);
            rules.RemoveAt(index); rules.Insert(index+offset,r); Draw();
        }

        void Draw()
        {
            list.Children.Clear();
            if (rules.Count==0) list.Children.Add(View.Text("还没有规则。输入条件并选择目标分区后，点击「添加」。",13,View.Muted));
            foreach (var r in rules)
            {
                var row=new DockPanel { Margin=new Thickness(9,5,6,5) };
                list.Children.Add(new Border { Background=Fluent.Card,CornerRadius=new CornerRadius(9),
                    Child=row,Margin=new Thickness(0,0,4,5) });
                View.Docked(row,View.Tool("\uE74D","移除规则",delegate {
                    if (editing==r) Clear(); rules.Remove(r); Draw();
                }),Dock.Right);
                View.Docked(row,View.Tool("\uE70D","下移",delegate { Shift(r,1); }),Dock.Right).IsEnabled=r!=rules.Last();
                View.Docked(row,View.Tool("\uE70E","上移",delegate { Shift(r,-1); }),Dock.Right).IsEnabled=r!=rules.First();
                View.Docked(row,View.Tool("\uE70F","编辑",delegate {
                    editing=r; mode.SelectedItem=r.Mode; value.Text=r.Value;
                    target.SelectedIndex=zones.FindIndex(z=>z.Key==r.Target);
                    ((TextBlock)((StackPanel)add.Content).Children[0]).Text="确定"; Tips(); value.Focus();
                }),Dock.Right);
                var enabled=View.Docked(row,new CheckBox { IsChecked=r.Enabled,VerticalAlignment=VerticalAlignment.Center,
                    Margin=new Thickness(2,0,10,0),ToolTip="启用或暂停这条规则" });
                enabled.Click+=delegate { r.Enabled=enabled.IsChecked==true; Draw(); };
                var dest=View.Docked(row,View.Text("→  "+desk.Model.Find(r.Target).Title,13,View.Blue,true),Dock.Right);
                dest.Width=126; dest.ToolTip=dest.Text;
                var label=View.Text(r.Mode+"   "+r.Value,13,r.Enabled ? View.Ink : View.Muted);
                label.ToolTip=label.Text; row.Children.Add(label);
            }
            var plan=desk.Model.Copy(); plan.Rules=rules;
            plan.Sync(desk.Items.Values.ToList(),true);
            var original=desk.Model.Places.ToDictionary(p=>p.Item,p=>p.Target);
            var changes=plan.Places.Where(p=>desk.Items.ContainsKey(p.Item) &&
                (!original.ContainsKey(p.Item) || p.Target!=original[p.Item])).ToList();
            summary.Text="分类预览    "+changes.Count+" 个图标将改变分区";
            preview.Children.Clear();
            if (changes.Count==0) preview.Children.Add(View.Text("当前图标位置保持不变。",13,View.Muted));
            foreach (var p in changes)
            {
                var text=View.Text(desk.Items[p.Item].Name+"    →    "+plan.Find(p.Target).Title,13,View.Muted);
                text.Margin=new Thickness(0,2,0,3); text.ToolTip=text.Text; preview.Children.Add(text);
            }
        }

        void Commit(bool now)
        {
            desk.Change(delegate {
                desk.Model.Rules=rules.Select(r=>r.Copy()).ToList();
                if (now) { desk.Model.Sync(desk.Items.Values.ToList(),true); desk.ClearPicks(); }
            });
            owner.Close();
        }
    }
}

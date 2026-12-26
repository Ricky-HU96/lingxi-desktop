using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace LingxiDesk
{
    internal sealed class OcrCard : DockPanel
    {
        // 一张卡片的面板视图与桌面视图共用临时结果，不向布局、资料库或日志写入图文和路径。
        sealed class Session
        {
            internal string Text = "", Language, Note = "本机识别，内容不入库";
            internal CancellationTokenSource Pending;
            internal event Action Changed;
            internal void Publish() { if (Changed!=null) Changed(); }
            internal void Stop(bool clear)
            {
                var run=Pending;
                Pending=null;
                if (run!=null) run.Cancel();
                if (clear) Text="";
                Note=clear ? "本机识别，内容不入库" : "已取消识别";
                Publish();
            }
            internal void Detach(Action update,Zone z)
            {
                Changed-=update;
                if (Changed==null || z.Archived || z.Fold)
                {
                    if (z.Archived) Stop(true);
                    else if (Pending!=null) Stop(false);
                }
            }
        }

        static readonly ConditionalWeakTable<Zone,Session> Sessions=new ConditionalWeakTable<Zone,Session>();
        readonly Session state;
        readonly DeskController controller;
        readonly Button select, language, copy, clear, share;
        readonly TextBlock status=View.Text("",11,View.Muted);
        readonly TextBox result;
        readonly StackPanel prompt;
        readonly Border field;
        readonly string accent;
        internal string Result { get { return state.Text; } }
        internal string Message { get { return state.Note; } }

        internal static FrameworkElement Build(DeskController c,Zone z,bool preview)
        {
            return new OcrCard(c,z,preview);
        }

        OcrCard(DeskController c,Zone z,bool preview)
        {
            controller=c;
            state=Sessions.GetValue(z,key=>new Session());
            accent=View.Colors[z.Tint];
            Margin=new Thickness(11,0,11,preview ? 8 : 13);
            AllowDrop=true;
            Background=Brushes.Transparent;
            var tools=View.Docked(this,new DockPanel { Margin=new Thickness(0,7,0,0) },Dock.Bottom);
            select=View.Button("选图","\uE91B",Pick,true);
            select.ToolTip="选择一张本机图片";
            copy=View.Button("复制","\uE8C8",Copy);
            copy.ToolTip="复制选中文字，未选择时复制全部";
            language=View.Tool("\uE774","选择识别语言",Languages);
            clear=View.Tool("\uE894","清空结果",delegate { state.Stop(true); });
            select.Padding=copy.Padding=new Thickness(8,5,8,5);
            select.Margin=copy.Margin=new Thickness(0);
            View.Docked(tools,select);
            View.Docked(tools,copy,Dock.Right);
            var middle=View.Row(); middle.HorizontalAlignment=HorizontalAlignment.Center;
            share=View.Tool("\uE72D","保存识别结果到便签或待办",delegate {
                if (controller!=null) controller.ShareText(share,result.SelectionLength>0 ? result.SelectedText : state.Text);
            });
            middle.Children.Add(language); middle.Children.Add(share); middle.Children.Add(clear); tools.Children.Add(middle);
            View.Docked(this,status,Dock.Bottom).Margin=new Thickness(2,5,1,0);
            var area=new Grid();
            prompt=new StackPanel { HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
            var glyph=View.Symbol("\uE8FE",25,accent);
            glyph.HorizontalAlignment=HorizontalAlignment.Center;
            prompt.Children.Add(glyph);
            var title=View.Text("拖入图片，提取文字",14,View.Ink,true);
            title.Margin=new Thickness(0,6,0,0); prompt.Children.Add(title);
            area.Children.Add(prompt);
            result=new TextBox { FontFamily=View.Font, FontSize=14, Foreground=View.Brush(View.Ink),
                Background=Brushes.Transparent, BorderThickness=new Thickness(0), Padding=new Thickness(8,6,6,6),
                TextWrapping=TextWrapping.Wrap, IsReadOnly=true, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, AllowDrop=true, IsUndoEnabled=false };
            WidgetPalette.Edit(result);
            AutomationProperties.SetName(result,"识别结果");
            area.Children.Add(result);
            field=new Border { CornerRadius=new CornerRadius(10),BorderThickness=new Thickness(1),Child=area };
            WidgetPalette.Inset(field);
            Children.Add(field);
            PreviewDragEnter+=Drag; PreviewDragOver+=Drag;
            PreviewDragLeave+=delegate { WidgetPalette.Inset(field); };
            PreviewDrop+=Dropped;
            Loaded+=delegate { state.Changed-=Update; state.Changed+=Update; Update(); };
            Unloaded+=delegate {
                // 面板刷新可能立刻重建同一实例，等新视图完成绑定后再判断是否取消。
                Dispatcher.BeginInvoke(new Action(delegate { if (!IsLoaded) state.Detach(Update,z); }),DispatcherPriority.Background);
            };
            Update();
        }

        void Update()
        {
            bool busy=state.Pending!=null, has=state.Text.Length>0;
            if (result.Text!=state.Text) result.Text=state.Text;
            result.Visibility=has ? Visibility.Visible : Visibility.Collapsed;
            prompt.Visibility=has ? Visibility.Collapsed : Visibility.Visible;
            ((TextBlock)prompt.Children[1]).Text=busy ? "正在本机识别…" : "拖入图片，提取文字";
            status.Text=state.Note; status.ToolTip=state.Note;
            status.TextWrapping=TextWrapping.Wrap;
            status.MaxHeight=34;
            select.ToolTip=busy ? "取消本次识别" : "选择一张本机图片";
            ((TextBlock)((StackPanel)select.Content).Children[1]).Text=busy ? "取消" : "选图";
            AutomationProperties.SetName(select,busy ? "取消识别" : "选择图片");
            copy.IsEnabled=clear.IsEnabled=has;
            share.IsEnabled=has && controller!=null;
            language.IsEnabled=!busy;
            language.ToolTip="识别语言 · "+(state.Language ?? "跟随系统");
        }

        void Notify(string message)
        {
            state.Note=message;
            state.Publish(); Update();
        }

        void Languages()
        {
            var menu=new ContextMenu();
            View.Menu(menu,"跟随系统",delegate { state.Language=null; Notify("下次识别将使用系统首选语言"); },state.Language==null);
            try
            {
                var installed=OcrService.Languages();
                if (installed.Length==0) { Notify("请在系统语言设置中添加文字识别功能"); return; }
                foreach (string tag in installed)
                {
                    string value=tag, name=value;
                    try { name=CultureInfo.GetCultureInfo(value).DisplayName; } catch (CultureNotFoundException) { }
                    View.Menu(menu,name,delegate { state.Language=value; Notify("下次识别使用"+name); },state.Language==value);
                }
                View.Popup(language,menu);
            }
            catch (Exception) { Notify("系统识别语言不可用，请检查系统语言包"); }
        }

        async void Pick()
        {
            if (state.Pending!=null) { state.Stop(false); Update(); return; }
            var dialog=new OpenFileDialog { Title="选择本机图片", Filter="图片|"+OcrService.Filter,
                Multiselect=false, CheckFileExists=true, RestoreDirectory=true, DereferenceLinks=false };
            try
            {
                if (dialog.ShowDialog(Window.GetWindow(this))==true) await Read(dialog.FileName);
            }
            catch (Exception) { Notify("打开图片失败，请重新选择"); }
        }

        void Copy()
        {
            try
            {
                bool part=result.SelectionLength>0;
                Clipboard.SetText(part ? result.SelectedText : state.Text);
                Notify(part ? "已复制选中文字" : "已复制全部文字");
            }
            catch (Exception) { Notify("剪贴板暂时不可用，请重试"); }
        }

        internal string GetPath(IDataObject data)
        {
            try
            {
                var id=data.GetData(ZoneCard.Transfer,false) as string;
                DeskItem item;
                if (id!=null && controller!=null && controller.Items.TryGetValue(id,out item))
                    return !item.IsDirectory && OcrService.Supported(item.Path) ? item.Path : null;
                var files=data.GetData(DataFormats.FileDrop,false) as string[];
                return files!=null && files.Length==1 && OcrService.Supported(files[0]) ? files[0] : null;
            }
            catch (Exception) { return null; }
        }

        void Drag(object sender,DragEventArgs e)
        {
            bool ok=(e.AllowedEffects & DragDropEffects.Copy)!=0 && GetPath(e.Data)!=null;
            e.Effects=ok ? DragDropEffects.Copy : DragDropEffects.None;
            WidgetPalette.Inset(field,ok);
            e.Handled=true;
        }

        async void Dropped(object sender,DragEventArgs e)
        {
            WidgetPalette.Inset(field);
            string path=GetPath(e.Data);
            bool valid=path!=null && (e.AllowedEffects & DragDropEffects.Copy)!=0;
            e.Effects=valid ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled=true;
            if (!valid) { Notify("一次只能拖入一张本机图片"); return; }
            await Read(path);
        }

        internal async Task Read(string path)
        {
            if (state.Pending!=null) state.Stop(false);
            using (var request=new CancellationTokenSource(TimeSpan.FromSeconds(45)))
            {
                state.Pending=request;
                state.Text="";
                Notify("正在识别，可取消或拖入另一张图片");
                string text="", note;
                try
                {
                    text=await OcrService.ReadAsync(path,state.Language,request.Token);
                    note=text.Length>0 ? "已识别，可选中文字复制" : "未识别到文字，请换清晰图片或切换语言";
                }
                catch (OperationCanceledException) { note="识别超时，请裁剪后重试"; }
                catch (InvalidDataException ex) { note=ex.Message; }
                catch (NotSupportedException) { note="请检查系统语言设置中的文字识别功能"; }
                catch (IOException) { note="图片已移动、损坏或无法读取"; }
                catch (UnauthorizedAccessException) { note="无法访问图片，请检查读取权限"; }
                catch (Exception) { note="无法识别，请使用常见图片格式并检查系统识别语言"; }
                if (state.Pending!=request) return;
                state.Pending=null;
                state.Text=text;
                Notify(note);
            }
        }
    }
}

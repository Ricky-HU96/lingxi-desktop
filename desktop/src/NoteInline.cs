using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LingxiDesk
{
    internal static partial class NoteEditor
    {
        static readonly Regex WebAddress=new Regex(@"https?://[^\s<>""，。！？、）]+",RegexOptions.IgnoreCase);
        internal static Uri LinkUnder(string text,int offset)
        {
            foreach(Match m in WebAddress.Matches(text)) {
                if(offset<m.Index || offset>=m.Index+m.Length) continue;
                Uri uri;
                if(Uri.TryCreate(m.Value,UriKind.Absolute,out uri) && uri.UserInfo=="" &&
                   (uri.Scheme=="http" || uri.Scheme=="https")) return uri;
            }
            return null;
        }
        static Uri AtPointer(RichTextBox text,MouseEventArgs e)
        {
            var p=text.GetPositionFromPoint(e.GetPosition(text),false);
            if(p==null || p.Paragraph==null) return null;
            var para=p.Paragraph;
            return LinkUnder(new TextRange(para.ContentStart,para.ContentEnd).Text,new TextRange(para.ContentStart,p).Text.Length);
        }
        internal static void InsertImage(RichTextBox text,BitmapSource src,double width)
        {
            var img=new Image { Source=src,Width=width,Height=width*src.PixelHeight/Math.Max(1,src.PixelWidth),Stretch=Stretch.Uniform };
            var at=text.CaretPosition.GetInsertionPosition(LogicalDirection.Forward);
            var wrap=new InlineUIContainer(img,at);
            text.CaretPosition=wrap.ElementEnd.GetInsertionPosition(LogicalDirection.Forward);
        }
        internal static Image FirstPicture(FlowDocument doc)
        {
            for(var p=doc.ContentStart;p!=null;p=p.GetNextContextPosition(LogicalDirection.Forward)) {
                if (p.GetPointerContext(LogicalDirection.Forward)==TextPointerContext.EmbeddedElement) {
                    var image=p.GetAdjacentElement(LogicalDirection.Forward) as Image;
                    if(image!=null) return image;
                }
            }
            return null;
        }
        static void Interactive(RichTextBox text)
        {
            text.PreviewMouseMove+=delegate(object sender,MouseEventArgs e) {
                if(e.LeftButton==MouseButtonState.Pressed) return;
                var img=e.OriginalSource as Image;
                if(img!=null) { img.ToolTip="双击放大，右键调宽度"; img.Cursor=Cursors.Hand; return; }
                if ((Keyboard.Modifiers&ModifierKeys.Control)==0) { text.Cursor=Cursors.IBeam; return; }
                text.Cursor=AtPointer(text,e)==null ? Cursors.IBeam : Cursors.Hand;
            };
            text.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e) {
                var img=e.OriginalSource as Image;
                if (img!=null && e.ClickCount==2) {
                    e.Handled=true;
                    var w=DeskController.ServiceWindow(Window.GetWindow(text),"查看图片",800,600);
                    w.Content=new Image { Source=img.Source,Stretch=Stretch.Uniform }; w.ShowDialog(); return;
                }
                if((Keyboard.Modifiers&ModifierKeys.Control)==0) return;
                var link=AtPointer(text,e);
                if (link==null) return;
                e.Handled=true;
                try { Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute=true }); }
                catch(Exception ex) { View.Notice("无法打开链接。\n"+ex.Message); }
            };
            text.PreviewMouseRightButtonDown+=delegate(object sender,MouseButtonEventArgs e) {
                var img=e.OriginalSource as Image;
                if(img==null || img.Source==null) return;
                var menu=new ContextMenu();
                foreach(int width in new[]{96,160,240,360,480}) View.Menu(menu,"图片宽度 "+width,delegate {
                    img.Width=width; img.Height=width*img.Source.Height/Math.Max(1,img.Source.Width);
                    text.RaiseEvent(new TextChangedEventArgs(TextBoxBase.TextChangedEvent,UndoAction.None));
                },Math.Abs(img.Width-width)<1);
                e.Handled=true; View.Popup(img,menu);
            };
        }
        static void AutoSave(DeskController desk,Window dialog,NotePage page,NotePage draft,RichTextBox text,TextBox title,TextBox category,DockPanel form,WrapPanel tools)
        {
            var original=page.Copy();
            var row=View.Docked(form,new DockPanel { Margin=new Thickness(0,10,0,0) },Dock.Bottom);
            var actions=View.Docked(row,View.Row(),Dock.Right);
            var status=View.Text("",12,View.Muted);
            row.Children.Add(status);
            bool dirty=false,saved=false,cancel=false;
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(1100) };
            Action<string> info=state=>{
                int n=new TextRange(text.Document.ContentStart,text.Document.ContentEnd).Text.TrimEnd('\r','\n').Length;
                status.Text=n+" 字  ·  "+state+"  ·  Ctrl + 单击网址打开";
            };
            Action changed=delegate { dirty=true; timer.Stop(); timer.Start(); status.Text="正在编辑…"; };
            Action commit=delegate {
                timer.Stop();
                if (!dirty) return;
                Capture(text,draft);
                if (!saved) page.Checkpoint(true);
                saved=true;
                page.Body=draft.Body; page.Format=draft.Format; page.Assets=draft.Assets.ConvertAll(a=>a.Copy());
                page.Title=title.Text.Trim(); page.Category=category.Text.Trim();
                desk.WriteNote(page);
                dirty=false; info("已自动保存");
            };
            timer.Tick+=delegate {
                try { commit(); } catch(Exception) { status.Text="保存失败，请检查存储空间后重试"; }
            };
            text.TextChanged+=delegate { changed(); }; title.TextChanged+=delegate { changed(); }; category.TextChanged+=delegate { changed(); };
            MoreTools(desk,dialog,form,tools,text,draft,title,category,changed);
            info("就绪");
            actions.Children.Add(View.Button("放弃更改",null,delegate {
                if ((dirty || saved) && !View.Confirm(dialog,"放弃本次打开编辑器后的全部更改？","放弃更改","放弃")) return;
                cancel=true; dialog.DialogResult=false;
            }));
            actions.Children.Add(View.Button("保存并关闭",null,delegate { dialog.DialogResult=true; },true));
            dialog.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e) {
                timer.Stop();
                try {
                    if(cancel && saved) {
                        page.Body=original.Body; page.Format=original.Format; page.Title=original.Title;
                        page.Category=original.Category; page.Assets=original.Assets; page.History=original.History;
                        desk.WriteNote(page);
                    }
                    if(!cancel) commit();
                    if(!cancel) dialog.Tag=draft;
                }
                catch(Exception ex) { e.Cancel=true; cancel=false; dirty=true; View.Notice("便签还未保存。\n"+ex.Message); }
            };
        }
    }
    internal sealed partial class DeskController
    {
        internal void WriteNote(NotePage page)
        {
            SavePage(null,page);
            flush.Stop();
            storage.Save(Model);
        }
    }
}

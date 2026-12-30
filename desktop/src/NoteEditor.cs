using System;
using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace LingxiDesk
{
    internal static class NoteEditor
    {
        internal static RichTextBox Document(NotePage page)
        {
            var editor=new RichTextBox { FontFamily=View.Font,FontSize=15,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                Background=Fluent.Card,BorderBrush=Fluent.Edge,Padding=new Thickness(5),AllowDrop=false };
            editor.Document.PagePadding=new Thickness(1);
            editor.Document.Blocks.Clear();
            if (!String.IsNullOrEmpty(page.Format))
            {
                try
                {
                    using (var stream=new MemoryStream(Convert.FromBase64String(page.Format)))
                        new TextRange(editor.Document.ContentStart,editor.Document.ContentEnd).Load(stream,DataFormats.Rtf);
                }
                catch (Exception) { editor.Document.Blocks.Clear(); }
            }
            if (editor.Document.Blocks.Count==0)
            {
                foreach (var line in (page.Body??"").Replace("\r\n","\n").Split('\n'))
                    editor.Document.Blocks.Add(new Paragraph(new Run(line)) { Margin=new Thickness(0) });
            }
            DataObject.AddPastingHandler(editor,delegate(object s,DataObjectPastingEventArgs e) {
                if (e.DataObject.GetDataPresent(DataFormats.UnicodeText)) e.FormatToApply=DataFormats.UnicodeText;
                else e.CancelCommand();
            });
            WidgetPalette.FieldInk(editor);
            return editor;
        }
        internal static void Capture(RichTextBox editor,NotePage page)
        {
            var all=new TextRange(editor.Document.ContentStart,editor.Document.ContentEnd);
            string body=all.Text;
            if (body.EndsWith(Environment.NewLine)) body=body.Substring(0,body.Length-Environment.NewLine.Length);
            page.Body=body;
            using (var stream=new MemoryStream())
            {
                all.Save(stream,DataFormats.Rtf);
                page.Format=Convert.ToBase64String(stream.ToArray());
            }
        }
        internal static bool Open(Window owner,NotePage page)
        {
            var dialog=DeskController.ServiceWindow(owner,"编辑便签",600,540);
            var form=new DockPanel { Margin=new Thickness(20) };
            dialog.Content=form;
            var head=View.Docked(form,new StackPanel(),Dock.Top);
            var title=DeskController.Entry("便签标题",page.Title,100);
            var category=DeskController.Entry("分类",page.Category,32);
            DeskController.Field(head,"标题（留空时取正文第一行）",title);
            DeskController.Field(head,"分类",category);
            var text=Document(page);
            var tools=new WrapPanel { Margin=new Thickness(0,12,0,9) };
            head.Children.Add(tools);
            Action<string,RoutedUICommand> add=delegate(string label,RoutedUICommand command) {
                tools.Children.Add(View.Button(label,null,delegate { text.Focus(); command.Execute(null,text); },false,true));
            };
            add("加粗",EditingCommands.ToggleBold);
            add("项目符号",EditingCommands.ToggleBullets);
            add("编号",EditingCommands.ToggleNumbering);
            tools.Children.Add(View.Button("删除线",null,delegate {
                text.Focus();
                text.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty,
                    text.Selection.GetPropertyValue(Inline.TextDecorationsProperty)==TextDecorations.Strikethrough ?
                    new TextDecorationCollection() : TextDecorations.Strikethrough);
            },false,true));
            var color=View.Button("字色",null,delegate {},false,true);
            color.Click+=delegate {
                var menu=new ContextMenu();
                for(int i=0;i<View.Colors.Length;i++)
                {
                    int k=i;
                    View.Menu(menu,View.Labels[k],delegate { text.Selection.ApplyPropertyValue(TextElement.ForegroundProperty,View.Brush(View.Colors[k])); text.Focus(); });
                }
                View.Popup(color,menu);
            };
            tools.Children.Add(color);
            add("撤销",ApplicationCommands.Undo); add("重做",ApplicationCommands.Redo);
            var actions=View.Row(); actions.HorizontalAlignment=HorizontalAlignment.Right;
            actions.Margin=new Thickness(0,14,0,0);
            View.Docked(form,actions,Dock.Bottom);
            actions.Children.Add(View.Button("取消",null,dialog.Close));
            actions.Children.Add(View.Button("保存",null,delegate {
                Capture(text,page); page.Title=title.Text.Trim(); page.Category=category.Text.Trim(); dialog.DialogResult=true;
            },true));
            form.Children.Add(text);
            return dialog.ShowDialog()==true;
        }
    }
}

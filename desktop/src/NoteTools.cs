using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LingxiDesk
{
    public sealed class NoteRevision
    {
        public string Title,Category,Body,Format;
        public long Taken=DateTime.UtcNow.Ticks;
        public List<NoteAsset> Assets;
    }

    public sealed class NoteAsset
    {
        public string Name,Path;
        public bool Linked;
        public int Width=110;
        internal NoteAsset Copy() { return (NoteAsset)MemberwiseClone(); }
        internal string Location(DeskPreferences p)
        {
            if (Linked) return Path;
            var folder=System.IO.Path.Combine(p.Folder,"attachments");
            var result=System.IO.Path.GetFullPath(System.IO.Path.Combine(folder,Path));
            if (!FileActions.Inside(result,folder)) throw new IOException("附件路径异常。");
            return result;
        }
    }

    internal static partial class NoteEditor
    {
        internal static Table MakeTable(int rows,int columns)
        {
            var table=new Table { CellSpacing=0,Margin=new Thickness(0,6,0,6) };
            var group=new TableRowGroup(); table.RowGroups.Add(group);
            for (int i=0;i<rows;i++) group.Rows.Add(NewRow(columns));
            return table;
        }
        static TableCell Cell()
        {
            return new TableCell(new Paragraph(new Run("")) { Margin=new Thickness(2) }) { BorderBrush=View.Brush("#9BAFC3"),BorderThickness=new Thickness(.5),Padding=new Thickness(4) };
        }
        static TableRow NewRow(int columns)
        {
            var row=new TableRow();
            for(int j=0;j<columns;j++) row.Cells.Add(Cell());
            return row;
        }
        static void GridAction(RichTextBox text,int action)
        {
            var p=text.CaretPosition.Paragraph;
            if (action==0)
            {
                var table=MakeTable(3,3);
                if (p!=null && p.Parent==text.Document) text.Document.Blocks.InsertAfter(p,table);
                else text.Document.Blocks.Add(table);
                text.Document.Blocks.InsertAfter(table,new Paragraph());
                text.CaretPosition=table.RowGroups[0].Rows[0].Cells[0].ContentStart.GetInsertionPosition(LogicalDirection.Forward);
                text.Focus(); return;
            }
            var cell=p==null ? null : p.Parent as TableCell;
            if (cell==null) { View.Notice("请先在表格单元格内放置光标。"); return; }
            var row=(TableRow)cell.Parent; var group=(TableRowGroup)row.Parent;
            int index=row.Cells.IndexOf(cell);
            if (action==1) group.Rows.Insert(group.Rows.IndexOf(row)+1,NewRow(row.Cells.Count));
            if (action==2 && group.Rows.Count>1) group.Rows.Remove(row);
            if (action==3 || action==4)
                foreach(var r in group.Rows)
                    if(action==3) r.Cells.Insert(index+1,Cell()); else if (r.Cells.Count>1 && r.Cells.Count>index) r.Cells.RemoveAt(index);
            if (action==5) text.Document.Blocks.Remove((Table)group.Parent);
        }
        static BitmapImage Thumbnail(string path,int width)
        {
            var bitmap=new BitmapImage();
            bitmap.BeginInit(); bitmap.CacheOption=BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth=width; bitmap.UriSource=new Uri(path); bitmap.EndInit(); bitmap.Freeze(); return bitmap;
        }
        internal static NoteAsset Attach(DeskPreferences p,string path,BitmapSource shot=null)
        {
            string name=shot==null ? Path.GetFileName(path) : "截图-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".png";
            if (shot==null && !File.Exists(path)) throw new IOException("附件已移动或无法读取。");
            var a=new NoteAsset { Name=name,Linked=p.LinksOnly && shot==null };
            if (a.Linked) a.Path=path;
            else {
                a.Path=Path.Combine(Guid.NewGuid().ToString("N"),name);
                var target=a.Location(p);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (shot!=null) {
                    var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(shot));
                    using (var stream=File.Open(target,FileMode.CreateNew)) png.Save(stream);
                }
                else File.Copy(path,target,false);
            }
            return a;
        }
        static void ShowAsset(DeskController c,Window owner,NoteAsset a,bool picture)
        {
            var path=a.Location(c.Pref);
            if (!File.Exists(path)) throw new IOException("原文件已移动或已删除。");
            if (!picture)
            {
                if (View.Confirm(owner,"使用系统应用打开这个附件？请仅打开可信文件。\n"+path,"打开附件","打开")) DeskItems.Open(new DeskItem { Path=path });
                return;
            }
            var w=DeskController.ServiceWindow(owner,a.Name,820,650);
            var view=new Image { Source=Thumbnail(path,1600),Stretch=Stretch.Uniform };
            w.Content=view; w.ShowDialog();
        }
        static void Export(Window owner,RichTextBox text,string name,int type)
        {
            if (type==2)
            {
                var printer=new PrintDialog();
                using(var server=new System.Printing.LocalPrintServer())
                {
                    var pdf=server.GetPrintQueues().FirstOrDefault(q=>q.Name.Equals("Microsoft Print to PDF",StringComparison.OrdinalIgnoreCase));
                    if (pdf==null) { View.Notice("请先在系统中启用 Microsoft Print to PDF。"); return; }
                    printer.PrintQueue=pdf;
                    var tmp=new NotePage(); Capture(text,tmp);
                    var doc=Document(tmp).Document;
                    doc.PageWidth=printer.PrintableAreaWidth; doc.PageHeight=printer.PrintableAreaHeight;
                    doc.PagePadding=new Thickness(40); doc.ColumnWidth=doc.PageWidth;
                    printer.PrintDocument(((IDocumentPaginatorSource)doc).DocumentPaginator,name);
                }
                return;
            }
            var dialog=new SaveFileDialog { Filter=type==0 ? "纯文本|*.txt" : "富文本|*.rtf",FileName=FileActions.LegalName(name) ? name : "便签" };
            if (dialog.ShowDialog(owner)!=true) return;
            var range=new TextRange(text.Document.ContentStart,text.Document.ContentEnd);
            if (type==0) File.WriteAllText(dialog.FileName,range.Text);
            else using(var stream=File.Create(dialog.FileName)) range.Save(stream,DataFormats.Rtf);
        }
        static void MoreTools(DeskController desk,Window dialog,DockPanel form,WrapPanel tools,RichTextBox text,NotePage draft,TextBox title,TextBox category,Action changed)
        {
            Action<string,Action> tool=(name,action)=>{
                var button=View.Button(name,null,()=>desk.FileTry(action),false,true);
                button.Padding=new Thickness(7,4,7,4); button.MinHeight=28; button.Margin=new Thickness(1);
                tools.Children.Add(button);
            };
            Action<string,string[],Action<int>> menu=(label,names,choice)=>{
                Button button=null;
                tool(label+" ▾",delegate {
                    var popup=new ContextMenu();
                    for(int i=0;i<names.Length;i++) {
                        int k=i;
                        View.Menu(popup,names[i],delegate { desk.FileTry(()=>choice(k)); });
                    }
                    View.Popup(button,popup);
                });
                button=(Button)tools.Children[tools.Children.Count-1];
            };
            menu("格式",new[]{"一级标题","二级标题","正文","背景高亮","取消高亮","左对齐","居中","右对齐","紧凑行距","宽松行距","引用段落","分割线"},i=>{
                text.Focus(); var s=text.Selection;
                if (i<3) {
                    s.ApplyPropertyValue(TextElement.FontSizeProperty,new double[]{24,19,15}[i]);
                    s.ApplyPropertyValue(TextElement.FontWeightProperty,i<2 ? FontWeights.Bold : FontWeights.Normal);
                }
                else if (i<=4) s.ApplyPropertyValue(TextElement.BackgroundProperty,i==3 ? Brushes.Gold : Brushes.Transparent);
                else if (i<=7) s.ApplyPropertyValue(Block.TextAlignmentProperty,new[]{TextAlignment.Left,TextAlignment.Center,TextAlignment.Right}[i-5]);
                else if (i<=9) s.ApplyPropertyValue(Block.LineHeightProperty,i==8 ? 20d : 32d);
                else if(i==10) { s.Text="❝ "+s.Text; if(text.CaretPosition.Paragraph!=null) text.CaretPosition.Paragraph.Margin=new Thickness(22,5,0,5); }
                else s.Text="\n─────────────────────────\n";
            });
            var fonts=new[]{"Microsoft YaHei UI","SimSun","KaiTi","Segoe UI","Consolas"};
            menu("字体",new[]{"微软雅黑","宋体","楷体","西文","等宽"},i=>text.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty,new FontFamily(fonts[i])));
            string[] sizes={"12","14","16","18","20","24","28","32","40"};
            menu("字号",sizes,i=>text.Selection.ApplyPropertyValue(TextElement.FontSizeProperty,Double.Parse(sizes[i])));
            menu("表格",new[]{"插入 3 × 3 表格","在下方插入行","删除本行","在右侧插入列","删除本列","删除表格"},i=>GridAction(text,i));
            tool("清单",delegate {
                var paragraph=text.CaretPosition.Paragraph;
                if (paragraph==null) return;
                var r=new TextRange(paragraph.ContentStart,paragraph.ContentEnd);
                r.Text=r.Text.StartsWith("☐ ") ? "☑ "+r.Text.Substring(2) : r.Text.StartsWith("☑ ") ? "☐ "+r.Text.Substring(2) : "☐ "+r.Text;
            });
            text.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e) {
                var pos=text.GetPositionFromPoint(e.GetPosition(text),true);
                if (pos==null || pos.Paragraph==null) return;
                var paragraph=pos.Paragraph;
                string line=new TextRange(paragraph.ContentStart,paragraph.ContentEnd).Text;
                if ((line.StartsWith("☐ ") || line.StartsWith("☑ ")) && new TextRange(paragraph.ContentStart,pos).Text.Length<2) {
                    var first=paragraph.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
                    new TextRange(first,first.GetPositionAtOffset(1)).Text=line[0]=='☐' ? "☑" : "☐"; e.Handled=true;
                }
            };
            tool("打开链接",delegate {
                var all=new TextRange(text.Document.ContentStart,text.Document.ContentEnd).Text;
                var urls=WebAddress.Matches(all).Cast<Match>().Select(m=>m.Value).Distinct().Take(50);
                var links=new ContextMenu();
                foreach(var url in urls) {
                    Uri uri;
                    if(Uri.TryCreate(url,UriKind.Absolute,out uri) && uri.UserInfo=="")
                        View.Menu(links,url,()=>desk.FileTry(()=>Process.Start(new ProcessStartInfo(url) { UseShellExecute=true })));
                }
                if(links.Items.Count==0) View.Notice("正文中未找到网址。"); else View.Popup(text,links);
            });
            var strip=new StackPanel { Orientation=Orientation.Horizontal };
            var files=View.Docked(form,new ScrollViewer { Content=strip,MaxHeight=152,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled },Dock.Bottom);
            Action render=null;
            render=delegate {
                strip.Children.Clear();
                files.Visibility=draft.Assets.Count==0 ? Visibility.Collapsed : Visibility.Visible;
                foreach(var a in draft.Assets) {
                    var card=new StackPanel { Width=Math.Max(102,a.Width),Margin=new Thickness(3),Cursor=Cursors.Hand };
                    string path=a.Location(desk.Pref);
                    bool picture=false;
                    var file=new FileInfo(path);
                    if (file.Exists && Regex.IsMatch(a.Name,@"\.(png|jpe?g|bmp|gif|webp)$",RegexOptions.IgnoreCase))
                        try {
                            card.Children.Add(new Image { Source=Thumbnail(path,Math.Max(96,a.Width)),Height=a.Width*.48,Stretch=Stretch.Uniform });
                            picture=true;
                        } catch(Exception) {}
                    if (!picture) card.Children.Add(View.Symbol("\uE8A5",32));
                    card.Children.Add(View.Text(a.Name,12,View.Ink,true));
                    card.Children.Add(View.Text((a.Linked ? "链接 · " : "")+(file.Exists ? Math.Ceiling(file.Length/1024d)+" KB" : "不可用"),11,View.Muted));
                    card.ToolTip=path+"\n双击打开，右键调整或移除";
                    card.MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e) { if(e.ClickCount==2) desk.FileTry(()=>ShowAsset(desk,dialog,a,picture)); };
                    var options=card.ContextMenu=new ContextMenu();
                    foreach(int width in new[]{96,150,200}) View.Menu(options,"宽度 "+width,delegate { a.Width=width; render(); changed(); });
                    if(picture) View.Menu(options,"插入正文",delegate { desk.FileTry(()=>InsertImage(text,Thumbnail(path,480),240)); });
                    View.Menu(options,"移除附件",delegate { draft.Assets.Remove(a); render(); changed(); });
                    strip.Children.Add(card);
                }
            };
            render();
            // 仅清理本次会话新建且未提交的副本，历史版本和外部链接都不触碰。
            var created=new List<NoteAsset>();
            Action<NoteAsset> append=a=>{
                draft.Assets.Add(a); changed();
                if(a.Linked) return;
                created.Add(a);
                if(Regex.IsMatch(a.Name,@"\.(png|jpe?g|bmp|gif|webp)$",RegexOptions.IgnoreCase)) {
                    try { InsertImage(text,Thumbnail(a.Location(desk.Pref),480),240); }
                    catch(Exception) { View.Notice("正文无法预览此图片，已保留为附件。"); }
                }
            };
            dialog.Closed+=delegate {
                foreach(var a in created) {
                    if(dialog.Tag==draft && draft.Assets.Contains(a)) continue;
                    try {
                        var target=a.Location(desk.Pref);
                        File.Delete(target); Directory.Delete(Path.GetDirectoryName(target),false);
                    } catch(IOException) {} catch(UnauthorizedAccessException) {}
                }
            };
            Action<string[]> import=paths=>desk.FileTry(delegate {
                foreach(string path in paths) append(Attach(desk.Pref,path));
                render();
            });
            tool("图片与附件",delegate {
                var picker=new OpenFileDialog { Multiselect=true }; if (picker.ShowDialog(dialog)==true) import(picker.FileNames);
            });
            text.AllowDrop=true;
            text.PreviewDragOver+=delegate(object sender,DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop,false)) { e.Effects=DragDropEffects.Copy; e.Handled=true; } };
            text.PreviewDrop+=delegate(object sender,DragEventArgs e) {
                if(!e.Data.GetDataPresent(DataFormats.FileDrop,false)) return;
                e.Handled=true; e.Effects=DragDropEffects.None; var paths=e.Data.GetData(DataFormats.FileDrop,false) as string[];
                if (paths!=null) { var p=text.GetPositionFromPoint(e.GetPosition(text),true); if(p!=null) text.CaretPosition=p; import(paths); e.Effects=DragDropEffects.Copy; }
            };
            text.PreviewKeyDown+=delegate(object sender,KeyEventArgs e) {
                if (e.Key!=Key.V || Keyboard.Modifiers!=ModifierKeys.Control) return;
                desk.FileTry(delegate {
                    if (Clipboard.ContainsImage()) { e.Handled=true; append(Attach(desk.Pref,null,Clipboard.GetImage())); render(); }
                    else if (Clipboard.ContainsFileDropList()) { e.Handled=true; import(Clipboard.GetFileDropList().Cast<string>().ToArray()); }
                });
            };
            tool("历史记录",delegate {
                var list=new ContextMenu();
                foreach(var entry in draft.History) {
                    string label=new DateTime(entry.Taken,DateTimeKind.Utc).ToLocalTime().ToString("M/d HH:mm:ss")+" · "+entry.Title+" "+entry.Body.Replace("\n"," ").Replace("\r","");
                    View.Menu(list,label.Substring(0,Math.Min(45,label.Length)),delegate {
                        if (!View.Confirm(dialog,"替换当前编辑内容？保存后生效。","恢复历史记录","恢复")) return;
                        var page=new NotePage { Body=entry.Body,Format=entry.Format };
                        var old=Document(page);
                        var doc=old.Document; old.Document=new FlowDocument(); text.Document=doc;
                        title.Text=entry.Title; category.Text=entry.Category; draft.Assets=entry.Assets.Select(a=>a.Copy()).ToList(); render(); changed();
                    });
                }
                if (list.Items.Count==0) View.Menu(list,"暂无历史记录",null);
                View.Popup(text,list);
            });
            menu("导出正文",new[]{"纯文本","富文本","打印为 PDF"},i=>Export(dialog,text,title.Text=="" ? "便签" : title.Text,i));
        }
    }
}

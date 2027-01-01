using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32.SafeHandles;

namespace LingxiDesk
{
    // 仅在当前会话记录可无覆盖恢复的同卷文件移动，不把磁盘操作并入布局撤销。
    internal sealed class MoveHistory
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Info
        {
            public uint Attributes,CreatedLow,CreatedHigh,AccessLow,AccessHigh,WriteLow,WriteHigh,Volume,High,Low,Links,IdHigh,IdLow;
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out Info info);
        internal readonly string Source,Target;
        readonly string identity;
        MoveHistory(string from,string to,string token) { Source=from; Target=to; identity=token; }
        static string Token(string path)
        {
            try {
                if (!File.Exists(path) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) return null;
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                    Info i;
                    if(!GetFileInformationByHandle(stream.SafeFileHandle,out i) || i.Links!=1 || (i.IdHigh==0 && i.IdLow==0)) return null;
                    return String.Join("/",i.Volume,i.IdHigh,i.IdLow,i.CreatedHigh,i.CreatedLow,i.WriteHigh,i.WriteLow,i.High,i.Low);
                }
            } catch (Exception) { return null; }
        }
        internal static MoveHistory Remember(string from,string to)
        {
            if (!FileActions.Equal(Path.GetPathRoot(from),Path.GetPathRoot(to)) || from.StartsWith(@"\\") || FileActions.Exists(to)) return null;
            var id=Token(from);
            return id==null ? null : new MoveHistory(from,to,id);
        }
        internal bool CanRestore()
        {
            return !FileActions.Exists(Source) && Directory.Exists(Path.GetDirectoryName(Source)) && Token(Target)==identity;
        }
        internal void Restore()
        {
            if (!CanRestore()) throw new IOException("原路径已占用或文件已更改，未移动此文件。");
            File.Move(Target,Source);
        }
    }

    internal sealed partial class DeskController
    {
        readonly List<MoveHistory> lastMove=new List<MoveHistory>();
        void UndoFileMenu(ContextMenu menu,Window owner)
        {
            if (lastMove.Count==0) return;
            var batch=lastMove.ToArray();
            View.Menu(menu,"撤销上次文件移动…",delegate {
                if(!batch.SequenceEqual(lastMove)) { View.Notice("记录已更新，请重新打开菜单。"); return; }
                string summary=String.Join("\n",batch.Take(4).Select(m=>m.Target+" → "+m.Source));
                if (!View.Confirm(owner,"恢复上次移动的 "+batch.Length+" 个文件？已更改或路径冲突的项目会跳过。\n"+summary,"撤销文件移动","恢复")) return;
                int skipped=0;
                foreach(var m in batch)
                {
                    try { m.Restore(); lastMove.Remove(m); }
                    catch(IOException) { skipped++; } catch(UnauthorizedAccessException) { skipped++; }
                }
                Read(true);
                if (skipped!=0) View.Notice("有 "+skipped+" 个文件无法安全恢复，已保留在原处。");
            });
        }
        void FileBar(ContextMenu menu,Zone z,Window owner,string[] paths,string to)
        {
            var row=View.Row();
            var host=View.Menu(menu,"",null);
            host.StaysOpenOnClick=true;
            host.Header=row; host.Padding=new Thickness(0,3,0,3);
            menu.Items.Remove(host); menu.Items.Insert(0,host);
            Action<string,string,string,Action> tool=(icon,name,keys,action)=>{
                var button=View.Tool(icon,name+"  "+keys,delegate { menu.IsOpen=false; FileTry(action); });
                var content=new StackPanel();
                var symbol=View.Symbol(icon,16,View.Ink); symbol.HorizontalAlignment=HorizontalAlignment.Center; symbol.Foreground=menu.Foreground;
                var text=View.Text(name,11,View.Ink); text.Foreground=menu.Foreground; text.HorizontalAlignment=HorizontalAlignment.Center;
                content.Children.Add(symbol); content.Children.Add(text);
                button.Width=name.Length>2 ? 52 : 42; button.Height=48; button.Padding=new Thickness(2); button.Content=content; row.Children.Add(button);
            };
            tool("\uE8C6","剪切","Ctrl+X",()=>CopyFiles(paths,true));
            tool("\uE8C8","复制","Ctrl+C",()=>CopyFiles(paths,false));
            tool("\uE77F","粘贴","Ctrl+V",()=>PasteTo(z,owner,to));
            if(paths.Length==1) tool("\uE8AC","重命名","F2",()=>ChangeName(paths[0],owner));
            tool("\uE74D","删除","Delete",()=>DeleteFiles(paths,owner));
        }
    }
}

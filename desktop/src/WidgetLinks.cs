using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Xml;

namespace LingxiDesk
{
    internal sealed partial class DeskController
    {
        // 点选目标后才写到本机。传递的内容和提醒都不经剪贴板或网络。
        internal void ShareText(FrameworkElement anchor,string text,bool todoOnly=false,bool fromService=false)
        {
            if (String.IsNullOrWhiteSpace(text)) return;
            var menu=new ContextMenu();
            View.Menu(menu,"保存到本机组件",null).IsEnabled=false;
            foreach (string kind in todoOnly ? new [] { "todo" } : new [] { "note","todo" })
            {
                string type=kind;
                menu.Items.Add(new Separator());
                foreach (var entry in Model.Widgets.Where(w=>w.Kind==type && !w.Archived))
                {
                    var dest=entry;
                    View.Menu(menu,(type=="todo" ? "添加待办到「" : "追加到「")+dest.Title+"」",
                        delegate { TransferText(text,type,dest); });
                }
                View.Menu(menu,type=="todo" ? "新建待办清单并添加" : "新建便签并写入",delegate {
                    TransferText(text,type,null);
                });
            }
            if (fromService)
            {
                // 登录身份改变后，已展开的菜单也不得继续保存旧会话的内容。
                if (!Lingxi.Connected) return;
                Action dismiss=delegate { menu.IsOpen=false; };
                Lingxi.Changed+=dismiss;
                menu.Closed+=delegate { Lingxi.Changed-=dismiss; };
            }
            View.Popup(anchor,menu);
        }

        internal void TransferText(string text,string kind,Zone dest)
        {
            if (String.IsNullOrWhiteSpace(text) || (kind!="note" && kind!="todo") ||
                (dest!=null && (dest.Kind!=kind || dest.Archived || !Model.Widgets.Contains(dest)))) return;
            string value=text.Trim();
            try { XmlConvert.VerifyXmlChars(value); }
            catch (XmlException) { View.Notice("文字中有无法保存的字符，请重新选择。"); return; }
            bool create=dest==null;
            if (create) { Remember(); dest=Model.AddWidget(kind); }
            if (kind=="note")
            {
                var page=Page(dest);
                if (!String.IsNullOrEmpty(page.Format)) { page=new NotePage(); dest.Notes.Insert(0,page); dest.ChoosePage(page); }
                string before=page.Body ?? "";
                page.Body=before+(before.Length>0 && !before.EndsWith("\n") ? Environment.NewLine : "")+value;
                SavePage(dest,page);
            }
            else dest.Tasks.Add(new DeskTask { Text=value });
            Publish(null); dest.ContentRevision++;
            Model.BringForward(dest);
            dest.Fold=false;
            Save(); Update();
            if (create && Home.IsVisible && Home.WidgetsPage) Home.ScrollLast();
            if (String.IsNullOrEmpty(LastMessage)) Home.Status("已保存到「"+dest.Title+"」。");
        }
    }
}

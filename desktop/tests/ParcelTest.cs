using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace LingxiDesk
{
    internal static class ParcelTest
    {
        static void Check(bool value,string label)
        {
            if (!value) throw new InvalidOperationException("快递组件测试失败，"+label);
        }

        static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach (var item in Visuals<T>(VisualTreeHelper.GetChild(root,i))) yield return item;
        }

        static void Click(FrameworkElement root,string name)
        {
            var button=Visuals<Button>(root).FirstOrDefault(x=>AutomationProperties.GetName(x)==name);
            Check(button!=null && button.IsEnabled,"按钮缺失或被禁用 "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Reflow(root);
        }

        static void Reflow(FrameworkElement root)
        {
            root.Measure(new Size(272,202));
            root.Arrange(new Rect(0,0,272,202));
            root.UpdateLayout();
        }

        static void CheckedLookup()
        {
            const string number="SF0000001234";
            foreach (string carrier in ParcelItem.Sites.Keys)
            {
                string copied=null,opened=null;
                var item=new ParcelItem { Number=number,Carrier=carrier,Note="样例备注" };
                item.Lookup(n=>copied=n,url=>opened=url);
                var uri=new Uri(opened);
                Check(copied==number && uri.Scheme=="https" && uri.UserInfo=="" &&
                    opened==ParcelItem.Sites[carrier] && !opened.Contains(number) && !opened.Contains(item.Note),
                    "没有正确隔离单号和官网地址");
                Check(!item.Reminder.Contains(number) && !item.Reminder.Contains(item.Note) &&
                    item.Reminder.Contains("1234"),"取件待办包含多余信息");
                bool started=false;
                item.Lookup(delegate { throw new IOException(); },delegate { started=true; });
                Check(!started,"复制失败仍跳转");
                Check(item.Lookup(delegate {},delegate { throw new IOException(); }).Contains("未能打开"),"未提示打开失败");
            }
            bool invoked=false;
            new ParcelItem { Carrier="https://invalid.invalid/",Number=number }.Lookup(delegate { invoked=true; },delegate { invoked=true; });
            Check(!invoked,"公司字段可以充当自定义网址");
        }

        internal static void Run(string output,string path)
        {
            CheckedLookup();
            ParcelItem.Validate(null);
            ParcelItem.Validate(new List<ParcelItem>());
            var folder=Path.Combine(path,"快递清单");
            using (var c=new DeskController(folder,path))
            {
                var z=c.Model.AddWidget("parcel");
                var another=c.Model.AddWidget("parcel");
                var list=z.Parcels;
                const string number="SF0000001234";
                foreach (var invalid in new [] { "", "123", "123456 123456", "A#123456", "123456?网址", new string('9',41) })
                    Check(ParcelItem.Store(list,null,"",invalid,"")!=null,"未拦截错误格式");
                Check(ParcelItem.Store(list,null,"",number,"错误\u0001备注")!=null && list.Count==0,"无效备注");
                string task=null;
                var card=(ParcelCard)ParcelCard.Build(c,z,false,s=>task=s);
                Reflow(card);
                Click(card,"＋ 添加");
                var fields=Visuals<TextBox>(card).ToList();
                fields.First().Text=number;
                fields.Last().Text="样品";
                Click(card,"保存运单");
                Check(another.Parcels.Count==0 && list.Single().Number==number && list.Single().Note=="样品","多实例录入");
                var entry=list.Single();
                Check(ParcelItem.Store(list,entry,"顺丰速运",number,"合同原件")==null,"编辑");
                Check(ParcelItem.Store(list,null,"顺丰速运",number.ToLowerInvariant(),"")!=null,"重复单号");
                var menu=card.Options(entry,new TextBlock());
                Action<string> select=label=>menu.Items.OfType<MenuItem>().Single(x=>(string)x.Header==label)
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                select("生成取件待办");
                Check(task==entry.Reminder,"取件待办联动");
                select("归档运单");
                Check(entry.Archived && ParcelItem.Store(list,null,"",number,"").Contains("归档"),"归档");
                Reflow(card);
                Click(card,"已归档 1");
                menu=card.Options(entry,new TextBlock());
                select("恢复关注");
                Check(!entry.Archived,"恢复关注");
                Reflow(card);
                Click(card,"关注中 1");
                Check(ParcelItem.Store(list,null,"中通快递","0000056789","显示器支架")==null &&
                    ParcelItem.Store(list,null,"京东物流","JD0000098765","新书")==null,"多单号录入");
                card=(ParcelCard)ParcelCard.Build(c,z,false,s=>task=s);
                var frame=new Border { Child=card,Background=View.Brush(View.Tints[z.Tint]),Padding=new Thickness(1) };
                LayoutTest.Render(frame,272,202,Path.Combine(output,"快递查询小尺寸.png"));
                Check(Visuals<Button>(card).Count(b=>AutomationProperties.GetName(b)=="复制查件")==3 &&
                    Visuals<TextBlock>(card).All(x=>!x.Text.Contains(number)),"查询入口或单号脱敏");
                LayoutTest.Render(ZoneCard.Build(c,z,null),370,340,Path.Combine(output,"快递查询预览.png"));
                var old=c.Model.Copy();
                entry.Archived=true;
                Check(!old.Widgets[0].Parcels.Last().Archived,"撤销快照没有独立复制");
                old.KeepContent(c.Model);
                Check(old.Widgets[0].Parcels.Last().Archived,"撤销覆盖了归档状态");
                var empty=new Layout();
                empty.KeepContent(c.Model);
                Check(empty.Widgets.Single().Archived && empty.Widgets.Single().Parcels.Count==3,"撤销添加导致记录丢失");
                var store=new LayoutFile(folder);
                store.Save(c.Model);
                string message;
                var saved=store.Load(out message).Widgets[0].Parcels;
                Check(message=="" && saved.Count==3 && saved.Last().Archived && saved.Last().Note=="合同原件" &&
                    saved.Last().Number==number && saved[1].Number=="0000056789","重启丢失归档或前导零");
            }
            Console.WriteLine("通过：快递录入与去重、脱敏、固定官网、取件待办、归档恢复、撤销与多实例隔离。");
        }
    }
}

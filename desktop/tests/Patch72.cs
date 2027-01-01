using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;
using System.Text;
using System.Net;
using System.Net.Http;
using System.Web.Script.Serialization;

namespace LingxiDesk
{
    internal static class Patch72
    {
        static void Check(bool ok,string msg) { if (!ok) throw new InvalidOperationException("新版本验证失败，"+msg); }
        sealed class Mock:HttpMessageHandler
        {
            internal bool NoLocal;
            internal int Calls;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken cancel)
            {
                object data=new { ok=true };
                switch(req.RequestUri.AbsolutePath) {
                    case "/health": data=new { status="ok",version="4.1.2",model_ready=true,pid=99 }; break;
                    case "/api/auth/status": data=new { user=(object)null,need_bootstrap=false }; break;
                    case "/api/search": data=new { results=new object[0] }; break;
                    case "/api/chat2/models": data=new { local=new { available=!NoLocal,current="localtest" },models=new[]{new {kind="api",id="api:0",label="外部模型"}} }; break;
                    case "/api/chat2/conversations": data=new { id=9 }; break;
                    case "/api/chat2/conversations/9/stream":
                        Calls++;
                        string body=await req.Content.ReadAsStringAsync();
                        Check(body.Contains("local:localtest") && !body.Contains("私密便签") && body.Contains("\"web\":false") && body.Contains("\"kb\":false"),"辅助请求范围");
                        string piece=new JavaScriptSerializer().Serialize(new {delta="[{\"title\":\"开会\",\"time\":\"明天下午三点\"}]"});
                        return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent("data: "+piece+"\n\ndata: {\"done\":true}\n\n",Encoding.UTF8,"text/event-stream") };
                    default: throw new InvalidOperationException(req.RequestUri.AbsolutePath);
                }
                return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent(new JavaScriptSerializer().Serialize(data),Encoding.UTF8,"application/json") };
            }
        }
        internal static void AlarmTest()
        {
            string exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
            string suffix=".Test."+Guid.NewGuid().ToString("N");
            var before=DateTime.UtcNow;
            try {
                ReminderJob.Configure(exe,DateTime.Now.AddHours(1),suffix);
                ReminderJob.Configure(exe,DateTime.Now.AddSeconds(6),suffix);
                for(int i=0;i<80 && File.GetLastWriteTimeUtc(exe+".fired")<before;i++) Thread.Sleep(500);
                Check(File.GetLastWriteTimeUtc(exe+".fired")>=before,"系统任务未执行");
            }
            finally { ReminderJob.Configure(exe,null,suffix); }
            Console.WriteLine("通过：隔离系统任务的注册、改期、定时唤起和清理。");
        }
        internal static void Run(string output,string dir)
        {
            var temp=Directory.CreateDirectory(Path.Combine(dir,"文件与日程")).FullName;
            var desktop=Directory.CreateDirectory(Path.Combine(temp,"桌面")).FullName;
            var folder=Directory.CreateDirectory(Path.Combine(temp,"用户")).FullName;
            var dest=Directory.CreateDirectory(Path.Combine(desktop,"文件夹")).FullName;
            var a=Path.Combine(desktop,"文档.txt"); File.WriteAllText(a,"桌面测试");
            var b=Path.Combine(desktop,"第二份.txt"); File.WriteAllText(b,"另一份");
            var list=new[]{a,b};
            Check(DeskController.Effect(list,dest,0,DragDropEffects.All,false,0)==DragDropEffects.Move,"同盘移动");
            Check(DeskController.Effect(list,dest,DragDropKeyStates.ControlKey,DragDropEffects.All,false,0)==DragDropEffects.Copy,"复制");
            Check(DeskController.Effect(list,dest,0,DragDropEffects.Link,true,0)==DragDropEffects.Link,"默认快捷方式");
            Check(DeskController.Effect(new[]{dest},Path.Combine(dest,"内层"),0,DragDropEffects.All,false,0)==0,"递归移动");
            var mock=new Mock();
            var client=new LingxiClient(()=>mock);
            using(var c=new DeskController(folder,desktop,client))
            {
                c.Accept(DeskItems.Read(desktop),true);
                var items=c.Items.Values.Where(x=>list.Contains(x.Path)).ToList();
                var z=c.Model.Find(c.Model.For(items[0].Id));
                foreach(var entry in items) c.Pick(entry.Id,z,true,false);
                var payload=c.DragPayload(items[0].Id);
                Check(((string[])payload.GetData(DataFormats.FileDrop,false)).Length==2 && payload.GetDataPresent(ZoneCard.Transfer),"多选文件标准拖放格式");
                Acceptance72.Drop(payload,temp);
                var options=c.ItemOptions(items[0],z,null);
                Check(options.Items.OfType<MenuItem>().Any(i=>i.Header is StackPanel || i.Header.ToString()=="剪切"),"批量右键");
                options.Measure(new Size(410,710));
                LayoutTest.Render(options,Math.Max(290,(int)Math.Ceiling(options.DesiredSize.Width)),(int)Math.Ceiling(options.DesiredSize.Height),Path.Combine(output,"新版右键菜单.png"));
                var zip=Path.Combine(temp,"两份.zip"); FileActions.Archive(list,zip,false);
                var unpack=Path.Combine(temp,"还原"); FileActions.Archive(new[]{zip},unpack,true);
                Check(File.ReadAllText(Path.Combine(unpack,"文档.txt"))=="桌面测试","解压");
                var link=Path.Combine(temp,"目录.lnk");
                FileActions.Shortcut(dest,link);
                Check(FileActions.Equal(FileActions.Target(link),dest),"快捷方式指向错误");
                var book=c.Model.AddWidget("note"); var page=c.Page(book);
                page.Body=book.Text="私密便签"; page.Checkpoint(true);
                page.Assets.Add(NoteEditor.Attach(c.Pref,a));
                var text=NoteEditor.Document(page);
                var table=NoteEditor.MakeTable(3,3);
                table.RowGroups[0].Rows[0].Cells[0].Blocks.Add(new Paragraph(new Run("周报")));
                text.Document.Blocks.Add(table);
                NoteEditor.Capture(text,page); book.Text=page.Body;
                Check(NoteEditor.Document(page).Document.Blocks.OfType<Table>().Any(),"表格富文本重载");
                var picture=new NotePage { Body="图文测试" };
                var edit=NoteEditor.Document(picture);
                var pixels=System.Windows.Media.Imaging.BitmapSource.Create(3,3,96,96,PixelFormats.Bgra32,null,new byte[36],12);
                NoteEditor.InsertImage(edit,pixels,160);
                NoteEditor.Capture(edit,picture);
                var embedded=NoteEditor.FirstPicture(NoteEditor.Document(picture).Document);
                Check(embedded!=null && embedded.Source!=null,"正文图片重载");
                Check(NoteEditor.LinkUnder("到 https://example.com 看",6)!=null && NoteEditor.LinkUnder("https://a@b.com",3)==null,"网址识别");
                var editor=NoteEditor.Editor(null,page,c);
                var content=(FrameworkElement)editor.Content; editor.Content=null;
                LayoutTest.Render(new Border { Background=Fluent.Paper,Child=content },745,638,Path.Combine(output,"新版便签编辑.png"));
                editor.Close();
                var now=new DateTime(2027,1,1,9,0,0);
                Func<string,DeskTask> read=s=>DeskController.Natural(s,now,c.Pref);
                var t=read("下周五下午三点开会，提前半小时提醒");
                Check(t.When==new DateTime(2027,1,8,15,0,0) && t.Text=="开会" && t.Alarm==t.When.AddMinutes(-30).Ticks,"下周及提前提醒 "+t.Text);
                Check(read("30分钟后提醒我取快递").When==now.AddMinutes(30),"分钟提醒");
                Check(read("每天三点录音").When==now.Date.AddDays(1).AddHours(3),"已过的每天时刻");
                Check(read("下个月底交报告").When==new DateTime(2027,2,28),"下月底");
                Check(read("每周一、三、五运动").Days=="一三五","不连续星期");
                Check(read("清理床底").Due==0,"错误识别月底");
                var range=read("后天下午两点到四点开会");
                Check(range.Start==now.AddDays(2).AddHours(5).Ticks && range.Due==now.AddDays(2).AddHours(7).Ticks,"时间段");
                Check(read("每周一三五晚上七点健身").Days=="一三五","多个星期");
                Check(read("每隔三天浇花").Every==3,"重复间隔");
                Check(PlanRules.Next(read("每个月最后一天交房租"),new DateTime(2028,1,31))==new DateTime(2028,2,29),"闰年月底");
                Check(read("下个月最后一个工作日提交材料").When==new DateTime(2027,2,26),"下月最后工作日");
                var interval=read("从下周开始每隔两周的周五下午进行项目复盘");
                Check(interval.When==new DateTime(2027,1,8,14,0,0) && interval.Every==2 && interval.Days=="五","隔周复盘 "+interval.Text+" "+interval.When);
                var series=read("每周一三五晚上七点健身"); series.Remaining=2;
                var next=PlanRules.Following(series,now);
                Check(next.When.DayOfWeek==DayOfWeek.Monday && PlanRules.Following(next,now)==null,"重复终止");
                var todo=c.Model.AddWidget("todo");
                var meeting=read("明天上午十点项目会议");
                todo.Tasks.Add(meeting);
                var prep=c.ResolvePlan("明天开会之前记得把材料准备好",now);
                Check(prep.When==now.AddDays(1).AddMinutes(45) && prep.Text=="材料准备好","会议关联");
                todo.Tasks.Add(read("明天十六点部门例会"));
                Check(c.ResolvePlan("明天开会前准备材料",now).Due==0,"会议歧义保护");
                todo.Tasks.Clear();
                var cal=c.Model.AddWidget("calendar"); cal.FollowAgenda=true;
                var holidays=new AgendaData();
                holidays.Events.Add(new AgendaEvent { Title="劳动节放假",Kind="off",Start=new DateTime(2027,5,1),Length=TimeSpan.FromDays(5),AllDay=true });
                c.Calendars[cal.Key]=holidays;
                Check(c.ResolvePlan("五一假期结束后的第一个工作日提交材料",now).When==new DateTime(2027,5,6),"假期后首工作日");
                cal.FollowAgenda=false;
                Check(c.ResolvePlan("五一假期结束后的第一个工作日提交材料",now).Due==0,"没有假期数据不猜日期");
                var main=new DeskTask { Text="准备答辩" }; todo.Tasks.Add(main);
                var task=main;
                for(int i=1;i<=5;i++)
                {
                    var child=new DeskTask { Text="子任务 "+i }; todo.Tasks.Add(child);
                    Check(PlanRules.Reparent(todo,child,task,false)==(i<5),"层级限制");
                    if(i<5) task=child;
                }
                Check(!PlanRules.Reparent(todo,main,task,false),"循环引用");
                var date=DateTime.Today;
                c.PlaceTime(main,date.AddHours(9),date.AddHours(11));
                Check(main.Event && main.Start==date.AddHours(9).Ticks,"日程改时");
                var other=todo.Tasks.Last(); c.PlaceTime(other,date.AddHours(10),date.AddHours(11.5));
                var board=new TimeBoard(c,date,"周");
                board.Window.Content=null;
                LayoutTest.Render(new Border { Background=Fluent.Paper,Child=board.Root },1070,920,Path.Combine(output,"日历时间轴.png"));
                board.Window.Close();
                var view=new TaskView(c,todo);
                LayoutTest.Render(new Border { Background=Fluent.Card,Child=view.Root },345,365,Path.Combine(output,"多级待办.png"));
                LayoutTest.Render(c.Home.SettingsContent(null,7),790,545,Path.Combine(output,"文件操作.png"));
                LayoutTest.Render(c.Home.SettingsContent(null,8),790,545,Path.Combine(output,"便签与日程.png"));
                Task.Run(async delegate {
                    await client.ConnectAsync("https://assistant.invalid","","",CancellationToken.None);
                    var answer=await c.AskPlans("明天开会",false,CancellationToken.None);
                    Check(answer.Single().Text=="开会" && answer[0].When.Hour==15,"辅助模型输出");
                    c.IndependentParser=(input,sub,key,ct)=>Task.FromResult("[{\"title\":\"写周报\",\"time\":\"明天上午九点\"}]");
                    var alt=await c.AskPlans("预留解析接口",false,CancellationToken.None);
                    Check(alt[0].When.Hour==9 && mock.Calls==1,"预留解析接口校验");
                    c.IndependentParser=null;
                    mock.NoLocal=true;
                    bool failed=false;
                    try { await c.AskPlans("不得外发",false,CancellationToken.None); } catch(InvalidOperationException) { failed=true; }
                    Check(failed && mock.Calls==1,"不能回退至外部模型");
                }).GetAwaiter().GetResult();
                Check(todo.Tasks.Count==6,"辅助识别未经确认写入");
                var oldTask=new DeskTask { Text="旧的重复事项",Repeat="每天",Due=DateTime.Today.AddYears(-1).Ticks };
                todo.Tasks.Add(oldTask); c.AdvanceSeries(DateTime.Now); c.AdvanceSeries(DateTime.Now);
                Check(todo.Tasks.Count==9 && todo.Tasks.Last().When==DateTime.Today.AddDays(1),"重复事项补齐和去重");
            }
            string layout=Path.Combine(folder,"layout.xml"),database=Path.Combine(folder,"planner.db");
            string old=File.ReadAllText(layout).Replace("<EnhancedPlanner>true</EnhancedPlanner>","");
            File.WriteAllText(layout,old);
            var original=File.ReadAllBytes(database);
            using(var c=new DeskController(folder,desktop))
            {
                string saved=Path.Combine(folder,"升级前-0.7.1");
                Check(File.ReadAllText(Path.Combine(saved,"layout.xml"))==old && File.ReadAllBytes(Path.Combine(saved,"planner.db")).SequenceEqual(original),"旧数据成对备份");
                var page=c.Page(c.Books("note").Single());
                Check(page.History.Single().Body=="私密便签" && File.ReadAllText(page.Assets[0].Location(c.Pref))=="桌面测试","附件和历史");
                Check(PlanRules.Depth(c.Books("todo").Single(),c.Plans().ElementAt(4))==4,"层级持久化");
            }
            Check(FileActions.Run(null,2,list,dest) && File.Exists(Path.Combine(dest,"第二份.txt")) && File.Exists(Path.Combine(dest,"文档.txt")),"系统批量复制");
            var moved=Directory.CreateDirectory(Path.Combine(temp,"移入")).FullName;
            var undo=MoveHistory.Remember(Path.Combine(dest,"第二份.txt"),Path.Combine(moved,"第二份.txt"));
            Check(FileActions.Run(null,1,new[]{Path.Combine(dest,"第二份.txt")},moved) && File.Exists(Path.Combine(moved,"第二份.txt")) && File.Exists(b),"隔离文件移动");
            Check(undo!=null && undo.CanRestore(),"记录文件身份");
            File.WriteAllText(undo.Source,"同名文件");
            Check(!undo.CanRestore(),"撤销不能覆盖同名文件");
            File.Move(undo.Source,Path.Combine(temp,"冲突测试.txt"));
            undo.Restore(); Check(File.ReadAllText(undo.Source)=="另一份","撤销同盘移动");
            Check(FileDrops.InCenter(.5,.4) && !FileDrops.InCenter(.04,.5) && !FileDrops.InCenter(.5,.95),"投放区域");
            Acceptance72.Run(temp);
            Console.WriteLine("通过：标准多选拖放、系统复制移动、文件夹链接、压缩解压、时间解析与提醒、五级任务、重复截止、日历时间轴、表格附件及历史、模拟模型流和禁止外部回退。");
        }
    }
}

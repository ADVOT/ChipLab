using System.Text.Json;
using System.Windows.Automation;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    RenderTargetBitmap JourneyPicture(string folder,string name){
        double scale=VisualTreeHelper.GetDpi(content).DpiScaleX;
        var pic=new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth*scale),
            (int)Math.Ceiling(content.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        pic.Render(content);var file=new PngBitmapEncoder();
        file.Frames.Add(BitmapFrame.Create(pic));
        using var output=File.Create(Path.Combine(folder,name+".png"));file.Save(output);return pic;
    }
    void PressJourney(DependencyObject root,string key){
        var b=LiveWidgets<Button>(root).SingleOrDefault(p=>AutomationProperties.GetAutomationId(p)==key);
        if(b==null||!b.IsVisible||!b.IsEnabled)throw new InvalidDataException("Button unavailable "+key);
        var r=OnScreen(b,new Rect(b.RenderSize));
        ExpectJourney(!r.IsEmpty&&r.Width>=b.ActualWidth-1&&r.Height>=b.ActualHeight-1&&
            ProbeGuide(key,ChartCenter(r))==key,"covered "+key);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    async Task ReviewFirstWrite(string folder,Func<Func<bool>,string,Task> wait){
        var before=(C,F.Revision,C.Retired,C.Cycle,F.High,F.Pc,program);
        var checks=new List<string>();var log=new List<object>();
        void Check(bool ok,string note){
            if(!ok)FrameHost.Current.JourneyPicture(folder,"unexpected");
            ExpectJourney(ok,note);checks.Add(note);
        }
        BeginPractice(0,7);
        var w=FrameHost.Practice??throw new InvalidOperationException("Missing tutorial");
        var t=w.training!;
        await wait(()=>!t.Busy,"first exercise");
        t.Timer.Stop(); // manually pace guide cards, leaving the real camera and draws running
        var cpu=w.C;var initial=w.F.Revision;var image=w.program;
        async Task Settle(){
            await w.SettleTutor();w.CheckPracticeStep();w.FrameTutorTarget(t);await w.SettleTutor();
            Check(w.C==cpu&&w.program==image&&Window.GetWindow(w)==FrameHost&&FrameHost.Current==w&&
                Application.Current.Windows.Count==1&&t.Alert=="","same program, clock owner and native window");
        }
        async Task Snap(string name){
            await Settle();await Task.Delay(185);var s=w.storage;var m=w.quad!.Inside;
            var load=s!=null?w.StorageWord(s,m):w.WriteSource(10,0);
            if(s!=null)Check(w.volume is {Ready:true}&&w.volumeProblem==null&&w.HasVolume,"3D microscope actually rendered");
            var pair=s==null?null:ReadOutput(m,s);
            var heading=s!=null?await w.CheckSampleHeading(Check):null;
            log.Add(new{name,heading,w.C.Cycle,w.C.Retired,w.F.High,w.F.Revision,scope=w.C.Scope,t.Lesson,t.Step,t.Matched,
                detour=t.Detour!=null,instruction=load,bit=s?.Bit.Lane,reg=w.F.Gpr(10),D=s?.Value(s.Net.D),
                Q=s?.Value(s.Net.Q),compareOld=s?.CompareOld,selected=m.DeviceId,device=m.Chip?.Name,word=load?.Word,
                gate=pair?.Gate,driver=pair?.Driver,reading=pair?.Reading(),zoom=w.volume?.Camera.Span,
                progress=w.Progress.Lesson,index=w.Progress.Step,seen=w.Seen(0),other=w.Seen(9)});
            w.JourneyPicture(folder,name);
        }
        void Action(string key)=>w.PressJourney(key=="write"?t.Choices:t.Bar,"coach-"+key);
        async Task Tap(string key){
            await Settle();
            var rect=w.TutorBounds(key);
            Check(!t.Matched&&w.TaskHere.Target==key&&t.Spot.Visible&&!rect.IsEmpty&&!t.Spot.Placement.IntersectsWith(rect)&&
                w.PracticePointAllowed(t,ChartCenter(rect))&&w.ProbeGuide(key,ChartCenter(rect))==key,"real guide and hit "+key);
            if(key.StartsWith("stage"))w.stageStrip.Zones.Single(p=>p.Key==key).Action();
            else w.ContinuityClick(key);
            await wait(()=>w.storage?.Moving==null,"target "+key);
            await Settle();
        }
        await Snap("01-choice");
        Check(w.PathReceipt(t) is {Token:4,WriteCycle:4,Pc:0x300C,Word:21,Lane:0},"verified WB offer");
        Action("write");await Snap("02-input");
        Check(t.Detour!=null&&w.storage is {Page:0} s&&s.Value(s.Net.D)==1&&s.Value(s.Net.Q)==0&&
            w.Progress.Lesson=="path"&&w.Seen(9)==0,"input D=1 Q=0 using original lesson receipt");
        Action("return");await Settle();
        Check(t.Detour==null&&t.Step==7&&!t.Matched&&w.TutorLw(4)&&w.TutorChart&&w.F.Revision==initial,"return before edge, same WB");
        bool direct=App.TestArgs.Contains("direct");
        if(!direct){
            await Tap("stage5");Action("next");await Settle();
            Check(w.TutorLw(5)&&t.Step==8&&w.PathReceipt(t)!=null,"offer persists through low edge observation");
        }
        Action("write");await Settle();
        for(int n=1;n<=3;n++){
            await Tap("storage-page-"+n);await Snap($"0{n+2}-page{n}");
            Check(w.C.Retired==3&&!w.F.High&&w.C.Cycle==4&&w.F.Revision==initial&&w.Progress.Lesson=="path"&&w.Seen(9)==0,"same low phase page "+n);
            Action("next");
        }
        await Tap("storage-edge");await Snap("06-rise");
        var high=w.F.Revision;
        Check(w.F.High&&w.C.Cycle==5&&w.C.Retired==4&&w.F.Gpr(10)==21&&w.quad!.Inside.DeviceId==205859&&
            ReadOutput(w.quad.Inside,w.storage) is {Gate:0,Q:1,NOn:false,POn:true,N:205859,P:205873,Driver:205873},
            "one edge, selected N off, P drives Q");
        Action("next");await Tap("storage-pre");await Snap("07-recall");
        Check(w.storage!.CompareOld&&ReadOutput(w.quad!.Inside,w.storage) is {Gate:1,Q:0,NOn:true,POn:false,Driver:205859}&&
            w.F.Gpr(10)==21&&w.C.Retired==4&&w.F.Revision==high,"local pre-edge and host still committed");
        Action("next");await Tap("storage-post");await Snap("08-after");
        if(direct)Action("return");
        else {Action("next");await Tap("storage-close");}
        await Snap("09-resumed");
        Check(w.storage==null&&t.Detour==null&&w.TutorChart&&t.Lesson==0&&t.Step==8&&t.Matched&&
            w.Seen(0)==9&&w.Seen(9)==0&&w.F.Revision==high&&w.C.Retired==4&&w.F.High&&w.F.Gpr(10)==21,
            "first lesson complete, no second edge or chapter-10 mark");
        Action("exit");
        Check(IsVisible&&FrameHost.Current==this&&FrameHost.Practice==null&&before==(C,F.Revision,C.Retired,C.Cycle,F.High,F.Pc,program),
            "original experiment intact");
        File.WriteAllText(Path.Combine(folder,"learning.json"),JsonSerializer.Serialize(new{checks,log}));
    }
}

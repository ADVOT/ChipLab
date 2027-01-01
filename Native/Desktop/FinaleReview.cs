using System.Windows.Automation;
using System.Text.Json;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // --capture-map <new directory> finale [narrow] [paper]
    // Visible WPF commands, native scene hit tests and machine snapshots.
    async Task ReviewFinale(Action<bool,string> check,Func<string,Task> save,Func<Task> layout){
        var folder=App.Capture!;
        bool narrow=App.TestArgs.Contains("narrow");
        if(narrow){FrameHost.Width=1080;FrameHost.Height=694;}
        await layout();
        async Task Wait(Func<bool> done,string why){
            long end=Environment.TickCount64+20000;
            while(!done()){
                if(Environment.TickCount64>end)throw new TimeoutException(why);
                await Task.Delay(35);
            }
            await layout();
        }
        var rows=new List<object>();
        async Task Capture(string label){
            await layout();
            var w=FrameHost.Current;
            if(w==this)await save(label);else w.JourneyPicture(folder,label);
            var c=w.C;
            rows.Add(new{label,c.Cycle,c.Retired,c.Scope,c.Piped,c.F.High,t2=c.F.Gpr(10),s0=c.F.Gpr(16),s1=c.F.Gpr(17),
                w.ActualWidth,w.ActualHeight,light=LightMode,card=w.buttonWalk?.Reading?.Title,
                windows=Application.Current.Windows.Count});
        }
        async Task Hit(string key){
            PressSurface(scene,key);await layout();
        }
        async Task Clock(Key k=Key.F10){
            PressWindowKey(k);await layout();
        }
        bool Seen(Shell w,string id,DependencyObject root){
            var b=LiveWidgets<Button>(root).SingleOrDefault(p=>AutomationProperties.GetAutomationId(p)==id);
            if(b is not {IsVisible:true,IsEnabled:true})return false;
            var r=w.OnScreen(b,new Rect(b.RenderSize));
            return !r.IsEmpty&&r.Width>=b.ActualWidth-1&&r.Height>=b.ActualHeight-1&&w.ProbeGuide(id,ChartCenter(r))==id;
        }
        async Task Guide(Shell w,string label){
            var walk=w.buttonWalk!;
            await Wait(()=>walk?.Spot.Visible==true,"in-place button guide");
            bool Good()=>walk.Spot.Visible&&!walk.Spot.Target.IntersectsWith(walk.Spot.Placement)&&
                new Rect(w.content.RenderSize).Contains(walk.Spot.Placement)&&walk.Spot.Tip.Length>2&&
                walk.Reading?.Title is not (null or "" or "工作区按钮" or "当前位置");
            var state=(w.C,w.C.Cycle,w.C.Scope,w.F.Revision,w.C.Retired,w.F.High,w.program,w.stops.Count);
            bool Unchanged()=>state==(w.C,w.C.Cycle,w.C.Scope,w.F.Revision,w.C.Retired,w.F.High,w.program,w.stops.Count);
            check(Good()&&walk.Reading!.Key=="transport-play"&&walk.Steps.Length>=24,"first stop is a visible Play button");
            await Capture(label+"-play");
            w.PressJourney(w.pointerSheet!,"buttons-next");await layout();
            check(Good()&&walk.Reading!.Key=="transport-next"&&walk.Spot.Tip.Contains(increments[w.playUnit])&&walk.Spot.HasRoom,"next respects the chosen increment");
            w.PressWindowKey(Key.Right);await layout();
            check(walk.Reading?.Key=="transport-clock"&&Good(),"F10 is a full clock even in step mode");
            await Capture(label+"-clock");
            w.PressWindowKey(Key.Tab);await layout();
            check(walk.Steps[walk.Index].Group!="播放与步长","section change by Tab");
            var reset=walk.Steps.Single(x=>x.Note.Key=="transport-reset");
            var pt=ChartCenter(reset.Note.Focus);
            check(w.content.InputHitTest(pt)==w.pointerSheet,"overlay intercepts reset button");
            walk.Inspect(pt);await layout();
            w.PressWindowKey(Key.F10);w.PressWindowKey(Key.F9);w.PressWindowKey(Key.F12);
            check(Good()&&walk.Reading?.Key=="transport-reset"&&Unchanged(),"explain reset, F10/F9/F12 blocked, lesson and clock unchanged");
            string[] expected=["transport-play","transport-next","transport-undo","transport-back","transport-edge","transport-commit",
                "transport-unit","transport-unit-list","transport-speed","stage0","stage5","nav-Cpu","lab-settings","lab-machine","lab-sidebar","lab-profile"];
            check(expected.All(id=>walk.Steps.Any(s=>s.Note.Key==id)),"core button groups present");
            if(w.training!=null)check(new[]{"coach-explore","coach-auto","coach-show","coach-exit"}.All(k=>walk.Steps.Any(s=>s.Note.Key==k)),
                "the practice toolbar is also explained");
            if(w.training!=null)check(walk.Steps.Any(s=>s.Note.Key=="step-path"&&s.Note.Detail.Contains("切到「逐步」")&&
                s.Note.Detail.Contains("时钟和程序不变")),"switching to path mode only changes increment");
            for(int n=0;n<walk.Steps.Length;n++){
                walk.Step(1);w.content.UpdateLayout();
                if(!Good()||!walk.Spot.HasRoom)throw new InvalidOperationException("Unclear control "+walk.Reading?.Key+" "+walk.Reading?.Title);
            }
            File.WriteAllText(Path.Combine(folder,label+"-controls.json"),JsonSerializer.Serialize(walk.Steps.Select(s=>
                new{s.Group,s.Note.Key,s.Note.Title,s.Note.Detail})));
            check(Unchanged()&&w.pointerSheet!=null,walk.Steps.Length+" highlighted controls traversed in place");
            w.PressJourney(w.pointerSheet!,"buttons-close");await layout();
            check(w.pointerSheet==null&&Unchanged(),"close guide restores workbench");
        }
        async Task Tutorial(){
            PressWindowKey(Key.F1);await layout();await Capture("01-directory");
            PressJourney(content,"tutorial-buttons");await Guide(this,"02-board");
            BeginPractice(0,0);
            var w=FrameHost.Practice!;
            var t=w.training!;
            await Wait(()=>!t.Busy&&t.Spot.Visible,"first practice");
            await Capture("03-start");
            w.PressJourney(t.Bar,"coach-buttons");await Guide(w,"04-practice");
            check(t.Spot.Visible&&t.Step==0&&!t.Matched&&!t.Auto&&Application.Current.Windows.Count==1,"first practice cue is restored in the same frame");
            await w.PreparePractice(0,8);await layout();
            check(w.TutorLw(5)&&t.Step==8&&t.Offer!=null,"real before-edge checkpoint for first lesson");
            w.PressJourney(t.Choices,"coach-commit");
            await Wait(()=>t.Matched&&w.CompletedPathWrite()!=null,"first lesson committed");
            await Capture("05-complete");
            var view=w.Atlas.Here;
            var m=w.quad!.Inside;
            var state=(w.C,w.C.Cycle,w.C.Retired,w.F.Revision,w.F.High,w.C.Scope,w.F.Pc,w.program,w.quad,m.Cell,m.DeviceId,m.Net,
                view.Mark,view.Bus,view.View.Transform,w.F.Gpr(10));
            var levels=w.F.Values.ToArray();
            check(w.C.Cycle==5&&w.C.Retired==4&&w.F.Gpr(10)==21&&
                new[]{"revisit","add","next","exit"}.All(k=>Seen(w,"coach-"+k,t.Bar)),"first lesson ends at C5 with all three unobstructed choices");
            w.PressJourney(t.Bar,"coach-add");
            await Wait(()=>FrameHost.Current is {practiceSum:true,Tour:not null},"sum preview");
            var a=FrameHost.Current;var tour=a.Tour!;
            await Capture("06-add");
            check(a.C!=w.C&&a.C.Cycle==5&&a.C.Scope==2&&a.OnLessonStep(tour)&&tour.Steps(false)[tour.Index]==LoadPoint.Sum&&
                tour.Single is {A:21,B:21,Y:42}&&a.F.Gpr(16)==0&&Application.Current.Windows.Count==1,
                "same-frame Ctrl+J walkthrough starts directly at EX with two 21s and no $s0 write");
            a.PressSurface(a.scene,"play-guide-next");await layout();
            check(a.F.High&&a.C.Retired==5&&a.F.Gpr(16)==42&&a.OnLessonStep(tour),"guided add reaches sampled $s0=42");
            await Capture("07-saved");
            if(narrow)a.PressWindowKey(Key.Escape);else a.PressSurface(a.scene,"play-guide-quit");
            await layout();await Capture("08-return");
            check(FrameHost.Current==w&&a.released&&levels.SequenceEqual(w.F.Values)&&w.Atlas.Here==view&&
                state==(w.C,w.C.Cycle,w.C.Retired,w.F.Revision,w.F.High,w.C.Scope,w.F.Pc,w.program,w.quad,m.Cell,m.DeviceId,m.Net,
                view.Mark,view.Bus,view.View.Transform,w.F.Gpr(10))&&w.CompletedPathWrite()!=null,
                "return to identical C5 history, spot, camera, selection and electrical levels");
            w.PressJourney(t.Bar,"coach-next");await Wait(()=>t.Lesson==1&&!t.Busy,"next lesson");
            check(t.Step==0&&w.Chapter==w.Lessons[1]&&t.Alert=="","next goes to the original second chapter");
            w.PressJourney(t.Bar,"coach-exit");await layout();
            check(FrameHost.Current==this&&FrameHost.Practice==null&&C.Cycle==1,"original machine preserved");
        }
        void ProgramMode(Mode mode){
            if(quadOpen)QuadClose();
            ChangeView(Area.Board);SetProfile(false);Switch(mode);
            var demo=Asm.Demos[0];LoadProgram(Asm.Compile(demo.Source),demo.Title);
        }
        async Task Pipeline(){
            ProgramMode(Mode.Pipeline);
            OpenOriginal();ReadAs(Audience.Learn,true);await layout();
            var s=Atlas;
            check(Learning&&s.ModuleOpen&&C.Cycle==1,"basic pipeline starting with Ctrl+L target at C1");
            var b=s.Browser!;
            async Task ForwardMux(){
                var module=b.Current.Page.Devices.Single(d=>d.Shape.Name=="Forward");
                await Hit("map-module-device-"+module.Index);await Hit("map-module-find-mux");
            }
            await ForwardMux();
            var f=b.Current;var pick=f.Pick!;
            check(!C.Slots[2].Valid&&pick.Shape.Name=="Multiplexer"&&
                !scene.Zones.Any(z=>z.Key.StartsWith("map-forward-")),"bubble has no invented forwarding pair");
            await Hit("map-module-next");int lane=f.Lane;
            await Capture("10-bubble");
            for(int n=0;n<6;n++)await Clock();
            check(C.Cycle==7&&C.Slots[4] is {Token:3,Op:"sw"}&&C.Slots[3] is {Token:4,Op:"lw"}&&
                F.Bus("M_RD")==21&&F.Pin("RegData")==32&&F.Pin("RegWrite")==0&&!GrfEnabled&&
                PipelineReceipt(false).Contains("本拍不写寄存器"),"C7 · MEM read 21, RegData=32, RegWrite=0");
            await Clock();await Capture("11-forward");
            var levels=F.Values.ToArray();var m=quad!.Inside;
            var held=(F.Revision,m.Cell,m.DeviceId,m.Net,m.Mos,m.Node);
            bool Keep()=>held==(F.Revision,m.Cell,m.DeviceId,m.Net,m.Mos,m.Node)&&levels.SequenceEqual(F.Values)&&
                C.Cycle==8&&C.Retired==3&&b.Current==f&&f.Pick==pick&&f.Lane==lane;
            check(SelectedForward is {Stage:4,Value:21,Register:10}&&C.Scope==2&&ActiveLine==4&&F.Gpr(10)==0&&
                F.Bus("E_FA")==21&&F.Bus("E_FB")==21&&F.Bus("E_ALU")==42&&
                F.Pin("RegWrite")==1&&GrfEnabled&&sidebar&&listing.IsVisible&&lane==1&&
                PipelineReceipt(false).Contains("待写 $t2 ← 21"),"7 × F10 · WB #4 feeds EX #5, 21 + 21 = 42 before $t2 changes");
            await Hit("map-forward-from");await Capture("12-source");
            check(C.Scope==4&&ActiveLine==3&&C.Slots[4].Token==4&&Keep(),"WB button selects #4 and keeps MUX, bit, placed device and levels");
            await Hit("map-forward-to");await Capture("13-receiver");
            check(C.Scope==2&&ActiveLine==4&&C.Slots[2] is {Token:5,Op:"addu"}&&Keep()&&
                f.Page.Selectors.All(p=>f.View.Area.Contains(Rect.Transform(p.Frame,f.View.Transform))),
                "EX button selects #5, both selectors in frame, same clock and selected bit");
            await Clock(Key.OemQuestion);
            var walk=buttonWalk!;
            await Wait(()=>walk.Spot.Visible,"button walk in CPU");
            var title=walk.Steps.Single(z=>z.Note.Key=="map-forward-to").Note;
            walk.Inspect(ChartCenter(title.Focus));await Capture("14-explain");
            check(walk.Reading?.Title.Contains("接收方")==true&&walk.Spot.Visible&&
                walk.Steps.Any(z=>z.Note.Key=="map-module-trace")&&Keep(),"live caption and button help on the actual mux");
            PressWindowKey(Key.Escape);await layout();
            ReadAs(Audience.Debug);await layout();PressSurface(stageStrip,"stage0");await layout();
            check(C.Scope==0&&C.Slots[0] is {Token:8,Pc:0x3018}&&ActiveLine==program.Index(0x3018)&&Keep(),"debug still allows independent browsing");
            await Hit("map-module-level-0");
            Run(()=>C.Seek(6));await layout();
            check(!GrfEnabled&&F.Pin("RegData")==32&&F.Pin("RegWrite")==0,"rewind restored C7");
            await Capture("15-no-write");
            using(var ink=Drawing()){
                var fill=B(ReadingFill(LightMode)).Color;
                string[] labels=[MapPending(LightMode),InactivePortInk(LightMode),MapChosen(LightMode),
                    MapTone(CircuitBook.SignalKind.Data,LightMode)];
                double contrast=labels.Min(key=>InkContrast(fill,B(key).Color));
                check(contrast>=4.5,FormattableString.Invariant($"write port and A/B label contrast {contrast:F2}"));
            }
            check(scene.Zones.Any(z=>z.Key=="map-write-port"&&z.Caption=="本拍不写寄存器"),
                "low-level signal and disabled state annotated right at the GRF port");
            await Clock();await Capture("16-write-ready");
            check(F.Gpr(10)==0&&C.WriteReg==10&&C.WriteData==21&&
                scene.Zones.Any(z=>z.Key=="map-write-port"&&z.Caption.Contains("待写 $t2 ← 21")),"C8 low is a candidate write only");
            await Clock(Key.F9);await Capture("17-written");
            check(F.High&&F.Gpr(10)==21&&F.Gpr(16)==0&&C.History[^1] is {Cycle:8,SampledRegister:21,PriorRegister:0}&&
                (F.Gpr(10)&2)==0&&PipelineReceipt(false).Contains("已写入 $t2 ← 21"),"C8 ↑ saves 21, R10[1] stays zero");
            await Clock(Key.F9);await Clock();
            check(!F.High&&C.Cycle==10&&F.Gpr(16)==0&&C.WriteReg==16&&C.WriteData==42,"$s0 still old before C10 rising edge");
            await Clock(Key.F9);await Capture("18-sum-written");
            check(F.High&&F.Gpr(16)==42&&C.History[^1] is {Cycle:10,WriteReg:16,SampledRegister:42},
                "C10 ↑ finally writes $s0 = 42");
            // Switch from a tightly zoomed one-bit observation to a full return bus.
            Run(()=>C.Seek(6));await layout();
            var next=b.Current.Page.Devices.Single(d=>d.Shape.Name=="Forward");
            await Hit("map-module-device-"+next.Index);
            check(b.Current==f&&f.Lane==lane&&f.Pick==pick,"return to same MUX lane for C7 trace");
            await Hit("map-module-trace");
            var orig=s.Here;
            double zoom=orig.View.Zoom;
            var centre=orig.View.Inverse.Transform(ChartCenter(orig.View.Area));
            check(zoom>2&&orig.Lane==1&&orig.Bus is [var old]&&old==F.Cpu.Bus("E_FA")[1],"C7 E_FA[1] in the original circuit");
            await Capture("19a-mux-bit");
            await Clock();
            long epoch=F.Revision;
            async Task Wb(){
                await Hit("space-thumb-2");
                await Hit("quad-unit-writeback");
                await Hit("quad-2-original");
            }
            await Wb();await Capture("19b-route");
            var view=s.Here.View;
            var rf=F.Cpu.Sub("GRF-32");var bits=rf.Port("WD");
            var source=F.Cpu.Parts.Single(p=>p.Name=="Register"&&SameBus(p.Port(0),bits));
            var segments=Book[F.Cpu].Wires.Where(w=>SameBus(w.Bits,bits)).ToArray();
            check(SameBus(s.Here.Bus,bits)&&SameBus(bits,F.Cpu.Bus("RegData"))&&segments.Length>0&&
                new[]{rf,source}.All(p=>view.Area.Contains(Rect.Transform(BoundsOf(p.Shape().Box),view.Transform)))&&
                segments.All(w=>new[]{0,2}.All(k=>view.Area.Contains(view.Transform.Transform(
                    new Point(w.Segment.Ends[k],w.Segment.Ends[k+1]))))),
                "C8 GRF.WD, RegData and all drawn WB segments visible without Home");
            var inset=scene.Zones.FirstOrDefault(z=>z.Key=="map-minimap")?.Area??Rect.Empty;
            bool Clickable(Part part){
                var r=Rect.Transform(BoundsOf(part.Shape().Box),view.Transform);
                return !r.IntersectsWith(inset)&&scene.Hit(ChartCenter(r))?.Key=="map-part-"+part.Id;
            }
            check(Clickable(source)&&Clickable(rf)&&segments.All(w=>{
                var xy=w.Segment.Ends;
                var box=new Rect(new Point(xy[0],xy[1]),new Point(xy[2],xy[3]));
                return !Rect.Transform(box,view.Transform).IntersectsWith(inset);
            }),"both real endpoints pass hit tests and no RegData segment is under the minimap");
            var origin=view.Pan;var move=new Vector(16,-12);
            ChartPan(ChartCenter(s.Field)+move,move);await layout();
            var pan=view.Pan;scene.InvalidateVisual();await layout();
            check((origin-pan).Length>12&&view.Pan==pan,"manual pan wins after fitting");
            await Hit("map-return");
            var back=s.Here;
            check(zoom==back.View.Zoom&&back.Lane==1&&back.Bus is [var restored]&&restored==F.Cpu.Bus("E_FA")[1]&&
                (back.View.Inverse.Transform(ChartCenter(back.View.Area))-centre).Length<.001&&epoch==F.Revision,
                "undo restores C7 camera and bit with machine still at C8");
            await Capture("19c-same-camera");
            await Wb();
            var word=Book[rf.Child!].Word.Single(x=>x.Value==10).Key;
            var dff=word.Child!.Parts.Single(x=>x.Name=="Register");
            await VisitWordBit(rf,word,dff,0,layout);
            int bit=dff.Port(0)[0];
            check(C.Cycle==8&&!F.High&&epoch==F.Revision&&s.Here.Bus is [var line]&&line==bit&&
                F.Values[bit]==0&&F.Preview[bit]==1&&F.Gpr(10)==0,"actual GRF → R10 → Register → bit 0 clicks, before C8 rising edge");
            await Capture("19d-r10");
        }
        async Task History(bool piped){
            ProgramMode(piped?Mode.Pipeline:Mode.Single);
            ChangeView(Area.Cpu);SetSpace(SpaceMode.Stack,4);
            Run(()=>C.Seek(60));await layout();
            var list=C.History;
            var rec=ReadReceipt(list.Single(e=>e.RegisterWrite&&e.WriteReg==17),0)!;
            string key=piped?"pipe":"single";
            check(rec is {Ordinal:7,Value:42,Op.Pc:0x3018}&&rec.Op.Token==(piped?8:7)&&rec.Tick.Cycle==(piped?12:7)&&
                rec.Commit=="第 7 次提交 · $s1 ← 42"&&list.Take(rec.Tick.Cycle).Count(e=>e.Committed)==rec.Ordinal,
                key+" "+rec.Caption);
            PressSurface(liveBar,"play-receipts");await layout();
            string RowText()=>AutomationProperties.GetName(LiveWidgets<Button>(overlay!).Single(p=>
                AutomationProperties.GetAutomationId(p)=="history-cycle-"+rec.Tick.Cycle));
            var before=RowText();
            await Capture("20-"+key+"-all");
            var sheet=overlay;var level=F.Revision;
            PressWindowKey(Key.OemQuestion);await Wait(()=>buttonWalk?.Spot.Visible==true,"read history options");
            var toggle=buttonWalk!.Steps.Single(x=>x.Note.Key=="history-loads");
            buttonWalk.Inspect(ChartCenter(toggle.Note.Focus));
            await Capture("20-"+key+"-help");
            check(buttonWalk.Reading?.Key=="history-loads"&&buttonWalk.Spot.HasRoom,"filter help on the original sheet");
            PressWindowKey(Key.Escape);await layout();
            check(pointerSheet==null&&overlay==sheet&&before==RowText()&&level==F.Revision,
                "leaving help preserves the unfiltered history and sample");
            PressJourney(content,"history-loads");await layout();
            await Capture("21-"+key+"-loads");
            check(before==rec.Caption&&RowText()==before&&LiveWidgets<Button>(overlay!).Count(p=>
                AutomationProperties.GetAutomationId(p).StartsWith("history-cycle-"))==2,key+" filtering preserves original ordinal and fetch id");
            CloseSheet();
            LoadProgram(Asm.Compile("addiu $t0,$zero,2\nagain: lw $t2,0($zero)\naddiu $t0,$t0,-1\nbne $t0,$zero,again"),"同一地址两次读取");
            Run(()=>C.Seek(60));await layout();
            var twice=C.History.Where(t=>t.RegisterWrite&&t.WriteReg==10).Select(t=>ReadReceipt(t,0)!).ToArray();
            check(twice.Length==2&&twice[0].Op.Pc==twice[1].Op.Pc&&twice[0].Op.Token!=twice[1].Op.Token&&
                twice[0].Ordinal==2&&twice[1].Ordinal==5&&twice[0].Caption!=twice[1].Caption,
                key+" same PC in a loop has distinct fetch and commit ids even with an unchanged result");
            PressSurface(liveBar,"play-receipts");await layout();
            PressJourney(content,"history-loads");await layout();
            await Capture("22-"+key+"-loop");CloseSheet();
        }
        try{
            if(!App.TestArgs.Contains("pipe-only"))await Tutorial();
            if(!App.TestArgs.Contains("tutorial-only")){
                await Pipeline();
                await History(false);await History(true);
            }
        }catch{
            await Capture("unexpected");throw;
        }
        check(rows.Count>0&&narrow==(ActualWidth<1190)&&LightMode==App.TestArgs.Contains("paper"),"theme and viewport match");
        check(RecordRuntime(),"release assemblies and 3D renderer loaded together");
        File.WriteAllText(Path.Combine(folder,"views.json"),JsonSerializer.Serialize(rows));
    }
}

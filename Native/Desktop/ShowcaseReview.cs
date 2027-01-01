using System.Text.Json;
using System.Windows.Automation;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // The point goes through WPF's actual visual tree before the topmost
    // drawing target is dispatched. Never send global mouse/keyboard input.
    void PressSurface(Sketch target,string key){
        var region=target.Zones.Last(z=>z.Key==key);
        var pt=ChartCenter(region.Area);
        var at=target.TranslatePoint(pt,content);
        ExpectJourney(new Rect(target.RenderSize).Contains(region.Area)&&target.Hit(pt)?.Key==key&&
            content.InputHitTest(at)==target&&ProbeGuide(key,at)==key,"covered diagram target "+key);
        if(target.Intercept?.Invoke(pt,false,region)!=true)region.Action();
    }
    void PressWindowKey(Key key){
        var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this),Environment.TickCount,key){
            RoutedEvent=Keyboard.PreviewKeyDownEvent
        };
        scene.RaiseEvent(e);ExpectJourney(e.Handled,"unhandled "+key);
    }
    async Task ReviewWelcome(string folder,bool practice){
        await SettleTutor();await Task.Delay(180);await SettleTutor();
        ExpectJourney(FrameHost.SplashTick>0&&FrameHost.MountTick>=FrameHost.SplashTick&&
            welcome is {IsVisible:true}&&!main.IsEnabled&&!Progress.Answered&&Application.Current.Windows.Count==1,
            "first visit after native opening");
        JourneyPicture(folder,"00-welcome");
        PressJourney(content,practice?"welcome-start":"welcome-skip");
        ExpectJourney(welcome==null&&main.IsEnabled&&ReadProgress().Answered&&
            (FrameHost.Practice!=null)==practice&&Application.Current.Windows.Count==1,"welcome choice persisted in isolated profile");
    }
    async Task ReviewChoices(string folder,Func<Func<bool>,string,Task> wait){
        bool auto=App.TestArgs.Contains("auto");
        var checks=new List<string>();var states=new List<object>();
        void Check(bool pass,string text){
            if(!pass)FrameHost.Current.JourneyPicture(folder,"unexpected");
            ExpectJourney(pass,text);checks.Add(text);
        }
        var start=(C,C.Cycle,C.Retired,F.Pc,F.Revision,F.High,program);
        if(App.TestArgs.Contains("first-visit"))await ReviewWelcome(folder,true);
        else BeginPractice(0,0);
        var w=FrameHost.Practice!;
        var t=w.training!;
        await wait(()=>!t.Busy&&t.Spot.Visible,"first prompt");
        async Task Snap(string label){
            var page=FrameHost.Current;
            await page.SettleTutor();await Task.Delay(90);await page.SettleTutor();
            states.Add(new{label,t.Step,t.Auto,t.Matched,t.Alert,t.Explore,t.Busy,offer=t.Offer,
                page.C.Cycle,page.C.Retired,page.F.High,page.F.Revision,reg=page.F.Gpr(10),scope=page.C.Scope,
                receipt=page.recall?.Shown.Read,dev=page.quad?.Inside.DeviceId});
            page.JourneyPicture(folder,label);
        }
        if(auto)w.PressJourney(t.Bar,"coach-auto");
        for(int j=0;j<7;j++){
            await wait(()=>t.Step==j&&!t.Matched&&t.Spot.Visible&&!t.Busy||t.Alert!="","ready "+j);
            var id=w.TaskHere.Target;
            Check(t.Auto==auto&&t.Alert==""&&w.ProbeGuide(id,ChartCenter(w.TutorBounds(id)))==id,
                "lit native target "+j+" "+id);
            if(!auto){
                if(w.coachTargets.TryGetValue(id,out var e)){
                    var button=e is Button b?b:(Button)((Border)e).Child;
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }else w.PressSurface(id.StartsWith("stage")?w.stageStrip:w.scene,id);
            }
            await wait(()=>t.Step>j||t.Alert!="","advance "+j);
        }
        await wait(()=>t.Step==7&&!t.Matched&&t.Spot.Visible&&t.Offer!=null||t.Alert!="","C4 writing");
        await Snap("01-choice");
        Check(t.Auto==auto&&t.Offer is {Token:4,ReadCycle:4,WriteCycle:4,Register:10,Bit:1,Word:21}&&w.TutorLw(4)&&
            !w.F.High&&w.F.Gpr(10)==0&&!t.Spot.Placement.IntersectsWith(w.TutorBounds("stage5"))&&
            w.ProbeGuide("stage5",ChartCenter(w.TutorBounds("stage5")))=="stage5","WB 21 prompt leaves original clock target clear");
        foreach(var key in new[]{"coach-write","coach-commit"}){
            var b=LiveWidgets<Button>(t.Choices).Single(p=>AutomationProperties.GetAutomationId(p)==key);
            var r=w.OnScreen(b,new Rect(b.RenderSize));
            Check(b.IsEnabled&&b.IsVisible&&!b.IsDescendantOf(w.main)&&r.Width>=b.ActualWidth-1&&r.Height>=32&&
                t.Spot.Placement.Contains(r)&&w.ProbeGuide(key,ChartCenter(r))==key,"active unobstructed prompt action "+key);
        }
        if(!auto)w.PressJourney(t.Choices,"coach-commit");
        await wait(()=>t.Matched&&t.Step==8||t.Alert!="","lesson result");
        await Snap("02-lesson");
        var committed=(w.C,w.C.Cycle,w.C.Retired,w.F.High,w.F.Revision,w.F.Pc,w.C.Scope,w.program);
        var levels=w.F.Values.ToArray();
        Check(w.CompletedPathWrite()?.Read is {Token:4,Sampled:true}&&w.Seen(0)==9&&w.Seen(9)==0&&
            !t.Auto&&t.Alert==""&&!t.Spot.Visible&&!t.Choices.Children[0].IsVisible,"one commit and optional review after lesson");
        w.PressJourney(t.Bar,"coach-revisit");
        await wait(()=>FrameHost.Current.recall?.Owner==w&&FrameHost.Current.storage?.HasEdge==true,"lesson snapshot");
        var snap=FrameHost.Current;await Snap("03-snapshot");
        Check(snap.F.Gpr(10)==21&&snap.C!=w.C&&snap.quad!.Inside.DeviceId==205859&&
            ReadOutput(snap.quad.Inside,snap.storage) is {Q:1,Driver:205873}&&Application.Current.Windows.Count==1,
            "read-only R10[0] from verified receipt, P drives Q");
        snap.PressWindowKey(Key.Left);await snap.CheckSampleHeading(Check);
        snap.PressWindowKey(Key.Right);await snap.CheckSampleHeading(Check);
        if(auto)snap.PressWindowKey(Key.Escape);else snap.PressJourney(snap.content,"history-return");
        await Snap("04-restored");
        Check(FrameHost.Current==w&&snap.released&&w.CompletedPathWrite()!=null&&w.Seen(9)==0&&
            levels.SequenceEqual(w.F.Values)&&committed==(w.C,w.C.Cycle,w.C.Retired,w.F.High,w.F.Revision,w.F.Pc,w.C.Scope,w.program),
            "return to finished first lesson, no second commit and no extra edge");
        w.PressJourney(t.Bar,"coach-exit");
        Check(FrameHost.Current==this&&start==(C,C.Cycle,C.Retired,F.Pc,F.Revision,F.High,program),"original experiment restored");
        File.WriteAllText(Path.Combine(folder,"choices.json"),JsonSerializer.Serialize(new{checks,states}));
    }
    async Task ReviewStackWrite(string folder,Func<Task> layout,Func<Func<bool>,string,Task> wait){
        var checks=new List<string>();var states=new List<object>();
        void Check(bool ok,string msg){
            if(!ok)FrameHost.Current.JourneyPicture(folder,"unexpected");
            ExpectJourney(ok,msg);checks.Add(msg);
        }
        bool ButtonVisible()=>liveBar.Zones.Any(z=>z.Key=="play-recent");
        async Task Snap(string name){
            var w=FrameHost.Current;
            await w.SettleTutor();await Task.Delay(115);await w.SettleTutor();
            var s=w.storage;var m=w.quad!.Inside;var drive=s!=null?ReadOutput(m,s):null;
            var heading=s!=null&&w.overlay==null?await w.CheckSampleHeading(Check):null;
            states.Add(new{name,heading,owner=C.Cycle,w.C.Cycle,w.C.Retired,w.F.Revision,w.F.High,
                view=w.space.ToString(),preset=w.audience.ToString(),layout=stackScale,angle=stackYaw,
                device=m.DeviceId,unit=m.Chip?.Name,design=m.D.Key,gds=m.D.Report.Gds,
                receipt=w.recall?.Shown.Read,logged=w.recall?.Shown.Tick.Cycle,
                D=s?.Value(s.Net.D),Q=s?.Value(s.Net.Q),driver=drive?.Driver,old=s?.CompareOld,
                selected=w.LatestReview()?.Op.Token,button=w.liveBar.Zones.FirstOrDefault(z=>z.Key=="play-recent")?.Area.Width});
            w.JourneyPicture(folder,name);
        }
        if(App.TestArgs.Contains("first-visit"))await ReviewWelcome(folder,false);
        await layout();
        Check(area==Area.Board&&C.Cycle==1&&C.Retired==0&&playUnit==0,"default mainboard before CLK");
        PressSurface(scene,"open-Cpu");
        await wait(()=>pendingEntry==null&&!waitingForStack&&!spreading&&Spread==1&&quad!=null,"stack");
        await Snap("01-start");
        var q=quad!;
        Check(quadOpen&&space==SpaceMode.Stack&&!ButtonVisible()&&C.Linked&&C.Hardware==null,"CPU plaque to expanded stack, empty history");
        var location=(stackYaw,stackPitch,stackScale,stackPan,Spread,space,lead,quadActive);
        bool Stationary()=>location==(stackYaw,stackPitch,stackScale,stackPan,Spread,space,lead,quadActive)&&quad==q;
        speed=4;stops.Add(0x3ff0);
        PressWindowKey(Key.F5);
        Check(play.IsEnabled,"F5 plays all observation points");
        await wait(()=>!play.IsEnabled,"finish playback");
        await Snap("02-finished");
        Check(C.End&&C.Cycle==10&&C.Retired==9&&Stationary()&&!Viewing&&ButtonVisible()&&
            LatestReview()?.Read is {Token:7,Word:42}&&F.Gpr(10)==21&&F.Gpr(17)==42,"normal playback ends in place with latest lw #7");
        // Reproduce the direct path on the default stack before changing presets.
        if(App.TestArgs.Contains("quick-compare")){
            long revision=F.Revision;
            PressSurface(liveBar,"play-receipts");await layout();
            PressJourney(content,"history-cycle-4");
            await wait(()=>FrameHost.Current.recall?.Shown.Tick.Cycle==4&&FrameHost.Current.storage is {HasEdge:true},"direct C4");
            var page=FrameHost.Current;
            var lens=page.storage!;
            long sampleRevision=page.F.Revision;
            page.PressSurface(page.scene,"storage-next-bit");
            await wait(()=>lens.Moving is {Presented:true} or null,"direct preview");
            Check(lens.Next?.Lane==1&&lens.Moving!.Elapsed<GateJourney.Preview,"default stack preview R10[0] to R10[1]");
            page.PressSurface(page.scene,"storage-pre");
            string first=await page.CheckSampleHeading(Check);
            await Task.Delay(3100);
            Check(first==await page.CheckSampleHeading(Check)&&lens.Bit.Lane==1&&lens.Moving==null&&lens.CompareOld&&
                page.StorageWord(lens,page.quad!.Inside) is {Bit:0,Lane:1,Word:21}&&lens.Value(lens.Net.D)==0&&
                ReadOutput(page.quad.Inside,lens) is {Driver:198093,Q:0}&&sampleRevision==page.F.Revision,
                "direct R10[1] pre sample stable after 3.1 seconds");
            page.JourneyPicture(folder,"direct-held");
            page.PressWindowKey(Key.Right);await page.CheckSampleHeading(Check);
            page.PressWindowKey(Key.Escape);await layout();
            Check(FrameHost.Current==this&&page.released&&Stationary()&&F.Revision==revision&&
                C.Cycle==10&&C.Retired==9&&F.Gpr(10)==21,"default stack back at C10");
        }
        // Same preset command as Ctrl+7, without changing system modifiers.
        Check(ChooseAudience(Key.D7,true),"Ctrl+7 preset command");
        await Snap("03-learn");
        Check(Learning&&Stationary()&&ButtonVisible(),"learning leaves stack and review action in place");
        var frozen=(C,C.Cycle,C.Retired,C.Scope,F.Pc,F.Revision,F.High,program,following,q.Inside.Cell,q.Inside.Mos,q.Inside.Net,q.Inside.Node);
        var ticks=C.History.ToArray();var levels=F.Values.ToArray();var old=F.PreviousLevels.ToArray();var pins=stops.ToArray();
        bool Intact()=>Stationary()&&frozen==(C,C.Cycle,C.Retired,C.Scope,F.Pc,F.Revision,F.High,program,following,q.Inside.Cell,q.Inside.Mos,q.Inside.Net,q.Inside.Node)&&
            pins.SequenceEqual(stops)&&ticks.SequenceEqual(C.History)&&levels.SequenceEqual(F.Values)&&old.SequenceEqual(F.PreviousLevels);
        var stale=liveBar.Zones.Single(z=>z.Key=="play-recent");
        PressSurface(liveBar,"play-recent");
        async Task<Shell> Snapshot(int cycle){
            await wait(()=>FrameHost.Current.recall?.Shown.Tick.Cycle==cycle&&FrameHost.Current.storage is {HasEdge:true},"snapshot C"+cycle);
            var w=FrameHost.Current;
            Check(w.recall!.Owner==this&&w!=this&&w.C!=C&&w.F.High&&Intact()&&w.quad!.Inside.D==q.Inside.D&&
                w.quad.Inside.S!=q.Inside.S&&Application.Current.Windows.Count==1,"isolated in-window snapshot C"+cycle);
            return w;
        }
        var last=await Snapshot(7);
        await Snap("04-recent");
        Check(last.recall!.Shown.Read is {Token:7,Word:42,Sampled:true},"lw #7 sampled 42");
        last.PressJourney(last.content,"history-list");
        await Snap("05-list");
        last.PressJourney(last.content,"history-cycle-4");
        var w=await Snapshot(4);await Snap("06-result");
        var m=w.quad!.Inside;var s=w.storage!;
        Check(w.StorageWord(s,m) is {Token:4,Pc:0x300C,Ir:0x8D0A0000,Address:0x20,Word:21,ReadCycle:4,WriteCycle:4,
                Register:10,Lane:0,Bit:1,Sampled:true,Split:true}&&w.F.Gpr(10)==21&&m.DeviceId==205859&&
            ReadOutput(m,s) is {N:205859,P:205873,Gate:0,Q:1,POn:true,NOn:false,Driver:205873},"#4 R10[0] after edge, selected N is off, P drives");
        w.PressSurface(w.scene,"storage-pre");await Snap("07-before");
        Check(s.CompareOld&&s.Value(s.Net.D)==1&&s.Value(s.Net.Q)==0&&
            ReadOutput(m,s) is {Driver:205859}&&Intact(),"D=1 Q=0 historical sample, host remains committed");
        w.PressWindowKey(Key.Escape);await Snap("08-restored");
        Check(w.released&&FrameHost.Current==this&&Intact()&&ButtonVisible(),"Esc restores exact stack camera, selection, registers, both samples and CLK");
        PressSurface(liveBar,"play-receipts");await layout();
        await Snap("09-direct-list");
        PressJourney(content,"history-cycle-4");
        var direct=await Snapshot(4);
        direct.PressWindowKey(Key.Escape);await layout();
        Check(Intact()&&FrameHost.Current==this&&direct.released,"all writes directly from expanded stack");
        ReadAs(Audience.Watch);await layout();
        Check(!ButtonVisible()&&!liveBar.Zones.Any(z=>z.Key=="play-receipts")&&Stationary()&&!play.IsEnabled,"watch mode stays quiet");
        ReadAs(Audience.Learn);await layout();
        Restart();await layout();stale.Action();await layout();
        Check(FrameHost.Current==this&&overlay==null&&Receipts()==null&&!ButtonVisible()&&Stationary(),"reset invalidates stale action");
        Run(()=>C.Seek(4));await layout();
        Check(ButtonVisible()&&LatestReview()?.Read is {Token:4,Word:21},"new load in a fresh run");
        var other=liveBar.Zones.Single(z=>z.Key=="play-recent");
        var next=Asm.Demos[1];LoadProgram(Asm.Compile(next.Source),next.Title);await layout();
        other.Action();await layout();
        Check(FrameHost.Current==this&&overlay==null&&Receipts()==null&&!ButtonVisible(),"program change invalidates stale action");
        File.WriteAllText(Path.Combine(folder,"stack.json"),JsonSerializer.Serialize(new{checks,states}));
    }
}

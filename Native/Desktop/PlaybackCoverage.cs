using ChipLab.Silicon;
using System.Diagnostics;
using System.Windows.Threading;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    async Task ReviewInterfaces(Action<bool,string> check,Func<string,Task> frame,Func<Task> layout,Func<string,Task> tap,Action<string> press){
        bool pipe=App.TestArgs.Contains("pipe");
        bool linked=!App.TestArgs.Contains("private");
        bool system=App.TestArgs.Contains("system");
        int driver=App.TestArgs.Contains("whole")?2:App.TestArgs.Contains("placed")?1:0;
        path=linked?MemoryPath.Linked:MemoryPath.Original;
        preferChip=driver==2;SetProfile(system);Switch(pipe?Mode.Pipeline:Mode.Single,true);
        var demo=Asm.Demos[0];var image=system?Asm.CompileSystem(demo.Source):Asm.Compile(demo.Source);
        LoadProgram(image,demo.Title);ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,2);
        if(driver>0){await MountBoard(driver);CloseSheet();}
        await layout();
        bool seenRead=false,seenWrite=false,seenWb=false;
        LoadWord? accepted=null;
        var expected=driver==2?(pipe?"mx5":"mx1"):system?pipe?"pipex":"corex":pipe?"pipe":"cpu";
        check(quad?.Inside.D.Key==expected&&C.Linked==linked&&C.Extended==system,"fixture "+expected+" "+RunConditions);
        void CheckSource(Micro m){
            if(driver>0)check(Powered is {Comparisons:>0}&&Powered.OneDie==(driver==2)&&m.S.Signals.SequenceEqual(Powered.Placed(expected)!.Chip.V),
                expected+" driven by placed logic: "+Powered?.Comparisons+" comparisons");
        }
        while(!C.End&&C.Cycle<26){
            var x=C.Observe();var q=quad!;var m=q.Inside;
            if(!seenWrite&&x.Store||!seenRead&&x.Load){
                string kind=x.Store?"sw":"lw";
                if(x.Store)seenWrite=true;else seenRead=true;
                FocusStage(3);
                foreach(var key in new[]{InterfaceView.Address,InterfaceView.Enable,InterfaceView.Data}){
                    SetTargetPreference(key,-1);
                    var target=AutoTarget;
                    await frame(kind+"-"+key);
                    check(target is {Memory:true}&&target.Boundary==(linked&&driver!=2)&&target.Wire>=0&&
                        F.Values[target.Wire]==(key==InterfaceView.Address?0:1),kind+" "+key+" actual bus lane and direction");
                    if(x.Load&&key==InterfaceView.Data){
                        accepted=VisibleLoad();
                        check(accepted is {Register:10,Word:21,Lane:0,Bit:1,WriteCycle:0}&&
                            accepted.Token==x.Issue.Token&&accepted.ReadCycle==x.Cycle&&accepted.Split==target!.Boundary&&
                            accepted.Bus==(driver==2?"OutData":linked?"rd_data":"DM.Data"),expected+" accepted word provenance");
                    }else check(VisibleLoad()==null,expected+" no transfer tag on "+kind+" "+key);
                    bool verified=m.Net>=2&&m.Cell>=0&&m.Chip!.Nets.Contains(m.Net);
                    if(target!.Boundary)check(verified&&m.D.Header.Ports.GetValueOrDefault(target.Port,-1)==m.Net,"exact signal at "+target.Port);
                    else check(verified&&(m.S.WireOf[m.Net]==target.Wire||m.S.UnitOf[m.Cell]==target.Unit)||
                        m.Cell==-1&&followNotice.Length!=0,"internal mapped or explicitly absent "+SiteTag(q)+" "+followNotice);
                    if(verified)check(m.V[m.Net]==F.Values[target.Wire],kind+" actual signal value");
                    CheckSource(m);
                }
                if(x.Load&&linked){
                    var revision=F.Revision;
                    await tap("play-operation");press("追到 Cache 原图");await layout();await frame("linked-cache");
                    check(Atlas.Root==F.Cache&&F.Revision==revision&&C.Scope==3&&quad!.Inside.D.Key==(driver==2?expected:"cache"),
                        "correct same-chip or separate cache drawing");
                    if(driver==2){ChartDomain(false,true);ResumeAutoPick(quad!);Sync();}
                    else{await tap("play-operation");press("返回 CPU 观察点");await layout();}
                    check(Atlas.Root==F.Cpu&&quad!.Inside.D.Key==expected&&F.Revision==revision,"back at same CPU clock");
                    q=quad!;m=q.Inside;
                }
            }
            if(x.RegisterWrite&&x.Destination==10){
                seenWb=true;
                FocusStage(4);await frame("wb-10");
                check(AutoTarget is {Reg:10,Lane:0,Role:TargetRole.Register}&&m.Cell>=0&&m.Chip!.M.Sequential&&
                    m.S.UnitOf[m.Cell]==RegisterGate(10,0)&&F.Gpr(10)==0&&x.Data==21,"true target R10[0]");
                var receipt=VisibleLoad();
                check(receipt!=null&&accepted!=null&&receipt==(accepted with{WriteCycle=C.Cycle})&&x.Wb.Token==receipt.Token&&
                    (!C.Piped||x.Issue.Token!=receipt.Token),expected+" match accepted MEM to WB, not concurrent issue");
                CheckSource(m);QuadFollow();var frozen=(m.Cell,m.Mos,m.Net);
                SetSpace(SpaceMode.Lead,2);await layout();await tap("quad-stage-3");await tap("quad-stage-4");
                check(!following&&frozen==(m.Cell,m.Mos,m.Net)&&C.Scope==4,"datapath stage tabs preserve manual pin");
                Run(()=>OneEdge());await frame("wb-sampled");CheckSource(m);
                check(receipt!=null&&WriteSource(10,0)==(receipt with{Sampled=true})&&VisibleLoad()==null,
                    expected+" stored receipt preserved independently of manual focus");
                check(frozen==(m.Cell,m.Mos,m.Net)&&m.Old[m.Net]==0&&m.V[m.Net]==1&&F.Gpr(10)==21,"same FF after edge");
                break;
            }
            Run(()=>C.Tick());
        }
        check(seenRead&&seenWrite&&seenWb,"all three accepted events");
        if(system){
            var trial=edgeLessons.First(e=>e.Pipe==pipe&&e.Demo==(pipe?3:1));
            LoadEdgeLesson(trial);
            if(!following)QuadFollow();FocusStage(3);await frame("blocked-mem");
            check(VisibleLoad()==null&&AutoTarget is {Memory:false}&&C.Observe() is {Accepted:false}&&(!pipe||C.Held),"held or faulted request does not access memory");
            FocusStage(4);await frame("blocked-wb");
            check(VisibleLoad()==null&&AutoTarget is {Role:TargetRole.System or TargetRole.Quiet}&&!C.Observe().RegisterWrite,
                "no imaginary general register write during wait or TLB exception");
        }
        check(true,"INTERFACES COMPLETE");
    }
    async Task ReviewFilm(Action<bool,string> check,Func<string,Task> frame,Func<Task> layout,Func<string,Task> tap){
        var demo=Asm.Demos[0];SetProfile(false);Switch(Mode.Single);LoadProgram(Asm.Compile(demo.Source),demo.Title);
        C.Seek(3);C.JumpScope(4);ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,4);
        ReadAs(Audience.Watch);await layout();
        var q=quad!;var m=q.Inside;
        QuadFit(4);ToggleImmersion();await layout();
        var v=volume!;var a=v.Camera;
        var held=(F.Revision,m.Cell,m.Mos,m.Net,q.Frames[4],a.X,a.Y,a.Z,a.Span,a.Pitch,a.Yaw);
        await tap("space-volume-plain");await frame("01-materials");
        check(v.Plain&&v.Tier==0,"whole unmarked projection");
        SetTraceMode(q,TraceView.Dependency);await frame("02-dependency");
        SetTraceMode(q,TraceView.Toggle);await frame("03-transitions");
        check(!v.Plain&&held==(F.Revision,m.Cell,m.Mos,m.Net,q.Frames[4],a.X,a.Y,a.Z,a.Span,a.Pitch,a.Yaw),
            $"same camera, clock, selected gate and viewport {held}");
        previousRoutes=true;
        play.Interval=TimeSpan.FromSeconds(55);play.Start();var before=(byte[])m.V.Clone();var prior=(byte[])m.Old.Clone();
        PlayTick();await layout();
        check(v.Previous is {Count:>0}&&v.Previous.All(n=>n>=2&&before[n]!=prior[n]&&m.D.NetRoutes[n].Length>0)&&v.HistoryPixels>0,
            $"overlay uses only actual previous switched routes, {v.Previous?.Count} nets / {v.HistoryPixels} projected pixels");
        await frame("04-history");Stop();await frame("05-paused");
        check(!v.HistoryVisible&&v.Previous==null&&!orbit.IsEnabled&&ShowOverlays,"pause restores one sample");
        Run(()=>C.Undo());await frame("06-undo");
        check(C.Cycle==4&&C.Scope==0&&v.Previous==null&&!v.HistoryVisible,"rewind starts at IF with no residue");
        FocusStage(4);await frame("06-undo-wb");
        check(C.Cycle==4&&(m.Cell,m.Mos,m.Net)==(held.Cell,held.Mos,held.Net)&&!v.HistoryVisible,"same physical WB endpoint after choosing WB again");
        play.Interval=TimeSpan.FromSeconds(55);play.Start();PlayTick();ReadAs(Audience.Debug);
        check(v.Previous==null,"debug drops optical history");
        Stop();ReadAs(Audience.Watch);await layout();SetSpace(SpaceMode.Full,1);await layout();
        await tap("play-contacts-fold");await frame("07-full-contacts");await tap("play-contacts-fold");
        check(!ShowPinList,"immersive contacts toggle remains accessible");SetSpace(SpaceMode.Full,4);await layout();
        var locked=q.Frames[4];scene.FocusTarget("");keepControls=false;drift=true;
        play.Interval=TimeSpan.FromSeconds(55);play.Start();StartMotion();WakeControls();
        double yaw=a.Yaw;var timer=Stopwatch.StartNew();
        while(ShowOverlays&&timer.Elapsed.TotalSeconds<5){await Task.Delay(65);await layout();}
        check(!ShowOverlays&&q.Frames[4]==locked&&a.Yaw!=yaw&&scene.Zones.All(z=>!z.Key.StartsWith("space-full-")),
            "idle controls disappear without resizing and slow orbit advances");
        await frame("08-orbit");WakeControls();await layout();await tap("space-full-2");
        check(!play.IsEnabled&&ShowOverlays&&q.Frames[4]==locked,"wake and pause in same viewport");
        await tap("space-full-11");check(!immersive,"exit available");
        check(true,"FILM COMPLETE");
    }
}

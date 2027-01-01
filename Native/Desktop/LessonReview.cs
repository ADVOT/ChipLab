using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    async Task ReviewLoadLesson(Action<bool,string> check,Func<string,Task> frame,Func<Task> layout,Func<string,Task> tap,Action<string> press){
        InstallLoadLesson();
        var t=Tour!;
        check(t!=null&&t.Single is {Store:3,Read:4,Write:4,Execute:5,Finish:5,Stored:21,Loaded:21,A:21,B:21,Y:42,Saved:42,Register:10,Destination:16}&&
            t.Pipe is {Store:6,Read:7,Write:8,Execute:8,Finish:10,FromA:1,FromB:1,Stalled:true,Bubble:true,BeforeAdd:0,A:21,B:21,Saved:42},
            $"independent traces {t?.Single} / {t?.Pipe}");
        await frame("single-00-start");
        await tap("play-guide-index");await frame("single-00-index");CloseSheet();await layout();
        await tap("play-guide-run");check(lessonClock.IsEnabled,"lesson auto play enabled");
        await tap("play-guide-run");check(!lessonClock.IsEnabled&&C.Cycle==3,"lesson pausable");
        foreach(bool pipe in new[]{false,true}){
            if(pipe){
                GoToLesson(0);await layout();await tap("play-guide-compare");await frame("both-traces");
                press("查看流水线同一步");await layout();
                check(C.Piped&&Tour==t&&C.Cycle==6,"switch to the same instruction event");
            }
            var steps=t!.Steps(pipe);
            var earlier=F.Revision;
            foreach(var (pos,point) in steps.Index()){
                if(pos>0)await tap("play-guide-next");
                string name=(pipe?"pipe":"single")+"-"+(pos+1).ToString("D2")+"-"+point;
                await frame(name);
                check(OnLessonStep(t)&&t.Index==pos&&C.Piped==pipe,"at "+name+" with the right sample");
                var q=quad!;var m=q.Inside;
                if(point==LoadPoint.WriteBus)earlier=F.Revision;
                if(point is LoadPoint.Word or LoadPoint.Loop or LoadPoint.Before){
                    check(F.Revision==earlier&&m.Cell==m.S.PickOf(RegisterGate(10,0))&&F.Gpr(10)==0,"same placement, no clock for "+name);
                    if(point==LoadPoint.Word)check(Atlas.Here is {Kind:ChartKind.Bits,Bit:0},"Logisim register bit");
                    if(point==LoadPoint.Loop){
                        var b=CompareBit(q);check(b is {Lane:0,Word:10},"verified feedback loop");
                        var f=b!.Value.Loop;var mux=m.D.Chips[f.Mux];var ff=m.D.Chips[f.Dff];
                        check(m.Local(mux)[f.SelPin]==1&&m.Local(mux)[f.DataPin]==1&&m.Local(ff)[f.DPin]==1&&m.Local(ff)[f.QPin]==0,"select, A1, D, Q");
                        foreach(string pin in bitPins){
                            await tap("compare-pin-"+pin);
                            check(overlay?.Tag is MaskWalk g&&g.Graph.OpenCuts==0&&g.Graph.ComponentCount==1&&F.Revision==earlier,
                                name+" "+pin+" connected on current physical die");
                            await frame(name+"-wire-"+pin);CloseSheet();await layout();
                        }
                    }
                    if(point==LoadPoint.Before)check(volume?.Pair!=null&&m.Fet!=null,"CMOS before clock");
                }
                if(point==LoadPoint.After)check(m.Fet!=null&&volume?.Pair!=null&&F.High&&F.Gpr(10)==21&&m.Old[m.Net]==0&&m.V[m.Net]==1,"sampled Q on same device");
                if(point==LoadPoint.After){
                    var current=(F.Revision,C.History[^1],C.History.Count);
                    t.Lane=2;GoToLesson(pos);await layout();
                    check(current==(F.Revision,C.History[^1],C.History.Count)&&m.S.UnitOf[m.Cell]==RegisterGate(10,2),"lane change stays at same sampled edge");
                    t.Lane=0;GoToLesson(pos);await layout();
                }
                if(point==LoadPoint.Sum)check((pipe?F.Bus("E_FA")==21&&F.Bus("E_FB")==21&&F.Gpr(10)==0:F.Gpr(10)==21)&&F.Word(F.Cpu.Sub("ALU").Port("outputA"))==42,"actual ALU input source and result");
                if(point==LoadPoint.Result)check(F.Gpr(16)==42&&F.High&&Atlas.Here is {Kind:ChartKind.Bits, Bit:1}&&
                    lead==3&&m.S.UnitOf[m.Cell]==RegisterGate(16,1)&&m.Old[m.Net]==0&&m.V[m.Net]==1,"actual final commit and selected changed bit of R16");
                if(point==LoadPoint.WriteBus&&!pipe)await ReviewBitTrip(check,frame,layout,tap);
            }
            await tap("play-guide-prev");check(OnLessonStep(t),"previous step restores correct sample");
        }
        var next=t!.Steps(true);
        GoToLesson(Array.IndexOf(next,LoadPoint.Sum));await layout();
        var tapSite=quad!.Inside;
        tapSite.Break=FirstOutput(tapSite.D.Chips[tapSite.S.PickOf(RegisterGate(10,0))]);
        check(tapSite.Break>=2&&quad.Main.Break==tapSite.Break&&quad.Outside.Break==tapSite.Break&&tapSite.V[tapSite.Break]==0,
            "same Q breakpoint in all cameras, initially low");
        ToggleExplanations();NextExplanation();await layout();
        check(tourInterrupted&&!lessonClock.IsEnabled&&F.High&&F.Gpr(10)==21,$"automatic guide stops at physical Q change before refreshing views: hold={tourInterrupted}, playing={lessonClock.IsEnabled}, high={F.High}, r10={F.Gpr(10)}, Q={tapSite.V[tapSite.Break]}");
        tapSite.Break=-1;
        await tap("play-guide-quit");check(Tour==null,"free navigation after guide");
        check(true,"LESSON COMPLETE");
    }
    async Task ReviewBitTrip(Action<bool,string> check,Func<string,Task> frame,Func<Task> layout,Func<string,Task> tap){
        var original=quad!;var saved=original.Inside;
        var anchor=F.Revision;var history=C.History.Count;
        var at=(saved.Cell,saved.Mos,saved.Net,saved.Node,space,lead,following);
        var from=Atlas;
        var selected=SelectedBit(original);
        check(selected is {Lane:0,Word:10},"bit entry by selected physical site");
        if(scene.Zones.Any(z=>z.Key=="play-drill"))await tap("play-drill");else StartBitWalk(original,selected!.Value);
        await layout();
        for(int page=0;page<bitStops.Length;page++){
            if(page>0)await tap("play-guide-next");
            await frame("drill-"+page);
            check(bitWalk?.Page==page&&F.Revision==anchor&&C.History.Count==history,"visit "+bitStops[page]+" without clock");
            if(page==0){quad!.Package.Zoom=1.29;quad.Package.Pan=new(11,-23);quad.Package.Recalc();}
            if(page==4)check(Atlas.Here is {Kind:ChartKind.Bits,Bit:0},"word in original schematic");
            if(page==5)check(CompareBit(quad) is {Word:10,Lane:0},"same bit on feedback page");
            if(page==6)check(Atlas.Here.Kind==ChartKind.Cell&&quad!.Inside.Cell==saved.Cell,"placement and schematic linked");
            if(page==7)check(volume!.View==Specimen.Wiring&&volume.Trail!=null,"GDS connection");
            if(page==8)check(volume!.Pair!=null&&quad!.Inside.DeviceId==205859,"direct output pair");
        }
        for(int j=bitStops.Length-2;j>=0;j--){
            await tap("play-guide-prev");
            check(bitWalk?.Page==j&&F.Revision==anchor,"return "+bitStops[j]+" without clock");
        }
        check(quad!.Package.Zoom==1.29&&quad.Package.Pan==new Vector(11,-23),"revisit user camera");
        await tap("play-guide-back");
        check(quad==original&&bitWalk==null&&from==Atlas&&at==(saved.Cell,saved.Mos,saved.Net,saved.Node,space,lead,following)&&anchor==F.Revision,"source state restored");
        await frame("drill-restored");
    }
}

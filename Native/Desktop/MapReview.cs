using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    async Task CheckCircuitMap(Action<bool,string> check,Func<string,Task> save,Func<Task> layout,Action<Sketch,string> click,Action<string> press){
        foreach(string model in new[]{"cpu","pipe","wired","lru"}){
            var file=LogicFile.Load(App.ModelFolder,model);
            var art=CircuitArt.Load(file);
            check(art.Pages.Count==file.Modules.Length&&art.Components==file.Modules.Sum(x=>x.Parts.Length)&&
                art.Wires==file.Modules.Sum(x=>x.Wires.Length)&&art.Shapes>3000&&art.Labels>500&&art.Segments>100000,
                $"{model}: {art.Pages.Count} sheets, {art.Components} components, {art.Wires} wire spans, {art.Shapes} shapes, {art.Labels} labels");
        }
        Switch(Mode.Single);ChangeView(Area.Board);
        long start=F.Revision;OpenOriginal();await layout();
        check(quadOpen&&quad is {Diagram:true}&&space==SpaceMode.Lead&&lead==3&&F.Revision==start,"instant sheet access from board without running a clock");
        ChangeView(Area.Board);
        Demos();await layout();press("原图追踪");await save("260-lesson");
        check(C.Scope==4&&C.Cycle==1&&F.Gpr(8)==0&&quadOpen&&space==SpaceMode.Lead&&lead==3&&Atlas.Here.Lane==5&&
            ChartDataPath(Atlas) is {Selected:>=0} w&&ChartDestinationName(w.Selected)=="$t0 [5]","writeback lab button preselects the actual destination and stops before the edge");
        ChartHome(Atlas);ChangeView(Area.Cpu,3);
        await save("260-circuit");
        var s=Atlas;var grf=F.Cpu.Sub("GRF-32");
        var word=Book[grf.Child!].Word.Single(x=>x.Value==8).Key;
        var storage=word.Child!.Parts.Single(x=>x.Name=="Register");
        var q5=storage.Pins[0][5];int dff=F.Drivers[q5];
        long epoch=F.Revision;int pcStage=C.Scope;
        check(s.Path.Count==1&&s.Root==F.Cpu&&s.Here.Kind==ChartKind.Sheet&&F.Gpr(8)==0&&
              mapWrites.Contains(word.Id)&&mapNext.Contains(q5)&&F.Preview[q5]==1&&C.WriteReg==8&&C.WriteData==32,
              "001 / CPU full page, control enables, future $t0[5] and old Q");
        Zone Find(string name)=>scene.Zones.LastOrDefault(x=>x.Key==name)??
            throw new Exception("missing "+name+" at "+s.Here.Name+" | "+string.Join(", ",scene.Zones.Where(z=>z.Key.StartsWith("map-")).Select(z=>z.Key).Take(14)));
        async Task Click(string key){click(scene,"map-"+key);await layout();}
        async Task EnterZone(string key){
            var z=Find("map-"+key);Point pt=ChartCenter(z.Area);
            if(!StudyClick(pt,true,z))(z.DoubleClick??throw new Exception("cannot enter "+key))();
            await layout();
        }
        async Task Expand(Part p)=>await EnterZone("part-"+p.Id);
        void Fixed(string mark)=>check(epoch==F.Revision&&pcStage==C.Scope&&C.History.Count==0&&F.Gpr(8)==0,mark+" kept sample B0");
        await Click("part-"+grf.Id);await Click("ports");
        var port=Array.FindIndex(grf.Symbol.Ports,t=>t.Pin=="WD");
        check(port>=0&&ChartRows(s).Any(z=>z.Key=="port-"+port&&z.Label.Contains("00000020")),"WD data points to 0x20");
        ChartRows(s).Single(x=>x.Key=="port-"+port).Select!();await layout();
        var src=ChartRows(s).Where(x=>x.Select!=null).ToArray();
        check(s.Menu==RouteMode.Sources&&src.Length>0&&s.Here.Bus!=null&&SameBus(s.Here.Bus,grf.Pins[port]),"WD upstream follows shared thread IDs");
        await save("261-upstream");
        src[0].Select!();await layout();
        check(s.Here.Mark!=grf&&s.History.Count>0,"selected input resolves driver");ChartBackLink(s);await layout();
        check(s.Here.Mark==grf,"back to GRF");await Click("home");
        SetSpace(SpaceMode.Lead,3);await layout();
        check(quad is {Diagram:true}&&s.Here.Block==F.Cpu,"new L3 defaults to original sheet in study mode");
        var q=quad!;var index=ChartIndex()!;AuditCircuitMap(check);
        check(index.Main(dff)>=0&&index.Teacher(index.Main(dff))==dff&&index.Matches(dff).Length>=2,
              $"CPU post-route links {index.Owned} direct / {index.Helpers} helper / {index.Missing} without primary / {index.StorageBits} IM");
        check(ChartActual(s)==q.Inside.Cell&&q.Main.Cell==q.Inside.Cell,"sheet sidebar follows the same instance, including multi-bit MUX");
        await save("262-study");
        int wd=grf.Pins[port][5];
        ChartPoint(s,grf,grf.Pins[port],port,false);await layout();await Click("lane-5");
        check(s.Here.Tapped&&s.Here.Lane==5&&s.Here.Bus is [var at]&&at==wd&&ChartValue(s,[wd])==1&&
            s.TraceWire==wd&&ChartActual(s)==index.Main(F.Drivers[wd]),"WD[5] lane selects a physical driver");
        await Click("writes");await save("262-dest");
        var path=ChartDataPath(s)!;
        check(path.Stops.Count==1&&path.Selected==dff&&path.Path[^1]==dff&&path.Visible.Contains(wd)&&
              F.Values[F.Units[dff].A]==1,"WD[5] structurally reaches only the enabled $t0[5] D input");
        await Click("action-dest-end");
        check(s.Here.Kind==ChartKind.Logic&&s.Here.Gate==dff&&s.Here.Bit==5&&s.Here.Place==index.Main(dff),"data destination opens the exact storage gate");
        ChartBackLink(s);await layout();
        check(s.Here.Mark==grf&&s.Here.Lane==5&&s.Here.Bus is [var back]&&back==wd&&F.Revision==epoch,"return from storage preserves WD lane and clock");
        await Click("writes");await Click("action-dest-step-0");
        check(s.Here.Gate==path.Path[0]&&F.Units[s.Here.Gate].Kind==Kind.Mux,"a selected data-path hop opens its actual MUX");
        ChartBackLink(s);await layout();
        var wbDrive=F.Units[path.Path[0]];
        int blocked=F.Values[wbDrive.C]==0?wbDrive.B:wbDrive.A;
        var branch=new CircuitDestinations(F);branch.Query(Flow,blocked,31);
        check(wbDrive.A!=wbDrive.B&&branch.Stops.All(t=>t.Unit!=dff),"unselected MUX input has no path to the destination");
        await Click("downstream");
        ChartRows(s).Single(x=>x.Key=="into-"+port).Select!();await layout();
        check(s.Here.Block==grf.Child&&s.Here.Tapped&&s.Here.Lane==5&&s.Here.Bus is [var inner]&&inner==wd,"tap preserved at the corresponding pin deep in GRF");
        ChartBackLink(s);await layout();
        check(s.Here.Block==F.Cpu&&s.Here.Pin==port&&s.Here.Lane==5&&s.Here.Tapped,"tap and exact subcircuit pin restored from history");
        await Click("lanes-all");check(!s.Here.Tapped&&SameBus(s.Here.Bus,grf.Pins[port]),"whole bus restored");
        var im=F.Cpu.Sub("IM");var ctl=F.Cpu.Sub("Controller");int code=ctl.Port("OpCode")[3];
        int outPort=Array.FindIndex(im.Pins,b=>b.Length==32&&b[29]==code);
        ChartPoint(s,im,im.Pins[outPort],outPort,false);await layout();await Click("lane-29");await Click("downstream");
        var dec=ChartRows(s).First(x=>x.Key.StartsWith("end-"+ctl.Id+"-"));
        check(dec.Detail.Contains("[3]")&&s.Here.Lane==29,"real splitter routes instruction bit 29 to opcode bit 3");
        dec.Select!();await layout();await save("262-threads");
        check(s.Here.Mark==ctl&&s.Here.Lane==3&&s.Here.Bundle?.Length==6&&s.Here.Bus is [var decoded]&&decoded==code,
            "lane changed from 29 to 3 while thread ID remained unchanged");
        var teaching=F.Drivers[code];
        ChartRows(s).Single(x=>x.Key=="thread-gate").Select!();await layout();
        check(s.Here.Gate==teaching&&s.Here.Kind==ChartKind.Logic&&index.Teacher(ChartActual(s))==teaching,
            "selected thread opens its routed driver, not a different bit");
        check(ChartSlots([13,15,13,13,13],13)=="[0,4…2]","repeat slots retained including non-contiguous aliases");
        Fixed("Bus, splitter and cross-sheet tracing");
        await Click("home");
        var node=ChartCenter(BoundsOf(grf.Shape().Box));
        var pivot=s.Here.View.Transform.Transform(node);
        check(scene.Hit(pivot)?.Key=="map-part-"+grf.Id,"GRF hit is visible, unobstructed at true coordinates");
        for(int k=0;k<17&&s.Path.Count==1;k++){QuadWheel(pivot,1);await layout();}
        check(s.Path.Count==2&&s.Here.Block==grf.Child&&s.Path[0].View.Zoom>1,"scroll into GRF with parent camera retained");
        await save("263-grf");
        var top=s.Path[0].View.Transform;
        for(int k=0;k<3&&s.Path.Count==2;k++){QuadWheel(ChartCenter(s.Field),-1);await layout();}
        check(s.Path.Count==1&&s.Here.View.Transform==top,"zoom out restores the parent transform");
        await Click("home");await Expand(grf);
        SetSpace(SpaceMode.Full,3);await layout();
        await Expand(word);await save("264-word");
        await Expand(storage);
        check(s.Here.Kind==ChartKind.Bits&&s.Here.Entrance==storage&&s.Path.Count==4,"GRF → R8 → 32 bit register");
        await Click("bit-5");await save("265-bits");
        check(s.Here.Bus is [var n]&&n==q5&&q.Inside.Cell==index.Main(dff),"bit 5 ↔ actual DFF instance");
        await Click("break");await Click("action-change");await Click("action-commit");await Click("close");
        await EnterZone("bit-5");await save("266-feedback");
        var loop=index.Loop(dff);
        check(loop!=null&&s.Here.Kind==ChartKind.Logic&&s.Here.Gate==dff&&s.Here.Bit==5,"verified Q → MUX.A0 / MUX.X → D feedback");
        await EnterZone("ff-mux");
        check(s.Here.Kind==ChartKind.Cell&&s.Here.Place==loop!.Mux&&index.Teacher(loop!.Mux)==dff,"logical FF maps to separate enable MUX");
        var muxMaster=q.Inside.D.Chips[loop!.Mux].M;
        var plan=ChannelDrawing(muxMaster);
        check(plan.Valid&&plan.Edges.Length==muxMaster.Mos.Length&&plan.Lines.Sum(x=>x.Count)==2*plan.Edges.Length&&
              scene.Zones.Count(z=>z.Key.StartsWith("map-channel-"))==plan.Edges.Length,"CMOS switch network, all MOS shown with D/S endpoints");
        await Click("channel-0");await Click("terminal-G");
        check(s.Here.Node==muxMaster.Mos[0].Gate&&q.Main.Cell==loop.Mux,"same local MOS node on both views");
        await save("267-cmos");await Click("network");
        await Click("silicon-site-0");await Click("mos-0");await save("267-cell");
        var active=q.Inside;int id=active.DeviceId;
        check(active.Cell==loop!.Mux&&active.Mos==0&&id==q.Main.DeviceId&&id==q.Outside.DeviceId,"selected real transistor matches inside, outside and authority");
        await Click("physical");await save("268-pair");
        check(space==SpaceMode.Pair&&leftPair==3&&rightPair==4&&active.DeviceId==id&&s.Here.Place==loop!.Mux,"mapped gate / same transistor on mask");
        Fixed("Zoom, trace, register, physical pairing");
        Run(()=>C.Tick());await layout();
        check(F.Gpr(8)==32&&F.Values[q5]==1&&ChartFlips(s,[q5])==1&&ChartWatch.Items.Count==2&&ChartWatch.Items.All(x=>x.Hits==1),"commit and rising Q both fire once");
        check(s.Here.Place==loop!.Mux&&active.DeviceId==id&&active.S.Epoch==q.Revision,"same selection at next edge");
        Run(()=>C.Tick());await layout();
        check(C.Retired==2&&ChartFlips(s,[q5])==0&&ChartWatch.Items[0].Hits==1&&ChartWatch.Items[1].Hits==2,"writing 32 twice is not a second Q transition");
        Run(()=>C.Undo());await layout();
        check(C.Retired==1&&ChartWatch.Items[1].Hits==2&&active.DeviceId==id,"undo retains location without firing");
        SetSpace(SpaceMode.Full,3);await layout();await Click("break");await save("269-break");
        await Click("action-remove-0");await Click("action-remove-0");await Click("close");
        check(!ChartHasStop,"clear both local conditional stops");
        await Click("up");await Click("mode");await save("270-toggle");
        check(ChartMode(s)==TraceView.Toggle&&s.Here.Kind==ChartKind.Logic&&ChartFlips(s,[q5])==1,"stable changes distinguished after undo");
        long beforeEvent=F.Revision;int eventClock=C.Cycle;var pageBefore=s.Here;
        QuadEventStart(false);await layout();
        var wave=q.Main.Wave??throw new Exception("缺少传播回放");
        check(wave.Timed&&q.Diagram&&MapTransient&&pageBefore==s.Here&&ChartActual(s)==loop.Mux&&q.Main.Cell==loop.Mux,
            "SDF keeps the original sheet, lane and active feedback MUX");
        int outNet=index.Driven.Net(q5);
        int change=wave.FindDrive(outNet,0,1);
        check(change>=0,"Q5 has a physical transition");
        wave.Seek(change);QuadEventRefresh();await layout();
        check(ChartValue(s,[q5])==1&&ChartValue(s,[q5],true)==0&&ChartFlips(s,[q5])==1&&
            ChartValue(s,[q5])==q.Inside.V[outNet],"sheet reads transition from this SDF driver event");
        await save("270-sdf");
        await Click("writes");
        check(ChartDataPath(s)==null&&ChartRows(s).All(r=>r.Key!="dest-end"),"stable destination prediction disabled during SDF events");
        await Click("writes");
        QuadOpenTier(3);await layout();
        check(!quadOpen&&MapTransient&&ChartEventScope?.Wave==wave&&s.Here==pageBefore&&ChartValue(s,[q5])==1,"propagation event preserved in single-layer debug");
        ChartReplay(-1);await layout();check(wave.Index==change-1&&ChartValue(s,[q5])==0,"single sheet event back step");
        ChartReplay(1);OpenOriginal();await layout();q=quad!;
        check(quadOpen&&wave.Index==change&&q.Main.Wave==wave&&s.Here==pageBefore&&ChartValue(s,[q5])==1,"event and selected lane retained in original linked view");
        SetSpace(SpaceMode.Full,3);await layout();
        wave.Seek(-1);QuadEventRefresh();await layout();
        check(ChartValue(s,[q5])==0&&C.Retired==1&&F.Gpr(8)==32,"event rewind does not rewind CPU");
        q.Main.Wave=null;QuadEventRefresh();await layout();
        check(C.Cycle==eventClock&&F.Revision==beforeEvent&&ChartValue(s,[q5])==1,"return to steady sample without a clock");
        await Click("local");await layout();check(!q.Diagram&&scene.Zones.Any(z=>z.Key=="quad-gate"),"legacy local gate preserved");
        ChartToggle();await layout();check(q.Diagram&&s.Here.Block==word.Child,"local switch retains position");
        await Click("home");await layout();
        check(s.Path.Count==1&&C.Retired==1,"reset camera only");
        var repeater=index.Die.Chips.First(c=>index.Teacher(c.Index)<0&&index.ProgramWire(c.Index)<0&&c.M.Name.StartsWith("buf_")&&c.M.Mos.Length>0);
        QuadChoose(repeater.Index);await layout();
        check(q.Diagram&&ChartActual(s)==repeater.Index&&s.Here.Gate<0,"physical-only buffer kept distinct from its teaching driver");
        ChartRows(s).Single(x=>x.Key=="real-cell").Select!();await layout();
        check(s.Here.Kind==ChartKind.Cell&&s.Here.Place==repeater.Index&&s.Here.Gate<0&&ChartActual(s)==q.Inside.Cell,
            "unowned cell supports CMOS and pin inspection without inventing a symbol");
        await Click("upstream");await layout();
        var peer=ChartRows(s).First(x=>x.Key.StartsWith("peer-"));
        int peerJ=int.Parse(peer.Key.Split('-')[2]);
        peer.Select!();await layout();
        check(q.Diagram&&ChartActual(s)==peerJ&&q.Inside.Cell==peerJ&&beforeEvent==F.Revision,"physical peer navigation preserves the original event and the diagram");

        var supply=index.Die.Chips.First(c=>c.M.Name=="decap_12");
        QuadChoose(supply.Index,0);await layout();
        ChartRows(s).Single(x=>x.Key=="real-cell").Select!();await layout();
        check(ChartActual(s)==supply.Index&&ChannelDrawing(supply.M).Decap&&s.Here.Gate<0&&
            scene.Zones.Count(z=>z.Key.StartsWith("map-channel-"))==2,"two real decoupling devices without a fictitious gate");
        check(s.Path.Count==2&&s.Here.Detached&&s.Mini.IsEmpty&&scene.Zones.Any(z=>z.Key=="map-physical-mini")&&
            chipPreviews.GetValue(index.Die,ReadPhysicalMini).Image!=null,"decap has no fictitious GRF ancestry and is located on the correct GDS overview");
        await Click("channel-1");await Click("terminal-D");await save("270-decap");
        check(s.Here.Node==supply.M.Mos[1].Source&&q.Inside.DeviceId==supply.FirstDevice+1&&
            ChartRows(s).All(r=>r.Key!="device-lab"),"D and S are the same node and there is no data output");
        await Click("network");
        check(s.Here.Place==supply.Index&&q.Inside.DeviceId==supply.FirstDevice+1,"decap table retains device");
        // Pipeline uses the course-derived pipelined drawing and the routed carry chain.
        Switch(Mode.Pipeline);
        Demos();await layout();press("原图追踪");await save("271-lesson");
        check(C.Piped&&C.Scope==4&&F.Gpr(8)==0&&C.Writing&&C.Slots[4].Op=="addiu"&&
            ChartDataPath(Atlas) is {Selected:>=0} pw&&ChartDestinationName(pw.Selected)=="$t0 [5]",
            "pipeline lesson finds the actual WB cycle rather than reusing the single-cycle clock");
        var wbBranch=ChartDataPath(Atlas)!.OnSheet(Book[F.Cpu]);
        var writeBus=F.Cpu.Bus("RegData");
        check(wbBranch.Bridges.Count==0&&wbBranch.Spans.Count>0&&
            wbBranch.Receivers.Contains(F.Cpu.Sub("GRF-32"))&&
            wbBranch.Spans.Any(line=>line.Bits.SequenceEqual(writeBus)&&Math.Abs(line.Segment.Ends[2]-line.Segment.Ends[0])>2000),
            "WB reaches GRF.WD without a tunnel, over the long return wire");
        ChartHome(Atlas);
        var demo=Asm.Demos[1];
        LoadProgram(Asm.Compile(demo.Source),demo.Title);
        C.Seek(5);C.JumpScope(2);Sync();
        SetSpace(SpaceMode.Full,3);await layout();s=Atlas;q=quad!;
        AuditCircuitMap(check);
        check(s.Root==F.Cpu&&s.Path.Count==1&&q.Diagram&&C.Piped&&C.Slots[2].Valid&&C.Slots[2].Label.Contains("addu"),
            "pipeline top sheet at dynamic addu in EX");
        var pipeEpoch=F.Revision;var slot=C.Slots[2];int token=slot.Token;
        await Click("trail");await Click("action-track");
        check(tracked==token&&ChartMask(s)==4&&F.Revision==pipeEpoch,"track EX token without resetting execution");
        await Click("action-signals");await save("271-pipeline");
        var dataEX=new CircuitDestinations(F);int ex31=F.Cpu.Sub("ALU").Port("outputA")[31];
        dataEX.Query(Flow,ex31,ChartMask(s));
        check(dataEX.Stops.Count>0&&dataEX.Stops.All(t=>F.Owner(t.Unit).Parent==F.Cpu&&
            (Flow.Captures[t.Unit]&4)!=0&&F.Units[t.Unit].Kind==Kind.FlipFlop)&&
            dataEX.Stops.All(t=>F.Owner(t.Unit).Parent.Name!="GRF-Word"),"EX data stops at a pipeline register without skipping to WB");
        var bridges=Book[F.Cpu].Bridges;
        var fa=F.Cpu.Bus("E_FA");var fb=F.Cpu.Bus("E_FB");var opB=F.Cpu.Bus("E_OpB");
        var page=Book[F.Cpu];
        bool RealWire(int[] bus)=>page.Wires.Any(w=>SameBus(w.Bits,bus)&&page.Direction.Sense(w)!=0);
        check(!bridges.Any(t=>t.Label is "E_FA" or "E_FB" or "E_OpB")&&
              RealWire(fa)&&RealWire(fb)&&RealWire(opB)&&SameBus(fa,F.Cpu.Sub("ALU").Port(1))&&
              page.Endpoints(fb).Any(x=>x.Load&&x.Part.Name=="Register")&&
              page.Endpoints(fb).Any(x=>x.Load&&x.Part.Name=="Multiplexer"&&SameBus(x.Part.Pins[^1],opB))&&
              SameBus(opB,F.Cpu.Sub("ALU").Port(2)),"direct E_FA, E_FB fanout and E_OpB use distinct ordered buses");
        await Click("tunnels");check(!scene.Zones.Any(z=>z.Key.StartsWith("map-tunnel-")),"only original segments when tunnel guide off");
        await Click("tunnels");
        var stage=InstructionWalk.Inspect(C,Flow,2);
        int which=Array.FindIndex(stage.Buses,b=>b.Label=="C1…C32");
        check(which>=0&&stage.Buses[which].At(15)==1&&stage.Buses.Single(b=>b.Label=="Sum").Value==0x80000000&&
            stage.Buses.Single(b=>b.Label=="ALU A").Value==0x7fffffff&&stage.Buses.Single(b=>b.Label=="ALU B").Value==1,
            "forwarded operands 7FFFFFFF+1 and propagated C16");
        ChartRows(s).Single(x=>x.Key=="sample-"+which).Select!();await save("272-adder");
        int carry=stage.Buses[which].Unit(F,15);
        check(s.Here.Kind==ChartKind.Logic&&s.Here.Bit==15&&s.Here.Gate==carry&&s.Here.Bus is [var c16]&&c16==F.Units[carry].Y&&F.Values[c16]==1&&ChartItem(s).StartsWith("C16")&&q.Inside.Cell==QuadCarry(q.Inside,15)&&F.Revision==pipeEpoch,"EX → teaching C16 → routed carry");
        await Click("carry-out");
        check(s.Here.Bit==16&&s.Here.Name=="bit 16"&&F.Revision==pipeEpoch,"C16 drives the next full adder");
        await Click("carry-in");await EnterZone("unit-"+carry);
        check(s.Here.Place==QuadCarry(q.Inside,15)&&s.Here.Gate==carry,"double click enters same mapped OR gate");
        await Click("up");await Click("home");await layout();
        var alu=F.Cpu.Sub("ALU");
        await Expand(alu);await save("273-alu");
        var adder=alu.Child!.Parts.Single(x=>x.Name=="Adder");
        await Expand(adder);await EnterZone("bit-15");
        check(s.Here.Bit==15&&tracked==token&&C.Scope==2&&F.Revision==pipeEpoch,"the same path from the original ALU vector symbol");
        await Click("level-1");await Click("home");
        Run(()=>C.Tick());await layout();
        check(C.Slots[3].Token==token&&tracked==token&&ChartMask(s)==8,"same tracked instruction moved from EX to MEM");
        Run(()=>C.Tick());await layout();check(C.Slots[4].Token==token&&tracked==token&&C.WriteReg==8,"same token in WB");
        await Click("trail");ChartRows(s).Single(x=>x.Key=="trail-write").Select!();await layout();
        check(s.Here.Kind==ChartKind.Bits&&F.Preview[s.Here.Entrance!.Pins[0][31]]==1,"dynamic writeback resolves bit 31");
        Run(()=>C.Tick());await save("274-retired");
        check(F.Gpr(8)==0x80000000&&tracked==0,"addu committed, selected word still open");
        await Click("home");await Click("trail");
        var trail=ChartRows(s).ToList();
        check(trail.Count>0&&s.Root==F.Cpu,"instruction trail after completion");
        // Independent Cache LRU bench. The same vector hierarchy must identify this
        // set, this way and its physical rank register without inferring from XY.
        Switch(Mode.Cache);C.Seek(5);C.JumpScope(2);Sync();
        SetSpace(SpaceMode.Full,3);await layout();s=Atlas;q=quad!;
        var group=C.Group;var way=C.Ways()[C.Way];
        check(s.Root==F.Cache&&s.Path.Count==1&&q.Inside.D.Key=="cache"&&s.Here.Kind==ChartKind.Sheet&&C.Memory.Active,
            "independent Cache opens on the LRU top, request "+Hex(C.Memory.Address));
        AuditCircuitMap(check);
        var cacheEpoch=F.Revision;int requests=C.History.Count;
        await Click("trail");await save("275-cache");
        await Click("action-signals");
        var waySample=InstructionWalk.Inspect(C,Flow,2).Buses.First(t=>t.Label=="Way");
        check(waySample.Value==C.Way&&ChartEndpoint(s,waySample.Wires)!=null,"LRU selector is bound to this group's ordered bits");
        await Click("action-sample-0");await layout();
        check(s.Here.Bus!=null&&SameBus(s.Here.Bus,waySample.Wires),"controller sample to wire");
        await Click("home");await Expand(group.Owner!);await save("276-group");
        check(s.Here.Block==group&&Book[group].Way.Count==4&&Book[group].Way[way.Block.Owner!]==C.Way,"all 4 ways by independent tag and valid aliases");
        await Expand(way.Block.Owner!);await save("277-block");
        var data=way.Block.Parts.Single(x=>x.Name=="Register"&&SameBus(x.Pins[0],way.Block.Pin("Out"+(C.WordOffset+1))));
        await Expand(data);await EnterZone("bit-0");await layout();
        check(s.Here.Bus is [var word0]&&word0==data.Pins[0][0]&&s.Here.Place>=0&&ChartIndex()!.Teacher(s.Here.Place)==F.Drivers[word0],
            "Cache word and bit → real routed DFF");
        await Click("home");await Click("trail");ChartRows(s).Single(x=>x.Label.Contains("更新替换")).Select!();
        await layout();
        check(s.Here.Mark==way.RankBlock.Owner,"route to current Rank instance");
        await Expand(way.RankBlock.Owner!);
        var rank=way.RankBlock.Parts.Single(x=>x.Name=="Register");
        await Expand(rank);await EnterZone("bit-0");await save("278-rank");
        check(s.Here.Gate==F.Drivers[rank.Pins[0][0]]&&q.Inside.Cell==ChartIndex()!.Main(s.Here.Gate)&&ChartIndex()!.Loop(s.Here.Gate)!=null,
            "Cache Rank storage with verified physical return loop");
        check(F.Revision==cacheEpoch&&C.History.Count==requests,"no Cache access generated by drill-down");
        await Click("home");await layout();QuadOpenTier(3);await layout();
        check(!quadOpen&&AtlasOn&&tier==3&&circuit==F.Cache,"standalone L3 restores the current sheet");
        RotateDiagram(90);await layout();
        var v=s.Here.View;var zpt=ChartCenter(BoundsOf(group.Owner!.Shape().Box));
        var screen=v.Transform.Transform(zpt);
        check((v.Inverse.Transform(screen)-zpt).Length<1e-5&&v.Angle==90,"rotation retains original coordinates");
        await Click("home");await layout();await Click("break");await Click("action-miss");await Click("close");
        int expected=0;
        for(int k=0;k<8&&!C.End;k++){
            if(C.Memory.Active&&!C.Hit)expected++;
            Run(()=>C.Tick());
        }
        await layout();
        check(ChartWatch.Items.Single().Hits==expected,"Cache miss breakpoints sample exactly active requests / "+expected);
        await Click("break");await Click("action-remove-0");await Click("close");
        await save("279-cache-after");


    }
}

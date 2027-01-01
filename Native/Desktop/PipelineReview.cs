using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    async Task VisitWordBit(Part file,Part word,Part storage,int bit,Func<Task> layout){
        // Use real hit tests, including occlusion by higher-priority marks.
        // Choosing a model object directly can mask a clipped register.
        async Task Activate(string key,bool enter,string alternate=""){
            foreach(var z in scene.Zones.Where(z=>z.Key==key||z.Key==alternate&&alternate.Length!=0).Reverse()){
                if(enter&&z.DoubleClick==null)continue;
                foreach(var (x,y) in new[]{(.5,.5),(.25,.5),(.75,.5),(.5,.25),(.5,.75)}){
                    var pt=new Point(z.Area.X+x*z.Area.Width,z.Area.Y+y*z.Area.Height);
                    if(scene.Hit(pt)!=z)continue;
                    if(!StudyClick(pt,enter,z))(enter?z.DoubleClick!:z.Action)();
                    await layout();return;
                }
            }
            throw new InvalidOperationException("No visible hit "+key+" on "+Atlas.Here.Name);
        }
        foreach(var p in new[]{file,word,storage})await Activate("map-part-"+p.Id,true,"map-caption-"+p.Id);
        await Activate("map-bit-"+bit,false);
    }

    // The same drawing, input handlers, program and physical index as the
    // interactive desktop. No synthesized demo samples or replayed positions.
    async Task ReviewPipeline(Action<bool,string> check,Func<string,Task> save,Func<Task> layout,Action<Sketch,string> click){
        async Task Hit(string id){click(scene,id);await layout();}
        async Task Modules(){
            if(!Atlas.ModuleOpen)await Hit("map-modules");
        }
        async Task Device(PipelineProjection.Device d)=>await Hit("map-module-device-"+d.Index);
        bool light=LightMode;
        SetProfile(false);Switch(Mode.Pipeline);
        var demo=Asm.Demos[0];
        LoadProgram(Asm.Compile(demo.Source),demo.Title);
        C.Seek(6);C.JumpScope(3);ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,2);await layout();
        var s=Atlas;var q=quad!;var cpu=F.Cpu;var epoch=F.Revision;
        int[] Bus(string tag)=>cpu.Bus(tag);
        check(C.Piped&&C.Cycle==7&&C.Slots[3] is {Token:4,Pc:0x300c,Op:"lw"}&&C.Memory is {Address:32,Reading:true}&&
              C.CurrentData==21&&F.Word(Bus("M_RD"))==21&&F.Word(Bus("M_Value"))==21,
              $"C{C.Cycle} #{C.Slots[3].Token} {C.Slots[3].Pc:X4} MEM · address {C.Memory.Address:X2}, data {C.CurrentData}");
        await Hit("space-thumb-3");
        check(s.ModuleOpen&&s.Browser?.Current.Name=="Pipeline"&&C.Cycle==7&&epoch==F.Revision,
              "first unpinned entry to pipeline L3 opens the module overview");
        await Hit("space-thumb-2");await Hit("quad-unit-address");await Hit("quad-2-original");
        check(!s.ModuleOpen&&s.Here.Mark==cpu.Sub("DM")&&SameBus(s.Here.Bus!,cpu.Sub("DM").Port("Addr"))&&
              s.Here.Pin>=0&&F.Word(s.Here.Bus!)==32,"02 → 03 · DM.Addr, exact port, no intermediate click");
        await save("01-memory-address");
        await Hit("space-thumb-2");await Hit("quad-unit-return");await Hit("quad-2-original");
        var symbol=s.Here.Mark;var lens=s.Here.View.Transform;
        var original=(q.Inside.Cell,q.Inside.DeviceId,q.Inside.Net,q.Choice);
        check(!s.ModuleOpen&&symbol?.Name=="Multiplexer"&&SameBus(symbol.Port(2),Bus("M_Load"))&&
              SameBus(s.Here.Bus!,Bus("M_Value"))&&s.Here.Pin==symbol.Pins.Length-1&&
              SameBus(symbol.Port(1),Bus("M_RD"))&&F.Word(symbol.Port(2))==1&&
              Book[cpu].Wires.Any(w=>SameBus(w.Bits,Bus("M_Value"))),
              "load mux input M_RD → M_Value on actual wires");
        await save("02-load-value");
        await Modules();
        var b=s.Browser!;
        check(b.Current==b.Path[0]&&b.Current.Name=="Pipeline"&&b.Data.Machine==F&&b.Data.Pages.Count==14,
              "native compact circuit · 13 child sheets, same running instance");
        await save("03-pipeline-modules");
        SetSpace(SpaceMode.Full,3);await save("03-pipeline-wide");
        ToggleImmersion();await layout();
        check(lead==3&&s.ModuleOpen&&b.Current.Name=="Pipeline"&&epoch==F.Revision,"module zoom unaffected by F11 round trip");
        var root=b.Current;var rootLens=root.View.Transform;
        var fw=root.Page.Devices.Single(d=>d.Shape.Name=="Forward");
        var sources=ModuleMatches(b,"前递 MUX").ToArray();
        check(sources.Length==2&&sources.All(x=>x.Path[^1].Layout.Name=="Forward"&&x.Device!.Shape.Name=="Multiplexer"),
              "Ctrl+F finds the two forwarding multiplexers, not an arbitrary gate");
        await Device(fw);
        var fa=b.Current.Page.Devices.Single(d=>d.Shape.Name=="Multiplexer"&&d.Tag=="E_FA");
        check(b.Current.Name=="Forward"&&SameBus(fa.Result,Bus("E_FA"))&&
              new[]{"E_A","RegData","M_Result","M_Result"}.Select((tag,k)=>SameBus(fa.Ports[k].Nodes,Bus(tag))).All(v=>v)&&
              fa.Ports[4].Nodes.Length==2&&F.Word(fa.Result)==F.Word(fa.Ports[F.Word(fa.Ports[4].Nodes)].Nodes),
              "4:1 mux A · input order EX/WB/MEM/MEM, select and result resolve to source CPU");
        await Device(fa);await Hit("map-module-next");
        var selected=b.Current;int lane=selected.Lane;
        check(selected.Pick==fa&&s.ModuleOpen&&lane>0,"the physical pick did not close the module browser");
        check(C.Slots[2].Valid==false&&!ExReads(fa)&&ForwardRoute(fa,0).Contains("气泡")&&
              SelectedInput(s,fa)==fa.Ports[0],"C7 · bubble selects D0 electrically without an EX operand");
        await save("04-forward");
        FlipTheme(!light);await save("05-forward-theme");
        check(selected.Pick==fa&&selected.Lane==lane&&F.Revision==epoch,"light/dark switch preserved selected bit, stage and clock");
        FlipTheme(light);await layout();await Hit("map-module-up");
        check(b.Current==root&&root.View.Transform==rootLens,"parent camera restored");
        await Hit("map-module-close");
        check(!s.ModuleOpen&&s.Here.Mark==symbol&&s.Here.View.Transform==lens&&F.Revision==epoch&&
              original==(q.Inside.Cell,q.Inside.DeviceId,q.Inside.Net,q.Choice),"return restores diagram camera, data path terminal and actual transistor");
        await Modules();await Device(fw);await Hit("map-module-trace");
        check(!s.ModuleOpen&&s.Here.Bus is [var one]&&one==Bus("E_FA")[lane]&&s.Here.Lane==lane&&
              F.Revision==epoch&&C.Cycle==7&&C.Scope==3,"4:1 mux → same E_FA lane in source drawing, no clock change");
        await save("06-forward-source");
        var priorPage=s.Here;
        var previousZoom=priorPage.View.Zoom;
        var previousFocus=priorPage.View.Inverse.Transform(ChartCenter(priorPage.View.Area));
        Run(()=>C.Tick());C.JumpScope(4);Sync();await layout();
        check(C.Cycle==8&&C.Slots[4] is {Token:4,Pc:0x300c}&&C.WriteReg==10&&C.WriteData==21,"C8 · same dynamic load in WB");
        await Modules();
        var fb=b.Current.Page.Devices.Single(d=>d.Shape.Name=="Multiplexer"&&d.Tag=="E_FB");
        check(b.Current.Pick==fa&&b.Current.Lane==lane&&new[]{fa,fb}.All(mux=>
              ExReads(mux)&&ChartValue(s,mux.Ports[4].Nodes)==1&&SelectedInput(s,mux)==mux.Ports[1]&&
              ChartValue(s,mux.Result)==21&&ForwardRoute(mux,1)=="WB #4 → EX #5  ·  $t2"),
              "C8 · both operand selectors forward WB #4 ($t2 = 21) to EX #5 via D1");
        await save("06a-forward-wb");await Hit("map-module-close");
        await Hit("space-thumb-2");await Hit("quad-unit-writeback");await Hit("quad-2-original");
        var rf=cpu.Sub("GRF-32");var pages=Book[cpu];
        check(SameBus(s.Here.Bus!,Bus("RegData"))&&SameBus(rf.Port("WD"),Bus("RegData"))&&
              pages.Wires.Any(w=>SameBus(w.Bits,Bus("RegData"))&&Math.Abs(w.Segment.Ends[2]-w.Segment.Ends[0])>2000),
              "02 → 03 · 32-bit RegData on the WB return to GRF.WD");
        await save("07-writeback");
        var camera=s.Here.View;
        var wb=cpu.Parts.Single(p=>p.Name=="Register"&&SameBus(p.Port(0),Bus("RegData")));
        var ends=pages.Wires.Where(w=>SameBus(w.Bits,Bus("RegData"))).Select(w=>w.Segment.Ends);
        bool OnSheet(int x,int y)=>camera.Area.Contains(camera.Transform.Transform(new Point(x,y)));
        check(new[]{wb,rf}.All(p=>camera.Area.Contains(Rect.Transform(BoundsOf(p.Shape().Box),camera.Transform)))&&
            ends.All(line=>OnSheet(line[0],line[1])&&OnSheet(line[2],line[3]))&&camera.Zoom<previousZoom,
            "both GRF.WD and the WB register, every RegData segment and bend visible after switching");
        var now=F.Revision;
        var home=camera.Pan;
        ChartPan(ChartCenter(s.Field)+new Vector(-26,0),new Vector(-26,0));await layout();
        var userPan=camera.Pan;scene.InvalidateVisual();await layout();
        check((home-userPan).Length>20&&camera.Pan==userPan,"hand pan overrides one-shot signal framing");
        await Hit("map-return");var restored=s.Here.View;
        check(s.Here.Bus is [var tap]&&tap==Bus("E_FA")[lane]&&s.Here.Lane==lane&&
            Math.Abs(restored.Zoom-previousZoom)<1e-6&&
            (restored.Inverse.Transform(ChartCenter(restored.Area))-previousFocus).Length<1e-4&&
            C.Cycle==8&&F.Revision==now,"undo restored the prior forwarding bit and optical centre without resetting CLK");
        await Hit("space-thumb-2");await Hit("quad-unit-writeback");await Hit("quad-2-original");
        var r10=Book[rf.Child!].Word.Single(x=>x.Value==10).Key;
        var storage=r10.Child!.Parts.Single(x=>x.Name=="Register");
        int bit=storage.Pins[0][0],gate=F.Drivers[bit];var ix=ChartIndex()!;
        await VisitWordBit(rf,r10,storage,0,layout);
        check(C.Cycle==8&&C.Scope==4&&now==F.Revision,
            "hit-tested GRF → R10 → register → bit 0 through the rendered diagram in the same WB sample");
        var stage=q.Inside;int cell=stage.Cell;
        check(gate>=0&&ix.Main(gate)==cell&&cell>=0&&stage.Mos>=0&&stage.DeviceId==q.Outside.DeviceId&&
              s.Here.Bus is [var thread]&&thread==bit&&F.Gpr(10)==0&&F.Values[bit]==0&&F.Preview[bit]==1,
              $"R10[0] · Q=0, next=1 · placed cell {cell} / T{stage.DeviceId:D6}");
        await save("08-before");
        PickPair(3,4);ChartFromPhysical(s,q);await layout();
        check(s.Here.Mark==storage&&s.Here.Bit==0&&s.Here.Gate==gate&&s.Here.Bus is [var reverse]&&reverse==bit&&
              stage.Cell==cell&&F.Gpr(10)==0,"04 → 03 · actual cell returns to R10 bit zero without committing");
        await save("09-reverse");
        Run(()=>C.EdgeStep());await layout();
        check(F.High&&C.History[^1] is {Cycle:8,WriteReg:10,WriteData:21}&&C.History[^1].Slots[4].Token==4&&
              F.Gpr(10)==21&&F.Values[bit]==1&&stage.Cell==cell,"C8 ↑CLK · #4 retired, $t2=21, Q=1 on the same bit");
        await save("10-after");
        ChangeView(Area.Board);preferChip=false;SetProfile(true);
        var system=Asm.SystemDemos[1];LoadProgram(Asm.CompileSystem(system.Source),system.Title);
        while(!C.End&&F.Sys("tlb_miss")==0&&C.Cycle<70)C.Tick();
        C.JumpScope(3);ChangeView(Area.Cpu);Sync();SetSpace(SpaceMode.Full,3);await layout();
        s=Atlas;epoch=F.Revision;await Modules();
        b=s.Browser!;
        var ids=b.Data.Pages.Values.SelectMany(page=>page.Devices).SelectMany(d=>d.SourceIds).ToArray();
        var originals=SystemMap.Gate.ToDictionary(kv=>kv.Value[4],kv=>kv.Key);
        check(C.Extended&&F.Sys("tlb_miss")==1&&b.Current.Name=="Pipeline-SoC"&&b.Data.SystemCore&&
              ids.Distinct().Count()==3255&&ids.All(originals.ContainsKey),"system view · 3,255 unique origins in this extension netlist");
        await save("11-system");
        var indexed=ModuleMatches(b,"源门 U019202").Single();
        OpenMatch(s,b,indexed);await layout();
        check(b.Current.Name=="DTLB"&&b.Current.View.Zoom>1&&indexOfGate() == 19202&&epoch==F.Revision,
              "Ctrl+F extension U ordinal resolves through correct hierarchy and preserves the sample");
        int indexOfGate()=>SystemMap.Gate[ModuleGate(b)][4];
        await Hit("map-module-fit");await Hit("map-module-level-0");
        async Task Section(string name){
            var rootPage=b.Data.Root;
            if(b.Path.Count>1)await Hit("map-module-level-0");
            await Device(rootPage.Devices.Single(d=>d.Shape.Name==name));
        }
        await Section("Interrupts");await Hit("map-module-find-mux");
        var mask=b.Current.Pick!;
        check(mask.SourceIds.Length==6&&mask.Result.Length==6&&mask.Tag.Contains("timer_irq")&&
              mask.Ports[0].Nodes is [0,0,0,0,0,0]&&mask.Ports[1].Nodes.SequenceEqual(F.SystemBus!["timer_irq"])&&
              F.Word(mask.Result)==F.Word(SelectedInput(s,mask)!.Nodes)&&b.Current.View.Zoom>1,
              "timer_irq · six enabled ANDs replaced by one 6-bit mux, input and select match live CPU");
        await save("11a-enabled-bus");
        await Hit("map-module-origin");await Hit("map-module-next-origin");
        check(F.Owner(ModuleGate(b))==F.SystemBus!.Section("Interrupts")&&
              F.Units[ModuleGate(b)].Y==mask.Result[1],"enabled bus lane 1 is owned by original AND");
        await Section("CP0");await Hit("map-module-find-mux");
        var exc=b.Current.Pick!;
        check(exc.SourceIds.Length==4&&exc.Result.Length==4&&exc.Tag.Contains("fault_code")&&
              F.Word(exc.Result)==F.Word(SelectedInput(s,exc)!.Nodes),"CP0 · four masked exception bits, one 4-bit MUX");
        await save("11b-exception");
        await Section("PrivDecode");await Hit("map-module-find-rom");
        var lookup=b.Current.Pick!;
        check(b.Current.Page.Tables.Length==3&&lookup.SourceIds.Length>1&&lookup.Shape.Name=="ROM"&&lookup.Result.Length>0&&
              lookup.Ports[1].Nodes.Length==6&&ModuleGate(b)>=0,"native ROM readout → actual M_IR predicate outputs");
        await save("11c-decoder");
        await Section("DTLB");
        check(b.Current.Pick==indexed.Device&&indexOfGate()==19202,
              "DTLB retained the previous search selection while inspecting other sections");
        await Hit("map-module-clear");await Hit("map-module-find-mux");
        var tlb=b.Current.Pick!;
        check(tlb.Ports[8].Nodes.Length==3&&tlb.SourceIds.Length==224&&tlb.Result.Length==32&&
              F.Word(tlb.Result)==F.Word(SelectedInput(s,tlb)!.Nodes),"8:1 × 32 MUX, exact input selection from 224 original cells");
        await save("11d-tlb-mux");
        await Hit("map-module-find-mux");
        check(b.Current.Pick==b.Current.Page.Selectors[1]&&b.Current.Pick!=tlb&&F.Revision==epoch,
              "next MUX cycles to the second selector without changing the clock");
        await Hit("map-module-fit");await Hit("map-module-level-0");
        await Device(b.Current.Page.Devices.Single(d=>d.Shape.Name=="DTLB"));
        var cmp=b.Current.Page.Devices.Where(d=>d.Shape.Name=="Comparator"&&d.SourceIds.Length>1).MaxBy(d=>d.SourceIds.Length)!;
        await Device(cmp);await Hit("map-module-origin");await Hit("map-module-next-origin");
        int src=ModuleGate(b);
        check(b.Current.Pick==cmp&&b.Current.Origin==1&&src==originals[cmp.SourceIds[1]]&&
              F.Owner(src)==F.SystemBus!.Section("DTLB"),$"comparator with {cmp.SourceIds.Length} originals · selected U{cmp.SourceIds[1]:D6}");
        await save("12-comparator");
        await Hit("map-module-trace");
        check(!s.ModuleOpen&&s.ExpandedSystem&&s.Here.Gate==src&&s.Here.Bus is [var srcNet]&&
              srcNet==F.Units[src].Y&&F.Revision==epoch,"DTLB comparator → specific source gate and output at same sample");
        await save("13-system-original");
        check(RecordRuntime(),"executed desktop and renderer from same directory");
    }
}

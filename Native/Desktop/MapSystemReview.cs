using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    async Task ReviewExtensionMap(string key,Action<bool,string> check,Func<string,Task> save,Func<Task> layout,Action<Sketch,string> hit){
        bool pipe=key is "pipex" or "mx5";bool whole=key is "mx1" or "mx5";
        preferChip=whole;
        Switch(pipe?Mode.Pipeline:Mode.Single);SetProfile(true);
        var demo=Asm.SystemDemos[1];LoadProgram(Asm.CompileSystem(demo.Source),demo.Title);
        if(whole){await MountBoard(2);CloseSheet();}
        while(!C.End&&F.Sys("tlb_miss")==0&&C.Cycle<70)C.Tick();
        C.JumpScope(3);ChangeView(Area.Cpu);Sync();SetSpace(SpaceMode.Full,3);await layout();
        var s=Atlas;var q=quad!;
        async Task Tap(string tag){hit(scene,"map-"+tag);await layout();}
        async Task StepIn(string tag){
            var zone=scene.Zones.Single(z=>z.Key=="map-"+tag);
            zone.DoubleClick!();await layout();
        }
        check(C.Extended&&F.Sys("tlb_miss")==1&&q.Inside.D.Key==key&&q.Diagram&&s.Here.Block==F.Cpu,
            key+" / TLB miss in linked study");
        if(whole)check(Powered!.OneDie&&q.Inside.S.Signals.AsSpan().SequenceEqual(Powered.Placed(key)!.Chip.V),"shared powered monolithic sample");
        var epoch=F.Revision;int cycle=C.Cycle;var drawing=SystemMap;
        int total=F.SystemBus!.Modules.Sum(p=>p.Count);
        check(drawing.Gate.Count==total&&drawing.Sections.Count==7&&drawing.Inputs>total&&drawing.Terminals.Count>10000,
            $"{key} / {total:N0} outputs, {drawing.Inputs:N0} input pins, {drawing.Wires.Length} distinct named threads and all seven sections");
        await Tap("extension");await save("280-"+key+"-system");
        check(s.ExpandedSystem&&s.Here.Kind==ChartKind.Extension&&s.Here.View.Zoom==1,"extended sheet opened at overview");
        AuditCircuitMap(check);
        var dtlb=F.SystemBus.Section("DTLB");
        var miss=F.SystemBus["tlb_miss"].Single();int u=F.Drivers[miss];
        check(drawing.Number[miss]==u&&F.Owner(u)==dtlb,"DTLB selected by actual miss wire");
        ChartSystemFocus(s,u);await save("281-"+key+"-miss");
        check(ChartSystemArtwork(drawing,false)!.Parts.Length==drawing.Layout.Parts.Length&&s.Here.Gate==u&&s.Here.Bus is [var n]&&n==miss&&s.Here.View.Zoom>3,"vectorized extension with original symbols and matching bit");
        await Tap("upstream");
        check(ChartRows(s).Count()==F.Units[u].Design.InputCount,"actual ordered inputs in trace");
        await Tap("close");await StepIn("system-"+u);await save("282-"+key+"-logic");
        check(s.Here.Gate==u&&s.Here.Kind==ChartKind.Logic,"system logic expands in place");
        int active=ChartIndex()!.Main(u);
        if(active>=0){
            await StepIn("unit-"+u);
            check(s.Here.Place==active&&q.Main.Cell==active,"system signal to routed gate");
            await save("283-"+key+"-fet");
            await Tap("up");
        }
        await Tap("up");await Tap("home");
        check(!s.ExpandedSystem&&s.Here.Block==F.Cpu&&F.Revision==epoch&&C.Cycle==cycle,"extension round trip, unchanged CPU sample");
        var selected=F.SystemBus.Section("CP0");
        var idx=Enumerable.Range(selected.First,selected.Count).First(k=>F.Units[k].Kind==Kind.FlipFlop&&ChartIndex()!.Main(k)>=0);
        QuadChoose(ChartIndex()!.Main(idx));await layout();
        check(s.ExpandedSystem&&s.Here.Gate==idx&&s.Here.Mark==selected,"reverse link from CP0's actual FF to its original site");
        await StepIn("system-"+idx);await save("284-"+key+"-cp0");
        check(ChartIndex()!.Loop(idx)!=null&&F.Revision==epoch,"CP0 enable loop identified on the same clock");
        await Tap("home");
        if(whole){
            while(!C.End&&!C.Memory.Active&&C.Cycle<110)C.Tick();
            C.JumpScope(3);Sync();await layout();
            check(C.Memory.Active&&C.Memory.Address==0x304&&C.Memory.Writing,"retry physically addresses 0x0304");
            long before=F.Revision;int tick=C.Cycle;
            var die=q.Main.D;
            await Tap("trail");
            ChartRows(s).Single(x=>x.Key=="on-cache").Select!();await layout();s=Atlas;
            check(s.Root==F.Cache&&q.Inside.D==die&&area==Area.Cpu&&q.Diagram&&ChartIntegrated&&s.Here.Mark==C.Group.Owner,"linked to Cache without opening a different die");
            await save("285-"+key+"-cache");
            var dataPort=F.Cache.Parts.Single(p=>p.Name=="Pin"&&p.Label=="MemData");
            ChartPoint(s,dataPort,dataPort.Pins[0],0,false);await layout();
            await Tap("writes");await Tap("lane-17");
            var destinationsHere=ChartDataPath(s)!;
            int writeBit=F.Drivers[F.MainRam[1].Rows[193][17]],idleBit=F.Drivers[F.MainRam[1].Rows[197][17]];
            check(destinationsHere.Stops.Any(t=>t.Unit==writeBit)&&destinationsHere.Stops.All(t=>t.Unit!=idleBit)&&
                destinationsHere.Stops.Any(t=>F.Owner(t.Unit).Parent==C.Ways()[C.Way].Block),
                "MemData[17] reaches the chosen Cache word and B1 row 48, excluding row 49");
            if(destinationsHere.Stops.Count>1)ChartRows(s).Single(x=>x.Key=="dest-"+writeBit).Select!();
            await save("285-"+key+"-write");
            await Tap("action-dest-end");
            check(s.Here.Gate==writeBit&&s.Here.Row==193&&s.Here.Bit==17&&ChartActual(s)==ChartIndex()!.Main(writeBit)&&
                q.Inside.D==die&&C.Cycle==tick&&F.Revision==before,"selected write-through path reaches exact routed storage without ticking");
            await Tap("home");
            await Tap("trail");ChartRows(s).Single(x=>x.Key=="bank-word").Select!();await layout();
            var bank=F.MainRam[1];
            check(s.Here.Row==193&&s.Here.Entrance==bank.Part&&ChartAddress(bank,null)==193,"physical row 48, B1, teaching word 193");
            await Tap("row-1");check(s.Here.Row==197,"bank row stepping skips unreachable words");
            await Tap("row--1");await StepIn("bit-0");
            int ram=F.Drivers[bank.Rows[193][0]];
            check(s.Here.Gate==ram&&q.Inside.Cell==ChartIndex()!.Main(ram)&&q.Inside.Cell>=0&&q.Inside.D==die,
                "same SoC RAM storage location");
            await save("286-"+key+"-bank");
            await Tap("home");await Tap("die-side");s=Atlas;
            check(s.Root==F.Cpu&&q.Inside.D==die&&F.Revision==before&&C.Cycle==tick,"CPU → Cache → bank → CPU without resampling");
            QuadChoose(ChartIndex()!.Main(ram));await layout();
            check(Atlas.Root==F.Cache&&Atlas.Here.Block==bank.Part.Parent&&Atlas.Here.Mark==bank.Part,"reverse from monolithic bank to LRU RAM instance");
            // Deliberately inspect a word OTHER than the one being written.
            int other=F.Drivers[bank.Rows[197][17]],otherJ=ChartIndex()!.Main(other);
            QuadChoose(otherJ);await layout();s=Atlas;
            check(s.Here.Row==197&&s.Here.Bit==17&&ChartActual(s)==otherJ&&ChartAddress(bank,null)==193,"reverse storage uses Q, not the active address");
            ChartRows(s).Single(x=>x.Key=="reverse-bit").Select!();await layout();
            check(s.Here.Row==197&&s.Here.Bit==17&&s.Here.Bus is [var ob]&&ob==bank.Rows[197][17],"inactive word is pinned on expansion");
            await save("287-"+key+"-pinned");
            await StepIn("bit-17");
            check(s.Here.Gate==other&&s.Here.Place==otherJ&&ChartIndex()!.Loop(other)!=null,"selected bank storage bit has its own feedback loop");
            var im=F.Rom!;int iw=im.Rows[20][13];int rom=ChartIndex()!.Memory(iw);
            QuadChoose(rom);await layout();s=Atlas;
            check(rom>=0&&s.Root==F.Cpu&&s.Here.Mark==im.Part&&s.Here.Row==20&&s.Here.Bit==13&&ChartActual(s)==rom,"IM load chain resolves exact original instruction and bit");
            ChartRows(s).Single(x=>x.Key=="reverse-bit").Select!();await layout();
            await StepIn("bit-13");await save("288-"+key+"-im");
            check(s.Here.Kind==ChartKind.Logic&&s.Here.Row==20&&s.Here.Place==rom&&s.Here.Bus is [var ib]&&ib==iw,"IM remains on selected bit in logic");
            QuadChoose(ChartIndex()!.Main(idx));await layout();
            check(Atlas.Root==F.Cpu&&Atlas.ExpandedSystem&&Atlas.Here.Gate==idx&&q.Inside.D==die,"reverse from monolithic CP0 to system without changing engine");
            check(q.Inside.S.Signals.AsSpan().SequenceEqual(Powered!.Placed(key)!.Chip.V)&&before==F.Revision,"powered nets remained identical");
        }
    }
}

using ChipLab.Engine;
Console.OutputEncoding=System.Text.Encoding.UTF8;
if(args.FirstOrDefault()=="course"){CourseChecks.Run(args[1..]);return;}
foreach(var d in Cells.All)Console.WriteLine($"MOS {d.Kind,-10}  {d.Count,2} devices  {d.Vectors.Length,2} isolated conditions  signature {d.Truth:X8}");
Console.WriteLine("PASS cell-level switch connectivity, ideal rails, non-floating outputs, P/N states, all transistor channels exercised in isolation.");

var folder=Path.GetFullPath("Models");
if(args.FirstOrDefault()=="wired"){
    if(args.Length!=2)throw new ArgumentException("wired <folder containing wired.trace.gz>");
    Environment.ExitCode=Oracle.Compare(Mode.Pipeline,folder,true,Path.GetFullPath(args[1]));
    return;
}
if(args.FirstOrDefault()=="edge-facts"){EdgeFactChecks.Run(folder);return;}
if(args.FirstOrDefault()=="plates"){SiliconChecks.PlateChecks(args[1..]);return;}
if(args.FirstOrDefault()=="faults"){SiliconChecks.TestFaults(folder,args[1..]);return;}
if(args.FirstOrDefault()=="modules"){SiliconChecks.ModuleTest(folder,args[1..]);return;}
if(args.FirstOrDefault()=="volume"){SiliconChecks.VolumeTest(args[1..]);return;}
if(args.Contains("compare")){SiliconChecks.CompareSamples(folder,args.Contains("board"),args.Contains("soc"));return;}
if(args.Contains("local-spice")){await SiliconChecks.LocalChecks(folder,args[1..]);return;}
if(args.FirstOrDefault() is "jumper" or "jumper-masks"){SiliconChecks.JumperChecks(args[1..],args[0]=="jumper-masks");return;}
if(args.Contains("epc-check")){SiliconChecks.EpcCheck(folder,args[1..]);return;}
if(args.Contains("time-path")){SiliconChecks.TimingPathTest(args[1..]);return;}
if(args.Contains("clock-tree")){SiliconChecks.ClockTreeTest(args[1..]);return;}
if(args.Contains("reach-play")){SiliconChecks.ReachReplay(args[1..]);return;}
if(args.Contains("reachable")){SiliconChecks.ReachChecks(args[1..]);return;}
if(args.Contains("gate-cut")){SiliconChecks.GateCuts(args[1..]);return;}
if(args.Contains("witness")){SiliconChecks.RecordActive(folder,args[1..]);return;}
if(args.Contains("scope")){SiliconChecks.Oscilloscope(folder,args[1..]);return;}
if(args.Contains("clock-suite")){SiliconChecks.ClockSuite(folder,args[1..]);return;}
if(args.Contains("replays")){SiliconChecks.Replays(folder);return;}
if(args.Contains("stress")){Integrated.Stress(folder);return;}
if(args.Contains("rc-waves")){SiliconChecks.WaveChecks(args[1..]);return;}
if(args.Contains("rc")){SiliconChecks.Rc(args[1..]);return;}
if(args.Contains("routes")){SiliconChecks.Conductors(args[1..]);return;}
if(args.Contains("board")){SiliconChecks.Board(folder,args[1..]);return;}
if(args.Contains("slice-replay")){SiliconChecks.SliceReplay(folder,args[1..]);return;}
if(args.Contains("slice")){SiliconChecks.MakeSlice(folder,args[1..]);return;}
if(args.Contains("origin")){SiliconChecks.Origin(args[1..]);return;}
if(args.Contains("cold")){SiliconChecks.Cold(args[1..]);return;}
if(args.Contains("cuts")){SiliconChecks.Cuts();return;}
if(args.Contains("walks")){SiliconChecks.Walks(folder);return;}
if(args.Contains("probe")){SiliconChecks.Probes(args[1..]);return;}
if(args.Contains("impact")){SiliconChecks.Impact(folder,args[1..]);return;}
if(args.Contains("transient")){SiliconChecks.Transient(args[1..]);return;}
if(args.Contains("stack")){SiliconChecks.Sections(args.SkipWhile(k=>k!="stack").Skip(1).ToArray());return;}
if(args.Contains("carry")){SiliconChecks.Carry(folder,args.SkipWhile(k=>k!="carry").Skip(1).ToArray());return;}
if(args.Contains("ports")){SiliconChecks.Pins(args.SkipWhile(k=>k!="ports").Skip(1).ToArray());return;}
if(args.Contains("pins")){Integrated.PinTests(folder,args.SkipWhile(k=>k!="pins").Skip(1).ToArray());return;}
if(args.Contains("drives")){SiliconChecks.Drives();return;}
if(args.Contains("system-circuit")){Integrated.ExtensionVectors(folder);return;}
if(args.Contains("system-vectors")){Integrated.SystemVectors(folder);return;}
if(args.Contains("privileged")){Integrated.Privileged(folder,args.Contains("trace"));return;}
if(args.Contains("soc-rtl")){RtlExport.Monolithic(folder);return;}
if(args.Contains("system-rtl")){RtlExport.Extended(folder);return;}
if(args.Contains("bank-rtl")){RtlExport.Bank(folder);return;}
if(args.Contains("rtl")){RtlExport.Emit(folder);return;}
if(args.Contains("sdf")){SiliconChecks.Delays(folder,args.SkipWhile(v=>v!="sdf").Skip(1).ToArray());return;}
if(args.Contains("physical")){SiliconChecks.Physical(folder,args);return;}
if(args.Contains("edges")){SiliconChecks.Edges(folder);return;}
if(args.Contains("inventory")){SiliconChecks.Stats(folder);return;}
if(args.Contains("qualify")){
  foreach(var mode in Enum.GetValues<Mode>()){
    var fixture=new Fabric(new Synthesis(new Netlist(folder,mode)));
    string id=mode switch {Mode.Single=>"cpu",Mode.Pipeline=>"pipe",_=>"cache"};
    var evidence=ChannelEvidence.Load("Evidence/"+id+".coverage.gz",fixture);
    var report=Qualification.All(fixture);
    if(evidence.Fingerprint!=report.Topology)throw new InvalidDataException("fingerprint");
    foreach(int mos in new[]{1,report.Mapped/4,report.Mapped/2,report.Mapped-1,report.Mapped}){
        var trial=Qualification.Inspect(fixture,mos);
        if(trial.Open.Open!="悬空"||trial.Closed.Closed!="两轨相通")throw new InvalidDataException("wrong fault witness");
    }
    File.WriteAllText("Evidence/"+id+".qualification.json",System.Text.Json.JsonSerializer.Serialize(report,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
    Console.WriteLine($"PASS independent qualification {id} · {report.Mapped:N0} MOS · {report.DeviceConditions:N0} isolated channel cases · {report.TestedStuckOpen:N0} open + {report.TestedStuckClosed:N0} short local faults · {report.InternalNetworkChecks:N0} internal nets");
    Console.WriteLine($"    CPU+DM {report.CpuIncludingDm:N0} / bridge {report.MemoryBridge:N0} / Cache {report.CacheLogic:N0} / physical RAM subcircuit {report.CacheRam:N0}");
  }
  return;
}
if(args.Contains("oracle")){
  int issues=0;
  foreach(var mode in Enum.GetValues<Mode>())issues+=Oracle.Compare(mode,folder,args.Contains("verbose"));
  Environment.ExitCode=issues==0?0:1;
  return;
}
if(args.Contains("sweep-only")){Integrated.MemorySweep(folder);return;}
if(args.Contains("integrated")){Integrated.Run(folder,args.Contains("sweep"));return;}
var raw=new Netlist(folder,Mode.Single);
Console.WriteLine($"PASS imports {raw.Blocks.Count} blocks · {raw.Parts.Count} parts · {raw.NodeCount} nets · {raw.Connections.Count} cross-module pins");
var syn=new Synthesis(raw);
Console.WriteLine($"CMOS fabric {syn.LevelCount} nodes, {syn.Cells.Count} cells, {syn.MosCount} transistors, {syn.Biases.Count} individual NC pins assigned.");
foreach(var g in syn.Biases.GroupBy(p=>p.Part.Name+" "+p.Reason))Console.WriteLine($"{g.Key} × {g.Count()}");

var f=new Fabric(syn);
Console.WriteLine($"PASS topology {f.Storage.Length} FFs, {f.EvaluationOrder.Length} acyclic cells, reset PC {f.Pc:X8}");
f.Program([0x24010020,0x2402002a,0xac220000,0x8c230000,0x00622021,0x10840001,0x2405ffff,0]);
for(int i=0;i<9;i++){
    Console.WriteLine($"PC={f.Pc:X8} IR={f.Instruction:X8} ctrl={f.Bus("type")}  R{f.Pin("RegAddr")}={f.Pin("RegData"):X8} we={f.Pin("RegWrite")}  DM={f.CachePin("MemAddr"):X} wr={f.CachePin("MemWrite")} rd={f.CachePin("MemRead")} out={f.CachePin("OutData"):X}  RAM32={f.RamWord(32)} hit={f.CachePin("Hit")}/{f.CachePin("All")}");
    f.Rising();
}

var pipeline=new Fabric(new Synthesis(new Netlist(folder,Mode.Pipeline)));
pipeline.Program([0x24010020,0x2402002a,0xac220000,0x8c230000,0x00622021,0x10840001,0x2405ffff,0]);
for(int i=0;i<14;i++){
    Console.WriteLine($"C{i+1,-2} PC={pipeline.Pc:X4} D{pipeline.Bus("D_V")} E{pipeline.Bus("E_V")} M{pipeline.Bus("M_V")} W{pipeline.Bus("W_V")} hold={pipeline.Bus("Stall")} flush={pipeline.Bus("Flush")} R{pipeline.Pin("RegAddr")}={pipeline.Pin("RegData"):X8} we={pipeline.Pin("RegWrite")} store={pipeline.Pin("MemWrite")} read={pipeline.Pin("MemRead")} sum={pipeline.Gpr(4)} RAM={pipeline.RamWord(32)}");
    pipeline.Rising();
}
if(pipeline.Gpr(4)!=84 || pipeline.Gpr(5)!=0)throw new Exception("Pipeline smoke test failed");

using ChipLab.Engine;
using ChipLab.Silicon;
using System.Text.Json;
using System.Security.Cryptography;
static partial class SiliconChecks
{
    public static void Physical(string folder,string[] args)
    {
        string root=Path.GetFullPath("Silicon");
        var which=args.Where(a=>a is "cpu" or "pipe" or "cache" or "adder" or "alu" or "grf" or "bank" or "corex" or "pipex" or "mx1" or "mx5").ToArray();
        if(which.Length==0)which=["cache","cpu","pipe"];
        var dies=which.ToDictionary(a=>a,a=>new Die(Path.Combine(root,a+".die.gz")));
        var jobs=new List<(string Id,Mode Mode,MemoryPath Route)>();
        if(dies.ContainsKey("cpu"))foreach(var p in Enum.GetValues<MemoryPath>())jobs.Add(("cpu",Mode.Single,p));
        if(dies.ContainsKey("pipe"))foreach(var p in Enum.GetValues<MemoryPath>())jobs.Add(("pipe",Mode.Pipeline,p));
        if(dies.ContainsKey("mx1"))jobs.Add(("mx1",Mode.Single,MemoryPath.Linked));
        if(dies.ContainsKey("mx5"))jobs.Add(("mx5",Mode.Pipeline,MemoryPath.Linked));
        if(dies.ContainsKey("corex"))jobs.Add(("corex",Mode.Single,MemoryPath.Linked));
        if(dies.ContainsKey("pipex"))jobs.Add(("pipex",Mode.Pipeline,MemoryPath.Linked));
        if(dies.ContainsKey("cache"))foreach(var m in Enum.GetValues<Mode>())jobs.Add(("cache",m,MemoryPath.Linked));
        foreach(string id in new[]{"adder","alu","grf"})if(dies.ContainsKey(id))jobs.Add((id,Mode.Single,MemoryPath.Linked));
        if(dies.ContainsKey("bank"))foreach(var m in Enum.GetValues<Mode>())jobs.Add(("bank",m,MemoryPath.Linked));
        foreach(var (id,mode,route) in jobs)
        for(int bank=0;bank<(id=="bank"?4:1);bank++){
            var d=dies[id];
            bool extended=id is "corex" or "pipex" or "mx1" or "mx5";
            var c=Computer.Create(folder,mode,Asm.Compile(Asm.Demos[0].Source),route,extended);
            var f=c.F;
            var ps=new PhysicalState(d,f,bank);
            int epochs=0,flips=0,stages=0,traceCount=0;long state=0,pins=0,mosTime=0;
            var act=new Activity(c);
            var states=new int[d.Chips.Length];
            void Check(){
                ps.Compute();act.Refresh();ps.Trace(act);
                epochs++;state+=ps.CheckedState;pins+=ps.CheckedOutputs;flips+=ps.Toggles;
                if(ps.ClockPort>=0 && ps.Signals[ps.ClockPort]!=f.Values[f.Source.Clk])throw new InvalidDataException("clock phase");
                if(f.Falling && ps.ClockPort>=0 && (ps.Prior[ps.ClockPort]!=1 || ps.Toggles<1))throw new InvalidDataException("missing falling edge");
                if(c.History.Count>0){
                    var spread=new Propagation(ps);
                    stages=Math.Max(stages,spread.Count);
                    spread.Seek(-1);if(!ps.Prior.SequenceEqual(spread.Levels))throw new InvalidOperationException("rewind wave");
                    spread.Seek(spread.Count-1);if(!ps.Signals.SequenceEqual(spread.Levels))throw new InvalidOperationException("propagation");
                    traceCount++;
                }
                foreach(var (j,place) in d.Chips.Index())states[j]|=1<<place.Vector(ps.Signals);
                mosTime+=d.Report.Transistors;
            }
            if(c.Isolated){
                c.SetRequests(Computer.ExampleTrace.Concat(Enumerable.Range(0,64).Select(j=>new Request(j%3!=0,j%3==0,(uint)(4*(j*773%1024)),(uint)j*0x1291AFu))));
                Check();while(!c.End){c.EdgeStep();Check();c.EdgeStep();Check();}
            }else foreach(var demo in extended?Integrated.ExtendedCases():Asm.Demos.Select(x=>(x.Title,Image:Asm.Compile(x.Source))).ToList()){
                c.Load(demo.Image);Check();
                while(!c.End&&c.Cycle<550){c.EdgeStep();Check();c.EdgeStep();Check();}
                if(!c.End)throw new InvalidDataException("non-terminating "+demo.Title);
            }
            int both=0;
            for(int j=0;j<d.Chips.Length;j++){
                var chip=d.Chips[j];var m=chip.M;int mask=states[j];
                if(mask==0)throw new InvalidDataException("unobserved cell");
                foreach(var t in m.Mos){
                    int observed=0;
                    for(int k=0;k<m.States.Length;k++)if((mask&(1<<k))!=0)observed|=1<<m.States[k][t.Gate];
                    if(observed==3)both++;
                }
            }
            for(int t=1;t<=d.Report.Transistors;t++){
                int owner=d.LocateDevice(t);
                if(owner<0)throw new InvalidDataException("unbound channel");
                var p=d.Chips[owner];var hit=p.DeviceBox(t-p.FirstDevice);
                if(hit.Left<p.X||hit.Bottom<p.Y||hit.Right>p.Bounds.Right||hit.Top>p.Bounds.Top)throw new InvalidDataException("out of master "+p.Name);
                var tx=p.M.Mos[t-p.FirstDevice];
                if(hit.Width!=tx.Rect.Width||hit.Height!=tx.Rect.Height)throw new InvalidDataException("MOS transform");
            }
            var suffix=id=="bank"?".B"+bank:"";
            var result=new{key=id,bank,mode=mode.ToString(),route=route.ToString(),result="PASS",gds=d.Report.Gds,
                atlas=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,id+".die.gz")))).ToLowerInvariant(),
                epochs,stateChecks=state,outputChecks=pins,channelSamples=mosTime,toggleCount=flips,
                waveTraces=traceCount,longestWaveTrace=stages,mos=d.Report.Transistors,observedBoth=both,
                staticInTraces=d.Report.Transistors-both};
            Directory.CreateDirectory("Evidence");
            File.WriteAllText($"Evidence/{id}.{mode}.{route}{suffix}.physical.json",JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"PASS {id}{suffix}/{mode}/{route} {epochs} states, {state:N0} state inputs, {pins:N0} gate and boundary checks, {both:N0}/{d.Report.Transistors:N0} channels in both states, {traceCount} delta traces.");
        }
    }
}

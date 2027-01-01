using ChipLab.Engine;
using ChipLab.Silicon;
using System.Text.Json;
using System.Security.Cryptography;
using System.IO.Compression;
static partial class SiliconChecks
{
    public static async Task LocalChecks(string folder,string[] keys){
        static string Sha(string file){using var f=File.OpenRead(file);return Convert.ToHexStringLower(SHA256.HashData(f));}
        foreach(string key in keys){
            var d=new Die($"Silicon/{key}.die.gz");
            var timing=new DelayAtlas(d,$"Silicon/{key}.delay.gz");var magic=new MagicTrace(d,$"Silicon/{key}.magic.gz");
            var rc=new RcAtlas(d,PortMap.Load(d,$"Silicon/{key}.ports.json"),$"Silicon/{key}.rc");
            Mode mode=key switch{"pipe" or "pipex" or "mx5"=>Mode.Pipeline,"bank" or "cache"=>Mode.Cache,_=>Mode.Single};
            bool system=key is "corex" or "pipex" or "mx1" or "mx5";
            var image=system?Asm.CompileSystem(Asm.Demos[1].Source):Asm.Compile(Asm.Demos[1].Source);
            var c=Computer.Create(folder,mode,image,extended:system);
            var physical=new PhysicalState(d,c.F);
            int target=mode switch{Mode.Pipeline=>5,Mode.Cache=>1,_=>3};
            c.Seek(target-1);c.EdgeStep();physical.Compute();
            object? counterexample=null;
            var results=new List<object>();var files=new Dictionary<string,string>();
            var terminalTests=new List<object>();
            async Task CheckTerminal(LocalCapture trace,string dir){
                var probe=await TerminalCapture.Run(trace);
                var model=trace.Model;
                if(!probe.Stable||probe.Measured.Differences.Count!=trace.Differences.Count||probe.Taps.Length!=model.M.Mos.Length||
                    !probe.Measured.Output.Select(t=>t.Rise).SequenceEqual(trace.Output.Select(t=>t.Rise)))
                    throw new InvalidDataException($"ammeter isolation {model.Driver}: {probe.MaxPerturbation:E5} V, {probe.DeviceResidual:E4} A / {probe.NodeResidual:E4} A");
                var pick=probe.Groups.OrderBy(a=>a.Shared).ThenByDescending(a=>Math.Abs(a.DrainAt(a.Peak(0)))).First();
                string name=model.ProgramTag+(model.Scope.Wave.InputDelayPs==0?"-coincident":"")+"-i.zip";
                string full=Path.Combine(dir,name);
                using(var f=File.Create(full))probe.Export(f,pick.DeviceId-model.Cell.FirstDevice);
                files["verification/native-spice/"+name]=Sha(full);
                terminalTests.Add(new{source=model.Hash,archive=name,probe.Hash,probe.Count,probe.DeviceResidual,probe.NodeResidual,
                    probe.MaxPerturbation,probe.PeakAmp,energy=probe.EnergyFj[^1],devices=probe.Taps.Length,selected=pick.DeviceId});
                Console.WriteLine($"PASS terminal {key} {model.Driver} peak {probe.PeakAmp*1e6:0.00} uA, max delta {probe.MaxPerturbation*1e6:0.000} uV KCL {probe.DeviceResidual:E2}/{probe.NodeResidual:E2}");
            }
            var wanted=new[]{"nom_tt_025C_1v80","max_ss_100C_1v60","min_ff_n40C_1v95"};
            int[] trials=key=="cpu"?new[]{0,1,2}:new[]{0};
            foreach(int j in trials){
                int corner=Array.FindIndex(timing.Header.Corners,g=>g.Id==wanted[j]);
                var w=new Propagation(physical,timing,corner);
                var active=d.Chips.Where(a=>LocalWindow.Candidate(a)&&physical.Prior[a.Nets[a.M.OutPins[0]]]!=physical.Signals[a.Nets[a.M.OutPins[0]]]).ToArray();
                Placement Select(bool ff)=>active.Where(a=>a.M.Sequential==ff).OrderBy(a=>a.M.Name=="xor2_1"?0:a.M.Name=="or2_1"?1:2)
                    .ThenByDescending(a=>d.Loads[a.Nets[a.M.OutPins[0]]].Length).First();
                var chosen=new List<Placement>{Select(false)};
                if(j==0&&d.Storage.Length!=0&&active.Any(a=>a.M.Sequential))chosen.Add(Select(true));
                foreach(var gate in chosen){
                    var x=new EdgeScope(w,gate.Index,0);
                    var model=new LocalWindow(x,magic,rc);
                    Console.WriteLine($"Probe {key}/{x.Corner}/{gate.Name} {gate.M.Name} {model.M.Mos.Length} MOS {model.Tree.Edges.Length} R, {model.Changes.Length} events");
                    var trace=await LocalCapture.Run(model);
                    Console.WriteLine("inputs "+string.Join(" ",model.M.InPins.Select(i=>model.M.Pins[i]+"="+model.Low[i]))+" ; "+string.Join(" ",model.Changes.Select(e=>e.Stamp+":"+model.M.Pins[e.Pin]+"="+e.Logic)));
                    var dir=Directory.CreateDirectory("../verification/native-spice").FullName;
                    string name=model.ProgramTag+".zip";
                    string path=Path.Combine(dir,name);
                    using(var f=File.Create(path))trace.Export(f);
                    using(var zip=ZipFile.OpenRead(path)){
                        if(zip.Entries.Count!=5||zip.GetEntry("ngspice.raw")!.Length<=trace.Count*8||
                           !new StreamReader(zip.GetEntry("local.cir")!.Open()).ReadToEnd().Equals(model.Deck))throw new InvalidDataException("snapshot");
                    }
                    if(trace.Differences.Count!=0||trace.Output.Length==0||model.Far>=0&&trace.Farthest.Length==0)
                        throw new InvalidDataException("local levels "+string.Join(", ",trace.Differences));
                    files["verification/native-spice/"+name]=Sha(path);
                    await CheckTerminal(trace,dir);
                    var sample=w.ReadClock(gate.Index);
                    if(sample is {Matches:false})throw new InvalidDataException("observed wrong value");
                    if(key=="bank"&&gate.M.Sequential&&j==0){
                        var old=new Propagation(physical,timing,corner,0);
                        var observed=old.ReadClock(gate.Index)!.Value;
                        var oldWindow=new LocalWindow(new EdgeScope(old,gate.Index,0),magic,rc);
                        var early=await LocalCapture.Run(oldWindow);
                        if(observed.Matches||observed.Ambiguous||early.Differences.Count==0||sample==null||
                           (early.Value(oldWindow.Output,early.Count-1)>.5*oldWindow.Vdd?1:0)!=observed.Sampled)
                            throw new InvalidDataException("expected negative-control sampling failure not reproduced");
                        string other=model.ProgramTag+"-coincident.zip";
                        string fp=Path.Combine(dir,other);using(var f=File.Create(fp))early.Export(f);
                        files["verification/native-spice/"+other]=Sha(fp);
                        await CheckTerminal(early,dir);
                        counterexample=new{expected="OUTSIDE_SDC",archive=other,capture=observed,oldWindow.Hash,early.Count,
                             early.Checked,early.Limited,early.Floating,early.Output,early.Farthest,difference=early.Differences.Count};
                    }
                    results.Add(new{clock=target,sample,gate=gate.Name,master=gate.M.Name,sequential=gate.M.Sequential,corner=model.Corner.Id,
                        eventCount=model.Changes.Length,ramp=model.MinRamp,model.Hash,trace.Count,trace.Checked,trace.Limited,trace.Floating,
                        trace.Output,trace.Farthest,difference=trace.Differences.Count,archive=name});
                    Console.WriteLine($"PASS {key} {gate.Name} {trace.Count} samples, {trace.Checked} rail checks, crosses {string.Join(", ",trace.Output.Select(e=>e.Ps.ToString("0.00")))} ps, {trace.WallSeconds:F2}s");
                }
            }
            foreach(string f in new[]{"Checks/LocalChecks.cs","Layout/LocalWindow.cs","Layout/LocalCapture.cs","Layout/local_spice.py",
                "Layout/EdgeScope.cs","Layout/RcAtlas.cs","Layout/MagicTrace.cs","Layout/TimedPropagation.cs","Layout/Die.cs","Layout/ClockObservation.cs","Layout/Propagation.cs","Layout/TerminalCapture.cs",
                $"Silicon/{key}.delay.gz",$"Silicon/{key}.ports.json"})files["Native/"+f]=Sha(f);
            var report=new{result="PASS",key,gds=d.Report.Gds,atlas=d.Hash,rc=rc.Hash,origin=magic.Hash,library=LocalWindow.Revision,results,counterexample,terminalTests,files};
            File.WriteAllText($"Evidence/{key}.local.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        }
    }
}

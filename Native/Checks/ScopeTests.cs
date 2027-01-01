using ChipLab.Engine;
using ChipLab.Silicon;
using System.Security.Cryptography;
using System.Text.Json;
static partial class SiliconChecks
{
    public static void Oscilloscope(string folder,string[] keys){
        foreach(string key in keys){
            string geometry="Silicon/"+key+".die.gz",delay="Silicon/"+key+".delay.gz";
            var d=new Die(geometry);var table=new DelayAtlas(d,delay);
            bool system=key is "corex" or "pipex" or "mx1" or "mx5";
            Mode mode=key switch{"pipe" or "mx5" or "pipex"=>Mode.Pipeline,"bank" or "cache"=>Mode.Cache,_=>Mode.Single};
            var machine=Computer.Create(folder,mode,system?Asm.CompileSystem(Asm.SystemDemos[1].Source):Asm.Compile(Asm.Demos[1].Source),extended:system);
            var state=new PhysicalState(d,machine.F);
            // Use a genuine instruction transition, including Cache traffic
            // on the independent memory configuration.
            int clocks=mode==Mode.Pipeline?6:3;
            for(int j=0;j<clocks&&!machine.End;j++){
                machine.Tick();state.Compute();
            }
            var models=new List<object>();long verified=0;int n=0;
            for(int k=-1;k<9;k++){
                var w=new Propagation(state,k<0?null:table,Math.Max(0,k));
                if(w.Count==0)throw new InvalidDataException("empty clock "+key);
                var visits=new HashSet<int>();
                foreach(var seq in w.Waves)foreach(var e in seq){
                    int drv=d.Driver[e.Net];
                    if(drv>=0)visits.Add(drv);
                    foreach(int c in d.Loads[e.Net])visits.Add(c);
                }
                var set=visits.Where(j=>d.Chips[j].M.Mos.Length>0).GroupBy(j=>d.Chips[j].M.Name)
                    .Select(list=>list.First()).ToArray();
                if(set.Length==0)throw new InvalidDataException("no driven MOS");
                var probes=new List<EdgeScope>();
                foreach(int j in set){
                    var p=d.Chips[j];
                    int offset=Array.FindIndex(p.M.Mos,t=>p.M.InPins.Contains(t.Gate));
                    var x=new EdgeScope(w,j,Math.Max(offset,0));
                    if(x.Samples.Length==0||x.Samples[0].Group!=-1||x.Samples[0].Changed.Length!=0)
                        throw new InvalidDataException("missing initial levels");
                    probes.Add(x);
                }
                if(w.Index!=w.Count-1)throw new InvalidDataException("scope affected cursor");
                var marks=probes.SelectMany(x=>x.Samples).Select(x=>x.Group).Append(w.Count-1).Distinct().Order().ToArray();
                long signals=0;
                foreach(int stamp in marks){
                    w.Seek(stamp);
                    foreach(var x in probes){
                        var p=x.Cell;
                        var actual=w.DeviceState(p);
                        var t=x.Samples[x.Locate(stamp)];int channel=0;
                        if(t.Group>stamp||w.TimeAt(t.Group)!=t.Stamp)throw new InvalidDataException("stamp");
                        foreach(var lane in x.Channels){
                            int wanted=lane.Kind switch{
                                "output" or "driver"=>w.Levels[lane.Physical],
                                "pin" or "logic" or "terminal"=>actual[lane.Node],
                                "switch"=>p.M.Mos[x.Offset].Conducts(actual)?1:0,
                                _=>throw new InvalidDataException(lane.Kind)};
                            if(t.Levels[channel++]!=wanted)throw new InvalidDataException($"{key} {stamp} {p.Name} {lane.Name}");
                            signals++;
                        }
                    }
                }
                if(k<0){
                    bool denied=false;
                    try{probes[0].SaveVcd(Stream.Null,false);}catch(InvalidOperationException){denied=true;}
                    if(!denied)throw new InvalidDataException("delta VCD accepted as ps");
                }
                if(k>=0&&w.Timed)probes[0].SaveVcd(Stream.Null,false);
                verified+=signals;n+=probes.Count;
                models.Add(new{corner=probes[0].Corner,signals,groups=w.Count,samples=marks.Length,probes=probes.Count});
            }
            var claims=new[]{"Layout/EdgeScope.cs","Layout/Propagation.cs","Layout/TimedPropagation.cs","Checks/ScopeTests.cs",delay,geometry};
            var files=claims.ToDictionary(s=>s,s=>{using var f=File.OpenRead(s);return Convert.ToHexStringLower(SHA256.HashData(f));});
            File.WriteAllText($"Evidence/{key}.scope.json",JsonSerializer.Serialize(new{
                key,result="PASS",gds=d.Report.Gds,models,files,verified,probes=n}));
            Console.WriteLine($"PASS {key} δ and 9 corners {n} device traces, {verified} values.");
        }
    }
}

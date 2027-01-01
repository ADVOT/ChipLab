using ChipLab.Engine;
using ChipLab.Silicon;
using System.Text.Json;
using System.Security.Cryptography;

static partial class SiliconChecks
{
    public static void Delays(string folder,string[] args){
        foreach(string id in args.Length>0?args:new[]{"adder","alu","grf","cpu","pipe","cache"}){
            string path=Path.Combine("Silicon",id+".delay.gz");
            var d=new Die(Path.Combine("Silicon",id+".die.gz"));
            var at=new DelayAtlas(d,path);
            var mode=id switch{"pipe" or "pipex" or "mx5"=>Mode.Pipeline,"cache" or "bank"=>Mode.Cache,_=>Mode.Single};
            bool extended=id is "corex" or "pipex" or "mx1" or "mx5";
            var c=Computer.Create(folder,mode,extended?Asm.CompileSystem(Asm.SystemDemos[1].Source):Asm.Compile(Asm.Demos[1].Source),extended:extended);
            var ps=new PhysicalState(d,c.F);
            int[] count=new int[9],steps=new int[9],settle=new int[9],cancel=new int[9],zeros=new int[9];
            int clocks=0;long devices=0;
            long[] read=new long[9],firstAfter=new long[9],ambiguous=new long[9],different=new long[9],before=new long[9];
            int[] minGap=Enumerable.Repeat(int.MaxValue,9).ToArray();
            string[] closest=new string[9];var issues=new List<object>();
            int[] rise=new int[9];int external=0;int actualInput=-1;
            while(!c.End&&clocks++<(extended?160:12)){
                for(int edge=0;edge<2;edge++){
                    c.EdgeStep();ps.Compute();
                    for(int k=0;k<9;k++){
                        var w=new Propagation(ps,at,k);
                        actualInput=w.InputDelayPs;
                        if(w.HasClockRise){
                            rise[k]++;
                            foreach(var r in w.SampleClocks()){
                                read[k]++;
                                if(!r.Matches){
                                    if(issues.Count<16)issues.Add(new{cycle=c.Cycle,cell=d.Chips[r.Instance].Name,corner=at.Header.Corners[k].Id,capture=r});
                                    if(r.Ambiguous)ambiguous[k]++;else different[k]++;
                                }
                                if(r.PreviousD!=null)before[k]++;
                                if(r.NextD!=null){
                                    firstAfter[k]++;
                                    int gap=r.NextD.Value-r.ClockPs;
                                    if(gap<minGap[k]){minGap[k]=gap;closest[k]=d.Chips[r.Instance].Name;}
                                }
                            }
                        }
                        for(int g=0;g<w.Count;g++)foreach(var e in w.Waves[g])if(d.Driver[e.Net]<0){
                            if(w.Times[g]!=(e.Net==ps.ClockPort?0:w.InputDelayPs))throw new InvalidDataException("external input launch");
                            external++;
                        }
                        count[k]++;steps[k]+=w.Count;settle[k]=Math.Max(settle[k],w.LastTime);cancel[k]+=w.Cancelled;zeros[k]+=w.ZeroArcs;
                        if(w.LastTime>0)w.SeekTime(w.LastTime/2);
                        w.Seek(-1);
                        if(!w.Levels.SequenceEqual(ps.Prior))throw new InvalidDataException("initial drive");
                        foreach(var p in d.Chips)if(w.DeviceState(p)!=p.State(ps.Prior))throw new InvalidDataException("initial "+p.Name);
                        w.SeekTime(w.LastTime);
                        if(!w.Levels.SequenceEqual(ps.Signals)||w.Index!=w.Count-1)throw new InvalidDataException("final drive");
                        foreach(var p in d.Chips)if(w.DeviceState(p)!=p.State(ps.Signals))throw new InvalidDataException("final "+p.Name);
                        devices+=2L*d.Report.Transistors;
                    }
                }
            }
            bool match=ambiguous.Sum()+different.Sum()==0;
            var files=new Dictionary<string,string>();
            foreach(var f in new[]{"Checks/SdfChecks.cs","Layout/ClockObservation.cs","Layout/TimedPropagation.cs","Layout/Propagation.cs",
                    "Layout/DelayAtlas.cs","Layout/PhysicalState.cs","Layout/Die.cs","Silicon/"+id+".die.gz"}){
                using var fp=File.OpenRead(f);files[f]=Convert.ToHexStringLower(SHA256.HashData(fp));
            }
            var data=new{key=id,result=match?"PASS":"DIFFERENCE",gds=d.Report.Gds,atlas=d.Hash,
                external,actualInput,storage=d.Storage.Length,files,issues,
                clocks=at.Header.Corners.Select((a,k)=>new{a.Id,rising=rise[k],reads=read[k],preceding=before[k],later=firstAfter[k],minimumSeparationPs=minGap[k]==int.MaxValue?(int?)null:minGap[k],closest=closest[k],ambiguous=ambiguous[k],different=different[k]}).ToArray(),
                index=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant(),
                corners=at.Header.Corners.Select((a,k)=>new{a.Id,traces=count[k],events=steps[k],lastPs=settle[k],cancelled=cancel[k],zeroArcs=zeros[k]}).ToArray(),deviceEndpointChecks=devices};
            File.WriteAllText($"Evidence/{id}.sdf.json",JsonSerializer.Serialize(data,new JsonSerializerOptions{WriteIndented=true}));
            if(!match)throw new InvalidDataException($"{id} {different.Sum()} captured values differ, {ambiguous.Sum()} coincident transitions. "+JsonSerializer.Serialize(issues.Take(2)));
            Console.WriteLine($"{read.Sum():N0} local samples across {rise.Sum()} clock edges, {firstAfter.Sum()} later D changes, {before.Sum()} earlier");
            Console.WriteLine($"PASS {id} {count.Sum()} annotated replays, {steps.Sum():N0} event groups, endpoint states identical, reported-zero arc uses {zeros.Sum():N0}, longest {settle.Max()} ps");
        }
    }
}

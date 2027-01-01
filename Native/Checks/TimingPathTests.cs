using ChipLab.Silicon;
using System.Text.Json;

static partial class SiliconChecks
{
    public static void TimingPathTest(string[] keys){
        foreach(string key in keys){
            var d=new Die($"Silicon/{key}.die.gz");
            var at=new DelayAtlas(d,$"Silicon/{key}.delay.gz");
            var ports=PortMap.Load(d,$"Silicon/{key}.ports.json");
            var paths=new TimingPaths(at,ports,$"Silicon/{key}.sta.gz");
            var clocks=d.Storage.Length>0?new ClockTree(at,ports):null;
            var wires=new HashSet<int>();
            int multi=0,differ=0,reversed=0;
            int count=0,segments=0,tiles=0,vias=0,gates=0,arrivals=0;
            double wireError=0,arcError=0;
            string worst="";
            var points=new List<object>();
            foreach(var (k,set) in paths.Groups.Index())foreach(var r in set.Paths){
                int size=0;
                count++;
                for(int arm=0;arm<3;arm++){
                    var chain=paths.Bind(k,r,arm);
                    if(chain.Length==0)continue;
                    if(arm!=1){
                        var clock=clocks!.Trace(chain[^1].Walk.Finish.Cell,k);
                        if(clock.Length!=chain.Length)throw new InvalidDataException("时钟级数不匹配");
                        foreach(var (i,arc) in clock.Index()){
                            var w=chain[i];
                            if(w.Walk.Graph.Net!=arc.Hop.Net||w.Walk.Finish.Cell!=arc.Hop.Target||
                                w.B.Rise!=arc.Positive||arc.WirePs!=w.SdfNet||
                                i>0&&w.SdfCell!=clock[i-1].CellPs)
                                throw new InvalidDataException("时钟分支不匹配 "+w.B.Node);
                        }
                        arrivals++;
                    }
                    foreach(var span in chain){
                        var w=span.Walk;
                        for(int i=1;i<w.Path.Length;i++)
                            if(!w.Graph.Tiles[w.Path[i-1]].Joins(w.Graph.Tiles[w.Path[i]]))throw new InvalidDataException("导体路径断裂");
                        if(w.Start.Cell>=0&&w.Start.Mos<0||w.Finish.Cell>=0&&w.Finish.Mos<0)
                            throw new InvalidDataException("未解析到 MOS 端子 "+span.A.Node+" → "+span.B.Node);
                        wires.Add(w.Graph.Net);
                        segments++;size++;tiles+=w.Path.Length;
                        vias+=w.Path.Count(t=>w.Graph.Tiles[t].Via);
                        double Bound(StaticPoint p)=>.50002+Math.Max(1,Math.Max(Math.Abs(p.Time),Math.Abs(p.Time-p.Delay)))*1000/4194304;
                        foreach(var p in new[]{span.A,span.B}.Where(p=>p.Slots!=null)){
                            if(p.Alternatives>1)multi++;
                            if(p.Dynamic!=p.Reported(r.Late))differ++;
                            if(p.Slots![p.Chosen][0]>p.Slots[p.Chosen][2])reversed++;
                        }
                        if(span.NetError>Bound(span.B))throw new InvalidDataException($"互连差异 {span.B.Node} {span.NetError} ps");
                        wireError=Math.Max(wireError,span.NetError);
                        if(span.CellError is double x){
                            gates++;
                            if(x>Bound(span.A))throw new InvalidDataException("时序增量与 SDF 不符 "+span.A.Node+" "+x);
                            if(x>arcError){arcError=x;worst=set.Corner+" "+span.A.Node;}
                        }
                    }
                }
                points.Add(new{corner=set.Corner,group=r.Category,late=r.Late,start=r.Start,end=r.End,size,r.Slack});
            }
            var files=new[]{"Checks/TimingPathTests.cs","Layout/TimingPaths.cs","Layout/ClockTree.cs","Layout/Conductor.cs",
                "Layout/DelayAtlas.cs","Layout/Die.cs","Layout/PortMap.cs",$"Silicon/{key}.ports.json",
                $"Silicon/{key}.delay.gz",$"Silicon/{key}.sta.gz"};
            var report=new{result="PASS",key,atlas=d.Hash,gds=d.Report.Gds,paths=count,segments,unique=wires.Count,tiles,vias,arrivals,gates,
                wireError,arcError,worst,multi,differ,reversed,points,files=files.ToDictionary(a=>a,ReachFile.Hash)};
            File.WriteAllText($"Evidence/{key}.sta-check.json",JsonSerializer.Serialize(report));
            Console.WriteLine($"PASS {key} {count} paths {wires.Count} distinct nets {arrivals} clock traces {segments} wires / {gates} gates Δ {wireError:F5} / {arcError:F5} ps, {multi} alternatives, {differ} projected");
        }
    }
}

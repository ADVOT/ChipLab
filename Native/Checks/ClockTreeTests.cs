using ChipLab.Silicon;
using System.Text.Json;
using System.IO.Compression;
using System.Text;

static partial class SiliconChecks
{
    public static void ClockTreeTest(string[] keys){
        foreach(string key in keys){
            var d=new Die($"Silicon/{key}.die.gz");
            var at=new DelayAtlas(d,$"Silicon/{key}.delay.gz");
            var ports=PortMap.Load(d,$"Silicon/{key}.ports.json");
            var tree=new ClockTree(at,ports);
            int tiles=0,vias=0,contacts=0,chains=0,deep=0;
            string path=$"Evidence/{key}.cts";
            var order=tree.Receivers.Keys.Order().ToArray();
            var meta=new List<object>();
            using(var file=File.Create(path+".gz"))
            using(var zip=new GZipStream(file,CompressionLevel.Fastest))
            using(var writer=new BinaryWriter(zip,Encoding.UTF8)){
                writer.Write("CLCTREE1"u8);
                writer.Write(order.Length);writer.Write(tree.Branches.Count);
                foreach(int j in order){
                    var h=tree.Receivers[j];
                    writer.Write(j);writer.Write(h.Source);writer.Write(h.Net);writer.Write(h.Pin);writer.Write(h.Row);
                    writer.Write(tree.Leaves[j]);writer.Write((byte)((h.Inverts?1:0)|(h.Last?2:0)));
                }
                var spare=tree.Unloaded.ToLookup(q=>q.Net);
                foreach(var (n,list) in tree.Branches.OrderBy(t=>t.Key)){
                    var g=tree.Geometry(n);
                    writer.Write(n);writer.Write(g.Tiles.Count);
                    int cut=g.Tiles.Count(t=>t.Via);writer.Write(cut);
                    tiles+=g.Tiles.Count;vias+=cut;
                    foreach(var dummy in spare[n])tree.Walk(dummy,g);
                    foreach(int j in list){
                        var h=tree.Receivers[j];
                        var w=tree.Walk(h,g);
                        for(int i=1;i<w.Path.Length;i++)
                            if(!g.Tiles[w.Path[i-1]].Joins(g.Tiles[w.Path[i]]))throw new InvalidDataException("不连续的时钟线");
                        chains++;
                        deep=Math.Max(deep,w.Path.Length);
                        contacts+=g.Ends.Count(t=>t.Cell==j&&t.Node==h.Pin&&t.Side=='G');
                    }
                }
                for(int k=0;k<9;k++)foreach(bool rising in new[]{true,false}){
                    var times=tree.Times(k,rising);
                    var limits=tree.Bounds(times);
                    meta.Add(new{id=at.Header.Corners[k].Id,rising,first=d.Chips[limits.First].Name,
                        last=d.Chips[limits.Last].Name,firstPs=limits.FirstPs,lastPs=limits.LastPs});
                    foreach(int j in order){
                        var t=times[j];
                        writer.Write(t.PinPs);writer.Write(t.ExitPs);
                        if(!t.Hop.Last)continue;
                        var trace=tree.Trace(j,k,rising);
                        if(trace[0].Hop.Net!=tree.Port.Net||trace.Any(x=>x!=times[x.Hop.Target]))
                            throw new InvalidDataException("接收端路径和时钟树不一致");
                    }
                }
            }
            string[] files=["Checks/ClockTreeTests.cs","Layout/ClockTree.cs","Layout/Conductor.cs","Layout/DelayAtlas.cs","Layout/Die.cs",
                $"Silicon/{key}.ports.json",$"Silicon/{key}.delay.gz"];
            var report=new{result="PASS",key,atlas=d.Hash,gds=d.Report.Gds,clock=tree.Port.Name,clockNet=tree.Port.Net,
                leaves=d.Storage.Length,nets=tree.Branches.Count,receivers=order.Length,
                depth=tree.Depth,unloaded=tree.Unloaded.Count,protection=tree.Protection.Count,tiles,vias,contacts,chains,deep,meta,sha=ReachFile.Hash(path+".gz"),
                files=files.ToDictionary(k=>k,ReachFile.Hash)};
            File.WriteAllText(path+".json",JsonSerializer.Serialize(report));
            Console.WriteLine($"PASS {key} {d.Storage.Length} leaves, {tree.Branches.Count} nets, depth {tree.Depth}, {vias} cuts and {contacts} receiving MOS terminals.");
        }
    }
}

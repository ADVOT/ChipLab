using System.Text.Json;
using ChipLab.Silicon;
static partial class SiliconChecks
{
    public static void JumperChecks(string[] keys,bool masksOnly){
        foreach(var key in keys){
            var path="Silicon/"+key+".jumper.json";
            var data=AntennaBridge.Load(path);
            if(data.key!=key)throw new InvalidDataException("jump package");
            foreach(var w in data.windows){
                if(data.audit.files[w.net+".rpt"]!=AntennaBridge.FileId("../ASIC/runs/"+key+"/antenna/"+w.net+".rpt"))
                    throw new InvalidDataException(w.net+" post report");
                Console.WriteLine($"PASS {w.net} / {w.pin} {w.prior:F2} → {w.post:F2}  ({w.newLimit:F2}), {w.peers.Length} loads");
            }
            if(masksOnly)continue;
            var d=new Die("Silicon/"+key+".die.gz");
            var paths=new List<object>();
            for(int j=0;j<data.windows.Length;j++){
                var x=data.Bind(d,j);
                var r=x.Window;
                var ids=x.Electrodes.Select(e=>x.LoadCell.FirstDevice+e.Mos).ToArray();
                var cell=x.LoadCell;
                var types=x.Electrodes.Select(e=>cell.M.Mos[e.Mos].Type).ToArray();
                var traces=x.Paths.Select(p=>p.Path.Length).ToArray();
                var holes=x.Holes.Select(k=>x.Graph.Tiles[k].Box).ToArray();
                var spans=x.Paths.Select(p=>x.Holes.Count(h=>p.Path.Contains(h))).ToArray();
                var drivers=x.Paths.Select(w=>w.Start.Title(d)).ToArray();
                foreach(var edge in x.Paths){
                    var reverse=x.Graph.Path(edge.Finish,edge.Start);
                    if(reverse.Length!=edge.Path.Length)throw new InvalidDataException(r.net+" reverse");
                }
                paths.Add(new{r.net,r.pin,ids,types,traces,spans,drivers,holes,tiles=x.Samples,nets=x.Graph.ComponentCount,cuts=x.Graph.OpenCuts,
                    levels=cell.M.States.Select(s=>s[x.Node]).Distinct().Order().ToArray()});
                Console.WriteLine($"PASS {key} {r.pin} {x.Samples} mask regions, {ids.Length} electrodes, {x.Graph.Tiles.Count} shapes, {string.Join("/",spans)} series vias");
            }
            var files=new[]{path,"Layout/AntennaBridge.cs","Layout/Conductor.cs","Checks/JumperChecks.cs"}.ToDictionary(f=>f,AntennaBridge.FileId);
            File.WriteAllText("Evidence/"+key+".jumper-check.json",JsonSerializer.Serialize(new{
                key,atlas=d.Hash,gds=d.Report.Gds,result="PASS",files,paths}));
        }
    }
}

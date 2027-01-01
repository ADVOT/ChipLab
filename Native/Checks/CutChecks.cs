using ChipLab.Silicon;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

static partial class SiliconChecks
{
    public static void Cuts(){
        string folder="../ASIC/runs/library/";
        string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        string vectors=folder+"cuts.json.gz",cells=folder+"cells.json";
        using var compressed=new GZipStream(File.OpenRead(vectors),CompressionMode.Decompress);
        var expected=JsonNode.Parse(compressed)!;var catalog=JsonNode.Parse(File.ReadAllBytes(cells))!["masters"]!;
        if(expected["cells"]!.GetValue<string>()!=Hash(cells))throw new InvalidDataException("cells");
        var read=new JsonSerializerOptions{PropertyNameCaseInsensitive=true};
        var masters=new Dictionary<string,Master>();
        int checks=0,count=0,conflict=0,absent=0,multiple=0,visible=0,connected=0,nodes=0;
        foreach(var (name,items) in expected["masters"]!.AsObject()){
            var raw=catalog[name]!;
            raw["pins"]=expected["pins"]![name]!.DeepClone();
            var m=raw.Deserialize<Master>(read)!;m.Compile();masters.Add(name,m);
            foreach(var obj in items!.AsArray()){
                var index=obj!["sample"]!.GetValue<int>();var state=m.States[index];count++;
                var baseline=new SwitchSurvey(m,state,0,ChannelTrial.Original);
                void Match(SwitchSurvey aggregate,JsonNode expected,string field){
                    string[] solutions=aggregate.Equilibria.Select(SwitchSurvey.Encode).Order(StringComparer.Ordinal).ToArray();
                    if(SwitchSurvey.Encode(aggregate.Immediate)!=expected[field]!.GetValue<string>()||
                        !solutions.SequenceEqual(expected["stable"]!.Deserialize<string[]>()!))
                        throw new InvalidDataException($"{name}.{aggregate.Selected} {index} {aggregate.Trial}");
                    nodes+=m.Nodes.Length*(1+solutions.Length);
                }
                Match(baseline,obj,"original");
                foreach(var (j,t) in m.Mos.Index())foreach(var trial in new[]{ChannelTrial.Open,ChannelTrial.Bridge}){
                    var q=new SwitchSurvey(m,state,j,trial);checks++;
                    Match(q,obj["cuts"]![t.Id]![(int)trial-1]!,"immediate");
                    if(q.Conflict)conflict++;
                    if(q.Equilibria.Length>1)multiple++;
                    if(q.Equilibria.Length==0)absent++;
                    if(q.Changes.Length>0)visible++;
                    foreach(int n in q.Connected(t.Source))if(q.Immediate[n]!=q.Immediate[t.Source])throw new InvalidDataException("island");
                    if(q.Closed[j]){
                        if(q.Island[t.Source]!=q.Island[t.Drain]||!q.Channels(t.Source).Contains(j))throw new InvalidDataException("channel");
                        connected++;
                    }
                }
            }
        }
        if(checks!=expected["tests"]!.GetValue<int>()||count!=expected["vectors"]!.GetValue<int>()||connected*2!=checks)
            throw new InvalidDataException("fault sweep");
        var layouts=new SortedDictionary<string,string>();
        foreach(string path in Directory.GetFiles("Silicon","*.die.gz").Order()){
            using var data=new BinaryReader(new GZipStream(File.OpenRead(path),CompressionMode.Decompress));
            if(!data.ReadBytes(8).SequenceEqual("CLGDS004"u8.ToArray()))throw new InvalidDataException();
            var info=JsonSerializer.Deserialize<DieHeader>(data.ReadBytes(data.ReadInt32()),read)!;
            if(info.Report.Spice!=expected["spice"]!.GetValue<string>())throw new InvalidDataException(info.Key+" PDK");
            foreach(var local in info.Library.Where(m=>m.Mos.Length>0)){
                var gold=masters[local.Name];
                if(!local.Nodes.SequenceEqual(gold.Nodes)||!local.Pins.SequenceEqual(gold.Pins)||
                   !local.Input.SequenceEqual(gold.Input)||!local.Output.SequenceEqual(gold.Output)||
                   local.Sequential!=gold.Sequential||!local.States.Select(SwitchSurvey.Encode).SequenceEqual(gold.States.Select(SwitchSurvey.Encode)))
                    throw new InvalidDataException(info.Key+"."+local.Name);
                foreach(var t in local.Mos){
                    var g=gold.Mos.Single(q=>q.Id==t.Id);
                    if(g.Gate!=t.Gate||g.Drain!=t.Drain||g.Source!=t.Source||g.Bulk!=t.Bulk||g.Model!=t.Model||g.P!=t.P||
                       g.Rect.Width!=t.Rect.Width||g.Rect.Height!=t.Rect.Height)
                        throw new InvalidDataException("MOS mismatch "+info.Key+"."+local.Name+"."+t.Id);
                }
                if(local.Mos.Length!=gold.Mos.Length)throw new InvalidDataException("incomplete master");
            }
            layouts[info.Key]=info.Report.Gds;
        }
        var summary=new{result="PASS",masters=masters.Count,layouts,vectors=count,checks,nodes,conflict,absent,multiple,visible,
            reference=Hash(vectors),cells=Hash(cells),solver=Hash("Layout/SwitchSurvey.cs"),harness=Hash("Checks/CutChecks.cs")};
        File.WriteAllText("Evidence/switch-faults.json",JsonSerializer.Serialize(summary,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"PASS {layouts.Count} GDS, {masters.Count} masters, {count} patterns, {checks} faults, {nodes} nodes, {conflict} conflicts, {absent} no consistent drive, {multiple} non-unique, {visible} visible");
    }
}

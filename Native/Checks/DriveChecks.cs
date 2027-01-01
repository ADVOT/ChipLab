using ChipLab.Silicon;
using System.IO.Compression;
using System.Text.Json;
using System.Security.Cryptography;

static partial class SiliconChecks
{
    public static void Drives(){
        // Independent oracle: start at each driver, record every simple conducting
        // path to a gate or output. The UI searches the other way around, for
        // only one MOS. Check the return route and removal test on every vector.
        var seen=new HashSet<string>();
        var gds=new SortedDictionary<string,string>();
        int checks=0,vectors=0,internalNodes=0,alternative=0,branches=0,floating=0,off=0;
        foreach(string file in Directory.EnumerateFiles("Silicon","*.die.gz").Order()){
            using var f=File.OpenRead(file);
            using var zip=new GZipStream(f,CompressionMode.Decompress);
            using var r=new BinaryReader(zip);
            if(!r.ReadBytes(8).SequenceEqual("CLGDS004"u8.ToArray()))throw new InvalidDataException();
            var lib=JsonSerializer.Deserialize<DieHeader>(r.ReadBytes(r.ReadInt32()),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
            gds.Add(lib.Key,lib.Report.Gds);
            foreach(var m in lib.Library){
                string id=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(m)));
                if(!seen.Add(id))continue;
                m.Compile();
                foreach(var state in m.States){
                    vectors++;
                    var paths=new List<(int End,int[] Nodes,int[] Via)>();
                    bool Driver(int j)=>m.InPins.Contains(j)||m.Nodes[j] is "VPWR" or "VGND" or "VPB" or "VNB";
                    void Walk(int[] nodes,int[] via){
                        int a=nodes[^1];
                        if(via.Length!=0){
                            if(Driver(a))return;
                            if(m.OutPins.Contains(a)||m.Mos.Any(t=>t.Gate==a))paths.Add((a,nodes,via));
                        }
                        foreach(var (k,t) in m.Mos.Index()){
                            int b=t.Source==a?t.Drain:t.Drain==a?t.Source:-1;
                            if(b<0||state[t.Gate]!=(t.P?0:1)||state[b]!=state[a]||nodes.Contains(b))continue;
                            Walk([..nodes,b],[..via,k]);
                        }
                    }
                    if(!m.Auxiliary)for(int n=0;n<state.Length;n++)if(state[n]>=0&&Driver(n))Walk([n],[]);
                    foreach(var (k,t) in m.Mos.Index()){
                        checks++;
                        if(!t.Conducts(state))off++;
                        else if(state[t.Drain]<0||state[t.Source]<0)floating++;
                        var p=DrivePath.Find(m,state,k);
                        var selected=paths.Where(q=>q.Via.Contains(k)).ToArray();
                        string tag=m.Name+"."+t.Id+" vector "+Array.IndexOf(m.States,state);
                        if((selected.Length==0)!=(p==null))throw new InvalidDataException("unexpected path existence "+tag);
                        if(p==null)continue;
                        bool direct=selected.Any(q=>m.OutPins.Contains(q.End));
                        if(p.ToOutput!=direct||p.Level!=state[p.Nodes[0]]||
                           p.Devices.Length!=selected.Where(q=>!direct||m.OutPins.Contains(q.End)).Min(q=>q.Via.Length)||
                           !selected.Any(q=>q.Via.SequenceEqual(p.Devices)&&q.Nodes.SequenceEqual(p.Nodes)))
                            throw new InvalidDataException("wrong terminal or route "+tag);
                        if(p.Alternative!=paths.Any(q=>q.End==p.Nodes[^1]&&!q.Via.Contains(k)))
                            throw new InvalidDataException("parallel channel mismatch "+tag);
                        branches++;if(p.Alternative)alternative++;if(!p.ToOutput)internalNodes++;
                    }
                }
            }
        }
        if(gds.Count==0||off==0||branches==0||internalNodes==0||alternative==0)throw new InvalidDataException("insufficient coverage");
        var data=new{result="PASS",gds,masters=seen.Count,vectors,checks,off,branches,internalNodes,alternative,floating};
        Directory.CreateDirectory("Evidence");
        File.WriteAllText("Evidence/channel-paths.json",JsonSerializer.Serialize(data,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"PASS drive paths · {gds.Count} layouts · {seen.Count} masters, {vectors} vectors, {checks} channel cases, {off} off, {floating} on with Z, {branches} paths, {internalNodes} internal, {alternative} bypasses");
    }
}

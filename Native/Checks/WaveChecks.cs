using ChipLab.Silicon;
using System.Security.Cryptography;
using System.Text.Json;
static partial class SiliconChecks
{
    public static void WaveChecks(string[] keys){
        string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        if(keys.Length==0)keys=Directory.GetFiles("Silicon","*.rc").Select(f=>Path.GetFileName(f).Split('.')[0]).Order().ToArray();
        if(keys.Length==0)throw new InvalidDataException("missing wave experiments");
        foreach(string key in keys){
            var d=new Die($"Silicon/{key}.die.gz");
            var port=PortMap.Load(d,$"Silicon/{key}.ports.json");
            var atlas=new RcAtlas(d,port,$"Silicon/{key}.rc");
            string file=$"Evidence/{key}.rc-wave.gz";
            var waves=RcWave.Load(atlas,file);
            int total=waves.Sum(t=>t.Trial.Count);
            if(waves.GroupBy(w=>(w.Trial.Rc,w.Trial.Pvt,w.Trial.Rise)).Count()!=18)
                throw new InvalidDataException("missing RC corner");
            File.WriteAllText($"Evidence/{key}.rc-ui.json",JsonSerializer.Serialize(new{result="PASS",key,
                atlas=d.Hash,rc=atlas.Hash,index=Hash(file),points=total,trials=waves.Length,
                solver=Hash("Layout/RcWave.cs"),harness=Hash("Checks/WaveChecks.cs")}));
            Console.WriteLine($"PASS {key} {waves.Length} independent RC datasets, {total} transient samples");
        }
    }
}

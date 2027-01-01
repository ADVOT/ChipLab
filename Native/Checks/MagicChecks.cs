using System.Security.Cryptography;
using System.Text.Json;
using ChipLab.Silicon;
static partial class SiliconChecks
{
    static void CheckDeck(Die d,MagicTrace m,string path){
        var file=Path.Combine(path,d.Report.Top+".spice");
        using var input=File.OpenRead(file);
        if(Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant()!=m.Header.Spice)throw new InvalidDataException("stale spice");
        var calls=d.Chips.Where(c=>m.Uses[c.Index].Line>0).ToDictionary(c=>m.Uses[c.Index].Line);
        var statements=m.Header.Masters.Values.SelectMany(model=>model.Devices).SelectMany(t=>t.Names).Distinct().ToDictionary(e=>e.Line);
        var named=new HashSet<string>(m.Alias);
        int opened=0,pins=0,cnt=0;int line=0;
        using var f=File.OpenText(file);
        while(f.ReadLine() is {} raw){
            int start=++line;
            while(f.Peek()=='+'){raw+=" "+f.ReadLine()![1..].Trim();line++;}
            if(statements.Remove(start,out var s)&&s.Text!=raw.Trim())throw new InvalidDataException(s.Text);
            if(!calls.Remove(start,out var c))continue;
            var tokens=raw.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(tokens[0]!=m.Call(c)||tokens[^1]!="sky130_fd_sc_hd__"+c.M.Name||tokens.Length!=2+c.Nets.Length)
                throw new InvalidDataException(c.Name+" spice use");
            var order=m.Header.Masters[c.M.Name].Pins;
            for(int j=0;j<order.Length;j++){
                int k=Array.IndexOf(c.M.Pins,order[j]),n=c.Nets[k];
                if(n==-1){
                    if(!named.Add(tokens[1+j]))throw new InvalidDataException("dangling node shorted");
                    opened++;
                }else if(m.Alias[n]!=tokens[1+j])throw new InvalidDataException("disagree "+c.Name+" "+order[j]);
                pins++;
            }
            cnt+=c.M.Mos.Length;
        }
        if(calls.Count!=0||statements.Count!=0||pins!=m.Header.Pins||opened!=m.Header.Unused||cnt!=d.Report.Transistors)
            throw new InvalidDataException("SPICE scope");
    }
    public static void Origin(string[] keys){
        string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        foreach(string id in keys){
            var d=new Die($"Silicon/{id}.die.gz");
            var m=new MagicTrace(d,$"Silicon/{id}.magic.gz");
            var root="../ASIC/runs/"+id;
            CheckDeck(d,m,root);
            int n=0;
            foreach(var c in d.Chips){
                for(int k=0;k<c.M.Mos.Length;k++){
                    var site=c.DeviceBox(k);var t=m.Device(c,k);
                    if(d.LocateDevice(++n)!=c.Index||c.FirstDevice+k!=n||
                        c.Transform(new(t.Box[0],t.Box[1],t.Box[2],t.Box[3]))!=site)
                        throw new InvalidDataException("transformed marker");
                }
            }
            int roundtrips=0;
            foreach(var c in d.Chips.Where(c=>c.M.Mos.Length>0).DistinctBy(c=>(c.M.Name,c.Flip))){
                int k=c.M.Mos.Length/2;
                var marker=m.Device(c,k);
                var v=m.Find(m.Call(c)+"/"+marker.Names[0].Id);
                if(v.Length!=marker.Names.Length||!v.Contains(c.FirstDevice+k))throw new InvalidDataException("Magic reverse reference");
                roundtrips++;
            }
            File.WriteAllText($"Evidence/{id}.origin.json",JsonSerializer.Serialize(new{
                result="PASS",key=id,atlas=d.Hash,gds=d.Report.Gds,index=m.Hash,spice=m.Header.Spice,
                mos=n,m.Header.Parallel,m.Header.Calls,m.Header.Pins,roundtrips,
                files=new[]{"Layout/MagicTrace.cs","Checks/MagicChecks.cs","Layout/Die.cs"}.ToDictionary(name=>name,Hash)}));
            Console.WriteLine($"PASS {id} Magic {n:N0} channels, {m.Header.Pins:N0} terminals, {roundtrips} reverse searches by master and orientation");
        }
    }
}

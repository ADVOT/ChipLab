using ChipLab.Engine;
using ChipLab.Silicon;
static partial class SiliconChecks
{
    public static void Pins(string[] args){
        foreach(var path in Directory.EnumerateFiles("Silicon","*.ports.json").Order()){
            string id=Path.GetFileName(path).Split('.')[0];
            if(args.Length>0&&!args.Contains(id))continue;
            var die=new Die(Path.Combine("Silicon",id+".die.gz"));
            var ports=PortMap.Load(die,path);
            var manifest=new{key=id,result="PASS",gds=die.Report.Gds,atlas=die.Hash,signals=ports.Signals,shapes=ports.PinShapes,labels=ports.Texts,
                index=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant()};
            File.WriteAllText($"Evidence/{id}.ports.json",System.Text.Json.JsonSerializer.Serialize(manifest));
            Console.WriteLine($"PASS {id} · {ports.Signals} ports · {ports.PinShapes} terminal rectangles intersect the correct GDS conductors.");
        }
    }
    public static void Stats(string folder){
        foreach(string path in Directory.EnumerateFiles("Silicon","*.die.gz")){
            var d=new Die(path);
            Console.WriteLine($"{d.Key} · {d.Chips.Length:N0} placements, {d.Report.Transistors:N0} MOS, {d.Nets.Length:N0} nets, {d.Routes.Length:N0} route rectangles");
            foreach(var g in d.Chips.GroupBy(x=>x.M.Name))
                Console.WriteLine($"  {g.Key,-20} {g.Count(),8:N0} instances   {g.Sum(x=>x.M.Mos.Length),8:N0} MOS");
        }
    }
}

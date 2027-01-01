using ChipLab.Engine;
using System.Text;
using System.Text.Json;

static partial class Integrated
{
    public static void SystemVectors(string folder)
    {
        string dir=Directory.CreateDirectory("../ASIC/benches").FullName;
        var tests=Cases();
        var manifest=new List<object>();
        using var w=new StreamWriter(Path.Combine(dir,"soc.hex"),false,new UTF8Encoding(false)){NewLine="\n"};
        var single=Computer.Create(folder,Mode.Single,tests[0].Image);
        var pipe=Computer.Create(folder,Mode.Pipeline,tests[0].Image);
        var commits=new List<string>();
        foreach(var (id,sample) in tests.Index()){
            var image=sample.Image;
            var isa=new Isa(image);
            var packed=string.Concat(image.Words.Reverse().Select(v=>v.ToString("x8"))).PadLeft(256,'0');
            var cycles=new int[2];
            var rows=new List<string>[] {new(),new()};
            var inst=new HashSet<int>();
            for(int i=0;i<2;i++){
                var c=i==0?single:pipe;
                c.Load(image);
                var f=c.F;
                while(!c.End){
                    if(c.Cycle>512)throw new InvalidDataException("Run did not drain: "+sample.Title);
                    Slot wb=c.Slots[4];
                    var mem=c.Memory;
                    bool commit=wb.InProgram&&wb.Valid;
                    uint[] data=[f.Pc,f.Instruction,mem.Address,mem.Data,
                        mem.Reading?1u:0,mem.Writing?1u:0,c.OutData,c.Hit?1u:0,c.Hits,c.Total,c.Stall?1u:0,c.Flush?1u:0,
                        wb.Pc,wb.Ir,wb.Valid?1u:0,c.Writing?1u:0,f.Pin("RegAddr"),c.WriteData,commit?1u:0];
                    rows[i].Add(string.Join(" ",data.Select(n=>n.ToString("x"))));
                    int n=c.Retired;
                    c.Tick();
                    if(!commit)continue;
                    var s=isa.Commits[n];
                    Equal(s.Pc,wb.Pc,sample.Title+" PC");Equal(s.Ir,wb.Ir,sample.Title+" IR");
                    for(int r=0;r<32;r++)Equal(s.Gpr[r],f.Gpr(r),sample.Title+" register");
                    inst.Add(Asm.Type(s.Ir));
                    if(i==0)commits.Add($"{id} {n} {s.Pc:X8} {s.Ir:X8} "+string.Join(" ",s.Gpr.Select(v=>v.ToString("X8"))));
                }
                cycles[i]=rows[i].Count;
                Equal((uint)c.Retired,(uint)isa.Commits.Count,sample.Title+" retire count");
                for(uint j=0;j<1024;j++)Equal(isa.Ram[j],f.RamWord(4*j),sample.Title+" RAM");
            }
            w.WriteLine($"{id} {image.Lines.Length} {cycles[0]} {cycles[1]} {isa.Commits.Count} {packed}");
            for(int i=0;i<2;i++)foreach(string row in rows[i])w.WriteLine(row);
            w.WriteLine(string.Join(' ',isa.Ram.Select(v=>v.ToString("x"))));
            manifest.Add(new{sample.Title,words=image.Lines.Length,cycles,retired=isa.Commits.Count,accesses=isa.Access.Count,ops=inst.Order().ToArray()});
        }
        File.WriteAllLines(Path.Combine(dir,"commits.hex"),commits);
        File.WriteAllText(Path.Combine(dir,"programs.json"),JsonSerializer.Serialize(manifest,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"Both CPUs vs independent ISA: {tests.Count} programs, {commits.Count} identical retired PC, IR and full-register records.");
    }
}

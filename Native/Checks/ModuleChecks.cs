using ChipLab.Engine;
using ChipLab.Silicon;
using System.Security.Cryptography;
using System.Text.Json;
static partial class SiliconChecks
{
    public static void ModuleTest(string folder,string[] keys){
        string Hash(string p)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p)));
        if(keys.Length==0)keys=["basics","cpu","pipe","cache","bank","corex","pipex","mx1","mx5"];
        foreach(var key in keys){
            var d=new Die($"Silicon/{key}.die.gz");
            var source=new[]{"Layout/ModuleAtlas.cs","Layout/PhysicalState.cs","Checks/ModuleChecks.cs","Layout/LogicBench.cs","Layout/ClockDie.cs"}.ToDictionary(p=>p,Hash);
            void Save(object facts){
                File.WriteAllText($"Evidence/{key}.modules.json",JsonSerializer.Serialize(new{
                    key,result="PASS",gds=d.Report.Gds,atlas=d.Hash,source,facts
                },new JsonSerializerOptions{WriteIndented=true}));
            }
            if(key=="basics"){
                var b=new LogicBench(d);var c=d.Chips[b.Cells[2]];
                var (vectors,solves,clocks)=b.Verify();Save(new{vectors,solves,clocks,first=c.FirstDevice,devices=c.M.Mos.Length});
                Console.WriteLine($"PASS {key}: {vectors} vectors + {clocks} pulses. NAND T{c.FirstDevice} to T{c.FirstDevice+3}.");
                continue;
            }
            bool extended=key is "mx1" or "mx5" or "corex" or "pipex";
            var mode=key switch{"pipe" or "pipex" or "mx5"=>Mode.Pipeline,"cache"=>Mode.Cache,_=>Mode.Single};
            var cpu=Computer.Create(folder,mode,Asm.Compile(Asm.Demos[0].Source),MemoryPath.Linked,extended);
            var s=new PhysicalState(d,cpu.F);var flow=new Activity(cpu);
            var atlas=new ModuleAtlas(s);
            if(atlas.List.Sum(x=>x.Cells.Length)!=d.Chips.Length||atlas.List.Sum(x=>x.Mos)!=d.Report.Transistors
                ||atlas.List.Sum(x=>x.Registers)!=d.Storage.Length)throw new InvalidDataException("归属清单不守恒");
            foreach(var pin in atlas.Boundaries){
                if(d.Driver[pin.Net]!=pin.Driver||!d.Loads[pin.Net].Contains(pin.Sink))throw new InvalidDataException("接收端不一致");
                int at=pin.Driver;
                for(int hops=0;at!=pin.Origin;hops++){
                    var cell=d.Chips[at];
                    if(hops>=d.Chips.Length||cell.M.InPins.Length!=1||cell.M.OutPins.Length!=1||
                        cell.M.States[0][cell.M.OutPins[0]]!=0||cell.M.States[1][cell.M.OutPins[0]]!=1)
                        throw new InvalidDataException("跨越了非缓冲器 "+cell.Name);
                    at=d.Driver[cell.Nets[cell.M.InPins[0]]];if(at<0)throw new InvalidDataException("跨越顶层端口");
                }
            }
            void Require(params RegionId[] ids){
                foreach(var id in ids)if(!atlas.Groups.ContainsKey(id))throw new InvalidDataException(key+" 未找到 "+id+" · "+string.Join(' ',atlas.Groups.Keys));
            }
            if(extended)Require(RegionId.Cp0,RegionId.Interrupts,RegionId.Exceptions,RegionId.Bus,RegionId.Tlb);
            if(s.Plan.Processor)Require(RegionId.Pc,RegionId.Program,RegionId.RegisterFile,RegionId.Alu);
            if(cpu.Piped)Require(RegionId.Pipeline);
            if(key=="cache"||s.Plan.Monolithic)Require(RegionId.CacheTags,RegionId.CacheLine,RegionId.Lru);
            if(s.Plan.Monolithic){
                Require(RegionId.Bank0,RegionId.Bank1,RegionId.Bank2,RegionId.Bank3,RegionId.MemoryControl);
                if(!atlas.Boundaries.Any(p=>p.From<=RegionId.Memory&&p.To is >=RegionId.CacheTags and <=RegionId.Bank3)||
                   !atlas.Boundaries.Any(p=>p.To<=RegionId.Memory&&p.From is >=RegionId.CacheTags and <=RegionId.Bank3))
                    throw new InvalidDataException("未找到 CPU 与存储子系统的双向物理边界");
            }
            for(int pass=0;pass<4;pass++){
                if(pass>0)cpu.EdgeStep();
                s.Compute();flow.Refresh();s.Trace(flow);atlas.Sample(-1);
                if(atlas.Stats.Sum(v=>v.On)!=s.Conducting||atlas.Stats.Sum(v=>v.Edges)+atlas.PrimaryChanges!=s.Toggles
                  ||atlas.Stats.Sum(v=>v.Dependent)!=s.Stages.Count(v=>v!=0))throw new InvalidDataException("分区统计与全片读数不符");
            }
            var groups=atlas.List.Select(g=>new{id=g.Id.ToString(),cells=g.Cells.Length,g.Mos,g.Registers,inputs=g.Inputs.Length,outputs=g.Outputs.Length});
            var links=atlas.Boundaries.GroupBy(p=>$"{p.From}>{p.To}").ToDictionary(g=>g.Key,g=>g.Count());
            Save(new{groups,links,epochs=4});
            Console.WriteLine($"PASS {key} {atlas.List.Length} categories, {d.Chips.Length} placements / {d.Report.Transistors} MOS, {atlas.Boundaries.Length} incoming net/group pairs.");
        }
    }
}

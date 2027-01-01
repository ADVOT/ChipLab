using ChipLab.Engine;
using ChipLab.Silicon;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

static partial class RtlExport
{
    static string Out(string id)=>Path.GetFullPath("../ASIC/src/"+id);
    static readonly UTF8Encoding Utf=new(false);
    static string Unit(int k)=>"U"+k.ToString("D6");
    static string Wire(int k)=>"n"+k;
    static string Bus(int length)=>length==1?"":$"[{length-1}:0] ";
    static string Join(IEnumerable<string> terms)=>"{"+string.Join(",",terms.Reverse())+"}";
    static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    static void Verilog(Blueprint p)
    {
        var folder=Directory.CreateDirectory(Out(p.Id)).FullName;
        var f=p.F;
        string src=Path.Combine(folder,p.Top+".v");
        using(var w=new StreamWriter(src,false,Utf)){
            w.NewLine="\n";
            w.WriteLine("// Generated from the resolved Logisim bit nets by Native/Checks/RtlExport.cs");
            w.WriteLine("// Source SHA256 "+p.Root.File.Sha256);
            w.WriteLine("`default_nettype none");
            w.WriteLine($"module {p.Top}(");
            w.WriteLine(string.Join(",\n",p.Ports.Select(a=>$"    {(a.Output?"output":"input ")} wire {Bus(a.Bits.Length)}{a.Name}")));
            w.WriteLine(");");
            foreach(var nodes in p.LiveNodes.Chunk(12))w.WriteLine("  wire "+string.Join(", ",nodes.Select(Wire))+";");
            foreach(var (bit,value) in p.Constants)w.WriteLine($"  assign n{bit} = 1'b{value};");
            foreach(var a in p.Ports){
                if(a.Bits[0]<0)continue;
                for(int j=0;j<a.Bits.Length;j++){
                    string name=a.At(j),node=Wire(a.Bits[j]);
                    w.WriteLine("  assign "+(a.Output?name+" = "+node:node+" = "+name)+";");
                }
            }
            if(p.Processor){
                w.WriteLine($"  // Load under reset, most significant bit of word {p.ProgramBits.Length/32-1} first. No implicit memory initialization.");
                for(int j=0;j<p.ProgramBits.Length;j++){
                    string previous=j==0?"im_serial":Wire(p.ProgramBits[j-1]);
                    w.WriteLine($"  CL_Load I{j:D4} (.A({previous}),.B(im_load),.K(clk),.Y(n{p.ProgramBits[j]}));");
                }
            }
            if(p.Indices.Any(k=>f.Units[k].Kind==Kind.FlipFlop)){
                if(p.Indices.Any(k=>f.Units[k].Kind==Kind.FlipFlop&&f.Units[k].C!=f.Source.Rst))
                    throw new InvalidDataException("Design needs a distinct reset path");
                w.WriteLine("  wire reset_n;\n  CL_Invert ResetDriver (.A(rst),.Y(reset_n));");
            }
            int parent=-1;
            foreach(var (j,k) in p.Indices.Index()){
                var c=p.Bound(k);
                if(c.Owner!=parent){
                    w.WriteLine($"  // P{c.Owner}  {f.Owner(k).Path}");parent=c.Owner;
                }
                string terms=string.Join(",",Enumerable.Range(0,c.Design.InputCount).Select(i=>$".{"ABCK"[i]}(n{c.Input(i)})"));
                if(c.Kind==Kind.FlipFlop)terms=terms.Replace($".C(n{c.C})",".C(reset_n)");
                w.WriteLine($"  CL_{c.Kind} {Unit(j)} ({terms},.Y(n{c.Y}));");
            }
            w.WriteLine("endmodule\n`default_nettype wire");
        }
        var kinds=p.Indices.Select(i=>f.Units[i]).GroupBy(c=>c.Kind).ToDictionary(g=>g.Key.ToString(),g=>g.Count());
        var meta=new {
            id=p.Id,top=p.Top,logisim=p.Root.File.Original,logisimSha=p.Root.File.Sha256,rtlSha=Hash(src),
            clk=f.Source.Clk,rst=f.Source.Rst,program=p.ProgramBits,ports=p.Ports,ties=p.Constants,
            types=kinds,parents=p.Indices.Select(i=>f.Units[i].Owner).Distinct().ToDictionary(i=>i,i=>f.Source.Parts[i].Path),
            // Columns: canonical engine index, kind, owner, lane, output, input pins A/B/C/K.
            cells=p.Indices.Select(i=>{var c=p.Monolithic?p.Bound(i):f.Units[i];return new[]{i,(int)c.Kind,c.Owner,c.Lane,c.Y,c.A,c.B,c.C,c.Clock};}).ToArray()
        };
        File.WriteAllText(Path.Combine(folder,"fabric.json"),JsonSerializer.Serialize(meta),Utf);
        if(p.Id is "corex" or "pipex" or "mx1" or "mx5"){
            var sys=f.SystemBus!;
            var dtlb=sys.Section("DTLB");
            var wires=new Dictionary<string,int[]>{
                ["va"]=sys["vaddr"],["hi"]=sys["entry_hi"],["lo"]=sys["entry_lo"],
                ["idx"]=sys["index"],["vm"]=sys["vm"],["opcode4"]=[sys["issue_ir"][30]],
                ["load"]=[sys.Section("PrivDecode").Pins[4][0]],["store"]=[sys.Section("PrivDecode").Pins[4][1]],
                ["wi"]=dtlb.Pins[6],["wr"]=dtlb.Pins[7],["accepted"]=sys["bus_accept"],
                ["physical"]=dtlb.Pins[11],["ir"]=sys["issue_ir"]
            };
            if(dtlb.Pins[5][0]!=wires["opcode4"][0])throw new InvalidDataException("selector");
            foreach(string label in new[]{"tlb_target","tlb_set","tlb_way","tlb_hit","duplicate","tlb_lru","tlb_miss","tlb_invalid","tlb_mod","tlb_lookup","tlb_victim","match0","match1","resolved"})
                wires[label]=sys[label];
            for(int k=0;k<8;k++)wires["slot"+k]=sys["slot"+k];
            var record=new {owner=dtlb.Id,rtlSha=Hash(src),first=dtlb.First,end=dtlb.End,wires};
            File.WriteAllText(Path.Combine(folder,"dtlb.json"),JsonSerializer.Serialize(record),Utf);
        }
        string clears=string.Join(", ",p.Indices.Select(k=>f.Units[k]).Where(c=>c.Kind==Kind.FlipFlop).GroupBy(c=>c.C).Select(g=>$"N{g.Key} / {(g.Key==f.Source.Rst?"RST":f.Drivers[g.Key].ToString())} × {g.Count()}"));
        Console.WriteLine($"{p.Id}: {p.Indices.Length} gates + {p.ProgramBits.Length} IM bits · {p.LiveNodes.Length} nets · {p.Inputs.Count} in / {p.Outputs.Length} out · {clears}");
    }

    public static void Monolithic(string models){
        foreach(var mode in new[]{Mode.Single,Mode.Pipeline}){
            var f=new Fabric(new Synthesis(new Netlist(models,mode,extended:true)));
            var p=new Blueprint(f,mode==Mode.Single?"mx1":"mx5");
            Verilog(p);
            var byUnit=p.Indices.Index().ToDictionary(x=>x.Item,x=>x.Index);
            int[] UnitsOf(int[] bits)=>bits.Select(bit=>byUnit[f.Drivers[bit]]).ToArray();
            var probes=new{
                words=Enumerable.Range(0,1024).Select(j=>UnitsOf(f.MainRam[j%4].Rows[j])).ToArray(),
                regs=Enumerable.Range(1,31).Select(j=>UnitsOf(f.Cpu.Child("GRF-32").Bus("R"+j.ToString("D2")))).ToArray(),
                signals=new Dictionary<string,int[]>{
                    ["pc"]=UnitsOf(f.Cpu.Bus("PC")),["ir"]=UnitsOf(f.Cpu.Pin("Instr")),
                    ["mem_read"]=UnitsOf(f.Cache.Pin("MemRead")),["addr"]=UnitsOf(f.Cache.Pin("MemAddr")[..12]),
                    ["wb_valid"]=UnitsOf(f.SystemBus!["wb_valid"]),["tlb_hit"]=UnitsOf(f.SystemBus["tlb_hit"]),
                    ["epc"]=UnitsOf(f.SystemBus["epc"]),["badvaddr"]=UnitsOf(f.SystemBus["badvaddr"]),
                    ["vm"]=UnitsOf(f.SystemBus["vm"]),["exl"]=UnitsOf(f.SystemBus["exl"]),
                    ["exc_code"]=UnitsOf(f.SystemBus["exc_code"]),
                    ["cache_hit"]=UnitsOf(f.Cache.Bus("Found")),["wdata"]=UnitsOf(f.Cache.Pin("MemData")),
                    ["rdata"]=UnitsOf(f.Cache.Pin("OutData")),["vaddr"]=UnitsOf(f.SystemBus["vaddr"]),
                    ["issue_pc"]=UnitsOf(f.SystemBus["issue_pc"]),["tlb_lru"]=UnitsOf(f.SystemBus["tlb_lru"]),
                    ["entry_hi"]=UnitsOf(f.SystemBus["entry_hi"]),
                    ["entry_lo"]=UnitsOf([..f.SystemBus["entry_lo"][..3],..f.SystemBus["entry_lo"][8..12]]),
                    ["cp_index"]=UnitsOf([..f.SystemBus["index"][..3],f.SystemBus["index"][31]]),
                    ["status_low"]=UnitsOf(f.SystemBus["status"][..2]),["mask"]=UnitsOf(f.SystemBus["status"][10..16]),
                    ["pending"]=UnitsOf(f.SystemBus["ip"])
                }
            };
            for(int slot=0;slot<8;slot++)probes.signals["slot"+slot]=UnitsOf(f.SystemBus!["slot"+slot]);
            File.WriteAllText(Out(p.Id+"/probes.json"),JsonSerializer.Serialize(probes),Utf);
        }
    }
    public static void Extended(string models){
        foreach(var mode in new[]{Mode.Single,Mode.Pipeline}){
            var f=new Fabric(new Synthesis(new Netlist(models,mode,extended:true)));
            Verilog(Blueprint.Main(f,false));
        }
    }
    public static void Bank(string models){
        var f=new Fabric(new Synthesis(new Netlist(models,Mode.Cache,MemoryPath.Linked)));
        var plans=Enumerable.Range(0,4).Select(bank=>new Blueprint(f,"bank",bank)).ToArray();
        // Verify that the ordinal and signal identities are isomorphic under bank selection.
        string Signature(Blueprint p){
            var nodes=p.Inputs.ToDictionary(x=>x.Key,x=>x.Value);
            foreach(var n in p.Constants)nodes[n.Key]="'"+n.Value;
            foreach(var (i,k) in p.Indices.Index())nodes[f.Units[k].Y]=i.ToString();
            var s=new StringBuilder();
            foreach(int i in p.Indices){
                var c=p.Bound(i);
                s.Append(c.Kind).Append(' ');
                for(int pin=0;pin<c.Design.InputCount;pin++)s.Append(nodes[c.Input(pin)]).Append(' ');
            }
            foreach(var output in p.Outputs)s.Append(nodes[output]).Append(' ');
            return s.ToString();
        }
        if(plans.Select(Signature).Distinct().Count()!=1)throw new InvalidDataException("存储体端口映射不同");
        Verilog(plans[0]);
    }
    public static void Emit(string models)
    {
        foreach(var m in Enum.GetValues<Mode>()){
            var f=new Fabric(new Synthesis(new Netlist(models,m,MemoryPath.Original)));
            if(m==Mode.Single)foreach(string id in new[]{"adder","alu","grf"})Verilog(new Blueprint(f,id));
            var p=Blueprint.Main(f,m==Mode.Cache);Verilog(p);Vectors(p);
            if(m!=Mode.Cache){
                var lru=Blueprint.Main(f,true);
                if(lru.Indices.Length==0)throw new InvalidDataException("no cache");
            }
        }
    }
}

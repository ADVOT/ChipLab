using ChipLab.Engine;

namespace ChipLab.Silicon;

public sealed record Pad(string Name,bool Output,int[] Bits)
{
    public string At(int k)=>Bits.Length==1 ? Name : $"{Name}[{k}]";
}

// Electrical boundary used by the hardware exporter, RTL trace bench and live GDS probes.
// Within a part, indices never depend on a floorplan or placement. A standalone LRU
// and one connected to either CPU differ only by their base cell index and node aliases.
public sealed class Blueprint
{
    public const int Load=-1,Serial=-2;
    public string Id{get;}
    public string Top=>"chiplab_"+Id;
    public Fabric F{get;}
    public Block Root{get;}
    public int[] Indices{get;}
    public int[] ProgramBits{get;}
    public List<Pad> Ports{get;}=[];
    public Dictionary<int,string> Inputs{get;}=[];
    public Dictionary<int,int> Constants{get;}=[];
    public int[] LiveNodes{get;}
    public bool Monolithic=>Id is "mx1" or "mx5";
    public bool Processor=>Monolithic||Id is "cpu" or "pipe" or "corex" or "pipex";
    public int[] Outputs=>Ports.Where(p=>p.Output).SelectMany(p=>p.Bits).ToArray();
    public int[] DataInputs=>Ports.Where(p=>!p.Output).SelectMany(p=>p.Bits).Where(n=>n>=0&&n!=F.Source.Clk&&n!=F.Source.Rst).ToArray();
    public static IEnumerable<int> Range(Block b)=>Enumerable.Range(b.First,b.End-b.First);
    public int Bank{get;}
    readonly Dictionary<int,int> folded=[];
    public int Resolve(int wire)=>folded.GetValueOrDefault(wire,wire);
    readonly Dictionary<int,Cell> replacements=[];
    public Cell Bound(int index){
        if(replacements.TryGetValue(index,out var sub))return sub;
        var u=F.Units[index];
        return folded.Count==0?u:u with{A=Resolve(u.A),B=Resolve(u.B),C=Resolve(u.C),Clock=Resolve(u.Clock)};
    }
    // The classroom diagram adds the hardwired bank number to 4*row.
    // Decode only those 256 reachable words. Keep the original cell at each
    // remaining bit, including the write-through mux after the RAM symbol.
    int[] BankCells(MemoryArray mem,Block root,int bank){
        var p=mem.Part;
        if(mem.Address.Length!=10||mem.Rows.Length!=1024||mem.Rows[0].Length!=32
            ||new[]{2,3}.Any(n=>F.Drivers[p.Input(n)]!=-2||F.Values[p.Input(n)]!=1))
            throw new InvalidDataException("主存端口或悬空使能约定与底版不符");
        folded[mem.Address[0]]=bank&1;folded[mem.Address[1]]=bank>>1;
        folded[p.Input(2)]=folded[p.Input(3)]=1;
        var kept=new List<int>();
        for(int i=p.First;i<p.End;i++){
            var c=Bound(i);
            int w=c.Kind switch{
                Kind.Invert when c.A<2=>1-c.A,
                Kind.And when c.A==0||c.B==0=>0,
                Kind.And when c.A==1=>c.B,
                Kind.And when c.B==1=>c.A,
                Kind.Mux when c.C<2=>c.C==0?c.A:c.B,
                Kind.FlipFlop when c.B==0=>0,
                _=>-1
            };
            if(w>=0)folded.Add(c.Y,w);else kept.Add(i);
        }
        var mux=root.Parts.Single(t=>t.Name=="Multiplexer"&&t.Pins[0].SequenceEqual(p.Port(0)));
        kept.AddRange(Enumerable.Range(mux.First,mux.Count));
        var ff=kept.Where(k=>F.Units[k].Kind==Kind.FlipFlop).Select(k=>F.Units[k].Y);
        var rows=Enumerable.Range(0,256).SelectMany(row=>mem.Rows[4*row+bank]);
        if(!ff.SequenceEqual(rows))throw new InvalidDataException("存储行与底版的 4r + b 映射不一致");
        return kept.ToArray();
    }
    // Compose a single flat die from the actual gate identities. The bank
    // folding is local to each physical memory instance. The original private
    // DM can never be selected in this package and is left out altogether.
    int[] CompleteChip(Fabric f){
        if(f.SystemBus==null||f.Source.Memory!=MemoryPath.Linked)throw new InvalidDataException("SoC requires the linked system profile");
        var aux=f.SystemBus;
        var dm=f.Cpu.Child("DM");var bridge=f.Source.Adapter!;
        var gates=Range(f.Cpu).Where(i=>i<dm.First||i>=dm.End).ToList();
        var link=f.Source.Link!;
        for(int i=bridge.First;i<bridge.End;i++){
            var c=f.Units[i];if(c.Kind!=Kind.Mux)continue;
            if(c.C!=f.Source.Linked||!link.PrivateRead.Contains(c.A))throw new InvalidDataException("unexpected bank select");
            gates.Add(i);replacements.Add(i,c with{A=0});
        }
        gates.AddRange(Enumerable.Range(aux.First,aux.End-aux.First));
        var ram=f.MainRam.Select(m=>m.Part).OrderBy(p=>p.First).ToArray();
        int cursor=f.Cache.First;
        foreach(var p in ram){
            gates.AddRange(Enumerable.Range(cursor,p.First-cursor));
            int bank=Array.FindIndex(f.MainRam,m=>m.Part==p);
            var plan=new Blueprint(f,"bank",bank);
            foreach(int k in plan.Indices){
                if(k>=p.First&&k<p.End){
                    gates.Add(k);
                    var c=plan.Bound(k);
                    if(c!=f.Units[k])replacements.Add(k,c);
                }
            }
            cursor=p.End;
        }
        gates.AddRange(Enumerable.Range(cursor,f.Cache.End-cursor));
        // Drop the now-unused clock-enable terms feeding only the removed
        // private memory, but fail if any such signal reaches real logic.
        var available=gates.ToHashSet();
        var consumed=new HashSet<int>();
        foreach(int i in gates){
            var c=Bound(i);
            for(int j=0;j<c.Design.InputCount;j++)consumed.Add(c.Input(j));
        }
        bool Dangling(int i){
            var c=Bound(i);
            if(c.Kind==Kind.FlipFlop||consumed.Contains(c.Y))return false;
            for(int j=0;j<c.Design.InputCount;j++){
                int src=f.Drivers[c.Input(j)];
                if(src>=0&&!available.Contains(src))return true;
            }
            return false;
        }
        return gates.Where(i=>!Dangling(i)).ToArray();
    }
    public Blueprint(Fabric f,string id,int bank=0)
    {
        F=f;Id=id;Bank=bank;
        void Port(string name,bool output,params int[] bits){
            if(bits.Length==0||Ports.Any(p=>p.Name==name))throw new InvalidDataException(name);
            var p=new Pad(name,output,bits);Ports.Add(p);
            if(!output)foreach(var (i,bit) in bits.Index())Inputs.Add(bit,p.At(i));
        }
        void Input(string name,params int[] bits)=>Port(name,false,bits);
        void Output(string name,params int[] bits)=>Port(name,true,bits);
        void Controls(){Input("clk",f.Source.Clk);Input("rst",f.Source.Rst);}
        ProgramBits=[];
        switch(id){
            case "mx1":case "mx5":{
                if((id=="mx5")!=(f.Source.Mode==Mode.Pipeline)||!f.Source.Extended)throw new InvalidDataException(id);
                Root=f.Cpu;
                Indices=CompleteChip(f);
                Controls();Input("im_load",Load);Input("im_serial",Serial);
                ProgramBits=f.Rom!.Rows.SelectMany(x=>x).ToArray();
                var s=f.SystemBus!;
                foreach(var input in s.Inputs)Input(input.Key,input.Value);
                foreach(var key in new[]{"wb_pc","wb_ir","wb_valid","wb_we","wb_rd","wb_data","bus_hold","exception","interrupt"})
                    Output(key,s[key]);
                Output("mem_write",f.Cache.Pin("MemWrite"));
                if(Inputs.Count!=35||Outputs.Length!=107)throw new InvalidDataException("Expected 142 core signals");
                break;
            }
            case "cpu":case "pipe":case "corex":case "pipex":{
                if((id is "pipe" or "pipex")!=(f.Source.Mode==Mode.Pipeline)||(id is "corex" or "pipex")!=f.Source.Extended)throw new InvalidDataException(id);
                var b=Root=f.Cpu;var link=f.Source.Adapter!;
                var aux=f.SystemBus;
                Indices=Range(b).Concat(Enumerable.Range(link.First,link.Count))
                    .Concat(aux==null?[]:Enumerable.Range(aux.First,aux.End-aux.First)).ToArray();
                Controls();Input("im_load",Load);Input("im_serial",Serial);
                Input("use_cache",f.Source.Linked);
                ProgramBits=f.Rom!.Rows.SelectMany(x=>x).ToArray();
                if(ProgramBits.Length!=(aux==null?1024:2048))throw new InvalidDataException("Wrong IM width");
                Input("rd_data",f.Cache.Pin("OutData"));
                Output("mem_addr",f.Cache.Pin("MemAddr"));Output("wr_data",f.Cache.Pin("MemData"));
                Output("mem_read",f.Cache.Pin("MemRead"));Output("mem_write",f.Cache.Pin("MemWrite"));
                Output("pc",b.Bus("PC"));Output("ir",b.Pin("Instr"));
                if(aux!=null){
                    foreach(var input in aux.Inputs)Input(input.Key,input.Value);
                    foreach(var output in aux.Outputs)Output(output.Key,output.Value);
                    break;
                }
                Output("wb_we",b.Pin("RegWrite"));Output("wb_rd",b.Pin("RegAddr"));Output("wb_data",b.Pin("RegData"));
                if(id=="pipe"){
                    Output("wb_pc",b.Pin("WBPC"));Output("wb_ir",b.Pin("WBInstr"));Output("wb_valid",b.Pin("WValid"));
                    Output("stall",b.Pin("Stall"));Output("flush",b.Pin("Flush"));
                }
                break;
            }
            case "cache":{
                var b=Root=f.Cache;var ram=b.Child("RAM");
                // The four RAMs, bank selection, write-through bypass and their
                // address logic are the original board-level RAM subcircuit.
                Indices=Range(b).Where(i=>i<ram.First||i>=ram.End).ToArray();
                Controls();Input("addr_word",b.Pin("MemAddr")[2..12]);
                Input("mem_read",b.Pin("MemRead"));Input("mem_write",b.Pin("MemWrite"));
                var read=new HashSet<int>(Indices.SelectMany(i=>Enumerable.Range(0,f.Units[i].Design.InputCount).Select(k=>f.Units[i].Input(k))));
                if(b.Pin("MemData").Any(read.Contains))Input("wr_data",b.Pin("MemData"));
                for(int j=1;j<=4;j++)Input("bank"+j,ram.Pin(j.ToString()));
                Output("rd_data",b.Pin("OutData"));Output("found",b.Bus("Found"));
                Output("hits",b.Pin("Hit"));Output("requests",b.Pin("All"));break;
            }
            case "bank":{
                if(bank is <0 or >3)throw new ArgumentOutOfRangeException(nameof(bank));
                var b=Root=f.Cache.Child("RAM");var ram=f.MainRam[bank];var p=ram.Part;
                Indices=BankCells(ram,b,bank);
                Controls();Input("row",ram.Address[2..]);Input("we",p.Input(6));Input("wd",p.Port(7));
                Output("rd",b.Pin((bank+1).ToString()));break;
            }
            case "alu":{
                var b=Root=f.Cpu.Child("ALU");Indices=Range(b).ToArray();
                var add=b.Parts.Single(p=>p.Name=="Adder");
                Input("a",add.Port(0));Input("b",add.Port(1));Input("op",b.Bus("type"));
                Output("y",b.Pin("outputA"));Output("branch",b.Pin("zero"));break;
            }
            case "adder":{
                var b=Root=f.Cpu.Child("ALU");var p=b.Parts.Single(p=>p.Name=="Adder");
                Indices=Enumerable.Range(p.First,p.Count).ToArray();
                Input("a",p.Port(0));Input("b",p.Port(1));Input("cin",p.Port(3));
                Output("y",p.Port(2));Output("cout",p.Port(4));break;
            }
            case "grf":{
                var b=Root=f.Cpu.Child("GRF-32");Indices=Range(b).ToArray();Controls();
                foreach(var name in new[]{"A1","A2","A3","A3_2","A4","WE","WE2","WD","WD2"})Input(name.ToLowerInvariant(),b.Pin(name));
                foreach(var name in new[]{"RD1","RD2","RD4"})Output(name.ToLowerInvariant(),b.Pin(name));break;
            }
            default:throw new ArgumentOutOfRangeException(nameof(id));
        }
        var nodes=new HashSet<int>(ProgramBits);
        foreach(var n in Inputs.Keys)if(n>=0)nodes.Add(n);
        foreach(int k in Indices)if(!nodes.Add(f.Units[k].Y))throw new InvalidDataException($"Conflicting driver N{f.Units[k].Y}");
        void Bind(int n,int k){
            if(nodes.Contains(n))return;
            if(f.Drivers[n]==-2){
                Constants.Add(n,f.Values[n]);nodes.Add(n);return;
            }
            throw new InvalidDataException($"Unbound {id}.N{n} driven by {f.Drivers[n]} used by {(k<0?"output":f.Owner(k).Path)}");
        }
        foreach(int k in Indices){
            var c=Bound(k);
            for(int i=0;i<c.Design.InputCount;i++)Bind(c.Input(i),k);
        }
        foreach(int n in Outputs)Bind(n,-1);
        LiveNodes=nodes.Order().ToArray();
    }
    public static string Key(Fabric f)=>f.Source.Mode switch{Mode.Cache=>"cache",Mode.Single=>f.Source.Extended?"corex":"cpu",_=>f.Source.Extended?"pipex":"pipe"};
    public static Blueprint Main(Fabric f,bool cache)=>new(f,cache?"cache":Key(f));
    public int Unit(int ordinal)=>Indices[ordinal];
    public int SourceNode(int ordinal, int port)=>port==4?F.Units[Unit(ordinal)].Y:Bound(Unit(ordinal)).Input(port);
}

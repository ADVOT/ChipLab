using ChipLab.Engine;
namespace ChipLab.Silicon;

// Named observation points. Only signals that survive mapping, constants or
// justified identity adapters may be read on the integrated dies. No observer
// drives the fault simulation. A RAM word comes from bank (word & 3), row word
// in the original course memory, i.e. physical row (word >> 2).
public sealed partial class FaultNetwork
{
    readonly record struct WatchWord(string Name,FaultDomain Domain,int[] Wires);
    readonly List<WatchWord> observed=[];
    readonly Dictionary<string,int[]> pins=[];
    void Catalog(){
        var f=machine.F;var sys=f.SystemBus;
        void Add(string name,FaultDomain domain,int[] w){
            if(w.Length is <1 or >32)throw new InvalidDataException($"探针 {name} 位宽异常");
            observed.Add(new(name,domain,w));
        }
        void Bind(string label,string syskey,string pin)=>pins[label]=sys!=null?sys[syskey]:f.Cpu.Pin(pin);
        if(!machine.Isolated){
            var pc=f.Cpu.Bus("PC");Add("取指 PC",FaultDomain.Control,pc);
            pins["提交 PC"]=sys!=null?sys["wb_pc"]:machine.Piped?f.Cpu.Pin("WBPC"):pc;
            pins["机器码"]=sys!=null?sys["wb_ir"]:machine.Piped?f.Cpu.Pin("WBInstr"):f.Cpu.Pin("Instr");
            if(machine.Piped||sys!=null)Bind("提交有效","wb_valid","WValid");
            Bind("写使能","wb_we","RegWrite");Bind("目标寄存器","wb_rd","RegAddr");Bind("写回数据","wb_data","RegData");
            if(f.Rom!=null)foreach(var (k,row) in f.Rom.Rows.Index())Add($"IM 字 {k}",FaultDomain.Program,row);
        }
        if(sys!=null){
            foreach(var (tag,label) in new[]{("status","Status"),("cause","Cause"),("epc","EPC"),
                ("badvaddr","BadVAddr"),("index","Index"),("entry_hi","EntryHi"),("entry_lo","EntryLo"),
                ("active_irq","服务中 IRQ")})Add("CP0 · "+label,FaultDomain.Cp0,sys[tag]);
            foreach(var (tag,label) in new[]{("bus_count","总线等待计数"),("outstanding","未完成请求"),
                ("commit_count","硬件提交计数"),("bus_valid","总线请求"),("bus_accept","总线接收"),("bus_hold","总线保持"),
                ("redirect","重定向")})Add(label,FaultDomain.Control,sys[tag]);
            // The two display-only ORs are pruned on mx5. Never sample the
            // teaching graph in their place on the monolithic circuit.
            if(machine.Piped&&!state.Plan.Monolithic){
                Add("暂停",FaultDomain.Control,sys["stall"]);Add("冲刷",FaultDomain.Control,sys["flush"]);
            }
            pins["中断"]=sys["interrupt"];pins["异常"]=sys["exception"];
            Add("DTLB · LRU",FaultDomain.Translation,sys["tlb_lru"]);
            for(int j=0;j<8;j++){
                var bits=sys["slot"+j];
                if(bits.Length!=40)throw new InvalidDataException("DTLB 表项位宽");
                string entry=$"DTLB {j%4} 组 {j/4} 路 · ";
                Add(entry+"VPN | ASID",FaultDomain.Translation,bits[..32]);
                Add(entry+"占用 | PFN | DVG",FaultDomain.Translation,bits[32..]);
            }
        }
        if(machine.Linked){
            pins["存储写"]=f.Cache.Pin("MemWrite");pins["存储读"]=f.Cache.Pin("MemRead");
            pins["写地址"]=f.Cache.Pin("MemAddr");pins["写数据"]=f.Cache.Pin("MemData");
            pins["读数据"]=f.Cache.Pin("OutData");pins["命中"]=f.Cache.Bus("Found");
            Add("Cache · 命中计数",FaultDomain.Cache,f.Cache.Pin("Hit"));
            Add("Cache · 访问计数",FaultDomain.Cache,f.Cache.Pin("All"));
            foreach(var (set,group) in machine.Groups.Index()){
                var lru=group.Child("LRU");
                for(int way=0;way<4;way++){
                    string tag=$"Cache {set} 组 {way} 路 · ";
                    Add(tag+"有效",FaultDomain.Cache,group.Bus("V"+way));
                    Add(tag+"Tag",FaultDomain.Cache,group.Bus("T"+way));
                    Add(tag+"LRU",FaultDomain.Cache,lru.Bus("R"+way));
                    var block=group.Children.Single(b=>b.Owner!.Label=="Block"+(way+1));
                    for(int i=0;i<4;i++)Add(tag+$"字 {i}",FaultDomain.Cache,block.Pin("Out"+(i+1)));
                }
            }
            for(int i=0;i<1024;i++)Add($"主存 0x{i*4:X3} · B{i&3} 行 {i>>2}",
                FaultDomain.Memory,f.MainRam[i&3].Rows[i]);
        }else{
            pins["存储写"]=f.Cpu.Pin("MemWrite");
            pins["存储读"]=machine.Piped?f.Cpu.Pin("MemRead"):f.Cpu.Bus("MemtoReg");
            pins["写地址"]=f.Cpu.Sub("DM").Port("Addr");pins["写数据"]=f.Cpu.Pin("MemData");
            pins["读数据"]=f.Source.Link!.PrivateRead;
            foreach(var (k,row) in f.Dm!.Rows.Index())Add($"私有 DM 0x{k*4:X2}",FaultDomain.Memory,row);
        }
        pins["读地址"]=pins["写地址"];
    }
    void VerifyWords(byte[] reference){
        var expected=machine.F.Values;
        foreach(var word in observed)foreach(int n in word.Wires)if(reference[n]!=expected[n])
            throw new InvalidDataException($"C{machine.Cycle} 对照状态 {word.Name} N{n} 应为 {expected[n]}，得到 {reference[n]}");
        foreach(var (name,wires) in pins)foreach(int n in wires)if(reference[n]!=expected[n])
            throw new InvalidDataException($"C{machine.Cycle} 对照接口 {name} N{n} 应为 {expected[n]}，得到 {reference[n]}");
    }
    // Preserve the per-bit mask. Never turn a partially unknown nibble into
    // four unknown bits merely because the hexadecimal display contains X.
    FaultDelta Delta(string name,FaultDomain domain,UncertainWord a,UncertainWord b,int[]? w,bool explain){
        uint mask=(a.Bits^b.Bits)|(a.Unknown^b.Unknown);
        FaultBit[]? links=null;
        if(explain&&w!=null){
            List<FaultBit>? bits=null;
            for(int i=0;i<w.Length;i++)if((mask>>i&1)!=0&&nodeAt[w[i]]>=0)
                (bits??=[]).Add(new(i,nodeAt[w[i]]));
            links=bits?.ToArray();
        }
        return new(name,a,b,domain,links);
    }
    FaultDelta[] Interior(byte[] before,byte[] after,bool explain){
        if(before==after)return [];
        List<FaultDelta> result=[];
        foreach(var item in observed){
            var w=item.Wires;
            foreach(int n in w)if(before[n]!=after[n]){
                result.Add(Delta(item.Name,item.Domain,Read(w,before),Read(w,after),w,explain));break;
            }
        }
        return result.ToArray();
    }
}

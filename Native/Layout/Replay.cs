using ChipLab.Engine;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;

namespace ChipLab.Silicon;

// Expected retirements come from isa_stress.py, not from either microarchitecture.
// A comparison always clocks an isolated copy. Opening a case changes no live RAM.
public sealed record ReplayFixture(int Id,string Name,uint Wait,uint After,uint IRQ,uint Busy,
    uint[] Main,uint[] Kernel,int[] Clocks,uint[][] Commits,uint[][] Faults,uint[][] Requests,
    uint[] FinalRAM,uint[] FinalCP,uint[][] Entries)
{
    public string Family=>Id<44?"course":Name.Split('-')[0];
    public string Caption=>Family switch{
        "bypass"=>"旁路与连续依赖","loop"=>"访存、循环与冲刷","thrash"=>"四路冲突与地址别名",
        "link"=>"嵌套调用与双链接","trap"=>"精确异常与返回","dtlb"=>"地址空间与页权限",
        "replace"=>"TLB 两路替换","irq"=>"总线等待与中断",_=>Name
    };
    public string Note=>Family switch{
        "bypass"=>"连续改写源寄存器，留意 $zero 和两个旁路同时有效时取哪个值。",
        "loop"=>"lw 后紧接 beq，错误路径上的 sw 不应写入主存。循环里的同一个 PC 会多次提交。",
        "thrash"=>"地址跨过多个 64 B 间隔。观察各块争用同一组时，刚命中的块如何改变下一次淘汰。",
        "link"=>"jal 写 $ra，jalr 使用另一链接寄存器。核对两个返回地址和被跳过的写入。",
        "trap"=>"对比有符号溢出、非法编码和非对齐访存。处理程序让 EPC 加 4，故障指令不计入提交。",
        "dtlb"=>"通过 EntryHi、EntryLo 和 Index 建表。比较 ASID、G、V、D 位及缺失与无效两种异常入口。",
        "replace"=>$"把两页装入第 {(Main[0]>>8)&3} 组，访问先装入的页，再写第三页。tlbwr 应淘汰另一页，随后 tlbp 应查询失败。",
        "irq"=>"定时请求按提交计数触发，等待由外部引脚产生。对照 EPC、处理程序和恢复后的首条指令。",
        _=>"按提交次序对照 PC、机器码和全部通用寄存器。每条指令下可分别跳回两个核的对应时钟。"
    };
    public static ReplayFixture[] Read(string folder){
        using var info=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder,"replays.json")));
        using var f=File.OpenRead(Path.Combine(folder,"replays.gz"));
        if(Convert.ToHexStringLower(SHA256.HashData(f))!=info.RootElement.GetProperty("sha").GetString())
            throw new InvalidDataException("程序集指纹和索引不一致");
        f.Position=0;using var zip=new GZipStream(f,CompressionMode.Decompress);
        var all=JsonSerializer.Deserialize<ReplayFixture[]>(zip)??throw new InvalidDataException("未找到对照数据");
        if(all.Length!=info.RootElement.GetProperty("programs").GetInt32())throw new InvalidDataException("用例数");
        foreach(var (id,p) in all.Index()){
            if(p.Id!=id||p.Main.Length is <1 or >32||p.Kernel.Length>32||p.Wait>3||p.IRQ>63||
                p.Commits.Length==0||p.Commits.Any(x=>x.Length!=34)||p.Clocks.Length!=2||p.Clocks.Any(v=>v is <1 or >2500)||
                p.Requests.Any(t=>t.Length!=5)||p.Faults.Any(t=>t.Length!=5)||p.Entries.Length!=8||
                p.Entries.Any(t=>t.Length!=3)||p.FinalRAM.Length!=1024||p.FinalCP.Length!=11)
                throw new InvalidDataException("不完整的对照数据 "+id);
        }
        return all;
    }
    public Image32 Program(){
        var lines=new StringBuilder();
        if(Wait!=0)lines.AppendLine($".wait {Wait}");
        if(After>0)lines.AppendLine($".irq {After}, "+string.Join(", ",Enumerable.Range(0,6).Where(b=>(IRQ>>b&1)!=0).Select(b=>"IP"+(b+2))));
        if(Busy!=0)lines.AppendLine($"# BUSY 外部引脚按 {Busy:X8} 的第 0 至 31 位循环施加，独立于机器码");
        foreach(var words in new[]{Main,Kernel}){
            bool trap=ReferenceEquals(words,Kernel);if(trap&&words.Length==0)break;
            if(trap)lines.AppendLine(".kernel");
            var labels=words.Index().Where(item=>(item.Item>>26) is 4 or 5)
                .Select(item=>item.Index+1+(short)item.Item).Where(j=>j>=0&&j<words.Length).ToHashSet();
            foreach(var (j,word) in words.Index()){
                uint pc=(trap?Asm.Kernel:Asm.Base)+(uint)j*4;
                string instruction=Asm.Disassemble(word,pc,true);
                // The debugger prints the destination PC. The assembler takes
                // either a label or a signed offset counted in instructions.
                if((word>>26) is 4 or 5){
                    int target=j+1+(short)word;
                    instruction=instruction[..(instruction.LastIndexOf(',')+1)]+" "+(labels.Contains(target)?"L"+target:((short)word).ToString());
                }
                if(labels.Contains(j))instruction="L"+j+": "+instruction;
                if(Family=="replace"&&j is 4 or 9 or 12 or 15 or 19 or 21&&!trap)
                    instruction+="  # "+(j switch {4=>"先写空的第 0 路",9=>"第二页应写入第 1 路",12=>"访问第 0 路，改变替换指针",15=>"此时应替换第 1 路",19=>"查找刚被替换的第二页",_=>"第二页缺失，观察异常入口"});
                lines.AppendLine(instruction);
            }
        }
        var image=Asm.CompileSystem(lines.ToString().TrimEnd());
        if(image.MainCount!=Main.Length||!image.Lines.Select(x=>x.Word).SequenceEqual(Main.Concat(Kernel))||
            image.WaitStates!=Wait||image.InterruptAfter!=After||image.IrqMask!=IRQ)
            throw new InvalidDataException("机器码回读不符 "+Name);
        return image;
    }
    public void Supply(Computer c){
        int count=Clocks[c.Piped?1:0];
        for(int cycle=1;cycle<=count;cycle++)
            if((Busy>>((cycle-1)&31)&1)!=0)c.Schedule(cycle,new ExternalPins(0,true));
    }
    public bool Matches(Computer c){
        if(!c.Extended||c.Isolated||c.Program.MainCount!=Main.Length||c.Program.WaitStates!=Wait||
            c.Program.InterruptAfter!=After||c.Program.IrqMask!=IRQ||
            !c.Program.Lines.Select(q=>q.Word).SequenceEqual(Main.Concat(Kernel)))return false;
        int count=Clocks[c.Piped?1:0];
        if(c.Stimulus.Any(x=>x.Key>count))return false;
        for(int j=0;j<count;j++)if(c.PinsAt(j+1)!=new ExternalPins(0,(Busy>>(j&31)&1)!=0))return false;
        return true;
    }
    public ReplayTrace Check(Computer c,bool isolated=true){
        if(!c.Extended||c.Isolated)throw new ArgumentException("需要系统核");
        if(isolated)c=c.Fork();
        c.Load(Program());Supply(c);
        var f=c.F;var list=new List<CommitSpot>();var faults=new List<int>();var requests=new List<int>();
        var snapshots=new Dictionary<int,IssueSpot>();var timing=new List<ReplayBeat>();
        uint S(string key)=>f.Sys(key);
        void Eq(uint got,uint expected,string label){
            if(got!=expected)throw new InvalidDataException($"{Id} · {c.Mode} · C{c.Cycle} · {label} 读到 {got:X8}，预期 {expected:X8}");
        }
        int held=0,stalls=0,flushes=0;
        while(!c.End){
            int cycle=c.Cycle;if(cycle>Clocks[c.Piped?1:0])throw new InvalidDataException("未按预期停止 "+Name);
            var current=c.Slots[3];var wb=c.Slots[4];
            if(c.Held)held++;else if(c.Stall)stalls++;
            if(c.Flush)flushes++;
            if(current.Token!=0&&current.InProgram&&!c.Held)
                snapshots[current.Token]=new(cycle,current.Pc,current.Ir,S("entry_hi"),S("tlb_set"),S("tlb_target"),
                    S("tlb_lru"),S("vaddr"),c.Memory.Address,c.Hit,S("tlb_hit")!=0);
            if(c.Memory.Active){
                if(requests.Count>=Requests.Length)throw new InvalidDataException("多余的访存");
                var r=Requests[requests.Count];requests.Add(cycle);
                Eq(c.Memory.Writing?1u:0,r[0],"写使能");Eq(S("vaddr"),r[1],"VA");
                Eq(c.Memory.Address,r[2],"PA");Eq(c.Memory.Writing?c.Memory.Data:c.OutData,r[3],"数据");
                Eq(c.Hit?1u:0,r[4],"命中");
            }
            var tick=c.Tick()!;var action=tick.SystemEvent!.Value;
            timing.Add(new(cycle,tick.Slots.Select(s=>s.Token).ToArray(),tick.Committed?list.Count:-1,
                action.Held,tick.Stalled,tick.Flushed||action.Redirect,action.Interrupt||action.Exception,
                tick.HasMemory,tick.Hit,current.Ir,current.Pc,tick.Slots[0].Pc));
            if(tick.Committed){
                if(list.Count>=Commits.Length)throw new InvalidDataException("多余的提交");
                var row=Commits[list.Count];Eq(wb.Pc,row[0],"PC");Eq(wb.Ir,row[1],"IR");
                for(int j=0;j<32;j++)Eq(f.Gpr(j),row[j+2],Asm.R(j));
                if(!snapshots.TryGetValue(wb.Token,out var issue)||issue.Pc!=wb.Pc||issue.Word!=wb.Ir)
                    throw new InvalidDataException($"提交无法定位到实际流水级 {Id}/{cycle}/{wb.Token}");
                list.Add(new(cycle,wb.Token,issue,tick.WriteReg,tick.WriteData));
            }
            if(action.Interrupt||action.Exception){
                if(faults.Count>=Faults.Length)throw new InvalidDataException("多余的异常");
                var e=Faults[faults.Count];faults.Add(cycle);
                Eq(S("exc_code"),e[0],"ExcCode");Eq(S("epc"),e[2],"EPC");Eq(f.Pc,e[3],"入口");Eq(S("badvaddr"),e[4],"BadVAddr");
                if(!action.Interrupt)Eq(action.Pc,e[1],"故障 PC");
            }
        }
        if(c.Cycle-1!=Clocks[c.Piped?1:0]||list.Count!=Commits.Length||faults.Count!=Faults.Length||requests.Count!=Requests.Length)
            throw new InvalidDataException("周期或事件数量不符 "+Name);
        for(int i=0;i<1024;i++)Eq(f.RamWord((uint)i*4),FinalRAM[i],"主存");
        string[] keys=["index","entry_lo","badvaddr","entry_hi","status","cause","epc"];
        for(int j=0;j<keys.Length;j++)Eq(S(keys[j]),FinalCP[j],keys[j]);
        for(int i=0;i<4;i++)Eq(f.Values[f.SystemBus!["tlb_lru"][i]],FinalCP[i+7],"TLB LRU");
        for(int i=0;i<8;i++){
            var node=f.SystemBus!["slot"+i];var slot=Entries[i];
            Eq(f.Values[node[39]],slot[0],"存在位");Eq(f.Word(node[..32]),slot[1],"EntryHi");
            Eq(f.Word(node[32..35])|f.Word(node[35..39])<<8,slot[2],"EntryLo");
        }
        return new(list.ToArray(),faults.ToArray(),requests.ToArray(),held,stalls,flushes,timing.ToArray());
    }
}
public sealed record IssueSpot(int Cycle,uint Pc,uint Word,uint EntryHi,uint Group,uint Target,uint Lru,uint Va,uint Address,bool Hit,bool Translated);
public sealed record CommitSpot(int Cycle,int Token,IssueSpot Issue,int WriteReg,uint WriteData);
public sealed record ReplayTrace(CommitSpot[] Commits,int[] Faults,int[] Accesses,int Held,int Stalls,int Flushes,ReplayBeat[] Timing);
public sealed record ReplayBeat(int Cycle,int[] Tokens,int Retirement,bool Held,bool Stalled,bool Flushed,bool Trap,
    bool Memory,bool Hit,uint IssueWord,uint IssuePc,uint FetchPc)
{
    public string Title=>Trap?"异常或中断":Held?"等待总线":Stalled?"流水线停顿":Flushed?"重定向或冲刷":
        Memory?(Hit?"Cache 命中":"Cache 缺失"):Retirement>=0?"提交":"推进";
}

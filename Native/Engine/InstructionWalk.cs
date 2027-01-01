namespace ChipLab.Engine;

// One occurrence, including stalls and squashes. Each sample stores the actual
// bit numbers of a bus. The five views of a single-cycle instruction share
// one edge. A preview runs a separate copy of the electrical state.
public sealed record BusSample(string Label,string Role,int[] Wires,uint Value,uint Previous,uint Active)
{
    public int Width=>Wires.Length;
    public uint Toggled=>Value^Previous;
    public int Unit(Fabric f,int bit)=>f.Drivers[Wires[bit]];
    public int At(int bit)=>(int)(Value>>bit&1);
    public bool Uses(int bit)=>(Active&(1u<<bit))!=0;
    public bool Flips(int bit)=>(Toggled&(1u<<bit))!=0;
    public string Format(uint v)=>Width==1?v.ToString():"0x"+v.ToString("X"+((Width+3)/4));
}
public sealed record StageSample(int Cycle,int Stage,string Caption,string Detail,BusSample[] Buses,bool Recorded)
{
    public string Outcome{get;internal set;}="";
    public bool Repeated{get;internal set;}
    public bool Squashed{get;internal set;}
    public bool Retired{get;internal set;}
    public bool Access{get;internal set;}
}
public sealed class InstructionWalk
{
    public readonly int Token,Origin;
    public readonly bool Pipeline,Cache;
    public readonly Slot Slot;
    public readonly List<StageSample> Steps=[];
    public string Summary{get;private set;}="";
    public string Result{get;private set;}="";
    public bool Complete{get;private set;}
    public int FirstCycle=>Steps[0].Cycle;
    public int LastCycle=>Steps[^1].Cycle;
    public bool TruncatedStart=>FirstCycle>Token;
    public static int Choose(Computer c,int stage){
        if(c.Isolated)return c.Requests.Count==0?0:Math.Min(c.Requests.Count,c.Cycle);
        if(c.Slots[Math.Clamp(stage,0,4)].Token>0)return c.Slots[Math.Clamp(stage,0,4)].Token;
        int token=c.Slots.FirstOrDefault(s=>s.Token>0).Token;
        return token>0?token:c.History.LastOrDefault(h=>h.Committed)?.Slots[4].Token??0;
    }
    public InstructionWalk(Computer live,int token,int? firstCycle=null){
        Token=token;Origin=live.Cycle;Pipeline=live.Piped;Cache=live.Isolated;
        if(token<=0||token>Origin||Cache&&token>live.Requests.Count)throw new ArgumentOutOfRangeException(nameof(token));
        var c=live.Fork();
        int start=firstCycle??Math.Max(token,Origin-24);
        if(start<token||start>100000)throw new ArgumentOutOfRangeException(nameof(firstCycle));
        c.Seek(start-1);
        if(!Cache){
            Slot=c.Slots.FirstOrDefault(s=>s.Token==token);
            if(Slot.Token!=token)throw new InvalidOperationException("此动态指令已离开观察窗口。");
        }
        var flow=new Activity(c);
        while(!c.End&&c.Cycle<=100000&&c.Cycle-start<48){
            int pos=Pipeline?Array.FindIndex(c.Slots,s=>s.Token==token):0;
            if(pos<0)break;
            if(!Cache&&(c.Slots[pos].Pc!=Slot.Pc||c.Slots[pos].Ir!=Slot.Ir))
                throw new InvalidDataException("取指标识与流水级中的 PC 或机器码不一致");
            if(c.Cycle>start)flow.Refresh();
            // A waiting single-cycle core still has one dynamic instruction.
            // Present IF/ID/EX once, then one observation for each held MEM.
            int from=!Cache&&!Pipeline&&c.Cycle>token?3:pos;
            for(int j=from;j<=(Pipeline?pos:!Cache&&c.Held?3:4);j++){
                var sample=Sample(c,flow,j,c.Cycle<Origin);
                sample.Repeated=Steps.Count>0&&Steps[^1].Stage==j;
                Steps.Add(sample);
            }
            var last=Steps[^1];
            int dest=c.WriteReg;
            uint before=dest>=0?c.F.Gpr(dest):0;
            uint addr=c.Memory.Address;
            var entry=c.Tick()!;
            bool committed=(!Pipeline||pos==4)&&entry.Committed;
            if(Cache){
                last.Access=entry.Mem.Active;Complete=true;Result="请求完成";
                Summary=entry.Mem.Active?(entry.Hit?"命中":"缺失")+"  ·  路 "+entry.Way+"  ·  "+
                    (entry.Mem.Writing?"主存 "+Asm.Hex(c.F.RamWord(addr)):"读出 "+Asm.Hex(entry.Value)):"本拍没有请求";
                break;
            }
            if(!Pipeline||pos==3)last.Access=entry.Mem.Active;
            var sys=entry.SystemEvent;
            if(committed){
                last.Retired=true;Result="提交";Complete=true;
                if(dest>0){
                    uint after=c.F.Gpr(dest);
                    if(after!=entry.WriteData)throw new InvalidDataException("写回数据与寄存器 Q 不同");
                    Summary=$"{Asm.R(dest)}    {Asm.Hex(before)} → {Asm.Hex(after)}"+(after==before?"    写入值未变":"");
                }else Summary=dest==0?"目标是 $zero，寄存器保持为 0":"本条指令不写通用寄存器";
                if(sys?.Interrupt==true&&!Pipeline)Summary+="  ·  随后响应中断";
                last.Outcome=Result;break;
            }
            if(Pipeline&&c.Slots.Any(s=>s.Token==token)){
                int next=Array.FindIndex(c.Slots,s=>s.Token==token);
                if(next!=pos&&next!=pos+1)throw new InvalidDataException("同一取指跨越流水级");
                if(next==pos)last.Outcome=sys?.Held==true?"等总线":"保持";
                continue;
            }
            if(!Pipeline&&sys?.Held==true){
                if(c.Slots[0].Token!=token)throw new InvalidDataException("总线等待中取指编号变化");
                last.Outcome="等总线";continue;
            }
            Complete=true;
            if(sys is {Exception:true} fault&&(!Pipeline||pos==3)){
                Result=last.Outcome="异常";Summary=Asm.FaultName(fault.Code)+"    入口 "+Asm.Hex(fault.NextPc);
            }else{
                last.Squashed=true;Result=last.Outcome="冲刷";
                Summary=(sys?.Redirect==true?"系统重定向":"控制流转移")+"，这次取指未提交。新 PC "+Asm.Hex(c.F.Pc,4);
            }
            break;
        }
        if(Steps.Count==0)throw new InvalidOperationException("当前没有可观察的指令或请求。");
        if(!Complete){Result="片段";Summary="观察窗口内尚未提交，可继续查看后续时钟。";}
    }
    // Read an existing sampled stage. Unlike constructing a walk this never
    // clones, replays or advances a machine. Call after Activity.Refresh().
    public static StageSample Inspect(Computer computer,Activity flow,int stage){
        if(!ReferenceEquals(computer,flow.C))throw new ArgumentException("信号来自另一台计算机",nameof(flow));
        if((uint)stage>=5)throw new ArgumentOutOfRangeException(nameof(stage));
        return Sample(computer,flow,stage,false);
    }
    static StageSample Sample(Computer c,Activity flow,int stage,bool recorded){
        var f=c.F;
        List<BusSample> data=[];
        void Bus(string label,string detail,int[] wires){
            if(wires.Length is <1 or >32)throw new InvalidDataException("总线宽度 "+label);
            uint mask=0;
            foreach(var (i,n) in wires.Index())if((flow.Nodes[n]&(1<<stage))!=0)mask|=1u<<i;
            data.Add(new(label,detail,wires,f.Word(wires),Fabric.Read(wires,f.PreviousLevels),mask));
        }
        void Sys(string name,string detail){
            if(f.SystemBus?.Wires.TryGetValue(name,out var v)==true)Bus(name,detail,v);
        }
        string title="",text="";
        if(c.Isolated){
            var cache=f.Cache;var group=c.Group;
            switch(stage){
            case 0:
                title="拆分物理地址";text="块内字节、字号、组号和标签直接来自请求地址。";
                Bus("MemAddr","字节地址",cache.Pin("MemAddr"));Bus("Tag","高位标签",cache.Bus("Tag"));
                Bus("Set","4 选 1",cache.Bus("Set"));Bus("Off","块内字号",cache.Bus("Off"));break;
            case 1:
                title="并行匹配";text="有效位和标签均匹配才算命中。";
                for(int k=0;k<4;k++)Bus("H"+k,"路 "+k+" 的匹配",group.Bus("H"+k));
                Bus("Found","命中",cache.Bus("Found"));break;
            case 2:
                title="选择一路";text=c.Hit?"保留命中路。":"先用空路，再按 LRU 顺序选择被替换的路。";
                Bus("Way","所选路",group.Bus("Way"));Bus("Put","装入使能",group.Bus("Put"));
                for(int k=1;k<=4;k++)Bus("Enable"+k,"路 "+(k-1)+" 的使能",group.Bus("Enable"+k));
                break;
            case 3:
                title=c.Memory.Writing?"写直达":"读取数据";text=c.Memory.Writing?"同时更新命中或新装入的路和主存。":"读出端只在读请求中解释为返回值。";
                Bus("MemRead","读请求",cache.Pin("MemRead"));Bus("MemWrite","写请求",cache.Pin("MemWrite"));
                Bus("MemData","写入字",cache.Pin("MemData"));Bus("OutData","返回字",cache.Pin("OutData"));break;
            case 4:
                title="LRU 与计数";text="这是采样边沿前的排序。读取或写入的路在边沿后更新。";
                for(int k=0;k<4;k++)Bus("R"+k,"路 "+k+" 的旧排名",group.Child("LRU").Bus("R"+k));
                Bus("All","累计请求数",cache.Pin("All"));Bus("Hit","累计命中数",cache.Pin("Hit"));break;
            }
        }else{
            bool pipe=c.Piped;
            var cpu=f.Cpu;var grf=cpu.Sub("GRF-32");var alu=cpu.Sub("ALU");
            var slot=c.Slots[stage];uint op=slot.Ir;
            int kind=Asm.CorePath(op,c.Extended);
            int rs=(int)(op>>21&31),rt=(int)(op>>16&31);
            void Cpu(string name,string detail)=>Bus(name,detail,cpu.Signal(name));
            switch(stage){
            case 0:
                title="取出机器码";
                text=pipe?"对齐地址选出一个指令字。IF 有效也可能在下一边沿被冲刷。":"PC 直接选中指令存储器中的一个字。此时尚未写入下一个 PC。";
                Cpu("PC","取指地址");Cpu("Instr","32 位机器码");Cpu(pipe?"F_PC4":"PCplus4","顺序地址");
                if(pipe){Cpu("F_EN","前端使能");Cpu("Flush","分支冲刷请求");}
                break;
            case 1:
                title="译码与读寄存器";
                text=pipe?"读口取寄存器原值。若需要更新的值，旁路选择器会在相应级替换操作数。":"读地址来自指令字段。控制器决定 ALU 输入、访存和目标寄存器。";
                if(pipe)Cpu("D_IR","ID 机器码");
                Cpu(pipe?"D_Type":"type","运算控制");
                if(kind is 1 or 2 or 3 or 4 or 6 or 7 or 8 or 9 or 12 or 13){
                    Bus("A1","读地址 rs",grf.Port("A1"));Bus("RD1",Asm.R(rs)+" 读口",grf.Port("RD1"));
                    if(pipe)Cpu("D_A","写回旁路后");
                }
                if(kind is 1 or 2 or 7 or 8 or 9||(op&0xffe00000)==0x40800000){
                    Bus("A2","读地址 rt",grf.Port("A2"));Bus("RD2",Asm.R(rt)+" 读口",grf.Port("RD2"));
                    if(pipe)Cpu("D_B","写回旁路后");
                }
                if(kind is >=3 and <=7 or 8 or 9)Cpu(pipe?"D_I16":"imm16","立即数字段");
                Cpu(pipe?"D_Src":"ALUsrc","第二操作数选择");
                Cpu(pipe?"D_RegWr":"RegWrite","译码写意图");Cpu(pipe?"D_NPC":"NPC_Sel","PC 来源");
                if(pipe){
                    Cpu("Stall","相关暂停");
                    if(kind>=8){Cpu("D_Target","转移目标");Cpu("D_Redir","译码转移");}
                }
                break;
            case 2:
                title=kind is 1 or 3 or 6 or 7?"加法器与进位":"执行与通路选择";
                text=kind is 1 or 3 or 6 or 7?"C1 由第 0 位产生。选 C1…C32 的每一位可检查对应的进位门。最高进位可能被综合消除。":
                    kind>=8&&pipe?"分支与跳转已经在 ID 判定。未选中的 ALU 导线也可能翻转。":"ALU 并行计算多个候选值。有效结果由选择器确定。";
                if(pipe){
                    Cpu("E_IR","EX 机器码");
                    if(kind is >=1 and <=7){Cpu("E_FA","前递后的 A");Cpu("E_FB","前递后的 B");}
                    if(kind is 1 or 2 or 7){Cpu("FM_A","MEM 到 A");Cpu("FM_B","MEM 到 B");Cpu("FW_A","WB 到 A");Cpu("FW_B","WB 到 B");}
                }
                if(kind is >=1 and <=7||!pipe&&kind is 8 or 9){
                    Bus("ALU A","运算输入 A",alu.Port(1));Bus("ALU B","运算输入 B",alu.Port(2));
                    if(kind is 1 or 3 or 6 or 7){
                        var p=alu.Child!.Parts.Single(p=>p.Name=="Adder");
                        var carries=Enumerable.Range(p.First,p.Count).Where(i=>f.Units[i].Kind==Kind.Or)
                            .Select(i=>f.Units[i]).OrderBy(u=>u.Lane).ToArray();
                        if(carries.Length!=32||carries.Where((u,i)=>u.Lane!=i).Any())throw new InvalidDataException("进位位序");
                        Bus("C1…C32","左端 C32，右端 C1",carries.Select(q=>q.Y).ToArray());
                        Bus("Sum","加法器输出",p.Port(2));
                    }
                    Bus("ALU Y","已选结果",alu.Port("outputA"));
                }
                if(pipe)Cpu("E_Result","EX 结果总线");
                else Bus("NPC","下一地址候选",cpu.Sub("NPC").Port("NPC"));
                if(c.Extended&&((op>>26)==8||(op&0xfc00003f) is 32 or 34))Sys("overflow","有符号溢出");
                break;
            case 3:
                title=c.Held?"总线等待":c.Extended&&f.Sys("exception")!=0?"同步异常":
                    c.Memory.Active?(c.Linked?"访问 Cache":"访问 DM"):kind is 6 or 7?"访存请求":"结果传递";
                text=c.Held?"请求保持稳定。只有 valid 与 ready 同时为 1 才会被接收。":
                    c.Memory.Active&&c.Linked?$"组 {c.Set} · 路 {c.Way} · "+(c.Hit?"命中":"缺失"):"根据访存使能判断是否真的读写。地址线上存在值并不代表发出了请求。";
                if(pipe){Cpu("M_IR","MEM 机器码");Cpu("M_Result","流水寄存值");}
                if(c.Extended){
                    Sys("exception","同步异常");Sys("interrupt","中断响应");
                    if(f.Sys("trap")!=0){Sys("fault_code","异常码候选");Sys("vector","入口地址");}
                    if(kind is 6 or 7){
                        Sys("vaddr","虚拟地址");Sys("tlb_lookup","地址翻译");
                        if(f.Sys("tlb_lookup")!=0){Sys("tlb_hit","标签命中");Sys("tlb_miss","未命中");Sys("tlb_mod","只读页写");}
                        Sys("bus_valid","请求有效");Sys("bus_ready","从端就绪");Sys("bus_accept","接受事务");Sys("bus_hold","等待");
                    }
                    if(f.Sys("priv")!=0){Sys("cp_read","CP0 读取值");Sys("cp_write","CP0 写入值");Sys("epc","异常返回地址");}
                }
                if(c.Linked){
                    Bus("MemRead","Cache 读使能",f.Cache.Pin("MemRead"));Bus("MemWrite","Cache 写使能",f.Cache.Pin("MemWrite"));
                    if(c.Memory.Active){
                        Bus("MemAddr","Cache 物理地址",f.Cache.Pin("MemAddr"));Bus("Found","缓存命中",f.Cache.Bus("Found"));
                        Bus("Way","选中路",c.Group.Bus("Way"));
                        if(c.Memory.Writing)Bus("MemData","写入数据",f.Cache.Pin("MemData"));
                        if(c.Memory.Reading)Bus("OutData","读取数据",f.Cache.Pin("OutData"));
                    }
                }else{
                    var dm=cpu.Sub("DM");
                    Bus("Addr","原 DM 地址",dm.Port("Addr"));Bus("WE","原 DM 写使能",dm.Port("WE"));
                    if(c.Memory.Reading)Bus("Data","原 DM 读口",dm.Port("Data"));
                    if(c.Memory.Writing)Bus("WD","原 DM 写口",dm.Port("WD"));
                }
                if(pipe)Cpu("M_Value","送往 WB");
                break;
            case 4:
                title=c.WriteReg>0?"写回 "+Asm.R(c.WriteReg):"提交判定";
                text=c.WriteReg>0?"写数据在边沿前已稳定。寄存器 Q 在有效上升沿才会更新。":"提交与写寄存器是两个事件。分支或存储可以提交而不改写寄存器。";
                if(pipe)Cpu("W_IR","WB 机器码");
                if(c.Extended){Sys("wb_valid","提交有效");Sys("wb_we","通用寄存器使能");Sys("wb_rd","写入地址");Sys("wb_data","写入数据");Sys("next_pc","前端下一 PC");}
                else{Cpu("RegWrite","写使能");Cpu("RegAddr","目的寄存器");Cpu("RegData","寄存器写口");}
                if(c.WriteReg>0)Bus(Asm.R(c.WriteReg)+" Q","上升沿前旧值",grf.Child!.Bus("R"+c.WriteReg.ToString("00")));
                break;
            }
        }
        return new(c.Cycle,stage,title,text,data.ToArray(),recorded);
    }
}

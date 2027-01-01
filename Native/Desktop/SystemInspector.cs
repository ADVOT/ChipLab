namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static readonly Dictionary<string,(string Caption,string[] Signals)> SystemGroups=new(){
        ["PrivDecode"]=("译码",["issue_ir","issue_pc","priv","mfc0","mtc0","eret","overflow","cp_read","cp_write"]),
        ["DTLB"]=("虚实转换",["vm","vaddr","tlb_set","match0","match1","tlb_hit","tlb_way","tlb_invalid","tlb_mod","tlb_miss","tlb_lru","tlb_target","duplicate"]),
        ["Exceptions"]=("异常",["bad_fetch","bad_data","overflow","exception","fault_code","vector","issue_ok"]),
        ["Interrupts"]=("中断",["hw_irq","timer_irq","irq_after","irq_pulse","commit_count","ip","im","winner","interrupt","active_irq","ack"]),
        ["DataBus"]=("总线",["vaddr","bus_store","bus_valid","bus_wait","bus_count","bus_busy","bus_ready","bus_accept","bus_hold"]),
        ["CP0"]=("控制状态",["status","cause","epc","badvaddr","index","entry_hi","entry_lo","ie","exl","vm"]),
        ["Retirement"]=("提交",["next_pc","redirect","stall","flush","wb_valid","wb_pc","wb_ir","wb_we","wb_rd","wb_data"])
    };
    void SystemInspector(Part p){
        var sys=F.SystemBus!;
        Small("L2    /    "+p.Name,Mint);
        Head(PartName(p));TextLine(SystemHelp(p.Name));
        Pair("结构门实例",Dotted(p.Count),Ice);
        if(p.Name=="Exceptions"&&F.Sys("exception")==1)TextLine(Asm.FaultName(F.Sys("fault_code")),Gold);
        if(p.Name=="CP0"&&F.Sys("exl")==1)TextLine("当前 EXL = 1。"+Asm.FaultName(F.Sys("exc_code")),Gold);
        Dual("门电路","定位版图",()=>GateMap(p),()=>FromPart(p));
        if(p.Name is "Interrupts" or "DataBus")Op("设置外部引脚    ·    I",StimulusPanel,"probe",true);
        Op("展开 Logisim 扩展原理图",()=>OpenExtensionSheet(p),"layers");
        Section("信号    /    点击查看单个位");
        foreach(var k in SystemGroups[p.Name].Signals){
            var bits=sys[k];bool changed=bits.Any(n=>F.Values[n]!=F.PreviousLevels[n]);
            Pair(k,BusText(bits),changed?Gold:Flow.Live(Flow.ForBus(bits))?Mint:Bright,true,"逐位查看 "+k,()=>InspectSignal(k));
        }
        Section("其他模块");
        foreach(var module in sys.Modules)if(p!=module){
            int st=Flow.Parts[module.Id];
            Pair(SystemGroups[module.Name].Caption,module.Name,Flow.Live(st)?Mint:Sub,true,PartName(module),()=>SelectPart(module));
        }
        Op("返回 CPU 数据通路",ToggleSystemFloor,"CPU");
        Op("课程核与系统核",Profiles,"book");
    }
    static string SignalMeaning(string key)=>key switch{
        "status"=>"IE[0] 和 EXL[1] 控制是否允许中断。IM[15:10] 屏蔽 IP7…IP2。VM[16] 为课程扩展，自定义数据页转换开关。",
        "cause"=>"IP[15:10] 是挂起请求，ExcCode[6:2] 是最近一次异常或中断的原因。IP 可同时有多位为 1。",
        "epc"=>"发生同步异常时保存出错 PC。受理外部中断时保存下一 PC。EXL 已经为 1 时保护原先的 EPC。",
        "badvaddr"=>"最近一次取指或数据地址异常的虚拟地址。无地址异常时寄存器保持。",
        "entry_hi"=>"[31:8] 为虚页号 VPN，[7:0] 为地址空间标识 ASID。TLB 异常用故障地址更新虚页号。",
        "entry_lo"=>"PFN[11:8] 给出物理页框。D[2] 允许写，V[1] 指明有效，G[0] 使查找忽略 ASID。",
        "index"=>"[2] 为路号，[1:0] 为组号。tlbp 探测失败会设置 bit 31。",
        "tlb_lru"=>"每组一位，记录本组下一次需要替换的路号。tlbwr 优先选空槽。",
        "hw_irq"=>"六路外部请求，位 0 到位 5 对应 IP2 到 IP7。按 I 排定脉冲。IP7 的仲裁优先级最高。",
        "bus_busy"=>"外设反压输入，置 1 时拉低 Ready。有请求才阻塞处理器。按 I 设定持续的时钟数。",
        "bus_ready"=>"等待计数到达配置值且外设不忙时就绪。还必须有 Valid，才会真的访问 Cache。",
        "bus_accept"=>"Valid 与 Ready 相与。只有该位为 1 的上升沿才计为真实访存。",
        "tlb_hit"=>"仅在 lookup 或 tlbp 时作为查找结果使用。命中标签还需检查有效位 V 和写许可 D。",
        "fault_code"=>"仅在 exception 有效时表示当前同步异常。其他时刻是编码器的组合输出。",
        "next_pc"=>"重定向仲裁后的 PC 数据输入。总线等待时写使能关闭，即使输入变化也不会更新 PC。",
        "wb_we"=>"系统核实际写使能。有效提交且目的非零时才写 GRF，即使数据相同也计一次写入。",
        "wb_rd"=>"提交端目的寄存器编号。没有写使能时它只是引脚上的值。",
        "wb_data"=>"系统写回端的 32 位数据。mfc0 经 CP0 选择，只有有效写入时才能把它当成写回结果。",
        "bus_hold"=>"请求有效但未就绪。PC 和各流水级保持，对应请求尚未进入 Cache。",
        "MemWrite"=>"原图写请求。联机系统核还要经过异常判定、总线握手和写方向检查。",
        "Cache.WE" or "Cache.RE"=>"联机 Cache 实际端口。系统核总线接受后才打开，读写方向分别判断。",
        "MemAddr"=>"Cache 侧物理地址。请同时核对读写使能，空闲时的数据不代表已发起事务。",
        "RegData" or "RegWrite" or "A3"=>"原图控制或数据信号。系统核的实际去向要检查 wb_valid、wb_we、wb_rd 和 wb_data。",
        "NPC"=>"原图给出的下一地址候选。系统核还要检查 next_pc 和流水线保持条件。",
        "tlb_miss"=>"查找时没有匹配项。不能据此判断页面是否已经驻留主存。",
        "tlb_invalid"=>"匹配到了标签，但表项 V=0，不能用于本次转换。",
        "tlb_mod"=>"写操作匹配到有效表项，D=0，写权限检查没有通过。",
        "wb_valid"=>"当前时钟可提交的硬件有效位。控制台还会按实际载入的程序长度过滤补零区域。",
        _ when key.StartsWith("slot")=>"表项从低到高按 EntryHi 32 位、G、V、D、PFN 四位和占用标志排列。占用位用于区分标签缺失和已存在的无效页。",
        _=>"在展开后的实际电路中查看此信号。金色表示当前值与前一观察状态不同，常量和外部端口可能没有独立驱动门。"
    };
    void InspectSignal(string name){
        if(F.SystemBus==null)return;
        InspectBus(name,F.SystemBus[name]);
    }
    void InspectBus(string name,int[] bus,Action? back=null){
        var p=Sheet(name+"    /    "+bus.Length+" bit",SignalMeaning(name),748,728);
        var current=new string(bus.Reverse().Select(n=>(char)('0'+F.Values[n])).ToArray());
        var previous=new string(bus.Reverse().Select(n=>(char)('0'+F.PreviousLevels[n])).ToArray());
        DocLine(p,"上一观察状态",previous,Dim);DocLine(p,"当前",current,Mint);
        if(back!=null)p.Children.Add(Btn("‹  返回本拍依据",back,flat:true));
        SectionLabel(p,"选择驱动门    /    从最高位到最低位");
        for(int j=bus.Length-1;j>=0;j--){
            int n=bus[j],k=F.Drivers[n];
            bool changed=F.PreviousLevels[n]!=F.Values[n];
            var row=GridOf([58,95,78,-1,72,65,65],[0]);
            row.Add(Txt("["+j+"]",13,Sub,true,true),0);
            row.Add(Txt($"N{n}",12,Ice,false,true),1);
            row.Add(Txt($"{F.PreviousLevels[n]} → {F.Values[n]}",13,changed?Gold:Bright,true,true),2);
            row.Add(Txt(k>=0?F.Owner(k).Name+"  /  "+F.Units[k].Kind:k==-2?"固定电平":"外部输入",12.5,Sub),3);
            if(k>=0){
                row.Add(Btn("联动",()=>{
                    CloseSheet();
                    OpenOriginal();
                    if(quadOpen&&quad is {} q){q.Main.Wave=null;QuadSync();}
                    ChartJumpGate(Atlas,k);Sync();
                },tip:"在联动原图中定位这一位的实际驱动",flat:true),6);
                row.Add(Btn("门图",()=>{CloseSheet();GateMap(F.Owner(k),k);},tip:"查看实际扇入和扇出",flat:true),4);
                row.Add(Btn("版图",()=>{CloseSheet();ShowCell(k);},tip:"定位驱动这个信号的标准单元",flat:true),5);
            }
            p.Children.Add(Hair(row.Margin(5,1),new(0,0,0,1),changed?"#252729":Pane));
        }
    }
}

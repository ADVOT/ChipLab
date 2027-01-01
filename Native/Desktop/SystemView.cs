namespace ChipLab.Desktop;

public sealed partial class Shell
{
    bool extendedProfile,systemView;
    Image32 alternateProgram=Asm.CompileSystem(Asm.SystemDemos[1].Source);
    string alternateName=Asm.SystemDemos[1].Title;
    HashSet<uint> alternateStops=[];
    bool SystemFloor=>area==Area.Cpu&&tier==2&&C.Extended&&systemView;
    uint BreakAddress(uint pc)=>C.Extended&&Image32.IsHandler(pc)?Asm.Kernel+(pc&127):pc;
    bool IsSystemPart(Part? p)=>p!=null&&F.SystemBus?.Modules.Contains(p)==true;
    Image32 CompileImage(string text)=>C.Extended?Asm.CompileSystem(text):Asm.Compile(text);
    void Profiles(){
        var p=Sheet("选择处理器版本","每版都有单周期和五级流水线。程序、断点和时钟进度分开保存。",675);
        SheetLink(p,"基础核    /    原版指令与数据通路","直接来自 CPU-rfinal(back_up)。使用课上 LRU 和 4 KiB 主存，也可在设置中换回原版 128 B 的 DM。",()=>SetProfile(false),!extendedProfile);
        SheetLink(p,"系统核    /    CP0、异常、TLB 和总线","在同一底版上增加真实的控制与地址转换电路。默认载入 TLB 未命中与重试程序。按 P 在数据通路和系统视图间切换。",()=>SetProfile(true),extendedProfile);
        SectionLabel(p,"选一个问题开始");
        SheetLink(p,"写请求何时生效？    /    六个关键拍","从 CP0、溢出、总线等待、TLB 重试或两级同时活动的指令开始。可在独立窗口验证。",()=>EdgeExperiments(),false,"time");
        SheetLink(p,"中断返回实验    /    Shift F4","为什么受理了中断，eret 却回到地址 0？对照旧版 RTL 与实际改线，定位到反相器的两个栅极。",()=>EpcTrial("corex"));
        foreach(var d in Asm.SystemDemos.Take(4))SheetLink(p,d.Title,d.Purpose,()=>StartSystem(d));
        SectionLabel(p,"实现范围");
        DocLine(p,"异常入口","主程序从 0x3000 开始。TLB 重填、一般异常和中断分别转到 0x80000000、0x80000180 和 0xBFC00400。三者共享 32 个处理程序字。");
        DocLine(p,"教学约定","无分支延迟槽。中断保存下一 PC，同步异常保存出错 PC。IP7 优先，执行 eret 时实验设备确认对应中断。");
        DocLine(p,"数据 MMU","仅数据侧转换。4 组 × 2 路、每页 256 B、物理地址 12 位。Status[16] 为本机 VM 开关。例程填入映射后重试。TLB 未命中不等于缺页，本机没有模拟磁盘调页。");
        DocLine(p,"电路来源","保留原始课程图。扩展图连接七个系统模块，可对照 U 实例和 N 网络编号。在系统视图双击模块，可以检查门与版图。");
        SheetLink(p,"对照 25 条指令","查阅底版约定、异常入口、页表项字段和标准 MIPS32 之间的差异。",IsaProfile);
        bool pipe=C.Mode==Mode.Pipeline;
        string sheet=(pipe?"Pipeline":"Single")+"-System.circ";
        SheetLink(p,"定位 "+sheet,"在资源管理器中选中当前核的 Logisim 扩展图。复位高有效，时钟上升沿写入。",()=>RevealModel(sheet));
    }
    void RevealModel(string name){
        var file=Path.Combine(App.ModelFolder,name);
        if(!File.Exists(file)){
            Sheet("没有找到电路图",file);
            return;
        }
        try{
            var explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(explorer,"/select,\""+file+"\""){UseShellExecute=true});
        }catch(Exception ex){Sheet("打开图纸目录失败",ex.Message+"\n"+file);}
    }
    void SetProfile(bool extended){
        Stop();CloseSheet();
        if(extended!=extendedProfile){
            (alternateProgram,program)=(program,alternateProgram);
            (alternateName,programName)=(programName,alternateName);
            (alternateStops,stops)=(stops,alternateStops);
            extendedProfile=extended;
        }
        systemView=extendedProfile;
        var mode=C.Isolated?Mode.Single:C.Mode;
        if(C.Isolated||C.Extended!=extendedProfile||C.F.Source.Memory!= (extendedProfile?MemoryPath.Linked:path))
            Switch(mode,true);
        ChangeView(Area.Cpu,2);FitDiagram();SetToolbar();Sync(true);
    }
    void StartSystem(Demo demo){
        if(!C.Extended)SetProfile(true);else CloseSheet();
        LoadProgram(Asm.CompileSystem(demo.Source),demo.Title);ShowSystem();
    }
    void ShowSystem(){
        if(!C.Extended){Profiles();return;}
        CloseSheet();SaveDiagram();systemView=true;following=true;wire=null;selected=null;
        ChangeView(Area.Cpu,2);SetToolbar();Sync();
    }
    void ToggleSystemFloor(){
        if(!SystemFloor){ShowSystem();return;}
        SaveDiagram();systemView=false;following=true;wire=null;selected=null;
        FitDiagram();RestoreDiagram();SetToolbar();Sync();
    }
    Part SystemFocus(){
        var s=F.SystemBus!;
        string name=F.Sys("interrupt")!=0?"Interrupts":F.Sys("exception")!=0?"Exceptions":
            C.Held?"DataBus":F.Sys("tlb_lookup")!=0?"DTLB":F.Sys("priv")!=0?"CP0":
            F.Sys("bus_accept")!=0?"DataBus":focusStage is 0 or 4?"Retirement":"PrivDecode";
        return s.Section(name);
    }
    string SystemBadge()=>C.End?"已停止":F.Sys("interrupt")!=0?"接收中断":F.Sys("exception")!=0?"同步异常":
        C.Held?"总线等待":F.Sys("redirect")!=0?"重定向":C.Stall?"数据冒险":C.Flush?"分支转移":StageName;
    string? SystemStory(){
        if(F.Sys("interrupt")!=0)return "IP"+(2+System.Numerics.BitOperations.Log2(F.Sys("winner")))+" 将在本沿进入中断，入口 "+Hex(Asm.Interrupt);
        if(F.Sys("exception")!=0)return Asm.FaultName(F.Sys("fault_code"))+"    ·    出错 PC "+Hex(F.Sys("issue_pc"),4)+"    →    "+Hex(F.Sys("next_pc"));
        if(C.Held)return $"等待就绪    ·    已等待 {F.Sys("bus_count")} / {F.Sys("bus_wait")} 拍，PC 与架构状态保持，Cache 尚未计数";
        if(F.Sys("redirect")!=0)return (F.Sys("eret")==1?"清除 EXL，返回 EPC":"系统指令串行化，重新取指")+"    →    "+Hex(F.Sys("next_pc"),4);
        if(F.Sys("bus_accept")!=0){
            string mapping=$"VA {Hex(F.Sys("vaddr"))}    →    PA {Hex(C.Memory.Address,3)}";
            if(area==Area.Board&&Flow.CacheLive)return "总线已接受   ·   "+mapping;
            return $"接受{C.Memory.Op}请求    ·    {mapping}    ·    {CacheStatus}";
        }
        return null;
    }
    static string? ExtraOpInfo(uint word){
        if(word>>26==8)return "addi   ·   加符号扩展立即数。若溢出则进入异常，禁止写回";
        if(word>>26==0)return (word&63) switch{
            32=>"add    ·   有符号加法，溢出触发 Ov",34=>"sub    ·   有符号减法，溢出触发 Ov",
            12=>"syscall    ·   系统调用，ExcCode = 8",13=>"break    ·   断点异常，ExcCode = 9",_=>null};
        return word switch{
            0x42000018=>"eret   ·   清除 EXL，PC 从 EPC 恢复",
            0x42000001=>"tlbr   ·   读取 Index 指向的表项，送到 EntryHi 与 EntryLo",
            0x42000002=>"tlbwi   ·   写 Index 指定的槽，低两位为组号，bit 2 为路号",
            0x42000006=>"tlbwr   ·   教学版先选空槽，再选最近最少使用的一路",
            0x42000008=>"tlbp   ·   探测 EntryHi，Index[31] 为 1 表示未命中",
            _ when (word&0xffe007ff)==0x40000000=>"mfc0   ·   读 CP0 寄存器，将结果写入通用寄存器 rt",
            _ when (word&0xffe007ff)==0x40800000=>"mtc0   ·   写 CP0 寄存器，数据来自 rt",
            _ when Asm.Type(word)==0=>"保留指令   ·   系统核会触发 RI 异常",_=>null
        };
    }
    static string SystemHelp(string name)=>name switch{
        "PrivDecode"=>"识别有符号运算、协处理器指令和保留编码。add 与 addu 共用加法器，只有 add 接通带符号溢出异常。",
        "DTLB"=>"VA[9:8] 选组。两路并行比较 VPN，还要检查 ASID 或 G。命中后用 PFN 拼接页内偏移，V 限制访问，D 限制写入。",
        "Interrupts"=>"IP 与 IM 按位相与，IE 必须开启且 EXL 为零。在两条指令间受理最高优先级请求。等待中的总线事务先完成。",
        "CP0"=>"Status 保存中断屏蔽与异常状态。Cause[6:2] 记录异常码，EPC 保存恢复点。处理程序可以决定是否重新执行出错指令。",
        "DataBus"=>"仅在 Valid 与 Ready 同时有效的上升沿接受请求。等待时 PC、流水线和通用寄存器保持，LRU 和主存不重复接收写入。",
        "Exceptions"=>"未对齐优先于数据页异常。当前指令出错时取消它的写回和访存，保留更早的提交。EXL 已置位时不能覆盖原先的 EPC。",
        _=>"分支、顺序 PC、EPC 和异常向量在这里仲裁。流水线的写回级提交更早的指令，新的重定向清除错误路径上的有效位。"
    };
}

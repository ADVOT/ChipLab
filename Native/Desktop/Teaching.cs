namespace ChipLab.Desktop;
public sealed partial class Shell
{
    string PartName(Part p)=>p.Name switch{
        "PrivDecode"=>"系统译码","CP0"=>"系统控制协处理器","DataBus"=>"数据总线","Interrupts"=>"中断控制器","DTLB"=>"数据地址转换","Exceptions"=>"异常检测","Retirement"=>"提交与重定向",
        "Controller"=>"主控制器","IM"=>"指令存储器","DM"=>C.Linked?"数据存储接口":"数据存储器",
        "ALU"=>"算术逻辑单元","EXT"=>"立即数扩展","PC"=>"程序计数器","NPC"=>"下一条地址",
        "GRF-32"=>"通用寄存器堆","GRF-Word"=>"通用寄存器字","Cache Group"=>"高速缓存组","Cache Block"=>"高速缓存行",
        "Rank"=>"单路排名","Control"=>"命中与更新控制","LRU"=>"最近最少使用","Select Word"=>"块内选字器","MuxForBlock"=>"数据块选择器",
        "RAM"=>p.Child!=null?"主存阵列":p.Parent.Name=="DM"?"数据 RAM":"主存存储体","ROM"=>"指令 ROM","Register"=>"寄存器",
        "Clock"=>"时钟源","Pin"=>p.Symbol.Ports[0].Dir=="o"?"输入引脚":"输出引脚","Tunnel"=>"同名隧道","Text"=>"注记",
        "Probe"=>"探针","Splitter"=>"分线器","Constant"=>"常量","Ground"=>"接地","Power"=>"电源",
        "Adder"=>"加法器","Subtractor"=>"减法器","Comparator"=>"比较器","Shifter"=>"移位器","Counter"=>"访问计数器",
        "Multiplexer"=>"多路选择器","Demultiplexer"=>"多路分配器","Priority Encoder"=>"优先编码器","Decoder"=>"译码器",
        "Bit Extender"=>"位扩展器","AND Gate"=>"与门","OR Gate"=>"或门","NOT Gate"=>"非门","XOR Gate"=>"异或门",
        "NOR Gate"=>"或非门","NAND Gate"=>"与非门","Buffer"=>"缓冲器","MemoryLink"=>"访存桥接电路",_=>p.Title
    };
    string Meaning(string label){
        return label switch{
            "Clk" or "clk"=>"所有边沿触发状态共享一根时钟线。观察点之间不会产生新时钟。",
            "Reset" or "reset"=>"高电平复位。触发器的清零优先于写入使能和时钟。",
            "PC" or "FetchPC"=>C.Extended?"取指地址。PC[31] 选择主程序或共享处理段，PC[6:2] 选择字。":"当前取指地址。指令 ROM 用它的第 6 到 2 位作为字索引。",
            "Instr"=>"ROM 读出的 32 位机器码。分线器把操作码、寄存器号和立即数送到不同目的地。",
            "PCplus4" or "F_PC4" or "E_PC4"=>"一条指令占 4 字节，顺序执行时取 PC + 4。本实验的链接地址也取 PC + 4。",
            "NPC" or "F_NPC" or "D_Target"=>"即将送回 PC 的地址。顺序、条件分支、直接跳转和寄存器跳转会竞争这个输入。",
            "NPC_Sel" or "D_NPC" or "E_NPC"=>"下一地址选择。和比较结果一起决定采用哪种转移方式。",
            "EXTop" or "D_Sign"=>"控制高 16 位补零还是复制立即数的最高位。",
            "imm16" or "D_I16" or "E_I16"=>"机器码低 16 位。地址计算和算术立即数要符号扩展，ori 采用零扩展。",
            "imm26" or "D_I26" or "E_I26"=>"跳转目标字段左移两位，再拼入高地址位，得到按字对齐的目标地址。",
            "type" or "D_Type" or "E_Type"=>"控制器译出的内部操作类型。这几位选择 ALU 的运算通路。",
            "zero" or "E_Zero"=>"单周期底版在 beq 时输出相等结果，在 bne 时输出不等结果。流水线在 ID 另设比较器。",
            "ALUsrc" or "E_Src" or "D_Src"=>"选择 ALU 的第二个操作数，来自读口数据或扩展后的立即数。",
            "RegAddr" or "D_Dest" or "E_Dest" or "M_Dest" or "W_Dest"=>"指令最终选择的目的寄存器号。比较这个编号可以判断数据依赖。",
            "RegWrite" or "D_RegWr" or "E_RegWr" or "M_RegWr" or "W_RegWr"=>"原图写请求，系统核另查 wb_we 与提交资格。写入 R0 不改变其值，气泡不能提交。",
            "RegData" or "WD"=>"送入寄存器堆的数据。可能来自算术结果、加载的字或调用返回地址。",
            "MemtoReg" or "D_Load" or "E_Load" or "M_Load"=>"置 1 时，数据存储器的输出需要进入写回路径。",
            "MemWrite" or "D_Store" or "E_Store" or "M_Store"=>"原图的存储写请求。系统核必须通过异常检查并接受写事务，等待期间不能重复写。",
            "MemRead"=>"读请求。用于区分真的加载指令和 ALU 产生了某个数值但没有访问内存的情形。",
            "MemAddr"=>"CPU 顶层监视口可能只保留字索引。Cache 接在完整地址线上，取 12 个低位。",
            "MemData" or "M_FB"=>"要写进存储器的字。流水线中这条数据也可能由转发而来。",
            "OutData" or "Result"=>"CPU 看到的返回数据。命中时选缓存字，缺失时从主存路径选字。",
            "Tag"=>"块地址中除去组号后的高 6 位。需要有效位为 1 且标签相等，才是命中。",
            "Set"=>"地址第 5 到 4 位，在四组中选一组。每组的四路会并行比较。",
            "Off"=>"地址第 3 到 2 位，在 16 字节的块中选择一个 32 位字。",
            "Found"=>"由命中比较产生。即使当前 Tag 恰好匹配，也要有访问许可才能更新计数或排名。",
            "Way"=>"命中时选匹配路，缺失时选排名为 0 的路。组满后排名 0 对应最久未访问的块。",
            "HitWay"=>"将有效的命中信号编码为两位路号。Found 为 0 时不能把它当作命中。",
            "Touch"=>"选中本组的有效访问。只有它有效时，LRU 的排名触发器才更新。",
            "Put"=>"选中本组且需要写缓存行，包括缺失装入和写入已存在的缓存行。",
            "Safe0"=>"无命中时给块选择器一个确定的输入。顶层仍由 Found 决定返回主存数据。",
            "All" or "Count"=>"累计有效访问。底版计数器宽 10 位，1023 之后回到 0。",
            "Hit" or "CountHit"=>"仅在有效访问且命中时累计。计数器是 10 位，显示的是电路原值。",
            "Stall" or "LoadUse" or "WaitID"=>"等待数据就绪。保持 PC 与 IF/ID，向 EX 注入气泡。紧接 lw 的分支需要等待 EX 和 MEM 两拍。",
            "Flush" or "D_Redir"=>"ID 比较成立或发出跳转，在下一拍只清除 IF 的一条年轻指令。当前 ID 指令继续前进。",
            "D_Cond" or "D_Equal"=>"分支前移到 ID。先比较旁路后的两个操作数，再根据 beq 或 bne 选择相等或不等。操作数未就绪时禁止转移。",
            "D_CA" or "D_CB" or "DM_FwdA" or "DM_FwdB"=>"ID 比较器的近端旁路，取 EX/MEM 里更新的非加载结果。若是 lw，需要再等到 WB。",
            "M_WD" or "WM_Bypass"=>"sw 在 MEM 才需要写入的数据字。前一条 lw 可以直接从 WB 把数据送到 MEM，无需为这个 rt 停顿。",
            "FM_A" or "FM_B"=>"从 EX/MEM 前递最近的非加载结果。它的优先级高于更早的 MEM/WB 结果。",
            "FW_A" or "FW_B"=>"通过 MEM/WB 前递写回值，消除等待寄存器堆更新的延迟。",
            "D_WA" or "D_WB"=>"当 ID 读到本拍 WB 正要写的寄存器时，直接旁路写回值。",
            "E_FA" or "E_FB"=>"转发选择器输出的操作数，避免依赖指令读到旧值。",
            "D_V" or "E_V" or "M_V" or "W_V"=>"级间有效位。0 表示气泡，其余数据位可以残留旧值，但不得产生副作用。",
            _ when label.EndsWith("_PC")=>"随指令一起传递的 PC，帮助分支运算和逐拍追踪。",
            _ when label.EndsWith("_IR")=>"该级保存的指令字。和 PC、有效位一起穿过级间寄存器。",
            _ when label.Length==3&&label[0]=='R'&&int.TryParse(label[1..],out var n)&&n<32=>"寄存器 "+Asm.R(n)+" 的完整 32 位输出。",
            _=>""
        };
    }
    string PartInfo(Part p){
        string note=p.Name switch{
            "PC"=>"保存当前取指地址。复位后从 0x3000 开始，保持或跳转由反馈路径决定。",
            "IM"=>"从 32 个指令字里选择一个。PC 以字节计数，去掉低两位后才是 ROM 索引。",
            "NPC"=>"在顺序地址、分支目标、直接跳转地址和寄存器值之间选择。条件来自控制器和 ALU 的比较输出。",
            "Controller"=>"拆出指令的 OpCode 和 Funct，产生 ALU 操作、立即数扩展、写使能和多路选择控制。",
            "GRF-32"=>"32 个 32 位寄存器。主通路使用两个读地址和一个写地址，保留了底版的备用端口。零号寄存器恒为 0。",
            "GRF-Word"=>"寄存器堆中的一个字。先决定命中哪一个写口，再由上升沿锁存 32 位。",
            "EXT"=>"将 16 位立即数扩展到 32 位。把高位填 0 会改变负数含义，地址偏移必须保留符号。",
            "ALU"=>"输入控制字段选择运算结果，加减法逐位传递进位。"+(C.Piped?"流水线分支在 ID 比较。":"单周期分支通过 zero 决定是否转移。")+(!C.Isolated&&C.Slots[2].Valid&&C.Slots[2].InProgram?OpInfo(C.Slots[2].Ir):""),
            "DM"=>C.Linked?"保留原 DM 子电路。当前在它的请求和返回线上接入了 Cache，原 RAM 的写使能关闭。":"按地址位 6 到 2 选择 32 个字之一。超出 128 B 的地址会映射回同一个物理字。",
            "MemoryLink"=>"显式的访存选择电路。完整地址接 Cache，读数据经选择器返回 CPU，只有选中的存储路径获得写使能。",
            "Cache Group"=>"选中一组后，其四路标签并行比较。若均未命中，控制器依据本组 LRU 排名决定装入哪一路。",
            "Cache Block"=>"一行保存有效位、6 位标签和 4 个数据字。命中要求有效位和标签比较同时成立。",
            "Control"=>"把有效位与 Tag 比较结果编码。分开生成 Put 和 Touch，读命中只更新 LRU，不覆盖数据块。",
            "LRU"=>"选中的路升为 3。原先比它更新的路各减 1，其余保持。空路为 0，满组后 0 是最久未使用。",
            "Rank"=>"每路用 2 位保存排名。Sel、Touch 和旧排名比较共同决定是否改写本路。",
            "MuxForBlock"=>"按命中结果在四个 128 位块中选一个，随后再按块内偏移取字。",
            "Select Word"=>"地址 Off 选择 D0 到 D3 中的一个 32 位字。字节偏移在按字访问时固定为 0。",
            "RAM"=>p.Child!=null?"课上主存由四个 RAM 存储体组成。按块内字路并行读出，写操作直达对应存储体。":"地址译码器打开一条字线，32 个带使能 D 触发器保存一个字。读数据由多级二选一网络输出。",
            "ROM"=>"本次程序镜像提供固定的 32 位字。读选择器由静态 CMOS 组成，镜像数据作为配置端输入。",
            "Register"=>"每位使用主从 D 触发器。清零优先，EN 为 1 时在上升沿采样 D，否则保留原 Q。",
            "Counter"=>"10 位访问计数器。使能时用逐位异或和进位链加一，1023 再加一回到 0。",
            "Adder"=>"逐位产生和与进位。第 i 位的进位输出接到第 i+1 位的进位输入。",
            "Subtractor"=>"将减数逐位取反并处理借位输入，再用全加器链完成补码减法。",
            "Comparator"=>"从高位开始判断相等与大小。相等结果常用于标签命中、冒险检测或分支判断。",
            "Multiplexer"=>"选择线决定把哪一路送给输出。高亮从输出沿当前选择回溯，未选输入仍保留实际电平。",
            "Demultiplexer"=>"将输入数据送往被选中的输出，其余输出按底版约定处理。",
            "Priority Encoder"=>"将最高优先级的有效输入编码。可将四路命中信号转为两位路号。",
            "Decoder"=>"把二进制地址变为独热选择信号。写寄存器时，它保证只有被选中的字有机会接收数据。",
            "Splitter"=>"总线按位分开或重组。原图上的同一根电气连接沿用相同的节点编号。",
            "Tunnel"=>"同一子电路内同名的隧道直接相连。跨子电路要通过对应的引脚进入。",
            "Pin"=>"子电路的边界连接点。通过内部引脚的位置和位宽逐位匹配到父电路。",
            "Bit Extender"=>"将窄总线接到更宽的总线上。扩展位按原图的配置选择常量、符号位或外部输入。",
            "Constant"=>"把常量接到数字网络。其电平来自固定的配置连接。",
            "Clock"=>"驱动全机所有上升沿触发器。前五个观察点共享同一拍，选择上升沿可查看将要锁存的值。",
            "AND Gate"=>"输入都为 1 时输出 1。每一位用与非门和反相器实现。",
            "NAND Gate"=>"与运算后取反。上拉使用并联 PMOS，下拉使用串联 NMOS。",
            "OR Gate"=>"至少一个输入为 1 时输出 1。网络采用德摩根变换实现。",
            "NOR Gate"=>"或运算后取反。所有输入都为 0 才输出 1。",
            "NOT Gate"=>"输入为 0 时 PMOS 导通，输入为 1 时 NMOS 导通，输出与输入相反。",
            "XOR Gate"=>"输入不同则输出 1。全加器用它逐位求和。",
            "Shifter"=>"用多级选择器实现移位。每一级选择是否移动 1、2、4 等对应位数。",
            _=>"选择一个端口可沿信号定位到驱动它的逻辑单元。"
        };
        string extra=p.Name=="Pin"&&p.Parent.Name=="Cache Group"&&p.Label=="Hit"?"本组四路的命中汇总。":p.Parent.Name=="Cache"&&p.Label=="WD"?"写入主存的 32 位数据。":Meaning(p.Label);
        return extra.Length==0?note:extra+" "+note;
    }
    (string title,string desc) PhysicalNote(string key){
        if(key.StartsWith("LID"))return("金属散热顶盖","把裸片产生的热量扩散到更大的接触面。升起顶盖可以看到封装中的裸片。");
        if(key.EndsWith("Gold"))return("连接触点","在封装和电路板之间传递供电、时钟及数字信号。触点位置用于展示结构，不能据此推断实际引脚定义。");
        if(key.EndsWith("Green")||key.EndsWith("FR4"))return("封装基板","支撑芯片并把细密的内部连线引到外部触点。此处的三维形状是教学模型。");
        if(key.EndsWith("Ceramic"))return("片式元件","封装旁的无源元件用于电源去耦。数字仿真按理想电源处理。");
        if(key=="CACHE_Die")return("Cache 物理核心","四组四路和 LRU 控制逻辑位于同一块版图内。下方分立封装用于教学示意，不对应四颗独立芯片。");
        if(key.StartsWith("CPU_"))return("处理器裸片","取指、译码、执行、访存、写回由片上逻辑完成。功能层按你的 Logisim 层级拆分这些单元。");
        if(key.StartsWith("CACHE_"))return("缓存器件","每组四路并行比较标签，最近访问的块获得最高排名。封装外形仅示意，器件编号在下层按网表生成。");
        return area==Area.Cpu?("CPU 封装","可以拖动模型查看基板与触点，升起顶盖后选择裸片。高亮显示当前观察阶段。"):("Cache 封装","选择芯片、引脚或载板查看结构。下层展示四组四路缓存、比较逻辑、替换逻辑和主存接口。");
    }
}

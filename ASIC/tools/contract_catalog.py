"""Labels for the offline, architecture-level SAT results. Scope is per lemma."""
TASKS={
'basics':[('truth','comb_and_state','mutant_ignore_cin')],
'adder':[('sum','sum_and_carry','cross_all_bits')],
'alu':[('operations','all_selectors','lui_high')],
'grf':[('registers','bad_reset bad_write bad_read','write_collision zero_immutable')],
'cpu':[('course','bad_reset bad_program bad_fetch bad_pc bad_bus bad_writeback bad_regfile bad_private bad_latch','link_plus_eight wrong_high zero_attempt negative_load')],
'pipe':[('stages','bad_clear bad_fetch bad_stall bad_redirect bad_decode bad_execute bad_memory bad_writeback bad_progress','stall_ex stall_id stall_m fast_store newest_wins wb_to_id wrong_path')],
'cache':[('lru','bad_reset bad_transition bad_outputs bad_rank bad_memory','mutant_mru mutant_no_bypass counter_wrap')],
'bank':[('bank','bad_reset bad_storage bad_read bad_bypass','mutant_no_bypass'),('router','bank_decode','mutant_lane_shift')]}
SHARED='bad_reset bad_fetch bad_status bad_arbitration bad_bus bad_tlb bad_counter bad_pending bad_epc bad_cp bad_pc bad_retire bad_gpr bad_hold'
TASKS['corex']=[('privilege',SHARED,'wrong_unlock wrong_overflow miss_vs_invalid mod_store late_pending nested same_edge trap_priority read_probe unmapped_idle')]
TASKS['pipex']=[('privilege',SHARED+' bad_e bad_m bad_w bad_d bad_progress','older_irq mfc_consumer late_status forwarded_status trap_priority mod_store repair_hold extended_ex late_return serial_flush')]
TASKS['mx1']=TASKS['mx5']=[('composition','bad_program bad_core bad_lru bad_banks bad_outputs bad_monitors','lane_mutant memory_load async_reset')]
TITLES={
'truth':'基本门、全加器与触发器','sum':'无符号加法','operations':'运算与分支选择','registers':'寄存器堆',
'course':'课堂指令语义','stages':'流水级推进','lru':'四路 LRU 与数据一致性','bank':'256 × 32 存储体',
'router':'四路存储体选通','privilege':'特权指令、异常与总线','composition':'整片与分块的一步等价性'}
SCOPES={
'basics':'所有二值输入、进位、使能、复位及原有 Q。包含一个上升沿的状态更新。',
'adder':'任意两个 32 位操作数与一位输入进位，比较 33 位结果。',
'alu':'全部 16 种控制码、两个任意 32 位输入。按课堂编码逐一规定结果和比较位。',
'grf':'三个读口、两个写口与 31 个可写字。地址和数据均可自由取值。同址冲突时第二写口优先。',
'cpu':'独立的课程指令模型。检查 13 类指令和 nop 的合法编码，任意 PC、寄存器、指令镜像、私有 RAM 和外部读数据。加载与复位另验。',
'pipe':'有效槽使用对应指令、控制位和可转发的数据。排除本应被互锁阻止的相邻负载使用。逐级检查下一拍，含停顿与冲刷。没有宣称任意长度程序的端到端证明。',
'cache':'单拍至多一个读或写请求。有效行的标签和排名满足前提，后备存储与观察字一致。检查更新、补入、读写和排名。计数器按 10 位回绕。',
'bank':'任意 8192 位初值、地址与写数据。路由引理单独断开存储体的四个数据输出，逐个检查地址、写使能、时钟和复位接线。',
'corex':'联机模式，任意指令镜像、CP0、TLB、寄存器、外部输入与等待状态。验证取指窗口内的指令转换和异常仲裁。独立指令存储不经数据 TLB。',
'pipex':'联机模式，从符合译码和旁路约束的有效槽出发。MEM、WB 的待提交数据是前级结果。另验旧 WB 抢占、停顿保持、特权串行化和下一拍的控制与载荷。',
'mx1':'逐位比较整片与单周期系统核、Cache、四个物理存储体构成的联机电路。任意原状态和输入，含程序移位。此处检验连接，不重复假定独立模块的功能正确。',
'mx5':'逐位比较整片与流水线系统核、Cache、四个物理存储体构成的联机电路。任意原状态和输入，含程序移位。此处检验连接，不重复假定独立模块的功能正确。'}
CHECK={
'comb_and_state':'真值、和、进位与触发器','sum_and_carry':'33 位和与进位','all_selectors':'所有操作码与分支条件',
'bad_reset':'复位与清零','bad_write':'写优先级与零寄存器','bad_read':'读口取值','bad_program':'指令移位链','bad_fetch':'取指字与 PC',
'bad_pc':'下一拍程序计数器','bad_bus':'总线地址、写数据与握手','bad_writeback':'提交与写回','bad_regfile':'寄存器下一状态',
'bad_private':'私有数据存储器','bad_latch':'原底版地址保持位','bad_clear':'复位和指令移位','bad_stall':'冒险互锁',
'bad_redirect':'分支重定向和冲刷','bad_decode':'译码与操作数捕获','bad_execute':'执行与转发','bad_memory':'存储更新和读端',
'bad_progress':'解除停顿的进度','bad_transition':'标签、行数据及状态更新','bad_outputs':'所有对外输出','bad_rank':'LRU 排名不变量',
'bad_storage':'所有存储字的更新','bad_bypass':'写入旁路','bank_decode':'选通、地址和引脚顺序','bad_status':'状态寄存器读值',
'bad_arbitration':'异常、中断、提交和重定向','bad_tlb':'全部表项及替换位','bad_counter':'等待与提交计数','bad_pending':'待处理中断和应答',
'bad_epc':'返回地址的保存与保护','bad_cp':'CP0 其余寄存器','bad_retire':'写使能和提交结果','bad_gpr':'所有通用寄存器','bad_hold':'等待时的状态保持',
'bad_e':'进入 EX 的控制与载荷','bad_m':'进入 MEM 的结果和溢出','bad_w':'进入 WB 的写回结果','bad_d':'IF 至 ID 的载荷与冲刷',
'bad_core':'核内全部存储位','bad_lru':'Cache 全部存储位','bad_banks':'四个存储体的 32,768 位','bad_monitors':'跨层探针的接线'}
EXAMPLES={
'mutant_ignore_cin':'丢掉输入进位会算错','cross_all_bits':'进位穿过 32 位','lui_high':'高半字全为 1','write_collision':'两个写口命中同一寄存器',
'zero_immutable':'两个写口同时写零寄存器','link_plus_eight':'课程 jal 返回 PC＋4','wrong_high':'J 跨越 256 MiB 边界','zero_attempt':'写零寄存器被抑制',
'negative_load':'负偏移地址的符号扩展','stall_ex':'Load-use 暂停','stall_id':'ID 等待执行结果','stall_m':'ID 等待加载结果',
'fast_store':'存数用 MEM 旁路补齐','newest_wins':'新旧两次写回的优先级','wb_to_id':'同拍写回转发到译码','wrong_path':'错误路径上的存数被冲刷',
'mutant_mru':'淘汰最近访问行会出错','mutant_no_bypass':'忽略写旁路会读到旧值','counter_wrap':'计数器回绕',
'mutant_lane_shift':'存储体编号偏一会写错','wrong_unlock':'写 Status 同拍接收中断','wrong_overflow':'addi 触发溢出',
'miss_vs_invalid':'命中无效页时走一般异常','mod_store':'只读页阻止存数','late_pending':'等待期间记录外部中断',
'nested':'嵌套异常保留 EPC','same_edge':'存数提交与最高优先级中断','trap_priority':'取指未对齐优先于数据错误',
'read_probe':'TLBP 未找到匹配项','unmapped_idle':'窗口外无提交','older_irq':'老指令中断压过年轻异常',
'mfc_consumer':'读取 CP0 后重新取指','late_status':'WB 看到已提交的 Status','forwarded_status':'WB 旁路补齐写 Status 的数据',
'repair_hold':'等待时保留存数旁路源','extended_ex':'带符号溢出进入 MEM','late_return':'eret 不在同拍再次响应',
'serial_flush':'TLBWR 串行化与冲刷','lane_mutant':'末地址写入存储体 3','memory_load':'末地址缺失补入','async_reset':'复位期间装入指令位'}

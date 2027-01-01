namespace ChipLab.Engine;

public static partial class Asm
{
    public static readonly Demo[] SystemDemos=[
        new("中断与精确恢复","第 3 条提交时 IP7 到达，先保存跳转目标。处理程序读取 Cause 和 EPC，再从被打断的位置恢复。","""
            .irq 3, IP7
            .wait 2
            li $t0, 21
            li $t1, 4
            beq $t1, $t1, take  # 跳转后的 PC 应写入 EPC
            sw $zero, 4($zero)  # 错误路径，不得写入
            take: sw $t0, 0($t1)
            lw $v0, 4($zero)
            addu $v1, $v0, $s0
            .kernel
            mfc0 $k0, Cause     # IP7 保持到 eret 时教学设备应答
            mfc0 $k1, EPC
            addiu $s0, $s0, 1
            eret
            """),
        new("TLB 缺失与重试","首次写 0x1204 时 TLB 未命中。处理程序填入映射并返回，原指令重试后写到物理地址 0x0304。没有磁盘调页。","""
            .wait 2
            li $t0, 0x1204
            li $t1, 42
            lui $t2, 1
            ori $t2, $t2, 0xFC01
            mtc0 $t2, Status    # VM=1，开启数据地址转换
            sw $t1, 0($t0)      # 首次缺失，填表后重试
            lw $v0, 0($t0)
            tlbp
            mfc0 $s1, Index     # 页 0x12 映到第 2 组
            tlbr
            mfc0 $s2, EntryLo
            .kernel
            mfc0 $k0, BadVAddr  # 0x1204
            mfc0 $k1, EPC       # 正好指向出错的 sw
            li $s0, 0x0307      # PFN=3，D=V=G=1
            mtc0 $s0, EntryLo
            tlbwr               # EntryHi 的 VPN 在异常时自动填写
            eret
            """),
        new("溢出与不溢出","addu 和 add 使用同一个 32 位加法器。前者写回 0x80000000，后者进入异常，处理程序跳过它。","""
            lui $t1, 0x7fff
            ori $t1, $t1, 0xffff
            li $t2, 1
            addu $t0, $t1, $t2
            add $s0, $t1, $t2   # Ov，不能写回 $s0
            sub $s1, $t2, $t2
            addi $v0, $s1, 42
            .kernel
            mfc0 $k0, Cause
            mfc0 $k1, EPC
            addiu $k1, $k1, 4   # 由软件决定跳过这条指令
            mtc0 $k1, EPC
            eret
            """),
        new("握手、等待与转发","每笔请求固定等待三拍。保持期间观察 PC、IF/ID 和 MEM/WB，Cache 只在接受沿计数一次。","""
            .wait 3
            li $t0, 20
            li $t1, 33
            sw $t1, 0($t0)
            lw $t2, 0($t0)
            sw $t2, 4($t0)
            lw $s0, 4($t0)
            addu $v0, $s0, $t1
            """),
        new("TLB 的两路替换","三个虚页都在第 0 组。访问第一页后填入第三页，再探测第二页，检查 Index 的失败位。","""
            li $t0, 0x1001
            mtc0 $t0, EntryHi
            li $t1, 0x0206
            mtc0 $t1, EntryLo
            tlbwr
            li $t2, 0x1401
            mtc0 $t2, EntryHi
            li $t1, 0x0306
            mtc0 $t1, EntryLo
            tlbwr
            lui $s0, 1
            ori $s0, $s0, 0xfc01
            mtc0 $s0, Status
            sw $t0, 0x1000($zero) # 触碰第 0 路，下一次淘汰第 1 路
            li $t3, 0x1801
            mtc0 $t3, EntryHi
            li $t1, 0x0406
            mtc0 $t1, EntryLo
            tlbwr
            mtc0 $t2, EntryHi
            tlbp
            mfc0 $v0, Index       # bit31=1，第二个虚页已被替换
            lw $v1, 0x1000($zero)
            """),
        new("异常分派与 BadVAddr","连续触发地址错、系统调用、断点与保留编码。观察不同的 ExcCode，未对齐的写不应改变主存。","""
            li $t0, 17
            sw $t0, 1($zero)
            lw $s0, 3($zero)
            syscall
            break
            .word 0xffffffff
            lw $v0, 0($zero)
            .kernel
            addiu $s1, $s1, 1
            mfc0 $s2, BadVAddr
            mfc0 $k0, Cause
            mfc0 $k1, EPC
            addiu $k1, $k1, 4
            mtc0 $k1, EPC
            eret
            """)
    ];
}

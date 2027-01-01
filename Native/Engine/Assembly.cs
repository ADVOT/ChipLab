using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipLab.Engine;

public sealed record Demo(string Title,string Purpose,string Source);
public sealed record Listing(uint Pc,uint Word,string Text,string Comment,int SourceLine);
public sealed record Image32(string Source,Listing[] Lines)
{
    public int MainCount{get;init;}=Lines.Length;
    public int HandlerCount=>Lines.Length-MainCount;
    public bool Extended{get;init;}
    public uint WaitStates{get;init;}
    public uint InterruptAfter{get;init;}
    public uint IrqMask{get;init;}
    public uint[] Words{
        get{
            if(!Extended)return Lines.Select(q=>q.Word).ToArray();
            uint[] image=new uint[64];
            for(int k=0;k<Lines.Length;k++)image[k<MainCount?k:32+k-MainCount]=Lines[k].Word;
            return image;
        }
    }
    public string LogisimImage=>"v2.0 raw\n"+string.Join('\n',Words.Chunk(4).Select(row=>string.Join(" ",row.Select(w=>w.ToString("x8")))))+"\n";
    public int Index(uint pc)=>((pc&0x80000000u)!=0&&Extended?MainCount:0)+(int)((pc>>2)&31);
    public bool Contains(uint pc){
        if(pc%4!=0)return false;
        if(pc>=Asm.Base&&pc<Asm.Base+MainCount*4)return true;
        return Extended&&IsHandler(pc)&&(pc&127)<HandlerCount*4;
    }
    public static bool IsHandler(uint pc)=>(pc&0xffffff80u) is Asm.Kernel or Asm.Interrupt or Asm.Refill;
}
public static partial class Asm
{
    public const uint Base=0x3000,Kernel=0x80000180,Refill=0x80000000,Interrupt=0xbfc00400;
    public static readonly string[] Names="zero at v0 v1 a0 a1 a2 a3 t0 t1 t2 t3 t4 t5 t6 t7 s0 s1 s2 s3 s4 s5 s6 s7 t8 t9 k0 k1 gp sp fp ra".Split(' ');
    public static readonly string[] Opcodes="nop addu subu addiu ori lui lw sw beq bne j jal jr jalr".Split(' ');
    public static string R(int index)=>"$"+Names[index];
    public static string Hex(uint value,int digits=8)=>"0x"+value.ToString("X"+digits);
    public static string Bits(uint value,int width)=>Convert.ToString(value,2).PadLeft(width,'0');
    public static long Literal(string input){
        var s=input.Replace("_","").Trim();int sign=s.StartsWith('-')?-1:1;
        if(s.StartsWith('-')||s.StartsWith('+'))s=s[1..];
        try{
            int radix=s.StartsWith("0x",StringComparison.OrdinalIgnoreCase)?16:s.StartsWith("0b",StringComparison.OrdinalIgnoreCase)?2:10;
            if(radix!=10)s=s[2..];
            if(s.Length==0||s[0] is '+' or '-')throw new FormatException();
            ulong v=Convert.ToUInt64(s,radix);
            if(v>uint.MaxValue)throw new OverflowException();
            return (long)v*sign;
        }catch(Exception e) when(e is FormatException or OverflowException or ArgumentException){throw new FormatException("无法识别数字 "+input);}
    }
    public static uint Number(string s,long lo,long hi){
        long n=Literal(s);if(n<lo||n>hi)throw new FormatException($"{s} 超出范围 {lo} 至 {hi}。");return unchecked((uint)n);
    }
    public static int Register(string s){
        var name=s.TrimStart('$').ToLowerInvariant();
        if(name=="s8")return 30;
        int k=int.TryParse(name,out int n)?n:Array.IndexOf(Names,name);
        if(k<0||k>31)throw new FormatException("未知寄存器 "+s);
        return k;
    }
    [GeneratedRegex(@"^([A-Za-z_][\w.]*)\s*:")]private static partial Regex Label();
    [GeneratedRegex(@"[\s,()]+")]private static partial Regex Separators();
    public static Image32 Compile(string source)=>Assemble(source,Base,0,false);
    static Image32 Assemble(string source,uint origin,int lineOffset,bool extended)
    {
        if(string.IsNullOrWhiteSpace(source)||source.Length>64000)throw new FormatException("请放入 1 至 32 条指令。");
        string text=source.Replace("\r","").Trim();
        if(text.StartsWith("v2.0 raw",StringComparison.OrdinalIgnoreCase)){
            var words=new List<string>();
            foreach(string line in text[8..].Split('\n')){
                foreach(string token in line.Split('#')[0].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)){
                    var pair=token.Split('*');int count=pair.Length>1?(int)Number(pair[0],1,32):1;
                    if(pair.Length>2||!uint.TryParse(pair[^1],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out uint w))
                        throw new FormatException("无效 ROM 字 "+token);
                    if(count+words.Count>32)throw new FormatException("原版 IM 最多容纳 32 个字。");
                    for(int k=0;k<count;k++)words.Add(".word "+Hex(w));
                }
            }
            text=string.Join("\n",words);
        }
        var labels=new Dictionary<string,uint>(StringComparer.Ordinal);
        var lines=new List<(string Code,string Comment,int Line)>();
        foreach(var (index,raw) in text.Split('\n').Index()){
            int cut=raw.IndexOfAny(['#',';']);
            var comment=cut<0?"":raw[(cut+1)..].Trim();
            string s=(cut<0?raw:raw[..cut]).Trim();
            while(Label().Match(s) is { Success:true } match){
                string key=match.Groups[1].Value;
                if(!labels.TryAdd(key,origin+4*(uint)lines.Count))throw new FormatException($"第 {index+1} 行 · 标签重复 {key}");
                s=s[match.Length..].Trim();
            }
            if(s==""||s==".text"||s==".text 0x3000"||s.StartsWith(".globl "))continue;
            if(lines.Count==32)throw new FormatException($"第 {index+1} 行 · 原版 IM 是 32 × 32 bit，第 33 条会回绕。");
            lines.Add((s,comment,index+1+lineOffset));
        }
        if(lines.Count==0)throw new FormatException("请至少输入一条指令。");
        var result=new Listing[lines.Count];
        foreach(var (idx,(s,comment,line)) in lines.Index()){
            try{
                uint pc=origin+4*(uint)idx;
                var a=Separators().Split(s).Where(v=>v.Length!=0).ToArray();
                if(a.Length==0)throw new FormatException("请填写一条指令。");
                string op=a[0].ToLowerInvariant();
                void Need(int n){if(a.Length!=n+1)throw new FormatException(op+" 需要 "+n+" 个操作数。");}
                uint r(int n)=>(uint)Register(a[n]);
                uint I(uint code,uint src,uint dst,uint imm)=>(code<<26)|(src<<21)|(dst<<16)|(imm&65535);
                uint Rop(uint src,uint other,uint target,uint fn)=>(src<<21)|(other<<16)|(target<<11)|fn;
                uint w=0;
                switch(op){
                    case "nop":Need(0);break;
                    case ".word":Need(1);w=Number(a[1],int.MinValue,uint.MaxValue);break;
                    case "move":Need(2);w=Rop(r(2),0,r(1),33);break;
                    case "li":Need(2);long literal=Literal(a[2]);
                        if(literal is < -32768 or > 65535)throw new FormatException("此处 li 只展开一条。较长常数请用 lui 加 ori。");
                        w=I(literal<0?9u:13u,0,r(1),unchecked((uint)literal));break;
                    case "add" when extended:case "sub" when extended:Need(3);w=Rop(r(2),r(3),r(1),op=="add"?32u:34u);break;
                    case "addi" when extended:Need(3);w=I(8,r(2),r(1),Number(a[3],-32768,65535));break;
                    case "addu":case "subu":Need(3);w=Rop(r(2),r(3),r(1),op=="addu"?33u:35u);break;
                    case "addiu":case "ori":Need(3);w=I(op=="ori"?13u:9u,r(2),r(1),Number(a[3],op=="ori"?0:-32768,65535));break;
                    case "lui":Need(2);w=I(15,0,r(1),Number(a[2],0,65535));break;
                    case "lw":case "sw":Need(3);w=I(op=="lw"?35u:43u,r(3),r(1),Number(a[2],-32768,65535));break;
                    case "beq":case "bne":{
                        Need(3);uint offset=labels.TryGetValue(a[3],out uint target)?unchecked((target-pc-4)>>2):Number(a[3],-32768,65535);
                        w=I(op=="beq"?4u:5u,r(1),r(2),offset);break;
                    }
                    case "j":case "jal":{
                        Need(1);if(origin==Kernel)throw new FormatException("共享处理段用 beq $zero,$zero,标签 或 jr 转移，避免三个向量的绝对目标不同。");
                        uint target=labels.TryGetValue(a[1],out uint dest)?dest:Number(a[1],0,0x0fffffff);
                        if(target%4!=0)throw new FormatException("跳转目标必须按字对齐。");
                        w=((op=="j"?2u:3u)<<26)|(target>>2);break;
                    }
                    case "jr":Need(1);w=Rop(r(1),0,0,8);break;
                    case "jalr":if(a.Length==2)w=Rop(r(1),0,31,9);else{Need(2);w=Rop(r(2),0,r(1),9);}break;
                    default:if(extended){w=SystemEncoding(op,a);break;}throw new FormatException(op+" 不在底版的 13 条指令中。");
                }
                result[idx]=new(pc,w,ListingText(w,pc,extended,origin==Kernel),comment,line);
            }catch(FormatException e){throw new FormatException($"第 {line} 行 · "+e.Message);}
        }
        return new(text,result);
    }
    public static int Type(uint word){
        uint op=word>>26;
        if(op==0)return (word&63) switch {33=>1,35=>2,8=>12,9=>13,_=>0};
        return op switch {9=>3,13=>4,15=>5,35=>6,43=>7,4=>8,5=>9,2=>10,3=>11,_=>0};
    }
    public static string Disassemble(uint word,uint pc,bool extended=false){
        if(extended&&SystemText(word) is string text)return text;
        int row=Type(word);
        string rs=R((int)(word>>21&31)),rt=R((int)(word>>16&31)),rd=R((int)(word>>11&31));
        int n=(short)word;string imm=Hex(word&65535,4);
        string args=row switch {
            1 or 2=>$"{rd}, {rs}, {rt}",3=>$"{rt}, {rs}, {n}",4=>$"{rt}, {rs}, {imm}",5=>$"{rt}, {imm}",
            6 or 7=>$"{rt}, {n}({rs})",8 or 9=>$"{rs}, {rt}, {n}  # 目标 {Hex(BranchTarget(pc,word),4)}",
            10 or 11=>Hex((pc&0xf0000000)|((word&0x3ffffff)<<2),4),12=>rs,13=>$"{rd}, {rs}",_=>""
        };
        return row==0&&word!=0?".word "+Hex(word):(Opcodes[row]+" "+args).TrimEnd();
    }
    public static readonly Demo[] Demos=[
        new("写入、命中与回读","先把 21 写到地址 32。紧接着读回并翻倍，看看最后哪条指令被分支跳过。","""
            addiu $t0, $zero, 32   # 字节地址 32，块首
            addiu $t1, $zero, 21   # 为 sw 准备数据
            sw    $t1, 0($t0)      # 写直达 + 写分配
            lw    $t2, 0($t0)      # 同一个字再次读
            addu  $s0, $t2, $t2   # 两个源都依赖上一条 lw
            sw    $s0, 4($t0)      # 同一块的相邻字
            lw    $s1, 4($t0)
            beq   $s0, $s1, done
            addiu $v0, $zero, -1   # 分支成立时不能写
            done: subu $v0, $s1, $t1
            """),
        new("跟踪 addu 的进位","从 $t1 读出 0x7FFF FFFF，与 $t2 的 1 相加。第 0 位产生进位，经过 31 位后写回 $t0。","""
            lui   $t1, 0x7FFF     # 高 16 位
            ori   $t1, $t1, 0xFFFF
            addiu $t2, $zero, 1
            addu  $t0, $t1, $t2   # 结果 0x80000000，addu 不触发溢出异常
            sw    $t0, 0($zero)
            lw    $s0, 0($zero)
            """),
        new("同组冲突与 LRU","0、64、128、192、256 都映射到第 0 组。重读地址 0 后，哪一路会被替换？","""
            lw $t0, 0($zero)
            lw $t1, 64($zero)
            lw $t2, 128($zero)
            lw $t3, 192($zero)
            lw $t4, 0($zero)       # 刷新地址 0 的排名
            lw $t5, 256($zero)     # 满组后首次替换
            lw $t6, 64($zero)
            lw $t7, 0($zero)
            """),
        new("转发、停顿与错误路径","跟踪 $t1 的两个连续写入。最后的写回必须取较新的结果。","""
            addiu $t1,$zero,8
            addiu $t1,$t1,7
            addu  $s0,$t1,$t1
            sw    $s0,4($zero)
            lw    $t2,4($zero)
            subu  $s1,$t2,$s0
            beq   $s1,$zero,ok
            sw    $zero,4($zero)
            addiu $s2,$zero,1
            ok: lw $v0,4($zero)
            """),
        new("循环与负位移","循环体重复五次。最后一次 bne 不跳，观察 NPC 和 $s0 的变化。","""
            addiu $t0,$zero,5
            addu  $s0,$zero,$zero
            sum: addu $s0,$s0,$t0
            addiu $t0,$t0,-1
            bne $t0,$zero,sum
            sw $s0, 124($zero)
            lw $v0,124($zero)
            """),
        new("跳转、调用与返回","jal 写 $ra，jalr 也能将返回地址写入指定的 rd。当前底版没有延迟槽。","""
            addiu $a0,$zero,11
            jal twice
            addiu $s0,$v0,1
            ori $t0,$zero,0x3028
            jalr $s1,$t0
            addu $s2,$v0,$s0
            j done
            twice: addu $v0,$a0,$a0
            jr $ra
            nop
            plus: addiu $v0,$v0,4
            jr $s1
            done: sw $s2,8($zero)
            """),
        new("比较器前移到 ID","对照 05-2 第 88–90 页。addiu 后的 beq 等一拍，lw 后的 beq 等两拍。只冲刷取指级。","""
            addiu $t0,$zero,9
            beq $t0,$zero,end     # 等 EX 的写值，分支不成立
            sw $t0,0($zero)
            lw $t1,0($zero)
            beq $t1,$t0,ok       # 等加载结果，两次暂停
            addiu $v0,$zero,-1   # 不会提交
            ok: addu $v0,$t1,$t0
            end: sw $v0,4($zero)
            """),
        new("lw 到 sw 的两条路径","05-2 第 72 页。第一次 sw 把加载结果当数据，第二次当基址。只有第二次必须等待。","""
            addiu $t0,$zero,16
            sw $t0,0($zero)
            lw $t1,0($zero)
            sw $t1,4($zero)      # 使用 WB → MEM 写数据旁路
            lw $t2,4($zero)
            sw $t0,0($t2)        # 地址在 EX 级就需要，暂停一拍
            lw $v0,16($zero)
            """),
        new("立即数和零号寄存器","lui 和 ori 拼出完整常数，观察 addiu 对负立即数的符号扩展。","""
            lui   $t0,0x8001
            ori   $t0,$t0,0xF123
            addiu $t1,$zero,-1
            addu  $s0,$t0,$t1
            subu  $s1,$s0,$t0
            addu  $zero,$s1,$s1
            addiu $v0,$zero,1
            """)
    ];
}

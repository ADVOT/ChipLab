using ChipLab.Course;
using System.Text.RegularExpressions;
namespace ChipLab.Desktop;

// The workbook owns the answer, verification method and page references. The
// reading graph only adds questions and dependency edges, keyed by topic ID.
internal sealed class StudyCatalog
{
    internal sealed record Entry(CourseTopic Topic,string Prompt,string[] Before,string Compare){
        public string Id=>Topic.Id;
        public readonly List<string> After=[];
    }
    public readonly Dictionary<string,Entry> Items=[];
    public Entry this[string id]=>Items[id];
    public StudyCatalog(Workbook book){
        foreach(var line in Guide.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
            var fields=line.Split('|');var keys=fields[0].Split(' ');
            var topic=book.Topics.Single(t=>t.Id==keys[0]);
            Items.Add(topic.Id,new(topic,fields[1],keys.Skip(1).Where(k=>k!="-").ToArray(),fields[2]));
        }
        if(Items.Count!=book.Topics.Length)throw new InvalidDataException("知识点索引与课件矩阵没有对齐。");
        var checkedIds=new HashSet<string>();
        void Check(string key,HashSet<string> path){
            if(checkedIds.Contains(key))return;
            if(!path.Add(key)||!Items.TryGetValue(key,out var item)||item.Before.Length>3||
                !Items.ContainsKey(item.Compare)||item.Compare==key)throw new InvalidDataException("知识关系未闭合或存在循环 · "+key);
            foreach(string prior in item.Before)Check(prior,path);
            path.Remove(key);checkedIds.Add(key);
        }
        foreach(var item in Items.Values){
            Check(item.Id,[]);
            foreach(string prior in item.Before)Items[prior].After.Add(item.Id);
        }
        // Prefer the scheduling experiment to less direct successors.
        if(Items["loaduse"].After.Remove("reorder"))Items["loaduse"].After.Insert(0,"reorder");
    }
    public static string Clean(string query)=>Regex.Replace(query.ToLowerInvariant(),@"[\s\p{P}\p{S}]","");
    public string? Question(string text){
        var q=Clean(text);if(q.Length<2)return null;
        var exact=Items.Values.FirstOrDefault(e=>Clean(e.Prompt)==q);
        if(exact!=null)return exact.Id;
        bool Any(params string[] choices)=>choices.Any(a=>q.Contains(a,StringComparison.Ordinal));
        if(Any("loaduse","装载冒险","装载后立即","取数后立即")||
           Any("转发","前递","旁路","lw","加载","命中")&&Any("停","等","气泡","冻结","阻塞","紧跟","紧接","冒险","加法","addu"))return "loaduse";
        if(Any("lru","替换","淘汰","最近","命中","重访","缓存")&&Any("换出","谁","秩","哪一","哪个","淘汰","256","更新","挤出","替换谁","次序"))return "rank";
        if(Any("q会变","重复写","旧值反馈","写使能","触发器")&&Any("写","反馈","变化","翻转"))return "dff";
        return null;
    }
    public IEnumerable<CourseTopic> Search(Workbook book,string deck,int page,string query){
        if(query.Contains('/'))return book.Search(deck,page,query);
        string q=Clean(query);
        if(q.Length==0||q.Length==1)return book.Search(deck,page,query);
        var match=Question(query);
        return book.Topics.Where(t=>(deck==""||t.Has(deck,page))&&
            (t.Id==match||t.Matches(query)||Clean(this[t.Id].Prompt).Contains(q,StringComparison.Ordinal)))
            .OrderByDescending(t=>t.Id==match||t.Id==query);
    }
    const string Guide="""
limit -|一条 32 位加法能装下所有结果吗？|narrow
roworder block|为什么按列读二维数组会更慢？|miss
systems -|同一条语句在软件和硬件中各是什么？|rtl
past systems|把程序存进内存，换算法还要改接线吗？|von
von systems|取出一条指令需要哪些部件协作？|bus
link systems|源文件到可执行程序经历几次转换？|dynamic
poly von limit|已知的系数和 x 怎样在寄存器间复用？|rtl
parallel -|并发和并行对吞吐量有何影响？|throughput
amdahl parallel|一半程序加速十倍，整机快多少？|performance
bus von|两个部件争同一条总线，何时可传输？|structural
logisim -|两个引脚接上后，为什么总线仍报错？|module
mars systems|系统调用前要把参数放在哪里？|calling
audio radix|一秒 PCM 声音会占多少字节？|pixel
pixel radix|灰度图换成 RGB 要多大空间？|audio
radix -|同一个位串可以怎样换底表示？|signed
fraction radix|为什么有的小数无法精确写成二进制？|rounding
signed radix limit|同一串全 1，为什么有时等于负一？|formats
formats signed|同一个负数的四种编码如何辨认？|floatbits
twos signed|取反加一为什么能把减法变成加法？|flags
floatbits fraction signed|改动阶码一位，数值会如何变化？|formats
tiny floatbits|阶码全零时，隐藏位还存在吗？|rounding
rounding fraction floatbits|舍入后再比较，两个数还相等吗？|narrow
narrow signed|把整数截短，什么信息会丢失？|rounding
endian radix signed|从同一地址只取一个字节会拿到哪一段？|itype
cops radix gates|逻辑右移与算术右移怎样补高位？|shift
text radix|一个字符为什么能占几个字节？|endian
ecc gates|只多放几位，能找出单个错误的位置吗？|raid
gates -|输入变成 0，哪些门的输出已经确定？|dual
dual gates|交换与、或及常量，和整体求反有何不同？|maxterm
minterm gates|从输出为 1 的行如何写出逻辑式？|maxterm
maxterm gates|从输出为 0 的行如何写出另一种逻辑式？|minterm
simplify minterm maxterm|两种接法怎样证明输出完全相同？|glitch
pump simplify|哪些液位组合可以填作无关项？|bcdcheck
bcdcheck simplify|十进制数码以外的 6 种组合怎么用？|pump
fulladd gates radix|两个输入再加上一位进位，输出会是什么？|ahead
ahead fulladd|怎样让高位不必逐级等低位进位？|setup
flags twos fulladd|最高位有进位就一定溢出吗？|compare
product fulladd shift|乘法器中的每一行部分积来自哪里？|division
division twos shift|试减失败后如何恢复余数？|product
compare flags|有符号和无符号比较何时给出相反答案？|alu
alu fulladd mux flags|怎样让一个运算单元兼做加减与比较？|control
encode gates|八路请求编码成几位才够？|decode
bcdencode encode|如何得到十进制数字的 8421 编码？|display
priority encode|两路同时有效，哪一路的编号会输出？|arbiter
decode gates|为什么只有一根片选线被拉低？|encode
display decode bcdencode|一个数字需要点亮七段中的哪几段？|bcdcheck
decoderlogic decode minterm|译码器的哪些输出能组成目标函数？|mux
mux gates|选择信号改变时，哪个输入实际传到输出？|decoderlogic
glitch simplify|稳态相同的两条路径会出现短脉冲吗？|setup
rs gates|反馈为什么能保存之前的输入？|dff
dff rs mux|写使能为 1，Q 一定翻转吗？|jk
jk rs|两个控制端同时为 1，下个边沿会怎样？|dff
fsm dff|如何把历史信息压缩成几个状态？|encoding
encoding fsm|相同状态数需要几个触发器？|encode
moore fsm|只看当前状态，何时能报告检测到 1101？|mealy
mealy fsm|把输入也接到输出逻辑，检测能提前吗？|moore
shift dff|再来一个时钟，哪一位会移出？|cops
synccount dff|如何让所有位共用时钟并按序计数？|ripple
ripple dff|异步计数中为什么可能读到中间值？|synccount
modulus synccount|不等于二的幂的计数周期怎样实现？|preset
preset modulus|预置时机改变后，计数周期变了吗？|ripple
setup dff|数据最晚能在什么时候改变？|glitch
module logisim|模块的输入输出和子实例如何对应？|rtl
fourstate module|X 和 Z 在数字逻辑里各代表什么？|gates
operators module gates|归约、逻辑和按位运算的结果各有几位？|cops
sensitivity module dff|组合逻辑中漏写一次赋值会留下什么状态？|nonblocking
nonblocking dff sensitivity|两个寄存器可以在同一拍交换内容吗？|pipebits
loops operators|循环展开后能同时检查多少位？|parallel
operands von|RISC 指令如何取得寄存器和内存里的数？|opspace
opspace radix operands|固定长度下能容纳多少种操作？|rtype
address operands|给定基址和偏移，真正访问哪里？|branch
stack address|压栈一次，栈顶和原数据的位置如何变化？|calling
registers operands dff|两个读口和一个写口可以同时访问哪几个寄存器？|cell
rtype registers|改动 rd 位段，结果会写到哪里？|itype
itype registers signed|相同的 16 位立即数应该补 0 还是补符号位？|rtype
offset address itype|lw 取数组中的第几个字，偏移按什么单位算？|branch
branch itype|分支目标相对的是哪个 PC？|jump
jump branch|跳转地址高位来自哪里，返回地址存在哪里？|delay
calling stack jump|调用另一个函数前要先保存哪些寄存器？|mars
reverse offset branch|如何控制首尾两个指针只反转指定区间？|bubble
bubble offset compare branch|一次相邻交换需要几次访存？|reverse
hanoi calling|递归的每一层如何找回自己的返回地址？|stack
rtl von dff|一拍之内哪些值应当同时写回？|nonblocking
control rtl alu rtype|控制器凭哪些位选择 ALU 和写回来源？|mux
singlepath control offset setup|为什么单周期 CPU 的时钟受最慢路径限制？|multicycle
multicycle singlepath fsm|哪些部件能跨多个时钟重复使用？|pipebits
throughput parallel singlepath|执行 N 条指令，流水填充和排空要几拍？|performance
pipebits throughput rtl|流水寄存器必须把哪些控制位一起带到后级？|multicycle
structural pipebits bus|同一拍两条指令都需要存储端口怎么办？|loaduse
bypass pipebits registers|两个写者都匹配时，应该转发哪一个结果？|structural
loaduse offset bypass|已经有转发，为什么还停一拍？|branchhazard
reorder loaduse|把一条无关指令移到中间，能省下几拍？|performance
branchhazard branch bypass|在 ID 判断分支时，操作数什么时候才能到？|loaduse
delay branchhazard|转移后已取出的指令应该提交还是丢弃？|reorder
performance throughput|频率更高的处理器一定更快吗？|amdahl
exception control|哪一条指令发生异常，哪些写入必须取消？|interrupt
interrupt exception priority|中断已经到达，哪些条件允许处理器响应？|exception
epc exception|发生异常后，处理程序应当从哪个地址返回？|interrupt
storage von|访问延迟和连续访问的间隔有什么区别？|hierarchy
ddr storage|同一频率下为什么双沿传输能提高带宽？|bank
cell rs|不再写入时，静态存储单元怎样保持一位？|dram
dram storage|动态存储为什么读出后还要恢复？|cell
rom storage|哪种只读存储允许再次编程？|flash
matrix decode storage|行列地址如何定位到同一个存储单元？|bank
expand matrix|容量和字宽分别增加时要接几片芯片？|chipselect
chipselect decode address|给定地址范围，哪一片存储器响应？|expand
refresh dram|集中刷新与分散刷新各会阻塞多久？|ddr
bank matrix|连续的字会落入哪个存储体？|block
block storage address|两个字节地址为什么属于同一缓存块？|bank
fullmap block compare|全相联需要同时检查多少个标记？|directmap
directmap block|两个不同块为什么一直争用同一个位置？|fullmap
setmap block directmap|组号、标记和块内偏移各占几位？|fullmap
miss setmap|如何分辨冷缺失、容量缺失和冲突缺失？|amat
policies setmap|最近使用和最常使用会选中同一个牺牲块吗？|write
rank block setmap policies|刚刚命中一次，下一次缺失会换出哪个块？|directmap
capacity setmap|加上标签和有效位，实际一共需要多少位？|expand
amat miss|一点命中率的提升能节省多少平均时间？|effective
write block|写缺失时是否要先分配一行？|policies
hierarchy amat write|一级缺失后要逐级付出哪些时间？|ddr
magnetic storage|磁性介质怎样存下一串位？|flash
geometry magnetic|盘面、柱面、扇区怎样共同决定容量？|matrix
rotation geometry|一次随机访问的主要等待来自哪里？|amat
flash storage|页写入与块擦除的粒度为什么不同？|rom
raid ecc geometry|一块盘失效后，如何恢复条带中的数据？|flash
allocation address|连续、分段、分页如何找到可用空间？|stack
page allocation|虚页换成页框，地址中哪些位保持原样？|block
pte page|多级页表需要查几次内存？|matrix
tlb pte exception|TLB 没找到映射，下一步一定是缺页吗？|fault
hits tlb setmap|TLB、页表和 Cache 的哪些命中组合可能发生？|fault
fault pte policies|缺页要调入哪一页，又要换出哪一页？|miss
effective hits amat|把地址转换算进去，平均访存成本是多少？|hierarchy
objects link|调用另一个文件的函数时，地址由谁补齐？|dynamic
dynamic objects|共享库的地址可以在什么时候确定？|calling
io bus interrupt|搬运一批数据，CPU 何时需要介入？|channel
arbiter bus priority|多个设备同时请求时怎样避免饥饿？|structural
channel io|描述符如何告诉通道接下来搬哪一段？|arbiter
addressflow hits offset|一条 lw 从虚拟地址走到 Cache，会依次取哪些位？|effective
""";
}

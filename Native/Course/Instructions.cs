namespace ChipLab.Course;

public sealed partial class LabModel
{
    bool Instructions()
    {
        switch(topic.Model)
        {
            case "operands":
            {
                int m=Pick("教学机器",2,"栈","累加器","取存架构"),a=I("A",6),b=I("B",9);
                string[][] ops=[["push [A]","push [B]","add","pop [C]"],["load [A]","add [B]","store [C]"],
                    ["lw r1, [A]","lw r2, [B]","addu r3, r1, r2","sw r3, [C]"]];
                var chosen=ops[m];int accesses=0;
                Step("约定","栈顶、累加器和通用寄存器都在片内，只统计 A、B、C","C ← A ＋ B");
                for(int i=0;i<chosen.Length;i++){
                    bool mem=chosen[i].Contains('[');if(mem)accesses++;
                    Step($"I{i+1}",chosen[i],mem?$"数据访问 {accesses}":"内部操作");
                }
                Step("终值",$"{a} ＋ {b}",a+b);
                Confirm(accesses==3&&chosen.Length==(m==1?3:4));
                Ask("给定序列执行多少条机器指令？",chosen.Length,"这里假设每个列出的动作占一条，地址长度和每条指令的耗时没有给定，不能由条数单独判断性能。","条");break;
            }
            case "prefix":
            {
                int p=I("主码位数",4,2,8),reserved=I("扩展前缀个数",2,1,4),more=I("追加位数",3,1,8);
                int free=(1<<p)-reserved,extended=reserved<<more;
                Step("主码","共有 2^"+p+" 种，其中保留 "+reserved,free+" 个短码");
                Step("次码",$"{reserved} × {1<<more}",extended+" 个长码");
                Confirm(free>=0&&(free<<more)+extended==(1<<(p+more)));
                Ask("最多能分配多少种不同操作？",free+extended,"每个短码都占满其下方的整棵前缀子树。保留的前缀本身不再是单独操作。","种");break;
            }
            case "address":
            {
                int mode=Pick("方式",3,"立即","寄存器直接","寄存器间接","基址","变址","PC 相对","存储器直接");
                int r=I("寄存器值",12,0,65535),k=I("形式地址或立即数",4,0,65535);
                int addr=mode switch{2=>r,3 or 4=>r+k,5=>0x3004+k,6=>k,_=>-1};
                Step("约定","通用字节编址模型，顺序 PC = 0x3004","M[x] = 3x ＋ 1");
                Step("地址来源",mode switch{2=>"R",3=>"基址 R ＋ 位移",4=>"基地址 ＋ 变址 R",5=>"顺序 PC ＋ 位移",6=>"形式地址",_=>"不读数据存储"},
                    addr<0?"—":H(addr,4));
                int z=addr<0?mode==0?k:r:addr*3+1;
                Step("操作数",addr<0?"直接选用":"读取 M[EA]",z);
                Confirm(mode<2?addr<0:(z-1)/3==addr&&addr>=0);
                Ask("按给定规则，取得的操作数是多少？",z,"立即数和寄存器值可以直接取用。其余模式先求 EA，再读该位置的内容。");break;
            }
            case "stack":
            {
                int p=I("初始 SP",0x8000,0x100,0x3fff_ffff,true),n=I("压入字数",4,1,12),k=I("尝试弹出字数",2,0,12);
                int sp=p&~3;var stack=new Stack<int>();
                Step("栈底","初始 SP 向下对齐到四字节",H(sp));
                for(int i=0;i<n;i++){sp-=4;stack.Push(i+1);Step("压入 "+(i+1),"SP 减 4，再存字",H(sp));}
                for(int j=0;j<Math.Min(n,k);j++){int v=stack.Pop();Confirm(v==n-j);sp+=4;Step("弹出 "+v,"读旧栈顶，再令 SP 加 4",H(sp));}
                if(k>n)Step("空栈","不再弹出","保持");
                Confirm(sp==(p&~3)-4*Math.Max(0,n-k));
                Ask("最后的栈指针字节地址是多少？",sp,"满递减栈以 SP 指向当前栈顶。空栈时实验阻止越界弹出。");break;
            }
            case "gpr":
            {
                int r=I("写地址",8,0,31),v=I("立即数",29,-32768,32767);
                string reg=Asm.R(r);
                Step("地址译码",Bits(r,5),reg);
                var c=Execute(Mode.Single,$"addiu {reg}, $zero, {v}");
                uint result=c.F.Gpr(r);Step("沿后回读",reg,H(result));
                Confirm(result==(r==0?0U:unchecked((uint)v))&&c.F.Gpr(0)==0);
                Ask("目标寄存器最终按补码读是多少？",(int)result,"写到 $zero 时读回仍为 0。其他寄存器读到符号扩展后的立即数。");break;
            }
            case "rtype":
            {
                int rs=I("rs",9,0,31),rt=I("rt",10,0,31),rd=I("rd",8,0,31);
                uint raw=(uint)(rs<<21|rt<<16|rd<<11|33);
                var image=Asm.Compile($"addu {Asm.R(rd)}, {Asm.R(rs)}, {Asm.R(rt)}");
                Step("字段","op 000000   shamt 00000   funct 100001","SPECIAL");
                Step("寄存器",$"rs {Bits(rs,5)}    rt {Bits(rt,5)}    rd {Bits(rd,5)}","各 5 位");
                Step("反汇编",image.Lines[0].Text,H(image.Lines[0].Word));
                Confirm(raw==image.Lines[0].Word&&Asm.Compile(image.Lines[0].Text).Words[0]==raw);
                precision="位域计算 × 课程汇编器";circuit=new(Mode.Single,image);
                Ask("这条 addu 对应的 32 位机器字是多少？",raw,"rd 在位 15 到 11。汇编里先写目的寄存器，机器字从高到低却先出现 rs。");break;
            }
            case "immediate":
            {
                int m=Pick("指令",0,"addiu","ori","lui"),v=I("立即数字段",65535,0,65535,true);
                string source=m switch{0=>$"addiu $t0,$zero,{(short)v}",1=>$"ori $t0,$zero,{v}",_=>$"lui $t0,{v}"};
                uint expected=m switch{0=>unchecked((uint)(short)v),1=>(uint)v,_=>(uint)v<<16};
                Step("低 16 位",Bits(v,16),H(v,4));
                var c=Execute(Mode.Single,source);
                Step("写回核对","寄存器 $t0",H(c.F.Gpr(8)));
                Confirm(expected==c.F.Gpr(8)&&(c.Program.Words[0]&65535)==v);
                Ask("写回的 32 位字按无符号读是多少？",expected,"addiu 复制 bit 15，ori 补零，lui 将这 16 位放到上半字。");break;
            }
            case "array":
            {
                int baseWord=I("首字编号",16,0,900),index=I("下标",3,0,63),v=I("写入值",147,0,65535);
                int a=baseWord*4,offset=index*4;uint addr=(uint)(a+offset);
                var c=Execute(Mode.Single,$"ori $s0,$zero,{a}\nori $t0,$zero,{v}\nsw $t0,{offset}($s0)\nlw $t1,{offset}($s0)");
                Step("主存回读",H(addr),c.F.RamWord(addr));
                Confirm(c.History.Count(t=>t.Mem.Active&&t.Mem.Address==addr)==2&&c.F.RamWord(addr)==v&&c.F.Gpr(9)==v);
                Ask("这两次数据访问的字节地址是多少？",addr,"首字编号和元素下标都以字计数，先相加再转换为字节。");break;
            }
            case "branch":
            {
                int pc=I("当前 PC 的字编号",3072,0,0x3fffffff,true),offset=I("有符号字位移",-2,-32768,32767);
                int taken=Pick("beq 比较",1,"不等","相等");
                uint next=(uint)pc*4+4U,target=unchecked(next+(uint)(4*offset));
                uint code=Asm.Compile($"beq $t0,$t1,{offset}").Words[0];
                Step("指令",H(code),Bits(offset,16));Step("顺序地址","PC ＋ 4",H(next));
                Step("分支目标",$"顺序地址 ＋ ({offset} × 4)",H(target));
                Confirm((short)code==offset&&unchecked((int)(target-next))==4*offset);
                Ask("按课程无延迟槽规则，下一 PC 是多少？",taken==1?target:next,"以顺序地址为基准，位移是有符号字数。无论是否采用目标，都能先算出候选。");break;
            }
            case "jump":
            {
                int pc=I("PC 的字编号",0x03ffffff,0,0x3fffffff,true),field=I("目标 26 位",0xc00,0,0x3ffffff,true);
                int m=Pick("规则",0,"Logisim 底版","带延迟槽规范");
                uint here=4u*(uint)pc,lo=(uint)field<<2,old=(here&0xf0000000)|lo,std=((here+4)&0xf0000000)|lo;
                Step("当前指令","当前 PC "+H(here),"JAL "+H(lo));
                Step("底版","不执行延迟槽，链接值 "+H(here+4),H(old));
                Step("规范","有延迟槽，链接值 "+H(here+8),H(std));
                Confirm(((old&0xfffffff)>>2)==field&&((old!=std)==((here&0xfffffff)==0xffffffc)));
                Ask("按选中规则，最终跳转目标是什么字节地址？",m==0?old:std,"所问是转移目标，与链接寄存器保存的返址分开。");break;
            }
            case "calls":
            {
                int n=I("活动调用层数",4,1,10),frame=I("每帧的字数",2,2,16)*4,entry=I("初始 SP",0x8000,1024,65532,true)&~3;
                int sp=entry;var ram=new Dictionary<int,int>();
                Step("初始地址","按四字节对齐",H(sp,4));
                for(int i=0;i<n;i++){
                    sp-=frame;int saved=sp+frame-4;ram.Add(saved,0x3004+i*16);
                    Step("入栈 "+(i+1),$"SP {H(sp,4)}    保存 $ra 到 {H(saved,4)}",H(ram[saved],4));
                    Confirm(sp<=saved&&saved+4<=sp+frame);
                }
                int low=sp;
                for(int i=n;i>0;i--){
                    int ra=ram[sp+frame-4];sp+=frame;
                    Step("返回 "+i,"恢复 $ra "+H(ra,4),"SP "+H(sp,4));Confirm(ra==0x3004+(i-1)*16);
                }
                Confirm(sp==entry&&low==entry-n*frame);
                Ask("递归最深时的 SP 是多少？",low,"每层只分配一个帧。帧内最后一字保存 $ra，具体栈帧布局是本例约定。");break;
            }
            case "reverse":
            {
                int p=I("端点一",1,0,7),q=I("端点二",5,0,7);
                const string origin="ChipLab!";
                int l=Math.Min(p,q),r=Math.Max(p,q),m=l,n=r,count=0;
                char[] chars=(origin+"\0").ToCharArray();
                Step("输入",$"闭区间 [{l},{r}]",origin);
                while(m<n){
                    (chars[m],chars[n])=(chars[n],chars[m]);Step("交换 "+(++count),$"偏移 {m} 与 {n}",new string(chars,0,origin.Length));m++;n--;
                }
                Step("退出","左右下标相遇或已交错",new string(chars,0,origin.Length));
                Confirm(chars[^1]=='\0');for(int i=0;i<origin.Length;i++)Confirm(chars[i]==origin[i<l||i>r?i:l+r-i]);
                Ask("完成逆置需要交换几对？",count,"闭区间长度除以 2 向下取整。这里以单字节 ASCII 演示。","对");break;
            }
            case "bubble":
            {
                int[] v=[I("A",5,-100,100),I("B",2,-100,100),I("C",3,-100,100)];
                int inv=B(v[0]>v[1])+B(v[0]>v[2])+B(v[1]>v[2]),swaps=0;
                for(int r=2;r>0;r--)for(int i=0;i<r;i++){
                    bool swap=v[i]>v[i+1];if(swap){(v[i],v[i+1])=(v[i+1],v[i]);swaps++;}
                    Step("第 "+(3-r)+" 趟",$"比较 {i} 和 {i+1}，"+(swap?"交换":"不动"),string.Join("   ",v));
                }
                Confirm(v.SequenceEqual(v.Order())&&inv==swaps);
                Ask("升序冒泡总共交换几次？",swaps,"相邻逆序的一次交换恰好消除一个逆序对。相等的元素不交换。","次");break;
            }
            case "hanoi":
            {
                int n=I("盘数",3,1,6),calls=0,depth=0;
                Stack<int>[] pegs=[new(Enumerable.Range(1,n).Reverse()),new(),new()];
                void Move(int size,int from,int to,int temp,int level){
                    if(size==0)return;
                    depth=Math.Max(depth,level);Move(size-1,from,temp,to,level+1);
                    int disk=pegs[from].Pop();Confirm(disk==size&&(pegs[to].Count==0||pegs[to].Peek()>disk));
                    pegs[to].Push(disk);
                    Step("移动 "+(++calls),$"盘 {disk}    {"ABC"[from]} → {"ABC"[to]}","活动层数 "+level);
                    Move(size-1,temp,to,from,level+1);
                }
                Move(n,0,2,1,1);Step("结束","不计 n=0 的空调用","最大层数 "+depth);
                Confirm(calls==(1<<n)-1&&depth==n&&pegs[2].SequenceEqual(Enumerable.Range(1,n)));
                Ask("把所有盘从 A 移到 C，共移动多少次？",calls,"T(0)=0，T(n)=2T(n−1)＋1。移动数增长比栈深快。","次");break;
            }
            default:return false;
        }
        return true;
    }
}

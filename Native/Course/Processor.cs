using System.Numerics;

namespace ChipLab.Course;
public sealed partial class LabModel
{
    bool Processor()
    {
        switch(topic.Model)
        {
            case "pc":
            {
                int n=I("指令数",4,1,12),v=I("每次增量",3,-255,255);
                var c=Execute(Mode.Single,string.Join("\n",Enumerable.Repeat($"addiu $t0,$t0,{v}",n)));
                foreach(var t in c.History){
                    Step($"取指 C{t.Cycle}",H(t.Slots[0].Pc),H(t.Slots[0].Ir));
                    Confirm(t.Slots[0].Pc==Asm.Base+4*(t.Cycle-1));
                }
                Confirm(c.F.Pc==Asm.Base+4*n&&(int)c.F.Gpr(8)==n*v);
                Ask("最后一次写回刚发生时，PC 指向哪里？",c.F.Pc,"不要把最后一条指令的地址与执行后的取指地址混在一起。");break;
            }
            case "control":
            {
                int op=Pick("检查指令",1,"addu","lw","sw","beq"),b=I("基址的字编号",4,0,31);
                string[] lines=["addu $t0,$t1,$t1","lw $t0,4($t1)","sw $t1,4($t1)","beq $t1,$t1,1"];
                var c=Execute(Mode.Single,$"ori $t1,$zero,{4*b}\n"+lines[op]);
                var t=c.History.Last();int truth=B(t.WriteReg>0)*4+B(t.Mem.Reading)*2+B(t.Mem.Writing);
                Step("实际使能","有效寄存器写 · 数据读 · 数据写",Bits(truth,3));
                Step("下一 PC","顺序或分支",H(c.F.Pc));
                Confirm(truth==new[]{4,6,1,0}[op]&&c.F.Pc==Asm.Base+(op==3?12:8));
                Ask("将三个使能按寄存器写、数据读、数据写作为高到低三位，数值是多少？",truth,"只数对目的寄存器和数据存储有作用的控制。取指不计为数据读。");break;
            }
            case "singlepath":
            case "multicycle":
            {
                bool multi=topic.Model=="multicycle";
                int memory=I("访存 / ps",200,1,1000),rf=multi?50:I("寄存器堆 / ps",50,1,500);
                int alu=I("ALU / ps",100,1,1000),op=multi?Pick("指令",1,"R 型","lw","sw","beq"):0;
                int[] path=[memory+rf+alu+rf,memory+rf+alu+memory+rf,memory+rf+alu+memory,memory+rf+alu];
                int[] length=[4,5,4,3];string[] n=["R 型","lw","sw","beq"];
                int slow=Math.Max(Math.Max(memory,rf),alu);
                string[] stages=["取指","译码与读寄存器","执行或比较","写回","访存"];
                Step("理想化","忽略选择器、控制与寄存器开销",$"RF {rf} ps");
                for(int i=0;i<4;i++)Step(n[i],multi?$"{length[i]} 拍 × {slow} ps":"串行相加", (multi?length[i]*slow:path[i])+" ps");
                if(multi){
                    int[] order=op switch{0=>[0,1,2,3],1=>[0,1,2,4,3],2=>[0,1,2,4],_=>[0,1,2]};
                    for(int i=0;i<order.Length;i++)Step("拍 "+(i+1),stages[order[i]],(i+1)*slow+" ps");
                    Confirm(order.Length==length[op]&&order.Length*slow>=path[op]);
                    Ask("选中的多周期指令需要多少皮秒？",length[op]*slow,"每一步都使用同一周期，按最慢的单个部件计时。","ps");
                }else{
                    Confirm(path.Max()==path[1]&&path[1]-path[0]==memory);
                    Ask("让四类指令都能完成的最短公共周期是多少皮秒？",path.Max(),"在给定的简化路径里 lw 同时读指令、读寄存器、算地址、读数据、写寄存器。","ps");
                }
                precision="课件延迟假设 · 无寄生参数";break;
            }
            case "throughput":
            {
                int count=I("指令数",6,1,20),ps=I("每拍 / ps",250,1,3000);
                var c=Execute(Mode.Pipeline,string.Join("\n",Enumerable.Range(0,count).Select(i=>$"ori {Asm.R(i+1)},$zero,{i+5}")));
                Step("填充与排空","IF  ID  EX  MEM  WB   ·  每拍最多提交 1 条",c.History.Count*ps+" ps");
                Confirm(c.History.Count==count+4&&c.Retired==count&&!c.History.Any(t=>t.Stalled||t.Flushed));
                Ask("从第一条取指到最后一条提交需要几拍？",c.History.Count,"时间表左到右为 IF、ID、EX、MEM、WB。理想情况下额外四拍来自填充和排空。","拍");break;
            }
            case "pipeline":
            {
                int r=I("首条目标寄存器",8,1,29),v=I("首条常量",11,1,255);
                var c=Execute(Mode.Pipeline,string.Join("\n",Enumerable.Range(0,3).Select(i=>$"ori {Asm.R(r+i)},$zero,{v+i}")));
                var wb=c.History.Where(t=>t.Committed).ToArray();
                for(int i=0;i<wb.Length;i++){
                    var t=wb[i];Step("WB · C"+t.Cycle,H(t.Slots[4].Pc),Asm.R(t.WriteReg)+" ← "+t.WriteData);
                    Confirm(t.WriteReg==r+i&&t.WriteData==v+i&&t.Slots[4].Pc==Asm.Base+i*4);
                }
                Confirm(wb.Length==3);
                Ask("第二次提交时，寄存器写地址的十进制编号是多少？",wb[1].WriteReg,"目的编号和写使能随同一条指令一起传递。时间表从左到右是 IF 至 WB。");break;
            }
            case "ports":
            {
                int n=I("指令数",10,1,18),stride=I("每几条访存一次",2,1,8),split=Pick("IF 与 MEM",0,"共享单端口","端口分离");
                Step("假设","从第 1 条起等间隔访存，MEM 优先，无数据依赖","5 级");
                int[] pipe=new int[5];int fetch=1,t=0,lost=0;
                while(fetch<=n||pipe.Any(x=>x!=0)){
                    bool use=pipe[3]!=0&&(pipe[3]-1)%stride==0;
                    bool stall=use&&split==0&&fetch<=n;
                    pipe[0]=fetch>n||stall?0:fetch++;
                    if(stall)lost++;
                    if(pipe.Any(x=>x!=0))
                        Step("C"+(++t),string.Join("    ",pipe.Select(i=>i==0?"·":i.ToString())),stall?"取指等待":use?"访存":"");
                    for(int i=4;i>0;i--)pipe[i]=pipe[i-1];
                    pipe[0]=0;
                }
                Confirm(t==n+4+lost&&(split==0||lost==0));
                Ask("取指因端口冲突额外等待几拍？",lost,"表格依次为 IF、ID、EX、MEM、WB，数字是动态指令序号。两个端口独立时不会互抢。","拍");break;
            }
            case "forward":
            {
                int a=I("第一次写",7),b=I("第二次写",21);
                var c=Execute(Mode.Pipeline,$"ori $t0,$zero,{a}\nori $t0,$zero,{b}\naddu $s0,$t0,$t0");
                Confirm(c.History.Count==7&&!c.History.Any(t=>t.Stalled)&&c.F.Gpr(16)==b*2);
                Ask("第三条把两个 $t0 相加，最终 $s0 是多少？",c.F.Gpr(16),"EX/MEM 的较新写者优先，两路都要看到第二次的值。");break;
            }
            case "hazard":
            case "schedule":
            {
                bool sched=topic.Model=="schedule";
                int kind=sched?0:Pick("消费者",topic.Id=="branchhazard"?2:0,"EX 加法","MEM 写数据","ID 分支","EX 地址");
                int gap=I("中间指令数",0,0,4),useful=Pick("填充方式",0,"无关指令","NOP");
                var program=new List<string>{"lw $t0,0($zero)"};
                for(int i=0;i<gap;i++)program.Add(useful==0?"addiu $s3,$s3,1":"nop");
                program.Add(new[]{"addu $t1,$t0,$t0","sw $t0,4($zero)","beq $t0,$zero,skip","lw $t1,4($t0)"}[kind]);
                if(kind==2){program.Add("ori $t2,$zero,7");program.Add("skip: ori $t3,$zero,1");}
                var c=Execute(Mode.Pipeline,string.Join("\n",program));
                int stalled=c.History.Count(t=>t.Stalled),flushed=c.History.Count(t=>t.Flushed);
                int expected=Math.Max(0,(kind==1?0:kind==2?2:1)-gap);
                Step("记录",$"Stall {stalled}    Flush {flushed}","提交 "+c.Retired);
                if(sched)Step("对照假设","无旁路，WB 先写、ID 后读",Math.Max(0,2-gap)+" 拍等待");
                Confirm(stalled==expected&&flushed==B(kind==2)&&c.F.Gpr(19)==(useful==0?gap:0)&&c.F.Gpr(10)==0);
                Confirm(c.Retired==program.Count-B(kind==2));
                Ask("真实五级课程电路里，Stall 为 1 的时钟数是多少？",stalled,"访存数据从加载器出来后，ID、EX、MEM 的需求时点不同。冲刷、程序本身的 NOP 与硬件暂停分别记。","拍");break;
            }
            case "delay":
            {
                int equal=Pick("比较结果",1,"不相等","相等"),value=I("下一条写入值",9,1,255);
                var c=Execute(Mode.Pipeline,$"ori $t0,$zero,{1-equal}\nbeq $t0,$zero,L\nori $s0,$zero,{value}\nL: ori $s1,$zero,1");
                Step("延迟槽对照","普通 beq 带延迟槽版本中，顺序下一条仍执行",value);
                Confirm(c.F.Gpr(16)==(1-equal)*value&&c.F.Gpr(17)==1&&c.History.Count(t=>t.Flushed)==equal);
                Ask("在当前课程核上，最终 $s0 是多少？",c.F.Gpr(16),"课程核对成立分支清除 IF 中的一条年轻指令。带延迟槽结果是对照推导。");break;
            }
            case "performance":
            {
                int a=I("单周期 / ps",800,1,2000),b=I("流水线 / ps",240,1,2000),loops=I("加法条数",5,1,12);
                string source="ori $t1,$zero,1\n"+string.Join("\n",Enumerable.Repeat("addu $t0,$t0,$t1",loops));
                var u=Execute(Mode.Single,source);Step("单周期",$"CPI = {F(u.History.Count/(double)u.Retired)}",a*u.History.Count+" ps");
                var p=Execute(Mode.Pipeline,source);Step("流水线",$"CPI = {F(p.History.Count/(double)p.Retired)}",b*p.History.Count+" ps");
                Confirm(u.Retired==p.Retired&&u.Retired==loops+1&&u.F.Gpr(8)==loops&&p.F.Gpr(8)==loops);
                Confirm(u.History.Where(t=>t.Committed).Select(t=>(t.WriteReg,t.WriteData))
                    .SequenceEqual(p.History.Where(t=>t.Committed).Select(t=>(t.WriteReg,t.WriteData))));
                precision="双核逐拍 · 周期由你设置";
                Ask("单周期总耗时减去流水线总耗时，差多少皮秒？",u.History.Count*a-p.History.Count*b,"两边的架构写回顺序已核对。差为负时，单周期在这组假定参数下完成得更早。","ps");break;
            }
            case "irq":
            {
                int ip=I("IP7 到 IP2",0x25,0,63,true),im=I("IM7 到 IM2",0x3f,0,63,true);
                int bits=I("EXL、IE 两位",1,0,3);
                int last=0;
                Step("总开关",$"EXL {bits>>1}   IE {bits&1}",bits==1?"可接收":"屏蔽");
                for(int i=5;i>=0;i--){
                    bool ok=(ip&im&(1<<i))!=0&&bits==1;
                    if(ok&&last==0)last=i+2;
                    Step("IP"+(i+2),$"请求 {(ip>>i)&1}    屏蔽许可 {(im>>i)&1}",last==i+2?"优先响应":ok?"等待":"—");
                }
                Confirm(last==(bits!=1||(ip&im)==0?0:2+BitOperations.Log2((uint)(ip&im))));
                Ask("首先接收 IP 几？没有可接收请求填 0。",last,"扩展核还会在安全提交点接收。这里单独检查掩码、状态与优先级。");break;
            }
            case "exception":
            {
                int m=Pick("故障",0,"syscall","break","非对齐 lw","未实现指令");
                int n=I("前置 NOP",1,0,6);
                string issue=new[]{"syscall","break","lw $t0,1($zero)",".word 0xffffffff"}[m];
                string source=string.Concat(Enumerable.Repeat("nop\n",n))+issue+"\naddiu $s0,$s0,1\n.kernel\nmfc0 $k0,Cause\nmfc0 $k1,EPC\naddiu $t2,$k1,4\nmtc0 $t2,EPC\neret";
                var c=Execute(Mode.Single,source,true);
                uint code=c.F.Gpr(26)>>2&31;Step("处理程序",Asm.FaultName(code),"EPC "+H(c.F.Gpr(27)));
                Confirm(code==new uint[]{8,9,4,10}[m]&&c.F.Gpr(27)==Asm.Base+4*n&&c.F.Gpr(16)==1);
                Confirm(c.History.Count(t=>t.SystemEvent is {Exception:true})==1);
                Ask("处理程序首次读到的 EPC 字节地址是多少？",c.F.Gpr(27),"异常指令前有若干 NOP。处理程序读出原 EPC，主动加四后用 eret 跳过该指令。");break;
            }
            case "epc":
            {
                int taken=Pick("分支",1,"不成立","成立"),line=I("请求线 IP",7,2,7),pipe=Pick("内核",1,"单周期","五级");
                string source=$".irq 3, IP{line}\nli $t0, 21\nli $t1, {1-taken}\nbeq $t1,$zero,take\nori $s1,$zero,1\ntake: ori $s0,$zero,7\n.kernel\nmfc0 $k0, Cause\nmfc0 $k1, EPC\neret";
                var c=Execute(pipe==1?Mode.Pipeline:Mode.Single,source,true,56);
                Step("中断返回","处理程序保存在 $k1 的 EPC",H(c.F.Gpr(27)));
                Confirm(c.F.Gpr(27)==Asm.Base+12+4*taken&&c.F.Gpr(17)==1-taken&&c.F.Gpr(16)==7);
                Confirm(c.History.Count(t=>t.SystemEvent is {Interrupt:true})==1);
                Ask("第 3 条指令提交时请求中断，处理程序收到的 EPC 是多少？",c.F.Gpr(27),"已提交的分支不必重做。成立时从目标恢复，不成立时从顺序下一条恢复。");break;
            }
            default:return false;
        }
        return true;
    }
}

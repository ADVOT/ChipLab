namespace ChipLab.Course;

public sealed partial class LabModel
{
    bool Overview()
    {
        switch(topic.Model)
        {
            case "layers":
            {
                int times=I("循环轮数",16,1,1024),per=I("指令 / 轮",4,1,20),cpi=I("整型 CPI",2,1,20);
                int count=times*per,cycles=count*cpi;
                Step("循环体","假设每轮含循环控制指令，不计循环外的指令",per+" 条");
                Step("指令层",$"{per} × {times} 轮",count+" 条");
                Step("时钟层",$"{count} × {cpi} 拍",cycles+" 拍");
                Confirm(Enumerable.Repeat(per*cpi,times).Sum()==cycles);
                Ask("整个循环需要多少个时钟周期？",cycles,"每一层都按本层单位计数。机器时钟数等于动态指令数乘平均 CPI。","拍");break;
            }
            case "history":
            {
                int a=I("累加器初值",3,-128,127),order=Pick("存储的程序",0,"先加 1，再倍增","先倍增，再加 1"),pairs=I("重复次数",2,1,8);
                int x=a;
                Step("装入","同一套加法器与寄存器。倍增用自身相加。",x);
                for(int i=0;i<2*pairs;i++)
                {
                    bool plus=i%2==order;int y=x+(plus?1:x);
                    Step($"PC {H(4*i,2)}",plus?$"ACC ← {x} ＋ 1":$"ACC ← {x} ＋ {x}",y);x=y;
                }
                Confirm(x==a*(1<<pairs)+(2-order)*((1<<pairs)-1));
                Ask("这个教学累加器程序结束后，寄存器里是多少？",x,"连续两步等效于先把旧值乘 2，再加 2 或加 1，取决于存储的操作顺序。");break;
            }
            case "fetch":
            {
                var op=Pick("指令类型",1,"addu","lw","sw");
                int pc=I("PC 的字编号",3072,0,16383),reps=I("顺序指令数",3,1,12);
                int n=0;
                for(int i=0;i<reps;i++)
                {
                    Step("取指 "+(i+1),$"PC = {H(4*(pc+i))} 取 32 位指令",++n);
                    if(op!=0)Step(op==1?"读内存":"写内存","用寄存器与位移形成有效地址",++n);
                    Step("顺序更新","PC ← PC ＋ 4",H(4*(pc+i+1)));
                }
                Confirm(n==reps*(op==0?1:2));
                Ask("若使用一个共享存储端口，合计访问几次？",n,"每条指令都取指。lw 和 sw 各增加一次数据访问。本实验不计缓存、预取及重试。","次");break;
            }
            case "reloc":
            {
                int start=I("原基址",0x3000,0,0xffff,true),offset=I("段内偏移",0x34,0,0xfff,true),dest=I("新基址",0x8000,0,0xffff,true);
                int before=start+offset,after=before+(dest-start);
                Step("预处理","展开宏和头文件，形成翻译单元","源代码");
                Step("编译","把表达式翻译为目标指令","汇编");
                Step("汇编","记录符号的段内偏移",H(offset,4));
                Step("链接",$"原基址 {H(start,4)} ＋ 偏移 {H(offset,4)}",H(before));
                Step("装入","在本教学模型中修正绝对引用，位移 "+(dest-start),H(after));
                Confirm(after==dest+offset);
                Ask("移动映像后，绝对引用应指向哪个字节地址？",after,"段内偏移没有变化。相对寻址和共享库装入需要另行分析。");break;
            }
            case "poly":
            {
                int a=I("a",2,-32,32),b=I("b",7,-32,32),x=I("x",3,-32,32);
                int y=a;Step("装入","ACC ← a",y);Step("第一次乘","ACC ← ACC × x",y*=x);
                Step("累加","ACC ← ACC ＋ b",y+=b);Step("第二次乘","ACC ← ACC × x",y*=x);
                Step("存回","ACC ← ACC − 3",y-=3);
                Confirm(y==a*x*x+b*x-3);
                Ask("多项式 ax² ＋ bx − 3 的最终值是多少？",y,"按照 (ax＋b)x−3 执行，验证时可直接展开平方。");break;
            }
            case "workers":
            {
                int n=I("任务数",11,1,40),k=I("单元数",4,1,16),cost=I("耗时 / 任务",6,1,500),done=0,t=0;
                Step("单单元","假定任务互不依赖，忽略切换开销",n*cost+" ms");
                while(done<n){int busy=Math.Min(k,n-done);t+=cost;done+=busy;
                    Step($"{t-cost} → {t} ms",$"忙 {busy} 个，闲 {k-busy} 个",$"完成 {done}/{n}");}
                Confirm(t==Ceil(n,k)*cost);
                Ask("最早在第几毫秒完成所有任务？",t,"最后一轮任务即使没分满，也要占用一个完整的工作时段。","ms");break;
            }
            case "speed":
            {
                int f=I("可改进占比 %",75,0,100),k=I("局部加速倍数",4,1,64),baseTime=I("旧耗时 / 百毫秒",2,1,100);
                double remain=(100-f)*baseTime,newT=remain+f*(double)baseTime/k;
                Step("串行部分",$"{100-f}% × {baseTime*100} ms",F(remain)+" ms");
                Step("可加速部分",$"{f*baseTime} ÷ {k}",F(newT-remain)+" ms");
                Step("新耗时","两部分相加",F(newT)+" ms");Step("整体加速","原耗时除以新耗时",F(100*baseTime/newT)+" 倍");
                Step("极限","局部耗时趋近于零",f==100?"该模型无有限上界":F(100d/(100-f))+" 倍");
                long ns=(long)Math.Round(newT*1000,MidpointRounding.AwayFromZero);
                Confirm(ns==((long)((100-f)*k+f)*baseTime*2000+k)/(2*k));
                Ask("新耗时折合多少微秒？取最近整数，恰好一半向上取。",ns,"整体节省只来自被改进的部分。单位从毫秒换成微秒要乘 1000。","μs");break;
            }
            case "bus":
            {
                int hold=I("每次等待拍数",2,0,7),transfers=I("请求数",2,1,4),write=Pick("方向",1,"读","写");
                int cycle=0,count=0;
                Step("约定","请求发出即有效，地址与数据保持到被接收","上升沿采样");
                for(int t=0;t<transfers;t++)
                for(int j=0;j<=hold;j++){
                    if(j==hold)count++;
                    Step($"C{++cycle}",$"{(write==1?"写":"读")} {H(0x100+4*t,4)}   valid 1   ready {B(j==hold)}",j==hold?$"接收 {count}":"保持");
                }
                Confirm(count==transfers&&cycle==(hold+1)*transfers);
                Ask("完成所有请求需要几个上升沿？",cycle,"每个请求等候后还要一次有效交接。保持时既不重写存储，也不重复计数。","拍");break;
            }
            case "join":
            {
                int a=I("A",10,0,15),b=I("B",5,0,15),swap=Pick("高四位",0,"来自 A","来自 B");
                int hi=swap==0?a:b,lo=swap==0?b:a,z=(hi<<4)|lo;
                Step("高四位","接到总线 [7:4]",Bits(hi,4));Step("低四位","接到总线 [3:0]",Bits(lo,4));
                Step("拼接","高四位左移 4 位再按位或",Bits(z));Step("回读",$"高 {z>>4}  低 {z&15}",H(z,2));
                Confirm(z/16==hi&&z%16==lo);
                Ask("输出总线的无符号值是多少？",z,"拼接不是把两个输入作数值相加。高半字节的权是 16。");break;
            }
            case "mars":
            {
                int svc=Pick("展示内容",0,"十进制整数","ASCII 字符","十六进制整数"),a=I("参数 $a0",65,32,126);
                int[] v0=[1,11,34];string msg=svc switch{0=>a.ToString(),1=>((char)a).ToString(),_=>H(a)};
                Step("准备参数","$a0 ← "+a,Bits(a));Step("选择服务","输出整数 / 字符 / 十六进制数","1 / 11 / 34");
                Step("模拟输出","syscall 由 MARS 识别为服务",msg);
                int decoded=svc switch{0=>int.Parse(msg),1=>msg[0],_=>Convert.ToInt32(msg[2..],16)};
                Confirm(decoded==a);
                Ask("应写入 $v0 的 MARS 服务号是多少？",v0[svc],"这里用约定表解释服务，未执行 MARS。更换服务能让同一个数按不同方式显示。");break;
            }
            case "pcm":
            case "pixels":
            {
                bool pcm=topic.Model=="pcm";long units,bytes;
                if(pcm){
                    int rate=I("采样率 / Hz",44100,1,384000),depth=8*(1+Pick("量化位数",1,"8","16","24","32")),channels=I("声道数",2,1,8);
                    units=rate;bytes=channels*depth/8;
                    Step("每声道","一秒的采样数",units);Step("每采样帧",$"{channels} 声道 × {depth} 位",bytes+" B");
                    Confirm(units*bytes*8==rate*(long)depth*channels);
                }else{
                    int width=I("宽 / 像素",640,1,8192),height=I("高 / 像素",480,1,8192),n=Pick("格式",1,"灰度 8","RGB 24")==0?1:3;
                    units=height;bytes=width*n;
                    Step("每像素","每通道 8 位",n+" B");Step("每行",$"{width} × {n}",bytes+" B");
                    Confirm(units*bytes==width*(long)height*n);
                }
                Step("总量",$"{units} × {bytes}",units*bytes+" B");
                Ask(pcm?"一秒未压缩 PCM 需要多少字节？":"紧密排列的位图需要多少字节？",units*bytes,"本计算只计样本，不加头部、编码开销或对齐填充。","B");break;
            }
            default:return false;
        }
        return true;
    }
}

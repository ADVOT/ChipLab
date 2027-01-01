namespace ChipLab.Course;
public sealed partial class LabModel
{
    bool Memory()
    {
        switch(topic.Model)
        {
            case "storage":
            {
                int access=I("访问 / ns",80,1,500),recover=I("恢复 / ns",20,0,500),n=I("连续字数",4,1,20);
                int cycle=access+recover,t=0;
                Step("存储周期","两次请求最短间隔",cycle+" ns");
                for(int i=0;i<n;i++){if(i>0)t+=recover;int start=t;t+=access;Step($"第 {i+1} 字",$"从 {start} ns 开始",t+" ns 就绪");}
                Confirm(t==cycle*(n-1)+access);
                Ask("从第一次发起到最后一个字可用，经过多少纳秒？",t,"按单个端口、连续访问和非流水操作推导。最后一次数据可用后无需再等恢复。","ns");break;
            }
            case "ddr":
            {
                int f=I("I/O 时钟 MHz",400,1,4000),width=8<<Pick("总线宽度",3,"8 位","16 位","32 位","64 位","128 位");
                int d=1+Pick("传输",1,"SDR","DDR");
                int rate=f*d,band=rate*width/8;
                Step("传输率",$"每周期 {d} 次传输",rate+" MT/s");Step("每次数据",$"{width} ÷ 8",width/8+" B");
                Step("峰值","连续满带宽，忽略等待和刷新",band+" MB/s");
                Confirm((long)band*8000000==f*1000000L*width*d);
                Ask("峰值带宽为多少十进制 MB/s？",band,"这里的输入是接口时钟，若已知 MT/s 就无需再把传输率翻倍。","MB/s");break;
            }
            case "sram":
            {
                int q=Bit("原值 Q",1),d=Bit("写数据",0),mode=Pick("控制",1,"字线关闭","读","写");
                int value=mode==2?d:q;
                Step("保持",$"Q {q}    Q̅ {1-q}","反馈有效");
                Step("选择",mode==0?"访问管关闭":mode==1?"读出已保存的状态":"按位线输入更新",mode==0?"位线隔离":$"数据 {value}");
                Step("重新读",$"Q {value}    Q̅ {1-value}","互补");
                Confirm(value==((B(mode==2)&d)|(B(mode!=2)&q)));
                precision="理想位单元 · 未建 SRAM 版图";
                Ask("下一次读出 Q 为多少？",value,"读操作按无扰动处理。有没有供电和实际读写裕量属于另外的物理问题。");break;
            }
            case "dram":
            {
                int v=Bit("原值",1),factor=I("位线电容 / 单元电容",9,1,63),restore=Pick("读后恢复",1,"不恢复","恢复");
                double level=(1000d*v+factor*500)/(factor+1),difference=level-500;
                int got=B(difference>0);double last=restore==1?1000*got:level;
                Step("预充电",$"位线 500 mV，存储节点 {v*1000} mV",$"容比 {factor} : 1");
                Step("电荷分享",$"({v*1000} ＋ {factor} × 500) ÷ {factor+1}",F(level)+" mV");
                Step("感应前偏移","与 500 mV 比较",F(difference)+" mV");Step("读后节点","理想开关与线性电容",F(last)+" mV");
                Confirm(Math.Abs(level*(factor+1)-500*factor-1000*v)<1e-6&&got==v);
                precision="理想电容 · 假设供电 1 V";
                Ask("按电荷分享计算，感应前共享电压向下取整为多少毫伏？",(long)Math.Floor(level),"这是教学假设下的共享电压，恢复在感应之后发生。","mV");break;
            }
            case "rom":
            {
                int previous=I("初始位图",0x5a,0,255,true),target=I("目标位图",0xa5,0,255,true);
                int kind=Pick("类型",1,"掩膜 ROM","单向 PROM","允许擦除后重写");
                int start=kind==2?255:previous,final=kind==0?previous:start&target;
                Step("旧位图",Bits(previous),H(previous,2));
                Step("编程前",kind==2?"擦为全 1":"原样保持",Bits(start));
                Step("尝试写入","目标 "+Bits(target),Bits(final));Step("比较","实际位图与目标异或",Bits(final^target));
                Confirm((final==target)==(kind switch{0=>previous==target,1=>(target&~previous)==0,_=>true}));
                Ask("按当前器件规则操作后，低八位数值是多少？",final,"约定单向编程允许把每个 1 改成 0，已经是 0 的位只能保持。");break;
            }
            case "matrix":
            {
                int word=I("字地址",0xa39,0,4095,true),col=I("列位数",6,2,10),mux=Pick("送地址方式",1,"独立管脚","行列复用");
                int row=12-col,lines=Math.Max(col,row),x=word>>col,y=word&((1<<col)-1);
                Step("阵列",$"行 {1<<row} × 列 {1<<col}，每字 4 位","4096 字");
                Step("行选择",Bits(x,row),x);Step("列选择",Bits(y,col),y);
                Step("地址管脚",$"独立 12，复用 {lines}",mux==1?"分时":"同时");
                Confirm((x<<col)+y==word&&(1<<row)*(1<<col)==4096);
                Ask("所选方式至少需要多少根地址管脚？不计选通和数据。",mux==1?lines:12,"矩阵切分不改变逻辑地址位数。分时复用的同一组地址线按两次中较宽者设计。","根");break;
            }
            case "expand":
            {
                int banks=1<<Pick("目标字数",2,"4K","8K","16K","32K","64K"),width=4<<Pick("目标字宽",1,"4 位","8 位","16 位","32 位");
                int lane=width/4,count=banks*lane;int address=I("待查字编号",5999,0,65535);
                int xi=address%(banks*4096);
                Step("位扩展",$"每片 4 位，目标 {width} 位",$"同组 {lane} 片");
                Step("字扩展",$"深度 {banks*4}K ÷ 4K",banks+" 组");
                Step("片选",$"例地址取模后 {xi}，组 {xi/4096}",$"片内 {xi%4096}");
                Confirm(count*4096*4==banks*4096*width&&xi<4096*banks);
                Ask("用 4K×4 芯片实现目标容量需要几片？",count,"同组芯片共同承担数据宽度，不同组共享数据线并由高位片选。","片");break;
            }
            case "select":
            {
                int x=I("字节地址",0x2a12,0,65535,true);
                int partial=Pick("片选",0,"完整高四位","漏译最高位");
                int code=I("片选码",2,0,7);
                int high=partial==0?15:7;
                bool IsSelected(int a)=>(a>>12&high)==code;
                int count=0;
                foreach(int p in new[]{x,x^0x8000}){
                    int en=B(IsSelected(p));count+=en;
                    Step(H(p,4),$"译码值 {p>>12&high}    片内 {H(p&4095,3)}",en==1?"选中":"未选");
                }
                Confirm(count==((x>>12&7)==code?1+partial:0));
                Ask("这两个地址里，有几个选中了所给 4 KiB 芯片？",count,"实验把最高地址位翻转一次。漏译这一位时两者共享片内偏移及片选条件。","个");break;
            }
            case "refresh":
            {
                int n=1<<I("行数的指数",7,4,14),window=I("刷新窗口 / ms",2,1,64)*1000000,per=I("单次刷新 / ns",100,1,500);
                int total=n*per,interval=window/n;
                Step("约束",$"{n} 行，窗口 {window} ns",window>=total?"可排入":"时间不足");
                Step("集中刷新","行数 × 单行时间",$"死区 {total} ns");
                Step("分散刷新","假定一次等长访问后跟一次刷新",$"每轮 {2*per} ns");
                Step("异步刷新",$"{window} ÷ {n}",F((double)window/n)+" ns");
                Confirm((long)interval*n<=window&&((long)interval+1)*n>window&&(interval>=per)==(total<=window));
                Ask("每行刷新起点均匀分摊时，理论最大间隔向下取整是多少纳秒？",interval,"若间隔小于一次刷新所需时间，单端口无法满足给定参数，仍可算出理论上限。","ns");break;
            }
            case "bank":
            {
                int block=I("块号",13,0,255),off=I("块内字号",2,0,3),data=I("写入值",123,1,65535);
                int address=block*16+off*4;
                var c=Execute(Mode.Single,$"ori $t0,$zero,{data}\nsw $t0,{address}($zero)\nlw $t2,{address}($zero)");
                int bank=address>>2&3,row=address>>2;
                Step("主存接线",$"低 12 位 {Bits(address,12)}    库 {bank}","行 "+row);
                Step("回读",$"库 {bank}   行 {row}","数据 "+c.F.RamWord((uint)address));
                Confirm(bank==off&&c.F.RamWord((uint)address)==data&&c.F.Gpr(10)==data);
                Ask("提供这个字的主存库号是多少？从 0 开始。",bank,"原接线使用十位字地址做行选择，另以最低两位选库。不能直接把行号换成紧凑阵列的行号。");break;
            }
            default:return false;
        }
        return true;
    }
}

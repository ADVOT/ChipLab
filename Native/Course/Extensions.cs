namespace ChipLab.Course;
public sealed partial class LabModel
{
    bool Extensions()
    {
        switch(topic.Model)
        {
            case "symbols":
            {
                int choice=Pick("可见强定义",1,"无","仅 B","B 与 C"),off=I("段内符号偏移",20,0,255),baseAddr=I("B 的段基址",4096,0,65535,true);
                Step("A.o","未解析的外部引用","extern f");
                Step("B.o",choice!=0?"定义 f":"无对应符号",choice!=0?H(baseAddr+off):"—");
                Step("C.o",choice==2?"也定义 f":"无对应符号",choice==2?H(baseAddr+4096+off):"—");
                Step("链接","仅考虑同名可见的强定义",new[]{"引用未定义","引用被解析","重复定义"}[choice]);
                int defs=B(choice>0)+B(choice>1);Confirm(defs==choice);
                Ask("若能解析，请填写 f 的地址，否则填 −1。",choice==1?baseAddr+off:-1,"没有考虑弱符号、动态作用域或库扫描顺序。");break;
            }
            case "dynamic":
            {
                int kind=Pick("绑定",2,"已静态解析","装入时","首次调用"),n=I("调用次数",3,0,100),cost=I("解析成本 / μs",40,1,200);
                int init=kind==1?cost:0,first=n==0?0:5+(kind==2?cost:0),other=Math.Max(n-1,0)*5;
                Step("前提","函数每次运行 5 μs，静态准备已完成","同一符号");
                Step("初始化","装入时绑定发生在这里",init+" μs");
                Step("首次执行","延迟绑定至多解析一次",first+" μs");Step("其余调用","复用已解析地址",other+" μs");
                Confirm(init+first+other==5*n+(kind==1||kind==2&&n>0?cost:0));
                Ask("初始化和调用共占多少微秒？",init+first+other,"未调用的函数在本例的延迟绑定方式下不需要解析，实际开销还取决于运行环境。","μs");break;
            }
            case "io":
            {
                int n=I("传输字数",16,1,1024),gap=I("设备等待 / 字",25,1,200),mode=Pick("方式",1,"连续轮询","逐字中断","整块 DMA");
                int[] t=[(gap+1)*n,5*n,8+4];
                Step("假设","轮询每字忙等后搬运 1 拍","不计争用");
                Step("轮询",$"{n} × ({gap} ＋ 1)",t[0]+" 拍");
                Step("逐字中断","每字进入和退出共 4 拍，搬运 1 拍",t[1]+" 拍");
                Step("整块 DMA","启动 8 拍，完成一次通知 4 拍",t[2]+" 拍");
                Confirm(t[0]-n==gap*n&&t[1]==4*n+n&&t[2]==12);
                Ask("按所选假设，CPU 被占用的拍数是多少？",t[mode],"这里求处理器开销。设备等待若可与其他程序重叠，就不作为 CPU 忙等。","拍");break;
            }
            case "arbiter":
            {
                int req=I("持续请求位图",11,1,15),pos=I("轮转起点",1,0,3),rr=Pick("策略",1,"低编号优先","轮转");
                int seen=0,last=0;
                for(int i=0;i<8;i++){
                    int start=rr==1?pos:0;
                    int win=Enumerable.Range(0,4).Select(k=>(k+start)%4).First(j=>(req>>j&1)!=0);
                    int grant=1<<win;seen|=grant;last=win;pos=(win+1)%4;
                    Step($"轮 {i+1}",$"从 {start} 起    获准 {Bits(grant,4)}","设备 "+win);
                    Confirm((grant&req)==grant&&(grant&(grant-1))==0);
                }
                Confirm(rr==0?seen==(req&-req):seen==req);
                Ask("第八轮获准的设备编号是多少？",last,"四个设备从 0 编号，轮转在刚获准设备的下一位继续。固定优先级可能让其他设备一直等待。");break;
            }
            case "channel":
            {
                int a=I("段 A 字数",12,1,64),b=I("段 B 字数",9,1,64),last=Pick("通知",1,"分段","整批");
                int pc=0x1000,notifications=0;
                foreach(int n in new[]{a,b}){
                    int end=pc+n*4;
                    Step("传输 "+n+" 字",$"{H(pc,4)} 至 {H(end-1,4)}","下一地址 "+H(end,4));pc=end;
                    if(last==0)notifications++;
                }
                if(last==1)notifications++;
                Step("完成","向 CPU 报告",notifications+" 次");
                Confirm(pc==0x1000+4*(a+b)&&notifications==2-last);
                Ask("从 0x1000 开始，结束后的下一个字节地址是多少？",pc,"描述符给出字数，地址按字节推进。通知方式不改变数据的长度。");break;
            }
            case "addressflow":
            {
                uint va=Word("虚拟地址",0x1204);int frame=I("页框",3,0,15),asid=I("ASID",4);
                uint vpn=va>>8,tlb=vpn&3,offset=va&255,pa=(uint)frame*256+offset,cache=pa>>4&3,tag=pa>>6;
                Step("虚拟地址",$"VPN {H(vpn,1)}    ASID {asid}","偏移 "+offset);
                Step("查 DTLB",$"VPN 低两位 {Bits(tlb,2)}",$"组 {tlb}");
                Step("命中假设","可读写且 ASID 匹配，页框 "+frame,H(pa,3));
                Step("查 Cache",$"标记 {tag}    组 {cache}    偏移 {pa&15}",Bits(pa,12));
                Confirm((va&255)==(pa&255)&&pa==tag*64+cache*16+(va&15)&&tlb==va/256%4);
                Ask("按当前物理地址，Cache 的组号是多少？",cache,"页内偏移不变。Cache 使用 PA[5:4]，DTLB 使用 VA[9:8]。");break;
            }
            default:return false;
        }
        if(topic.Model!="addressflow")precision="大纲拓展 · 课程计算模型";
        return true;
    }
}

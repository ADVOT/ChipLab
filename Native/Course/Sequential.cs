using System.Numerics;

namespace ChipLab.Course;
public sealed partial class LabModel
{
    bool Sequential()
    {
        switch(topic.Model)
        {
            case "rs":
            {
                int s=Bit("S",1),r=Bit("R",0),g=Bit("门控",1);
                int u=s&g,w=r&g,stable=0;
                Step("门控后","外部输入分别与使能相与",$"S {u}    R {w}");
                for(int q=0;q<2;q++)for(int n=0;n<2;n++)
                {
                    bool ok=q==1-(w|n)&&n==1-(u|q);
                    if(ok&&q!=n)stable++;
                    Step($"Q {q}    Q̅ {n}","把两个输出代回交叉 NOR 方程",!ok?"不自洽":q==n?"禁用组合":"稳定有效");
                }
                Confirm(stable==2-u-w);
                Ask("与当前输入相容的有效互补稳态有几个？",stable,"保持时有两个可能的互补稳态，历史决定选哪一个。禁用组合可以两端均为零，但不算有效互补态。","个");break;
            }
            case "latch":
            {
                int a=I("沿前 D",6,0,15),b=I("高电平期间 D",9,0,15);
                int mode=Pick("控制",0,"允许并行装入","保持","复位为零");
                int q=mode==0?a:mode==1?3:0,l=q;
                Step("初值","锁存器和触发器均已保存 0011","3 / 3");
                Step("上升沿","本例同步复位优先，其次装载",$"锁存 {l}    触发 {q}");
                if(mode==0)l=b;
                Step("保持高电平",$"D 改成 {Bits(b,4)}",$"锁存 {l}    触发 {q}");
                Step("下降沿后","两路都保持",$"锁存 {l}    触发 {q}");
                Confirm(q==(mode==0?a:mode==1?3:0)&&((q!=l)==(mode==0&&a!=b)));
                Ask("高电平结束时，上升沿触发寄存器中的四位数是多少？",q,"约定输入在采样沿附近满足建立和保持时间。只有透明的锁存器继续跟随 D。");break;
            }
            case "jk":
            {
                int j=Bit("J",1),k=Bit("K",1),x=Bit("Q 初态",0),first=0;
                for(int i=1;i<=4;i++){
                    int next=j&(1-x)|(1-k)&x;
                    Step("沿 "+i,$"旧 Q {x}    J·¬Q {j&(1-x)}    ¬K·Q {(1-k)&x}",next);
                    Confirm(next==((j*2+k) switch{0=>x,1=>0,2=>1,_=>1-x}));
                    x=next;if(i==1)first=x;
                }
                Ask("第一次有效沿之后，Q 是多少？",first,"J 和 K 同为 1 时只能在触发沿翻转一次。");break;
            }
            case "lights":
            {
                int a=I("东西绿灯 / 拍",4,1,12),b=I("南北绿灯 / 拍",3,1,12),safe=I("每段全红 / 拍",1,1,5);
                string[] left=["绿","黄","红","红","红","红"],right=["红","红","红","绿","黄","红"];
                int[] len=[a,1,safe,b,1,safe];int t=0;
                for(int s=0;s<len.Length;s++)
                {
                    Step($"S{s} · {len[s]} 拍",$"东西 {left[s]}    南北 {right[s]}",$"第 {t+len[s]} 拍后 → S{(s+1)%6}");
                    t+=len[s];Confirm(left[s]=="红"||right[s]=="红");
                }
                Confirm(t==a+b+2+2*safe);
                Ask("从东西绿灯开始，到再次进入这个状态要经过几拍？",t,"每个方向有一次黄灯和一次全红过渡。这是状态机教学用例。","拍");break;
            }
            case "encoding":
            {
                int x=I("当前状态",3,0,7),style=Pick("状态编码",1,"二进制","格雷码","独热"),next=(x+1)%8,ans=0;
                for(int i=0;i<3;i++){
                    int Encode(int v)=>i==0?v:i==1?v^(v>>1):1<<v;
                    int width=i==2?8:3,from=Encode(x),to=Encode(next);
                    int diff=BitOperations.PopCount((uint)(from^to));
                    Step(new[]{"二进制","格雷码","独热"}[i],$"{Bits(from,width)} → {Bits(to,width)}",$"{diff} 位变化");
                    if(i==style)ans=diff;
                    Confirm(Enumerable.Range(0,8).Select(Encode).Distinct().Count()==8&&(i==0||diff==i));
                }
                Ask("选中编码下，走到下一个状态会翻转几位？",ans,"比较相邻编码的汉明距离。这里从状态 7 再回到状态 0。","位");break;
            }
            case "detector":
            {
                int input=I("输入字节，高位先行",0xdd,0,255,true);
                int initial=Pick("先前的前缀",0,"空","1","11","110");
                bool moore=topic.Id=="moore";
                string pattern="1101",stream=pattern[..initial]+Bits(input);
                int state=initial,observed=0;
                int[,] transition={{0,1},{0,2},{3,2},{0,4},{0,2}};
                for(int i=7;i>=0;i--){
                    int bit=input>>i&1,old=state,ns=transition[state,bit];
                    int output=B(ns==4);observed+=output;
                    state=moore||ns<4?ns:1;
                    Step("沿 "+(8-i),$"S{old} ＋ {bit} → S{state}",(moore?"沿后 ":"沿前 ")+output);
                    int length=initial+8-i;
                    Confirm(output==B(length>=4&&stream[(length-4)..length]==pattern));
                }
                Step("复核","按窗口结尾逐位扫描 "+stream,observed+" 次");
                Ask("这八个新输入中一共检测到几次 1101？",observed,"允许重叠。沿前 Mealy 与沿后 Moore 采用不同观察时刻，不能仅看一列拍号判断快慢。","次");break;
            }
            case "shift":
            {
                int init=I("初始字",6,0,15),serial=I("移入串，高位先行",11,0,15),reverse=Pick("方向",0,"左移","右移");
                int reg=init,exit=0;
                for(int i=3;i>=0;i--){
                    int bit=serial>>i&1,drop=reverse==0?reg>>3:reg&1;
                    string old=Bits(reg,4);exit=(exit<<1)|drop;
                    reg=reverse==0?((reg<<1)|bit)&15:(reg>>1)|(bit<<3);
                    Step("移入 "+bit,$"{old} → {Bits(reg,4)}","移出 "+drop);
                }
                int Rev(int v)=>Convert.ToInt32(new string(Bits(v,4).Reverse().ToArray()),2);
                Confirm(reg==(reverse==0?serial:Rev(serial))&&exit==(reverse==0?init:Rev(init)));
                Ask("四个移位沿过后，寄存器数值是多少？",reg,"按定义左移把串行输入送到最低位。右移则送入最高位，输入顺序会在寄存器中反转。");break;
            }
            case "counter":
            {
                int x=I("原状态",7,0,15),n=I("有效沿数",1,1,16),current=x;
                for(int t=0;t<n;t++){
                    int flips=0;
                    for(int i=0;i<4;i++){int mask=(1<<i)-1;if((current&mask)==mask)flips|=1<<i;}
                    int next=current^flips;
                    Step("沿 "+(t+1),$"{Bits(current,4)} 异或 {Bits(flips,4)}",Bits(next,4));current=next;
                    Confirm(next==((x+t+1)&15));
                }
                if(n==1)Step("同时采样","翻转条件只依赖采样前的值",current);
                Ask("所选边沿数过后，四位计数器按无符号读是多少？",current,"最低位每拍翻转，其余位只在低位全 1 时翻转。");break;
            }
            case "ripple":
            {
                int x=I("原状态",7,0,15),down=Pick("方向",0,"加一","减一"),delay=I("一级延迟 / ps",25,1,1000);
                int q=x,steps=0;
                Step("0 ps","尚未开始传播",Bits(q,4));
                for(int i=0;i<4;i++){
                    int old=q>>i&1;q^=1<<i;steps++;
                    bool cascade=old!=down&&i<3;
                    Step(steps*delay+" ps",$"Q{i} 翻转"+(cascade?"，继续":"，稳定"),Bits(q,4));
                    if(!cascade)break;
                }
                precision="逐级固定延迟模型";
                Confirm(q==((x+(down==1?-1:1))&15));
                Ask("按每级相等的固定延迟，多少皮秒后稳定？",steps*delay,"只计发生翻转的位，超过四位的进借位不再连接下一级。","ps");break;
            }
            case "mod":
            case "preset":
            {
                int m=I("模数 M",10,2,16);
                bool pre=topic.Model=="preset";int scheme=pre?Pick("同步预置",0,"输出 C 预置","输出 Q 预置"):0;
                int cascade=pre?1:I("级联个数",2,1,3);
                int lo=pre&&scheme==0?16-m:0,hi=lo+m-1,count=0;
                for(int i=lo;i<=hi;i++){
                    int nx=i<hi?i+1:lo;count++;
                    Step(Bits(i,4),i<hi?"正常加一":pre?"下一沿预置":m<16?$"短暂出现 {Bits(m,4)} 后清零":"自然回绕",Bits(nx,4));
                }
                int total=1;for(int i=0;i<cascade;i++)total*=count;
                Confirm(hi<16&&count==m&&total==(int)Math.Pow(m,cascade));
                Ask(pre?"计数器请求装载前的最后一个稳定码是多少？":"相同计数器级联后，总模数是多少？",pre?hi:total,
                    pre?"输出 C 到达终点 15 时预置，输出 Q 在 M−1 请求下一沿回零。":"每一级进位一次才推动更高一级。零延迟模型没有验证清零脉宽。");break;
            }
            case "setup":
            {
                int period=I("周期 / ps",500,100,2000),skew=I("捕获时钟晚到 / ps",20,-200,200),path=I("组合最长 / ps",380,50,1000);
                int latest=50+path,earliest=20+30,required=period+skew-45,hold=skew+15;
                int a=required-latest,b=earliest-hold;
                Step("前提","发射 tCQ 最短 20、最长 50，组合最短 30","单位 ps");
                Step("最晚数据",$"50 ＋ {path}",latest);
                Step("建立要求",$"下一捕获沿 {period+skew} − 45",required);
                Step("最早数据","20 ＋ 30",earliest);Step("保持要求",$"本次捕获沿 {skew} ＋ 15",hold);
                Step("两项裕量",$"建立 {a} ps    保持 {b} ps",Math.Min(a,b)<0?"有违规":"满足");
                Confirm(a==period-(50+path+45-skew)&&b==35-skew);
                precision="假设路径 · 最大与最小延迟";
                Ask("这条假设路径的保持裕量是多少皮秒？",b,"保持裕量等于最早数据到达时刻减去捕获沿及保持要求。它与下一拍周期无关。","ps");break;
            }
            default:return false;
        }
        return true;
    }
}

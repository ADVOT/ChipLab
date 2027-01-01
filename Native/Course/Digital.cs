using System.Numerics;

namespace ChipLab.Course;
public sealed partial class LabModel
{
    bool Digital()
    {
        switch(topic.Model)
        {
            case "truth":
            {
                int a=Bit("A",1),b=Bit("B",1);
                for(int i=0;i<4;i++){
                    int u=i>>1,v=i&1;
                    Step((u==a&&v==b?"→ ":"")+Bits(i,2),$"¬A {1-u}   与 {u&v}   或 {u|v}   异或 {u^v}",$"与非 {1-(u&v)}");
                    Confirm((1-(u&v))==((1-u)|(1-v)));
                }
                Ask("选中输入的 NAND 输出是多少？",1-(a&b),"只有两个输入均为 1 时，串联的下拉支路才完整导通。");break;
            }
            case "demorgan":
            case "absorb":
            {
                bool inv=topic.Model=="demorgan";
                int pick=I("输入编号 ABC",inv?0:6,0,7),drop=inv?0:Pick("删去的项",0,"BC","AB");
                int changes=0,expected=0;
                for(int i=0;i<8;i++){
                    int a=i>>2,b=i>>1&1,c=i&1;
                    int original=inv?1-(a|b&c):(a&b)|((1-a)&c)|(b&c);
                    int alt=inv?(1-a)&((1-b)|(1-c)):((1-a)&c)|(drop==0?a&b:b&c);
                    int dual=a&(b|c);
                    Step((pick==i?"→ ":"")+Bits(i,3),$"原式 {original}    变换后 {alt}",inv?$"对偶 {dual}":original==alt?"一致":"不同");
                    if(original!=alt)changes++;
                    if(i==pick)expected=inv?dual:alt;
                }
                Confirm(changes==(inv||drop==0?0:1));
                if(inv)Ask("选中一行的对偶式 A(B＋C) 输出是多少？",expected,"求对偶和把整个原式取反是两种操作。本表另将取反后的两种写法逐行比较。");
                else Ask("删去指定项后，有几行稳态输出不同？",changes,"改变一行就足以否定等价。稳态等价也不能证明传播过程中没有毛刺。","行");break;
            }
            case "canon":
            case "mux":
            {
                int mask=I("真值掩码",0x96,0,255,true),sel=I("行号 ABC",5,0,7),en=topic.Model=="mux"?1-Bit("禁止端 STN",0):1;
                int zeroCount=0,oneCount=0,sop=0,pos=1,nandAnd=1;
                for(int i=0;i<8;i++)
                {
                    int f=mask>>i&1,x=B(i==sel);
                    if(f==1){sop|=x;oneCount++;nandAnd&=1-x;}
                    else{pos&=1-x;zeroCount++;}
                    Step((x==1?"→ ":"")+Bits(i,3),$"m{i} = {x}    M{i} = {1-x}    低有效 Y{i} = {1-x}",f==1?$"取 m{i}":$"取 M{i}");
                }
                int selected=mask>>sel&1;
                Step("互查",$"最小项之和 {sop}    最大项之积 {pos}",$"与非 {1-nandAnd}");
                if(topic.Model=="mux")Step("74151","同相 Y 和反相 W",$"Y {selected*en}    W {1-selected*en}");
                Confirm(oneCount+zeroCount==8&&sop==pos&&sop==selected&&1-nandAnd==selected);
                Ask(topic.Model=="mux"?"同相端 Y 的输出为多少？":topic.Id=="maxterm"?"写成标准或与式需要几个最大项？":"选中行的函数值为多少？",
                    topic.Id=="maxterm"?zeroCount:selected*en,
                    "掩码最低位对应输入 000。最小项取所有 1 行，最大项取所有 0 行。空的或为 0，空的与为 1。");break;
            }
            case "pump":
            {
                int index=I("传感器 ABC",6,0,7),off=Pick("非法输入",0,"化简式","全部关闭");
                int chosen=0;
                for(int i=0;i<8;i++){
                    int a=i>>2,b=i>>1&1,c=i&1;bool ok=a>=b&&b>=c;
                    int ms=(a&(1-b))|c,ml=b;
                    int pair=ok||off==0?ms+2*ml:0;
                    if(i==index)chosen=pair;
                    Step((i==index?"→ ":"")+Bits(i,3),ok?"可出现":"无关项",$"小泵 {pair&1}    大泵 {pair>>1}");
                    if(ok)Confirm(pair==Array.IndexOf(new[]{0,4,6,7},i));
                }
                Ask("选中一行按当前实现，大泵×2＋小泵等于多少？",chosen,"一组可行化简是小泵 A·¬B＋C，大泵 B。只在课件给定的四种合法输入上约束真值。");break;
            }
            case "bcd":
            {
                int n=I("四位车牌末码",11,0,15),day=Pick("日期",1,"偶数日","奇数日"),strict=Pick("策略",1,"容许伪码","拒绝伪码");
                int eq=B((n&1)==day),valid=B(n<=9);
                Step("输入",Bits(n,4),valid==1?"合法":"伪码");Step("奇偶同或",$"最低位 {n&1}，日期位 {day}",eq);
                Step("有效性","最高位为 1 且中间两位任一为 1 时拒绝",valid);
                Confirm(valid==1-((n>>3)&((n>>2|n>>1)&1))&&eq==1-((n^day)&1));
                Ask("按所选策略，此时允许通行吗？允许为 1。",strict==1?valid*eq:eq,"先判断奇偶，再决定是否把伪码有效性作为附加条件。");break;
            }
            case "fulladd":
            case "ahead":
            {
                int width=topic.Model=="ahead"?4:1,mask=(1<<width)-1;
                int a=I("A",mask,0,mask),b=I("B",1,0,mask),cin=Bit("Cin",0),sum=0,c=cin;
                for(int i=0;i<width;i++)
                {
                    int g=(a&b)>>i&1,p=(a^b)>>i&1;
                    int fast=0,chain=1;
                    for(int j=i;j>=0;j--){fast|=chain&((a&b)>>j);chain&=(a^b)>>j;}
                    fast|=chain&cin;
                    int part=p^c;
                    Step($"位 {i}",$"G {g}    P {p}    Cin {c}    S {part}",$"第二进位 {p&c}");
                    int old=c;c=g|(p&c);
                    Step("进位核对",$"递推 {c}    展开 {fast}",$"C{i+1} = {c}");
                    Confirm(c==fast&&part+2*c==((a>>i)&1)+((b>>i)&1)+old);sum|=part<<i;
                }
                int result=(c<<width)|sum;
                Confirm(result==a+b+cin);
                Ask("将进位和所有和位连起来，按无符号数读是多少？",result,"先行进位与行波进位的稳态结果相同。展开式使用每一位的生成、传播和最初的 Cin。");break;
            }
            case "multiply":
            {
                int a=I("被乘数",15,0,15),b=I("乘数",9,0,15),total=0;
                for(int i=0;i<4;i++){
                    int partial=(b>>i&1)*a<<i;total+=partial;
                    Step($"行 {i}",$"移位后 {Bits(partial,8)}",$"累计 {total}");
                }
                Confirm(total==a*b);Ask("八位部分积之和是多少？",total,"这里把阵列的各行按位权列出，逐行展示不代表物理阵列需要四拍。");break;
            }
            case "divide":
            {
                int a=I("被除数",217),d=I("除数",11,1,255),r=0,q=0;
                for(int i=7;i>=0;i--){
                    int x=(r<<1)|(a>>i&1);bool sub=x>=d;
                    r=sub?x-d:x;q=(q<<1)|B(sub);
                    Step($"移入位 {i}",$"{x} − {d} → "+(sub?"保留":"恢复"),$"商 {q}    余 {r}");
                    Confirm(r<d&&(a>>i)==q*d+r);
                }
                Ask("最终余数是多少？",r,"每一步都保持已读前缀等于部分商乘除数再加当前余数。");break;
            }
            case "compare":
            {
                int a=I("A",137),b=I("B",100),mode=Pick("解释",1,"无符号","补码");
                int x=a^(mode<<7),y=b^(mode<<7),hi=(x>>4).CompareTo(y>>4),lo=(x&15).CompareTo(y&15);
                Step("比较码",mode==1?"翻转两数符号位":"保留原位串",$"{Bits(x)} / {Bits(y)}");
                Step("比较高四位",$"{x>>4} 与 {y>>4}",hi);Step("比较低四位",$"{x&15} 与 {y&15}",hi==0?lo.ToString():"忽略");
                int answer=hi==0?lo:hi;
                Confirm(answer==Math.Sign(mode==0?a-b:(sbyte)a-(sbyte)b));
                Ask("A 与 B 的大小关系是多少？小于填 −1，等于填 0，大于填 1。",answer,"高位不同就能决定顺序。翻转符号位把补码的有序区间平移到无符号区间。");break;
            }
            case "alu":
            {
                uint a=Word("A",0x80000000),b=Word("B",1);int op=Pick("运算",4,"与","或","加","减","有符号小于");
                uint diff=unchecked(a-b);uint overflow=((a^b)&(a^diff))>>31,sign=diff>>31,less=sign^overflow;
                uint z=op switch{0=>a&b,1=>a|b,2=>unchecked(a+b),3=>diff,_=>less};
                Step("减法候选",$"{H(a)} − {H(b)}",H(diff));
                Step("比较校正",$"符号 {sign} ⊕ 溢出 {overflow}",less);
                Step("选择","只将选中功能送给输出",H(z));Step("有符号解释","按 32 位补码读回",(int)z);
                Confirm(less==B((int)a<(int)b)&&Signed(z,32)==(int)z);
                Ask("选中功能的 32 位输出按无符号数读是多少？",z,"支持输入十六进制。表内同时给出未被选中的候选，不能据此推断网线发生了翻转。");break;
            }
            case "encoder":
            {
                int x=I("请求位图",topic.Id=="priority"?164:32,0,255,true),top=Pick("优先序",0,"高编号先","低编号先");
                int lines=BitOperations.PopCount((uint)x),win=-1,plain=0;
                for(int k=0;k<8;k++){
                    int i=top==0?7-k:k;
                    if((x&(1<<i))==0)continue;
                    plain|=i;if(win<0)win=i;
                    Step($"请求 {i}",Bits(i,3),i==win?"获选":"被遮蔽");
                }
                Step("普通编码","将有效线编号逐位或",lines==1?Bits(plain,3):$"无效 · {Bits(plain,3)}");
                Step("优先编码","同时给出 valid",win<0?"valid 0":$"valid 1   {Bits(win,3)}");
                Confirm(win==(x==0?-1:top==0?BitOperations.Log2((uint)x):BitOperations.TrailingZeroCount((uint)x)));
                bool pr=topic.Id=="priority";
                Ask(pr?"优先编码获选编号是多少？没有请求填 −1。":"普通编码结果是否有定义？有效填 1，其余填 0。",pr?win:B(lines==1),"普通编码要求单一输入有效。优先编码先决出一位，再做编号。");break;
            }
            case "decimal":
            {
                int x=I("十进制输入",9,0,9),v=0;
                for(int n=3;n>=0;n--){int weight=1<<n;int b=B(((1<<x)&Enumerable.Range(0,10).Where(i=>(i&weight)!=0).Sum(i=>1<<i))!=0);
                    v+=b*weight;Step("位权 "+weight,$"第 {x} 路贡献 {b}",v);}
                Confirm(v==x);Ask("输出 BCD 码字中有几个 1？",BitOperations.PopCount((uint)v),"输入只有一根有效线，但该编号的 8421 表示可以置多个输出位。","位");break;
            }
            case "decoder":
            {
                int x=I("地址",3,0,7),g=I("使能 G1 G2A# G2B#",4,0,7);
                bool enable=g==4;int y=255;
                Step("使能判定",Bits(g,3),enable?"译码有效":"全部无效");
                for(int i=0;i<8;i++){if(i==x&&enable)y^=1<<i;Step("Y"+i,$"编号 {i} 与 {x} 比较",(y>>i)&1);}
                Confirm(y==(enable?255-(1<<x):255));
                Ask("Y7 到 Y0 组成的八位字按无符号读是多少？",y,"先看三个使能是否恰为 100，再让被选中的低有效输出变为零。");break;
            }
            case "display":
            {
                int n=I("BCD",8,0,15),inv=Pick("极性",0,"高有效","低有效");
                string[] segments=["abcdef","bc","abdeg","abcdg","bcfg","acdfg","acdefg","abc","abcdefg","abcdfg"];
                string which=n<10?segments[n]:"";int code=0;
                for(int k=0;k<7;k++){
                    char label=(char)('a'+k);int on=B(which.Contains(label));
                    int level=on^inv;code|=level<<k;
                    Step($"段 {label}",on==1?"点亮":"熄灭",level);
                }
                Step("驱动输出","位序 gfedcba",Bits(code,7));
                Confirm(BitOperations.PopCount((uint)(code^(inv*127)))==(n>=10?0:new[]{6,2,5,5,4,5,6,3,7,6}[n]));
                Ask("七段驱动字中有多少个高电平？",BitOperations.PopCount((uint)code),"点亮数与高电平数只有在高有效时一致。低有效时取七段的补数。","个");break;
            }
            case "glitch":
            {
                int fall=I("AB 下降 / ps",60,1,500),rise=I("¬AC 上升 / ps",170,1,500),guard=Pick("共识项",0,"移除 BC","保留 BC");
                Step("初态","A=1，B=C=1","输出 1");
                int low=0,last=0,value=1;
                foreach(int t in new[]{fall,rise}.Distinct().Order()){
                    if(value==0)low+=t-last;
                    int u=B(t<fall),v=B(t>=rise);value=u|v|guard;last=t;
                    Step(t+" ps",$"AB {u}    ¬AC {v}    保底 {guard}","输出 "+value);
                }
                Confirm(value==1&&low==(guard==1?0:Math.Max(rise-fall,0)));
                precision="理想传输延迟 · 无惯性过滤";
                Ask("两路合并后，低脉冲有多宽？",low,"AB 先落而 ¬AC 尚未升起才会出现低电平。BC 恒为 1 时可以覆盖空窗。","ps");break;
            }
            default:return false;
        }
        return true;
    }
}

using System.Text;
using System.Numerics;

namespace ChipLab.Course;
public sealed partial class LabModel
{
    bool Numbers()
    {
        switch(topic.Model)
        {
            case "wrap":
            {
                int a=I("输入位串",topic.Id=="limit"?0:127),b=I("增量",topic.Id=="limit"?-1:1,-255,255);
                int math=a+b,lo=math&255,sv=(sbyte)lo;
                Step("输入",$"位串 {Bits(a)}，无符号 {a}",$"补码 {(sbyte)a}");
                Step("数学运算",$"{a} ＋ ({b})",math);
                Step("低八位","保留模 256 的余数",Bits(lo));
                Step("两种解释",$"无符号 {lo}",$"补码 {sv}");
                Confirm(((math%256)+256)%256==lo&&sv==Signed(lo,8));
                bool signed=topic.Id=="signed";
                Ask(signed?"低八位按补码解释是多少？":"结果按八位无符号数解释是多少？",signed?sv:lo,
                    "无符号值取 0 到 255 之间的代表。若最高位为 1，补码再减去 256。");break;
            }
            case "radix":
            {
                int x=I("非负整数",213,0,65535),r=1<<new[]{1,3,4}[Pick("目标进制",2,"二","八","十六")];
                string repr="";int q=x;
                do
                {
                    int digit=q%r;repr="0123456789ABCDEF"[digit]+repr;
                    Step("取余",$"{q} ÷ {r} 得 {q/r}，余 {digit}",repr);
                    q/=r;
                }while(q>0);
                Step("倒序拼接","首轮余数放在最低位",repr);
                Confirm(Convert.ToInt32(repr,r)==x);
                Ask("写成目标进制，最高位数字对应的十进制值是多少？",Convert.ToInt32(repr[..1],r),
                    "不补前导零，最高位是最后一次的余数。十六进制的 A 到 F 对应 10 到 15。");break;
            }
            case "fraction":
            {
                int n=I("分子",1,0,255),d=I("分母",10,1,256),p=I("保留位数",8,1,16);
                int x=n%d,prefix=0;
                var seen=new Dictionary<int,int>();
                Step("整数部分",$"{n} ÷ {d}，只展开小数部分",n/d);
                for(int i=1;i<=p;i++)
                {
                    bool fresh=seen.TryAdd(x,i);int t=x*2;
                    int bit=t/d;prefix=2*prefix+bit;
                    Step($"第 {i} 位",$"余数 {x} × 2 → {bit} 余 {t%d}"+(fresh||x==0?"":$" · 同第 {seen[x]} 步"),"0."+Bits(prefix,i));
                    x=t%d;
                }
                Step("精确余量","真值减截断值",$"{x}/{d<<p}");
                Confirm(prefix*d+x==(n%d<<p)&&x>=0&&x<d);
                Ask("截断后，小数点右侧的位串单独按无符号整数读是多少？",prefix,
                    "也可以把原小数部分乘 2 的保留位数次幂后向下取整。");break;
            }
            case "formats":
            {
                int a=I("补码整数",-13,-128,127),f=I("小数位",2,0,7);
                int mag=Math.Abs(a),tc=a&255,off=tc^128;
                Step("原码","符号 ＋ 7 位幅度",a==-128?"超出范围":Bits(mag|(a<0?128:0)));
                Step("反码","负数取正值的按位反",a==-128?"超出范围":Bits(a<0?~mag:a));
                Step("补码",$"{a} mod 256",Bits(tc));Step("移码","翻转补码最高位",Bits(off));
                Step("定点解释",$"{a} ÷ {1<<f}",(a/(double)(1<<f)).ToString("0.#######"));
                if(a==0)Step("零的编码","原码负零 10000000，反码负零 11111111","补码只有一个零");
                Confirm(off==a+128&&Signed(tc,8)==a);
                Ask("将这个八位补码变成课上移码，码字按无符号读是多少？",off,"先按整数码字变换。小数点位置单独决定定点数的比例因子。");break;
            }
            case "flags":
            {
                int a=I("A",topic.Id=="twos"?0:127),b=I("B",1),sub=Pick("操作",topic.Id=="twos"?1:0,"A ＋ B","A − B");
                int v=b^(sub*255),carry=sub,z=0;
                for(int i=0;i<8;i++){
                    int u=a>>i&1,w=v>>i&1,ci=carry;
                    z|=(u^w^ci)<<i;carry=u&w|ci&(u^w);
                    Step("位 "+i,$"{u} ＋ {w} ＋ Cin {ci} → Cout {carry}",Bits(z,i+1));
                }
                int ov=B(((a^v)&128)==0&&((a^z)&128)!=0);
                int sv=(sbyte)a+(sub==0?1:-1)*(sbyte)b;
                Step("标志",$"C {carry}    V {ov}    N {z>>7}    Z {B(z==0)}",$"{z} / {(sbyte)z}");
                Step("有符号数学值",sub==1?"减法时借位 = 1 − C":"加法时 C 表示无符号进位",sv);
                Confirm(z==((a+(sub==1?-b:b))&255)&&carry==(sub==0?B(a+b>255):B(a>=b))&&ov==B(sv is < -128 or >127));
                Ask(topic.Id=="twos"?"低八位的无符号数值是多少？":"这次有符号运算溢出吗？有为 1，无为 0。",topic.Id=="twos"?z:ov,
                    "有符号溢出看数学结果是否落在 −128 到 127 内。最高进位说明无符号关系，不能单独判断有符号溢出。");break;
            }
            case "float":
            {
                int sign=Bit("符号 s",0),e=I("阶码 E",topic.Id=="tiny"?0:134,0,255);
                int m=I("小数域 f",topic.Id=="tiny"?0x7fffff:0x322000,0,0x7fffff,true);
                uint raw=(uint)sign<<31|(uint)e<<23|(uint)m;
                float val=BitConverter.UInt32BitsToSingle(raw);
                string kind=e switch{0=>m==0?"零":"非规格化数",255=>m==0?"无穷":"NaN",_=>"规格化数"};
                Step("字段",$"{sign}  {Bits(e)}  {Bits(m,23)}",H(raw));
                Step("分类",$"E = {e}，小数域 {(m==0?"全零":"非零")}",kind);
                if(e<255)
                {
                    int exponent=(e==0?1:e)-127,lead=B(e!=0);
                    double expected=Math.ScaleB((sign==0?1:-1)*(lead+(double)m/(1<<23)),exponent);
                    Step("有效数",$"{lead} ＋ {m} / 2²³",$"指数 {exponent}");
                    Step("分辨率","当前区间相邻数的末位权重",$"2^{exponent-23}");
                    Confirm(expected==val&&BitConverter.SingleToUInt32Bits(val)==raw);
                }
                else Confirm(m==0?float.IsInfinity(val):float.IsNaN(val));
                Step("实际重解释","按 IEEE 754 binary32 读位串",val.ToString("R",System.Globalization.CultureInfo.InvariantCulture));
                Ask("三个字段拼起来，32 位无符号码字是多少？可以写 0x 开头的十六进制。",raw,"s 左移 31 位，E 左移 23 位，最后拼入小数域。特殊值也保留自己的码字。");break;
            }
            case "round":
            {
                int p=I("起点指数",24,20,27),n=I("加一的次数",3,1,16);
                int x=1<<p;float acc=x;
                for(int i=1;i<=n;i++)
                {
                    acc+=1f;
                    Step($"第 {i} 次",$"精确 {x+i}，最后才转为单精度 {(int)(float)(x+i)}",$"逐次 {(int)acc}");
                }
                float spacing=MathF.BitIncrement((float)x)-x;
                Step("起点间距","2 的 (指数−23) 次幂",spacing);
                Confirm(acc==(p>=24?x:x+n)&&spacing==Math.ScaleB(1,p-23));
                Ask("精确整数结果减去逐步单精度结果，还差多少？",x+n-(long)acc,
                    "每次相加都会重新舍入。2²⁴ 和下一值相差 2，中点 +1 在舍入到偶数时回到起点。");break;
            }
            case "narrow":
            {
                int a=I("待转换整数",32768,-100000,100000);
                int fit=B(a>=short.MinValue&&a<=short.MaxValue);short z=unchecked((short)a);
                Step("边界","目标是 16 位有符号整数",fit==1?"可表示":"越界");
                Step("独立的截位示例","只保留最低 16 位",Bits(a,16));Step("截位解释","按 16 位补码读回",z);
                Confirm((z==a)==(fit==1)&&Signed(a,16)==z);
                Ask("若只截取低 16 位再按补码读，结果是多少？",z,"实际系统应先判断范围，越界时采用系统定义的处理策略。");break;
            }
            case "endian":
            {
                uint a=Word("原字",0x807F0102);
                int big=Pick("字节序",0,"小端","大端"),pos=I("地址偏移",3,0,3);
                uint back=0;int hit=0;
                for(int i=0;i<4;i++){
                    int n=8*(big==0?i:3-i),v=(int)(a>>n&255);
                    if(i==pos)hit=v;back|=(uint)v<<n;
                    Step($"地址 ＋{i}",$"原字 [{n+7}:{n}]"+(i==pos?"  ← 选中":""),H(v,2));
                }
                Step("扩展",$"lbu → {hit}    lb → {(sbyte)hit}",H(unchecked((uint)(sbyte)hit)));
                Confirm(a==back&&Signed(hit,8)==(sbyte)hit);
                Ask("按 lb 的有符号字节语义，这次读出的整数是多少？",(sbyte)hit,"先用端序定位字节，再决定补 0 还是补符号。基础课程核的访存只支持字访问。");break;
            }
            case "bits":
            {
                int a=I("A",128),b=I("B",3),s=I("右移位数",2,0,7);
                Step("输入",$"A {Bits(a)}   B {Bits(b)}","8 位");
                Step("按位与 / 逻辑与",Bits(a&b),B(a!=0&&b!=0));
                Step("按位或 / 逻辑或",Bits(a|b),B(a!=0||b!=0));
                Step("异或 / A 取反",Bits(a^b),Bits(~a));
                Step("逻辑右移","高位补零",Bits(a>>s));
                Step("算术右移","高位复制符号",Bits((sbyte)a>>s));
                Confirm((a>>s)==a/(1<<s)&&((sbyte)a>>s)==Math.Floor((sbyte)a/(double)(1<<s)));
                Ask("算术右移后的八位位串按无符号解释是多少？",((sbyte)a>>s)&255,"例子固定为八位。C 中窄整数在许多运算前会先提升为 int。");break;
            }
            case "utf":
            {
                string[] choices=["A","é","桃","𠮷"];
                string ch=choices[Pick("字符",2,choices)];
                var cp=char.ConvertToUtf32(ch,0);var bytes=Encoding.UTF8.GetBytes(ch);
                Step("码点","Unicode",$"U+{cp:X4}");
                Step("UTF-16","16 位码元",ch.Length);
                for(int i=0;i<bytes.Length;i++)Step("字节 "+i,Bits(bytes[i]),H(bytes[i],2));
                Confirm(Encoding.UTF8.GetString(bytes)==ch&&bytes.Length==(cp<128?1:cp<2048?2:cp<65536?3:4));
                Ask("单独用 UTF-8 保存这个字符需要多少字节？",bytes.Length,"这是一个码点。没有加字符串终止符、字节序标记或文件头。","B");break;
            }
            case "ecc":
            {
                int data=I("数据",11,0,15),fault=I("翻转位，0 为无错",5,0,7);
                int[] place=[3,5,6,7];int x=0;
                for(int i=0;i<4;i++)x|=((data>>i)&1)<<(place[i]-1);
                foreach(int mask in new[]{1,2,4}){
                    int parity=0;
                    for(int i=1;i<=7;i++)if((i&mask)!=0)parity^=x>>(i-1)&1;
                    x|=parity<<(mask-1);Step("校验位 "+mask,"位置号含该位的组取偶校验",parity);
                }
                int rx=x^(fault>0?1<<(fault-1):0),syndrome=0;
                Step("传输","位置编号从右侧的 1 开始  "+Bits(x,7),Bits(rx,7));
                for(int i=1;i<=7;i++)if((rx>>(i-1)&1)==1)syndrome^=i;
                Step("综合征","将所有非零位的位置编号异或",Bits(syndrome,3));
                int fixedWord=rx^(syndrome>0?1<<(syndrome-1):0);
                Step("纠正","只保证无错或恰好单错",Bits(fixedWord,7));
                Confirm(syndrome==fault&&fixedWord==x&&BitOperations.PopCount((uint)(x^rx))==B(fault!=0));
                Ask("综合征指出哪一位需要翻回？无错填 0。",syndrome,"位置 1、2、4 是校验位。综合征按 4、2、1 的权合并三个校验结果。");break;
            }
            default:return false;
        }
        return true;
    }
}

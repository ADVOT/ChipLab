using System.Numerics;
using System.Text.Json;

namespace ChipLab.Course;
public sealed record LessonHdl(int Schema,string Source,string Builder,string Simulator,string Trace,string[][] Rows,string[][] Half)
{
    internal static readonly Lazy<LessonHdl> Active=new(()=>
    {
        string relative=Path.Combine("Evidence","course-verilog.json");
        string file=Path.Combine(AppContext.BaseDirectory,relative);
        if(!File.Exists(file))file=Path.GetFullPath(relative);
        var h=JsonSerializer.Deserialize<LessonHdl>(File.ReadAllBytes(file),new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
        if(h==null||h.Schema!=1||h.Rows.Length!=256||h.Half.Length!=8||h.Rows.Any(r=>r.Length!=16)||h.Half.Any(r=>r.Length!=4))
            throw new InvalidDataException("缺少完整 Icarus 记录");
        return h;
    });
}
public sealed partial class LabModel
{
    bool Verilog()
    {
        if(!topic.Model.StartsWith("hdl",StringComparison.Ordinal))return false;
        var h=LessonHdl.Active.Value;
        precision="Icarus 12 · 穷举记录回放";
        const string digits="01xz";
        if(topic.Model=="hdladd"){
            int a=Bit("A",1),b=Bit("B",0),c=Bit("Cin",1),index=(a<<2)|(b<<1)|c;
            int[] u=Array.ConvertAll(h.Half[index],int.Parse);
            Step("u0","A 与 B 进入第一个半加器",$"p {u[0]}    g {u[1]}");
            Step("u1","p 与 Cin 进入第二个半加器",$"S {u[3]&1}    h {u[2]}");
            Step("合并进位","Cout = g 或 h",u[1]|u[2]);
            Confirm(u[0]==(a^b)&&u[1]==(a&b)&&u[2]==(c&(a^b))&&u[3]==a+b+c);
            Ask("端口拼接 {Cout, Sum} 的无符号值是多少？",u[3],"两个半加器给出的进位不会同时为 1。高位权为 2。");return true;
        }
        if(topic.Model=="hdl4"){
            int a=Pick("驱动 A",3,"0","1","X","Z"),b=Pick("驱动 B",1,"0","1","X","Z");
            string[] v=h.Rows[4*a+b];string z=v[1].ToUpperInvariant();
            Step("驱动强度","两路以相同强度驱动 wire",$"{char.ToUpperInvariant(digits[a])} 与 {char.ToUpperInvariant(digits[b])}");
            Step("线网","多个 assign 驱动同名 wire",z);Step("表达式","两个输入单独作按位与",v[2].ToUpperInvariant());
            int expected=a==b||b==3?a:a==3?b:2;
            Confirm(digits[expected].ToString()==v[1]&&v[2]==(a==0||b==0?"0":a==1&&b==1?"1":"x"));
            Ask("线网解析结果的编号是多少？0、1、X、Z 依次编号为 0、1、2、3。",expected,"Z 不主动驱动电平。未知与冲突只按四态数字语义处理。");return true;
        }
        if(topic.Model=="hdlpop"){
            int x=I("输入字节",173,0,255,true),result=int.Parse(h.Rows[x][7]),count=0;
            for(int i=0;i<8;i++){count+=x>>i&1;Step("i = "+i,$"输入位 {(x>>i)&1}，累计置位",count);}
            Step("function","Icarus 返回值",result);Confirm(count==result&&result==BitOperations.PopCount((uint)x));
            Ask("四位函数返回值是多少？",result,"累加器有四位，能够表示 8。这里每步是计算顺序，没有增加寄存器。");return true;
        }
        int first=I("A",12,0,15),second=I("B",7,0,15);
        var row=h.Rows[(first<<4)|second];
        int V(int col)=>int.Parse(row[col]);
        if(topic.Model=="hdlswap"){
            int mode=Pick("同一进程内",1,"阻塞 =","非阻塞 <=");
            Step("初态","第一个正沿装入寄存器",$"L {first}    R {second}");
            Step("阻塞","L = R → R = L",$"L {V(8)}    R {V(9)}");
            Step("非阻塞","L <= R 和 R <= L",$"L {V(10)}    R {V(11)}");
            Confirm(V(8)==second&&V(9)==second&&V(10)==second&&V(11)==first);
            Ask("按选中的赋值方式，第二个正沿处理完后 R 的值是多少？",mode==0?V(9):V(11),"两条语句分别在同一个过程内比较，不依赖不同进程的执行次序。");return true;
        }
        if(topic.Model=="hdlhold"){
            int en=Pick("第二步使能",0,"关闭","有效");
            Step("装入","使能为 1，D = A，两个过程都赋值",first);
            Step("完整赋值",$"D = B，en = {en}，关闭时明确清零",V(en==0?13:15));
            Step("遗漏分支",$"D = B，en = {en}，关闭时没有新赋值",V(en==0?12:14));
            Confirm(V(12)==first&&V(13)==0&&V(14)==second&&V(15)==second);
            Ask("不写 else 的过程最后输出什么数？",V(en==0?12:14),"组合逻辑要求输出在所有条件下都有定义。回放中先关闭使能改变 D，再测试重新打开的值。");return true;
        }
        if(topic.Model!="hdlops")return false;
        Step("按位与",$"{Bits(first,4)} & {Bits(second,4)}",Bits(V(3),4));Step("逻辑与","A && B",V(4));
        Step("归约异或","^A",V(5));Step("拼接","{A, B}",Bits(V(6)));
        Confirm(V(3)==(first&second)&&V(4)==B(first!=0&&second!=0)&&V(5)==BitOperations.PopCount((uint)first)%2&&V(6)==first*16+second);
        Ask("两个四位向量拼接 {A, B} 后的无符号值是多少？",V(6),"花括号中的第一项在高位，归约结果则始终只有一位。");return true;
    }
}

using System.Globalization;
namespace ChipLab.Engine;

public static partial class Asm
{
    public static int CorePath(uint w,bool extended){
        if(!extended)return Type(w);
        if(w>>26==8)return 3;
        if((w&0xfc00003f)==32)return 1;
        if((w&0xfc00003f)==34)return 2;
        return Type(w);
    }
    public static readonly Dictionary<int,string> CpNames=new(){
        [0]="Index",[2]="EntryLo",[8]="BadVAddr",[10]="EntryHi",[12]="Status",[13]="Cause",[14]="EPC",[15]="PRId"
    };
    public static readonly Dictionary<string,uint> CopCodes=new(){
        ["tlbr"]=0x42000001,["tlbwi"]=0x42000002,["tlbwr"]=0x42000006,["tlbp"]=0x42000008,["eret"]=0x42000018,
        ["syscall"]=12,["break"]=13
    };
    public static string FaultName(uint code)=>code switch{
        0=>"Int · 外部中断",1=>"Mod · 页面只读",2=>"TLBL · 读页异常",3=>"TLBS · 写页异常",
        4=>"AdEL · 读或取指未对齐",5=>"AdES · 写未对齐",8=>"Sys · 系统调用",9=>"Bp · 断点指令",
        10=>"RI · 未实现编码",12=>"Ov · 有符号溢出",_=>"ExcCode "+code
    };
    static uint SystemEncoding(string op,string[] a){
        if(CopCodes.TryGetValue(op,out uint value)){
            if(a.Length!=1)throw new FormatException(op+" 不带操作数。");
            return value;
        }
        if(op is not ("mfc0" or "mtc0"))throw new FormatException("没有实现的系统指令 "+op);
        if(a.Length!=3)throw new FormatException(op+" 需要通用寄存器和 CP0 寄存器。");
        string name=a[2].TrimStart('$').ToLowerInvariant();
        if(name=="sr")name="status";
        if(name=="entrylo0")name="entrylo";
        int reg=CpNames.Keys.FirstOrDefault(k=>name==k.ToString()||name==CpNames[k].ToLowerInvariant(),-1);
        if(reg<0)throw new FormatException("未实现的 CP0 寄存器 "+a[2]);
        if(op=="mtc0"&&reg is 8 or 13 or 15)throw new FormatException(CpNames[reg]+" 在本教学扩展中只读。");
        return (op=="mtc0"?0x40800000u:0x40000000u)|((uint)Register(a[1])<<16)|((uint)reg<<11);
    }
    static string? SystemText(uint w){
        foreach(var (name,code) in CopCodes)if(w==code)return name;
        int rd=(int)((w>>11)&31);string rs=R((int)(w>>21&31)),rt=R((int)(w>>16&31));
        if((w&0xffe007ff) is 0x40800000 or 0x40000000 && CpNames.TryGetValue(rd,out var cp))
            return ((w&0x00800000)!=0?"mtc0 ":"mfc0 ")+rt+", "+cp;
        if((w&0xfc00003f) is 32 or 34)return ((w&2)==0?"add ":"sub ")+R(rd)+", "+rs+", "+rt;
        if(w>>26==8)return $"addi {rt}, {rs}, {(short)w}";
        return null;
    }
    public static Image32 CompileSystem(string source){
        if(string.IsNullOrWhiteSpace(source)||source.Length>64000)throw new FormatException("请放入主程序和可选的处理程序。");
        var text=source.Replace("\r","").Trim();
        if(text.StartsWith("v2.0 raw",StringComparison.OrdinalIgnoreCase)){
            var words=new List<string>();
            foreach(var raw in text[8..].Split('\n'))foreach(string tok in raw.Split('#')[0].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries)){
                var pair=tok.Split('*');int n=pair.Length>1?(int)Number(pair[0],1,64):1;
                if(pair.Length>2||!uint.TryParse(pair[^1],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out uint w)||words.Count+n>64)
                    throw new FormatException("扩展 IM 最多容纳 64 个有效 ROM 字。");
                for(int j=0;j<n;j++)words.Add(".word "+Hex(w));
            }
            if(words.Count>32)words.Insert(32,".kernel");
            text=string.Join('\n',words);
        }
        var rows=text.Split('\n');
        int split=-1;uint when=0,mask=0,latency=0;bool delay=false;
        foreach(var (i,raw) in rows.Index()){
            var line=raw.Split('#',';')[0].Trim();
            if(line==".kernel"){
                if(split>=0)throw new FormatException("只能声明一个 .kernel 处理段。");
                split=i;continue;
            }
            var a=Separators().Split(line).Where(v=>v.Length!=0).ToArray();
            if(a.Length==0)continue;
            if(a[0]==".irq"){
                if(when!=0||a.Length<3)throw new FormatException(".irq 仅可声明一次，例 .irq 3, IP7, IP4");
                when=Number(a[1],1,65535);
                foreach(string token in a.Skip(2)){
                    string input=token.StartsWith("IP",StringComparison.OrdinalIgnoreCase)?token[2..]:token;
                    int lineNo=(int)Number(input,2,7);mask|=1u<<(lineNo-2);
                }
                rows[i]="";
            }else if(a[0]==".wait"){
                if(delay||a.Length!=2)throw new FormatException(".wait 只接受一个 0 至 3 的等待拍数。");
                latency=Number(a[1],0,3);delay=true;rows[i]="";
            }
        }
        var main=Assemble(string.Join('\n',split<0?rows:rows[..split]),Base,0,true);
        Listing[] handler=split<0?[]:Assemble(string.Join('\n',rows[(split+1)..]),Kernel,split+1,true).Lines;
        return new(text,[..main.Lines,..handler]){MainCount=main.Lines.Length,Extended=true,WaitStates=latency,InterruptAfter=when,IrqMask=mask};
    }
}

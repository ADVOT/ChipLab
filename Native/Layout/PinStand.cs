using ChipLab.Engine;
namespace ChipLab.Silicon;

// Deterministic electrical-port exercises. These do not assert that software
// can reach the same gate states. No internal signal or MOS node is forced.
public sealed class PinStand
{
    public readonly Die Die;
    public readonly int Index,Clocks;
    public readonly byte[] Levels;
    readonly ClockDie? clock;
    readonly bool reference;
    readonly byte[] d=[];
    readonly Dictionary<string,int[]> pins=new(StringComparer.Ordinal);
    readonly uint[] registers=new uint[32],ram=new uint[256];
    readonly bool serial,privatePort;
    int privateReads;
    // A separate core (not an integrated die) exposes use_cache. Hold it
    // low with interrupts, waits and translations inactive. The supported
    // system profile always uses cache. Keep these states bench-only.
    const string PrivateProgram="""
        addiu $8, $zero, 0
        addiu $9, $zero, 128
        addiu $10, $zero, -1
        again: sw $10, 0($8)
        lw $11, 0($8)
        addiu $8, $8, 4
        bne $8, $9, again
        wait: beq $zero, $zero, wait
        """;
    readonly uint init;
    int edge=-1;
    static readonly uint[] Patterns=[0,0xffffffff,0x55555555,0xaaaaaaaa,1,0x7fffffff,0x80000000,0x1ff];
    static readonly uint[] Images=[0,0xffffffff,0xaaaaaaaa,0x55555555];
    public static IEnumerable<GateTrial> Fixtures(string id){
        string name=id switch{
            "basics"=>"基本门、使能、清零和全加器",
            "adder"=>"独立加法器 · 两值 cin 与进位链",
            "alu"=>"独立 ALU · 全部 16 种选择码",
            "grf"=>"三读双写 · 每个地址及同址竞争",
            "bank"=>"独立主存 · 写穿、保持及异步清零",
            "cache"=>"独立 Cache · 复位与四个存储体输入",
            _=>""
        };
        if(name!="")yield return new(name,Bench:0);
        else for(int j=0;j<Images.Length;j++)
            yield return new($"复位保持 · 串行装入 0x{Images[j]:X8} 后继续移位",Bench:j);
        if(id is "corex" or "pipex")yield return new("独立 CPU 引脚 · use_cache = 0 与内置 DM",Bench:4);
    }
    public PinStand(Die die,int index,bool verify=false){
        Die=die;Index=index;reference=verify;
        if(!Fixtures(die.Key).Any(q=>q.Bench==index))throw new ArgumentOutOfRangeException(nameof(index));
        foreach(var (name,n) in Die.Header.Ports){
            if(n<2)continue;
            string tag=name;int bit=0;
            if(name.IndexOf('[') is int k&&k>=0){tag=name[..k];bit=int.Parse(name[(k+1)..^1]);}
            if(!pins.TryGetValue(tag,out var bus))bus=[];
            if(bus.Length<=bit)Array.Resize(ref bus,bit+1);
            if(bit>31||bus[bit]!=0)throw new InvalidDataException("位宽 "+name);
            bus[bit]=n;pins[tag]=bus;
        }
        if(pins.Values.Any(a=>a.Contains(0)))throw new InvalidDataException("缺少端口位");
        serial=pins.ContainsKey("im_load");
        Clocks=die.Key switch{"basics"=>64,"grf"=>320,"bank"=>1024,"cache"=>16,"adder"=>64,"alu"=>512,_=>4};
        privatePort=index==4;
        if(privatePort)Clocks=320;
        init=privatePort?0:Images[index];
        if(pins.ContainsKey("clk")){
            clock=new ClockDie(die);
            clock.ColdLoad(privatePort?Asm.CompileSystem(PrivateProgram).Words:Enumerable.Repeat(init,clock.Image.Length/32).ToArray());
            Levels=clock.V;
            d=new byte[clock.Storage.Length];
        }else{
            if(die.Storage.Length!=0)throw new InvalidDataException("时钟缺失");
            Levels=new byte[die.Nets.Length];Levels[1]=1;
        }
        Seek(0);
    }
    public string At(int e)=>clock==null?$"输入向量 {e+1}":e==0?"起始低相":$"测试拍 {(e+1)/2}   "+((e&1)!=0?"高相":"低相");
    public string Description=>privatePort?"独立处理器的 use_cache 引脚置 0，用真实移位链装载读写程序，逐字核对内置 DM。系统模式固定接入 Cache，不经过此路径。":Die.Key switch{
        "adder"=>"独立器件端口可给 cin 置 1。CPU 中同一子电路只能接受其上游实际提供的进位。",
        "alu"=>"测试覆盖全部选择码，包括当前控制器用不到的组合。",
        "grf"=>"全部读写端口由测试台单独驱动。同址时第二个写口优先，0 号寄存器始终读 0。",
        "bank"=>"对 256 行分别写入与读取，再通过复位引脚异步清零。",
        "cache"=>"复位时和空闲时改变四组主存返回值。这里没有处理器请求。",
        "basics"=>"基础门、全加器与带使能的触发器共用同一组外部信号。",
        _=>$"通过真实移位链装入 {clock!.Image.Length} 位。保持复位并切换装载信号和串行数据，不执行这些测试字。"
    };
    void Set(string pin,uint value){
        var a=pins[pin];
        if(a.Length<32&&value>>a.Length!=0)throw new InvalidDataException("端口溢出 "+pin);
        for(int i=0;i<a.Length;i++){
            if(Die.Driver[a[i]]>=0)throw new InvalidDataException("输出不能驱动 "+pin);
            Levels[a[i]]=(byte)((value>>i)&1);
        }
    }
    public uint Read(string pin){
        var a=pins[pin];uint value=0;
        for(int j=0;j<a.Length;j++)value|=(uint)Levels[a[j]]<<j;
        return value;
    }
    public string Stimuli()=>string.Join("     ",pins.Where(p=>Die.Driver[p.Value[0]]<0)
        .Where(p=>!serial||p.Key is "clk" or "rst" or "im_load" or "im_serial" or "use_cache").Select(p=>
            p.Key+" = "+(p.Value.Length>8?$"0x{Read(p.Key):X8}":Read(p.Key).ToString())));
    void Evaluate(){
        if(clock!=null&&!reference){clock.Evaluate();return;}
        foreach(int j in Die.Order)PhysicalState.Apply(Die.Chips[j],Levels);
    }
    void Inputs(){
        int i=edge>>1;uint a=(uint)i;
        switch(Die.Key){
            case "basics":
                Set("a",a&1);Set("b",a>>1&1);Set("cin",a>>2&1);Set("en",a>>3&1);Set("rst",a>>4&1);break;
            case "adder":case "alu":
                int n=Die.Key=="adder"?2:16;
                Set("a",Patterns[edge/n%8]);Set("b",Patterns[edge/(8*n)%8]);Set(n==2?"cin":"op",(uint)(edge%n));break;
            case "grf":{
                int phase=i/32;
                Set("rst",(uint)(i==Clocks?1:0));
                Set("a1",a&31);Set("a2",phase>=6?31-(a&31):a&31);Set("a4",a&31);
                Set("a3",a&31);Set("a3_2",phase>=6?31-(a&31):a&31);
                Set("we",phase is 2 or 3?0u:1u);Set("we2",phase is 0 or 1?0u:1u);
                Set("wd",phase<6?((phase&1)==0?uint.MaxValue:0u):Patterns[i%8]);
                Set("wd2",phase<6?((phase&1)==1?uint.MaxValue:0u):~Patterns[i%8]);break;
            }
            case "bank":
                Set("rst",i==Clocks?1u:0u);Set("row",a&255);Set("we",i/256 is 0 or 2?1u:0u);
                Set("wd",i<512?uint.MaxValue:0u);break;
            case "cache":
                Set("rst",a&1);for(int j=1;j<=4;j++)Set("bank"+j,Patterns[(i+j)%8]);
                break;
            default:
                if(!serial)throw new InvalidDataException("未知器件 "+Die.Key);
                if(privatePort){Set("use_cache",0);Set("rst",0);break;}
                Set("rst",1);Set("im_load",i<Clocks?1u:0u);Set("im_serial",(a^~init)&1);break;
        }
    }
    uint basic;
    void Step(){
        edge++;bool up=(edge&1)!=0;
        if(clock==null||!up)Inputs();
        if(clock!=null){
            if(up){
                int j=0;
                foreach(var q in clock.Storage)d[j++]=Levels[q.ResetN]==0?(byte)0:Levels[q.D];
                j=0;foreach(var q in clock.Storage)Levels[q.Q]=d[j++];
                Set("clk",1);Evaluate();
            }else{
                Set("clk",0);Evaluate();
                if(Read("rst")!=0){
                    foreach(var q in clock.Storage)if(Levels[q.ResetN]==0)Levels[q.Q]=0;
                    Evaluate();
                }
            }
        }else Evaluate();
        void Expect(string pin,uint v){
            if(Read(pin)!=v)throw new InvalidDataException($"{Die.Key} {edge} {pin} {Read(pin):X} != {v:X}");
        }
        if(clock!=null){
            foreach(var q in clock.Storage)
                if(Levels[q.Clk]!=(edge&1)||Levels[q.ResetN]!=(q.ResetN==1?1:1-Read("rst"))||(Levels[q.ResetN]==0&&Levels[q.Q]!=0))
                    throw new InvalidDataException("独立实验时钟或复位不符");
        }
        if(privatePort){
            Expect("mem_read",0);Expect("mem_write",0);Expect("exception",0);Expect("interrupt",0);
            if(!up&&Read("wb_valid")!=0&&Read("wb_we")!=0&&Read("wb_rd")==11){
                Expect("wb_pc",0x3010);Expect("wb_data",uint.MaxValue);
                privateReads++;
            }
            if(edge==2*Clocks&&privateReads!=32)throw new InvalidDataException("DM 引脚试验回读 "+privateReads);
        }else if(serial){
            int pulses=(edge+1)/2;
            for(int j=0;j<clock!.Image.Length;j++){
                uint bit=j>=pulses?init>>((j-pulses)%32)&1:((uint)(pulses-1-j)^~init)&1;
                if(Levels[clock.Image[j].Q]!=bit)throw new InvalidDataException("装载顺序");
            }
        }else if(Die.Key=="grf"){
            if(Read("rst")!=0)Array.Clear(registers);
            else if(up){
                if(Read("we")!=0)registers[Read("a3")]=Read("wd");
                if(Read("we2")!=0)registers[Read("a3_2")]=Read("wd2");
                registers[0]=0;
            }
            foreach(int j in new[]{1,2,4})Expect("rd"+j,registers[Read("a"+j)]);
        }else if(Die.Key=="bank"){
            uint r=Read("row");
            if(Read("rst")!=0)Array.Clear(ram);
            else if(up&&Read("we")==1)ram[r]=Read("wd");
            Expect("rd",Read("we")==1?Read("wd"):ram[r]);
        }else if(Die.Key=="cache"){
            Expect("requests",0);Expect("hits",0);
        }else{
            uint a=Read("a"),b=Read("b");
            if(Die.Key=="alu"){
                uint op=Read("op");
                Expect("y",op switch{1 or 3 or 6 or 7=>unchecked(a+b),2=>unchecked(a-b),4=>a|b,5=>b<<16,_=>0u});
                Expect("branch",op==8&&a==b||op==9&&a!=b?1u:0u);
            }else if(Die.Key=="adder"){
                ulong sum=(ulong)a+b+Read("cin");Expect("y",(uint)sum);Expect("cout",(uint)(sum>>32));
            }else{
                uint cin=Read("cin");Expect("sum",a^b^cin);Expect("cout",(a+b+cin)>>1);
                if(Read("rst")!=0)basic=0;else if(up&&Read("en")!=0)basic=Read("sum");
                Expect("q",basic);
            }
        }
    }
    public void Seek(int target){
        if(target<edge||target>Clocks*2)throw new ArgumentOutOfRangeException(nameof(target));
        while(edge<target)Step();
    }
}

using System.Runtime.CompilerServices;

namespace ChipLab.Silicon;

// Binary, zero-delay, independent executor for a routed, edge-triggered die.
// The only stimuli are primary input pins. No engine state, symbol names
// other than top-level ports, or RTL ordinals are needed to clock the machine.
public sealed class ClockDie
{
    // Evaluate exact static switch solutions in topological order. Constant
    // drivers with two outputs compile to two rows. Unused pins address VGND.
    readonly record struct Op(int A,int B,int C,int D,int Out,ushort Table){
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Run(byte[] v){
            int row=v[A]|(v[B]<<1)|(v[C]<<2)|(v[D]<<3);
            v[Out]=(byte)(Table>>row&1);
        }
    }
    public readonly record struct Flip(int Cell,int D,int Q,int Clk,int ResetN);
    readonly Op[] all;
    readonly Op[] loader;
    readonly int clk,rst,load,serial;
    readonly Dictionary<string,int[]> pins=new(StringComparer.Ordinal);
    public readonly Die Die;
    public readonly byte[] V;
    public readonly Flip[] Storage;
    public readonly Flip[] Image;
    byte[] ramp=[];
    public int Shifted(int pulses,int position){
        if(pulses<0||pulses>SerialPulses||position<0||position>=Image.Length)throw new ArgumentOutOfRangeException();
        return position>=pulses?-1:ramp[(pulses-1)*Image.Length+position];
    }
    public int SerialPulses{get;private set;}
    public long SerialComparisons{get;private set;}
    public int LoadLogic=>loader.Length;
    public int Gates=>all.Length;
    public uint[] Program{get;private set;}=[];
    public bool High=>V[clk]==1;
    public bool Bit(int position)=>((Program[position/32]>>(position%32))&1)!=0;
    public int Index(string port)=>pins[port].Single();
    public ClockDie(Die d){
        Die=d;V=new byte[d.Nets.Length];V[1]=1;
        foreach(var (name,net) in d.Header.Ports){
            if(net<2&&name==(net==0?"VGND":"VPWR"))continue;
            string tag=name;int bit=0;
            if(name.IndexOf('[') is int j&&j>=0){tag=name[..j];bit=int.Parse(name[(j+1)..^1]);}
            if(bit<0||bit>=32)throw new InvalidDataException(name);
            if(!pins.TryGetValue(tag,out var bus))bus=[];
            if(bus.Length<=bit)Array.Resize(ref bus,bit+1);
            if(net<2||bus[bit]!=0)throw new InvalidDataException(name);
            bus[bit]=net;pins[tag]=bus;
        }
        if(pins.Values.Any(bus=>bus.Contains(0)))throw new InvalidDataException("不完整的端口");
        clk=Index("clk");rst=Index("rst");
        load=pins.ContainsKey("im_load")?Index("im_load"):-1;
        serial=load>=0?Index("im_serial"):-1;
        var active=new List<Op>();
        var dependencies=new byte[V.Length];
        // Flag primary sources that can structurally influence each net.
        foreach(int n in d.Header.Ports.Values)if(n>=2&&d.Driver[n]<0)dependencies[n]=16;
        dependencies[clk]=1;dependencies[rst]=2;
        if(load>=0)dependencies[load]=dependencies[serial]=4;
        Storage=new Flip[d.Storage.Length];
        List<Flip> program=[];
        foreach(var (j,k) in d.Storage.Index()){
            var c=d.Chips[k];var m=c.M;
            if(!m.Sequential||m.OutPins.Length!=1||m.Name.Split('_')[0] is not ("dfxtp" or "dfrtp")||
                m.InPins.Length!=(m.Clear>=0?3:2))throw new InvalidDataException("非预期寄存器 "+m.Name);
            var q=new Flip(k,c.Nets[m.D],c.Nets[m.OutPins[0]],c.Nets[m.Clock],m.Clear<0?1:c.Nets[m.Clear]);
            dependencies[q.Q]=(byte)(m.Clear<0?8:32);Storage[j]=q;
            if(m.Clear<0)program.Add(q);
        }
        foreach(int k in d.Order){
            var c=d.Chips[k];var m=c.M;var ins=m.InPins;
            if(ins.Length>4||m.Sequential||m.States.Length!=1<<ins.Length)throw new InvalidDataException(m.Name);
            int Pin(int j)=>j<ins.Length?c.Nets[ins[j]]:0;
            foreach(int p in m.OutPins){
                int n=c.Nets[p];if(n<0)continue;
                int bits=0;
                for(int i=0;i<m.States.Length;i++){
                    int value=m.States[i][p];if(value is not (0 or 1))throw new InvalidDataException("悬空输出");
                    bits|=value<<i;
                }
                var op=new Op(Pin(0),Pin(1),Pin(2),Pin(3),n,(ushort)bits);
                dependencies[n]=(byte)(dependencies[op.A]|dependencies[op.B]|dependencies[op.C]|dependencies[op.D]);
                active.Add(op);
            }
        }
        all=active.ToArray();
        foreach(var q in Storage){
            if(dependencies[q.Clk]!=1||q.ResetN!=1&&dependencies[q.ResetN]!=2||(dependencies[q.D]&1)!=0)
                throw new InvalidDataException("非同步或带门控的控制端 "+d.Chips[q.Cell].Name);
        }
        // Clock and active-low clear are provably independent of all data.
        // Check polarity at every FF including both polarities of the pad.
        for(int a=0;a<4;a++){
            V[clk]=(byte)(a&1);V[rst]=(byte)(a>>1);Evaluate();
            foreach(var q in Storage)if(V[q.Clk]!=V[clk]||V[q.ResetN]!=(q.ResetN==1?1:1-V[rst]))
                throw new InvalidDataException("时钟或清零路径极性 "+d.Chips[q.Cell].Name);
        }
        if(program.Count==0){
            if(load>=0)throw new InvalidDataException("没有移位链");
            Image=[];loader=[];return;
        }
        if(load<0||program.Count is not (1024 or 2048))throw new InvalidDataException("装载接口");
        var live=new bool[V.Length];
        foreach(var f in program){
            live[f.D]=true;
            if((dependencies[f.D]&~12)!=0)throw new InvalidDataException("装载数据受外部电路影响");
        }
        for(int i=all.Length-1;i>=0;i--){
            var w=all[i];if(live[w.Out])live[w.A]=live[w.B]=live[w.C]=live[w.D]=true;
        }
        loader=all.Where(o=>live[o.Out]).ToArray();
        // Recover serial order from the routed D functions. Give each source
        // its binary ID and its complement. Check identity/hold on both phases
        // and validate the actual mux function exhaustively below.
        int nprev=program.Count;
        var predecessor=new int[nprev];var successor=Enumerable.Repeat(-1,nprev+1).ToArray();
        for(int phase=0;phase<2;phase++){
            V[load]=(byte)phase;
            for(int column=0;column<12;column++)for(int invert=0;invert<2;invert++){
                V[serial]=(byte)invert;
                for(int i=0;i<nprev;i++)V[program[i].Q]=(byte)(((i+1)>>column&1)^invert);
                foreach(var op in loader)op.Run(V);
                for(int i=0;i<nprev;i++){
                    int v=V[program[i].D]^invert;
                    if(phase==1&&invert==0)predecessor[i]|=v<<column;
                    if(v!=(((phase==0?i+1:predecessor[i])>>column)&1))throw new InvalidDataException("移位链移入或保持失败");
                }
            }
        }
        for(int i=0;i<nprev;i++){
            int id=predecessor[i];
            if(id>nprev||successor[id]!=-1)throw new InvalidDataException("移位链分叉");
            successor[id]=i;
        }
        Image=new Flip[nprev];int last=0;
        for(int i=0;i<nprev;i++){
            int k=successor[last];if(k<0)throw new InvalidDataException("移位链断开");
            Image[i]=program[k];last=k+1;
        }
        if(successor[last]!=-1)throw new InvalidDataException("移位链环");
        ProveLoadMuxes();
    }
    void ProveLoadMuxes(){
        // Propagate 8-bit truth words for (im_load, self, predecessor).
        // Check there are no other independent data leaves in each cone.
        int[] producer=Enumerable.Repeat(-1,V.Length).ToArray();
        for(int i=0;i<loader.Length;i++)producer[loader[i].Out]=i;
        var stamp=new int[V.Length];var vector=new int[V.Length];
        for(int i=0;i<Image.Length;i++){
            int epoch=i+1;var f=Image[i];int prev=i==0?serial:Image[i-1].Q;
            int Expr(int n){
                if(n<=1)return n==0?0:255;
                if(n==load)return 0xAA;
                if(n==f.Q)return 0xCC;
                if(n==prev)return 0xF0;
                if(stamp[n]==epoch)return vector[n];
                int j=producer[n];if(j<0)throw new InvalidDataException("串行装载含未知依赖 "+Die.Nets[n]);
                var op=loader[j];
                int a=Expr(op.A),b=Expr(op.B),c=Expr(op.C),d=Expr(op.D),t=0;
                for(int z=0;z<8;z++){
                    int row=(a>>z&1)|(b>>z&1)<<1|(c>>z&1)<<2|(d>>z&1)<<3;
                    t|=(op.Table>>row&1)<<z;
                }
                stamp[n]=epoch;return vector[n]=t;
            }
            if(Expr(f.D)!=((0xAA&0xF0)|(0x55&0xCC)))throw new InvalidDataException("移位真值表不符");
        }
    }
    public void Drive(string port,uint data){
        var bus=pins[port];
        if(bus.Length<32&&data>>bus.Length!=0)throw new ArgumentOutOfRangeException(port);
        for(int j=0;j<bus.Length;j++){
            int n=bus[j];
            if(Die.Driver[n]>=0)throw new InvalidDataException("禁止驱动输出端 "+port);
            V[n]=(byte)(data>>j&1);
        }
    }
    public uint Read(string port){
        var bus=pins[port];uint value=0;
        for(int j=0;j<bus.Length;j++)value|=(uint)V[bus[j]]<<j;
        return value;
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Evaluate(){
        var v=V;
        foreach(ref readonly Op op in all.AsSpan())op.Run(v);
    }
    public void Phase(bool high){
        V[clk]=high?(byte)1:(byte)0;Evaluate();
    }
    public void ColdLoad(ReadOnlySpan<uint> words,bool seedOnes=false){
        if(words.Length*32>Image.Length)throw new ArgumentOutOfRangeException(nameof(words));
        Array.Clear(V);V[1]=1;V[rst]=1;
        // Start all resettable flops in the wrong state to test that the
        // actual active-low reset path clears them. IM has no reset.
        foreach(var q in Storage)V[q.Q]=(byte)(q.ResetN>1||seedOnes?1:0);
        Evaluate();
        foreach(var q in Storage)if(V[q.ResetN]==0)V[q.Q]=0;
        Program=new uint[Image.Length/32];words.CopyTo(Program);
        SerialPulses=0;SerialComparisons=0;
        if(ramp.Length!=Image.Length*Image.Length)ramp=new byte[Image.Length*Image.Length];
        if(load>=0){
            V[load]=1;
            for(int j=Image.Length-1;j>=0;j--){
                V[serial]=(byte)(Bit(j)?1:0);
                // Deferred clock fanout and reset cones were proved above.
                // Compute only logic able to change the shift-register D pins.
                foreach(ref readonly var op in loader.AsSpan())op.Run(V);
                V[clk]=1;
                for(int k=Image.Length-1;k>=0;k--){
                    var f=Image[k];byte value=V[f.D];
                    if(value!=V[k>0?Image[k-1].Q:serial])throw new InvalidDataException("串行输入与实际 D 端不符");
                    V[f.Q]=value;
                    ramp[SerialPulses*Image.Length+k]=value;
                }
                V[clk]=0;SerialPulses++;SerialComparisons+=Image.Length;
            }
            V[serial]=V[load]=0;
            for(int j=0;j<Image.Length;j++)if((V[Image[j].Q]!=0)!=Bit(j))throw new InvalidDataException("程序位装载错误");
        }
        Evaluate();
        foreach(var q in Storage)if(V[q.Clk]!=0||q.ResetN>1&&(V[q.Q]!=0||V[q.ResetN]!=0))
            throw new InvalidDataException("复位未到达");
        V[rst]=0;Evaluate();
        foreach(var q in Storage)if(V[q.ResetN]!=1)throw new InvalidDataException("复位未释放");
    }
    public int[] Sample(){
        if(High||V[rst]!=0)throw new InvalidOperationException("采样要求低时钟且复位已释放");
        List<int> toggles=[];
        foreach(ref readonly var q in Storage.AsSpan()){
            if(V[q.Clk]!=0||V[q.ResetN]!=1)throw new InvalidDataException("时钟沿状态不一致");
            if(V[q.D]!=V[q.Q])toggles.Add(q.Q);
        }
        return toggles.ToArray();
    }
    public void Toggle(int[] delta){
        foreach(int q in delta)V[q]^=1;
    }
}

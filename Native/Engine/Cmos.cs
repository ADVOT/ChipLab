using System.Numerics;
using System.Runtime.CompilerServices;

namespace ChipLab.Engine;

// A, B, C and CK are the external digital pins. All gates are complementary
// static CMOS. Every network member is an actual three-terminal switch plus
// bulk tie. Internal nodes of an off series stack may be electrically isolated.
public enum Kind : byte { Buffer, Invert, And, Or, Xor, Mux, Nand, Nor, FlipFlop }
public readonly record struct Fet(bool P, int Gate, int Source, int Drain, int Body, int Group);
public readonly record struct SwitchState(ulong High,ulong Known,ulong On)
{
    public bool IsHigh(int node)=>(High&(1UL<<node))!=0;
    public bool IsKnown(int node)=>(Known&(1UL<<node))!=0;
    public bool Conducts(int i)=>(On&(1UL<<i))!=0;
    public string Text(int pin)=>IsKnown(pin)?(IsHigh(pin)?"1":"0"):"悬空";
}
public sealed record GateGroup(int Id,int[] Inputs,int Output,int First,int End,int[] Internal);
public sealed class CellDesign
{
    public const int Ground=0, Vdd=1, A=2, B=3, C=4, Clock=5, Q=6;
    public Kind Kind {get;}
    public string Label {get;}
    public string Formula {get;}
    public string[] Names {get;}
    public Fet[] Devices {get;}
    public GateGroup[] Groups {get;}
    public int Output {get;}
    public int InputCount {get;}
    public SwitchState[] Vectors {get;}
    public uint Truth {get;}
    public int Count=>Devices.Length;
    public ulong AllMask=>(1UL<<Count)-1;
    public int OutputMask(int mask)=>(int)((Truth>>mask)&1u);
    private int qm=-1,qmb=-1,qb=-1;
    private Func<int,int> Reference;
    public CellDesign(Kind kind)
    {
        Kind=kind;
        var nodes=new List<string>{"GND","VDD","A","B","C","CLK","Q"};
        var fets=new List<Fet>();
        var gates=new List<GateGroup>();
        int Node(string name){nodes.Add(name);return nodes.Count-1;}
        int Nand(int y,params int[] inputs){
            int id=gates.Count,first=fets.Count;
            int[] series=new int[inputs.Length-1];
            for(int j=0;j<series.Length;j++)series[j]=Node("N"+(id+1)+"."+j);
            foreach(int gate in inputs)fets.Add(new(true,gate,Vdd,y,Vdd,id));
            for(int j=0;j<inputs.Length;j++){
                int top=j==0?y:series[j-1],bottom=j==inputs.Length-1?Ground:series[j];
                fets.Add(new(false,inputs[j],bottom,top,Ground,id));
            }
            gates.Add(new(id,inputs,y,first,fets.Count,series));
            return y;
        }
        int Inv(int a,string s)=>Nand(Node(s),a);
        int N(int a,int b,string s)=>Nand(Node(s),a,b);
        int Mux(int a,int b,int sel,string label){
            int ns=Inv(sel,"¬S"),u=N(a,ns,"¬(A·¬S)"),v=N(b,sel,"¬(B·S)");
            return N(u,v,label);
        }
        InputCount=2;
        Reference=_=>0;
        switch(kind){
            case Kind.Buffer:
                Label="缓冲器";Formula="Y = A";InputCount=1;
                Output=Inv(Inv(A,"¬A"),"Y");Reference=x=>x&1;break;
            case Kind.Invert:
                Label="反相器";Formula="Y = ¬A";InputCount=1;
                Output=Inv(A,"Y");Reference=x=>1-(x&1);break;
            case Kind.And:
                Label="与门";Formula="Y = A · B";Output=Inv(N(A,B,"¬AB"),"Y");Reference=x=>(x&3)==3?1:0;break;
            case Kind.Or:
                Label="或门";Formula="Y = A + B";Output=N(Inv(A,"¬A"),Inv(B,"¬B"),"Y");Reference=x=>(x&3)>0?1:0;break;
            case Kind.Xor:
                Label="异或门";Formula="Y = A ⊕ B";int u=N(A,B,"U");
                Output=N(N(A,u,"V"),N(B,u,"W"),"Y");Reference=x=>(x^(x>>1))&1;break;
            case Kind.Mux:
                Label="二选一";Formula="Y = S ? B : A";InputCount=3;nodes[C]="S";
                Output=Mux(A,B,C,"Y");Reference=x=>(x>>((x>>2)&1))&1;break;
            case Kind.Nand:
                Label="与非门";Formula="Y = ¬(A · B)";Output=N(A,B,"Y");Reference=x=>(x&3)==3?0:1;break;
            case Kind.Nor:
                Label="或非门";Formula="Y = ¬(A + B)";Output=Inv(N(Inv(A,"¬A"),Inv(B,"¬B"),"A+B"),"Y");Reference=x=>(x&3)==0?1:0;break;
            case Kind.FlipFlop:
                Label="带使能的上升沿 D 触发器";Formula="CLR 优先 · ↑CLK 时 EN ? D : Q";InputCount=4;
                nodes[A]="D";nodes[B]="EN";nodes[C]="CLR";
                // Synchronous enable feeds Q back into D. Two gated, cross-coupled
                // NAND latches share inverted clock and asynchronous clear.
                int enBar=Inv(B,"¬EN"),d0=N(Q,enBar,"¬HOLD"),d1=N(A,B,"¬LOAD");
                int din=N(d0,d1,"Din"),db=Inv(din,"¬Din"),kb=Inv(Clock,"¬CLK"),cb=Inv(C,"¬CLR");
                int ms=Nand(Node("¬MS"),din,kb,cb),mr=N(db,kb,"¬MR");
                qm=Node("M");qmb=Node("¬M");qb=Node("¬Q");
                Nand(qm,ms,qmb);Nand(qmb,mr,qm,cb);
                int ss=Nand(Node("¬SS"),qm,Clock,cb),sr=N(qmb,Clock,"¬SR");
                Nand(Q,ss,qb);Nand(qb,sr,Q,cb);Output=Q;
                Reference=x=>(x&4)!=0?0:(x&10)==10?x&1:(x>>4)&1;
                break;
            default:throw new ArgumentOutOfRangeException(nameof(kind));
        }
        Names=nodes.ToArray();Devices=fets.ToArray();Groups=gates.ToArray();
        if(Names.Length>63||Devices.Length>63)throw new InvalidOperationException("Cell mask capacity");
        int count=kind==Kind.FlipFlop?32:1<<InputCount;
        Vectors=new SwitchState[count];uint truth=0;
        for(int v=0;v<count;v++){
            var state=Simulate(v);
            Vectors[v]=state;
            if(!state.IsKnown(Output)||state.IsHigh(Output)!=(Reference(v)==1))
                throw new InvalidOperationException(kind+" CMOS truth failed for "+v);
            if(state.IsHigh(Output))truth|=1u<<v;
        }
        Truth=truth;
        Audit();
    }

    // Reachability through the conducting channels. Current direction is not
    // imposed on the channel. Bulk connections are separate from the channel.
    private SwitchState Settle(int mask,bool high,int old)
    {
        ulong levels=2UL|((ulong)(mask&7)<<2)|(high?1UL<<Clock:0),known=63,active=0;
        static void Put(ref ulong bits,int bit,bool on){
            if(on)bits|=1UL<<bit;else bits&=~(1UL<<bit);
        }
        if(Kind==Kind.FlipFlop){
            Put(ref levels,Q,old!=0);Put(ref levels,qb,old==0);
            Put(ref levels,qm,old!=0);Put(ref levels,qmb,old==0);
            known|=(1UL<<Q)|(1UL<<qb)|(1UL<<qm)|(1UL<<qmb);
        }
        void Phase(bool clock){
            Put(ref levels,Clock,clock);
            for(int step=0;step<24;step++){
                ulong before=levels;
                active=0;
                foreach(var g in Groups){
                    ulong pos=2,neg=1;
                    for(int j=g.First;j<g.End;j++){
                        var t=Devices[j];
                        if((known&(1UL<<t.Gate))==0)throw new InvalidOperationException("Unresolved MOS gate");
                        if(((levels&(1UL<<t.Gate))!=0)!=t.P)active|=1UL<<j;
                    }
                    for(int k=0;k<=g.Inputs.Length;k++){
                        for(int j=g.First;j<g.End;j++){
                            if((active&(1UL<<j))==0)continue;
                            var t=Devices[j];ulong channel=(1UL<<t.Source)|(1UL<<t.Drain);
                            if((pos&channel)!=0)pos|=channel;
                            if((neg&channel)!=0)neg|=channel;
                        }
                    }
                    if((pos&neg)!=0)throw new InvalidOperationException("CMOS supply contention");
                    ulong y=1UL<<g.Output;
                    if(((pos|neg)&y)==0)throw new InvalidOperationException("Floating logic output");
                    known|=y;Put(ref levels,g.Output,(pos&y)!=0);
                    foreach(int s in g.Internal){
                        ulong b=1UL<<s;
                        Put(ref known,s,((pos|neg)&b)!=0);Put(ref levels,s,(pos&b)!=0);
                    }
                }
                if(before==levels)return;
            }
            throw new InvalidOperationException("Latches did not settle");
        }
        Phase(false);if(high)Phase(true);
        return new(levels,known,active);
    }
    public SwitchState Simulate(int mask)=>Settle(mask,(mask&8)!=0,mask>>4&1);
    public void Audit()
    {
        ulong on=0,off=0;
        for(int i=0;i<Devices.Length;i++){
            var t=Devices[i];
            if(t.Body!=(t.P?Vdd:Ground)||t.Source==t.Drain||t.Gate<2||t.Group<0||t.Group>=Groups.Length||
               t.Source>=Names.Length||t.Drain>=Names.Length||t.Gate>=Names.Length)
                throw new InvalidOperationException("Bad MOS terminals");
        }
        for(int v=0;v<Vectors.Length;v++){
            var state=Vectors[v];on|=state.On;off|=~state.On&AllMask;
            foreach(var group in Groups){
                bool zeros=group.Inputs.Any(k=>!state.IsHigh(k));
                if(state.IsHigh(group.Output)!=zeros)throw new InvalidOperationException("NAND cell disagrees with resolved switches");
            }
            for(int i=0;i<Count;i++){
                var t=Devices[i];
                if(!state.IsKnown(t.Gate)||state.Conducts(i)!=(state.IsHigh(t.Gate)!=t.P))
                    throw new InvalidOperationException("Channel state mismatch");
                if(state.Conducts(i)&&(state.IsKnown(t.Source)!=state.IsKnown(t.Drain)||state.IsHigh(t.Source)!=state.IsHigh(t.Drain)))
                    throw new InvalidOperationException("Conducting channel failed");
            }
            if(Kind==Kind.FlipFlop&&(state.IsHigh(Q)==state.IsHigh(qb)||state.IsHigh(qm)==state.IsHigh(qmb)))
                throw new InvalidOperationException("Latch complements disagree");
        }
        if(on!=AllMask||off!=AllMask)throw new InvalidOperationException("Some MOS not switched in isolated-cell vectors");
    }
}
public static class Cells
{
    public static readonly CellDesign[] All=Enum.GetValues<Kind>().Select(k=>new CellDesign(k)).ToArray();
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static CellDesign Of(Kind k)=>All[(int)k];
}

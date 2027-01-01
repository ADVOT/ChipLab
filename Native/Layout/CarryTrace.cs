using ChipLab.Engine;
namespace ChipLab.Silicon;

public readonly record struct GateChange(int Group,int Time,int From,int To);
public sealed record TraceSignal(int Unit,int Instance,int Net,int Input,int Final,bool Used)
{
    public readonly List<GateChange> Changes=[];
    public bool Present=>Net>=0;
}
// Observe the *actual* OR and sum XOR outputs. Carry time means the event
// published on that net, not an inferred bit time or a computed carry formula.
public sealed class CarryTrace
{
    public readonly Propagation Wave;
    public readonly TraceSignal[] Sums=new TraceSignal[32],Carries=new TraceSignal[32];
    public readonly uint A,B,Sum;
    public readonly int Cin,Last;
    public readonly Part Adder;
    public int At(int group)=>Wave.Timed?Wave.Times[group]:group+1;
    public CarryTrace(Propagation wave){
        Wave=wave;
        var state=wave.Physical;var f=state.F;
        if(state.Epoch!=wave.Epoch||f.Source.Cpu==null)throw new InvalidDataException("过期的传播记录");
        Adder=f.Cpu.Sub("ALU").Child!.Parts.Single(p=>p.Name=="Adder");
        A=f.Word(Adder.Port(0));B=f.Word(Adder.Port(1));Sum=f.Word(Adder.Port(2));
        var watch=new Dictionary<int,TraceSignal>();
        int Find(int bit,Kind type,int skip=0){
            for(int i=Adder.First;i<Adder.End;i++)if(f.Units[i].Lane==bit&&f.Units[i].Kind==type&&skip--==0)return i;
            throw new InvalidDataException("ALU 进位门缺失");
        }
        TraceSignal Bind(int u){
            int j=state.PickOf(u);
            if(j<0)return new(u,-1,-1,-1,-1,false);
            var c=state.Die.Chips[j];
            int n=c.Nets[c.M.OutPins.Single()];
            if(n<2||state.Die.Driver[n]!=j||state.WireOf[n]!=f.Units[u].Y||
               state.Signals[n]!=f.Values[f.Units[u].Y])throw new InvalidDataException("物理进位索引不一致 "+c.Name);
            var sig=new TraceSignal(u,j,n,state.Prior[n],state.Signals[n],state.Stages[j]!=0);
            watch.Add(n,sig);
            return sig;
        }
        for(int bit=0;bit<32;bit++){
            int x=Find(bit,Kind.Xor),s=Find(bit,Kind.Xor,1),c=Find(bit,Kind.Or);
            if(f.Units[s].A!=f.Units[x].Y||f.Units[s].Y!=Adder.Port(2)[bit]||
                bit!=0&&f.Units[s].B!=f.Units[Carries[bit-1].Unit].Y)
                throw new InvalidDataException("不是相连的进位链");
            if(bit==0)Cin=f.Values[f.Units[s].B];
            Sums[bit]=Bind(s);Carries[bit]=Bind(c);
        }
        if(Sums.Any(t=>!t.Present)||Carries.Take(31).Any(t=>!t.Present))
            throw new InvalidDataException("此版图不含完整的 ALU 和位与进位链");
        if(Sum!=unchecked(A+B+(uint)Cin))throw new InvalidDataException("ALU 进位结果与输入不一致");
        for(int g=0;g<wave.Count;g++){
            foreach(var e in wave.Waves[g])if(watch.TryGetValue(e.Net,out var t)){
                int old=t.Changes.Count==0?t.Input:t.Changes[^1].To;
                if(old!=e.Before||e.Before==e.After)throw new InvalidDataException("进位波形不连续");
                Last=At(g);
                t.Changes.Add(new(g,Last,e.Before,e.After));
            }
        }
        foreach(var t in watch.Values)
            if((t.Changes.Count==0?t.Input:t.Changes[^1].To)!=t.Final)
                throw new InvalidDataException("进位波形没有收敛到采样终值");
    }
}

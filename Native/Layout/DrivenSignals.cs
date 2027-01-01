namespace ChipLab.Silicon;

// Invert only proven node bindings. A routed alias can appear at its
// original source and again after one or more inserted buffers. The source
// is the reading for a logical bus. Receiver pins are read separately.
public sealed class DrivenSignals
{
    readonly int[] nets;
    readonly PhysicalState s;
    public DrivenSignals(PhysicalState state){
        s=state;
        nets=Enumerable.Repeat(-1,s.F.Values.Length).ToArray();
        foreach(var (wire,value) in s.Plan.Constants)nets[wire]=value;
        for(int n=2;n<s.WireOf.Length;n++){
            int wire=s.WireOf[n];if(wire<0)continue;
            int j=s.Die.Driver[n];
            if(j<0||s.ProgramIndex[j]>=0||s.UnitOf[j]>=0&&s.PickOf(s.UnitOf[j])==j){
                int old=nets[wire];
                if(old>=2&&old!=n&&s.Signals[old]!=s.Signals[n])
                    throw new InvalidDataException("不同驱动映射到同一逻辑结点 "+wire);
                if(old<0||j>=0)nets[wire]=n;
            }
        }
        for(int wire=0;wire<nets.Length;wire++){
            if(nets[wire]<0)nets[wire]=nets[s.Plan.Resolve(wire)];
            if(nets[wire]>=0&&s.Signals[nets[wire]]!=s.F.Values[wire])
                throw new InvalidDataException($"逻辑结点 {wire} 与源网 {s.Die.Nets[nets[wire]]} 不一致");
        }
    }
    public int Net(int wire)=>(uint)wire<nets.Length?nets[wire]:-1;
    public uint? Read(int[] bus,byte[] levels){
        if(bus.Length>32)throw new ArgumentException("需要 1 到 32 位总线");
        uint value=0;
        for(int i=0;i<bus.Length;i++){
            int n=Net(bus[i]);if(n<0)return null;
            value|=(uint)levels[n]<<i;
        }
        return value;
    }
    public bool Changed(int[] bus,byte[] after,byte[] before){
        foreach(int wire in bus)if(Net(wire) is int n&&n>=0&&before[n]!=after[n])return true;
        return false;
    }
}

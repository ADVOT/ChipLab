using ChipLab.Engine;

namespace ChipLab.Silicon;

public enum ImpactKind { Output, D, ClearedD, Clock, Reset, Masked }
public readonly record struct ImpactStop(ImpactKind Kind,int Cell,int Pin,int Net,string Port="");
public readonly record struct ImpactLink(int Driver,int Net,int Load,int Pin,int OtherChanges);

// A static Boolean difference of the *entire* routed combinational function.
// Hold Q fixed, force exactly one resolved net at its driver, and reevaluate
// the fanout in topological order. Reconvergent inputs move simultaneously.
// No mutation of the CPU, physical state, clock, or propagation replay.
public sealed class NetImpact
{
    public PhysicalState State{get;}
    public Die Die=>State.Die;
    public int Epoch{get;}
    public int Source{get;}
    public byte[] Original{get;}
    public byte[] Trial{get;}
    public int[] Changed{get;}
    public ImpactStop[] Stops{get;}
    public int[] Depth{get;}
    public int AffectedMosGates{get;}
    public int Visited{get;}
    public int ChangedInputs(Placement c){
        int n=0;
        foreach(int p in c.M.InPins)if(Different(c.Nets[p]))n++;
        return n;
    }
    public bool Different(int n)=>n>=0&&Original[n]!=Trial[n];
    public bool ControlAffected=>Stops.Any(z=>z.Kind is ImpactKind.Clock or ImpactKind.Reset);
    public bool Fresh=>State.Epoch==Epoch;
    public NetImpact(PhysicalState state,int source){
        if(source<2||source>=state.Die.Nets.Length||state.Epoch==0)
            throw new ArgumentOutOfRangeException(nameof(source),"只允许选择已求值的数字信号网");
        State=state;Source=source;Epoch=state.Epoch;
        Original=(byte[])state.Signals.Clone();Trial=(byte[])Original.Clone();
        Depth=new int[Original.Length];
        Trial[source]^=1;
        var changed=new List<int>{source};
        var probes=new List<ImpactStop>();
        var touched=new bool[Die.Chips.Length];
        void Mark(int n){foreach(int j in Die.Loads[n])touched[j]=true;}
        Mark(source);
        int count=0,flips=0;
        void Compare(Placement c){
            count++;
            var u=c.State(Original);var v=c.State(Trial);
            foreach(var m in c.M.Mos)if(u[m.Gate]!=v[m.Gate])flips++;
        }
        foreach(int j in Die.Order){
            if(!touched[j])continue;
            var c=Die.Chips[j];
            int depth=0,first=-1;
            foreach(int pin in c.M.InPins){
                int n=c.Nets[pin];
                if(!Different(n))continue;
                if(first<0||Depth[n]>depth){first=pin;depth=Depth[n];}
            }
            if(first<0)throw new InvalidDataException("没有变化的输入 "+c.Name);
            Compare(c);
            var local=c.State(Trial);
            bool effect=false;
            foreach(int k in c.M.OutPins){
                int n=c.Nets[k];if(n<0)continue;
                if(n==source||local[k] is <0 or >1||Die.Driver[n]!=j)
                    throw new InvalidDataException("非法组合传播 "+c.Name);
                if(Original[n]==local[k])continue;
                Trial[n]=(byte)local[k];Depth[n]=depth+1;
                effect=true;changed.Add(n);Mark(n);
            }
            if(!effect)probes.Add(new(ImpactKind.Masked,j,first,c.Nets[first]));
        }
        foreach(int j in Die.Storage){
            if(!touched[j])continue;
            var c=Die.Chips[j];var m=c.M;
            Compare(c);
            void Probe(int pin,ImpactKind kind){
                if(pin>=0&&Different(c.Nets[pin]))probes.Add(new(kind,j,pin,c.Nets[pin]));
            }
            Probe(m.Clock,ImpactKind.Clock);Probe(m.Clear,ImpactKind.Reset);
            bool held=m.Clear>=0&&(Original[c.Nets[m.Clear]]==0||Trial[c.Nets[m.Clear]]==0);
            Probe(m.D,held?ImpactKind.ClearedD:ImpactKind.D);
        }
        foreach(var port in state.Plan.Ports){
            if(!port.Output)continue;
            for(int i=0;i<port.Bits.Length;i++){
                string name=port.At(i);int n=Die.Header.Ports[name];
                if(Different(n))probes.Add(new(ImpactKind.Output,-1,-1,n,name));
            }
        }
        Changed=changed.ToArray();Stops=probes.ToArray();
        Visited=count;AffectedMosGates=flips;
    }
    public int[] ChangedPins(int j){
        var c=Die.Chips[j];
        return c.M.InPins.Where(p=>Different(c.Nets[p])).ToArray();
    }
    // Return one actual chain. With simultaneous changes, any other inputs
    // are reported explicitly. A chain does not establish a unique cause.
    public ImpactLink[] Path(ImpactStop stop){
        var items=new List<ImpactLink>();
        int n=stop.Net,sink=stop.Cell,pin=stop.Pin;
        while(true){
            int j=Die.Driver[n];
            if(!Different(n))throw new InvalidDataException("路径离开差异网");
            int extra=sink<0?0:ChangedInputs(Die.Chips[sink])-1;
            items.Add(new(j,n,sink,pin,extra));
            if(n==Source)break;
            if(j<0||Die.Chips[j].M.Sequential)throw new InvalidDataException("无法回溯源网");
            var c=Die.Chips[j];var pins=ChangedPins(j);
            if(pins.Length==0)throw new InvalidDataException("找不到上游");
            sink=j;pin=pins.MaxBy(p=>Depth[c.Nets[p]]);
            if(Depth[c.Nets[pin]]+1!=Depth[n])throw new InvalidDataException("组合逻辑级数不符");
            n=c.Nets[pin];
        }
        items.Reverse();
        return items.ToArray();
    }
    public string Endpoint(ImpactStop point){
        if(point.Cell<0)return point.Port;
        var c=Die.Chips[point.Cell];
        if(point.Kind==ImpactKind.Masked)return c.Name+"    "+c.M.Name;
        int program=State.ProgramIndex[c.Index];
        if(program>=0)return $"IM[{program/32}].{program%32}";
        int u=State.UnitOf[c.Index];
        if(u<0)return c.Name;
        var f=State.F;int wire=f.Units[u].Y;
        string? Match(int[] bus,string label){
            int k=Array.IndexOf(bus,wire);
            return k<0?null:bus.Length==1?label:$"{label}[{k}]";
        }
        if(f.Source.Cpu!=null){
            var grf=f.Cpu.Child("GRF-32");
            for(int r=1;r<32;r++)if(Match(grf.Bus("R"+r.ToString("00")),Asm.R(r)) is string dest)return dest;
            foreach(var p in f.Cpu.Parts)if(p.Name=="Tunnel"&&p.Label!=""&&Match(p.Port(0),p.Label) is string l)return l;
        }
        if(f.SystemBus is {} sys)
            foreach(var (label,bits) in sys.Wires)if(Match(bits,label) is string l)return l;
        var owner=f.Owner(u);
        foreach(var memory in f.MainRam){
            if(memory.Part!=owner)continue;
            for(int i=0;i<memory.Rows.Length;i++)if(Match(memory.Rows[i],$"RAM[{i}]") is string addr)return addr;
        }
        var parent=owner.Parent;
        string block=parent.Owner?.Label??"";
        if(block.Length==0)block=parent.Name;
        return block+" / "+owner.Title+" · "+f.Units[u].Lane;
    }
}

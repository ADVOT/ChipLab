using ChipLab.Silicon;
namespace ChipLab.Desktop;

// Reverse index from a teaching gate/ROM bit to ALL its mapped instances.
// Never infer a cell from visual proximity, similar instance numbers, or
// coincident signal values. Owned auxiliary gates and buffers are distinct.
sealed class CircuitJoin
{
    public readonly PhysicalState State;
    public Die Die=>State.Die;
    public readonly DrivenSignals Driven;
    readonly Dictionary<int,List<int>> extra=[];
    readonly Dictionary<int,List<int>> program=[];
    readonly Dictionary<int,int> programSource=[];
    readonly HashSet<int> planned;
    public readonly int Owned,Helpers,Missing,StorageBits;
    public CircuitJoin(PhysicalState state){
        State=state;Driven=new(state);
        planned=new(state.Plan.Indices);
        int tagged=0,helpers=0;
        foreach(var c in Die.Chips){
            int j=c.Index;
            if(state.UnitOf[j] is int u&&u>=0){
                if(!planned.Contains(u)||u>=state.F.Units.Length)throw new InvalidDataException("门实例超出当前蓝图");
                if(state.PickOf(u)==j){
                    if(c.M.OutPins.Length!=1||c.Nets[c.M.OutPins[0]] is int net&&net>=0&&state.WireOf[net]!=state.F.Units[u].Y)
                        throw new InvalidDataException(c.Name+" 的输出与底版位不符");
                    tagged++;
                }else{
                    if(!extra.TryGetValue(u,out var list))extra.Add(u,list=[]);
                    list.Add(j);helpers++;
                }
            }else if(state.ProgramIndex[j] is int pos&&pos>=0){
                int w=state.Plan.ProgramBits[pos];
                if(!program.TryGetValue(w,out var list))program.Add(w,list=[]);
                list.Add(j);
                if(c.M.Sequential&&state.Qwire[j]==w)programSource.Add(w,j);
            }
        }
        Owned=tagged;Helpers=helpers;StorageBits=programSource.Count;
        Missing=planned.Count(j=>state.PickOf(j)<0);
    }
    public int Main(int u)=>State.PickOf(u);
    public int Memory(int wire)=>programSource.GetValueOrDefault(wire,-1);
    public bool InPlan(int gate)=>planned.Contains(gate);
    public int[] Matches(int u){
        int j=Main(u);var a=extra.GetValueOrDefault(u);
        if(a==null)return j<0?[]:[j];
        return j<0?a.ToArray():[j,..a];
    }
    public int[] MemoryGroup(int wire)=>program.TryGetValue(wire,out var list)?list.ToArray():[];
    public int Teacher(int j)=>(uint)j<State.UnitOf.Length?State.UnitOf[j]:-1;
    public int OriginalOf(int net)=>(uint)net<State.WireOf.Length?State.WireOf[net]:-1;
    public int ProgramWire(int j)=>State.ProgramIndex[j] is int k&&k>=0?State.Plan.ProgramBits[k]:-1;
    public int Driver(int wire){
        int n=Driven.Net(wire);return n>=2?Die.Driver[n]:-1;
    }
    public string Mapping(int gate,int instance=-1){
        if(gate<0)return instance<0?"端口或线别名":ProgramWire(instance)>=0?"装载链 · 指令位":
            Die.Chips[instance].M.Auxiliary?"无逻辑功能的物理单元":"布线或辅助单元 · 无独立原图门";
        int j=Main(gate);int count=Matches(gate).Length;
        if(j<0)return count>0?"仅辅助实例":!planned.Contains(gate)?"不在当前芯片范围":"未保留独立实例";
        if(instance>=0&&Teacher(instance)!=gate)return "间接连通 · 非同一门";
        if(count>1)return "组合对应 · "+count+" 个实例";
        if(State.Plan.Bound(gate)!=State.F.Units[gate])return "输入折叠 · 保留输出";
        return "位输出直接对应";
    }
    // A register illustration with an explicit feedback MUX is legal only
    // if that exact physical arm, select pin, D and return path are present.
    // DriverSource collapses audited non-inverting buffer chains, never gates.
    public sealed record Feedback(int Mux,int Dff,int HoldPin,int DataPin,int SelPin,int OutPin,int DPin,int QPin,int[] ToData,int[] Return);
    int[]? ThroughBuffers(int start,int target){
        if(start<2||target<2)return null;
        var path=new List<int>();
        for(int n=target;n!=start;){
            int j=Die.Driver[n];if(j<0||path.Count>128||path.Contains(j))return null;
            var cell=Die.Chips[j];var m=cell.M;
            if(m.InPins.Length!=1||m.OutPins.Length!=1||!m.Name.Contains("buf")||m.Name.Contains("inv"))return null;
            path.Add(j);n=cell.Nets[m.InPins[0]];if(n<2)return null;
        }
        path.Reverse();return path.ToArray();
    }
    public Feedback? Loop(int u){
        int j=Main(u);if(j<0||!extra.TryGetValue(u,out var more))return null;
        var q=Die.Chips[j];
        if(!q.M.Sequential||q.M.OutPins.Length!=1)return null;
        int d=Array.IndexOf(q.M.Pins,"D"),y=q.M.OutPins[0];if(d<0)return null;
        foreach(int index in more){
            var m=Die.Chips[index];if(!m.M.Name.StartsWith("mux2_")||m.M.OutPins.Length!=1)continue;
            int a=Array.IndexOf(m.M.Pins,"A0"),b=Array.IndexOf(m.M.Pins,"A1"),sel=Array.IndexOf(m.M.Pins,"S"),x=m.M.OutPins[0];
            if(a<0||b<0||sel<0)continue;
            var path=ThroughBuffers(m.Nets[x],q.Nets[d]);var loop=ThroughBuffers(q.Nets[y],m.Nets[a]);
            if(path==null||loop==null)continue;
            return new(index,j,a,b,sel,x,d,y,path,loop);
        }
        return null;
    }
}

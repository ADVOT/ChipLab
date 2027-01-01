namespace ChipLab.Silicon;

// A receiver, not a wire centroid. Each edge is at an actual physical input
// and uses its SDF row. Interconnects may branch. Cells change polarity.
public readonly record struct ClockHop(int Net,int Source,int Target,int Pin,int Row,bool Inverts,bool Last);
public readonly record struct ClockArc(ClockHop Hop,bool Positive,bool After,int DrivePs,int PinPs,int ExitPs){
    public int WirePs=>PinPs-DrivePs;
    public int CellPs=>ExitPs-PinPs;
}
public readonly record struct ClockExtent(int First,int FirstPs,int Last,int LastPs,int Total){
    public int Spread=>LastPs-FirstPs;
}
public sealed class ClockTree
{
    public readonly Die Die;
    public readonly DelayAtlas Timing;
    public readonly Terminal Port;
    public readonly Dictionary<int,ClockHop> Receivers=[];
    public readonly Dictionary<int,List<int>> Branches=[];
    public readonly Dictionary<int,int> Leaves=[];
    public readonly List<ClockHop> Unloaded=[];
    public readonly List<int> Protection=[];
    public int Depth{get;private set;}
    public ClockTree(DelayAtlas timing,PortMap ports){
        Timing=timing;Die=timing.Die;
        Port=ports.Terminals.Single(p=>p.Name=="clk");
        if(Port.Net!=Die.Header.Ports["clk"]||Port.Direction!="INPUT"||Die.Storage.Length==0)
            throw new InvalidDataException("没有匹配的物理时钟输入");
        foreach(int j in Die.Storage){
            var c=Die.Chips[j];int hop=c.Index,levels=0;
            while(hop>=0){
                if(!Receivers.TryGetValue(hop,out var item)){
                    var q=Die.Chips[hop];var m=q.M;
                    bool leaf=m.Sequential;
                    if(!leaf&&(m.InPins.Length!=1||m.OutPins.Length!=1||
                        m.States[0][m.OutPins[0]]==m.States[1][m.OutPins[0]]))
                        throw new InvalidDataException("时钟路径中有多输入门或常量 "+q.Name);
                    int pin=leaf?m.Clock:m.InPins[0],n=q.Nets[pin],up=Die.Driver[n];
                    if(n<2||up<0&&n!=Port.Net||up>=0&&Die.Chips[up].M.Sequential)
                        throw new InvalidDataException("不完整的时钟路径 "+q.Name);
                    int row=Timing.First[hop]+Array.IndexOf(m.InPins,pin);
                    bool negative=!leaf&&m.States[0][m.OutPins[0]]==1;
                    item=new(n,up,hop,pin,row,negative,leaf);
                    Receivers.Add(hop,item);
                    if(!Branches.TryGetValue(n,out var list))Branches[n]=list=[];
                    list.Add(hop);
                }
                Leaves[hop]=Leaves.GetValueOrDefault(hop)+1;
                hop=item.Source;
                if(++levels>Die.Chips.Length)throw new InvalidDataException("时钟路径成环");
            }
            Depth=Math.Max(Depth,levels);
        }
        if(Branches[Port.Net].Sum(t=>Leaves[t])!=Die.Storage.Length)throw new InvalidDataException("接收端数量不匹配");
        foreach(var (n,targets) in Branches)
            foreach(int sink in Die.Loads[n].Distinct()){
                if(targets.Contains(sink))continue;
                var c=Die.Chips[sink];var m=c.M;
                if(m.Auxiliary&&m.Mos.Length==0){Protection.Add(sink);continue;}
                // CTS may add a real buffer for its input load alone. Count
                // these as receivers of metal, never as clocked storage.
                if(m.InPins.Length!=1||m.OutPins.Length!=1||m.Sequential||c.Nets[m.OutPins[0]]>=0||
                    m.States[0][m.OutPins[0]]==m.States[1][m.OutPins[0]])
                    throw new InvalidDataException("时钟分支还有其他用途 "+c.Name);
                Unloaded.Add(new(n,Die.Driver[n],sink,m.InPins[0],Timing.First[sink],m.States[0][m.OutPins[0]]==1,false));
            }
    }
    public ClockArc[] Trace(int endpoint,int corner,bool rise=true){
        if(!Receivers.ContainsKey(endpoint))throw new ArgumentOutOfRangeException(nameof(endpoint));
        int depth=0;
        for(int k=endpoint;k>=0;k=Receivers[k].Source)depth++;
        var result=new ClockArc[depth];
        for(int k=endpoint,n=depth;k>=0;k=Receivers[k].Source)
            result[--n]=new(Receivers[k],false,false,0,0,0);
        int ps=0;bool pol=rise;
        foreach(ref var q in result.AsSpan()){
            var hop=q.Hop;var a=Timing.Arc[corner][hop.Row];
            bool dir=pol^hop.Inverts;
            int pin=ps+a.Wire(pol),delivery=hop.Last?pin:pin+a.IoPath(dir);
            q=new(hop,pol,dir,ps,pin,delivery);
            ps=delivery;pol=dir;
        }
        if(result[^1].Hop.Last&&(pol!=rise||rise&&ps!=Timing.ClockAt[corner][endpoint]))
            throw new InvalidDataException("逐段时钟回查与正向传播不一致");
        return result;
    }
    public Dictionary<int,ClockArc> Times(int corner,bool rise=true){
        var map=new Dictionary<int,ClockArc>(Receivers.Count);
        ClockArc Visit(int target){
            if(map.TryGetValue(target,out var r))return r;
            var h=Receivers[target];
            var prev=h.Source<0?default:Visit(h.Source);
            bool pol=h.Source<0?rise:prev.After,dir=pol^h.Inverts;
            int ps=prev.ExitPs;var a=Timing.Arc[corner][h.Row];
            int pin=ps+a.Wire(pol);
            r=new(h,pol,dir,ps,pin,h.Last?pin:pin+a.IoPath(dir));
            map.Add(target,r);
            return r;
        }
        foreach(int j in Die.Storage){
            var t=Visit(j);
            if(t.Positive!=rise||rise&&t.PinPs!=Timing.ClockAt[corner][j])throw new InvalidDataException("时钟树端点偏差");
        }
        return map;
    }
    public ClockExtent Bounds(Dictionary<int,ClockArc> times){
        int a=Die.Storage.MinBy(j=>times[j].PinPs),b=Die.Storage.MaxBy(j=>times[j].PinPs);
        return new(a,times[a].PinPs,b,times[b].PinPs,Die.Storage.Length);
    }
    public Conductor Geometry(int net)=>new(Die,net,net==Port.Net?Port:null);
    // A real path from a driving diffusion (or clock port) to a receiving
    // gate. No conductive short is claimed through a buffer from A to X.
    public MaskWalk Walk(ClockHop hop,Conductor? wire=null){
        wire??=Geometry(hop.Net);
        if(wire.Die!=Die||wire.Net!=hop.Net||wire.ComponentCount!=1||wire.OpenCuts!=0)
            throw new InvalidDataException("时钟线网存在断口 "+wire.Name);
        var start=hop.Source<0?wire.Ends.Single(x=>x.IsPort):
            wire.Ends.First(t=>t.Cell==hop.Source&&t.Side is 'D' or 'S');
        var stop=wire.Ends.First(a=>a.Cell==hop.Target&&a.Node==hop.Pin&&a.Side=='G');
        var path=wire.Path(start,stop);
        if(path.Length<1||path[0]!=start.Tile||path[^1]!=stop.Tile)throw new InvalidDataException("时钟导电路径不完整");
        return new(wire,start,stop,path);
    }
}

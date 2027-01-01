namespace ChipLab.Silicon;

// An annotated digital replay between two verified states. Q *data* is fixed by
// the sampling model. Arrival times come from the actual CTS, pin capacitances,
// slew and interconnect extraction encoded in SDF. The timing reference is
// CLCLK, virtual on combinational macros. The default interface boundary
// is checked against each exported SDC, per port, including external reset.
public sealed partial class Propagation
{
    public DelayAtlas? Timing{get;}
    public bool Timed=>Timing!=null;
    public const int InterfaceMinPs=2500;
    public int InputDelayPs{get;}
    public int Corner{get;}
    public readonly List<int> Times=[];
    public int TimePs=>Index<0||!Timed?0:Times[Index];
    public int Cancelled{get;private set;}
    public int ZeroArcs{get;private set;}
    public int LastTime=>Times.Count==0?0:Times[^1];
    public int ChangedCells=>Timed&&Index>=0?pinSteps[Index].Length:0;
    public bool LocalChange(int i)=>Timed&&codes[i]!=beforeCodes[i];
    public int[] DeviceState(Placement cell,bool old=false)=>Timed?cell.M.States[(old?beforeCodes:codes)[cell.Index]]:cell.State(old?Before:Levels);
    readonly record struct PinState(int Index,int Before,int After);
    readonly List<PinState[]> pinSteps=[];
    int[] codes=[],beforeCodes=[];
    // A negative input bit denotes a drive event. A sink has a physical pin id.
    readonly record struct Event(int Target,int Bit,int Row,int Stamp,byte Value,int Parent);
    readonly record struct Arrival(int Instance,int Ordinal,int DriverGroup);
    readonly List<Arrival[]> inputsByGroup=[];
    void BuildTimed(DelayAtlas table,int corner){
        var s=Physical;var die=s.Die;var chips=die.Chips;
        if(table.Die!=die||(uint)corner>8)throw new ArgumentException("不同版图或无效时序角");
        var delays=table.Arc[corner];
        int nets=Levels.Length;
        var queue=new PriorityQueue<Event,long>();
        var requested=(byte[])Levels.Clone();
        var revision=new int[nets];
        var arrivals=new int[table.Header.Rows];
        var marks=new int[chips.Length];
        var previous=new int[chips.Length];
        var affected=new List<int>();
        var changes=new List<Transition>();
        var local=new List<PinState>();
        var delivered=new List<Arrival>();
        codes=new int[chips.Length];beforeCodes=new int[chips.Length];
        for(int i=0;i<codes.Length;i++)codes[i]=chips[i].Vector(Levels);
        // SDF times have 1 ps resolution. A separate causal index handles
        // arcs explicitly reported as zero by STA without inventing a delay.
        static long At(int ps,int delta=0)=>((long)ps<<32)|(uint)delta;
        int serial=0;
        void Touch(int chip){
            if(marks[chip]==serial)return;
            marks[chip]=serial;previous[chip]=codes[chip];affected.Add(chip);
        }
        void Drive(int net,byte v,long when,int causedBy=-1){
            if(requested[net]==v)return;
            requested[net]=v;
            int id=++revision[net];
            if(Levels[net]!=v)queue.Enqueue(new(net,-1,-1,id,v,causedBy),when);
        }
        for(int n=2;n<nets;n++)if(Levels[n]!=s.Signals[n]){
            int j=die.Driver[n];
            if(j<0)Drive(n,s.Signals[n],n==s.ClockPort?0:At(InputDelayPs));
            else if(chips[j].M.Sequential)Drive(n,s.Signals[n],At(table.Launch(corner,j,s.Signals[n]!=0)));
        }
        while(queue.TryPeek(out _,out long stamp)){
            serial++;
            if(serial>4_000_000)throw new InvalidDataException("SDF 传播未收敛");
            int tick=(int)(stamp>>32);
            affected.Clear();changes.Clear();local.Clear();delivered.Clear();
            long Future(int ps)=>ps==0?stamp+1:At(checked(tick+ps));
            while(queue.TryPeek(out var e,out long here)&&here==stamp){
                queue.Dequeue();
                if(e.Bit<0){
                    int n=e.Target;
                    // Inertial gate: a reversed request cancels an unpublished pulse.
                    if(revision[n]!=e.Stamp){Cancelled++;continue;}
                    if(Levels[n]==e.Value)continue;
                    changes.Add(new(n,Levels[n],e.Value,e.Parent));
                    Levels[n]=e.Value;LastChange[n]=Waves.Count;
                    if(Flips[n]<255)Flips[n]++;
                    if(Flips[n]==2)GlitchNets++;
                    var source=die.Driver[n];
                    if(source>=0&&chips[source].M.Sequential){
                        Touch(source);
                        int q=chips[source].M.InPins.Length;
                        codes[source]=(codes[source]&~(1<<q))|(e.Value<<q);
                    }
                    foreach(var p in table.Loads[n]){
                        int delay=delays[p.Row].Wire(e.Value!=0);
                        queue.Enqueue(new(p.Instance,p.Bit,p.Row,e.Stamp,e.Value,Waves.Count),Future(delay));
                    }
                }else{
                    // Transport to each pin. If rise/fall delay asymmetry causes
                    // overtaking, never undo an already arrived later drive.
                    if(arrivals[e.Row]>=e.Stamp){Cancelled++;continue;}
                    arrivals[e.Row]=e.Stamp;
                    int i=e.Target;Touch(i);
                    delivered.Add(new(i,e.Bit,e.Parent));
                    codes[i]=(codes[i]&~(1<<e.Bit))|(e.Value<<e.Bit);
                }
            }
            foreach(int j in affected){
                int mask=previous[j]^codes[j];if(mask==0)continue;
                local.Add(new(j,previous[j],codes[j]));
                var c=chips[j];var m=c.M;
                if(m.Sequential||m.OutPins.Length==0)continue;
                var now=m.States[codes[j]];
                foreach(int o in m.OutPins){
                    int n=c.Nets[o];if(n<0||requested[n]==now[o])continue;
                    int delay=0;
                    for(int i=0;i<m.InPins.Length;i++)if((mask&(1<<i))!=0)
                        delay=Math.Max(delay,delays[table.First[j]+i].IoPath(now[o]!=0));
                    if(delay==0)ZeroArcs++;
                    Drive(n,(byte)now[o],Future(delay),Waves.Count);
                }
            }
            if(changes.Count==0&&local.Count==0)continue;
            inputsByGroup.Add(delivered.ToArray());
            Times.Add(tick);pinSteps.Add(local.ToArray());Waves.Add(changes.ToArray());
            Transitions+=changes.Count;
        }
        if(!Levels.AsSpan().SequenceEqual(s.Signals))throw new InvalidDataException("SDF 驱动端终值不等于已核对稳态");
        for(int i=0;i<chips.Length;i++)if(codes[i]!=chips[i].Vector(Levels))
            throw new InvalidDataException("SDF 接收端终值错误 "+chips[i].Name);
    }
    public void SeekTime(int ps){
        if(!Timed)throw new InvalidOperationException("δ 没有物理时长");
        if(ps<0){Seek(-1);return;}
        int l=0,r=Times.Count;
        while(l<r){int m=(l+r)>>1;if(Times[m]<=ps)l=m+1;else r=m;}
        Seek(l-1);
    }
    public IEnumerable<int> ActiveCells(){
        if(Index<0)yield break;
        var emitted=new HashSet<int>();
        if(Timed)foreach(var p in pinSteps[Index]){if(emitted.Add(p.Index))yield return p.Index;}
        foreach(var e in Waves[Index]){
            int j=Physical.Die.Driver[e.Net];if(j>=0&&emitted.Add(j))yield return j;
        }
    }
    public int FindLocal(int chip,int direction){
        if(!Timed||chip<0)return Math.Clamp(Index+direction,-1,Count-1);
        var c=Physical.Die.Chips[chip];
        for(int j=Index+direction;j>=0&&j<Count;j+=direction){
            foreach(var e in pinSteps[j])if(e.Index==chip)return j;
            foreach(var e in Waves[j])foreach(int pin in c.M.OutPins)if(c.Nets[pin]==e.Net)return j;
        }
        return direction<0?-1:Count-1;
    }
}

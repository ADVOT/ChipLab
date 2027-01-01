namespace ChipLab.Silicon;

// The slow reference ClockDie proves the reset and shift cones on every die.
// This accelerator is used only after deassertion of rst. All FF read before
// any Q is changed. Re-evaluate the transitive fanout of changed pins/Q until
// the combinational DAG is quiescent. No propagation delay is inferred here.
public sealed class SequentialPort
{
    public readonly ClockDie Clock;
    public readonly Die Die;
    readonly int[] qOf, clocks;
    readonly HashSet<int> pending=[];
    readonly Queue<int> events=[];
    readonly bool[] queued;
    readonly int root;
    readonly byte[] off,on;
    public byte[] Levels=>Clock.V;
    public int Cycle{get;private set;}
    public int Audits{get;private set;}
    public long Evaluations{get;private set;}
    public SequentialPort(ClockDie clock){
        Clock=clock;Die=clock.Die;
        queued=new bool[Die.Chips.Length];
        root=clock.Index("clk");
        var touched=new bool[Levels.Length];touched[root]=true;
        qOf=new int[queued.Length];
        foreach(var f in clock.Storage)qOf[f.Cell]=f.Q;
        // Certify that the clock-only cone has no mixed data inputs. Its
        // levels then depend solely on the clock pin for every future edge.
        foreach(int i in Die.Order){
            var c=Die.Chips[i];
            if(!c.M.InPins.Any(j=>touched[c.Nets[j]]))continue;
            if(c.M.InPins.Any(j=>c.Nets[j]>1&&!touched[c.Nets[j]]))
                throw new InvalidDataException("时钟网与数据混合 "+c.Name);
            foreach(int j in c.M.OutPins)if(c.Nets[j]>=0)touched[c.Nets[j]]=true;
        }
        foreach(var q in Clock.Storage)if(!touched[q.Clk]||touched[q.D]||touched[q.ResetN])
            throw new InvalidDataException("时钟分离检查失败");
        clocks=Enumerable.Range(0,touched.Length).Where(n=>touched[n]).ToArray();
        off=new byte[Levels.Length];on=new byte[Levels.Length];
        Clock.Phase(true);foreach(int n in clocks)on[n]=Levels[n];
        Clock.Phase(false);foreach(int n in clocks)off[n]=Levels[n];
    }
    public void Boot(uint[] words,bool ones){
        Clock.ColdLoad(words,ones);
        events.Clear();Array.Clear(queued);pending.Clear();
        foreach(int q in Clock.Sample())pending.Add(q);
        Cycle=Audits=0;Evaluations=0;
    }
    void Changed(int n){
        foreach(int i in Die.Loads[n]){
            if(queued[i])continue;
            queued[i]=true;events.Enqueue(i);
        }
    }
    void Settle(){
        var v=Levels;
        while(events.TryDequeue(out int i)){
            queued[i]=false;
            var c=Die.Chips[i];var m=c.M;
            if(m.Sequential){
                int q=qOf[i];
                if(v[c.Nets[m.Clock]]!=v[root]||m.Clear>=0&&v[c.Nets[m.Clear]]!=1)
                    throw new InvalidDataException("复位或时钟改变 "+c.Name);
                if(v[c.Nets[m.D]]==v[q])pending.Remove(q);else pending.Add(q);
                continue;
            }
            Evaluations++;
            var state=m.States[c.Vector(v)];
            foreach(int p in m.OutPins){
                int n=c.Nets[p];if(n<0||v[n]==state[p])continue;
                v[n]=checked((byte)state[p]);Changed(n);
            }
        }
    }
    public void Drive(string name,uint value){
        if(Clock.High||name is "clk" or "rst" or "im_load" or "im_serial" or "VPWR" or "VGND")
            throw new ArgumentException("不允许改变 "+name);
        uint old=Clock.Read(name);
        Clock.Drive(name,value);
        uint delta=old^value;
        for(int j=0;delta!=0;j++,delta>>=1)if((delta&1)!=0){
            if(!Die.Header.Ports.TryGetValue($"{name}[{j}]",out int n))n=Clock.Index(name);
            Changed(n);
        }
        Settle();
    }
    public int[] Rise(){
        if(Clock.High)throw new InvalidOperationException("重复上升沿");
        int[] changed=pending.ToArray();Array.Sort(changed);pending.Clear();
        Clock.Toggle(changed);
        foreach(int q in changed){
            // Even a flop whose D did not change needs checking against its new Q.
            int i=Die.Driver[q];if(!queued[i]){queued[i]=true;events.Enqueue(i);}
            Changed(q);
        }
        foreach(int n in clocks)Levels[n]=on[n];
        Settle();Cycle++;
        return changed;
    }
    public void Fall(){
        if(!Clock.High)throw new InvalidOperationException("重复下降沿");
        foreach(int n in clocks)Levels[n]=off[n];
    }
    public void Audit(){
        // Check the whole net vector and the next edge against a deliberately
        // separate full topological pass, including non-interesting cells.
        var previous=Levels.AsSpan().ToArray();
        Clock.Evaluate();
        if(!previous.AsSpan().SequenceEqual(Levels))throw new InvalidDataException("增量求值与全版图复算不符");
        if(!Clock.High&&!pending.SetEquals(Clock.Sample()))throw new InvalidDataException("下一拍寄存器变化不符");
        Audits++;
    }
}

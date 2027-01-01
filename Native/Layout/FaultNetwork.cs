using ChipLab.Engine;
using System.Runtime.CompilerServices;
namespace ChipLab.Silicon;

// A second network starts at a verified low-phase snapshot. Every physical
// pin of the selected die is placed in the graph. For a standalone cut the
// remaining board is the course circuit. The mx dies need no such glue.
// All trajectories have private signals. No frame is written to the source.
public sealed partial class FaultNetwork
{
    const byte X=SwitchTable.X;
    readonly record struct Gate(int A,int B,int C,int D,int Out,byte[] Truth,int Patch=-1){
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Apply(byte[] v,byte[][] replacements){
            var table=Patch>=0&&replacements.Length>0?replacements[Patch]:Truth;
            v[Out]=table[SwitchTable.Code(v[A],v[B],v[C],v[D])];
        }
    }
    readonly record struct Store(int Out,int Data,int Clock,int Reset,int Cell);
    readonly Computer machine;
    readonly PhysicalState state;
    readonly Die die;
    readonly int offset,low,high;
    readonly DeviceFault fault;
    readonly Placement site;
    readonly Gate[] logic,periphery,clockLogic;
    readonly Store[] flops;
    readonly int[] stimuli;
    readonly byte[] seed;
    readonly ModuleAtlas atlas;
    readonly byte[][][] tables;
    readonly bool[] clockConsumer;
    readonly int[] outputs;
    readonly int[][] gpr;
    readonly bool startedHigh;
    readonly bool hasClockPath;
    readonly int first;
    public FaultNetwork(Computer snapshot,Die d,DeviceFault target,int bank=0){
        machine=snapshot.Fork();var f=machine.F;startedHigh=f.High;f.ClockLevel(false);first=machine.Cycle;
        die=d;fault=target;
        if(!Enum.IsDefined(fault.Channel)||!Enum.IsDefined(fault.Exposure)||(uint)target.Cell>=d.Chips.Length)
            throw new ArgumentException("故障条件超出当前版图");
        site=die.Chips[target.Cell];
        if((uint)target.Mos>=site.M.Mos.Length)throw new ArgumentException("所选晶体管不属于该物理实例");
        state=new(d,f,bank);state.Compute();atlas=new(state);
        offset=f.Values.Length;low=offset;high=offset+1;
        seed=new byte[offset+die.Nets.Length];f.Values.CopyTo(seed,0);state.Signals.CopyTo(seed,offset);
        int[] aliases=Enumerable.Repeat(-1,offset).ToArray();
        foreach(var (j,c) in d.Chips.Index()){
            int k=state.UnitOf[j];
            if(k>=0&&state.PickOf(k)==j&&c.M.OutPins.Length==1){
                int n=c.Nets[c.M.OutPins[0]];
                if(n>=2)aliases[f.Units[k].Y]=offset+n;
            }
            if(state.ProgramIndex[j]>=0&&c.M.Sequential)aliases[state.Qwire[j]]=offset+c.Nets[c.M.OutPins[0]];
        }
        byte[] same=SwitchTable.Complete(1,k=>(byte)k);
        var gates=new List<Gate>(die.Order.Length+offset/2);
        var physical=new List<Store>(die.Storage.Length);
        var outside=new List<Gate>();
        void Copy(int from,int to)=>gates.Add(new(from,low,low,low,to,same));
        foreach(var pad in state.Plan.Ports)foreach(var (j,wire) in pad.Bits.Index()){
            int n=offset+die.Header.Ports[pad.At(j)];
            if(!pad.Output)Copy(wire<0?low:wire,n);
            else if(wire>=0&&f.Drivers[wire]>=0)aliases[wire]=n;
        }
        Dictionary<(Master,int),byte[]> masks=[];
        foreach(int j in die.Order){
            var c=d.Chips[j];var m=c.M;
            int At(int i)=>i>=m.InPins.Length?low:offset+c.Nets[m.InPins[i]];
            foreach(int pin in m.OutPins){
                int n=c.Nets[pin];if(n<2)continue;
                if(!masks.TryGetValue((m,pin),out var table))
                    masks[(m,pin)]=table=SwitchTable.Complete(m.InPins.Length,u=>checked((byte)m.States[u][pin]));
                int part=j==target.Cell?Array.IndexOf(m.OutPins,pin):-1;
                gates.Add(new(At(0),At(1),At(2),At(3),offset+n,table,part));
            }
        }
        foreach(int j in die.Storage){
            var c=die.Chips[j];var m=c.M;
            physical.Add(new(offset+c.Nets[m.OutPins.Single()],offset+c.Nets[m.D],offset+c.Nets[m.Clock],
                m.Clear<0?high:offset+c.Nets[m.Clear],j));
        }
        outputs=site.M.OutPins.Where(pin=>site.Nets[pin]>=2).Select(pin=>offset+site.Nets[pin]).ToArray();
        flops=physical.ToArray();
        tables=new byte[3][][];
        for(byte b=0;b<3;b++){
            byte fallback=b;
            tables[b]=site.M.Sequential?[]:site.M.OutPins.Select(pin=>SwitchTable.Faulty(site.M,fault.Mos,target.Channel,pin,fallback)).ToArray();
        }
        // An integrated word-addressed Cache consumes A[11:2]. The
        // per-bit identity buffers for the *other* address bits can be
        // optimized out of the layout. Resolve only provable identities
        // for the teaching probe. They never drive a physical input.
        // Keeping their snapshot value across subsequent clocks is wrong.
        Catalog();
        if(state.Plan.Monolithic){
            var active=new HashSet<int>();
            int Observation(int wire){
                if(aliases[wire]>=0)return aliases[wire];
                int k=f.Drivers[wire];if(k<0)return wire;
                var op=f.Units[k];
                if(op.Kind!=Kind.Buffer||!active.Add(wire))
                    throw new InvalidDataException($"没有可验证的整片观测源 N{wire}  {op.Kind}");
                int bound=Observation(op.A);active.Remove(wire);
                return aliases[wire]=bound;
            }
            foreach(var item in observed)foreach(int w in item.Wires)Observation(w);
            foreach(var words in pins.Values)foreach(int w in words)Observation(w);
        }
        for(int n=0;n<offset;n++)if(aliases[n]>=0&&aliases[n]!=n)Copy(aliases[n],n);
        stimuli=Enumerable.Range(0,offset).Where(n=>f.Drivers[n]==-1&&aliases[n]<0).ToArray();
        if(!state.Plan.Monolithic){
            var lut=Cells.All.ToDictionary(x=>x.Kind,x=>SwitchTable.Complete(x.Kind==Kind.FlipFlop?4:x.InputCount,i=>{
                int vector=x.Kind==Kind.FlipFlop?(i&7)|8|((i&8)<<1):i;
                return (byte)((x.Truth>>vector)&1);
            }));
            foreach(int j in f.EvaluationOrder){
                var c=f.Units[j];if(aliases[c.Y]>=0)continue;
                gates.Add(new(c.A,c.B,c.C,low,c.Y,lut[c.Kind]));
            }
            foreach(int j in f.Storage){
                var c=f.Units[j];if(aliases[c.Y]>=0)continue;
                outside.Add(new(c.A,c.B,c.C,c.Y,c.Y,lut[c.Kind]));
            }
        }
        periphery=outside.ToArray();
        nodeAt=new int[seed.Length];edgeInput=new CaptureLink[flops.Length+periphery.Length];
        Array.Fill(edgeInput,new CaptureLink(-1,FaultLinkKind.Sample));
        var driver=Enumerable.Repeat(-1,seed.Length).ToArray();
        for(int i=0;i<gates.Count;i++){
            int n=gates[i].Out;
            if(driver[n]>=0)throw new InvalidDataException("组合故障模型多驱动 "+n);
            driver[n]=i;
        }
        byte[] seen=new byte[gates.Count];
        clockConsumer=new bool[seed.Length];clockConsumer[f.Source.Clk]=true;
        var sorted=new List<Gate>(gates.Count);
        void Sort(int n){
            int k=driver[n];if(k<0||seen[k]==2)return;
            if(seen[k]==1)throw new InvalidDataException("故障分支的组合环路 "+n);
            seen[k]=1;var op=gates[k];
            Sort(op.A);Sort(op.B);Sort(op.C);Sort(op.D);
            clockConsumer[n]=clockConsumer[op.A]||clockConsumer[op.B]||clockConsumer[op.C]||clockConsumer[op.D];
            sorted.Add(op);seen[k]=2;
        }
        foreach(var g in gates)Sort(g.Out);
        logic=sorted.ToArray();clockLogic=logic.Where(g=>clockConsumer[g.Out]).ToArray();
        hasClockPath=outputs.Any(n=>clockConsumer[n]);
        if(flops.Any(q=>!clockConsumer[q.Clock]||clockConsumer[q.Data]))throw new InvalidDataException("非同步触发路径");
        gpr=machine.Isolated?[]:Enumerable.Range(0,32).Select(k=>f.Cpu.Child("GRF-32").Bus($"R{k:00}")).ToArray();
    }
    sealed class Lane
    {
        public readonly byte[] V,Next;
        public readonly int Type;
        public bool Risk;
        public Lane(byte[] initial,int count,int type){
            V=(byte[])initial.Clone();Next=new byte[count];Type=type;
        }
    }
    // If the failed channel is already in the requested state, or its
    // removal leaves every node and control unchanged, a stable stored Q
    // is still a valid digital state. Do not invent a loss of state.
    readonly Dictionary<int,bool> safeVectors=[];
    bool StoredStateIntact(byte[] v,int clk,int q){
        if(q==X)return false;
        var m=site.M;int vector=0;
        for(int i=0;i<m.InPins.Length;i++){
            int pin=m.InPins[i];
            int val=pin==m.Clock?clk:v[offset+site.Nets[pin]];
            if(val==X)return false;
            vector|=val<<i;
        }
        vector|=q<<m.InPins.Length;
        if(!safeVectors.TryGetValue(vector,out bool safe)){
            var survey=new SwitchSurvey(m,m.States[vector],fault.Mos,fault.Channel);
            safe=survey.Changes.Length==0&&survey.Equilibria.Any(row=>row.SequenceEqual(m.States[vector]));
            safeVectors[vector]=safe;
        }
        return safe;
    }
    void Evaluate(Lane path,bool apply){
        var v=path.V;var reference=machine.F.Values;
        foreach(int w in stimuli)v[w]=reference[w];
        var rows=apply?tables[path.Type]:Array.Empty<byte[]>();
        foreach(ref readonly var g in logic.AsSpan())g.Apply(v,rows);
        // A faulty FF is not a truth table for a combinational gate.
        // A digital static solver cannot resolve a broken storage loop.
        // Hold it as X for this exposure, or explicitly choose a branch.
        if(apply&&site.M.Sequential&&!StoredStateIntact(v,0,v[outputs[0]])){
            foreach(int n in outputs)v[n]=(byte)path.Type;
            foreach(ref readonly var g in logic.AsSpan())g.Apply(v,rows);
            path.Risk=true;
        }
        bool reset=false;
        foreach(ref readonly var q in flops.AsSpan()){
            if(v[q.Reset]==1)continue;
            v[q.Out]=v[q.Reset]==0?(byte)0:X;reset=true;path.Risk=true;
        }
        if(reset)foreach(ref readonly var g in logic.AsSpan())g.Apply(v,rows);
    }
    void Advance(Lane path,bool apply){
        var v=path.V;var next=path.Next;
        int at=0;
        foreach(ref readonly var q in flops.AsSpan()){
            byte bit=v[q.Reset] switch{0=>0,1 when v[q.Clock]==0=>v[q.Data],_=>X};
            if(v[q.Clock]!=0)path.Risk=true;
            if(apply&&q.Cell==fault.Cell&&(!StoredStateIntact(v,0,v[q.Out])||!StoredStateIntact(v,1,bit)||!StoredStateIntact(v,0,bit))){
                bit=(byte)path.Type;path.Risk=true;
            }
            next[at++]=bit;
        }
        foreach(ref readonly var g in periphery.AsSpan())next[at++]=g.Truth[SwitchTable.Code(v[g.A],v[g.B],v[g.C],v[g.D])];
        if(apply&&hasClockPath){
            v[machine.F.Source.Clk]=1;
            foreach(ref readonly var g in clockLogic.AsSpan())g.Apply(v,tables[path.Type]);
            for(int i=0;i<flops.Length;i++){
                var q=flops[i];if(v[q.Clock]==1)continue;
                // A missing or ambiguous edge invalidates the usual FF rule.
                path.Risk=true;next[i]=X;
            }
            v[machine.F.Source.Clk]=0;
        }
        at=0;foreach(ref readonly var q in flops.AsSpan())v[q.Out]=next[at++];
        foreach(ref readonly var g in periphery.AsSpan())v[g.Out]=next[at++];
    }
}

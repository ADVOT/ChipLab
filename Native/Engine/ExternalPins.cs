namespace ChipLab.Engine;

// Digital inputs are synchronous stimulus. Entry n is stable when rising edge
// n samples the chip. The driver can launch entry n+1 after that edge. No model
// for analogue interrupts, metastability, pad delay or mechanical debouncing.
public readonly record struct ExternalPins(byte Irq,bool Busy)
{
    public string Lines=>Irq==0?"—":string.Join(" + ",Enumerable.Range(2,6).Reverse().Where(Active).Select(k=>"IP"+k));
    public bool Active(int ip)=>ip is >=2 and <=7&&(Irq&(1<<(ip-2)))!=0;
    public void Apply(SystemSignals bus,byte[] values){
        Fabric.Assign(bus["hw_irq"],Irq,values);
        Fabric.Assign(bus["bus_busy"],Busy?1u:0u,values);
    }
}
public sealed partial class Computer
{
    // Keep stimuli independent of history. Undo removes an edge, never a
    // scheduled input. Only present or future cycles can be changed.
    readonly SortedDictionary<int,ExternalPins> stimulus=[];
    public IEnumerable<KeyValuePair<int,ExternalPins>> Stimulus=>stimulus;
    public ExternalPins PinsAt(int cycle)=>stimulus.GetValueOrDefault(cycle);
    public ExternalPins Pins=>PinsAt(Cycle);
    public void Schedule(int cycle,ExternalPins pins,int duration=1){
        if(!Extended)throw new InvalidOperationException("需要使用系统版 CPU。");
        if(cycle<Cycle||cycle>100000||duration is <1 or >100000||cycle+duration>100001||pins.Irq>=64)
            throw new ArgumentOutOfRangeException(nameof(cycle),"输入只可排在当前拍到第 100,000 拍之间。");
        for(int i=cycle;i<cycle+duration;i++){
            if(pins==default)stimulus.Remove(i);
            else stimulus[i]=pins;
        }
        if(cycle==Cycle){SetPins();Hardware?.Settle(this);}
    }
    public void CancelPending(){
        foreach(var n in stimulus.Keys.Where(i=>i>=Cycle).ToArray())stimulus.Remove(n);
        SetPins();Hardware?.Settle(this);
    }
    void SetPins(){
        if(!Extended)return;
        var p=Pins;
        if(F.Sys("hw_irq")==p.Irq&&F.Sys("bus_busy")==Convert.ToUInt32(p.Busy))return;
        if(F.Falling)F.ClockLevel(false);
        p.Apply(F.SystemBus!,F.Values);
        F.Settle();
        if(F.ClockCount==0)F.RestorePrior(null,null);
    }
}

namespace ChipLab.Silicon;

// Observations at the actual clock-tree leaves, independent of the locked Q
// values used by the teaching replay. This checks logic sampling, not an
// analogue setup/hold aperture. Timing closure remains an STA question.
public readonly record struct LeafCapture(int Instance,int ClockPs,int D,int Enable,int Expected,int? PreviousD,int? NextD){
    public int Sampled=>D&Enable;
    public bool Ambiguous=>PreviousD==ClockPs||NextD==ClockPs;
    public bool Matches=>Sampled==Expected&&!Ambiguous;
}

public sealed partial class Propagation
{
    public bool HasClockRise=>Timed&&Physical.ClockPort>=0&&Physical.Prior[Physical.ClockPort]==0&&Physical.Signals[Physical.ClockPort]==1;
    public LeafCapture[] SampleClocks(){
        if(Physical.Epoch!=Epoch)throw new InvalidOperationException("时钟已经改变");
        if(!HasClockRise)return [];
        var die=Physical.Die;
        var records=new LeafCapture[die.Storage.Length];
        var first=new int[die.Chips.Length];var last=new int[die.Chips.Length];int count=0;
        var clocks=Timing!.ClockAt[Corner];
        for(int g=0;g<pinSteps.Count;g++)foreach(var s in pinSteps[g]){
            int j=s.Index;var c=die.Chips[j];var m=c.M;if(!m.Sequential)continue;
            var a=m.States[s.Before];var b=m.States[s.After];
            int ps=Times[g];
            if(a[m.Clock]==0&&b[m.Clock]==1){
                if(first[j]!=0||ps!=clocks[j])throw new InvalidDataException($"本地时钟与时钟树不一致 {c.Name} @ {ps} ps，预期 {clocks[j]} ps");
                var reset=m.Clear<0?1:a[m.Clear];
                if(m.Clear>=0&&b[m.Clear]!=reset)throw new InvalidDataException("时钟与异步复位同时抵达 "+c.Name);
                records[count]=new(j,ps,a[m.D],reset,Physical.Signals[c.Nets[m.OutPins[0]]],last[j]>0?last[j]-1:null,null);
                first[j]=++count;
            }
            if(a[m.D]==b[m.D])continue;
            if(first[j]!=0){
                int k=first[j]-1;
                if(records[k].NextD==null)records[k]=records[k] with{NextD=ps};
            }else last[j]=ps+1;
        }
        if(count!=records.Length)throw new InvalidDataException($"时钟树只抵达 {count} / {records.Length} 个触发器");
        return records;
    }
    public LeafCapture? ReadClock(int cell){
        if(!HasClockRise||!Physical.Die.Chips[cell].M.Sequential)return null;
        return SampleClocks().Single(e=>e.Instance==cell);
    }
}

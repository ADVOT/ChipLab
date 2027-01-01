using ChipLab.Engine;

namespace ChipLab.Silicon;

public enum TraceView { Dependency, Toggle, Conducting }
public readonly record struct Transition(int Net,byte Before,byte After,int CauseGroup=-1);

// No voltage model runs here. Evaluate the actual routed standard-cell graph
// using the complete, SPICE-derived digital switch solution table per master.
public sealed class PhysicalState
{
    public Die Die{get;}
    public Blueprint Plan{get;}
    public Fabric F=>Plan.F;
    public byte[] Signals{get;}
    public byte[] Prior{get;}
    public byte[] Depend{get;}
    public byte[] Stages{get;}
    public int[] UnitOf{get;}
    public int[] ChipOf{get;}
    public int[] WireOf{get;}
    public int[] Qwire{get;}
    public int[] DriverSource{get;}
    public int[] ProgramIndex{get;}
    public int[] UnitStageDepth{get;}
    public int[] ActivityCounts{get;}=new int[5];
    public int Toggles{get;private set;}
    public int Conducting{get;private set;}
    public int ChangingElectrodes{get;private set;}
    public int CheckedOutputs{get;private set;}
    public int CheckedState{get;private set;}
    public int ClockPort{get;}
    public int Epoch{get;private set;}
    public bool HasPrevious=>F.ClockCount>0;
    readonly List<(int Net,int Wire)> inputs=[],outputs=[];
    readonly List<(int Chip,int Output,int EngineWire)> compare=[];
    readonly List<int> conductive=[];
    public PhysicalState(Die die,Fabric f,int bank=0)
    {
        Die=die;
        Plan=new(f,die.Key,bank);
        if(!die.Report.LogisimSha.Equals(Plan.Root.File.Sha256,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("GDS 所对应的 Logisim 底版发生了变化");
        int count=die.Nets.Length;
        Signals=new byte[count];Prior=new byte[count];Depend=new byte[count];
        WireOf=Enumerable.Repeat(-1,count).ToArray();
        ClockPort=die.Header.Ports.GetValueOrDefault("clk",-1);
        Stages=new byte[die.Chips.Length];UnitOf=Enumerable.Repeat(-1,Stages.Length).ToArray();
        Qwire=Enumerable.Repeat(-1,Stages.Length).ToArray();
        ProgramIndex=Enumerable.Repeat(-1,Stages.Length).ToArray();
        ChipOf=Enumerable.Repeat(-1,f.Units.Length).ToArray();
        DriverSource=Enumerable.Repeat(-1,count).ToArray();
        UnitStageDepth=new int[Stages.Length];
        foreach(var p in Plan.Ports)foreach(var (j,wire) in p.Bits.Index()){
            if(!die.Header.Ports.TryGetValue(p.At(j),out int n))throw new InvalidDataException("缺少端口 "+p.At(j));
            (p.Output?outputs:inputs).Add((n,wire));
            WireOf[n]=wire;
        }
        var valid=new HashSet<int>(inputs.Select(x=>x.Net)){0,1};
        var chips=die.Chips;
        for(int i=0;i<chips.Length;i++){
            var c=chips[i];var m=c.M;
            if(m.Mos.Length!=0)conductive.Add(i);
            var name=c.Name.AsSpan();
            bool helper=name.StartsWith("EU")||name.StartsWith("EI");
            if(helper)name=name[1..];
            if(name.Length>=2&&name[0] is 'U' or 'I' && int.TryParse(name[1..],out int ordinal)){
                int wire;
                if(name[0]=='U'){
                    int u=UnitOf[i]=Plan.Unit(ordinal);wire=f.Units[u].Y;
                    if(!helper)ChipOf[u]=i;
                    if(m.Sequential&&f.Units[u].Kind!=Kind.FlipFlop)throw new InvalidDataException("非寄存器映射到触发器");
                }else{
                    ProgramIndex[i]=ordinal;wire=Plan.ProgramBits[ordinal];
                }
                if(!helper){
                    if(m.OutPins.Length!=1)throw new InvalidDataException("核对器遇到多输出单元 "+c.Name);
                    int net=c.Nets[m.OutPins[0]];
                    if(net>=0){
                        WireOf[net]=wire;
                        compare.Add((i,net,wire));
                    }
                    if(m.Sequential)Qwire[i]=wire;
                }
            }
            if(m.Sequential&&Qwire[i]<0)throw new InvalidDataException("无法定位物理状态位 "+c.Name);
            foreach(int k in m.OutPins){
                int n=c.Nets[k];if(n<0)continue;
                if(!valid.Add(n))throw new InvalidDataException("导线出现多个驱动 "+die.Nets[n]);
                DriverSource[n]=i;
            }
        }
        int expected=Plan.ProgramBits.Length+Plan.Indices.Count(i=>f.Units[i].Kind==Kind.FlipFlop);
        if(die.Storage.Length!=expected||die.Storage.Select(i=>Qwire[i]).Distinct().Count()!=expected)
            throw new InvalidDataException("存储位未逐一对应");
        foreach(var j in die.Order){
            var c=chips[j];
            foreach(int k in c.M.InPins){
                int n=c.Nets[k];
                if(!valid.Contains(n))throw new InvalidDataException($"缺少布线驱动 {c.Name}.{c.M.Pins[k]}");
                int src=die.Driver[n];
                if(src>=0)UnitStageDepth[j]=Math.Max(UnitStageDepth[j],1+UnitStageDepth[src]);
            }
            if(c.M.InPins.Length==1&&c.M.OutPins.Length==1&&c.M.Name.Contains("buf")&&!c.M.Name.Contains("inv")){
                int a=c.Nets[c.M.InPins[0]],b=c.Nets[c.M.OutPins[0]];
                if(b>=0){
                    if(WireOf[b]<0)WireOf[b]=WireOf[a];
                    if(UnitOf[j]<0)DriverSource[b]=DriverSource[a];
                }
            }
        }
    }
    void Seed(byte[] v,byte[] levels){
        v[0]=0;v[1]=1;
        foreach(var (n,w) in inputs)v[n]=w<0?(byte)0:levels[w];
        foreach(int i in Die.Storage){
            var c=Die.Chips[i];
            v[c.Nets[c.M.OutPins[0]]]=levels[Qwire[i]];
        }
    }
    internal static void Apply(Placement c,byte[] v){
        int[] state=c.State(v);
        foreach(int k in c.M.OutPins){
            int n=c.Nets[k];if(n>=0)v[n]=(byte)state[k];
        }
    }
    void Evaluate(byte[] v,byte[] levels){
        Seed(v,levels);
        foreach(int i in Die.Order)Apply(Die.Chips[i],v);
    }
    void Validate(){
        CheckedOutputs=0;CheckedState=0;
        void Test(int n,int value,string? hint=null){
            if(Signals[n]!=value)throw new InvalidDataException(
                $"C{F.ClockCount} {Die.Key} {hint} {Die.Nets[n]} 版图值为 {Signals[n]}，底版值为 {value}");
        }
        foreach(var (i,n,w) in compare){
            if(Signals[n]!=F.Values[w])Test(n,F.Values[w],Die.Chips[i].Name+" N"+w);
            CheckedOutputs++;
        }
        foreach(var (n,w) in outputs){Test(n,F.Values[w]);CheckedOutputs++;}
        foreach(int i in Die.Storage){
            var c=Die.Chips[i];int q=Qwire[i];
            var data=ProgramIndex[i]>=0?F.Values[q]:F.Preview[q];
            Test(c.Nets[c.M.Clock],F.Values[F.Source.Clk]);
            if(c.M.Clear>=0)Test(c.Nets[c.M.Clear],1-F.Values[F.Source.Rst]);
            if(Signals[c.Nets[c.M.D]]!=data)Test(c.Nets[c.M.D],data,c.Name+" D");
            CheckedState++;
        }
    }
    public void Compute(bool verify=true,byte[]? routed=null){
        if(routed==null)Evaluate(Signals,F.Values);
        else{
            if(routed.Length!=Signals.Length)throw new InvalidDataException("版图时钟的向量长度不符");
            routed.CopyTo(Signals,0);
        }
        if(F.Falling){
            Seed(Prior,F.Values);if(ClockPort>=0)Prior[ClockPort]=1;
            foreach(int i in Die.Order)Apply(Die.Chips[i],Prior);
        }else if(HasPrevious)Evaluate(Prior,F.PreviousLevels);else Signals.CopyTo(Prior,0);
        if(verify)Validate();
        Toggles=0;Conducting=0;ChangingElectrodes=0;
        for(int n=2;n<Signals.Length;n++)if(Signals[n]!=Prior[n])Toggles++;
        foreach(int i in conductive){
            var c=Die.Chips[i];var now=c.State(Signals);var old=c.State(Prior);
            foreach(var t in c.M.Mos){
                if(t.Conducts(now))Conducting++;
                if(now[t.Gate]!=old[t.Gate])ChangingElectrodes++;
            }
        }
        Epoch++;
    }
    public void Trace(Activity flow){
        Array.Clear(Stages);Array.Clear(Depend);Array.Clear(ActivityCounts);
        for(int n=2;n<Depend.Length;n++)if(WireOf[n]>=0)Depend[n]=flow.Nodes[WireOf[n]];
        for(int i=0;i<Stages.Length;i++){
            int u=UnitOf[i];
            if(u>=0)Stages[i]=flow.Units[u];
            else if(ProgramIndex[i]>=0)Stages[i]=flow.Nodes[Plan.ProgramBits[ProgramIndex[i]]];
            else continue;
            var c=Die.Chips[i];
            // An enable mux on a held register drives the hold path even if
            // its Q feeds a selected read. Exclude that mux from the read cone.
            if(c.Name.StartsWith('E')&&(u<0||F.Values[F.Units[u].B]==0))Stages[i]=0;
            foreach(int k in c.M.OutPins)if(c.Nets[k]>1)Depend[c.Nets[k]]|=Stages[i];
        }
        // CTS and repair buffers trace the actual physical wires they drive.
        for(int j=Die.Order.Length-1;j>=0;j--){
            int i=Die.Order[j];var c=Die.Chips[i];
            if(UnitOf[i]>=0||ProgramIndex[i]>=0)continue;
            foreach(int k in c.M.OutPins)if(c.Nets[k]>1)Stages[i]|=Depend[c.Nets[k]];
            if(Stages[i]==0)continue;
            foreach(int k in c.M.InPins)if(c.Nets[k]>1)Depend[c.Nets[k]]|=Stages[i];
        }
        for(int n=0;n<Stages.Length;n++){
            int mask=Stages[n];if(mask==0)continue;
            for(int j=0;j<5;j++)if((mask&(1<<j))!=0)ActivityCounts[j]++;
        }
    }
    public int PickOf(int unit){
        if((uint)unit>=(uint)ChipOf.Length)return -1;
        return ChipOf[unit];
    }
    public string Node(Placement c,int k){
        int n=c.PinNet(k);
        return n>=0?Die.Nets[n]:c.Name+"."+c.M.Nodes[k];
    }
    public string Level(Placement c,int k,byte[]? v=null)=>c.State(v??Signals)[k] switch {0=>"0",1=>"1",_=>"Z · 悬空"};
}

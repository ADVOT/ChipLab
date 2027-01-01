namespace ChipLab.Silicon;

// Independent port fixture. The same evaluator clocks the real SoCs.
// Its sole purpose is to drive the routed basics die, never a CPU snapshot.
public sealed class LogicBench
{
    public readonly ClockDie Circuit;
    public readonly byte[] Prior;
    public byte[] V=>Circuit.V;
    public Die Die=>Circuit.Die;
    public long Epoch{get;private set;}
    public int Pulses{get;private set;}
    public static readonly string[] Names=["INV","BUF","NAND","NOR","XOR","AND","OR","MUX","SUM","PROP","COUT","DFF"];
    public static readonly string[] Pins=["a","b","cin","en"];
    public int Vector{get;private set;}
    public readonly int[] Cells;
    public LogicBench(Die d){
        if(d.Key!="basics")throw new ArgumentException("需要基础门版图");
        Circuit=new(d);Prior=new byte[V.Length];
        Cells=Enumerable.Range(0,Names.Length).Select(i=>d.ByName[$"U{i:000000}"]).ToArray();
        var m=d.Chips[Cells[2]].M;
        if(m.Name!="nand2_1"||m.Mos.Length!=4||m.Mos.Count(t=>t.P)!=2)
            throw new InvalidDataException("基础门版图中的 NAND 结构已变化");
        Reset();
    }
    public void Reset(){
        Circuit.Drive("rst",1);Circuit.Phase(false);
        foreach(var r in Circuit.Storage){
            if(V[r.ResetN]!=0)throw new InvalidDataException("复位未生效");
            V[r.Q]=0;
        }
        Circuit.Drive("rst",0);
        Pulses=0;Set(8);V.CopyTo(Prior,0);
    }
    public void Set(int vector){
        if(vector is <0 or >15)throw new ArgumentOutOfRangeException(nameof(vector));
        V.CopyTo(Prior,0);Vector=vector;
        for(int bit=0;bit<4;bit++)Circuit.Drive(Pins[bit],(uint)(vector>>bit&1));
        Circuit.Evaluate();Epoch++;
    }
    public void Clock(){
        V.CopyTo(Prior,0);
        int[] edge=Circuit.Sample();
        Circuit.Toggle(edge);
        Circuit.Phase(true);Circuit.Phase(false);Pulses++;Epoch++;
    }
    public int Read(string name)=>(int)Circuit.Read(name);
    // Compare port-level truth and an independent static, undirected switch graph.
    public (int Vectors,int SwitchRows,int Pulses) Verify(){
        Reset();int q=0,rows=0;
        var cell=Die.Chips[Cells[2]];var m=cell.M;
        for(int seed=0;seed<2;seed++)for(int k=0;k<16;k++){
            Set(8|seed);Clock();q=seed;
            Set(k);
            int a=k&1,b=(k>>1)&1,s=(k>>2)&1,en=k>>3;
            int total=a+b+s;
            void Pin(string pin,int want){
                if(Read(pin)!=want)throw new InvalidDataException($"基础门 {pin} 在 {k:x}/{seed} 不符");
            }
            Pin("inv_a",1-a);Pin("buf_a",a);Pin("and_ab",a&b);Pin("nand_ab",1-(a&b));
            Pin("or_ab",a|b);Pin("nor_ab",1-(a|b));Pin("xor_ab",a^b);
            Pin("sel_ab",s==0?a:b);Pin("sum",total&1);Pin("cout",total>>1);Pin("q",q);
            var st=cell.State(V);
            var group=Enumerable.Range(0,m.Nodes.Length).ToArray();
            int Root(int r){while(group[r]!=r)r=group[r];return r;}
            foreach(var t in m.Mos)if(t.Conducts(st))group[Root(t.Source)]=Root(t.Drain);
            int o=Root(m.OutPins.Single());
            bool high=false,low=false;
            for(int n=0;n<m.Pins.Length;n++)if(o==Root(n)){
                high|=cell.PinNet(n)==1;low|=cell.PinNet(n)==0;
            }
            if(high==low||high!=(Read("nand_ab")==1))throw new InvalidDataException("四管 NAND 无唯一静态解");
            rows++;Clock();if(en==1)q=total&1;Pin("q",q);
        }
        var report=(32,rows,Pulses);Reset();return report;
    }
}

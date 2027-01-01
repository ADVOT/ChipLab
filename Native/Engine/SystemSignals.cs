namespace ChipLab.Engine;

// The extra blocks are compiled to the same primitive graph as the Logisim
// base. Port names are shared by the .v generator, the desktop and the oracle.
public sealed class SystemSignals
{
    public List<Part> Modules{get;}=[];
    public Dictionary<string,int[]> Wires{get;}=[];
    public Dictionary<string,int[]> Inputs{get;}=[];
    public Dictionary<string,int[]> Outputs{get;}=[];
    public int[] this[string name]=>Wires[name];
    public int First=>Modules[0].First;
    public int End=>Modules[^1].End;
    public Part Section(string name)=>Modules.Single(p=>p.Name==name);
    public int[] Bind(string name,int[] v){Wires.Add(name,v);return v;}
    public int[] In(string name,int[] v){Inputs.Add(name,v);return Bind(name,v);}
    public int[] Out(string name,params int[] v){Outputs.Add(name,v);return Bind(name,v);}
}

public sealed partial class Synthesis
{
    public SystemSignals? SystemBus{get;private set;}
    // Bit vectors, including MIPS instruction fields, are always LSB first.
    static int[] Lit(uint x,int n=32)=>Enumerable.Range(0,n).Select(i=>(int)((x>>i)&1)).ToArray();
    static int[] Field(int[] w,int pos,int n)=>w[pos..(pos+n)];
    static int[] Expand(int[] v,int lo=0,int width=32){
        int[] r=new int[width];v.CopyTo(r,lo);return r;
    }
    int All(params int[] a)=>Reduce([..a],Kind.And);
    int Any(params int[] a)=>Reduce([..a],Kind.Or);
    int Eq(int[] a,uint x)=>All(a.Select((v,i)=>(x>>i&1)!=0?v:Inv(v)).ToArray());
    int Same(int[] a,int[] b){
        if(a.Length!=b.Length)throw new InvalidDataException("Unequal comparator operands");
        return Inv(Any(a.Zip(b,Xor).ToArray()));
    }
    int[] Mask(int[] a,int enable)=>a.Select(v=>v==0?0:v==1?enable:And(v,enable)).ToArray();
    int[] Pick(int[] a,int[] b,int sel){
        if(a.Length!=b.Length)throw new InvalidDataException("Unequal multiplexer inputs");
        return a.Select((v,i)=>v==b[i]?v:v==0&&b[i]==1?sel:Mux(v,b[i],sel)).ToArray();
    }
    int[] Choose(int[][] rows,int[] address){
        if(rows.Length!=1<<address.Length)throw new InvalidDataException("Mux size");
        int[] result=new int[rows[0].Length];
        for(int j=0;j<result.Length;j++)result[j]=Select(rows.Select(row=>row[j]).ToArray(),address);
        return result;
    }
    int[] Increment(int[] a,int from=0){
        var q=a.ToArray();int carry=1;
        for(int k=from;k<q.Length;k++){
            q[k]=carry==1?Inv(a[k]):Xor(a[k],carry);
            if(k+1<q.Length)carry=carry==1?a[k]:And(a[k],carry);
        }
        return q;
    }
    int[] Dff(int[] q,int[] data,int enable=1,uint initial=0){
        if(q.Length!=data.Length)throw new InvalidDataException("Storage width mismatch");
        for(int j=0;j<q.Length;j++){
            lane=j;
            if((initial>>j&1)==0)At(Kind.FlipFlop,data[j],enable,Source.Rst,Source.Clk,q[j]);
            else At(Kind.Invert,At(Kind.FlipFlop,Inv(data[j]),enable,Source.Rst,Source.Clk),y:q[j]);
        }
        lane=-1;return q;
    }
    void Dff(int q,int data,int enable=1,bool high=false)=>Dff([q],[data],enable,high?1u:0u);
    void StartModule(string name){
        lane=-1;
        part=new Part{Parent=Source.Cpu!,Id=Source.Parts.Count,First=Cells.Count,Symbol=new Symbol{Name=name,
            Box=[0,0,0,0],Pos=[0,0],Ports=[],Attrs=[]}};
        Source.Parts.Add(part);SystemBus!.Modules.Add(part);
    }
    void EndModule(params int[][] pins){part.End=Cells.Count;part.Pins=pins;}
    // Rewire *only the loads inside a particular original subcircuit*. The
    // unmodified source .circ and the non-privileged variants are untouched.
    void ReplaceLoads(Block b,params (int[] from,int[] to)[] buses){
        var map=new Dictionary<int,int>();
        foreach(var (from,to) in buses){
            if(from.Length!=to.Length)throw new InvalidDataException("Patch width");
            for(int j=0;j<from.Length;j++)map.Add(from[j],to[j]);
        }
        int R(int v)=>map.GetValueOrDefault(v,v);
        for(int i=b.First;i<b.End;i++){
            var c=Cells[i];
            Cells[i]=c with{A=R(c.A),B=R(c.B),C=R(c.C)};
        }
    }
    void ReplaceNext(int[] bus,int[] bits,int? en=null){
        if(bus.Length!=bits.Length)throw new InvalidDataException("Next state width");
        var b=Source.Cpu!;var target=bus.Zip(bits).ToDictionary(x=>x.First,x=>x.Second);
        for(int i=b.First;i<b.End;i++){
            var c=Cells[i];
            if(c.Kind==Kind.FlipFlop&&target.Remove(c.Y,out int bit))Cells[i]=c with{A=bit,B=en??c.B};
        }
        if(target.Count!=0)throw new InvalidDataException("Storage driver absent");
    }
    void AddToDriver(int wire,int extra){
        var b=Source.Cpu!;
        for(int i=b.First;i<b.End;i++){
            var c=Cells[i];if(c.Y!=wire)continue;
            int old=Next();Cells[i]=c with{Y=old};At(Kind.Or,old,extra,y:wire);return;
        }
        throw new InvalidDataException("No existing bounds driver");
    }
}

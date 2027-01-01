namespace ChipLab.Engine;

public readonly record struct Cell(Kind Kind,int A,int B,int C,int Clock,int Y,int Owner,int Lane,int FirstMos)
{
    public CellDesign Design=>Cells.Of(Kind);
    public int LastMos=>FirstMos+Design.Count-1;
    public int Input(int i)=>i switch {0=>A,1=>B,2=>C,3=>Clock,_=>throw new IndexOutOfRangeException()};
}
public sealed record MemoryArray(Part Part,int[] Address,int[][] Rows,bool ReadOnly);
public sealed record Tie(int Bit,int Value,string Origin);

// The only Boolean primitives below are physical switch templates in Cmos.cs.
// Buffers implement width adapters. Splitters and tunnels are already wires.
// A memory row is a bank of positive-edge storage cells with a word-line decoder.
// Reading uses a binary tree of static-CMOS selectors. This is a deliberately
// ratio-independent implementation, not an analogue model of a 6T bitline.
public sealed partial class Synthesis
{
    public Netlist Source{get;}
    public List<Cell> Cells{get;}=new(330000);
    public List<MemoryArray> Arrays{get;}=[];
    public List<Tie> Ties{get;}=[new(0,0,"GND"),new(1,1,"VDD")];
    public List<Bias> Biases{get;}=[];
    public int LevelCount{get;private set;}
    public int MosCount{get;private set;}
    readonly HashSet<int> driven=[];
    Part part=null!;
    int lane=-1,aluDriven=-1;
    int Next()=>LevelCount++;
    int[] Allocate(int n){int[] nodes=new int[n];for(int i=0;i<n;i++)nodes[i]=Next();return nodes;}
    int At(Kind k,int a,int b=0,int c=0,int clock=0,int y=-1){
        if(y<0)y=Next();
        Cells.Add(new(k,a,b,c,clock,y,part.Id,lane,MosCount+1));
        MosCount+=Engine.Cells.Of(k).Count;
        return y;
    }
    int Inv(int a)=>At(Kind.Invert,a);
    int Or(int a,int b)=>At(Kind.Or,a,b);
    int And(int a,int b)=>At(Kind.And,a,b);
    int Xor(int a,int b)=>At(Kind.Xor,a,b);
    int Mux(int a,int b,int s)=>At(Kind.Mux,a,b,s);
    void Drive(int y,int x){if(y!=x)At(Kind.Buffer,x,y:y);}
    int[] P(int i)=>part.Pins[i];
    int I(int i)=>part.Input(i);
    int Reduce(int[] bits,Kind kind){
        if(bits.Length==0)return kind==Kind.And?1:0;
        int n=bits.Length;
        while(n>1){
            int dest=0;
            for(int j=0;j<n;j+=2)bits[dest++]=j+1<n?At(kind,bits[j],bits[j+1]):bits[j];
            n=dest;
        }
        return bits[0];
    }
    bool Ena=>part.Symbol.Attr("enable","true")=="true";
    int Channels=>1<<int.Parse(part.Symbol.Attr("select","1"));
    void Output(Part component,int k){foreach(var x in component.Port(k))driven.Add(x);}
    void Mark(Part p){
        if(p.Child!=null)return;
        switch(p.Name){
            case "Pin":case "Probe":case "Tunnel":case "Splitter":case "Text":return;
            case "Adder":case "Subtractor":Output(p,2);Output(p,4);return;
            case "ROM":case "RAM":Output(p,0);return;
            default:foreach(var (k,t) in p.Symbol.Ports.Index())if(t.Dir=="o")Output(p,k);break;
        }
    }
    void BiasOpenInputs(Part p){
        if(p.Child!=null||p.Name is "Pin" or "Probe" or "Tunnel" or "Splitter" or "Text")return;
        part=p;
        int ways=Channels;
        foreach(var (k,port) in p.Symbol.Ports.Index()){
            if(port.Dir!="i")continue;
            foreach(var (j,bit) in p.Port(k).Index()){
                if(driven.Contains(bit))continue;
                bool high=p.Name switch {
                    "AND Gate" or "NAND Gate"=>p.Symbol.Attr("negate"+(k-1))!="true",
                    "OR Gate" or "NOR Gate" or "XOR Gate"=>p.Symbol.Attr("negate"+(k-1))=="true",
                    "Multiplexer" or "Demultiplexer" or "Decoder"=>Ena&&k==ways+1,
                    "Priority Encoder"=>k==ways+1,
                    "RAM"=>k is 2 or 3,
                    "ROM"=>k==2,
                    "Register"=>k==4,
                    _=>false
                };
                string reason=(p.Name,k) switch {
                    ("Adder" or "Subtractor",3)=>"未接的进位或借位输入为 0",
                    ("Multiplexer",_) when k<ways=>"未使用的数据端确定为 0",
                    ("Priority Encoder",_) when k<ways=>"未接的请求线不参与编码",
                    ("AND Gate" or "NAND Gate" or "OR Gate" or "NOR Gate" or "XOR Gate",_)=>"未接的门输入取运算的中性值",
                    _=>high?"未接的使能按有效处理":"未用输入绑低"
                };
                Biases.Add(new(p,k,j,bit,high,reason));driven.Add(bit);
                Ties.Add(new(bit,high?1:0,reason));
            }
        }
    }
    public Synthesis(Netlist source){
        Source=source;LevelCount=source.NodeCount;
        if(source.Cpu!=null)aluDriven=Next();
        foreach(var p in source.Parts)Mark(p);
        driven.Add(source.Clk);driven.Add(source.Rst);
        Ties.Add(new(source.Linked,source.Memory==MemoryPath.Linked?1:0,"数据通路选择"));
        foreach(var p in source.Cache!.Parts.Where(q=>q.Name=="Pin"&&q.Symbol.Ports[0].Dir=="o"))Output(p,0);
        if(source.Link!=null){
            foreach(int bit in source.Link.Output.Concat(source.Link.PrivateWrite))driven.Add(bit);
        }
        foreach(var p in source.Parts)BiasOpenInputs(p);
        if(source.Cpu!=null)Compile(source.Cpu);
        Compile(source.Cache);
        if(source.Adapter!=null){
            part=source.Adapter;part.First=Cells.Count;
            CompileLink();
            part.End=Cells.Count;
            if(Source.Extended)CompileSystem();
        }
    }
    void CompileLink(){
        var link=Source.Link!;var cpu=Source.Cpu!;var cache=Source.Cache!;
        lane=-1;
        var read=Source.Mode==Mode.Pipeline?cpu.Signal("MemRead")[0]:cpu.Signal("MemtoReg")[0];
        int sel=Source.Linked,we=link.Request[0];
        if(!Source.Extended){
            Drive(cache.Pin("MemRead")[0],And(sel,read));
            Drive(cache.Pin("MemWrite")[0],And(sel,we));
        }
        Drive(link.PrivateWrite[0],And(Inv(sel),we));
        int[] data=cache.Pin("OutData");
        for(lane=0;lane<32;lane++)At(Kind.Mux,link.PrivateRead[lane],data[lane],sel,y:link.Output[lane]);
        part.Pins=[link.Dm.Port("Addr"),link.Dm.Port("WD"),[read],[we],[sel],link.PrivateRead,data,link.Output];
    }
    void Compile(Block b){
        b.First=Cells.Count;
        foreach(var p in b.Parts){
            p.First=Cells.Count;
            if(p.Child!=null)Compile(p.Child);
            else{part=p;lane=-1;CompilePrimitive();}
            p.End=Cells.Count;
        }
        b.End=Cells.Count;
    }
    void CompilePrimitive(){
        int N=part.Pins.Length;
        var symbol=part.Symbol;
        switch(part.Name){
            case "Text":case "Pin":case "Probe":case "Clock":case "Tunnel":case "Splitter":break;
            case "Constant":{
                var s=symbol.Attr("value","0");
                uint word=Convert.ToUInt32(s,s.StartsWith("0x")?16:10);
                for(lane=0;lane<P(0).Length;lane++)Ties.Add(new(Ibit(0,lane),(int)((word>>lane)&1),part.Path));
                break;
            }
            case "Bit Extender":{
                int extra=symbol.Attr("type") switch{"sign"=>P(1)[^1],"input"=>I(2),"one"=>1,_=>0};
                for(lane=0;lane<P(0).Length;lane++)Drive(P(0)[lane],lane<P(1).Length?P(1)[lane]:extra);
                break;
            }
            case "NOT Gate":case "Buffer":{
                for(lane=0;lane<P(0).Length;lane++)At(part.Name=="Buffer"?Kind.Buffer:Kind.Invert,P(1)[lane],y:P(0)[lane]);
                break;
            }
            case "AND Gate":case "OR Gate":case "XOR Gate":case "NAND Gate":case "NOR Gate":{
                Kind k=part.Name switch{"AND Gate" or "NAND Gate"=>Kind.And,"OR Gate" or "NOR Gate"=>Kind.Or,_=>Kind.Xor};
                if(k==Kind.Xor&&N>3&&symbol.Attr("xor")=="1")throw new InvalidDataException("multi-way exact-one requires explicit decode");
                for(lane=0;lane<P(0).Length;lane++){
                    var args=new int[N-1];
                    for(int i=1;i<N;i++){
                        int a=P(i)[lane];args[i-1]=symbol.Attr("negate"+(i-1))=="true"?Inv(a):a;
                    }
                    int r=Reduce(args,k);
                    if(part.Name is "NAND Gate" or "NOR Gate")r=Inv(r);
                    Drive(P(0)[lane],r);
                }
                break;
            }
            case "Multiplexer":{
                int ways=Channels;
                // A mux input left open in the course ALU is X in 2.7.1.
                // Route a separate physical availability bit with the same
                // selector, so downstream storage holds on an undefined bus.
                if(part.Parent.Name=="ALU"&&P(N-1).Length==32){
                    int[] live=Enumerable.Range(0,ways).Select(j=>Biases.Any(b=>b.Part==part&&b.Port==j)?0:1).ToArray();
                    Drive(aluDriven,Select(live,P(ways)));
                }
                int[] data=new int[ways];
                for(lane=0;lane<P(N-1).Length;lane++){
                    for(int j=0;j<ways;j++)data[j]=P(j)[lane];
                    int r=Select(data,P(ways));
                    Drive(P(N-1)[lane],Ena?And(r,I(ways+1)):r);
                }
                break;
            }
            case "Demultiplexer":case "Decoder":{
                int ways=Channels;
                int en=Ena?I(ways+1):1;
                var choose=Decode(P(ways),en);
                for(int j=0;j<ways;j++)for(lane=0;lane<P(j).Length;lane++)
                    Drive(P(j)[lane],part.Name=="Decoder"?choose[j]:And(choose[j],P(N-1)[lane]));
                break;
            }
            case "Priority Encoder":{
                int n=Channels,en=I(n+1),any=0;
                int[] bits=new int[P(n).Length];
                for(int j=0;j<n;j++){
                    any=Or(any,I(j));
                    for(lane=0;lane<bits.Length;lane++)bits[lane]=Mux(bits[lane],(j>>lane)&1,I(j));
                }
                for(lane=0;lane<bits.Length;lane++)Drive(P(n)[lane],And(en,bits[lane]));
                Drive(I(n+2),And(en,Inv(any)));Drive(I(n+3),And(en,any));
                break;
            }
            case "Adder":case "Subtractor":{
                bool sub=part.Name=="Subtractor";
                int c=sub?Inv(I(3)):I(3);
                for(lane=0;lane<P(0).Length;lane++){
                    int a=P(0)[lane],b=sub?Inv(P(1)[lane]):P(1)[lane];
                    int x=Xor(a,b);
                    At(Kind.Xor,x,c,y:P(2)[lane]);c=Or(And(a,b),And(c,x));
                }
                Drive(I(4),sub?Inv(c):c);break;
            }
            case "Comparator":{
                bool signed=symbol.Attr("mode")=="twosComplement";
                int eq=1,gt=0;
                for(lane=P(0).Length-1;lane>=0;lane--){
                    int a=P(0)[lane],b=P(1)[lane];
                    if(signed&&lane==P(0).Length-1){a=Inv(a);b=Inv(b);}
                    gt=Or(gt,And(eq,And(a,Inv(b))));eq=And(eq,Inv(Xor(a,b)));
                }
                Drive(I(2),gt);Drive(I(3),eq);Drive(I(4),Inv(Or(eq,gt)));break;
            }
            case "Shifter":{
                if(symbol.Attr("shift")!="ll")throw new InvalidDataException("Unexpected shifter mode");
                var data=P(0).ToArray();
                for(int k=0;k<P(1).Length;k++){
                    int n=1<<k;
                    for(lane=data.Length-1;lane>=0;lane--)data[lane]=Mux(data[lane],lane>=n?data[lane-n]:0,P(1)[k]);
                }
                for(lane=0;lane<data.Length;lane++)Drive(P(2)[lane],data[lane]);break;
            }
            case "Register":{
                if(symbol.Attr("trigger")!="rising")throw new InvalidDataException("Need rising-edge storage "+part.Path);
                int en=I(4);
                if(part.Parent.Name=="Pipeline"){
                    if(P(0).SequenceEqual(part.Parent.Bus("M_ALU")))en=And(en,aluDriven);
                    if(P(0).SequenceEqual(part.Parent.Bus("M_Result")))en=And(en,Or(aluDriven,part.Parent.Bus("E_Link")[0]));
                }
                for(lane=0;lane<P(0).Length;lane++)At(Kind.FlipFlop,P(1)[lane],en,I(3),I(2),P(0)[lane]);break;
            }
            case "Counter":{
                // Our source counters are full-range, unsigned up counters with
                // LD and D physically tied to zero in the original cache circuit.
                if(symbol.Attr("ongoal")!="wrap"||symbol.Attr("trigger")!="rising"||!Ties.Any(t=>t.Bit==I(4)&&t.Value==0))throw new InvalidDataException("Unrecognized counter "+part.Path);
                int c=1;
                for(lane=0;lane<P(0).Length;lane++){
                    int q=P(0)[lane],d=Xor(q,c);c=And(q,c);
                    At(Kind.FlipFlop,d,I(5),I(3),I(2),q);
                }
                Drive(I(6),c);break;
            }
            case "ROM":case "RAM":BuildMemory(part.Name=="ROM");break;
            default:throw new InvalidDataException("No switch implementation for "+part.Path);
        }
    }
    int Ibit(int pin,int index)=>P(pin)[index];
    int Select(int[] values,int[] selection){
        int count=values.Length;
        foreach(int s in selection){
            count>>=1;
            for(int j=0;j<count;j++)values[j]=Mux(values[2*j],values[2*j+1],s);
        }
        return values[0];
    }
    int[] Decode(int[] address,int enable){
        int[] line=[enable];
        foreach(int a in address){
            int inv=Inv(a);var rows=new int[line.Length*2];
            for(int j=0;j<line.Length;j++){rows[j]=And(line[j],inv);rows[j+line.Length]=And(line[j],a);}
            line=rows;
        }
        return line;
    }
    void BuildMemory(bool rom){
        int[] address=rom&&Source.Extended?[..P(1),Source.Cpu!.Bus("PC")[31]]:P(1);
        int width=P(0).Length,count=1<<address.Length;
        var rows=new int[count][];
        for(int j=0;j<count;j++)rows[j]=Allocate(width);
        if(!rom&&part.Parent.Name=="DM"&&Source.Mode==Mode.Single){
            // The legacy RAM retains its last read when the ALU address is X.
            // Store the five effective address bits, not the unselected ALU word.
            address=address.Select(v=>Mux(At(Kind.FlipFlop,v,aluDriven,I(4),I(5)),v,aluDriven)).ToArray();
        }
        Arrays.Add(new(part,address,rows,rom));
        if(!rom){
            if(part.Symbol.Attr("bus")!="separate")throw new InvalidDataException("Expected separate RAM ports");
            var decoded=Decode(address,And(I(2),I(6)));
            for(int j=0;j<count;j++)for(lane=0;lane<width;lane++)
                At(Kind.FlipFlop,P(7)[lane],decoded[j],I(4),I(5),rows[j][lane]);
        }
        int en=rom?I(2):And(I(2),I(3));
        int[] data=new int[count];
        for(lane=0;lane<width;lane++){
            for(int j=0;j<count;j++)data[j]=rows[j][lane];
            Drive(P(0)[lane],And(Select(data,address),en));
        }
    }
}

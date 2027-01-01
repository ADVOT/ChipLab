using ChipLab.Silicon;
namespace ChipLab.Desktop;

// Local page index. A bus is an ordered list of thread IDs. Never join two
// segments merely because their projected lines cross or labels look alike.
sealed class CircuitBook
{
    public readonly record struct Port(Part Part,int Index)
    {
        public ChipLab.Engine.Terminal End=>Part.Shape().Ports[Index];
        public int[] Bits=>Part.Pins[Index];
        public bool Source=>Part.Name is "Adder" or "Subtractor"?Index is 2 or 4:
            Part.Child==null&&Part.Name is ("ROM" or "RAM")&&Index==0||End.Dir=="o";
        public bool Load=>Part.Name is "Adder" or "Subtractor"?!Source:End.Dir=="i";
        public string Caption=>PinName(Part,Index);
    }
    public sealed record Span(Segment Segment,int[] Bits,Rect Bounds,string Tag,SignalKind Role);
    public enum SignalKind { Data,Control,Clock }
    public sealed class Page
    {
        public readonly Block Block;
        public readonly CircuitDirection Direction;
        TunnelBridge[]? bridges;
        public TunnelBridge[] Bridges=>bridges??=TunnelBridge.Build(this);
        public readonly Span[] Wires;
        public readonly Dictionary<int,List<Port>> Contacts=[];
        public readonly Dictionary<int,List<Part>> Names=[];
        public readonly Dictionary<Part,string> Titles=[];
        public readonly Dictionary<int,List<Span>> Segments=[];
        public readonly Dictionary<Part,Cell[]> Registers=[];
        public readonly Dictionary<int,SignalKind> Roles=[];
        public readonly Dictionary<Part,int> Word=[];
        public readonly Dictionary<Part,int> Way=[];
        public readonly Rect Bounds;
        static void Add<T>(Dictionary<int,List<T>> map,int bit,T item){
            if(!map.TryGetValue(bit,out var list))map.Add(bit,list=[]);
            if(list.Count==0||!EqualityComparer<T>.Default.Equals(list[^1],item))list.Add(item);
        }
        public Page(Fabric f,Block block){
            Block=block;Bounds=RectOf(block.Sheet().Box);Direction=CircuitDirection.Read(block);
            void Role(IEnumerable<int> bits,SignalKind kind){
                foreach(int n in bits)if(Roles.GetValueOrDefault(n)<kind)Roles[n]=kind;
            }
            Role([f.Source.Clk,f.Source.Rst],SignalKind.Clock);
            // Electrical aliases survive when their last visual tunnel disappears.
            foreach(var p in block.Parts){
                if(p.Name is "Tunnel" or "Pin"&&p.Pins.Length>0&&p.Label.Length>0)
                    foreach(var n in p.Pins[0].Distinct())Add(Names,n,p);
                if(p.Name=="Tunnel"&&IsControl(p,0,p.Label))Role(p.Pins[0],SignalKind.Control);
            }
            foreach(var p in block.Drawn()){
                for(int j=0;j<p.Pins.Length;j++){
                    var port=new Port(p,j);
                    foreach(var n in port.Bits.Distinct())Add(Contacts,n,port);
                    string label=port.End.Pin.Length>0?port.End.Pin:p.Name is "Pin" or "Tunnel"?p.Label:"";
                    if(IsControl(p,j,label))Role(port.Bits,SignalKind.Control);
                }
                if(p.Child==null&&p.Name is "Register" or "Counter" or "D Flip-Flop" or "RAM"){
                    var regs=new List<Cell>();
                    for(int u=p.First;u<p.End;u++)if(f.Units[u].Kind==Kind.FlipFlop)regs.Add(f.Units[u]);
                    Registers[p]=regs.ToArray();
                }
            }
            if(block.Name=="GRF-32"){
                foreach(var p in block.Parts.Where(t=>t.Child?.Name=="GRF-Word")){
                    var q=p.Port("Q");
                    var name=Aliases(q).FirstOrDefault(s=>s.Length==3&&s[0]=='R'&&int.TryParse(s[1..],out _));
                    if(name!=null)Word[p]=int.Parse(name[1..]);
                }
            }
            if(block.Name=="Cache Group"){
                // Both Tag and Valid tunnels identify the way, independently
                // of drawing order and the text attached to a block.
                foreach(var p in block.Parts.Where(t=>t.Child?.Name=="Cache Block")){
                    for(int way=0;way<4;way++){
                        bool Has(string name)=>p.Pins.Any(bits=>bits.AsSpan().SequenceEqual(block.Bus(name+way)));
                        if(Has("V")&&Has("T")){Way[p]=way;break;}
                    }
                }
            }
            foreach(var p in block.Drawn())Titles[p]=Title(p);
            Wires=block.Sheet().Wires.Select(s=>{
                var a=s.Ends;int[] ids=s.Bits.Select(k=>block.Nets[k]).ToArray();
                var r=new Rect(new Point(a[0],a[1]),new Point(a[2],a[3]));
                var tag=Name(ids);
                var span=new Span(s,ids,r,tag,KindOf(ids));
                foreach(int n in ids.Distinct())Add(Segments,n,span);
                return span;
            }).ToArray();
        }
        public SignalKind KindOf(int[] bits){
            if(bits.Length==0)return SignalKind.Data;
            var r=Roles.GetValueOrDefault(bits[0]);
            if(r==SignalKind.Data)return r;
            for(int j=1;j<bits.Length;j++)if(Roles.GetValueOrDefault(bits[j])!=r)return SignalKind.Data;
            return r;
        }
        public IEnumerable<string> Aliases(int[] bits){
            if(bits.Length==0||!Names.TryGetValue(bits[0],out var ports))yield break;
            foreach(var p in ports)if(p.Pins[0].AsSpan().SequenceEqual(bits))yield return p.Label;
        }
        public string Name(int[] bits){
            if(bits.Length==0)return "未连接";
            string? tag=Aliases(bits).FirstOrDefault();
            if(tag!=null)return tag;
            if(Contacts.TryGetValue(bits[0],out var contacts)){
                foreach(var p in contacts)if(p.Source&&p.End.Pin.Length>0&&p.Bits.AsSpan().SequenceEqual(bits))return p.End.Pin;
                foreach(var p in contacts)if(p.Load&&p.End.Pin.Length>0&&p.Bits.AsSpan().SequenceEqual(bits))return p.End.Pin;
                foreach(var p in contacts)if(p.Source&&p.Part.Name=="Register"&&p.Part.Label.Length>0)return p.Part.Label;
            }
            return "N"+bits[0]+(bits.Length>1?"["+bits.Length+"]":"");
        }
        public IEnumerable<Port> Endpoints(int[] bus){
            var seen=new HashSet<Port>();
            foreach(var n in bus)if(Contacts.TryGetValue(n,out var ports))
                foreach(var p in ports)if(seen.Add(p))yield return p;
        }
        public string Title(Part p){
            if(Word.TryGetValue(p,out int r))return $"R{r}  {Asm.R(r)}";
            if(Way.TryGetValue(p,out int way))return $"路 {way}  ·  {p.Label}";
            if(p.Name is "Pin" or "Tunnel"&&p.Label.Length>0)return p.Label;
            if(p.Name=="Register"&&p.Label.Length==0&&p.Pins.Length>0){
                var a=Aliases(p.Pins[0]).FirstOrDefault();
                return a==null||a=="Q"?"寄存器":a;
            }
            if(p.Name=="Cache Group"&&p.Label!="")return p.Label;
            if(p.Name=="GRF-32")return "GRF";
            if(p.Name=="Controller")return "Controller";
            if(p.Name=="Multiplexer")return "MUX";
            if(p.Name=="Adder")return "加法器";
            if(p.Name=="Splitter")return "分线器";
            return p.Label.Length>0?p.Label:p.Name;
        }
    }
    public readonly Fabric F;
    readonly Dictionary<Block,Page> pages=[];
    public readonly record struct StoredBit(MemoryArray Memory,int Row,int Bit);
    readonly Dictionary<int,StoredBit> stored=[];
    public CircuitBook(Fabric f){
        F=f;
        // Storage Q is the identity. Never derive a selected row from the
        // address currently on the read port, or from a bank instance number.
        foreach(var m in f.Design.Arrays)
            for(int row=0;row<m.Rows.Length;row++)
                for(int bit=0;bit<m.Rows[row].Length;bit++){
                    int n=m.Rows[row][bit];
                    if(!stored.TryAdd(n,new(m,row,bit)))throw new InvalidDataException("重复的存储位线程");
                }
    }
    public bool Storage(int wire,out StoredBit pos)=>stored.TryGetValue(wire,out pos);
    public int StorageCount=>stored.Count;
    public Page this[Block block]=>pages.TryGetValue(block,out var p)?p:pages[block]=new(F,block);
    public static Rect RectOf(int[] box)=>new(box[0],box[1],Math.Max(1,box[2]),Math.Max(1,box[3]));
    public static int MuxWays(Part p)=>p.Name=="Multiplexer"?1<<int.Parse(p.Symbol.Attr("select","1")):0;
    static bool IsControl(Part p,int index,string name){
        if(p.Name=="Multiplexer")return index>=MuxWays(p)&&index<p.Pins.Length-1;
        if(p.Name=="Register")return index>=2;
        if(p.Name=="Controller"&&p.Shape().Ports[index].Dir=="o")return true;
        if(p.Name is "Decoder" or "Demultiplexer"&&index>=1<<int.Parse(p.Symbol.Attr("select","1")))return true;
        if(p.Name=="GRF-32"&&name is "A1" or "A2" or "A3" or "A4" or "A3_2")return true;
        if((p.Name=="ALU"||p.Name=="EXT")&&index==0&&p.Pins[index].Length<8)return true;
        return name is "WE" or "WE2" or "RegWrite" or "RegDst" or "MemRead" or "MemWrite" or "MemtoReg"
            or "ExtOp" or "EXTop" or "type" or "ALUsrc" or "PCtoReg" or "NPC_Sel" or "Stall" or "Flush"
            or "Enable" or "Sel" or "Touch" or "Put" or "Way" or "HitWay" or "Found" or "Hit1" or "Hit2"
            ||name.StartsWith("Enable",StringComparison.Ordinal)||name.StartsWith("Fwd",StringComparison.Ordinal)||
            (p.Pins[index].Length==1&&(name.Contains("En")||name.EndsWith("_V")||name.Contains("WE")));
    }
    public static string PinName(Part p,int index){
        var t=p.Shape().Ports[index];if(t.Pin.Length>0)return t.Pin;
        if(p.Name is "Pin" or "Tunnel")return p.Label;
        if(p.Name=="Multiplexer"){
            int count=MuxWays(p);
            return index<count?"D"+index:index==count?"Sel":index==p.Pins.Length-1?"Y":"EN";
        }
        string[] pins=p.Name switch{
            "Register"=>["Q","D","CLK","RST","EN"],
            "Adder"=>["A","B","Sum","Cin","Cout"],
            "Subtractor"=>["A","B","Diff","Bin","Bout"],
            "RAM"=>["Q","Addr","Sel","OE","RST","CLK","WE","D"],
            "ROM"=>["Q","Addr","Sel"],
            "ALU"=>["Op","A","B","Y","Zero"],
            _=>[]
        };
        if(index<pins.Length)return pins[index];
        return t.Dir=="o"?"Y":t.Dir=="io"?"端 "+index:"IN"+index;
    }
    public static bool Overlap(int[] x,int[] y){
        if(ReferenceEquals(x,y))return true;
        foreach(int n in x)if(Array.IndexOf(y,n)>=0)return true;
        return false;
    }
    public static bool Expands(Part p)=>p.Child!=null||p.Count>0&&p.Name is not ("Pin" or "Tunnel" or "Text" or "Splitter" or "Probe" or "Clock");
    public static IEnumerable<Part> Owners(Block b){
        var stack=new Stack<Part>();
        for(Part? p=b.Owner;p!=null;p=p.Parent.Owner)stack.Push(p);
        return stack;
    }
    public static string Format(uint value,int width)=>width<=1?value.ToString():"0x"+value.ToString("X"+((width+3)/4));
}

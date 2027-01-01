using System.Text.Json;
using System.Security.Cryptography;

namespace ChipLab.Engine;

public sealed class LogicFile
{
    public required string Original{get;init;}
    public required string Sha256{get;init;}
    public required string Main{get;init;}
    public required Layout[] Modules{get;init;}
    public string Folder{get;private set;}="";
    public string Id{get;private set;}="";
    public static LogicFile Load(string folder,string id)
    {
        var file=JsonSerializer.Deserialize<LogicFile>(File.ReadAllBytes(Path.Combine(folder,id+".json")),
            new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        file.Folder=folder;file.Id=id;
        string digest=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder,file.Original))));
        if(!digest.Equals(file.Sha256,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(file.Original+" 和逐位连接快照不匹配，请重新导入。");
        return file;
    }
    public Layout Definition(string name)=>Modules.Single(q=>q.Name==name);
}
public sealed class Layout
{
    public required string Name{get;init;}
    public int Count{get;init;}
    public required int[] Box{get;init;}
    public required string Diagram{get;init;}
    public required Symbol[] Parts{get;init;}
    public required Segment[] Wires{get;init;}
}
public sealed record Segment(int[] Ends,int[] Bits);
public sealed class Symbol
{
    public required string Name{get;init;}
    public bool Sub{get;init;}
    public required int[] Pos{get;init;}
    public required int[] Box{get;init;}
    public required Terminal[] Ports{get;init;}
    public required Dictionary<string,string> Attrs{get;init;}
    public string Attr(string key,string fallback="")=>Attrs.GetValueOrDefault(key,fallback);
    public string Label=>Attr("label").Trim();
    public string Key=>Name+"@"+Pos[0]+","+Pos[1];
}
public sealed record Terminal(int[] At,string Dir,string Pin,int[] Bits,int[]? Inside);

public sealed class Part
{
    public required Block Parent{get;init;}
    public required Symbol Symbol{get;init;}
    public int Id;
    public int First,End;
    public int Count=>End-First;
    public Block? Child;
    public string Name=>Symbol.Name;
    public string Label=>Symbol.Label;
    public string Title=>!string.IsNullOrWhiteSpace(Label)&&Label!=Name?Name+" · "+Label:Name;
    public string Path=>Parent.Path+"/"+Symbol.Key;
    public int[][] Pins=[];
    public int[] Port(int n)=>Pins[n];
    public int[] Port(string label)=>Port(Array.FindIndex(Symbol.Ports,p=>p.Pin==label));
    public int Input(int pin)=>Pins[pin][0];
    public override string ToString()=>Path;
}
public sealed class Block
{
    public required LogicFile File{get;init;}
    public required Layout Layout{get;init;}
    public required string Path{get;init;}
    public Part? Owner;
    public int[] Nets=[];
    public Part[] Parts=[];
    public IEnumerable<Block> Children=>Parts.Where(p=>p.Child!=null).Select(p=>p.Child!);
    public int First,End;
    public string Name=>Layout.Name;
    public Block Child(string name)=>Children.Single(b=>b.Name==name);
    public Part Sub(string name)=>Parts.Single(p=>p.Child?.Name==name);
    public int[] Pin(string label)=>Parts.First(p=>p.Name=="Pin"&&p.Label==label).Port(0);
    public int[] Bus(string label)=>Parts.First(p=>p.Name=="Tunnel"&&p.Label==label).Port(0);
    public int[] Signal(string label)=>Parts.First(p=>p.Name is "Tunnel" or "Pin" && p.Label==label).Port(0);
    public IEnumerable<Part> Labelled(string name)=>Parts.Where(p=>p.Label==name);
    public override string ToString()=>Path;
}
public enum Mode { Single, Pipeline, Cache }
public enum MemoryPath { Linked, Original }
public sealed record Attachment(Part Dm,int[] Output,int[] PrivateRead,int[] Request,int[] PrivateWrite);
public sealed record Bias(Part Part,int Port,int Bit,int Node,bool High,string Reason);
public sealed record SignalConnection(Part Symbol,int Port,int[] External,int[] Internal);

// Build one electrical node per bit, including unlabeled subcircuit pins. Physical
// aliases are resolved before logic synthesis; wire IDs are stable across runs.
public sealed class Netlist
{
    public List<Block> Blocks{get;}=[];
    public List<Part> Parts{get;}=[];
    public List<SignalConnection> Connections{get;}=[];
    public int NodeCount{get;private set;}
    public Block? Cpu{get;private set;}
    public Block? Cache{get;private set;}
    public Part? Adapter{get;private set;}
    public Attachment? Link{get;private set;}
    public Mode Mode{get;}
    public MemoryPath Memory{get;}
    public bool Extended{get;}
    public int Clk{get;private set;}
    public int Rst{get;private set;}
    public int Linked{get;private set;}
    readonly List<int> aliases=[0,1];
    int[] Allocate(int count){
        var a=new int[count];
        for(int k=0;k<count;k++){a[k]=aliases.Count;aliases.Add(a[k]);}
        return a;
    }
    int Root(int v){while(aliases[v]!=v){aliases[v]=aliases[aliases[v]];v=aliases[v];}return v;}
    void Unite(int[] l,int[] r){
        if(l.Length!=r.Length||l.Length==0)throw new InvalidDataException("Port widths disagree");
        for(int i=0;i<l.Length;i++){int a=Root(l[i]),b=Root(r[i]);if(a!=b)aliases[Math.Max(a,b)]=Math.Min(a,b);}
    }
    Block Expand(LogicFile file,Layout layout,string path,Part? owner=null)
    {
        var b=new Block{File=file,Layout=layout,Path=path,Owner=owner,Nets=Allocate(layout.Count)};
        Blocks.Add(b);
        b.Parts=layout.Parts.Select(s=>{
            var p=new Part{Id=Parts.Count,Symbol=s,Parent=b,Pins=s.Ports.Select(q=>q.Bits.Select(i=>b.Nets[i]).ToArray()).ToArray()};
            Parts.Add(p);return p;
        }).ToArray();
        foreach(var p in b.Parts.Where(p=>p.Symbol.Sub)){
            var inner=Expand(file,file.Definition(p.Name),p.Path,p);p.Child=inner;
            foreach(var (k,term) in p.Symbol.Ports.Index()){
                if(term.Inside==null)throw new InvalidDataException("Missing child location "+p.Path);
                var pin=inner.Parts.Single(q=>q.Name=="Pin"&&q.Symbol.Pos.SequenceEqual(term.Inside));
                if(!pin.Label.Equals(term.Pin,StringComparison.Ordinal)||pin.Symbol.Ports[0].Dir==term.Dir)
                    throw new InvalidDataException("Child port mismatch "+p.Path+"/"+term.Pin);
                var port=p.Port(k);
                if(owner==null&&Mode!=Mode.Cache&&p.Name=="DM"&&term.Pin is "Data" or "WE"){
                    // The original DM is retained. Its read/write connections
                    // pass through the explicit memory interface below.
                    continue;
                }
                Unite(port,pin.Port(0));Connections.Add(new(p,k,port,pin.Port(0)));
            }
        }
        return b;
    }
    public Netlist(string folder,Mode mode,MemoryPath memory=MemoryPath.Linked,bool extended=false)
    {
        Mode=mode;Memory=memory;Extended=extended;
        if(extended&&(mode==Mode.Cache||memory!=MemoryPath.Linked))throw new ArgumentException("特权扩展需与 Cache 和主存联机");
        if(mode!=Mode.Cache){
            var src=LogicFile.Load(folder,mode==Mode.Single?"cpu":"pipe");
            Cpu=Expand(src,src.Definition(src.Main),"CPU");
        }
        var cache=LogicFile.Load(folder,"lru");
        Cache=Expand(cache,cache.Definition(cache.Main),"Cache");
        if(Cpu is not null){
            var dm=Cpu.Sub("DM");
            Link=new(dm,dm.Port("Data"),dm.Child!.Pin("Data"),dm.Port("WE"),dm.Child.Pin("WE"));
            Unite(Cpu.Parts.Single(t=>t.Name=="Clock").Port(0),Cache.Pin("Clk"));
            Unite(Cpu.Pin("reset"),Cache.Pin("Reset"));
            if(!extended)Unite(dm.Port("Addr"),Cache.Pin("MemAddr"));
            Unite(dm.Port("WD"),Cache.Pin("MemData"));
            Adapter=new Part{Parent=Cpu,Id=Parts.Count,Symbol=new Symbol{Name="MemoryLink",Sub=false,Box=[0,0,0,0],Pos=[0,0],Ports=[],Attrs=[]}};
            Parts.Add(Adapter);
        }
        int[] sel=Allocate(1);
        var dense=new Dictionary<int,int>();
        int Index(int v){int r=Root(v);if(!dense.TryGetValue(r,out int n))dense.Add(r,n=dense.Count);return n;}
        Index(0);Index(1);
        for(int i=2;i<aliases.Count;i++)Index(i);
        void Map(int[] arr){for(int k=0;k<arr.Length;k++)arr[k]=Index(arr[k]);}
        foreach(var b in Blocks){
            Map(b.Nets);
            foreach(var p in b.Parts)foreach(var a in p.Pins)Map(a);
        }
        Linked=Index(sel[0]);NodeCount=dense.Count;
        Clk=Cache.Pin("Clk")[0];Rst=Cache.Pin("Reset")[0];
        if(Connections.Any(c=>!c.External.SequenceEqual(c.Internal)))throw new InvalidDataException("Hierarchy connection lost");
    }
}

using System.IO;
using System.Text.Json;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using ChipLab.Engine;
using Layout=ChipLab.Engine.Layout;
using Symbol=ChipLab.Engine.Symbol;
namespace ChipLab.Desktop;

// A symbol on the factored schematic never becomes a synthetic Part of the
// simulated CPU. Only wires with checked ordered bit identities can be probed.
// A many-gate implementation is an explicit list, not a representative MOS.
sealed class PipelineProjection
{
    sealed class Binding
    {
        public required string Reference{get;init;}
        public required string Drawing{get;init;}
        public required string Source{get;init;}
        public required string Modules{get;init;}
        public string? Cache{get;init;}
        public string? Lru{get;init;}
        public string? Extension{get;init;}
        public required int[] Bits{get;init;}
        public required Dictionary<string,int[]> Pages{get;init;}
        public required Dictionary<string,Dictionary<string,string>> Parts{get;init;}
        public Dictionary<string,Dictionary<string,int[]>> Origins{get;init;}=[];
    }
    public sealed record Contact(string Label,int[] Nodes,bool Output,Point At);
    public sealed record Device(Symbol Shape,Rect Frame,int Index,string Tag,Contact[] Ports,int[] SourceIds)
    {
        public int[] Result=>Ports.FirstOrDefault(p=>p.Output&&p.Nodes.Length>0)?.Nodes??
            (Shape.Name is "Pin" or "Tunnel" or "Probe" or "Splitter"&&Ports.Length>0?Ports[0].Nodes:[]);
        public string Id=>Shape.Key;
    }
    public sealed record Wire(Point A,Point B,Rect Frame,int[] Nodes,string Tag,int Index);
    // A label denotes the complete ordered bus. Adjacent slices frequently
    // share their LSB, so a dictionary keyed by the first wire is ambiguous.
    sealed class BusKey:IEqualityComparer<int[]> {
        public bool Equals(int[]? a,int[]? b)=>ReferenceEquals(a,b)||
               a!=null&&b!=null&&a.AsSpan().SequenceEqual(b);
        public int GetHashCode(int[] a)=>a.Length==0?0:HashCode.Combine(a.Length,a[0],a[^1]);
    }
    public sealed class Page
    {
        public readonly Layout Layout;
        public readonly Device[] Devices;
        public readonly Wire[] Wires;
        public readonly Device[] Selectors;
        public readonly Device[] Tables;
        public readonly Rect Bounds;
        public readonly Dictionary<string,Device> ByKey=[];
        public Page(Layout sheet,int[] nodes,Dictionary<string,string> tags,Dictionary<string,int[]> source){
            Layout=sheet;Bounds=CircuitBook.RectOf(sheet.Box);
            int[] Resolve(int[] local){
                int[] bits=Array.ConvertAll(local,k=>nodes[k]);
                return bits.Length>0&&Array.TrueForAll(bits,n=>n>=0)?bits:[];
            }
            var names=new Dictionary<int[],string>(new BusKey());
            foreach(var part in sheet.Parts){
                foreach(var pin in part.Ports){
                    string name=part.Name is "Pin" or "Tunnel"?part.Label:pin.Pin;
                    if(name.Length!=0&&pin.Bits.Length>0)names.TryAdd(pin.Bits,name);
                }
            }
            Devices=new Device[sheet.Parts.Length];
            foreach(var (idx,p) in sheet.Parts.Index()){
                string tag=tags.GetValueOrDefault(p.Key,p.Label);
                var contacts=new Contact[p.Ports.Length];
                foreach(var (i,q) in p.Ports.Index()){
                    string label=q.Pin!=""?q.Pin:p.Name is "Pin" or "Tunnel"?p.Label:
                        q.Bits.Length>0?names.GetValueOrDefault(q.Bits,""):"";
                    bool output=p.Name switch{
                        "Adder"=>i is 2 or 4,
                        "ROM"=>i==0, // Logisim 2.7.1 declares the read port as io.
                        _=>q.Dir=="o"
                    };
                    contacts[i]=new(label,Resolve(q.Bits),output,new(q.At[0],q.At[1]));
                }
                var device=new Device(p,CircuitBook.RectOf(p.Box),idx,tag,contacts,source.GetValueOrDefault(p.Key,[]));
                Devices[idx]=device;
                if(p.Name!="Text")ByKey.Add(p.Key,device);
            }
            Selectors=Devices.Where(d=>d.Shape.Name=="Multiplexer"&&d.Result.Length!=0)
                    .OrderByDescending(d=>d.Tag.StartsWith("EN → "))
                    .ThenByDescending(d=>d.Shape.Attr("select","1")).ThenByDescending(d=>d.Result.Length).ToArray();
            Tables=Devices.Where(d=>d.Shape.Name=="ROM"&&d.SourceIds.Length>1).ToArray();
            Wires=new Wire[sheet.Wires.Length];
            foreach(var (idx,seg) in sheet.Wires.Index()){
                var e=seg.Ends;Point a=new(e[0],e[1]),b=new(e[2],e[3]);
                Wires[idx]=new(a,b,new(a,b),Resolve(seg.Bits),seg.Bits.Length>0?names.GetValueOrDefault(seg.Bits,""):"",idx);
            }
        }
    }
    public readonly Fabric Machine;
    public readonly LogicFile File;
    public readonly Dictionary<string,Page> Pages=[];
    public Page Root=>Pages[File.Main];
    public bool SystemCore=>File.Id=="soc";
    static readonly ConditionalWeakTable<Fabric,Lazy<Task<PipelineProjection>>> jobs=new();
    public static Task<PipelineProjection> Open(Fabric f)=>jobs.GetValue(f,
        static machine=>new(()=>Task.Run(()=>new PipelineProjection(machine)))).Value;
    public static async Task Prepare(Fabric f,bool paper){
        var chart=await Open(f).ConfigureAwait(false);
        await CircuitArt.Prepare(chart.File,paper).ConfigureAwait(false);
    }
    PipelineProjection(Fabric f){
        Machine=f;string id=f.Source.Extended?"soc":"blocks";
        string dir=f.Cpu.File.Folder;
        File=LogicFile.Load(dir,id);
        using var stream=System.IO.File.OpenRead(Path.Combine(dir,id+".binding.json"));
        var bind=JsonSerializer.Deserialize<Binding>(stream,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})
            ??throw new InvalidDataException("缺少模块端口映射");
        string Hash(string name){
            using var input=System.IO.File.OpenRead(Path.Combine(dir,name));
            return Convert.ToHexStringLower(SHA256.HashData(input));
        }
        void Check(bool ok,string name){
            if(!ok)throw new InvalidDataException("流水线模块索引与原图不匹配 · "+name);
        }
        Check(f.Cpu.File.Id=="pipe"&&bind.Reference==Hash("pipe.json")&&bind.Source==f.Cpu.File.Sha256
              &&bind.Drawing==Hash(id+".json")&&File.Sha256==bind.Modules,"端口版本");
        if(SystemCore)Check(bind.Cache==f.Cache.File.Sha256&&bind.Lru==Hash("lru.json")&&
                bind.Extension==Hash("Pipeline-System.circ"),"Cache / 系统核版本");
        int Bit(int k)=>k==-1?-1:SystemCore?k<0?f.Cache.Nets[-2-k]:k:f.Cpu.Nets[k];
        foreach(var (name,mapping) in bind.Pages.Append(new(File.Main,bind.Bits))){
            var sheet=File.Definition(name);
            var ids=Array.ConvertAll(mapping,Bit);
            Check(ids.Length==sheet.Count&&ids.All(n=>n>=-1&&n<f.Values.Length),name);
            if(name==File.Main)Check(!ids.Contains(-1),"顶层未标端子");
            var page=new Page(sheet,ids,bind.Parts.GetValueOrDefault(name,[]),bind.Origins.GetValueOrDefault(name,[]));
            Pages.Add(name,page);
        }
        if(SystemCore){
            foreach(var (k,bit) in new[]{("clk","Clk"),("reset","Reset"),("mem_addr","MemAddr"),
                    ("mem_write","MemWrite"),("mem_read","MemRead"),("M_RD","OutData"),
                    ("M_WD","MemData"),("hits","Hit"),("requests","All")}){
                Check(Root.Devices.Any(p=>p.Shape.Name=="Tunnel"&&p.Tag==k&&p.Result.SequenceEqual(f.Cache.Pin(bit))),k);
            }
            foreach(var page in Pages.Values){
                foreach(var d in page.Devices.Where(p=>p.SourceIds.Length>0)){
                    Check(d.Result.Length>0&&d.Result.All(n=>f.Drivers[n]>=0&&f.Owner(f.Drivers[n]).Name==page.Layout.Name),d.Id);
                }
            }
        }else{
            foreach(string k in new[]{"PC","Instr","D_IR","E_IR","M_IR","W_IR","Stall","Flush","RegData","W_Dest","RegWrite"}){
                int[] bits=f.Cpu.Bus(k);
                Check(Root.Devices.SelectMany(p=>p.Ports).Any(p=>p.Label==k&&p.Nodes.SequenceEqual(bits)),k);
            }
        }
    }
}

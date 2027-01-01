using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
namespace ChipLab.Silicon;

public sealed record PinLoads(string Id,string Sha,Dictionary<string,double[]> Pins);
public sealed record RcCorner(string Rc,string Sha,int Nodes,int Resistors,int Coupling,int Terminals,int MaxNodes,long[] Offsets);
public sealed record RcHeader(int Schema,string Result,string Design,string Key,string Gds,string Atlas,
    string Script,string Sdc,int Nets,int Blocks,double OutputLoad,RcCorner[] Variants,PinLoads[] Liberty);
public readonly record struct CoupledPin(int Point,int Net,int End,double Femtofarads);
public readonly record struct RcPoint(int Code,double Ground){
    public bool IsPin=>Code>=0;
    public int Cell=>IsPin?Code>>6:-1;
    public int Pin=>IsPin?Code&63:-1;
}
public readonly record struct Resistance(int A,int B,double Ohms);

// Indices -1 are top-level terminals. -2-k is numbered node k in this
// particular SPEF. A numeric node is NOT an (x,y) position in the GDS.
public sealed class RcAtlas
{
    public readonly Die Die;
    public readonly RcHeader Header;
    public readonly string Hash;
    readonly string path;
    readonly Dictionary<int,Terminal> ports;
    readonly double[][][][] loads;
    public const int Unit=64;
    public RcAtlas(Die die,PortMap map,string file){
        Die=die;path=file;
        ports=map.Terminals.ToDictionary(t=>t.Net);
        using var f=File.OpenRead(file);
        Hash=Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
        f.Position=0;
        using var reader=new BinaryReader(f,Encoding.UTF8);
        if(map.Gds!=die.Report.Gds||!reader.ReadBytes(8).SequenceEqual("CLRC0001"u8.ToArray()))throw new InvalidDataException("SPEF 版图标记");
        f.Seek(-8,SeekOrigin.End);
        int len=reader.ReadInt32();
        if(len<1||len>4_000_000||!reader.ReadBytes(4).SequenceEqual("RC01"u8.ToArray()))throw new InvalidDataException("SPEF 尾标记");
        f.Seek(-len-8,SeekOrigin.End);
        var expected=f.Position;
        Header=JsonSerializer.Deserialize<RcHeader>(reader.ReadBytes(len),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        var h=Header;
        if(h.Schema!=1||h.Result!="PASS"||h.Design!=die.Report.Top||h.Key!=die.Key||h.Gds!=die.Report.Gds||h.Atlas!=die.Hash||
            h.Nets!=die.Nets.Length||h.Blocks!=128||h.OutputLoad!=25||h.Variants.Length!=3||
            !h.Variants.Select(x=>x.Rc).SequenceEqual(new[]{"nom","min","max"})||
            !h.Liberty.Select(x=>x.Id).SequenceEqual(new[]{"tt_025C_1v80","ff_n40C_1v95","ss_100C_1v60"}))
            throw new InvalidDataException("RC 分块索引版本");
        long offset=8;
        foreach(var c in h.Variants){
            if(c.Nodes!=h.Nets-2+c.Resistors||c.Terminals<1||c.Offsets.Length!=(h.Nets-2+h.Blocks-1)/h.Blocks+1||
              c.Offsets[0]!=offset||c.Offsets.Zip(c.Offsets.Skip(1)).Any(t=>t.Second<=t.First))
                throw new InvalidDataException("SPEF 分块目录不完整");
            offset=c.Offsets[^1];
        }
        if(offset!=expected)throw new InvalidDataException("RC 数据边界");
        loads=h.Liberty.Select(v=>die.Header.Library.Select(m=>m.Pins.Select(pin=>
            v.Pins.GetValueOrDefault(m.Name+"."+pin)??[]).ToArray()).ToArray()).ToArray();
    }
    public bool Output(int net)=>ports.TryGetValue(net,out var t)&&t.Direction=="OUTPUT";
    public string FullName(int net,int code){
        if(code==-1)return ports[net].Name;
        if(code<0)return Die.Nets[net]+":"+(-code-2);
        var c=Die.Chips[code/Unit];return c.Name+":"+c.M.Pins[code%Unit];
    }
    public double InputCap(int net,RcPoint p,int pvt,bool rise){
        if(!p.IsPin)return p.Code==-1&&Output(net)?Header.OutputLoad:0;
        var pin=loads[pvt][Die.Chips[p.Cell].MasterId][p.Pin];
        if(pin.Length!=2||!(pin[0]>=0&&pin[1]>=0))throw new InvalidDataException("Liberty 输入电容");
        return pin[rise?0:1];
    }
    public void PinCheck(int net,int code,bool? driver){
        if(code< -1)return;
        if(code==-1){
            if(!ports.TryGetValue(net,out var t)||driver!=null&&driver!=(t.Direction=="INPUT"))throw new InvalidDataException("RC 核心端口");
        }else{
            var c=Die.Chips[code/Unit];int pin=code%Unit;
            if(c.Nets[pin]!=net||driver!=null&&driver!=c.M.OutPins.Contains(pin))throw new InvalidDataException("RC 标准单元引脚");
        }
    }
    public int PinCount(int net)=>Die.Loads[net].Length+(Die.Driver[net]>=0?1:0)+(ports.ContainsKey(net)?1:0);
    public RcNetwork Read(int net,int variant){
        if(net<2||net>=Header.Nets)throw new ArgumentOutOfRangeException(nameof(net));
        using var f=File.OpenRead(path);
        return Group(f,variant,(net-2)/Header.Blocks,net).Single();
    }
    public IEnumerable<RcNetwork> Nets(int variant){
        using var f=File.OpenRead(path);
        for(int block=0;block<Header.Variants[variant].Offsets.Length-1;block++)
            foreach(var net in Group(f,variant,block,-1))yield return net;
    }
    IEnumerable<RcNetwork> Group(Stream f,int v,int block,int target){
        var table=Header.Variants[v].Offsets;
        f.Position=table[block];
        int length=checked((int)(table[block+1]-f.Position));
        byte[] bytes=new byte[length];f.ReadExactly(bytes);
        using var packed=new MemoryStream(bytes);
        using var inflate=new ZLibStream(packed,CompressionMode.Decompress);
        using var raw=new MemoryStream();
        inflate.CopyTo(raw);raw.Position=0;
        using var input=new BinaryReader(raw);
        int start=block*Header.Blocks+2;
        for(int i=start;i<Math.Min(Header.Nets,start+Header.Blocks);i++){
            int count=input.ReadInt32();
            if(count<24||raw.Position+count>raw.Length)throw new InvalidDataException("SPEF 节点长度");
            long next=raw.Position+count;
            if(target<0||i==target){
                var r=new RcNetwork(this,i,v,input);
                if(raw.Position!=next)throw new InvalidDataException("RC 节点长度错误");
                yield return r;
            }else raw.Position=next;
        }
        if(raw.Position!=raw.Length)throw new InvalidDataException("RC 分块长度错误");
    }
}
public sealed class RcNetwork
{
    public readonly RcAtlas Atlas;
    public readonly int Net,Variant;
    public readonly double Total,Ground,Coupled;
    public readonly RcPoint[] Nodes;
    public readonly CoupledPin[] Neighbors;
    public readonly Resistance[] Edges;
    public readonly int[] Parent,Order;
    public readonly double[] Upstream,Ohms,Caps;
    public string Name=>Atlas.Die.Nets[Net];
    public string Label(int i)=>Atlas.FullName(Net,Nodes[i].Code);
    public string FarLabel(CoupledPin t)=>Atlas.FullName(t.Net,t.End);
    internal RcNetwork(RcAtlas atlas,int net,int variant,BinaryReader r){
        Atlas=atlas;Net=net;Variant=variant;
        Total=r.ReadDouble();int n=r.ReadUInt16(),m=r.ReadUInt16();
        if(n<1||n>atlas.Header.Variants[variant].MaxNodes||!double.IsFinite(Total)||Total<0)throw new InvalidDataException(Name+" 总电容");
        Nodes=new RcPoint[n];Caps=new double[n];
        int terms=0;
        for(int i=0;i<n;i++){
            int code=r.ReadInt32();double c=r.ReadDouble();
            atlas.PinCheck(net,code,i==0);if(code>=-1)terms++;
            if(!double.IsFinite(c)||c<0||code< -1&&i==0)throw new InvalidDataException(Name+" 容值或根节点");
            for(int k=0;k<i;k++)if(Nodes[k].Code==code)throw new InvalidDataException(Name+" 重复节点");
            Nodes[i]=new(code,c);Ground+=c;Caps[i]=c;
        }
        if(terms!=atlas.PinCount(net))throw new InvalidDataException(Name+" 引脚数与 GDS 不一致");
        Edges=new Resistance[n-1];
        var first=new int[n];Array.Fill(first,-1);
        var next=new int[2*(n-1)];
        for(int i=0;i<Edges.Length;i++){
            int a=r.ReadUInt16(),b=r.ReadUInt16();double x=r.ReadDouble();
            if(a>=n||b>=n||a==b||!(x>0&&double.IsFinite(x)))throw new InvalidDataException(Name+" 电阻");
            Edges[i]=new(a,b,x);
            next[2*i]=first[a];first[a]=2*i;
            next[2*i+1]=first[b];first[b]=2*i+1;
        }
        Neighbors=new CoupledPin[m];
        for(int i=0;i<m;i++){
            int a=r.ReadUInt16(),target=r.ReadInt32(),p=r.ReadInt32();double c=r.ReadDouble();
            if(a>=n||target==net||target<2||target>=atlas.Header.Nets||!(c>=0&&double.IsFinite(c)))throw new InvalidDataException(Name+" 耦合电容");
            atlas.PinCheck(target,p,null);
            Neighbors[i]=new(a,target,p,c);Coupled+=c;Caps[a]+=c;
        }
        if(Math.Abs(Ground+Coupled-Total)>Math.Max(1e-8,Total*1.051e-5))throw new InvalidDataException(Name+" 电容总量不符");
        Order=new int[n];Parent=new int[n];Ohms=new double[n];Upstream=new double[n];
        Array.Fill(Parent,-2);Parent[0]=-1;int end=1;
        for(int j=0;j<end;j++){
            int here=Order[j];
            for(int link=first[here];link>=0;link=next[link]){
                var edge=Edges[link/2];
                int k=(link&1)==0?edge.B:edge.A;
                if(k==Parent[here])continue;
                if(Parent[k]!=-2)throw new InvalidDataException(Name+" 电阻非树结构");
                Order[end++]=k;Parent[k]=here;
                Upstream[k]=edge.Ohms;Ohms[k]=Ohms[here]+edge.Ohms;
            }
        }
        if(end!=n)throw new InvalidDataException(Name+" 存在不可达电极");
    }
    public int Index(Landing p)=>Array.FindIndex(Nodes,v=>v.Code==(p.Cell<0?-1:p.Cell*64+p.Node));
    public int[] Branch(int i){
        var a=new List<int>();
        for(;i>=0;i=Parent[i])a.Add(i);
        a.Reverse();return a.ToArray();
    }
    // Ideal source first moment. Neighbouring nets are quiet. This is not
    // SDF arc timing, a transistor edge or a measured 50-percent crossing.
    public RcResult Solve(int pvt,bool rise){
        var shunt=(double[])Caps.Clone();double pins=0;
        for(int j=1;j<Nodes.Length;j++)if(Nodes[j].Code>=-1){
            double cap=Atlas.InputCap(Net,Nodes[j],pvt,rise);
            pins+=cap;shunt[j]+=cap;
        }
        var sum=(double[])shunt.Clone();var fs=new double[Nodes.Length];
        for(int j=Order.Length-1;j>0;j--){
            int k=Order[j];sum[Parent[k]]+=sum[k];
        }
        for(int j=1;j<Order.Length;j++){
            int k=Order[j];fs[k]=fs[Parent[k]]+Upstream[k]*sum[k];
        }
        return new(this,pvt,rise,pins,shunt,sum,fs);
    }
}
public sealed record RcResult(RcNetwork Tree,int Pvt,bool Rise,double Loads,double[] Shunt,double[] Below,double[] MomentFs);

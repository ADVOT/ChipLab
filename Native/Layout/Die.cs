using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace ChipLab.Silicon;

// Coordinates remain integral nanometres, origin at lower left as in the GDS.
// There is no procedurally generated geometry in this representation.
public readonly record struct NmRect(int Left,int Bottom,int Right,int Top)
{
    public int Width=>Right-Left;
    public int Height=>Top-Bottom;
    public int X=>(Left+Right)>>1;
    public int Y=>(Bottom+Top)>>1;
    public bool Contains(int x,int y)=>x>=Left&&x<Right&&y>=Bottom&&y<Top;
    public bool Touches(NmRect r)=>r.Right>Left&&r.Left<Right&&r.Top>Bottom&&r.Bottom<Top;
    public NmRect Expand(int n)=>new(Left-n,Bottom-n,Right+n,Top+n);
}
[StructLayout(LayoutKind.Sequential,Pack=4)]
public readonly record struct MaskBox(int Layer,int Net,int Left,int Bottom,int Right,int Top)
{
    public NmRect Rect=>new(Left,Bottom,Right,Top);
}
public sealed record Device(string Id,string Model,int Gate,int Drain,int Source,int Bulk,bool DrainLeft,bool P,int[] Box)
{
    public NmRect Rect=>new(Box[0],Box[1],Box[2],Box[3]);
    public string Type=>P?"PMOS":"NMOS";
    public bool Conducts(int[] state)=>state[Gate]==(P?0:1);
}
public sealed class Master
{
    public required string Name{get;init;}
    public required string[] Pins{get;init;}
    public required string[] Nodes{get;init;}
    public required string[] Input{get;init;}
    public required string[] Output{get;init;}
    public required int[][] States{get;init;}
    public required int[][] Shapes{get;init;}
    public required Device[] Mos{get;init;}
    public int Height{get;init;}
    public int Width{get;init;}
    public bool Sequential{get;init;}
    public int[] InPins{get;private set;}=[];
    public int[] OutPins{get;private set;}=[];
    public MaskBox[] Masks{get;private set;}=[];
    public int D{get;private set;}
    public int Clock{get;private set;}
    public int Clear{get;private set;}
    public bool Auxiliary=>Name.StartsWith("fill_")||Name.StartsWith("tap")||Name.StartsWith("decap")||Name.StartsWith("diode");
    public void Compile(){
        if(!Nodes.Take(Pins.Length).SequenceEqual(Pins))throw new InvalidDataException("Incorrect ordered terminal map "+Name);
        InPins=Input.Select(n=>Array.IndexOf(Pins,n)).ToArray();
        OutPins=Output.Select(n=>Array.IndexOf(Pins,n)).ToArray();
        D=Array.IndexOf(Pins,"D");Clock=Array.IndexOf(Pins,"CLK");Clear=Array.IndexOf(Pins,"RESET_B");
        if(Width<1||Height<1||InPins.Any(i=>i<0)||OutPins.Any(i=>i<0)
            ||States.Length!=(1<<(InPins.Length+(Sequential?1:0)))||States.Any(r=>r.Length!=Nodes.Length)
            ||Sequential&&(D<0||Clock<0||OutPins.Length!=1))throw new InvalidDataException("Invalid master "+Name);
        Masks=Shapes.Select(s=>new MaskBox(s[0],s[1],s[2],s[3],s[4],s[5])).OrderBy(r=>r.Layer).ThenBy(r=>r.Bottom).ToArray();
        foreach(var mos in Mos){
            if(mos.Rect.Width<=0||mos.Rect.Height<=0||States.Any(v=>v[mos.Gate] is <0 or >1))
                throw new InvalidDataException($"{Name}.{mos.Id} unresolved electrode");
        }
    }
}
public sealed record DieReport(string Top,int Width,int Height,string Gds,string Def,string Library,string Spice,
    int Instances,int Transistors,int Nmos,int Pmos,int LogicMos,int DecapMos,int GateNetworkMatches,int StaticByCell,
    int ContactsInsideCells,int RoutingRectangles,string Logisim,string LogisimSha,string RtlSha,string WireCheck,int Nets);
public sealed record DieHeader(int Schema,string Key,DieReport Report,Master[] Library,JsonElement Layers,Dictionary<string,int> Ports);
public sealed class Placement
{
    public readonly string Name;
    public int Index{get;internal set;}
    public readonly int X,Y,Flip,FirstDevice,MasterId;
    public readonly Master M;
    public readonly int[] Nets;
    public NmRect Bounds=>new(X,Y,X+M.Width,Y+M.Height);
    public Placement(string name,Master master,int masterId,int x,int y,int flip,int start,int[] nets)
        =>(Name,M,MasterId,X,Y,Flip,FirstDevice,Nets)=(name,master,masterId,x,y,flip,start,nets);
    public NmRect Transform(NmRect b){
        int x=(Flip&1)==0?X+b.Left:X+M.Width-b.Right;
        int y=(Flip&2)==0?Y+b.Bottom:Y+M.Height-b.Top;
        return new(x,y,x+b.Width,y+b.Height);
    }
    public NmRect DeviceBox(int index)=>Transform(M.Mos[index].Rect);
    public int PinNet(int index)=>index>=0&&index<Nets.Length?Nets[index]:-1;
    public int Vector(byte[] signals){
        int code=0;var pins=M.InPins;
        for(int j=0;j<pins.Length;j++){
            int n=Nets[pins[j]];if(n>=0)code|=signals[n]<<j;
        }
        if(M.Sequential)code|=signals[Nets[M.OutPins[0]]]<<pins.Length;
        return code;
    }
    public int[] State(byte[] signals)=>M.States[Vector(signals)];
}

// Repeated geometry stays in its master. The spatial directory bounds picking
// and drawing costs by the camera's visible area. Long supply straps are indexed
// in each intersected bin once, then de-duplicated per query.
public sealed class SpatialDirectory
{
    const int B=12000;
    readonly int columns,rows,count;
    readonly int[][] index;
    readonly int[] stamps;
    int serial;
    public SpatialDirectory(int w,int h,int n,Func<int,NmRect> get){
        columns=1+w/B;rows=1+h/B;count=n;
        var cells=new List<int>?[columns*rows];stamps=new int[n];
        for(int j=0;j<n;j++){
            var rect=get(j);
            int x1=Math.Clamp(rect.Left/B,0,columns-1),x2=Math.Clamp(rect.Right/B,0,columns-1);
            int y1=Math.Clamp(rect.Bottom/B,0,rows-1),y2=Math.Clamp(rect.Top/B,0,rows-1);
            for(int y=y1;y<=y2;y++)for(int x=x1;x<=x2;x++)
                (cells[y*columns+x]??=new(16)).Add(j);
        }
        index=cells.Select(c=>c?.ToArray()??[]).ToArray();
    }
    public void Query(NmRect r,List<int> hits){
        hits.Clear();
        if(r.Right<0||r.Top<0)return;
        int x0=Math.Max(r.Left/B,0),x1=Math.Min(r.Right/B,columns-1);
        int y0=Math.Max(r.Bottom/B,0),y1=Math.Min(r.Top/B,rows-1);
        if(x0==0&&y0==0&&x1==columns-1&&y1==rows-1){
            hits.EnsureCapacity(count);for(int j=0;j<count;j++)hits.Add(j);return;
        }
        if(++serial==0){Array.Clear(stamps);serial=1;}
        for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)
            foreach(int k in index[y*columns+x])if(stamps[k]!=serial){stamps[k]=serial;hits.Add(k);}
    }
}
public sealed class Die
{
    public DieHeader Header{get;}
    public string Hash{get;}
    public DieReport Report=>Header.Report;
    public string Key=>Header.Key;
    public Placement[] Chips{get;}
    public int Width=>Report.Width;
    public int Height=>Report.Height;
    public string[] Nets{get;}
    public MaskBox[] Routes{get;}
    public int[][] NetRoutes{get;}
    public SpatialDirectory Cells{get;}
    public SpatialDirectory Tracks{get;}
    public Dictionary<string,int> ByName{get;}=new(StringComparer.Ordinal);
    public int[] Driver{get;}
    public int[][] Loads{get;}
    public int[] Order{get;}
    public int[] Storage{get;}
    public Die(string path)
    {
        using var raw=File.OpenRead(path);
        Hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(raw)).ToLowerInvariant();raw.Position=0;
        using var zip=new GZipStream(raw,CompressionMode.Decompress);
        using var r=new BinaryReader(new BufferedStream(zip,131072),Encoding.UTF8);
        string Str(){
            int n=r.ReadInt32();if(n<0||n>1000000)throw new InvalidDataException();
            var data=r.ReadBytes(n);if(data.Length!=n)throw new EndOfStreamException();
            return Encoding.UTF8.GetString(data);
        }
        if(Encoding.ASCII.GetString(r.ReadBytes(8))!="CLGDS004")throw new InvalidDataException("不支持的版图索引");
        int len=r.ReadInt32();if(len<0||len>32000000)throw new InvalidDataException("版图库长度不符");
        Header=JsonSerializer.Deserialize<DieHeader>(r.ReadBytes(len),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        foreach(var m in Header.Library)m.Compile();
        if(Header.Schema!=4||Report.WireCheck!="PASS"||Report.Transistors!=Report.GateNetworkMatches
            ||Report.Nmos+Report.Pmos!=Report.Transistors)throw new InvalidDataException("版图连接检查未通过");
        int count=r.ReadInt32();if(count!=Report.Nets||count>1000000)throw new InvalidDataException("线网数目不符");
        Nets=new string[count];Driver=Enumerable.Repeat(-1,count).ToArray();
        for(int j=0;j<count;j++)Nets[j]=Str();
        int nCells=r.ReadInt32();
        if(nCells!=Report.Instances||nCells>1000000)throw new InvalidDataException("实例数目不符");
        Chips=new Placement[nCells];
        var loads=new List<int>?[count];var storage=new List<int>();
        int before=0;
        for(int i=0;i<nCells;i++){
            string name=Str();int kind=r.ReadInt32(),x=r.ReadInt32(),y=r.ReadInt32(),flip=r.ReadInt32();
            Master m=Header.Library[kind];
            int[] nets=new int[m.Pins.Length];
            for(int j=0;j<nets.Length;j++){
                nets[j]=r.ReadInt32();
                if(nets[j]<-1||nets[j]>=count)throw new InvalidDataException("信号索引越界");
            }
            var c=Chips[i]=new(name,m,kind,x,y,flip,before+1,nets){Index=i};
            ByName.Add(name,i);before+=m.Mos.Length;
            foreach(int pin in m.InPins)if(nets[pin]>=0)(loads[nets[pin]]??=new(2)).Add(i);
            foreach(int pin in m.OutPins)if(nets[pin]>=0){
                if(Driver[nets[pin]]>=0)throw new InvalidDataException("多个驱动 "+Nets[nets[pin]]);
                Driver[nets[pin]]=i;
            }
            if(m.Sequential)storage.Add(i);
        }
        if(before!=Report.Transistors)throw new InvalidDataException("晶体管总数不符");
        Storage=storage.ToArray();
        Loads=loads.Select(g=>g?.ToArray()??[]).ToArray();
        int nTracks=r.ReadInt32();
        if(nTracks!=Report.RoutingRectangles||nTracks>16000000||!BitConverter.IsLittleEndian||Marshal.SizeOf<MaskBox>()!=24)
            throw new InvalidDataException("布线记录格式不符");
        Routes=new MaskBox[nTracks];r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(Routes.AsSpan()));
        if(Encoding.ASCII.GetString(r.ReadBytes(4))!="END4"||r.BaseStream.ReadByte()!=-1)throw new InvalidDataException("版图数据不完整");
        var netShapes=new List<int>?[count];
        for(int j=0;j<Routes.Length;j++){
            var q=Routes[j];
            if(q.Layer is <8 or >18||q.Net<0||q.Net>=count||q.Left>=q.Right||q.Bottom>=q.Top)
                throw new InvalidDataException($"未能绑定布线 {j}");
            (netShapes[q.Net]??=new(8)).Add(j);
        }
        NetRoutes=netShapes.Select(g=>g?.ToArray()??[]).ToArray();
        Cells=new(Width,Height,Chips.Length,j=>Chips[j].Bounds.Expand(250));
        Tracks=new(Width,Height,Routes.Length,j=>Routes[j].Rect);
        var order=new List<int>();
        byte[] visited=new byte[Chips.Length];
        void Sort(int j){
            if(j<0||visited[j]==2)return;
            var c=Chips[j];var m=c.M;
            if(m.Sequential||m.OutPins.Length==0)return;
            if(visited[j]==1)throw new InvalidDataException("组合环路 "+c.Name);
            visited[j]=1;
            foreach(int pin in m.InPins)Sort(Driver[c.Nets[pin]]);
            order.Add(j);visited[j]=2;
        }
        for(int j=0;j<nCells;j++)Sort(j);
        Order=order.ToArray();
    }
    public int LocateDevice(int id){
        if(id<=0||id>Report.Transistors)return -1;
        int lo=0,hi=Chips.Length;
        while(lo<hi){
            int m=(lo+hi)>>1;
            if(Chips[m].FirstDevice+Chips[m].M.Mos.Length<=id)lo=m+1;else hi=m;
        }
        return lo<Chips.Length?lo:-1;
    }
    public int FindCell(int x,int y){
        var hits=new List<int>();
        Cells.Query(new(x,y,x,y),hits);
        foreach(int j in hits)if(Chips[j].Bounds.Contains(x,y))return j;
        return -1;
    }
}

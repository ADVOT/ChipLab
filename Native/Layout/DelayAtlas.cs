using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace ChipLab.Silicon;

public sealed record SdfCorner(string Id,string Sha256,int Interconnects,int IoPaths,
    int Parallel,int ReportedZero,int RequiredCellArcs,int SignalPins,Dictionary<string,int[]> OutputPads){
    public string Short=>Id.Split('_')[1].ToUpperInvariant()+" / "+Id.Split('_')[0];
    public string Name=>Id.Contains("_ss_")?"慢 · 100 °C / 1.60 V":Id.Contains("_ff_")?"快 · −40 °C / 1.95 V":"典型 · 25 °C / 1.80 V";
    public string Rc=>Id.StartsWith("min")?"最小 RC":Id.StartsWith("max")?"最大 RC":"标称 RC";
}
public sealed record DelayHeader(int Schema,string Design,string Gds,string Atlas,int Rows,SdfCorner[] Corners);
[StructLayout(LayoutKind.Sequential,Pack=2)]
public readonly record struct PinDelay(ushort WireUp,ushort WireDown,ushort CellUp,ushort CellDown){
    const int Missing=65535;
    static int Known(int ps)=>ps==Missing?throw new InvalidDataException("所需的传播弧没有 SDF 注释"):ps;
    public int Wire(bool rise)=>Known(rise?WireUp:WireDown);
    public int IoPath(bool rise)=>Known(rise?CellUp:CellDown);
    public static string Format(int ps)=>ps==Missing?"—":ps.ToString();
    public string WireLabel=>Format(WireUp)+" / "+Format(WireDown);
    public string GateLabel=>Format(CellUp)+" / "+Format(CellDown);
}
public readonly record struct Sink(int Instance,int Bit,int Row);
public sealed class DelayAtlas
{
    public readonly Die Die;
    public readonly DelayHeader Header;
    public readonly int[] First;
    public readonly Sink[][] Loads;
    public readonly PinDelay[][] Arc;
    public readonly int[][] ClockAt;
    public DelayAtlas(Die die,string path){
        Die=die;
        using var raw=File.OpenRead(path);
        using var zip=new GZipStream(raw,CompressionMode.Decompress);
        using var r=new BinaryReader(new BufferedStream(zip,131072),Encoding.UTF8);
        if(Encoding.ASCII.GetString(r.ReadBytes(8))!="CLSDF001")throw new InvalidDataException("不支持的 SDF 索引");
        int len=r.ReadInt32();if(len<1||len>4_000_000)throw new InvalidDataException("SDF 表头异常");
        Header=JsonSerializer.Deserialize<DelayHeader>(r.ReadBytes(len),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        if(Header.Schema!=1||Header.Gds!=die.Report.Gds||Header.Design!=die.Report.Top||Header.Atlas!=die.Hash||
           Header.Corners.Length!=9||Header.Corners.Select(c=>c.Id).Distinct().Count()!=9)
            throw new InvalidDataException("SDF 与当前 GDS 的版本或角点不符");
        var h=Header;First=new int[die.Chips.Length];
        var loads=new List<Sink>?[die.Nets.Length];
        int n=0;
        for(int i=0;i<First.Length;i++){
            First[i]=n;
            var c=die.Chips[i];
            for(int j=0;j<c.M.InPins.Length;j++,n++){
                int net=c.Nets[c.M.InPins[j]];
                if(net>1)(loads[net]??=new(2)).Add(new(i,j,n));
            }
        }
        if(n!=h.Rows||h.Corners.Any(s=>s.SignalPins!=n))throw new InvalidDataException("SDF 端点数量不符");
        Loads=loads.Select(q=>q?.ToArray()??[]).ToArray();
        Arc=new PinDelay[9][];ClockAt=new int[9][];
        for(int k=0;k<9;k++){
            Arc[k]=new PinDelay[n];r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(Arc[k].AsSpan()));
            ClockAt[k]=Clock(k);
        }
        if(Encoding.ASCII.GetString(r.ReadBytes(4))!="END1"||r.BaseStream.ReadByte()!=-1)throw new InvalidDataException("SDF 索引不完整");
    }
    // Follow the actual clock fanout through the inserted CTS / repair buffers.
    // A launched Q uses the clock arrival at its own sink and that FF's CLK→Q.
    int[] Clock(int k){
        if(Die.Storage.Length==0)return [];
        var time=new int[Die.Nets.Length];
        Array.Fill(time,-1);
        var high=new bool[time.Length];
        int root=Die.Header.Ports["clk"];time[root]=0;high[root]=true;
        var timing=Arc[k];
        foreach(int i in Die.Order){
            var c=Die.Chips[i];var m=c.M;
            if(m.InPins.Length!=1||m.OutPins.Length!=1)continue;
            int prev=c.Nets[m.InPins[0]],target=c.Nets[m.OutPins[0]];
            if(prev<0||target<0||time[prev]<0)continue;
            var arc=timing[First[i]];
            bool positive=m.States[high[prev]?1:0][m.OutPins[0]]==1;
            if(m.States[0][m.OutPins[0]]==m.States[1][m.OutPins[0]])throw new InvalidDataException("时钟被常量截断");
            high[target]=positive;
            time[target]=time[prev]+arc.Wire(high[prev])+arc.IoPath(positive);
        }
        var at=new int[First.Length];
        foreach(int j in Die.Storage){
            var c=Die.Chips[j];int src=c.Nets[c.M.Clock];
            if(time[src]<0||!high[src])throw new InvalidDataException("时钟连接错误 "+c.Name);
            at[j]=time[src]+timing[First[j]+Array.IndexOf(c.M.InPins,c.M.Clock)].Wire(true);
        }
        return at;
    }
    public int Launch(int k,int chip,bool high){
        var m=Die.Chips[chip].M;
        return ClockAt[k][chip]+Arc[k][First[chip]+Array.IndexOf(m.InPins,m.Clock)].IoPath(high);
    }
}

using System.IO.Compression;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace ChipLab.Silicon;

public sealed record PexChip(string Master,Dictionary<string,int> Pins);
public sealed record PexCarry(int Bit,string Instance,string Node,double Time,double Delay);
public sealed record PexLaunch(string Source,bool Rise,double Time,PexCarry[] Carry);
public sealed record PexResults(Dictionary<string,int> Samples,int FloatingExcluded,int PassLimited,int PassOutsideRails,
    int PassOppositeHalf,double MaxLow,double MinHigh,int Wrong,PexLaunch[] Edges);
public sealed record PexHeader(int Schema,string Key,string Top,string Gds,string Atlas,string Measure,double StepV,
    int Nsamples,double Vdd,int Temp,string Corner,string Rc,int Load,int Ramp,Dictionary<string,PexChip> Chips,
    Dictionary<string,int> Ports,string[] Labels,JsonElement[] Source,PexResults Summary,SliceInfo? Slice=null);

public enum LinkKind { Reference, Driven, Limited, Floating }
public static class DriveStrength
{
    // A digital 1 reached only through an n-channel device need not be VDD.
    // Likewise, a p-channel-only path to 0 may not discharge fully. This
    // classification uses connectivity only. It never predicts a voltage.
    public static LinkKind[] Classify(Master m,int[] state){
        var kind=new LinkKind[m.Nodes.Length];
        for(int i=0;i<kind.Length;i++)kind[i]=state[i]<0?LinkKind.Floating:
            m.Nodes[i] is "VPWR" or "VGND" or "VPB" or "VNB"||m.InPins.Contains(i)?LinkKind.Reference:LinkKind.Limited;
        bool change;
        do{
            change=false;
            foreach(var t in m.Mos){
                if(!t.Conducts(state)||state[t.Source]!=(t.P?1:0)||state[t.Source]!=state[t.Drain])continue;
                void Reach(int a,int b){
                    if(kind[a] is not(LinkKind.Reference or LinkKind.Driven)||kind[b]!=LinkKind.Limited)return;
                    kind[b]=LinkKind.Driven;change=true;
                }
                Reach(t.Source,t.Drain);Reach(t.Drain,t.Source);
            }
        }while(change);
        return kind;
    }
}

// A voltage channel is either a local node of one physical placement, a
// primary terminal, or one specific point in a distributed SPEF network.
// A multi-sink signal has no unique instantaneous voltage.
public sealed class ExtractedTrace
{
    public readonly PexHeader Header;
    public readonly Die Die;
    public readonly string Hash;
    public readonly double[] Time;
    readonly short[][] samples;
    public readonly Dictionary<int,int[]> Channels=[];
    public int Count=>Time.Length;
    public double End=>Time[^1];
    public int Port(string name)=>Header.Ports[name];
    public int PointOf(Placement c,int node)=>Channels[c.Index][node];
    public int Pin(string name,string label)=>Header.Chips[name].Pins[label];
    public double Value(int channel,int t)=>channel switch{-1=>0,-2=>Header.Vdd,_=>samples[channel][t]*Header.StepV};
    public int At(double ps){
        int n=Array.BinarySearch(Time,ps);
        if(n>=0)return n;
        n=~n;
        return n<=0?0:n>=Count||ps-Time[n-1]<=Time[n]-ps?n-1:n;
    }
    public string Voltage(int row,int j)=>Value(row,j).ToString("0.000")+" V";
    public ExtractedTrace(Die d,string folder,string corner,string? expected=null,string? slice=null){
        Die=d;
        string ending=slice==null?".pex.gz":(slice==""?"":"."+slice)+".slice.gz";
        using var src=File.OpenRead(Path.Combine(folder,d.Key+"."+corner+ending));
        Hash=Convert.ToHexString(SHA256.HashData(src)).ToLowerInvariant();
        if(expected!=null&&Hash!=expected)throw new InvalidDataException("波形摘要不一致");
        src.Position=0;
        using var zip=new GZipStream(src,CompressionMode.Decompress);
        using var reader=new BinaryReader(new BufferedStream(zip,131072));
        if(!reader.ReadBytes(8).SequenceEqual("CLPEX001"u8.ToArray()))throw new InvalidDataException("无法识别波形");
        int bytes=reader.ReadInt32();
        if(bytes is <1 or >8_000_000||!BitConverter.IsLittleEndian)throw new InvalidDataException("波形头");
        Header=JsonSerializer.Deserialize<PexHeader>(reader.ReadBytes(bytes),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        var h=Header;
        if(h.Schema!=1||h.Key!=d.Key||h.Top!=d.Report.Top||h.Gds!=d.Report.Gds||h.Atlas!=d.Hash||
           h.Corner!=corner||h.Measure!="ps"||h.StepV!=.0001||h.Nsamples<2||h.Labels.Length<5||
           (long)h.Nsamples*h.Labels.Length>64_000_000||h.Summary.Wrong!=0||h.Summary.MaxLow>.2*h.Vdd||h.Summary.MinHigh<.8*h.Vdd||
           (h.Corner,h.Rc,h.Vdd,h.Temp) is not (("tt","nom",1.8,25) or ("ss","max",1.6,100) or ("ff","min",1.95,-40)))
            throw new InvalidDataException("提取波形和版图或工艺角不一致");
        Time=new double[h.Nsamples];
        reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(Time.AsSpan()));
        for(int i=0;i<Count;i++)if(!double.IsFinite(Time[i])||(i==0?Time[i]!=0:Time[i]<=Time[i-1]))
            throw new InvalidDataException("采样时刻");
        samples=new short[h.Labels.Length][];
        for(int k=0;k<samples.Length;k++){
            samples[k]=new short[Count];
            reader.BaseStream.ReadExactly(MemoryMarshal.AsBytes(samples[k].AsSpan()));
        }
        if(!reader.ReadBytes(4).SequenceEqual("PEND"u8.ToArray())||reader.BaseStream.ReadByte()!=-1)
            throw new InvalidDataException("波形结尾");
        if(slice==null&&(h.Ports.Count!=d.Header.Ports.Count(p=>p.Value>1)||
           !h.Ports.All(p=>d.Header.Ports.GetValueOrDefault(p.Key,-1)>1&&p.Value>=0&&p.Value<samples.Length)))
            throw new InvalidDataException("主端子波形");
        if((slice==null)!=(h.Slice==null))throw new InvalidDataException("波形范围不符");
        foreach(var c in d.Chips){
            if(c.M.Auxiliary||slice!=null&&!h.Chips.ContainsKey(c.Name))continue;
            var entry=h.Chips[c.Name];
            if(entry.Master!=c.M.Name||entry.Pins.Count!=c.M.Nodes.Length)
                throw new InvalidDataException("节点数量 "+c.Name);
            int[] nodes=c.M.Nodes.Select(n=>entry.Pins[n]).ToArray();
            for(int k=0;k<nodes.Length;k++){
                int row=nodes[k];string name=c.M.Nodes[k];
                bool valid=name switch{"VGND" or "VNB"=>row==-1,"VPWR" or "VPB"=>row==-2,_=>row>=0&&row<samples.Length};
                if(!valid)throw new InvalidDataException("节点绑定 "+c.Name+"."+name);
            }
            Channels.Add(c.Index,nodes);
        }
        if(Channels.Count!=h.Chips.Count)throw new InvalidDataException("实例数量");
        if(slice!=null)h.Slice!.Verify(this,slice);
        foreach(var launch in h.Summary.Edges){
            if(launch.Source!="b[0]"||launch.Carry.Length!=(launch.Rise?31:32))throw new InvalidDataException("进位传播");
            foreach(var (j,w) in launch.Carry.Index()){
                if(w.Bit!=j||w.Delay<=0||Math.Abs(w.Time-launch.Time-w.Delay)>.0002||
                   h.Labels[Pin(w.Instance,"X")]!=w.Node||!h.Chips[w.Instance].Master.StartsWith("or2_"))
                    throw new InvalidDataException("进位节点 "+w.Instance);
            }
        }
    }
    public IEnumerable<(double Ps,Dictionary<string,int> Inputs,Dictionary<string,int> Outputs)> Steps(){
        foreach(var a in Header.Source)
            yield return (a[0].GetDouble(),a[1].Deserialize<Dictionary<string,int>>()!,a[2].Deserialize<Dictionary<string,int>>()!);
    }
}

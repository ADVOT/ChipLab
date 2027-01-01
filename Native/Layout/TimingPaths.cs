using System.IO.Compression;
using System.Text.Json;
namespace ChipLab.Silicon;

public sealed record StaticPoint(string Node,string Master,string Net,bool Rise,double Time,double Delay,
                                 double Slew,double Cap,int Fanout,int[][]? Slots,int Chosen){
    public int Reported(bool late)=>Slots![Chosen][late?2:0];
    public int Dynamic=>Slots!.Max(t=>t[1]);
    public int Alternatives=>Slots?.Length??0;
    public string Triple=>Slots==null?"—":string.Join(" / ",Slots[Chosen]);
    public bool Port=>Master is "in" or "out";
    public string Edge=>Rise?"↑":"↓";
}
public sealed record TimingRoute(string Category,bool Late,string Start,string End,double Arrival,double Required,
    double Slack,StaticPoint[] Launch,StaticPoint[] Data,StaticPoint[] Capture,
    Dictionary<string,double> Source,Dictionary<string,double> Sink){
    public string Name=>Category switch{"ports"=>"全时钟组","storage"=>"寄存器之间","reset"=>"异步复位","carry"=>"ALU 进位 15",_=>throw new InvalidDataException()};
    public string Test=>Category=="reset"?(Late?"恢复":"移除"):(Late?"建立":"保持");
    public double Edge=>Sink["clock CLCLK (rise edge)"];
    public double Uncertainty=>Sink["clock uncertainty"];
    public double LaunchTime=>Launch.Length==0?Source["input external delay"]:Launch[^1].Time;
    public double CaptureTime=>Capture.Length==0?Edge:Capture[^1].Time;
    public double Network=>Data.Where((p,i)=>i%2==1).Sum(p=>p.Delay);
    public double Cells=>Data.Where((p,i)=>i%2==0).Sum(p=>p.Delay);
    public StaticPoint[] Arm(int n)=>n switch {0=>Launch,1=>Data,2=>Capture,_=>throw new ArgumentOutOfRangeException(nameof(n))};
    public double? AtPeriod(double current,double change){
        // set_input/output_delay -max scales with 15% of the period. Tracking
        // this ONE path with unchanged RC and constraints cannot certify fmax.
        if(current<=0||change<=0)return null;
        return Late?Slack+(change-current)*(1-(Launch.Length==0?.15:0)-(Capture.Length==0?.15:0)):Slack;
    }
}
public sealed record TimingGroup(string Corner,TimingRoute[] Paths);
public sealed record PathArchive(string Key,string Gds,string Tap,double Period,TimingGroup[] Groups);
public readonly record struct PinSite(int Cell,int Pin,int Net);
public sealed record StaticSpan(StaticPoint A,StaticPoint B,MaskWalk Walk,int? SdfCell,int SdfNet,bool Late){
    // Source-port load delay is part of SDF INTERCONNECT. OpenSTA
    // displays it on the input port, so it must be counted exactly once.
    public double NetPs=>(B.Delay+(A.Port?A.Delay:0))*1000;
    public double NetError=>Math.Abs(NetPs-B.Reported(Late));
    public double? CellError=>!A.Port?Math.Abs(A.Delay*1000-A.Reported(Late)):null;
    public double Projection=>SdfNet+(SdfCell??0)-(B.Reported(Late)+(A.Port?0:A.Reported(Late)));
}
public sealed class TimingPaths
{
    public readonly Die Die;
    public readonly DelayAtlas Timing;
    public readonly Dictionary<string,Terminal> Ports;
    public readonly PathArchive Record;
    public readonly TimingGroup[] Groups;
    readonly Dictionary<int,Conductor> wires=[];
    public TimingPaths(DelayAtlas at,PortMap ports,string file){
        Die=at.Die;Timing=at;
        if(ports.Gds!=Die.Report.Gds)throw new InvalidDataException("端子表与静态时序不匹配");
        Ports=ports.Terminals.ToDictionary(p=>p.Name);
        using var fs=File.OpenRead(file);
        using var zip=new GZipStream(fs,CompressionMode.Decompress);
        Record=JsonSerializer.Deserialize<PathArchive>(zip,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        if(Record.Gds!=Die.Report.Gds||Record.Key!=Die.Key||Record.Groups.Length!=9||Record.Period<=0)
            throw new InvalidDataException("静态路径与版图版本不一致");
        Groups=at.Header.Corners.Select(c=>Record.Groups.Single(r=>r.Corner==c.Id)).ToArray();
        foreach(var group in Groups){
            if(group.Paths.Length!=(Die.Storage.Length==0?2:Record.Tap==""?6:7)||
               group.Paths.Select(x=>(x.Category,x.Late)).Distinct().Count()!=group.Paths.Length)
                throw new InvalidDataException("静态时序检查项目缺失");
            foreach(var r in group.Paths){
                if(!double.IsFinite(r.Slack)||Math.Abs(r.Slack-(r.Late?r.Required-r.Arrival:r.Arrival-r.Required))>.0002||
                    Math.Abs(r.Arrival-r.LaunchTime-r.Network-r.Cells)>.001||
                    Math.Abs(r.Edge-(r.Late?Record.Period:0))>.0002||
                    (r.Category=="carry"&&!r.Data.Any(q=>q.Node==Record.Tap))||
                    r.Launch.Length!=0&&r.Launch[^1].Node!=r.Start+"/CLK"||
                    r.Capture.Length!=0&&r.Capture[^1].Node!=r.End+"/CLK")
                    throw new InvalidDataException("无法还原时序预算 "+group.Corner+" "+r.Name);
            }
        }
    }
    public PinSite Locate(StaticPoint pt,bool from){
        if(pt.Port){
            var item=Ports[pt.Node];
            if((pt.Master=="in")!=from||item.Direction!=(from?"INPUT":"OUTPUT"))
                throw new InvalidDataException("端口方向不匹配 "+pt.Node);
            return new(-1,-1,item.Net);
        }
        int i=pt.Node.LastIndexOf('/');
        var c=Die.Chips[Die.ByName[pt.Node[..i]]];
        int pin=Array.IndexOf(c.M.Pins,pt.Node[(i+1)..]);
        if(pin<0||pt.Master!=c.M.Name||!(from?c.M.OutPins:c.M.InPins).Contains(pin))
            throw new InvalidDataException("引脚与时序报告不一致 "+pt.Node);
        return new(c.Index,pin,c.Nets[pin]);
    }
    public StaticSpan[] Bind(int corner,TimingRoute r,int part){
        var v=r.Arm(part);
        if((v.Length&1)!=0||v.Length==0&&part==1)
            throw new InvalidDataException("缺少静态路径端点");
        var links=new StaticSpan[v.Length/2];
        var arcs=Timing.Arc[corner];
        PinSite previous=default;
        for(int i=0;i<v.Length;i+=2){
            var a=v[i];var b=v[i+1];
            var x=Locate(a,true);var y=Locate(b,false);
            int n=x.Net;
            if(n<2||n!=y.Net||a.Net!=Die.Nets[n]||x.Cell!=Die.Driver[n]||a.Rise!=b.Rise||
              b.Net.Length!=0||i>0&&x.Cell!=previous.Cell)
                throw new InvalidDataException("连线不一致 "+a.Node+" → "+b.Node+" "+a.Net+" / "+Die.Nets[n]);
            int? cell=null;
            if(x.Cell>=0){
                var m=Die.Chips[x.Cell].M;
                if((i==0)!=m.Sequential)throw new InvalidDataException("时序路径未在寄存器处截断 "+a.Node);
                int pin=i==0?m.Clock:previous.Pin;
                cell=arcs[Timing.First[x.Cell]+Array.IndexOf(m.InPins,pin)].IoPath(a.Rise);
            }
            int wire=y.Cell<0?Timing.Header.Corners[corner].OutputPads[b.Node][b.Rise?0:1]:
               arcs[Timing.First[y.Cell]+Array.IndexOf(Die.Chips[y.Cell].M.InPins,y.Pin)].Wire(b.Rise);
            if(!wires.TryGetValue(n,out var g)){
                g=new(Die,n,x.Cell<0?Ports[a.Node]:y.Cell<0?Ports[b.Node]:null);
                wires.Add(n,g);
            }
            if(g.ComponentCount!=1||g.OpenCuts!=0)throw new InvalidDataException("静态线网存在断口 "+g.Name);
            var source=x.Cell<0?g.Ends.Single(pt=>pt.IsPort):
                g.Ends.First(pt=>pt.Cell==x.Cell&&pt.Node==x.Pin&&pt.Side is 'D' or 'S' or 'I');
            var sink=y.Cell<0?g.Ends.Single(pt=>pt.IsPort):
                g.Ends.First(pt=>pt.Cell==y.Cell&&pt.Node==y.Pin&&pt.Side is 'G' or 'I');
            var path=g.Path(source,sink);
            if(path.Length==0||path[0]!=source.Tile||path[^1]!=sink.Tile)
                throw new InvalidDataException("端点之间没有导体路径 "+g.Name);
            if(wire!=b.Dynamic||cell!=null&&cell.Value!=a.Dynamic)throw new InvalidDataException("两份 SDF 索引不一致 "+a.Node);
            links[i/2]=new(a,b,new(g,source,sink,path),cell,wire,r.Late);
            previous=y;
        }
        return links;
    }
}

using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Globalization;
namespace ChipLab.Silicon;

public readonly record struct PinEvent(int Picoseconds,int Logic);
public readonly record struct RampEdge(int Pin,int Stamp,int Logic,double Width);

// A bounded transient problem. Only external inputs receive PWL sources.
// Every local node, output and point on the distributed RC tree is free.
public sealed class LocalWindow
{
    public readonly EdgeScope Scope;
    public Die Die=>Scope.Die;
    public Placement Cell=>Scope.Cell;
    public Master M=>Cell.M;
    public readonly SdfCorner Corner;
    public readonly MagicTrace Magic;
    public readonly OriginModel Extract;
    public readonly string Deck,Hash;
    public readonly double Vdd,MinRamp;
    public readonly int Temperature,First,Last,Stop,Output,Far,Pre,SampleStep,RequestedRamp;
    public readonly int Before,After;
    public readonly int[] Low,High;
    public readonly string[] Labels;
    public readonly PinEvent[] OutputEvents;
    public readonly RampEdge[] Changes;
    public readonly RcNetwork Tree;
    public readonly double PinLoad;
    public readonly int Variant,Process;
    public readonly Dictionary<int,string> Signals=[];
    public bool Sequential=>M.Sequential;
    public bool Active=>Changes.Length>0;
    public string Driver=>Cell.Name+"."+M.Nodes[Output];
    public string Sink=>Far<0?"":Tree.Label(Far);
    public string ProcessName=>Corner.Id.Split('_')[1];
    public string ProgramTag=>Scope.Die.Key+"-"+Cell.Name+"-"+Corner.Id;
    public const string Pdk="/opt/chiplab/pdk/sky130A/libs.tech/ngspice/sky130.lib.spice";
    public const string Revision="17c208a699228f5acb87bf59c09c22a4c4d3937b6766b4957737d34e8e075f64";
    static string Number(double v){
        if(!double.IsFinite(v)||v<0||v>1e9)throw new InvalidDataException("电路参数超出范围");
        return v.ToString("G13",CultureInfo.InvariantCulture);
    }
    public static bool Candidate(Placement c)=>c.M.InPins.Length>0&&c.M.OutPins.Length==1&&c.M.Mos.Length>0&&c.Nets[c.M.OutPins[0]]>1;
    public LocalWindow(EdgeScope scope,MagicTrace magic,RcAtlas rc,int ramp=120,int accuracy=5){
        Scope=scope;Magic=magic;
        if(!scope.Wave.Timed||scope.Wave.Timing==null||scope.Wave.Physical.Epoch!=scope.Wave.Epoch)
            throw new InvalidOperationException("请选择当前两次采样之间的 SDF 回放");
        if(Die!=magic.Die||Die!=rc.Die)throw new InvalidDataException("提取记录与输入激励不属于同一版图");
        if(!Candidate(Cell))throw new ArgumentException("需选择带输入和一个实际输出的逻辑单元");
        if(ramp is <10 or >1000||accuracy is <1 or >20)throw new ArgumentOutOfRangeException(nameof(ramp));
        RequestedRamp=ramp;SampleStep=accuracy;Output=M.OutPins.Single();
        Corner=scope.Wave.Timing.Header.Corners[scope.Wave.Corner];
        int sep=Corner.Id.IndexOf('_');
        Variant=Array.FindIndex(rc.Header.Variants,r=>r.Rc==Corner.Id[..sep]);
        Process=Array.FindIndex(rc.Header.Liberty,r=>r.Id==Corner.Id[(sep+1)..]);
        if(Variant<0||Process<0)throw new InvalidDataException("缺少对应 RC 或 Liberty");
        (Vdd,Temperature)=ProcessName switch{"tt"=>(1.8,25),"ff"=>(1.95,-40),"ss"=>(1.6,100),_=>throw new InvalidDataException("工艺角")};
        var samples=scope.Samples;
        Before=Cell.Vector(scope.Wave.Physical.Prior);After=Cell.Vector(scope.Wave.Physical.Signals);
        Low=M.States[Before];High=M.States[After];
        PinEvent[] Edges(int slot){
            if(slot<0)throw new InvalidDataException("缺失接收端事件");
            var list=samples.Skip(1).Where(s=>s.Changed.Contains(slot)).Select(s=>new PinEvent(s.Stamp,s.Levels[slot])).ToArray();
            if(list.Any(e=>e.Picoseconds<0||e.Logic is not (0 or 1)))throw new InvalidDataException("引脚电平不确定");
            return list;
        }
        int net=Cell.Nets[Output];
        OutputEvents=Edges(Array.FindIndex(scope.Channels,p=>p.Physical==net));
        var input=new List<RampEdge>();
        foreach(int pin in M.InPins){
            int index=Array.FindIndex(scope.Channels,c=>c.Kind=="pin"&&c.Node==pin);
            var ev=Edges(index);
            if(samples[0].Levels[index]!=Low[pin]||samples[^1].Levels[index]!=High[pin])throw new InvalidDataException("接收引脚稳态不符");
            for(int j=0;j<ev.Length;j++){
                int pos=ev[j].Picoseconds;
                int distance=Math.Min(j==0?int.MaxValue:pos-ev[j-1].Picoseconds,j==ev.Length-1?int.MaxValue:ev[j+1].Picoseconds-pos);
                if(distance==0)throw new InvalidOperationException("同一接收端在同一皮秒内有多个事件，无法确定模拟激励宽度");
                input.Add(new(pin,pos,ev[j].Logic,Math.Min(ramp,.9*distance)));
            }
        }
        Changes=input.OrderBy(e=>e.Stamp).ToArray();
        if(M.Sequential&&Low[Output]!=High[Output]&&!Changes.Any(e=>e.Pin==M.Clock&&e.Logic==1||e.Pin==M.Clear&&e.Logic==0))
            throw new InvalidOperationException("本次是整拍采样，Q 发生变化但没有单独的时钟上升沿。退回上一拍后按 F9 采集单个上升沿，再运行局部仿真。");
        MinRamp=Changes.Length==0?ramp:Changes.Min(e=>e.Width);
        int[] times=Changes.Select(e=>e.Stamp).Concat(OutputEvents.Select(e=>e.Picoseconds)).ToArray();
        First=times.DefaultIfEmpty(0).Min();Last=times.DefaultIfEmpty(0).Max();
        Stop=Last+(ProcessName=="ss"?12500:7800);
        Pre=M.Sequential?12500:5200;
        if(Stop>400000||((long)Stop+Pre)/accuracy>180000)throw new InvalidOperationException("所选时间区间过长，请降低时间分辨率");
        Tree=rc.Read(net,Variant);
        if(Tree.Nodes[0].Code!=Cell.Index*RcAtlas.Unit+Output)throw new InvalidDataException("SPEF 驱动端与选择单元不符");
        var rise=Tree.Solve(Process,true);var fall=Tree.Solve(Process,false);
        var terms=Enumerable.Range(1,Tree.Nodes.Length-1).Where(i=>Tree.Nodes[i].Code>=-1).ToArray();
        if(terms.Any(i=>Tree.Nodes[i].Cell==Cell.Index))throw new InvalidOperationException("此网反馈至自身，不能将该输入隔离为电压源");
        Far=terms.Length==0?-1:terms.MaxBy(i=>rise.MomentFs[i]+fall.MomentFs[i]);
        PinLoad=(rise.Loads+fall.Loads)*.5;
        Extract=magic.Header.Masters[M.Name];
        var lines=new List<string>{"ChipLab SKY130 local window",".lib "+Pdk+" "+ProcessName,
            ".option scale=1u method=gear reltol=1e-4",".temp "+Temperature,"VDD vdd 0 "+Number(Vdd)};
        string Node(int n)=>M.Nodes[n] switch{"VGND" or "VNB"=>"0","VPWR" or "VPB"=>"vdd",_=>"n"+n};
        string Route(int i)=>i==0?Node(Output):"n"+(M.Nodes.Length+i);
        foreach(int pin in M.InPins){
            var steps=new List<(double Ps,int Bit,double Duration)>();
            int prior=Low[pin];
            if(M.Sequential){
                // Establish Q electrically by loading Qold at D and issuing
                // a real clock. No .ic or artificial internal gate source.
                if(pin==M.Clock){
                    prior=0;steps.Add((3100,1,120));
                    if(Low[pin]==0)steps.Add((6700,0,120));
                }else if(pin==M.D){
                    prior=Low[Output];if(prior!=Low[pin])steps.Add((8500,Low[pin],120));
                }else if(pin==M.Clear){
                    prior=1;if(Low[pin]==0)steps.Add((9000,0,120));
                }
            }
            foreach(var edge in Changes.Where(e=>e.Pin==pin))steps.Add((Pre+edge.Stamp,edge.Logic,edge.Width));
            string source=Number(Vdd*prior);
            if(steps.Count>0){
                double last=0;var list=new List<string>{"0",source};
                foreach(var (ps,v,w) in steps){
                    double a=ps-w*.5,b=ps+w*.5;
                    if(a<=last||v==prior||w<=0)throw new InvalidDataException("输入斜坡重叠 "+M.Pins[pin]);
                    list.Add(Number(a)+"p");list.Add(Number(Vdd*prior));list.Add(Number(b)+"p");list.Add(Number(Vdd*v));
                    last=b;prior=v;
                }
                source="PWL("+string.Join(' ',list)+")";
            }
            if(prior!=High[pin])throw new InvalidDataException("末态引脚电平不一致");
            lines.Add($"V{pin} {Node(pin)} 0 {source}");
        }
        for(int j=0;j<Tree.Nodes.Length;j++){
            double ff=(rise.Shunt[j]+fall.Shunt[j])*.5;
            if(ff>0)lines.Add($"C{j} {Route(j)} 0 {Number(ff)}f");
        }
        foreach(var (j,r) in Tree.Edges.Index())lines.Add($"R{j} {Route(r.A)} {Route(r.B)} {Number(r.Ohms)}");
        // Parallel fingers with indistinguishable endpoints retain all
        // possible source names in the UI, but each extracted call is
        // instantiated exactly once here and keeps its Magic D/S order.
        var statements=Extract.Devices.SelectMany(t=>t.Names).DistinctBy(x=>x.Line).OrderBy(x=>x.Line).ToArray();
        if(statements.Length!=M.Mos.Length)throw new InvalidDataException("并联指合并计数不一致");
        foreach(var (j,part) in statements.Index()){
            var a=part.Text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(a.Length!=12||!Regex.IsMatch(a[5],@"^sky130_fd_pr__(?:pfet_01v8_hvt|nfet_01v8|special_nfet_01v8)$"))
                throw new InvalidDataException("不支持的 Magic 器件模型 "+a[0]);
            var devices=a[1..5].Select(n=>Node(Array.IndexOf(Extract.Nodes,n))).ToArray();
            var args=new Dictionary<string,string>();
            foreach(string z in a[6..]){
                var kv=z.Split('=');
                if(kv.Length!=2||kv[0] is not ("ad" or "as" or "pd" or "ps" or "w" or "l")||
                   !double.TryParse(kv[1],NumberStyles.Float,CultureInfo.InvariantCulture,out double value))
                    throw new InvalidDataException("无法解读提取的器件尺寸");
                args.Add(kv[0],Number(value));
            }
            string sizes=string.Join(" ",args.Select(k=>k.Key+"="+k.Value));
            lines.Add($"X{j} {string.Join(' ',devices)} {a[5]} {sizes}");
        }
        for(int j=0;j<M.Nodes.Length;j++)if(Node(j).StartsWith('n'))Signals[j]=Node(j);
        if(Far>=0)Signals[M.Nodes.Length]=Route(Far);
        Labels=[..M.Nodes,..Far>=0?new[]{Sink}:Array.Empty<string>()];
        foreach(var chunk in Signals.Values.Chunk(10))lines.Add(".save "+string.Join(" ",chunk.Select(n=>"v("+n+")")));
        lines.Add($".tran {accuracy}p {Pre+Stop}p 0 {accuracy}p");lines.Add(".end");
        Deck=string.Join('\n',lines)+"\n";
        Hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(Deck)));
    }
}

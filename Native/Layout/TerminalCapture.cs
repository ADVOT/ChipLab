using System.Security.Cryptography;
using System.IO.Compression;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ChipLab.Silicon;

public sealed record TerminalGroup(int DeviceId,int[] Lines,int[] Tags,double[][] Currents)
{
    public bool Shared=>Lines.Length!=1;
    public int Peak(int electrode)=>Enumerable.Range(0,Currents[electrode].Length).MaxBy(j=>Math.Abs(Currents[electrode][j]));
    // The displayed D/S orientation is the one on the GDS channel record.
    public double DrainAt(int sample)=>Currents[0][sample];
}
public sealed record DeviceTap(int Slot,int Line,string Name,int[] Nodes);
public sealed class TerminalCapture
{
    public const double AllowedDrop=0.0005,AllowedKcl=1e-11;
    public const string Electrodes="dgsb";
    public readonly LocalCapture Baseline;
    public readonly LocalCapture Measured;
    public LocalWindow Model=>Measured.Model;
    public double[] Time=>Measured.Time;
    public int Count=>Measured.Count;
    public readonly string Deck,Hash;
    public readonly DeviceTap[] Taps;
    public readonly TerminalGroup[] Groups;
    public readonly double[] Supply,EnergyFj;
    public readonly double MaxPerturbation,DeviceResidual,NodeResidual,PeakAmp;
    public readonly int SupplyPeak;
    public bool Stable=>MaxPerturbation<=AllowedDrop&&NodeResidual<=AllowedKcl&&DeviceResidual<=AllowedKcl;
    public static async Task<TerminalCapture> Run(LocalCapture baseline,CancellationToken ct=default){
        var model=baseline.Model;
        var statements=model.Extract.Devices.SelectMany(x=>x.Names).DistinctBy(t=>t.Line).OrderBy(t=>t.Line).ToArray();
        if(statements.Length!=model.M.Mos.Length)throw new InvalidDataException("反提取语句数量有误");
        // Insert a zero-volt source at each terminal, with its positive end
        // pointing at the original electrical net. No threshold or model
        // parameter is used to guess a current from the digital state.
        var probes=new List<string>{"i(vdd)"};
        probes.AddRange(model.M.InPins.Select(p=>$"i(v{p})"));
        var records=new List<DeviceTap>();var lines=new List<string>();
        foreach(string original in model.Deck.Split('\n')){
            if(original.StartsWith(".tran ",StringComparison.Ordinal)){
                foreach(var pack in probes.Chunk(10))lines.Add(".save "+string.Join(' ',pack));
            }
            if(!original.StartsWith('X')){lines.Add(original);continue;}
            var part=original.Split(' ');int j=records.Count;
            if(part[0]!="X"+j)throw new InvalidDataException("网表器件顺序不符");
            var stmt=statements[j];var tokens=stmt.Text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            int[] pins=tokens[1..5].Select(name=>Array.IndexOf(model.Extract.Nodes,name)).ToArray();
            if(pins.Any(v=>v<0))throw new InvalidDataException("未找到提取节点");
            records.Add(new(j,stmt.Line,stmt.Id,pins));
            for(int k=0;k<4;k++){
                string pin=Electrodes[k].ToString()+j;
                lines.Add($"V{pin} {part[k+1]} p{pin} 0");
                probes.Add($"i(v{pin})");part[k+1]="p"+pin;
            }
            lines.Add(string.Join(' ',part));
        }
        if(baseline.Count*(long)(probes.Count+model.Signals.Count+1)*8>80_000_000)
            throw new InvalidOperationException("此求解步长记录过大。请在电压视图选择较大的最大积分步长。");
        string deck=string.Join('\n',lines);
        string hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(deck)));
        var measured=await LocalCapture.Simulate(model,deck,hash,probes.ToArray(),ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return new(baseline,measured,deck,hash,records.ToArray());
    }

    // Compare both sets of native time samples. Linear interpolation is
    // confined to this cross-run error check and never becomes probe data.
    static double Compare(LocalCapture a,LocalCapture b){
        double maximum=0;
        foreach(int pin in a.Model.Signals.Keys){
            int j=0;
            for(int i=0;i<a.Count;i++){
                double t=a.Time[i];if(t<b.Time[0]||t>b.Time[^1])continue;
                while(j+1<b.Count-1&&b.Time[j+1]<t)j++;
                double f=(t-b.Time[j])/(b.Time[j+1]-b.Time[j]);
                double estimate=b.Samples[pin][j]*(1-f)+f*b.Samples[pin][j+1];
                maximum=Math.Max(maximum,Math.Abs(a.Samples[pin][i]-estimate));
            }
        }
        return maximum;
    }
    TerminalCapture(LocalCapture baseline,LocalCapture.SpiceValues result,string deck,string hash,DeviceTap[] taps){
        Baseline=baseline;Measured=new(baseline.Model,result);Hash=hash;Deck=deck;Taps=taps;
        MaxPerturbation=Math.Max(Compare(Baseline,Measured),Compare(Measured,Baseline));
        var w=Model;var cell=w.M;
        Supply=result.Data["i(vdd)"].Select(v=>-v).ToArray();
        SupplyPeak=Enumerable.Range(0,Count).MaxBy(n=>Math.Abs(Supply[n]));
        EnergyFj=new double[Count];
        for(int n=1;n<Count;n++)EnergyFj[n]=EnergyFj[n-1]+500*w.Vdd*(Supply[n]+Supply[n-1])*(Time[n]-Time[n-1]);

        // The root of the distributed output includes capacitors and
        // resistors and is deliberately not treated as an internal-only node.
        int reference=Array.IndexOf(cell.Nodes,"VPWR");
        if(reference<0)throw new InvalidDataException("缺少 VPWR");
        var residual=cell.Nodes.Select(_=>new double[Count]).ToArray();
        foreach(int pin in cell.InPins)result.Data["i(v"+pin+")"].CopyTo(residual[pin],0);
        result.Data["i(vdd)"].CopyTo(residual[reference],0);
        var perLine=new Dictionary<int,(DeviceTap Tap,double[][] Data)>();
        double component=0,net=0,peak=0;
        foreach(var tap in taps){
            var channels=Electrodes.Select(e=>result.Data[$"i(v{e}{tap.Slot})"]).ToArray();
            perLine.Add(tap.Line,(tap,channels));
            for(int j=0;j<Count;j++){
                double sum=0;
                for(int k=0;k<4;k++){
                    int pin=tap.Nodes[k];double a=channels[k][j];sum+=a;
                    peak=Math.Max(peak,Math.Abs(a));
                    if(cell.Nodes[pin] is "VGND" or "VNB"||pin==w.Output)continue;
                    if(cell.Nodes[pin]=="VPB")pin=reference;
                    residual[pin][j]+=a;
                }
                component=Math.Max(component,Math.Abs(sum));
            }
        }
        foreach(var channel in residual)foreach(double a in channel)net=Math.Max(net,Math.Abs(a));
        DeviceResidual=component;NodeResidual=net;PeakAmp=peak;
        Groups=new TerminalGroup[cell.Mos.Length];
        for(int j=0;j<Groups.Length;j++){
            var t=cell.Mos[j];var equivalents=w.Extract.Devices[j].Names.Select(x=>x.Line).Distinct().Order().ToArray();
            int[] pins=[t.Drain,t.Gate,t.Source,t.Bulk];
            var currents=Enumerable.Range(0,4).Select(_=>new double[Count]).ToArray();
            foreach(int line in equivalents){
                var (tap,data)=perLine[line];
                bool reversed=tap.Nodes[0]!=t.Drain;
                for(int k=0;k<4;k++){
                    int o=reversed&&k is 0 or 2?2-k:k;
                    if(pins[k]!=tap.Nodes[o])throw new InvalidDataException("端子和 GDS 沟道不一致");
                    for(int s=0;s<Count;s++)currents[k][s]+=data[o][s];
                }
            }
            Groups[j]=new(w.Cell.FirstDevice+j,equivalents,pins,currents);
        }
    }

    public void Export(Stream target,int offset){
        string Number(double v)=>v.ToString("R",CultureInfo.InvariantCulture);
        using var z=new ZipArchive(target,ZipArchiveMode.Create,true);
        using(var s=z.CreateEntry("baseline.zip",CompressionLevel.NoCompression).Open())Baseline.Export(s);
        void Write(string name,ReadOnlySpan<byte> b){using var s=z.CreateEntry(name,CompressionLevel.Fastest).Open();s.Write(b);}
        Write("terminals.cir",Encoding.ASCII.GetBytes(Deck));Write("terminals.raw",Measured.RawData.Span);
        Write("analysis.log",Encoding.UTF8.GetBytes(Measured.Analysis));
        var h=Groups[offset];
        Write("taps.json",JsonSerializer.SerializeToUtf8Bytes(new{
            source=Model.Hash,Hash,Model.Driver,Model.Vdd,corner=Model.Corner.Id,Model.Die.Report.Gds,
            pre=Model.Pre,MaxPerturbation,DeviceResidual,NodeResidual,AllowedKcl,AllowedDrop,PeakAmp,
            timePoints=Count,fromPs=Time[0],untilPs=Time[^1],endingFj=EnergyFj[^1],
            selected=h.DeviceId,Stable,sign="D/G/S/B positive from original node into device. Supply positive from VPWR to cell. Terminal currents include charge displacement.",
            orientation="Magic order in raw file. GDS orientation in CSV. Sum of mapped parallel aliases when lines has multiple entries.",
            probes=Taps,groups=Groups.Select(t=>new{t.DeviceId,t.Lines,t.Tags})},new JsonSerializerOptions{WriteIndented=true}));
        using var stream=new StreamWriter(z.CreateEntry("device.csv",CompressionLevel.Fastest).Open(),new UTF8Encoding(false));
        stream.WriteLine("t_ps,D_V,G_V,S_V,B_V,Id_A,Ig_A,Is_A,Ib_A,supply_A,energy_fJ");
        for(int n=0;n<Count;n++){
            stream.Write(Number(Time[n]));
            foreach(int pin in h.Tags){stream.Write(',');stream.Write(Number(Measured.Value(pin,n)));}
            foreach(var col in h.Currents){stream.Write(',');stream.Write(Number(col[n]));}
            stream.Write(',');stream.Write(Number(Supply[n]));stream.Write(',');stream.WriteLine(Number(EnergyFj[n]));
        }
    }
}

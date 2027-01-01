using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using System.IO.Compression;
using System.Globalization;

namespace ChipLab.Silicon;

public readonly record struct Crossing(double Ps,bool Rise);
public sealed class LocalCapture
{
    public readonly LocalWindow Model;
    public readonly string Analysis;
    readonly byte[] raw;
    internal ReadOnlyMemory<byte> RawData=>raw;
    public readonly double[] Time;
    public readonly double[][] Samples;
    public readonly int Initial;
    public int Count=>Time.Length;
    public double End=>Time[^1];
    public readonly List<string> Differences=[];
    public readonly int Checked,Limited,Floating;
    public readonly Crossing[] Output,Farthest;
    public readonly double WallSeconds;
    public double Value(int channel,int time)=>Samples[channel][time];
    public int At(double ps){
        int n=Array.BinarySearch(Time,ps);if(n>=0)return n;n=~n;
        return n<=0?0:n>=Count||ps-Time[n-1]<=Time[n]-ps?n-1:n;
    }
    public Crossing[] Edges(int channel){
        var signal=Samples[channel];var result=new List<Crossing>();double mid=Model.Vdd*.5;
        for(int i=1;i<Count;i++){
            double s=signal[i-1],e=signal[i];
            if((s>=mid)==(e>=mid))continue;
            double ps=Time[i-1]+(mid-s)/(e-s)*(Time[i]-Time[i-1]);
            result.Add(new(ps,e>=mid));
        }
        return result.ToArray();
    }
    static readonly SemaphoreSlim single=new(1);
    static string Bridge(){
        using var s=typeof(LocalCapture).Assembly.GetManifestResourceStream("ChipLab.Instruments.Spice")!;
        using var reader=new StreamReader(s,Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r","");
    }
    public static async Task<LocalCapture> Run(LocalWindow model,CancellationToken ct=default){
        return new LocalCapture(model,await Simulate(model,model.Deck,model.Hash,[],ct).ConfigureAwait(false));
    }
    internal static async Task<SpiceValues> Simulate(LocalWindow model,string deck,string expected,string[] currents,CancellationToken ct){
        await single.WaitAsync(ct).ConfigureAwait(false);
        try{
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(62));
            var token=timeout.Token;
            var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"wsl.exe")){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardInputEncoding=new UTF8Encoding(false),StandardErrorEncoding=Encoding.UTF8
            };
            // Fixed binary and arguments. Assembly text and names supplied by
            // the user never become a command, a script, or SPICE directives.
            foreach(string a in new[]{"--distribution","ChipLab-EDA","--user","nobody","--cd","/tmp","--exec",
                    "/usr/bin/python3","-I","-B","-c",Bridge()})info.ArgumentList.Add(a);
            var watch=Stopwatch.StartNew();
            using var p=Process.Start(info)??throw new IOException("本机未能启动 ChipLab-EDA");
            try{
                var diagnostics=p.StandardError.ReadToEndAsync(token);
                using var memory=new MemoryStream();
                var capture=p.StandardOutput.BaseStream.CopyToAsync(memory,token);
                await p.StandardInput.BaseStream.WriteAsync(Encoding.ASCII.GetBytes(deck),token).ConfigureAwait(false);
                p.StandardInput.Close();
                await Task.WhenAll(capture,p.WaitForExitAsync(token)).ConfigureAwait(false);
                string log=await diagnostics.ConfigureAwait(false);
                if(p.ExitCode!=0||memory.Length<48)
                    throw new InvalidDataException("本地 ChipLab-EDA / ngspice 未完成。"+log[^Math.Min(log.Length,1300)..]);
                return new(model,memory.ToArray(),expected,currents,watch.Elapsed.TotalSeconds);
            }catch{
                if(!p.HasExited)p.Kill(false);
                throw;
            }
        }finally{single.Release();}
    }
    internal sealed class SpiceValues
    {
        public readonly string Analysis;
        public readonly byte[] Raw;
        public readonly double[] Time;
        public readonly Dictionary<string,double[]> Data=[];
        public readonly double WallSeconds;
        public SpiceValues(LocalWindow model,byte[] package,string expected,string[] currents,double seconds){
        WallSeconds=seconds;
        using var file=new BinaryReader(new MemoryStream(package));
        if(!file.ReadBytes(8).AsSpan().SequenceEqual("CLRAW001"u8)||Convert.ToHexStringLower(file.ReadBytes(32))!=expected)
            throw new InvalidDataException("模型与模拟结果校验不符");
        int logSize=file.ReadInt32(),size=file.ReadInt32();
        if(logSize<1||size<1||48L+size+logSize!=package.Length||size>96_000_000)throw new InvalidDataException("模拟结果长度错误");
        Analysis=Encoding.UTF8.GetString(file.ReadBytes(logSize));
        if(Analysis.Contains("simulation(s) aborted",StringComparison.OrdinalIgnoreCase)||
           Analysis.Contains("timestep too small",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("ngspice 没有完成计算");
        var raw=Raw=file.ReadBytes(size);
        int split=raw.AsSpan().IndexOf("Binary:\n"u8);
        if(split<0||split>65536)throw new InvalidDataException("没有二进制瞬态记录");
        var lines=Encoding.ASCII.GetString(raw,0,split).Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(v=>v.Trim()).ToArray();
        string Field(string label)=>lines.First(x=>x.StartsWith(label+":",StringComparison.Ordinal))[(label.Length+1)..].Trim();
        int n=int.Parse(Field("No. Variables")),points=int.Parse(Field("No. Points"));
        int pos=split+8;
        if(Field("Plotname")!="Transient Analysis"||Field("Flags")!="real"||n!=model.Signals.Count+currents.Length+1||n<2||
           points<4||points>500000||8L*points*n+pos!=raw.Length)throw new InvalidDataException("ngspice 变量或采样点不符");
        int first=Array.IndexOf(lines,"Variables:")+1;
        var names=model.Signals.Values.Select(a=>"v("+a+")").Concat(currents).ToHashSet();
        var cols=new string[n];
        if(first==0||first+n>lines.Length)throw new InvalidDataException("ngspice 变量区间错误");
        for(int j=0;j<n;j++){
            var parts=lines[first+j].Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(parts.Length!=3||int.Parse(parts[0])!=j||parts[2]!=(j==0?"time":parts[1].StartsWith('i')?"current":"voltage")||
                (j!=0&&!names.Remove(parts[1])))throw new InvalidDataException("模拟节点顺序不符");
            cols[j]=parts[1];
        }
        if(names.Count>0)throw new InvalidDataException("模拟节点不全");
        int begin=0;
        double T(int j)=>BitConverter.ToDouble(raw,pos+8*n*j)*1e12-model.Pre;
        if(Math.Abs(T(0)+model.Pre)>.01||Math.Abs(T(points-1)-model.Stop)>.01)throw new InvalidDataException("时间范围不符");
        while(begin+1<points&&T(begin+1)<-870)begin++;
        Time=new double[points-begin];
        double[][] channels=new double[n][];
        for(int k=1;k<n;k++)Data.Add(cols[k],channels[k]=new double[Time.Length]);
        for(int j=begin;j<points;j++){
            int r=j-begin;double t=Time[r]=T(j);
            if(!double.IsFinite(t)||r>0&&t<=Time[r-1])throw new InvalidDataException("非单调时间");
            for(int k=1;k<n;k++){
                double v=BitConverter.ToDouble(raw,pos+8*(n*j+k));
                if(!double.IsFinite(v))throw new InvalidDataException("无效的仿真采样值");
                channels[k][r]=v;
            }
        }
        }
    }
    internal LocalCapture(LocalWindow model,SpiceValues trace){
        Model=model;WallSeconds=trace.WallSeconds;raw=trace.Raw;Analysis=trace.Analysis;Time=trace.Time;
        Samples=new double[model.Labels.Length][];
        for(int i=0;i<Samples.Length;i++){
            if(model.Signals.TryGetValue(i,out string? name)){
                Samples[i]=trace.Data["v("+name+")"];continue;
            }
            Samples[i]=new double[Count];
            if(model.M.Nodes[i] is "VPWR" or "VPB")Array.Fill(Samples[i],model.Vdd);
            else if(model.M.Nodes[i] is not ("VGND" or "VNB"))throw new InvalidDataException("缺失本地节点 "+i);
        }
        Initial=At(-705);
        int checks=0,limited=0,floating=0;
        foreach(bool end in new[]{false,true}){
            int[] expected=end?model.High:model.Low;
            var strength=DriveStrength.Classify(model.M,expected);
            for(int k=0;k<Samples.Length;k++){
                int u=k<model.M.Nodes.Length?k:model.Output;
                if(strength[u]==LinkKind.Floating){floating++;continue;}
                if(strength[u]==LinkKind.Limited){limited++;continue;}
                checks++;
                double v=Samples[k][end?Count-1:Initial];
                if(expected[u]==1?v<model.Vdd*.8:v>model.Vdd*.2)
                    Differences.Add($"{(end?"终":"初")}值 {model.Labels[k]} 预期 {expected[u]}，采样 {v:0.000} V");
            }
        }
        Checked=checks;Limited=limited;Floating=floating;
        Output=Edges(model.Output);Farthest=model.Far>=0?Edges(model.M.Nodes.Length):[];
    }
    public void Export(Stream output){
        using var archive=new ZipArchive(output,ZipArchiveMode.Create,true);
        void FileData(string name,byte[] bytes){var entry=archive.CreateEntry(name);using var s=entry.Open();s.Write(bytes);}
        var w=Model;var lib=w.Tree.Atlas.Header;
        FileData("local.cir",Encoding.ASCII.GetBytes(w.Deck));FileData("ngspice.raw",raw);
        FileData("analysis.log",Encoding.UTF8.GetBytes(Analysis));
        FileData("scope.csv",ToCsv());
        FileData("source.json",JsonSerializer.SerializeToUtf8Bytes(new{
            design=w.Die.Key,atlas=w.Die.Hash,gds=w.Die.Report.Gds,magic=w.Magic.Hash,spice=w.Magic.Header.Spice,
            pdk=LocalWindow.Revision,liberty=lib.Liberty[w.Process].Sha,spef=lib.Variants[w.Variant].Sha,
            sampledClock=w.Scope.Wave.ReadClock(w.Cell.Index),sdf=w.Corner.Sha256,externalInputPs=w.Scope.Wave.InputDelayPs,corner=w.Corner.Id,cell=w.Cell.Name,master=w.M.Name,w.Driver,w.Sink,w.Tree.Total,
            resistors=w.Tree.Edges.Length,loadFf=w.PinLoad,assumptions="external coupling quiet; mean rise/fall Liberty caps; ramp centers at SDF input arrivals; no core feedback",
            origin=w.Magic.Call(w.Cell),line=w.Magic.Uses[w.Cell.Index].Line,devices=w.Extract.Devices,
            w.Before,w.After,w.Vdd,w.Temperature,w.RequestedRamp,w.MinRamp,w.SampleStep,w.Hash,w.Changes,w.OutputEvents,
            rawZeroPs=w.Pre,ngspiceZeroPs="CSV t = raw t minus rawZeroPs",Output,Farthest,Checked,Limited,Floating,Differences
        },new JsonSerializerOptions{WriteIndented=true}));
    }
    byte[] ToCsv(){
        using var buffer=new MemoryStream();
        using(var w=new StreamWriter(buffer,new UTF8Encoding(false),65536,true)){
            w.WriteLine("t_ps,"+string.Join(",",Model.Labels.Select((label,k)=>"n"+k+"_"+label.Replace(',','_'))));
            for(int j=0;j<Time.Length;j++){
                w.Write(Time[j].ToString("R",CultureInfo.InvariantCulture));
                foreach(var y in Samples){w.Write(',');w.Write(y[j].ToString("R",CultureInfo.InvariantCulture));}
                w.WriteLine();
            }
        }
        return buffer.ToArray();
    }
}

using System.Globalization;
using System.Text;

namespace ChipLab.Silicon;

public sealed record EdgeChannel(string Name,string Label,string Kind,string Note,int Physical=-1,int Node=-1);
public sealed record EdgeSample(int Group,int Stamp,int[] Levels,int[] Changed);
public sealed partial class Propagation
{
    // Read the local history without ever calling Seek(). A user may save a trace
    // while the four microscopes are paused between drive and receive events.
    internal bool LocalCode(int group,int cell,ref int code){
        if(!Timed)throw new InvalidOperationException("SDF events required");
        foreach(var p in pinSteps[group]){
            if(p.Index!=cell)continue;
            if(p.Before!=code)throw new InvalidDataException("non-contiguous input events");
            code=p.After;return true;
        }
        return false;
    }
}

public sealed class EdgeScope
{
    public Propagation Wave{get;}
    public Placement Cell{get;}
    public Die Die=>Wave.Physical.Die;
    public int Offset{get;}
    public int DeviceId=>Offset<0?-1:Cell.FirstDevice+Offset;
    public EdgeChannel[] Channels{get;}
    public EdgeSample[] Samples{get;}
    public string Corner=>Wave.Timed?Wave.Timing!.Header.Corners[Wave.Corner].Id:"delta";
    public int Stop=>Wave.Count==0?0:Wave.TimeAt(Wave.Count-1);
    public EdgeScope(Propagation wave,int instance,int device=-1){
        if(wave.Physical.Epoch!=wave.Epoch)throw new InvalidOperationException("时钟已变更");
        Wave=wave;Cell=Die.Chips[instance];
        var m=Cell.M;
        if(device>=m.Mos.Length||device< -1)throw new ArgumentOutOfRangeException(nameof(device));
        Offset=device;
        var spec=new List<EdgeChannel>();
        var nets=new Dictionary<int,int>();
        int RegisterNet(int pin,string label,string kind){
            int n=Cell.PinNet(pin);
            if(n<0)return -1;
            if(nets.TryGetValue(n,out int at))return at;
            nets[n]=spec.Count;
            spec.Add(new($"N{n}_drive",label,kind,Die.Nets[n],n));
            return spec.Count-1;
        }
        foreach(int p in m.InPins){
            string pin=m.Pins[p];
            RegisterNet(p,pin+" · 驱动端","driver");
            spec.Add(new("pin_"+pin,pin+" · 接收端","pin",Cell.Name+"."+pin,Node:p));
        }
        foreach(int p in m.OutPins){
            if(!m.Sequential)spec.Add(new("function_"+m.Pins[p],m.Pins[p]+" · 逻辑预期","logic",m.Name,Node:p));
            RegisterNet(p,m.Pins[p]+" · 输出线","output");
        }
        if(device>=0){
            var t=m.Mos[device];
            string prefix="T"+DeviceId+"_";
            foreach(var (n,field,caption) in new[]{(t.Gate,"G","栅极"),(t.Source,"S","源极"),(t.Drain,"D","漏极"),(t.Bulk,"B","衬底")}){
                spec.Add(new(prefix+field,field+" · "+caption,"terminal",m.Nodes[n],Node:n));
            }
            spec.Add(new(prefix+"enabled",t.Type+" · 导通","switch","栅控开关"));
        }
        if(spec.Count==0)throw new ArgumentException("没有可观察的信号");
        Channels=spec.ToArray();
        var trace=new List<EdgeSample>();
        int code=Cell.Vector(wave.Physical.Prior);
        var vector=new int[spec.Count];
        foreach(var (n,j) in nets)vector[j]=wave.Physical.Prior[n];
        void Append(int group){
            var state=m.States[code];
            for(int j=0;j<vector.Length;j++){
                var item=Channels[j];
                if(item.Node>=0)vector[j]=state[item.Node];
                else if(item.Kind=="switch")vector[j]=m.Mos[device].Conducts(state)?1:0;
            }
            int[] toggled=group<0?[]:Enumerable.Range(0,vector.Length).Where(k=>trace[^1].Levels[k]!=vector[k]).ToArray();
            if(group<0||toggled.Length>0)trace.Add(new(group,wave.TimeAt(group),(int[])vector.Clone(),toggled));
        }
        Append(-1);
        for(int group=0;group<wave.Count;group++){
            bool changed=wave.Timed&&wave.LocalCode(group,instance,ref code);
            foreach(var edge in wave.Waves[group]){
                if(!nets.TryGetValue(edge.Net,out int j))continue;
                if(vector[j]!=edge.Before)throw new InvalidDataException("non-contiguous drive events");
                vector[j]=edge.After;changed=true;
            }
            if(!changed)continue;
            if(!wave.Timed){
                code=0;
                for(int b=0;b<m.InPins.Length;b++){
                    int n=Cell.PinNet(m.InPins[b]);
                    if(n>=0)code|=vector[nets[n]]<<b;
                }
                if(m.Sequential)code|=vector[nets[Cell.Nets[m.OutPins[0]]]]<<m.InPins.Length;
            }
            Append(group);
        }
        if(code!=Cell.Vector(wave.Physical.Signals)||nets.Any(e=>vector[e.Value]!=wave.Physical.Signals[e.Key]))
            throw new InvalidDataException("采样终值不等于版图稳态");
        Samples=trace.ToArray();
    }
    public int Locate(int group){
        int lo=0,hi=Samples.Length;
        while(lo+1<hi){int mid=(lo+hi)/2;if(Samples[mid].Group<=group)lo=mid;else hi=mid;}
        return lo;
    }
    static string Id(int i){
        // Printable identifiers, excluding the VCD control marker.
        Span<char> s=stackalloc char[12];int k=0;
        do{int n=i%93+33;s[k++]=(char)(n>=36?n+1:n);i/=93;}while(i>0);
        return new string(s[..k]);
    }
    static string Word(string s)=>string.Concat(s.Select(a=>char.IsAsciiLetterOrDigit(a)||a=='_'?a:'_'));
    static char Bit(int x)=>x==0?'0':x==1?'1':'z';
    public void SaveTable(Stream output){
        using var w=new StreamWriter(output,new UTF8Encoding(false),8192,true){NewLine="\n"};
        w.WriteLine("group,"+(Wave.Timed?"time_ps":"delta")+","+string.Join(',',Channels.Select(s=>Word(s.Name))));
        foreach(var q in Samples)w.WriteLine(q.Group+","+q.Stamp+","+string.Join(',',q.Levels.Select(Bit)));
    }
    public void SaveVcd(Stream output,bool entire){
        if(!Wave.Timed)throw new InvalidOperationException("δ 传播没有皮秒时间，选择 SDF 后再输出 VCD");
        if(Wave.Epoch!=Wave.Physical.Epoch)throw new InvalidOperationException("过期采样");
        using var w=new StreamWriter(output,Encoding.ASCII,131072,true){NewLine="\n"};
        w.WriteLine("$version ChipLab routed event trace $end");
        w.WriteLine("$timescale 1ps $end");
        w.WriteLine($"$comment GDS {Die.Report.Gds} SDF {Corner} {Wave.Timing!.Header.Corners[Wave.Corner].Sha256} $end");
        w.WriteLine("$comment Driver and pin timing from SDF. Internal terminals and enables are local digital switch solutions, no internal analogue delay. $end");
        w.WriteLine($"$scope module {Word(Die.Report.Top)} $end");
        w.WriteLine($"$scope module {Word(Cell.Name)}_{Word(Cell.M.Name)} $end");
        for(int j=0;j<Channels.Length;j++)w.WriteLine($"$var wire 1 {Id(j)} {Word(Channels[j].Name)} $end");
        w.WriteLine("$upscope $end");
        int offset=Channels.Length;
        if(entire){
            w.WriteLine("$scope module routed $end");
            for(int j=0;j<Die.Nets.Length;j++)w.WriteLine($"$var wire 1 {Id(offset+j)} n{j}_{Word(Die.Nets[j])} $end");
            w.WriteLine("$upscope $end");
        }
        w.WriteLine("$upscope $end\n$enddefinitions $end\n#0\n$dumpvars");
        void Value(int v,int j){w.Write(Bit(v));w.WriteLine(Id(j));}
        for(int j=0;j<Channels.Length;j++)Value(Samples[0].Levels[j],j);
        if(entire)for(int j=0;j<Die.Nets.Length;j++)Value(Wave.Physical.Prior[j],offset+j);
        w.WriteLine("$end");
        int last=0,cursor=1;
        for(int g=0;g<Wave.Count;g++){
            bool local=cursor<Samples.Length&&Samples[cursor].Group==g;
            if(!local&&(!entire||Wave.Waves[g].Length==0))continue;
            int ps=Wave.TimeAt(g);
            if(ps!=last){w.WriteLine("#"+ps.ToString(CultureInfo.InvariantCulture));last=ps;}
            // Equal ps values are allowed. Preserve the event group's order.
            w.WriteLine("$comment event_group "+g+" $end");
            if(entire)foreach(var e in Wave.Waves[g])Value(e.After,offset+e.Net);
            if(local){
                var row=Samples[cursor++];
                foreach(int j in row.Changed)Value(row.Levels[j],j);
            }
        }
        if(cursor!=Samples.Length)throw new InvalidDataException("missing local events");
        if(Stop!=last)w.WriteLine("#"+Stop.ToString(CultureInfo.InvariantCulture));
    }
}

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace ChipLab.Silicon;

public sealed record CutHeader(int Schema,string Key,string Gds,string Atlas,string Live,string Cnf,
    int Devices,int Fixed,int Possible,int Frames,int Sources,int Inputs,int State,int QUsed,
    int Cone,int Goals,int Negative,string Pysat,string First,string Second);
public readonly record struct CutCase(int Frame,int Gate){
    public bool Impossible=>Frame<0;
}

// Static, topological cut at the Q pin of each placed flip-flop. This is
// deliberately a distinct interface from the execution-ordered engine.
// A model is a packed set of pin and Q values, never a set of MOS states.
public sealed class GateCut
{
    public readonly CutHeader Info;
    public readonly Die Die;
    public readonly int[] Sources;
    public readonly HashSet<int> State=[];
    public readonly Dictionary<int,CutCase> Outcomes=[];
    public readonly string Sha;
    readonly byte[][] assignments;
    static string Hash(Stream data)=>Convert.ToHexStringLower(SHA256.HashData(data));
    public GateCut(ActivationBook book,string folder){
        Die=book.Die;string key=Die.Key;
        using var cert=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder,key+".cut.json")));
        var doc=cert.RootElement;
        using var raw=File.OpenRead(Path.Combine(folder,key+".cut.gz"));
        Sha=Hash(raw);raw.Position=0;
        if(doc.GetProperty("result").GetString()!="PASS"||Sha!=doc.GetProperty("sha").GetString())
            throw new InvalidDataException("静态约束记录校验失败");
        using var zip=new GZipStream(raw,CompressionMode.Decompress);
        using var r=new BinaryReader(zip,Encoding.UTF8);
        if(Encoding.ASCII.GetString(r.ReadBytes(8))!="CLGATE01")throw new InvalidDataException("静态约束格式错误");
        int length=r.ReadInt32();
        if(length is <1 or >50000)throw new InvalidDataException("静态约束记录长度错误");
        var h=Info=JsonSerializer.Deserialize<CutHeader>(r.ReadBytes(length),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        using var live=File.OpenRead(Path.Combine(folder,key+".live.gz"));
        if(h.Schema!=1||h.Key!=key||h.Gds!=Die.Report.Gds||h.Atlas!=Die.Hash||h.Live!=Hash(live)||
           h.State!=Die.Storage.Length||h.Devices!=book.Meta.Untested||h.Fixed+h.Possible!=h.Devices||
           h.Frames<0||h.Frames>h.Possible||h.Sources<0||h.Sources>Die.Nets.Length||
           h.Cnf!=doc.GetProperty("cnf").GetString())throw new InvalidDataException("证据与该版图不符");
        var main=new HashSet<int>(Die.Header.Ports.Values.Where(n=>n>=2&&Die.Driver[n]<0));
        if(main.Count!=h.Inputs)throw new InvalidDataException("主引脚数量");
        foreach(int i in Die.Storage){
            var c=Die.Chips[i];
            State.Add(c.Nets[c.M.OutPins.Single()]);
        }
        Sources=new int[h.Sources];
        for(int i=0;i<h.Sources;i++){
            int n=Sources[i]=r.ReadInt32();
            if(!State.Contains(n)&&!main.Contains(n)||i>0&&n<=Sources[i-1])throw new InvalidDataException("非法静态驱动源");
        }
        if(Sources.Count(State.Contains)!=h.QUsed)throw new InvalidDataException("状态切口");
        assignments=new byte[h.Frames][];
        int bytes=(Sources.Length+7)/8;
        for(int j=0;j<assignments.Length;j++){
            assignments[j]=r.ReadBytes(bytes);if(assignments[j].Length!=bytes)throw new EndOfStreamException();
        }
        for(int j=0;j<h.Devices;j++){
            int id=r.ReadInt32(),frame=r.ReadInt32(),gate=r.ReadByte();
            if(gate>1||frame< -1||frame>=assignments.Length||Die.LocateDevice(id)<0||!Outcomes.TryAdd(id,new(frame,gate)))
                throw new InvalidDataException("静态器件编号或输入编号有误");
            var row=book.Inspect(id);
            var c=Die.Chips[Die.LocateDevice(id)];var t=c.M.Mos[id-c.FirstDevice];
            if(row.Both||row.Fixed||row.Samples.Any(e=>c.M.States[e.Vector][t.Gate]==gate))
                throw new InvalidDataException("实际记录已覆盖待检查的导通状态");
        }
        if(Outcomes.Values.Count(v=>v.Impossible)!=h.Fixed||zip.ReadByte()!=-1)
            throw new InvalidDataException("静态约束统计不符");
    }
    public byte[] Evaluate(int frame){
        if((uint)frame>=assignments.Length)throw new ArgumentOutOfRangeException(nameof(frame));
        var values=new byte[Die.Nets.Length];values[1]=1;
        var input=assignments[frame];
        for(int k=0;k<Sources.Length;k++)values[Sources[k]]=(byte)((input[k/8]>>(k%8))&1);
        foreach(int i in Die.Order)PhysicalState.Apply(Die.Chips[i],values);
        foreach(int i in Die.Storage){
            var c=Die.Chips[i];var m=c.M;
            if(m.Clear>=0&&values[c.Nets[m.Clear]]==0&&values[c.Nets[m.OutPins[0]]]!=0)
                throw new InvalidDataException("异步清零端与 Q 冲突");
        }
        return values;
    }
    public int Vector(int id,byte[] levels){
        var result=Outcomes[id];
        if(result.Impossible)throw new InvalidOperationException("已排除的状态没有赋值");
        var c=Die.Chips[Die.LocateDevice(id)];var t=c.M.Mos[id-c.FirstDevice];
        int vector=c.Vector(levels);
        if(c.M.States[vector][t.Gate]!=result.Gate)
            throw new InvalidDataException($"T{id} 静态模型无法复算目标门控电平");
        return vector;
    }
    public int VerifyAll(){
        var byFrame=Outcomes.Where(p=>!p.Value.Impossible).ToLookup(p=>p.Value.Frame,p=>p.Key);
        int done=0;
        for(int f=0;f<assignments.Length;f++){
            if(!byFrame.Contains(f))throw new InvalidDataException("存在未使用的静态输入");
            var levels=Evaluate(f);
            foreach(int id in byFrame[f]){Vector(id,levels);done++;}
        }
        if(done!=Info.Possible)throw new InvalidDataException("静态模型数目不符");
        return done;
    }
}

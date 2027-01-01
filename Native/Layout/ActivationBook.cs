using ChipLab.Engine;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using System.Numerics;

namespace ChipLab.Silicon;

// A witness is a replayable sampled gate vector, not a prediction made
// from the gate's truth table. Only a stable boot or clock level is indexed.
public readonly record struct GateMoment(int Case,int Edge)
{
    public int Clocks=>(Edge+1)/2;
    public bool High=>(Edge&1)!=0;
    public string Label=>Edge==0?"装载后，首拍前":$"C{Clocks}  {(High?"上升沿后":"下降沿后")}";
    public int Encode()=>checked((Case+1)*131072+Edge);
    public static GateMoment Decode(int address)=>new((address>>17)-1,address&131071);
}
public sealed record GateTrial(string Name,string? Assembly=null,Request[]? Queue=null,int Fixture=-1,int Bench=-1,bool Original=false)
{
    public Image32 Image(bool system,ReplayFixture[] deck)=>Fixture>=0?deck[Fixture].Program():
        system?Asm.CompileSystem(Assembly!):Asm.Compile(Assembly!);
    public void Load(Computer c,ReplayFixture[] deck){
        if(Original==c.Linked)throw new InvalidOperationException("数据存储路径与记录不匹配");
        if(Bench>=0)throw new InvalidOperationException("独立测试端口不能作为指令载入");
        if(Queue!=null)c.SetRequests(Queue);
        else{
            c.Load(Image(c.Extended,deck));
            if(Fixture>=0)deck[Fixture].Supply(c);
        }
    }
}
public sealed record Exposure(string Gds,string Atlas,string Key,string Suite,Mode Mode,bool Extended,bool Board,
    GateTrial[] Programs,int[] Clocks,int Both,int Constant,int Untested,int Vectors,long StableSamples,int InProgram,int BenchVectors);
public sealed record GateExample(int Vector,GateMoment At,bool Enabled);
public sealed record GateEvidence(GateExample[] Samples,int ReachableMask,int OnRows,int OffRows){
    public bool Both=>Samples.Any(e=>e.Enabled)&&Samples.Any(e=>!e.Enabled);
    // A conservative superset of the vectors allowed by this wiring.
    // A surviving row need not be reachable from architectural reset.
    public bool Fixed=>(OnRows&ReachableMask)==0||(OffRows&ReachableMask)==0;
}

public sealed class ActivationBook
{
    public readonly Die Die;
    public readonly Exposure Meta;
    readonly int[] starts,words;
    readonly Hardwired wiring;
    public static int[] Offsets(Die die){
        var s=new int[die.Chips.Length+1];
        for(int j=0;j<die.Chips.Length;j++){
            var cell=die.Chips[j];
            int n=cell.M.Mos.Length>0?cell.M.States.Length:0;
            if(n>30)throw new InvalidDataException("见证表宽度超限");
            s[j+1]=checked(s[j]+n);
        }
        return s;
    }
    public static int[] Allowed(Placement cell,Hardwired ties){
        var master=cell.M;
        int count=master.InPins.Length+(master.Sequential?1:0);
        var allowed=new int[master.States.Length];
        int Pin(int bit)=>bit<master.InPins.Length?master.InPins[bit]:master.OutPins[0];
        for(int r=0;r<allowed.Length;r++){
            bool ok=true;
            for(int b=0;b<count&&ok;b++){
                int n=cell.PinNet(Pin(b));if(n<0)continue;
                int val=(r>>b)&1;
                if(ties.Fixed[n]>=0&&ties.Fixed[n]!=val){ok=false;break;}
                for(int k=0;k<b;k++)if(cell.PinNet(Pin(k))==n&&((r>>k)&1)!=val){ok=false;break;}
            }
            if(ok)allowed[r]=1<<r;
        }
        return allowed;
    }
    public static int AllowedMask(Placement cell,Hardwired ties)=>Allowed(cell,ties).Sum();
    public static int OnMask(Master m,Device fet){
        int answer=0;
        for(int r=0;r<m.States.Length;r++)if(fet.Conducts(m.States[r]))answer|=1<<r;
        return answer;
    }
    public static void Save(string path,Exposure data,int[] words){
        using var f=File.Create(path);using var zip=new GZipStream(f,CompressionLevel.Optimal);
        using var writer=new BinaryWriter(zip,Encoding.UTF8);
        writer.Write(Encoding.ASCII.GetBytes("CLLIVE01"));
        var header=JsonSerializer.SerializeToUtf8Bytes(data);
        writer.Write(header.Length);writer.Write(header);
        writer.Write(words.Length);
        foreach(int i in words)writer.Write(i);
    }
    public ActivationBook(Die die,string folder):this(die,folder,null){}
    public ActivationBook(Die die,string folder,string? building){
        Die=die;
        using var record=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder,die.Key+".live.json")));
        using var stream=File.OpenRead(Path.Combine(folder,die.Key+".live.gz"));
        string sha=Convert.ToHexStringLower(SHA256.HashData(stream));
        if((building==null?record.RootElement.GetProperty("result").GetString()!="PASS":building!=sha)||
           record.RootElement.GetProperty("sha").GetString()!=sha)throw new InvalidDataException("器件见证数据版本不一致");
        stream.Position=0;
        using var gz=new GZipStream(stream,CompressionMode.Decompress);
        using var reader=new BinaryReader(gz,Encoding.UTF8);
        if(Encoding.ASCII.GetString(reader.ReadBytes(8))!="CLLIVE01")throw new InvalidDataException("器件见证表格式");
        int length=reader.ReadInt32();
        if(length is <1 or >2500000)throw new InvalidDataException("器件见证表头");
        Meta=JsonSerializer.Deserialize<Exposure>(reader.ReadBytes(length))??throw new InvalidDataException("器件见证信息");
        starts=Offsets(die);
        if(Meta.Gds!=die.Report.Gds||Meta.Atlas!=die.Hash||Meta.Key!=die.Key||
            Meta.Both+Meta.Constant+Meta.Untested!=die.Report.Transistors||
            Meta.Clocks.Length!=Meta.Programs.Length||reader.ReadInt32()!=starts[^1])throw new InvalidDataException("见证数据与 GDS 不一致");
        if(Meta.Extended){
            using var replay=File.OpenRead(Path.Combine(folder,"replays.gz"));
            if(Convert.ToHexStringLower(SHA256.HashData(replay))!=Meta.Suite)throw new InvalidDataException("程序集合与器件见证不一致");
        }
        words=new int[starts[^1]];int vectors=0;
        for(int j=0;j<words.Length;j++){
            int v=words[j]=reader.ReadInt32();if(v==0)continue;
            var site=GateMoment.Decode(v);
            if((uint)site.Case>=Meta.Clocks.Length||site.Clocks>Meta.Clocks[site.Case])throw new InvalidDataException("时钟范围");
            vectors++;
        }
        if(vectors!=Meta.Vectors||Meta.InProgram<0||Meta.InProgram>Meta.Both||Meta.BenchVectors<0||
           Meta.BenchVectors>vectors||gz.ReadByte()!=-1)throw new InvalidDataException("样本数不一致");
        wiring=new Hardwired(die);
    }
    public IEnumerable<(int Stamp,int Cell,int Vector)> Addresses(){
        for(int j=0;j<Die.Chips.Length;j++)
            for(int k=starts[j];k<starts[j+1];k++)
                if(words[k]!=0)yield return(words[k],j,k-starts[j]);
    }
    public GateEvidence Inspect(int device){
        int index=Die.LocateDevice(device);
        if(index<0)throw new ArgumentOutOfRangeException(nameof(device));
        var cell=Die.Chips[index];var m=cell.M;int offset=device-cell.FirstDevice;
        int allow=AllowedMask(cell,wiring);var fet=m.Mos[offset];
        int on=OnMask(m,fet),off=((1<<m.States.Length)-1)^on;
        var examples=new List<GateExample>();
        for(int v=0;v<m.States.Length;v++){
            int packed=words[starts[index]+v];
            if(packed==0)continue;
            if((allow&(1<<v))==0)throw new InvalidDataException("结构约束不允许该见证");
            examples.Add(new(v,GateMoment.Decode(packed),(on&(1<<v))!=0));
        }
        if(examples.Count==0)throw new InvalidDataException("该单元没有可复现的样本");
        return new(examples.OrderBy(x=>x.At.Encode()).ToArray(),allow,on,off);
    }
    public static void Seek(Computer c,GateMoment at){
        c.Seek(at.Clocks);
        if(at.High)c.ReverseEdge();
        if(c.F.High!=at.High||c.History.Count!=at.Clocks)throw new InvalidDataException("见证时钟不符");
    }
    public void Verify(PhysicalState state,int device,GateExample row){
        if(Die!=state.Die||Meta.Programs[row.At.Case].Bench>=0)throw new InvalidDataException("器件与见证来源不符");
        VerifyLevels(state.Signals,device,row);
    }
    public void VerifyLevels(byte[] levels,int device,GateExample row){
        int id=Die.LocateDevice(device);var chip=Die.Chips[id];
        if(levels.Length!=Die.Nets.Length||chip.Vector(levels)!=row.Vector||
           chip.M.Mos[device-chip.FirstDevice].Conducts(chip.State(levels))!=row.Enabled)
            throw new InvalidDataException("器件的真实输入与见证向量不符");
    }
}

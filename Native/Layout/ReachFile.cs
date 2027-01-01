using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace ChipLab.Silicon;

public sealed record ReachPin(int Cycle,string Signal,uint Data);
public sealed record ReachTrial(string Name,string Note,uint[] Words,bool Ones,int Cycles,ReachPin[] Pins)
{
    public void Apply(SequentialPort port){
        foreach(var p in Pins)if(p.Cycle==port.Cycle)port.Drive(p.Signal,p.Data);
    }
}
public sealed record ReachCount(int Trial,int Hits,int Changes,int Commits,int Irqs,int Faults,int Audits,long Evaluations);
public readonly record struct Reached(int Device,int Trial,int Cycle,bool High,int Vector,uint Pc,uint Ir,bool Valid);
public sealed record ReachResult(int Schema,string Key,string Gds,string Atlas,string Cut,string Trace,int Possible,int Remaining,
    ReachTrial[] Trials,ReachCount[] Counts,Reached[] Witnesses,Dictionary<string,string> Files);
public sealed record ReachFrame(byte[] Before,byte[] Values,int PriorVector,int Vector,int Commits,int Changes,int Audits);

public sealed class ReachFile
{
    public readonly GateCut Cut;
    public readonly ReachResult Meta;
    public readonly Dictionary<int,Reached> Hits;
    public static string Hash(string path){
        using var file=File.OpenRead(path);return Convert.ToHexStringLower(SHA256.HashData(file));
    }
    public static (uint Pc,uint Ir,bool Valid) Ports(ClockDie clock)=>clock.Die.Key switch{
        "cpu"=>(clock.Read("pc"),clock.Read("ir"),true),
        _=>(clock.Read("wb_pc"),clock.Read("wb_ir"),clock.Read("wb_valid")!=0)
    };
    public ReachFile(GateCut cut,string folder){
        Cut=cut;var d=cut.Die;
        string path=Path.Combine(folder,d.Key+".reach");
        var m=Meta=JsonSerializer.Deserialize<ReachResult>(File.ReadAllBytes(path+".json"))!;
        if(m.Schema!=1||m.Key!=d.Key||m.Gds!=d.Report.Gds||m.Atlas!=d.Hash||m.Cut!=cut.Sha||
          m.Trace!=Hash(path+".gz")||m.Possible!=cut.Info.Possible||m.Trials.Length!=m.Counts.Length||
          m.Remaining+m.Witnesses.Length!=m.Possible||m.Remaining<0)
            throw new InvalidDataException("时序复演与版图不符");
        Hits=m.Witnesses.ToDictionary(r=>r.Device);
        foreach(var r in m.Witnesses){
            var c=d.Chips[d.LocateDevice(r.Device)];
            var mos=c.M.Mos[r.Device-c.FirstDevice];
            if(!cut.Outcomes.TryGetValue(r.Device,out var test)||test.Impossible||
               c.M.States[r.Vector][mos.Gate]!=test.Gate||r.Cycle<0||r.Cycle>m.Trials[r.Trial].Cycles||r.High&&r.Cycle==0)
                throw new InvalidDataException("时序证据不匹配");
        }
        if(m.Counts.Any(a=>a.Hits!=m.Witnesses.Count(w=>w.Trial==a.Trial))||m.Counts.Sum(a=>a.Hits)!=Hits.Count)
            throw new InvalidDataException("时序记录计数错误");
    }
    // Always recompute from boot. Neither the Q deltas exported for off-line
    // auditing nor the static cut assignment is used as initial machine state.
    public ReachFrame Seek(int id,CancellationToken cancel=default){
        var t=Hits[id];var program=Meta.Trials[t.Trial];
        var clock=new ClockDie(Cut.Die);var port=new SequentialPort(clock);
        port.Boot(program.Words,program.Ones);
        int commits=0,changes=0;
        byte[] previous=port.Levels.ToArray();
        program.Apply(port);
        while(port.Cycle<t.Cycle){
            if((port.Cycle&255)==0)cancel.ThrowIfCancellationRequested();
            if(Ports(clock).Valid)commits++;
            if(port.Cycle+1==t.Cycle&&t.High)port.Levels.CopyTo(previous,0);
            changes=port.Rise().Length;
            if(port.Cycle==t.Cycle&&t.High)break;
            if(port.Cycle==t.Cycle)port.Levels.CopyTo(previous,0);
            port.Fall();program.Apply(port);
        }
        port.Audit();
        if(Ports(clock)!=(t.Pc,t.Ir,t.Valid)||clock.High!=t.High||Cut.Vector(id,port.Levels)!=t.Vector)
            throw new InvalidDataException("复位后无法重建该时序证据");
        var c=Cut.Die.Chips[Cut.Die.LocateDevice(id)];
        return new(previous,port.Levels,c.Vector(previous),t.Vector,commits,changes,port.Audits);
    }
}

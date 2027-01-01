using System.Text.Json;

namespace ChipLab.Silicon;

public sealed record ReachInvariant(int Q,int D,int Clock,int ResetN,string Cell,string QName,string DName);
public sealed record ReachProof(int Schema,string Key,string Gds,string Atlas,string Cut,string Trace,string Index,
    int Programs,int Serial,int Frames,int Registers,int Rises,long Checked,long Switches,int Reached,int Both,int Fixed,
    ReachInvariant[] Invariant,int[] Excluded,int[] Unresolved);

public sealed class ReachReview
{
    public readonly ReachFile Data;
    public readonly ReachProof Proof;
    public readonly HashSet<int> Blocked;
    public readonly string PathBase;
    public ReachReview(GateCut cut,string folder){
        Data=new(cut,folder);
        var d=cut.Die;var m=Data.Meta;
        PathBase=Path.Combine(folder,d.Key+".reach");
        var p=Proof=JsonSerializer.Deserialize<ReachProof>(File.ReadAllBytes(PathBase+"-check.json"),
            new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        if(p.Schema!=1||p.Key!=d.Key||p.Gds!=m.Gds||p.Atlas!=m.Atlas||p.Cut!=m.Cut||
            p.Index!=ReachFile.Hash(PathBase+".json")||p.Trace!=m.Trace||p.Programs!=m.Trials.Length||
            p.Reached!=Data.Hits.Count||p.Frames!=2*p.Rises+p.Programs||p.Rises!=m.Trials.Sum(x=>x.Cycles)||
            p.Registers!=d.Storage.Length||p.Checked!=(long)p.Rises*p.Registers||p.Switches!=m.Counts.Sum(x=>(long)x.Changes)||
            p.Both+p.Fixed+p.Unresolved.Length!=d.Report.Transistors)
            throw new InvalidDataException("复位后可达性证书已过期");
        Blocked=p.Excluded.ToHashSet();
        if(Blocked.Count!=p.Excluded.Length||Blocked.Count+p.Unresolved.Length!=m.Remaining||
           !cut.Outcomes.Where(u=>!u.Value.Impossible).Select(u=>u.Key).ToHashSet()
             .SetEquals(Blocked.Concat(Data.Hits.Keys).Concat(p.Unresolved)))throw new InvalidDataException("可达性范围不完整");
        Recheck();
    }
    // Independent monotone set propagation over actual pin numbers. A path
    // through any FF not in the induction hypothesis is unconstrained.
    void Recheck(){
        var cut=Data.Cut;var d=cut.Die;var p=Proof;
        if(Blocked.Count==0&&p.Invariant.Length==0)return;
        var clock=new ClockDie(d);
        var masks=new byte[d.Nets.Length];masks[0]=1;masks[1]=2;
        foreach(var a in p.Invariant){
            if(!clock.Storage.Any(f=>f.Q==a.Q&&f.D==a.D&&f.Clk==a.Clock&&f.ResetN==a.ResetN&&a.ResetN>1&&
                d.Chips[f.Cell].Name==a.Cell)||d.Nets[a.Q]!=a.QName||d.Nets[a.D]!=a.DName)
                throw new InvalidDataException("触发器归纳起点不成立");
            masks[a.Q]=1;
        }
        byte Possibilities(Placement c,int pin){
            var m=c.M;int allow=0;
            for(int v=0;v<m.States.Length;v++){
                bool ok=true;
                for(int k=0;k<m.InPins.Length+(m.Sequential?1:0);k++){
                    int net=c.Nets[k==m.InPins.Length?m.OutPins[0]:m.InPins[k]];
                    if((masks[net]&(1<<(v>>k&1)))==0){ok=false;break;}
                }
                if(ok)allow|=1<<m.States[v][pin];
            }
            if(allow is <1 or >3)throw new InvalidDataException("无法推导二值状态");
            return (byte)allow;
        }
        foreach(int n in d.Header.Ports.Values)if(n>=2&&d.Driver[n]<0)masks[n]=3;
        foreach(var q in clock.Storage)if(masks[q.Q]==0)masks[q.Q]=3;
        foreach(int i in d.Order){
            var c=d.Chips[i];
            foreach(int a in c.M.OutPins)if(c.Nets[a]>=0)masks[c.Nets[a]]=Possibilities(c,a);
        }
        foreach(var a in p.Invariant)if(masks[a.D]!=1)throw new InvalidDataException("归纳假设在下一拍失效");
        foreach(int id in Blocked){
            var c=d.Chips[d.LocateDevice(id)];
            if(Possibilities(c,c.M.Mos[id-c.FirstDevice].Gate)!=1<<(1-cut.Outcomes[id].Gate))
                throw new InvalidDataException("未证明相反栅极不可达");
        }
    }
    public int Example=>Data.Meta.Witnesses.MaxBy(a=>a.Cycle).Device;
}

using ChipLab.Engine;
using ChipLab.Silicon;
using System.Text.Json;

static partial class SiliconChecks
{
    public static void Carry(string folder,string[] keys){
        foreach(string id in keys){
            var d=new Die(Path.Combine("Silicon",id+".die.gz"));
            var delays=new DelayAtlas(d,Path.Combine("Silicon",id+".delay.gz"));
            var mode=id is "pipe" or "pipex" or "mx5"?Mode.Pipeline:Mode.Single;
            bool ext=id is "mx1" or "mx5" or "corex" or "pipex";
            var demo=Asm.Demos[1];
            var c=Computer.Create(folder,mode,ext?Asm.CompileSystem(demo.Source):Asm.Compile(demo.Source),extended:ext);
            while(!c.End&&c.Cycle<=12&&c.Slots[2].Pc!=Asm.Base+12)c.Tick();
            if(!c.Slots[2].InProgram||c.Slots[2].Op!="addu")throw new InvalidDataException("did not reach addu");
            c.JumpScope(2);
            var ps=new PhysicalState(d,c.F);
            var activity=new Activity(c);activity.Refresh();
            ps.Compute();ps.Trace(activity);
            var details=new List<object>();int changes=0;
            for(int k=-1;k<9;k++){
                var w=new Propagation(ps,k<0?null:delays,Math.Max(0,k));
                var a=new CarryTrace(w);
                if(a.A!=0x7fffffffu||a.B!=1||a.Cin!=0||a.Sum!=0x80000000u)
                    throw new InvalidDataException($"wrong physical operands {id} A={a.A:X8} B={a.B:X8} c={a.Cin} sum={a.Sum:X8}");
                var rows=new List<object>();
                var checkedNodes=new Dictionary<(int N,int Group),int>();
                int Follow(int n,int g){
                    if(checkedNodes.TryGetValue((n,g),out int h))return h;
                    var item=w.Trace(n,g);
                    int depth=0;
                    foreach(var pin in item.Inputs)if(pin.Changed){
                        if(pin.SourceGroup>=g)throw new InvalidDataException("non-causal trace");
                        if(w.Timed){
                            int slot=Array.IndexOf(d.Chips[item.Cell].M.InPins,pin.Pin);
                            int row=delays.First[item.Cell]+slot;
                            int expected=delays.Arc[k][row].Wire(pin.To==1);
                            if(expected!=w.TimeAt(item.InputGroup)-w.TimeAt(pin.SourceGroup))throw new InvalidDataException("wrong input timing");
                        }
                        depth=Math.Max(depth,1+Follow(pin.Net,pin.SourceGroup));
                    }
                    if(w.Timed&&!item.Launch){
                        var ins=d.Chips[item.Cell].M.InPins;
                        int arc=item.Inputs.Where(p=>p.Changed).Max(p=>delays.Arc[k][delays.First[item.Cell]+Array.IndexOf(ins,p.Pin)].IoPath(item.Drive.After==1));
                        if(arc!=w.TimeAt(g)-w.TimeAt(item.InputGroup))throw new InvalidDataException("wrong publication latency");
                    }
                    return checkedNodes[(n,g)]=depth;
                }
                for(int i=0;i<32;i++){
                    var cOut=a.Carries[i];var sum=a.Sums[i];
                    if(sum.Final!=(i==31?1:0)||(cOut.Present&&cOut.Final!=(i==31?0:1)))throw new InvalidDataException("carry "+i);
                    foreach(var t in new[]{sum,cOut}){
                        if(!t.Present)continue;
                        foreach(var x in t.Changes){
                            w.Seek(x.Group);
                            if(w.Levels[t.Net]!=x.To||w.Before[t.Net]!=x.From||w.LastChange[t.Net]<x.Group)
                                throw new InvalidDataException("event replay "+d.Nets[t.Net]);
                            if(Follow(t.Net,x.Group)==0||w.Index!=x.Group)throw new InvalidDataException("missing gate event");
                            changes++;
                        }
                        rows.Add(new{bit=i,signal=t==sum?"sum":"carry_out",t.Used,t.Input,t.Final,instance=d.Chips[t.Instance].Name,net=d.Nets[t.Net],t.Changes});
                    }
                }
                if(a.Last==0||!a.Carries.Take(31).All(t=>t.Used))throw new InvalidDataException("no dependent carry path "+id);
                details.Add(new{corner=k==-1?"delta":delays.Header.Corners[k].Id,unit=k==-1?"stage":"ps",a.Last,causalGates=checkedNodes.Count,maxDepth=checkedNodes.Values.Max(),rows});
            }
            int clock=c.Cycle;
            while(!c.End&&c.Cycle<30)c.Tick();
            if(!c.End||c.F.Gpr(8)!=0x80000000||c.F.RamWord(0)!=0x80000000)throw new InvalidDataException("missing retirement");
            Directory.CreateDirectory("../verification/adder");
            File.WriteAllText("../verification/adder/"+id+".json",JsonSerializer.Serialize(new{result="PASS",id,clock,
                gds=d.Report.Gds,atlas=d.Hash,index=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine("Silicon",id+".delay.gz")))).ToLowerInvariant(),
                program=demo.Source,changes,details},new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"PASS {id} · EX C{clock} · {changes} events across 9 SDF corners and delta · all observable carry and sum nets, writeback and RAM checked");
        }
    }
}

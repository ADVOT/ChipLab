using ChipLab.Engine;
using ChipLab.Silicon;
using System.Text.Json;
using System.Security.Cryptography;
static partial class SiliconChecks
{
    public static void TestFaults(string folder,string[] keys){
        string Hash(string p)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p)));
        byte[] and=SwitchTable.Complete(2,j=>(byte)(j==3?1:0));
        if(and[SwitchTable.Code(2,0)]!=0||and[SwitchTable.Code(2,1)]!=2||and[4]!=1)
            throw new InvalidDataException("X 传播没有被控制值屏蔽");
        if(keys.Length==0)keys=["cpu","pipe","cache","corex","pipex","mx1","mx5","bank","adder","alu","grf"];
        foreach(var key in keys){
            var d=new Die($"Silicon/{key}.die.gz");
            bool ext=key is "corex" or "pipex" or "mx1" or "mx5";
            var mode=key switch{"cache" or "bank"=>Mode.Cache,"pipe" or "pipex" or "mx5"=>Mode.Pipeline,_=>Mode.Single};
            var demo=Asm.Demos[1];var cpu=Computer.Create(folder,mode,ext?Asm.CompileSystem(demo.Source):Asm.Compile(demo.Source),extended:ext);
            bool adder=!cpu.Isolated&&key!="grf";
            if(adder)while(!cpu.End&&cpu.Cycle<=12&&cpu.Slots[2].Pc!=Asm.Base+12)cpu.Tick();
            var state=new PhysicalState(d,cpu.F);state.Compute();
            int gate=-1,tube=-1;
            if(adder){
                var p=cpu.F.Cpu.Child("ALU").Parts.Single(p=>p.Name=="Adder");
                gate=state.PickOf(Enumerable.Range(p.First,p.Count).Single(j=>cpu.F.Units[j].Lane==15&&cpu.F.Units[j].Kind==Kind.Or));
            }
            foreach(int k in (gate>=0?new[]{gate}:d.Order)){
                var c=d.Chips[k];var m=c.M;if(m.OutPins.Length!=1||m.Mos.Length==0)continue;
                int o=m.OutPins.Single();var levels=c.State(state.Signals);
                for(int j=0;j<m.Mos.Length;j++){
                    if(!m.Mos[j].Conducts(levels))continue;
                    var solve=new SwitchSurvey(m,levels,j,ChannelTrial.Open);
                    if(solve.Equilibria.Length==0||solve.Equilibria.Any(e=>e[o]<0)){
                        tube=j;gate=k;break;
                    }
                }
                if(tube>=0)break;
            }
            if(tube<0)throw new InvalidDataException("未找到会影响输出的开路管");
            var saved=(byte[])cpu.F.Values.Clone();int history=cpu.History.Count;
            var test=new DeviceFault(gate,tube,ChannelTrial.Open);
            var result=new FaultNetwork(cpu,d,test).Run(10);
            if(!saved.SequenceEqual(cpu.F.Values)||cpu.History.Count!=history)throw new InvalidOperationException("故障实验污染主状态");
            var row=result.Cycles[0];var first=result.FirstVisible;
            Console.WriteLine($"{key} T{result.Device} {result.Master} X {row.Digital.UnresolvedNets} @C{row.Cycle}, effect C{first?.Cycle} {first?.Reference.State.Label} | {first?.Digital.State.Label} | {first?.Low.State.Label} | {first?.High.State.Label}");
            if(row.Digital.Output!=2||row.Low.Output!=0||row.High.Output!=1||row.Digital.UnresolvedNets==0)
                throw new InvalidDataException("未区分未定电平与条件推演");
            if(adder){
                if(first==null||!first.Reference.State.Valid.High||first.Reference.State.Pc.Bits!=Asm.Base+12||
                    first.Reference.State.Data.Bits!=0x80000000||first.Digital.State.Data.Unknown==0||
                    first.High.State.Data.Bits!=0x80000000||first.Low.State.Data.Bits!=0x7fff0000)
                    throw new InvalidDataException("C16 写回对照不符合独立算术推导");
            }
            var chain=Array.Empty<FaultTraceStep>();
            var bits=first?.Digital.Deltas.SingleOrDefault(q=>q.Name=="写回数据").Links;
            if(adder){
                if(bits is not {Length:16}||!bits.Select(t=>t.Bit).SequenceEqual(Enumerable.Range(16,16)))
                    throw new InvalidDataException("C16 到写回的 16 条差异位证据不全");
                foreach(var bit in bits){
                    var path=result.Follow(bit.Link);
                    if(path[0].Cell!=gate||path[0].Kind!=FaultLinkKind.Origin||path[^1].Cycle!=first!.Cycle||
                        path.Any(p=>p.Normal==p.Trial||p.Cell>=0&&d.Driver[p.Net]!=p.Cell)||
                        path.Zip(path.Skip(1)).Any(t=>t.Second.Cycle-t.First.Cycle is <0 or >1))
                        throw new InvalidDataException("差异位与实际单元驱动或周期不符");
                    if(bit.Bit==16)chain=path;
                }
                if(chain.Count(t=>t.Kind==FaultLinkKind.Sample)!=(cpu.Piped?2:0))
                    throw new InvalidDataException("跨级采样证据不符");
                Console.WriteLine($"{key} C16 → WB[16] {chain.Length} 步  {result.StateWords} 状态字  {result.VerifiedWords} 对照");
            }
            var consequence=StorageConsequences(cpu,result,adder);
            var injections=StorageTrials(cpu,state,d);
            var source=new[]{"Checks/FaultStateChecks.cs","Layout/FaultNetwork.cs","Layout/FaultReadout.cs","Layout/FaultCatalog.cs","Layout/FaultTrace.cs","Layout/DeviceFault.cs","Layout/SwitchSurvey.cs","Checks/FaultChecks.cs"}.ToDictionary(p=>p,Hash);
            File.WriteAllText($"Evidence/{key}.faults.json",JsonSerializer.Serialize(new{key,result="PASS",gds=d.Report.Gds,atlas=d.Hash,
                source,result.Device,result.Instance,result.Owner,result.VerifiedNets,result.VerifiedStates,rows=result.Cycles.Length,
                injections,consequence,result.StateWords,result.VerifiedWords,result.TraceLimited,paths=bits?.Length??0,
                carry=chain.Select(step=>new{step.Cycle,step.Cell,step.Net,kind=step.Kind.ToString(),step.Normal,step.Trial,
                    instance=step.Cell<0?"":d.Chips[step.Cell].Name,wire=step.Net<0?"N"+step.EngineWire:d.Nets[step.Net]}),
                first=first?.Cycle,report=result.Cycles.Select(x=>new{x.Cycle,x.Applies,x.Digital.Nets,x.Digital.UnresolvedNets,x.Digital.ChangedQ,
                    x.Digital.UnresolvedQ,clean=x.Reference.State.Label,x=x.Digital.State.Label,if0=x.Low.State.Label,if1=x.High.State.Label})
            },new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"PASS {key} {result.VerifiedNets} reference net comparisons, {result.VerifiedStates} reference FF comparisons, no mutation.");
        }
    }
}

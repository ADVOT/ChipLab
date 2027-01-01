using ChipLab.Engine;
using ChipLab.Silicon;

static partial class SiliconChecks
{
    // Spot checks on real D-pin drivers. Induce a one-sample unknown on the
    // actual wire that will be latched, then trace it through Q to a named bit.
    static object[] StorageTrials(Computer cpu,PhysicalState state,Die die){
        if(!state.Plan.Monolithic)return [];
        var f=cpu.F;
        var targets=new (string Label,FaultDomain Domain,int Wire,int Bit)[]{
            ("CP0 · EPC",FaultDomain.Cp0,f.SystemBus!["epc"][2],2),
            ("DTLB 0 组 0 路 · VPN | ASID",FaultDomain.Translation,f.SystemBus!["slot0"][0],0),
            ("主存 0x000 · B0 行 0",FaultDomain.Memory,f.MainRam[0].Rows[0][0],0),
            ("Cache 0 组 0 路 · 有效",FaultDomain.Cache,cpu.Groups[0].Bus("V0")[0],0),
            ("IM 字 0",FaultDomain.Program,f.Rom!.Rows[0][0],0)
        };
        List<object> rows=[];
        foreach(var (name,domain,wire,bit) in targets){
            var q=die.Chips[die.Storage.Single(i=>state.Qwire[i]==wire)];
            int net=q.Nets[q.M.D],j=die.Driver[net];
            if(j<0||die.Chips[j].M.Sequential)throw new InvalidDataException("D 输入未经过组合单元 "+name);
            var site=die.Chips[j];var m=site.M;
            int output=m.OutPins.Single(k=>site.Nets[k]==net);
            var now=site.State(state.Signals);
            var code=m.InPins.Select((pin,p)=>now[pin]*(int)Math.Pow(3,p)).Sum();
            int pick=Enumerable.Range(0,m.Mos.Length).FirstOrDefault(t=>m.Mos[t].Conducts(now)&&
                SwitchTable.Faulty(m,t,ChannelTrial.Open,output,SwitchTable.X)[code]==SwitchTable.X,-1);
            if(pick<0)throw new InvalidDataException("无法在 D 前使该位悬空 "+site.Name);
            var branch=new FaultNetwork(cpu,die,new(j,pick,ChannelTrial.Open)).Run(1);
            var after=branch.Cycles[1];
            var word=after.Digital.Interior.Single(t=>t.Domain==domain&&t.Name==name);
            var step=word.Links!.Single(x=>x.Bit==bit);
            var path=branch.Follow(step.Link);
            if((word.Trial.Unknown>>bit&1)==0||!word.Clean.Certain||path.Length!=2||path[0].Cell!=j||
                path[0].Net!=net||path[1].Cell!=q.Index||path[1].Kind!=FaultLinkKind.Sample||
                path[1].Cycle!=path[0].Cycle+1||branch.TraceLimited||branch.Cycles[0].Digital.Output!=2)
                throw new InvalidDataException("D → Q 跨拍证据缺失 "+name);
            var lo=after.Low.Interior.FirstOrDefault(t=>t.Name==name);
            var hi=after.High.Interior.FirstOrDefault(t=>t.Name==name);
            var a=lo.Name==null?word.Clean:lo.Trial;var b=hi.Name==null?word.Clean:hi.Trial;
            if(!a.Certain||!b.Certain||(a.Bits>>bit&1)!=0||(b.Bits>>bit&1)!=1)
                throw new InvalidDataException("D → Q 条件结果错误 "+name);
            rows.Add(new{domain=domain.ToString(),name,bit,branch.Device,branch.Instance,d=die.Nets[net],q=q.Name,
                before=path[0].Cycle,after=path[1].Cycle,normal=word.Clean.Hex,unknown=word.Trial.Unknown,
                if0=a.Hex,if1=b.Hex,branch.VerifiedNets,branch.VerifiedStates,branch.VerifiedWords});
            Console.WriteLine($"  T{branch.Device} {site.Name} → {q.Name} {name}[{bit}] = X  {a.Hex} / {b.Hex}");
        }
        return rows.ToArray();
    }
    static object? StorageConsequences(Computer cpu,FaultResult result,bool adder){
        if(!adder)return null;
        int commit=cpu.Piped?8:4;
        var store=result.Cycles.Single(c=>c.Reference.State.Store.High);
        var load=result.Cycles.Single(c=>c.Reference.State.Load.High);
        var wb=result.Cycles.Single(c=>c.Reference.State.Write.High&&c.Reference.State.Destination.Bits==16);
        var frozen=result.Cycles.Single(c=>c.Cycle==store.Cycle+1);
        var ram=frozen.Digital.Interior.Single(x=>x.Domain==FaultDomain.Memory);
        var cache=frozen.Digital.Interior.Single(x=>x.Domain==FaultDomain.Cache&&x.Name.EndsWith("字 0"));
        if(store.Cycle!=(cpu.Piped?8:5)||load.Cycle!=store.Cycle+1||store.Digital.State.StoreData.Unknown!=0xffff0000||
            store.Digital.State.Address.Bits!=0||!store.Digital.State.Address.Certain||ram.Name!="主存 0x000 · B0 行 0"||
            ram.Clean.Bits!=0x80000000||ram.Trial.Unknown!=0xffff0000||cache.Trial.Unknown!=ram.Trial.Unknown||
            load.Digital.State.ReadData.Unknown!=0xffff0000||wb.Cycle!=commit+2||wb.Digital.State.Data.Unknown!=0xffff0000||
            wb.High.State.Data.Bits!=0x80000000||wb.Low.State.Data.Bits!=0x7fff0000||
            result.Cycles.Any(t=>t.Digital.Buses.Any(p=>p.Name=="读数据")&&!t.Reference.State.Load.High))
            throw new InvalidDataException("进位 → 写直达 → 加载 → 回写 与算术参考不一致");
        if(result.Monolithic&&new[]{cache,ram,wb.Digital.Deltas.Single(t=>t.Name=="写回数据")}.Any(t=>t.Links?.Length!=16))
            throw new InvalidDataException("整片跨拍链路不完整");
        var last=wb.Digital.Deltas.Single(t=>t.Name=="写回数据").Links;
        var path=last!=null?result.Follow(last.First(t=>t.Bit==16).Link):[];
        Console.WriteLine($"  sw C{store.Cycle} → {cache.Name} + {ram.Name} → lw C{load.Cycle} → R16 C{wb.Cycle} ({path.Length} 步)");
        return new{store=store.Cycle,load=load.Cycle,writeback=wb.Cycle,ram=ram.Name,cache=cache.Name,mask=ram.Trial.Unknown,
            if0=wb.Low.State.Data.Hex,if1=wb.High.State.Data.Hex,chain=path.Length,stages=path.Count(t=>t.Kind==FaultLinkKind.Sample)};
    }
}

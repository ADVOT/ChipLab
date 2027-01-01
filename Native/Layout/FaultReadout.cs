using ChipLab.Engine;
namespace ChipLab.Silicon;

public sealed partial class FaultNetwork
{
    static UncertainWord Read(int[] bus,byte[] v){
        if(bus.Length>32)throw new ArgumentOutOfRangeException(nameof(bus));
        uint bits=0,unknown=0;
        for(int j=0;j<bus.Length;j++){
            byte b=v[bus[j]];
            if(b==1)bits|=1u<<j;else if(b!=0)unknown|=1u<<j;
        }
        return new(bits,unknown,bus.Length);
    }
    WriteProbe Probe(byte[] v){
        var f=machine.F;var sys=f.SystemBus;
        UncertainWord Sample(int[] wires)=>Read(wires,v);
        UncertainWord zero=new(0,0,1),one=new(1,0,1);
        bool iso=machine.Isolated,pipe=machine.Piped;
        UncertainWord System(string tag)=>sys!=null?Sample(sys[tag]):zero;
        UncertainWord Wb(string tag,string pin)=>iso?zero:sys!=null?System(tag):Sample(f.Cpu.Pin(pin));
        var pc=iso?zero:sys!=null?System("wb_pc"):pipe?Sample(f.Cpu.Pin("WBPC")):Sample(f.Cpu.Bus("PC"));
        var ir=iso?zero:sys!=null?System("wb_ir"):pipe?Sample(f.Cpu.Pin("WBInstr")):Sample(f.Cpu.Pin("Instr"));
        var valid=iso?zero:sys!=null?System("wb_valid"):pipe?Sample(f.Cpu.Pin("WValid")):one;
        if(!valid.Low){
            if(!pc.Certain)valid=new(0,1,1);
            else if(!machine.Program.Contains(pc.Bits))valid=zero;
        }
        var write=machine.Linked?Sample(f.Cache.Pin("MemWrite")):Sample(f.Cpu.Pin("MemWrite"));
        var addr=machine.Linked?Sample(f.Cache.Pin("MemAddr")):Sample(f.Cpu.Sub("DM").Port("Addr"));
        var wr=machine.Linked?Sample(f.Cache.Pin("MemData")):Sample(f.Cpu.Pin("MemData"));
        var rd=machine.Linked?Sample(f.Cache.Pin("OutData")):Sample(f.Source.Link!.PrivateRead);
        return new(pc,ir,valid,Wb("wb_we","RegWrite"),Wb("wb_rd","RegAddr"),Wb("wb_data","RegData"),
            write,addr,wr,rd,machine.Linked?Sample(f.Cache.Bus("Found")):zero,System("interrupt"),System("exception"),Sample(pins["存储读"]));
    }
    void VerifyReference(byte[] reference,WriteProbe probe){
        state.Compute();VerifyWords(reference);
        if(!reference.AsSpan(offset).SequenceEqual(state.Signals)){
            int n=Enumerable.Range(0,die.Nets.Length).First(k=>reference[offset+k]!=state.Signals[k]);
            throw new InvalidDataException($"对照组第 {machine.Cycle} 拍物理线 {die.Nets[n]} 期望 {state.Signals[n]} 实得 {reference[offset+n]}");
        }
        if(!machine.Isolated){
            for(int r=0;r<32;r++){
                var value=Read(gpr[r],reference);
                if(!value.Certain||value.Bits!=machine.F.Gpr(r))throw new InvalidDataException("基准通用寄存器失配 "+r);
            }
            if(!probe.Valid.Certain||probe.Valid.High!=machine.Committing)throw new InvalidDataException($"基准提交使能不符 C{machine.Cycle}");
            if(machine.Committing&&(probe.Pc.Bits!=machine.Slots[4].Pc||probe.Instruction.Bits!=machine.Slots[4].Ir))
                throw new InvalidDataException("基准提交指令不符");
            if(probe.Write.High!=machine.Writing||machine.Writing&&(probe.Destination.Bits!=machine.WriteReg||probe.Data.Bits!=machine.WriteData))
                throw new InvalidDataException("基准写回不符");
        }
        var req=machine.Memory;
        if(probe.Load.High!=req.Reading||probe.Store.High!=req.Writing||req.Active&&(probe.Address.Bits!=req.Address||req.Writing&&probe.StoreData.Bits!=req.Data)
           ||probe.ReadData.Bits!=machine.CurrentData){
            string Why(string pin){
                var f=machine.F;var bus=f.Cache.Pin(pin);
                return string.Join(",",bus.Where(n=>reference[n]!=f.Values[n]).Take(4).Select(w=>{
                    int i=f.Drivers[w];int j=state.PickOf(i);
                    return $"N{w} unit={i} site={j} {(i<0?"external":f.Owner(i).Path)} {(j<0?"":die.Chips[j].Name+":"+string.Join('/',die.Chips[j].Nets))}";
                }));
            }
            throw new InvalidDataException($"基准访存不符 C{machine.Cycle} WE={probe.Store}/{req.Writing} A={probe.Address}/{req.Address:X8} WR={probe.StoreData}/{req.Data:X8} RD={probe.ReadData}/{machine.CurrentData:X8} {Why("MemAddr")} {Why("MemData")} {Why("OutData")}");
        }
    }
    FaultSample Report(Lane lane,Lane clean,WriteProbe match){
        byte[] v=lane.V;var reading=Probe(v);
        int changed=0,unknown=0,qdiff=0,qunknown=0;
        List<int> witness=[];HashSet<RegionId> affected=[];
        for(int i=2;i<die.Nets.Length;i++){
            int n=offset+i;
            if(v[n]==clean.V[n])continue;
            changed++;if(v[n]==X)unknown++;
            int driver=die.Driver[i];if(driver<0)continue;
            affected.Add(atlas.ByCell[driver]);
            if(witness.Count<18&&!witness.Contains(driver))witness.Add(driver);
        }
        foreach(var q in flops)if(v[q.Out]!=clean.V[q.Out]){qdiff++;if(v[q.Out]==X)qunknown++;}
        bool explain=lane.Type==X&&lane!=clean;
        List<FaultDelta> regs=[],buses=[];
        for(int r=0;r<gpr.Length;r++){
            var was=Read(gpr[r],clean.V);var current=Read(gpr[r],v);
            if(current!=was)regs.Add(Delta("R"+r,FaultDomain.Registers,was,current,gpr[r],explain));
        }
        void Bus(string key,UncertainWord a,UncertainWord b){
            if(a!=b)buses.Add(Delta(key,FaultDomain.Access,a,b,pins[key],explain));
        }
        Bus("存储读",match.Load,reading.Load);
        if(match.Request&&reading.Request&&machine.Linked)Bus("命中",match.Hit,reading.Hit);
        if(match.Load.High&&reading.Load.High){
            Bus("读地址",match.Address,reading.Address);Bus("读数据",match.ReadData,reading.ReadData);
        }
        var changedFields=match.Compared(reading).Where(r=>r.Here!=r.There)
            .Select(r=>Delta(r.Tag,r.Tag.StartsWith("存储")||r.Tag is "写地址" or "写数据"?FaultDomain.Access:FaultDomain.Retirement,
                r.Here,r.There,pins.GetValueOrDefault(r.Tag),explain)).ToArray();
        return new(reading,changed,unknown,qdiff,qunknown,outputs.Length==0?-1:v[outputs[0]],
            changedFields,regs.ToArray(),buses.ToArray(),lane.Risk,affected.Order().Select(k=>ModuleAtlas.NameOf(k).Name).ToArray(),witness.ToArray(),Interior(clean.V,v,explain));
    }
    bool used;
    public FaultResult Run(int clocks=12,CancellationToken cancel=default){
        if(used)throw new InvalidOperationException("故障实验已结束。请新建快照。");
        if(clocks<1||clocks>512)throw new ArgumentOutOfRangeException(nameof(clocks));
        used=true;
        var clean=new Lane(seed,flops.Length+periphery.Length,X);
        var lanes=new[]{clean,new Lane(seed,clean.Next.Length,X),new Lane(seed,clean.Next.Length,0),new Lane(seed,clean.Next.Length,1)};
        var records=new List<FaultCycle>();
        int checkedNets=0,checkedStates=0;
        for(int k=0;k<=clocks;k++){
            cancel.ThrowIfCancellationRequested();
            bool last=k==clocks||machine.End;
            bool inject=fault.Channel!=ChannelTrial.Original&&(k==0||fault.Exposure==FaultExposure.Continuous);
            foreach(var path in lanes)Evaluate(path,inject&&path!=clean);
            var evidence=Probe(clean.V);
            VerifyReference(clean.V,evidence);
            checkedNets+=die.Nets.Length;checkedStates+=flops.Length;
            // A terminal row shows the state reached, not another executed edge.
            TraceDifferences(clean.V,lanes[1].V,inject);
            var data=lanes.Select(t=>Report(t,clean,evidence)).ToArray();
            records.Add(new(machine.Cycle,inject,data[0],data[1],data[2],data[3]));
            if(last)break;
            foreach(var path in lanes)Advance(path,inject&&path!=clean);
            machine.Tick();
        }
        var owner=state.UnitOf[site.Index]>=0?state.F.Owner(state.UnitOf[site.Index]).Path:
            state.ProgramIndex[site.Index]>=0?"IM / 移位链":atlas.Groups[atlas.ByCell[site.Index]].Label;
        return new(die.Key,die.Report.Gds,die.Hash,site.FirstDevice+fault.Mos,fault,site.Name,site.M.Name,owner,
            first,startedHigh,machine.Isolated,state.Plan.Monolithic,records.ToArray(),checkedNets,checkedStates,
            observed.Count,observed.Count*records.Count,trace.ToArray(),traceLimited);
    }
}

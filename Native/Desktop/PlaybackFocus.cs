using ChipLab.Silicon;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // An operation chooses a bit or an interface. Only a proven electrical
    // correspondence may promote that target to a placement or a MOS.
    enum TargetRole { Quiet, Register, Read, Store, System }
    enum InterfaceView { Data, Address, Enable }
    sealed record FollowTarget(TargetRole Role,int Cycle,Slot Slot,int Unit,string Text,
        int Reg=-1,int Lane=-1,int Wire=-1,string Port="",bool Sampled=false,bool Boundary=false)
    {
        public bool Memory=>Role is TargetRole.Read or TargetRole.Store;
    }

    FollowTarget? resolved;
    FollowTarget? AutoTarget=>following&&area==Area.Cpu&&!C.Isolated?resolved:null;
    int followLane=-1;
    InterfaceView followPort;
    string followNotice="";

    // Choose a lane only *within* the qualified destination word. A read of Q
    // marks a dependency, even when that word has no write enable.
    static int LaneFor(int requested,uint old,uint data){
        if(requested is >=0 and <32)return requested;
        uint changed=old^data;
        return changed!=0?System.Numerics.BitOperations.TrailingZeroCount(changed):
            data==0?0:System.Numerics.BitOperations.TrailingZeroCount(data);
    }
    int RegisterGate(int reg,int lane){
        if(reg is <1 or >31||lane is <0 or >31)return -1;
        int w=F.Cpu.Child("GRF-32").Bus("R"+reg.ToString("00"))[lane];
        int u=F.Drivers[w];
        return u>=0&&F.Units[u].Kind==Kind.FlipFlop&&F.Units[u].Y==w?u:-1;
    }
    FollowTarget RegisterTarget(int cycle,Slot slot,int reg,uint old,uint data,bool sampled){
        int lane=LaneFor(followLane,old,data);
        int u=RegisterGate(reg,lane);
        if(!sampled&&u>=0&&(Flow.Captures[u]&16)==0)u=-1;
        string status=sampled?"已写":"待写";
        string q=$"Q {(old>>lane)&1}→{(data>>lane)&1}";
        string label=$"{status} {Asm.R(reg)}[{lane}]    {q}"+(old==data?"    同值写入":"");
        return new(TargetRole.Register,cycle,slot,u,label,reg,lane,Sampled:sampled);
    }
    FollowTarget MemoryTarget(int cycle,Slot slot,Request request,bool hit,uint value,bool sampled){
        var dm=F.Cpu.Sub("DM");
        bool wr=request.Writing;
        bool addr=followPort==InterfaceView.Address,enable=followPort==InterfaceView.Enable;
        int[] bundle;
        string port="";
        if(C.Linked){
            bundle=F.Cache.Pin(addr?"MemAddr":enable?wr?"MemWrite":"MemRead":wr?"MemData":"OutData");
            port=addr?"mem_addr":enable?wr?"mem_write":"mem_read":wr?"wr_data":"rd_data";
        }else{
            bundle=addr?dm.Port("Addr"):enable?wr?dm.Port("WE"):F.Cpu.Signal(C.Piped?"MemRead":"MemtoReg"):
                wr?dm.Port("WD"):F.Source.Link!.PrivateRead;
        }
        int lane=enable?0:addr?Math.Clamp(followLane<0?2:followLane,0,bundle.Length-1):
            Math.Clamp(followLane,0,bundle.Length-1);
        // Original DM is local and addressed by [6:2]. In linked mode its
        // private write port is disabled; the data comes from the cache.
        int thread=bundle[lane],u=F.Drivers[thread];
        if(C.Linked&&!enable)port+="["+lane+"]";
        string side=C.Linked?"Cache "+(hit?"命中":"未命中"):"原 DM";
        string op=(sampled?"已":"待")+(wr?"写":"读");
        string label=$"{side}   {op} {Hex(request.Address,4)} {(wr?"←":"→")} {Hex(wr?request.Data:value)}";
        return new(wr?TargetRole.Store:TargetRole.Read,cycle,slot,u,label,
            Lane:lane,Wire:thread,Port:port,Sampled:sampled,Boundary:C.Linked&&!FullChip);
    }

    FollowTarget? ResolveObservation(){
        if(!HasLayers||!following||C.Isolated||area!=Area.Cpu||macro!="")return null;
        // A high clock exposes a receipt for the last rising edge. Current
        // combinational values already describe the next instruction.
        if(F.High&&C.History.LastOrDefault() is {} edge){
            if(edge.RegisterWrite&&edge.PriorRegister is uint old&&edge.SampledRegister is uint word)
                return RegisterTarget(edge.Cycle,edge.Slots[4],edge.WriteReg,old,word,true);
            if(edge.HasMemory&&edge.SystemEvent?.Accepted!=false)
                return MemoryTarget(edge.Cycle,edge.Slots[3],edge.Mem,edge.Hit,edge.Value,true);
            return new(TargetRole.Quiet,edge.Cycle,edge.Slots[4],-1,
                edge.Decision.BusHold?"请求保持 · 没有采样":edge.Decision.Exception?"异常 · 未写通用寄存器":"本沿无通用寄存器写入",Sampled:true);
        }
        if(C.End)return new(TargetRole.Quiet,C.Cycle,C.Slots[4],-1,"程序已结束");
        int stage=focusStage;
        var slot=C.Slots[stage];var x=C.Observe();
        if(stage==4&&x.RegisterWrite)return RegisterTarget(C.Cycle,x.Wb,x.Destination,F.Gpr(x.Destination),x.Data,false);
        if(stage==3&&(x.Store||x.Load))return MemoryTarget(C.Cycle,x.Issue,x.Memory,C.Hit,C.CurrentData,false);
        if(C.Extended&&(F.Sys("trap")!=0||F.Sys("priv")!=0||C.Held||stage==3&&F.Sys("tlb_lookup")!=0)
           &&(stage==3||!C.Piped||stage==4&&C.Held)){
            var sys=SystemFocus();
            int gate=Flow.FindCell(sys);
            string notice=stage==3?MemoryReason(x):stage==4?WbReason(x):sys.Name;
            return new(TargetRole.System,C.Cycle,slot,gate,notice);
        }
        if(!slot.Valid||!slot.InProgram)return new(TargetRole.Quiet,C.Cycle,slot,-1,slot.Valid?"程序外":"气泡 · 无有效指令");
        if(stage==3)return new(TargetRole.Quiet,C.Cycle,slot,-1,x.RequestValid||x.RawStore||x.Flow.BusHold||x.Flow.Exception?MemoryReason(x):"本指令不访存");
        if(stage==4)return new(TargetRole.Quiet,C.Cycle,slot,-1,WbReason(x));
        return null;
    }

    // Return true for a handled semantic endpoint, including a confirmed
    // absence. Never fall through to an arbitrary first live cell.
    bool PlaceObservation(Micro m){
        followNotice="";
        if(AutoTarget is not {} a)return false;
        if(!m.AutoPick)return true;
        int j=-1,n=-1;
        if(a.Role==TargetRole.Register){
            j=m.S.PickOf(a.Unit);
            if(j>=0&&(!m.D.Chips[j].M.Sequential||m.S.UnitOf[j]!=a.Unit))j=-1;
            if(j>=0)n=FirstOutput(m.D.Chips[j]);
        }else if(a.Memory){
            if(a.Boundary){
                if(m.D.Header.Ports.TryGetValue(a.Port,out var port)&&port>=2)n=port;
            }else if(a.Wire>=0){
                n=Array.IndexOf(m.S.WireOf,a.Wire);
                if(n<2&&a.Unit>=0&&m.S.PickOf(a.Unit) is var driver&&driver>=0)
                    n=FirstOutput(m.D.Chips[driver]);
            }
            if(n>=2)j=ActiveTerminal(m,n);
            if(n<2)n=-1;
        }else if(a.Role==TargetRole.System&&a.Unit>=0){
            j=m.S.PickOf(a.Unit);
        }
        if(j<0&&a.Role!=TargetRole.Quiet)followNotice=n>=2?"已确认接口 · 未找到接收单元":"无已确认的物理端点";
        int device=-1;
        if(j>=0){
            var cell=m.D.Chips[j];
            bool OnTerminal(Device t)=>cell.PinNet(t.Drain)==n||cell.PinNet(t.Source)==n||cell.PinNet(t.Gate)==n;
            if(n<2)device=DemoMos(m,j);
            else if(a.Sampled&&m.Cell==j&&m.Mos>=0&&OnTerminal(cell.M.Mos[m.Mos]))device=m.Mos;
            else{
                device=ReceiverMos(m,j,n);
                if(device<0){
                    var state=m.Local(cell);
                    device=Array.FindIndex(cell.M.Mos,t=>OnTerminal(t)&&t.Conducts(state));
                    if(device<0)device=Array.FindIndex(cell.M.Mos,OnTerminal);
                }
                if(device<0)followNotice="已确认接口 · 无可核实的单管落点";
            }
        }
        m.Select(j,device,n);
        return true;
    }
}

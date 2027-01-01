namespace ChipLab.Engine;

public sealed partial class Synthesis
{
    // One structural graph drives both desktop simulation and synthesizable
    // Verilog. Older WB takes priority over a younger exception at MEM.
    void CompileSystem(){
        var s=SystemBus=new();
        var cpu=Source.Cpu!;var cache=Source.Cache!;
        bool pipe=Source.Mode==Mode.Pipeline;
        int[] B(string label)=>cpu.Bus(label);
        int Bit(string label)=>B(label)[0];
        var pc=B("PC");var ir=cpu.Pin("Instr");var npc=cpu.Sub("PC").Port(0);
        var grf=cpu.Sub("GRF-32");var alu=cpu.Sub("ALU");var ctrl=cpu.Sub("Controller");
        var va=cpu.Sub("DM").Port("Addr");var pa=cache.Pin("MemAddr");
        var opPc=pipe?B("M_PC"):pc;var ins=pipe?B("M_IR"):ir;
        var wbPc=pipe?B("W_PC"):pc;var wbIr=pipe?B("W_IR"):ir;
        s.Bind("issue_pc",opPc);s.Bind("issue_ir",ins);
        // Preallocate state and cross-block feedback without imposing any
        // artificial evaluation order. Fabric independently rejects cycles.
        int hold=Next(),accepted=Next(),good=Next(),irq=Next(),trap=Next(),commit=Next();
        int exl=Next(),ie=Next(),vm=Next(),inService=Next();
        int[] im=Allocate(6),pending=Allocate(6),active=Allocate(6),exc=Allocate(5);
        int[] epc=Allocate(32),bad=Allocate(32),hi=Allocate(32),loBits=Allocate(7),idx=Allocate(4);
        int[] lo=Expand([..loBits[..3],0,0,0,0,0,..loBits[3..]]);
        int[] index=Expand(idx[..3]);index[31]=idx[3];
        int[] status=Expand(im,10);status[0]=ie;status[1]=exl;status[16]=vm;
        int[] cause=Expand(pending,10);exc.CopyTo(cause,2);
        s.Bind("ip",pending);s.Bind("im",im);s.Bind("exl",[exl]);s.Bind("ie",[ie]);s.Bind("vm",[vm]);
        s.Bind("exc_code",exc);s.Bind("active_irq",active);
        s.Bind("entry_hi",hi);s.Bind("entry_lo",lo);s.Bind("index",index);
        s.Out("status",status);s.Out("cause",cause);s.Out("epc",epc);s.Out("badvaddr",bad);
        s.Out("vaddr",va);
        var wait=s.In("bus_wait",Allocate(2));int busy=s.In("bus_busy",Allocate(1))[0];
        var hw=s.In("hw_irq",Allocate(6));var timer=s.In("timer_irq",Allocate(6));
        var when=s.In("irq_after",Allocate(16));
        StartModule("PrivDecode");
        int IsWindow(uint basePc)=>Eq(pc[7..],basePc>>7);
        int misfetch=Any(pc[..2]);
        int handler=Any(IsWindow(Asm.Kernel),IsWindow(Asm.Interrupt),IsWindow(Asm.Refill));
        if(pipe)AddToDriver(Bit("F_Bounds"),Or(handler,misfetch));
        int valid=pipe?Bit("M_V"):Any(IsWindow(Asm.Base),handler,misfetch);
        // Signed arithmetic uses the original ADDU/SUBU/ADDIU control paths.
        // The overflow path uses the ALU's *forwarded* EX operands.
        var fun=ctrl.Port("Funct");var op=ctrl.Port("OpCode");
        int forceFn=And(Eq(op,0),Or(Eq(fun,32),Eq(fun,34)));
        ReplaceLoads(ctrl.Child!,([fun[0]],[Or(fun[0],forceFn)]),([op[0]],[Or(op[0],Eq(op,8))]));
        var exir=pipe?B("E_IR"):ir;
        int r=Eq(exir[26..],0);
        int sub=And(r,Eq(exir[..6],34));
        int signed=Any(sub,And(r,Eq(exir[..6],32)),Eq(exir[26..],8));
        int a=alu.Port(1)[31],b=alu.Port(2)[31],y=alu.Port(3)[31];
        int ov=All(signed,Xor(a,y),Inv(Xor(Xor(a,b),sub)));
        if(pipe){int flag=Next();Dff(flag,ov,Inv(hold));ov=flag;}
        s.Bind("overflow",[ov]);
        var opc=ins[26..];var fn=ins[..6];var rd=ins[11..16];var rt=ins[16..21];
        int Op(uint code)=>Eq(opc,code);
        int Fn(uint code)=>Eq(fn,code);
        int rspec=Op(0),syscall=And(rspec,Fn(12)),brk=And(rspec,Fn(13));
        int load=And(valid,Op(35)),store=And(valid,Op(43));
        int ordinary=Any(Eq(ins,0),And(rspec,Any(Fn(33),Fn(35),Fn(32),Fn(34),Fn(8),Fn(9))),
            Op(8),Op(9),Op(13),Op(15),Op(35),Op(43),Op(4),Op(5),Op(2),Op(3));
        int Rd(uint code)=>Eq(rd,code);
        int[] regs=[0,2,8,10,12,13,14,15];
        var regSel=regs.ToDictionary(k=>k,k=>Rd((uint)k));
        int cop=All(Op(16),Eq(ins[..11],0),Any(regSel.Values.ToArray()));
        int mfc=And(cop,Eq(ins[21..26],0)),mtc=And(cop,Eq(ins[21..26],4));
        int eret=Eq(ins,0x42000018),probe=Eq(ins,0x42000008),read=Eq(ins,0x42000001);
        int write=Eq(ins,0x42000002),replace=Eq(ins,0x42000006);
        int priv=Any(eret,probe,read,write,replace,mfc,mtc);
        int illegal=Inv(Any(priv,ordinary,syscall,brk));
        s.Bind("mfc0",[mfc]);s.Bind("mtc0",[mtc]);s.Bind("eret",[eret]);s.Bind("priv",[priv]);
        int enter=And(good,priv),wi=And(good,write),wr=And(good,replace);
        int[] operand=pipe?Pick(B("M_FB"),B("RegData"),Bit("WM_Rt")):grf.Port("RD2");
        int[] value=new int[32];
        foreach(var (n,v) in new (int,int[])[]{(0,index),(2,lo),(8,bad),(10,hi),(12,status),(13,cause),(14,epc),(15,Lit(0x101))})
            value=Pick(value,v,regSel[n]);
        s.Bind("cp_read",value);s.Bind("cp_write",operand);
        EndModule(opPc,ins,rd,rt,[load,store,valid,mfc,mtc,eret,syscall,brk,illegal,ov],operand,value);
        // opcode[4] is one on COP0 (010000), zero on both LW (100011)
        // and SW (101011). Only TLBP/TLBWR and LW/SW consume this selector.
        var tlb=DataTranslation(va,vm,load,store,idx,hi,lo,opc[4],wi,wr,accepted);

        StartModule("Exceptions");
        int fetchBad=Any(opPc[..2]);
        int dataBad=And(Or(load,store),Any(va[..2]));
        int tlbFault=Any(tlb.Miss,tlb.Invalid,tlb.Modified);
        int fault=All(valid,Any(fetchBad,dataBad,tlbFault,syscall,brk,illegal,ov));
        int[] code=Lit(12,5);
        void Code(int test,uint number)=>code=Pick(code,Lit(number,5),test);
        Code(illegal,10);Code(brk,9);Code(syscall,8);
        Code(tlb.Modified,1);Code(Or(tlb.Miss,tlb.Invalid),2);code[0]=Or(code[0],And(Or(tlb.Miss,tlb.Invalid),store));
        Code(dataBad,4);code[0]=Or(code[0],And(dataBad,store));Code(fetchBad,4);
        int sync=pipe?And(fault,Inv(irq)):fault;
        Drive(trap,Or(sync,irq));
        s.Out("exception",sync);s.Out("interrupt",irq);s.Bind("fault_code",code);s.Bind("trap",[trap]);
        s.Bind("bad_fetch",[fetchBad]);s.Bind("bad_data",[dataBad]);
        int normal=All(valid,Inv(fault),pipe?Inv(irq):1);
        EndModule(ins,opPc,va,[fetchBad,dataBad,tlbFault,syscall,brk,illegal,ov,valid],code,[normal,sync,trap]);

        StartModule("DataBus");
        // A non-pipelined ready/valid transaction. Requests issue once, stay
        // stable through waits, and reach the LRU only on acceptance. Interrupts
        // cannot revoke a request held over from an earlier edge.
        int[] timerQ=s.Bind("bus_count",Allocate(2));int outstanding=s.Bind("outstanding",[Next()])[0];
        int request=And(normal,Or(load,store));
        int ready=And(Inv(busy),Same(timerQ,wait));
        Drive(accepted,And(request,ready));Drive(hold,And(request,Inv(ready)));
        int run=Inv(hold);
        Dff(timerQ,Mask(Pick(Increment(timerQ),timerQ,Same(timerQ,wait)),hold));
        Dff(outstanding,hold);
        Drive(good,And(normal,run));
        Drive(commit,pipe?And(Bit("W_V"),run):good);
        for(int j=0;j<32;j++)Drive(pa[j],tlb.Physical[j]);
        Drive(cache.Pin("MemRead")[0],All(Source.Linked,accepted,load));
        Drive(cache.Pin("MemWrite")[0],All(Source.Linked,accepted,store));
        s.Out("bus_valid",request);s.Out("bus_ready",ready);s.Out("bus_accept",accepted);
        s.Out("bus_hold",hold);s.Out("bus_store",store);
        s.Bind("issue_ok",[good]);s.Out("wb_valid",commit);
        s.Out("stall",pipe?Or(Bit("Stall"),hold):hold);
        EndModule(va,pa,[load,store],wait,[busy],timerQ,[request,ready,accepted,hold],cache.Pin("MemData"),cache.Pin("OutData"));

        StartModule("Interrupts");
        int WriteCp(int reg)=>All(good,mtc,regSel[reg]);
        int statusWe=WriteCp(12);int returning=And(good,eret);
        int[] retired=s.Bind("commit_count",Allocate(16)),nextCount=Increment(retired);
        Dff(retired,nextCount,commit);
        int fired=Next();
        int wbEligible=pipe?Bit("W_V"):good;
        int pulse=All(wbEligible,Inv(fired),Any(when),Same(when,nextCount));
        Dff(fired,Or(fired,pulse));
        s.Bind("irq_pulse",[pulse]);
        // The six physical inputs may be pulsed. The exercise timer is also
        // real logic, programmed by irq_after and timer_irq (zero disables it).
        var eventBits=hw.Zip(Mask(timer,pulse),Or).ToArray();
        var certain=pending.Zip(eventBits,Or).ToArray();
        int[] imNow=pipe?im:Pick(im,operand[10..16],statusWe);
        int ieNow=pipe?ie:Mux(ie,operand[0],statusWe);
        int exlNow=pipe?exl:Mux(exl,operand[1],statusWe);
        int[] eligible=certain.Zip(imNow,And).ToArray();
        int highest=0;int[] winner=new int[6];
        for(int j=5;j>=0;j--){winner[j]=And(eligible[j],Inv(highest));highest=Or(highest,eligible[j]);}
        // An explicit eret first returns to its saved PC. A pending second line
        // is sampled after the next normal instruction on both machines.
        int wbEret=pipe?Eq(wbIr,0x42000018):eret;
        Drive(irq,All(wbEligible,Inv(wbEret),highest,ieNow,Inv(exlNow),pipe?Inv(outstanding):1));
        int ack=And(returning,inService);
        for(int j=0;j<6;j++){
            int clear=And(ack,active[j]);
            Dff(pending[j],Or(eventBits[j],And(pending[j],Inv(clear))));
            Dff(active[j],Mux(winner[j],0,returning),Or(irq,returning));
        }
        Dff(inService,irq,Or(irq,returning));s.Bind("ack",[ack]);s.Bind("winner",winner);
        EndModule(hw,when,timer,retired,im,pending,eligible,winner,active,[pulse,irq,ack]);
        StartModule("CP0");
        int[] resume=npc;
        if(pipe){
            resume=pc;
            foreach(string stage in new[]{"D","E","M"})resume=Pick(resume,B(stage+"_PC"),Bit(stage+"_V"));
        }
        // On sync exceptions EPC points to the faulting instruction for retry.
        // On interrupts it is the next architectural PC, including taken jumps.
        // A single-cycle MTC0 may release EXL and admit an already
        // pending interrupt at this same retirement. Save EPC using the
        // retiring Status value. For a synchronous fault statusWe is off,
        // and the pipeline already committed the older Status at MEM.
        int save=And(trap,Inv(exlNow));
        Dff(epc,Pick(operand,Pick(opPc,resume,irq),save),Or(save,WriteCp(14)));
        Dff(exc,Mask(code,Inv(irq)),trap);
        Dff(bad,Pick(va,opPc,fetchBad),All(sync,Any(tlbFault,fetchBad,dataBad)));
        Dff(ie,operand[0],statusWe,true);Dff(im,operand[10..16],statusWe,63);
        Dff(vm,operand[16],statusWe);
        Dff(exl,Or(trap,And(Inv(returning),operand[1])),Any(trap,returning,statusWe));
        int tlbr=And(good,read),tlbp=And(good,probe);
        int vmFault=All(sync,tlbFault,Inv(Or(fetchBad,dataBad)));
        Dff(hi,Pick(Pick(operand,tlb.ReadHi,tlbr),[..hi[..8],..va[8..]],vmFault),Any(WriteCp(10),tlbr,vmFault));
        var loIn=Pick(operand,tlb.ReadLo,tlbr);
        Dff(loBits,[..loIn[..3],..loIn[8..12]],Or(WriteCp(2),tlbr));
        Dff(idx,Pick([..operand[..3],0],tlb.ProbeIndex,tlbp),Or(WriteCp(0),tlbp));
        EndModule(status,cause,epc,bad,hi,lo,index,operand,value,[trap,returning,statusWe,tlbr,tlbp],resume);
        StartModule("Retirement");
        int refill=All(vmFault,tlb.Miss,Inv(exl));
        var vector=Pick(Pick(Lit(Asm.Kernel),Lit(Asm.Refill),refill),Lit(Asm.Interrupt),irq);
        int redirect=Or(trap,pipe?enter:returning);
        var target=Pick(pipe?Pick(Increment(opPc,2),epc,returning):epc,vector,trap);
        int[] nextPc=Pick(npc,target,redirect);
        ReplaceLoads(cpu.Child("PC"),(npc,nextPc));
        s.Bind("vector",vector);s.Bind("next_pc",nextPc);
        s.Out("redirect",redirect);
        s.Out("flush",pipe?Or(redirect,And(Bit("Flush"),run)):redirect);
        int we=cpu.Pin("RegWrite")[0];int[] dest=cpu.Pin("RegAddr"),data=cpu.Pin("RegData");
        if(pipe){
            // MFC0 is a normal WB producer. All CP0 operations serialize at M.
            // The following instruction is refetched after the architectural
            // state is committed, so it can never see stale mappings or Status.
            ReplaceNext(B("W_V"),[good]);
            ReplaceNext(B("W_RegWr"),[Mux(Bit("M_RegWr"),mfc,priv)]);
            ReplaceNext(B("W_Dest"),Pick(B("M_Dest"),rt,mfc));
            ReplaceNext(B("RegData"),Pick(B("M_Value"),value,mfc));
            int keep=Inv(redirect);
            ReplaceNext(B("M_V"),[And(Bit("E_V"),keep)]);
            ReplaceNext(B("E_V"),[And(Bit("D_Advance"),keep)]);
            ReplaceNext(B("D_V"),[And(Bit("F_Valid"),keep)],Or(redirect,Bit("F_EN")));
            we=And(we,commit);
        }else{
            we=And(commit,Mux(we,mfc,priv));dest=Pick(dest,rt,mfc);data=Pick(data,value,mfc);
            ReplaceLoads(grf.Child!,(grf.Port("WE"),[we]),(grf.Port("A3"),dest),(grf.Port("WD"),data));
        }
        // Share clock-enables instead of creating a combinational clock gate.
        // Private RAM write is permanently disabled in system mode and all
        // externally visible writes are qualified by bus_accept or wb_valid.
        var enables=new Dictionary<int,int>();
        for(int i=cpu.First;i<cpu.End;i++){
            var c=Cells[i];if(c.Kind!=Kind.FlipFlop)continue;
            if(!enables.TryGetValue(c.B,out int enabled))enables[c.B]=enabled=And(c.B,run);
            Cells[i]=c with{B=enabled};
        }
        s.Out("wb_we",we);s.Out("wb_rd",dest);s.Out("wb_data",data);
        s.Out("wb_pc",wbPc);s.Out("wb_ir",wbIr);
        EndModule(npc,epc,opPc,vector,target,nextPc,[run,redirect,commit,we],dest,data);
    }
}

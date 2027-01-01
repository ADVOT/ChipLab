namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Keep the raw Logisim diagram addressable. A system output can have an
    // entirely different driver (e.g. CP0). Never infer a wire from its value.
    int[] EdgeBus(string key)=>key switch{
        "NPC"=>F.Cpu.Sub("PC").Port(0),
        "A3"=>F.Cpu.Sub("GRF-32").Port("A3"),
        "Addr"=>F.Cpu.Sub("DM").Port("Addr"),
        "MemAddr"=>F.Cache.Pin("MemAddr"),
        "Cache.WE"=>F.Cache.Pin("MemWrite"),
        "Cache.RE"=>F.Cache.Pin("MemRead"),
        "PC" or "Stall" or "LoadUse" or "WaitID"=>F.Cpu.Bus(key),
        "RegWrite" or "RegData" or "MemWrite" or "MemData"=>F.Cpu.Pin(key),
        _=>F.SystemBus![key]
    };
    void EdgePin(string key,int register=-1,bool back=false){
        var bus=EdgeBus(key);
        InspectBus(key,bus,back?()=>ExplainEdge(register):null);
    }
    static string IdOf(Slot s,bool piped=true)=>s.Valid&&s.InProgram?
        (piped?Computer.Stages[s.Stage]+"  #"+s.Token+"  ":"")+s.Op:s.Valid?"程序外":"气泡";
    static string Bits01(bool bit)=>bit?"1":"0";
    string MemoryReason(CycleFacts x){
        if(x.Stopped)return "程序结束";
        if(x.Store||x.Load)return (x.Store?"待写 ":"待读 ")+Hex(x.Memory.Address,4);
        if(x.Flow.BusHold)return "等总线 · 未接受";
        if(x.Flow.Exception){
            if(F.Sys("bad_data")==1||F.Sys("bad_fetch")==1)return "地址异常 · 取消";
            if(F.Sys("tlb_miss")==1)return "TLB 未命中 · 取消";
            if(F.Sys("tlb_invalid")==1)return "表项无效 · 取消";
            if(F.Sys("tlb_mod")==1)return "无写权限 · 取消";
            return "异常 · 无访存";
        }
        if(C.Piped&&x.Flow.Interrupt)return "中断 · 已取消";
        return x.RawStore?"无效请求":"无访存";
    }
    string WbReason(CycleFacts x){
        if(x.Stopped)return "程序结束";
        if(x.RegisterWrite)return x.Producer+" → "+Asm.R(x.Destination);
        if(x.ZeroWrite)return "R0 忽略";
        if(x.Flow.BusHold)return "等总线 · 保持";
        if(!C.Piped&&x.Flow.Exception)return "异常取消";
        if(!x.Wb.Valid)return "气泡";
        if(!x.Wb.InProgram)return "程序外";
        return x.Commit?"提交 · 无写回":"无提交";
    }
    string EdgeReceipt(Tick e){
        string text="C"+e.Cycle+" ↑   ";
        var acts=new List<string>();
        if(e.RegisterWrite)acts.Add($"{IdOf(e.Slots[4],C.Piped)}  已写 {Asm.R(e.WriteReg)}={Hex(e.SampledRegister!.Value)}"+
            (e.PriorRegister==e.SampledRegister?"（同值）":""));
        else if(e.Committed)acts.Add(IdOf(e.Slots[4],C.Piped)+(e.WriteReg==0?"  R0 忽略":"  已提交"));
        if(e.HasMemory)acts.Add((C.Piped?"MEM #"+e.Slots[3].Token+"  ":"")+
            (e.Mem.Writing?"已写 ":"已读 ")+Hex(e.Mem.Address,4)+"  "+Hex(e.Mem.Writing?e.Mem.Data:e.Value));
        if(e.Decision.BusHold)acts.Add("等总线 · 无提交或访存");
        if(e.Decision.Exception)acts.Add((C.Piped?"MEM #"+e.Slots[3].Token+"  ":"")+"异常取消");
        if(e.Decision.Interrupt)acts.Add("受理中断");
        if(e.Decision.Bubble)acts.Add("已插气泡");
        if(acts.Count==0)acts.Add("无写入");
        return text+string.Join("    /    ",acts)+"    ·    PC "+Hex(e.SampledPc,4);
    }
    string CurrentSource=>Powered==null?"教学门级":Powered.OneDie?"整片网表":"分片网表";
    string RunConditions=>C.Isolated?"独立 Cache · 4 组 × 4 路 × 16 B · 主存 4 KiB · LRU · 写直达、写分配":
        (C.Extended?"系统核 · 13 + 12 条":"基础核 · 13 条")+"   /   无延迟槽 · jal、jalr 存 PC+4   /   "+
        (C.Linked?"联机主存 4 KiB · [11:2] · "+(C.Extended?"按总线握手计数":"命中与缺失均一拍"):"原始 DM · 128 B · [6:2]");
    void ExplainEdge(int register=-1){
        if(C.Isolated)return;
        var x=C.Observe();var d=x.Flow;var prior=C.History.LastOrDefault();
        string who=register<0?"这一拍会发生什么？":Asm.R(register)+" 为什么"+(x.RegisterWrite&&x.Destination==register?"会写入？":"保持？");
        var p=Sheet("C"+x.Cycle+"    /    "+who,
            CurrentSource+"    ·    "+RunConditions+"。这里读取本拍稳态。点信号可逐位追到实际驱动。",772,791);
        LessonStops(p);
        if(prior!=null)DocLine(p,"上次上升沿",EdgeReceipt(prior),Mint);
        if(x.Stopped){DocLine(p,"已停止","没有下一次提交。回到上一拍可检查最后一次写入。");return;}
        if(quadOpen&&quad?.Main.Wave!=null)DocLine(p,"事件回放","这里解释整拍采样。传播事件只表示该时钟内的局部读数。",Gold);
        void Trace(params string[] keys){
            var row=new WrapPanel();
            foreach(var key in keys){
                int[] bus=EdgeBus(key);uint n=F.Word(bus);
                var label=key+" "+(bus.Length<=6?n.ToString():Hex(n,4));
                row.Children.Add(Btn(label,()=>EdgePin(key,register,true),tip:"检查 "+key+" 的 "+bus.Length+" 位、逻辑门和版图").Margin(0,3,6,2));
            }
            p.Children.Add(row);
        }
        SectionLabel(p,"01    写回    /    "+IdOf(x.Wb,C.Piped)+"    "+x.Wb.Address);
        if(register>=0){
            string explanation=register==0?"R0 接常零。即使写使能有效也保持 0。":
                x.RegisterWrite&&x.Destination==register?
                Hex(F.Gpr(register))+" → "+Hex(x.Data)+(F.Gpr(register)==x.Data?"，同值写入，Q 不翻转。":"，只有不同的位会翻转。"):
                x.RegisterWrite?"本拍写 "+Asm.R(x.Destination)+"，地址译码没有选中 "+Asm.R(register)+"。":
                WbReason(x)+"，本拍没有通用寄存器更新。";
            DocLine(p,Asm.R(register),explanation,Nav);
        }
        DocLine(p,"原图请求",$"RegWrite={Bits01(x.RawWe)}    A3={x.RawRd}    RegData={Hex(x.RawData)}");
        DocLine(p,"实际去向",WbReason(x)+(x.RegisterWrite?"    待写 "+Hex(x.Data)+(F.Gpr(x.Destination)==x.Data?" · 同值":""):""),x.RegisterWrite?MapWrite:MapControl);
        if(x.RegisterWrite&&x.CpRead)DocLine(p,"数据来源",C.Piped?
            "mfc0 在此前的 MEM 选取 CP0 数据，现由 MEM/WB 送出。当前 cp_read 属于另一阶段。":
            "mfc0 从 CP0 取值。系统核用 rt、cp_read 和有效写使能驱动 GRF。",MapWrite);
        if(C.Piped&&d.Exception)DocLine(p,"异常与提交","MEM 的异常会取消出错指令。更早的 WB 按自己的有效位和写使能判断。",Gold);
        Trace("RegWrite","A3","RegData");
        if(C.Extended){
            Trace("wb_valid","wb_we","wb_rd","wb_data");
            if(x.CpRead&&!C.Piped)Trace("mfc0","cp_read");
        }
        if(d.Exception){
            DocLine(p,"取消原因",Asm.FaultName(x.FaultCode)+"    出错地址 "+Hex(x.Issue.Pc,4),MapControl);
            Trace("exception","fault_code","overflow","issue_ok");
        }
        SectionLabel(p,"02    访存    /    "+IdOf(x.Issue,C.Piped)+"    "+x.Issue.Address);
        DocLine(p,"请求与接受",MemoryReason(x)+(x.Store?"  ←  "+Hex(x.Memory.Data):x.Load?"  →  "+Hex(C.CurrentData):""),x.Memory.Active?Mint:MapControl);
        Trace("MemWrite",C.Extended?"vaddr":"Addr","MemData");
        if(C.Extended){
            Trace("bus_valid","bus_ready","bus_accept","bus_hold");
            if(F.Sys("tlb_lookup")!=0){
                DocLine(p,"地址转换","TLB 先匹配虚页号与地址空间，再检查 V 和写许可 D。此实验只填表重试，不模拟磁盘调页。");
                Trace("tlb_hit","tlb_miss","tlb_invalid","tlb_mod");
            }
        }
        if(C.Linked)Trace("Cache.WE","Cache.RE","MemAddr");
        SectionLabel(p,"03    PC 与时钟    /    "+d.Cause);
        DocLine(p,"下一上升沿",$"PC {Hex(x.Pc,4)}    →    {Hex(x.PreviewPc,4)}   ·   "+
            (d.BusHold?"等待期间保持原值":d.Bubble?"数据未就绪，保持原值":d.Redirect?"采用系统重定向":"按实际使能采样"),Ice);
        if(C.Piped){
            DocLine(p,"流水级",DecisionHint(d));
            Trace("Stall","LoadUse","WaitID");
        }
        Trace("PC","NPC");
        if(C.Extended)Trace("next_pc","redirect","exception","interrupt");
        if(register>0)SheetLink(p,"查看 "+Asm.R(register)+" 的实际电路","在同一个时钟位置打开寄存器。",()=>{CloseSheet();GoToRegister(register);});
    }
}

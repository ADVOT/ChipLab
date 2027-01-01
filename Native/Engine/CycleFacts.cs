namespace ChipLab.Engine;

// Multiple causes can be present. The action of the edge is unique.
// Keep this small enough to travel with every history record.
public readonly record struct PipeDecision(
    bool BusHold,bool LoadUse,bool WaitId,bool Interlock,bool Redirect,
    bool Flush,bool Exception,bool Interrupt)
{
    public bool Bubble=>Interlock&&!BusHold&&!Redirect;
    public bool Holds(int stage)=>BusHold||Bubble&&stage<2;
    public bool Squashes(int stage)=>!BusHold&&(Redirect?
        stage<3||stage==3&&(Exception||Interrupt):Flush&&stage==0);
    public string Cause=>BusHold?Interlock?"等总线 · 冒险待处理":"等待总线":
        Exception?"同步异常":Interrupt?"中断":Redirect?"系统重定向":
        Bubble?WaitId?"ID 等操作数":LoadUse?"加载后使用":"数据相关":
        Flush?"分支冲刷":"正常推进";
}

// A pre-edge observation, never a second execution model. Raw original-sheet
// wires, qualified pins, and the enable-sensitive PC preview are distinct.
public readonly record struct CycleFacts(
    int Cycle,Slot Wb,Slot Issue,PipeDecision Flow,
    uint Pc,uint RawNpc,uint PcInput,uint PreviewPc,
    bool RawWe,int RawRd,uint RawData,bool WritePin,int Destination,uint Data,
    bool Commit,bool RawStore,bool RequestValid,bool Ready,bool Accepted,
    uint Address,uint StoreData,Request Memory,uint FaultCode,bool Stopped)
{
    public bool RegisterWrite=>!Stopped&&Commit&&WritePin&&Destination>0;
    public bool ZeroWrite=>!Stopped&&Commit&&WritePin&&Destination==0;
    public bool Store=>!Stopped&&Issue.Valid&&Issue.InProgram&&Accepted&&Memory.Writing;
    public bool Load=>!Stopped&&Issue.Valid&&Issue.InProgram&&Accepted&&Memory.Reading;
    public bool CpRead=>Wb.Extended&&(Wb.Ir&0xffe007ffu)==0x40000000u;
    public string Producer=>CpRead?"CP0":(Wb.Ir>>26)==35?"读回数据":
        Asm.Type(Wb.Ir) is 11 or 13?"PC+4":"运算结果";
}

public sealed partial class Computer
{
    public PipeDecision Decision=>new(Held,Piped&&F.Bus("LoadUse")!=0,Piped&&F.Bus("WaitID")!=0,
        Piped&&F.Bus("Stall")!=0,Extended&&F.Sys("redirect")!=0,Flush,
        Extended&&F.Sys("exception")!=0,Extended&&F.Sys("interrupt")!=0);

    public CycleFacts Observe(){
        if(Isolated)throw new InvalidOperationException("独立 Cache 没有 CPU 写回级。");
        var cpu=F.Cpu;var mem=Memory;
        uint npc=F.Word(cpu.Sub("PC").Port(0));
        bool Sys(string name)=>F.Sys(name)!=0;
        return new(Cycle,Slots[4],Slots[3],Decision,F.Pc,npc,Extended?F.Sys("next_pc"):npc,
            F.PreviewPc(),
            F.Pin("RegWrite")!=0,(int)F.Word(cpu.Sub("GRF-32").Port("A3")),F.Pin("RegData"),
            Writing,Extended?(int)F.Sys("wb_rd"):(int)F.Pin("RegAddr"),WriteData,Committing,F.Pin("MemWrite")!=0,
            Extended?Sys("bus_valid"):mem.Active,!Extended||Sys("bus_ready"),Extended?Sys("bus_accept"):mem.Active,
            F.Word(cpu.Sub("DM").Port("Addr")),F.Pin("MemData"),mem,Extended?F.Sys("fault_code"):0,End);
    }
}

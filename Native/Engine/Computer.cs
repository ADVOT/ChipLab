namespace ChipLab.Engine;

public sealed record Request(bool Reading,bool Writing,uint Address,uint Data)
{
    public bool Active=>Reading||Writing;
    public string Op=>Reading?"读":Writing?"写":"空闲";
    public override string ToString()=>Active?Op+" "+Asm.Hex(Address,3)+(Writing?" ← "+Asm.Hex(Data):""):"空闲";
}
public readonly record struct Slot(int Stage,uint Pc,uint Ir,bool Valid,bool InProgram,int Token,bool Extended=false)
{
    public string Label=>!Valid?"气泡":InProgram?Asm.Disassemble(Ir,Pc,Extended):"超出程序";
    public string Address=>Valid&&InProgram?Asm.Hex(Pc,4):"—";
    public string Op=>Label.Split(' ')[0];
}
public readonly record struct SystemEdge(bool Held,bool Interrupt,bool Exception,uint Code,uint Pc,uint Va,uint Target,bool Accepted)
{
    public ExternalPins Input{get;init;}
    public bool Redirect{get;init;}
    public bool Valid{get;init;}
    public bool Ready{get;init;}
    public uint PcBefore{get;init;}
    public uint NextPc{get;init;}
    public uint Winner{get;init;}
    public uint Pending{get;init;}
}
public sealed record Tick(int Cycle,Edge Changed,Slot[] Slots,bool Stalled,bool Flushed,int Retired,Request Mem,bool Hit,int Way,uint Value,int WriteReg,uint WriteData)
{
    public SystemEdge? SystemEvent{get;init;}
    public bool Committed{get;init;}
    public PipeDecision Decision{get;init;}
    public bool RegisterWrite=>Committed&&WriteReg>0;
    public uint? PriorRegister{get;init;}
    public uint? SampledRegister{get;init;}
    public uint SampledPc{get;init;}
    public bool HasMemory=>Mem.Active;
    public string Event=>SystemEvent?.Interrupt==true?"中断":SystemEvent?.Exception==true?"异常":SystemEvent?.Held==true?"等总线":Stalled?"保持":Flushed?"冲刷":HasMemory?(Hit?"命中":"缺失"):WriteReg>0?"写回":"推进";
}
public sealed record WayEntry(int Index,bool Valid,int Tag,int Rank,uint[] Words,bool Compare,bool Enable,Block Block,Block RankBlock);

public sealed partial class Computer
{
    public Fabric F {get;}
    public Mode Mode=>F.Source.Mode;
    public bool Piped=>Mode==Mode.Pipeline;
    public bool Isolated=>Mode==Mode.Cache;
    public bool Linked=>Isolated||F.Source.Memory==MemoryPath.Linked;
    public List<Tick> History{get;}=[];
    public int Cycle=>F.ClockCount+1;
    public Image32 Program {get;private set;}
    public List<Request> Requests{get;}=[];
    public int Retired{get;private set;}
    public Block[] Groups {get;}
    public Block Group=>Groups[Set];
    public int Set=>(int)F.CacheBus("Set");
    public int Way=>(int)F.Word(Group.Bus("Way"));
    public int WordOffset=>(int)F.CacheBus("Off");
    public int Tag=>(int)F.CacheBus("Tag");
    public bool Hit=>F.CacheBus("Found")==1;
    public int HitWay=>(int)F.Word(Group.Bus("HitWay"));
    public uint Hits=>F.CachePin("Hit");
    public uint Total=>F.CachePin("All");
    public uint OutData=>F.CachePin("OutData");
    public bool Extended=>F.Source.Extended;
    public bool Held=>Extended&&F.Sys("bus_hold")!=0;
    public bool Committing=>!Isolated&&Slots[4].Valid&&Slots[4].InProgram&&(!Extended||F.Sys("wb_valid")!=0);
    public bool Stall=>Extended?F.Sys("stall")!=0:Piped&&F.Bus("Stall")==1;
    public bool Flush=>Extended?F.Sys("flush")!=0:Piped&&F.Bus("Flush")==1;
    public bool Writing=>!Isolated&&(Extended?F.Sys("wb_we"):F.Pin("RegWrite"))==1;
    public int WriteReg=>Writing?(int)(Extended?F.Sys("wb_rd"):F.Pin("RegAddr")):-1;
    public uint WriteData=>Isolated?0:Extended?F.Sys("wb_data"):F.Pin("RegData");
    public int Scope {get;private set;} // 0-4 teaching observation point; 5 is edge sampling
    public bool Sampling=>Scope==5;
    public Slot[] Slots{get;private set;}=[];
    public Request Memory {
        get{
            if(Linked)return new(F.CachePin("MemRead")!=0,F.CachePin("MemWrite")!=0,F.CachePin("MemAddr"),F.CachePin("MemData"));
            return new((Piped?F.Pin("MemRead"):F.Bus("MemtoReg"))!=0,F.Pin("MemWrite")!=0,F.Word(F.Cpu.Sub("DM").Port("Addr")),F.Pin("MemData"));
        }
    }
    public bool End=>Isolated?History.Count>=Requests.Count:!Slots.Any(s=>s.Valid&&(s.InProgram||Extended&&s.Pc%4!=0));
    public bool Wrapped=>!Isolated&&(F.Pc%4!=0||((F.Pc<Asm.Base||F.Pc>=Asm.Base+128)&&!(Extended&&Image32.IsHandler(F.Pc))));
    public uint CurrentData=>Linked?OutData:F.Word(F.Source.Link!.PrivateRead);
    public Block Primary=>Isolated?F.Cache:F.Cpu;
    public static readonly string[] Stages=["IF","ID","EX","MEM","WB"];
    public static readonly string[] StagesZh=["取指","译码","执行","访存","写回"];
    public static readonly Request[] ExampleTrace=[
        new(false,true,32,21),new(true,false,32,0),new(true,false,36,0),new(true,false,96,0),
        new(true,false,160,0),new(true,false,224,0),new(true,false,32,0),new(true,false,288,0),
        new(true,false,96,0),new(false,true,4092,0xABCD1234),new(true,false,4092,0)
    ];
    Computer(Computer original){
        F=new(original.F);Groups=original.Groups;Program=original.Program;
        foreach(var entry in original.stimulus)stimulus.Add(entry.Key,entry.Value);
        History.AddRange(original.History);Requests.AddRange(original.Requests);
        Slots=(Slot[])original.Slots.Clone();Scope=original.Scope;Retired=original.Retired;
    }
    public Computer Fork()=>new Computer(this);
    public Computer(Fabric fabric,Image32 program){
        F=fabric;Program=program;
        Groups=F.Cache.Children.Where(b=>b.Name=="Cache Group").OrderBy(b=>b.Owner!.Label).ToArray();
        if(Isolated)Requests.AddRange(ExampleTrace);
        Reset();
    }
    public static Computer Create(string models,Mode mode,Image32 program,MemoryPath memory=MemoryPath.Linked,bool extended=false)=>new(new Fabric(new Synthesis(new Netlist(models,mode,memory,extended))),program);
    public void Reset(){
        History.Clear();Retired=0;Scope=0;
        if(Isolated){F.Reset();RequestNow();F.RestorePrior(null,null);}
        else{
            if(Extended){
                var sys=F.SystemBus!;
                foreach(var bits in sys.Inputs.Values)Fabric.Assign(bits,0,F.Values);
                Fabric.Assign(sys["bus_wait"],Program.WaitStates,F.Values);
                Fabric.Assign(sys["irq_after"],Program.InterruptAfter,F.Values);
                Fabric.Assign(sys["timer_irq"],Program.IrqMask,F.Values);
                PinsAt(1).Apply(sys,F.Values);
            }else if(Program.Extended)throw new InvalidDataException("扩展程序需要系统版 CPU。");
            F.Program(Program.Words);
        }
        UpdateSlots();Hardware?.Boot(this);
    }
    public void Load(Image32 program){stimulus.Clear();Program=program;Reset();}
    public void SetRequests(IEnumerable<Request> sequence){
        if(!Isolated)throw new InvalidOperationException();
        var list=sequence.ToArray();
        if(list.Length>4096||list.Any(v=>v.Reading&&v.Writing||v.Address>4095||v.Address%4!=0))throw new ArgumentException("只接受 4 KiB 内按字对齐的读写请求。");
        Requests.Clear();Requests.AddRange(list);Reset();
    }
    public void Inject(Request request){
        if(!Isolated||request.Reading==request.Writing||request.Address>4095||request.Address%4!=0)throw new ArgumentException("请求地址应为 0 至 4092 间的 4 的倍数。");
        if(Requests.Count>=4096)throw new InvalidOperationException("本轮最多 4096 次访问，请重置队列。");
        Requests.Insert(History.Count,request);RequestNow();Scope=0;Hardware?.Settle(this);
    }
    void RequestNow(){
        var r=History.Count<Requests.Count?Requests[History.Count]:new(false,false,0,0);
        F.SetCacheRequest(r.Address,r.Reading,r.Writing,r.Data);
    }
    public void JumpScope(int stage){Scope=Math.Clamp(stage,0,5);}
    public void Step(){
        if(End)return;
        if(Scope<5)Scope++;
        else Tick();
    }
    public void Previous(){
        if(Scope>0)Scope--;
        else if(History.Count>0){Undo();Scope=5;}
    }
    // In this design only ↑CLK updates storage. A falling edge changes the
    // clock distribution and releases the master latch without a second commit.
    public bool EdgeStep(){
        if(F.High){F.Fall();Scope=0;Hardware?.Settle(this);return true;}
        if(End)return false;
        Tick();F.ClockLevel(true);Hardware?.Settle(this);return true;
    }
    public void ReverseEdge(){
        if(History.Count==0)return;
        if(F.High)Undo();
        else{F.ClockLevel(true);Hardware?.Settle(this);}
    }
    public Tick? Tick(){
        if(End)return null;
        var mem=Memory;var slots=Slots;
        bool stall=Stall,flush=Flush,hit=Hit;
        int way=Way,dest=WriteReg,count=Retired;
        uint data=CurrentData,wd=WriteData;
        bool committing=Committing;
        var decision=Decision;
        uint? old=committing&&dest>0?F.Gpr(dest):null;
        SystemEdge? action=Extended?new(Held,F.Sys("interrupt")!=0,F.Sys("exception")!=0,F.Sys("fault_code"),F.Sys("issue_pc"),F.Sys("vaddr"),F.Sys("next_pc"),F.Sys("bus_accept")!=0){
            Input=Pins,Redirect=F.Sys("redirect")!=0,Valid=F.Sys("bus_valid")!=0,Ready=F.Sys("bus_ready")!=0,
            PcBefore=F.Pc,Winner=F.Sys("winner"),Pending=F.Sys("ip")
        }:null;
        int n=Cycle;
        var delta=F.Rising(Hardware?.Capture(this));
        if(committing)Retired++;
        if(action is SystemEdge evt)action=evt with { NextPc=F.Pc };
        var record=new Tick(n,delta,slots,stall,flush,count,mem,hit,way,data,dest,wd){
            SystemEvent=action,Committed=committing,Decision=decision,PriorRegister=old,
            SampledRegister=old.HasValue?F.Gpr(dest):null,SampledPc=Isolated?0:F.Pc
        };
        History.Add(record);
        if(Isolated)RequestNow();else if(Extended)SetPins();
        Scope=0;UpdateSlots();Hardware?.Settle(this);return record;
    }
    public void Undo(){
        Scope=0;
        if(History.Count==0)return;
        var t=History[^1];History.RemoveAt(History.Count-1);
        Hardware?.Rewind();F.Undo(t.Changed);Retired=t.Retired;
        if(Isolated)RequestNow();
        if(Extended)SetPins();
        var prior=History.LastOrDefault();
        F.RestorePrior(prior?.Changed,prior?.Mem,prior?.SystemEvent?.Input);
        UpdateSlots();Hardware?.Settle(this);
    }
    public void Seek(int count){
        if(count<0||count>100000)throw new ArgumentOutOfRangeException(nameof(count));
        F.ClockLevel(false);
        while(F.ClockCount>count)Undo();
        while(F.ClockCount<count&&!End)Tick();
        Scope=0;Hardware?.Settle(this);
    }
    void UpdateSlots(){
        if(Isolated){Slots=[];return;}
        Slots=new Slot[5];
        for(int j=0;j<5;j++){
            string prefix="FDEMW"[j]+"_";
            bool fromPipe=Piped&&j>0;
            uint pc=fromPipe?F.Bus(prefix+"PC"):F.Pc,ir=fromPipe?F.Bus(prefix+"IR"):F.Instruction;
            bool valid=!fromPipe||F.Bus(prefix+"V")!=0;
            bool inProgram=Program.Contains(pc);
            // A fetch token follows the physical enables. Re-fetching the same
            // PC in a loop is a new occurrence. A stall keeps both young tokens.
            int token=!Piped&&History.LastOrDefault() is {SystemEvent.Held:true} wait?wait.Slots[0].Token:Cycle;
            if(Piped){
                var prev=History.Count>0?History[^1]:null;
                if(j==0)token=prev!=null&&prev.Stalled&&!prev.Flushed?prev.Slots[0].Token:Cycle;
                else if(prev==null||!valid||!inProgram)token=0;
                else if(prev.SystemEvent?.Held==true)token=prev.Slots[j].Token;
                else if(j==1&&prev.Stalled)token=prev.Slots[1].Token;
                else token=prev.Slots[j-1].Token;
            }
            Slots[j]=new(j,pc,ir,valid,inProgram,valid&&inProgram?token:0,Extended);
        }
    }
    public WayEntry[] Ways(int set=-1){
        var group=Groups[set<0?Set:set];var lru=group.Child("LRU");
        return Enumerable.Range(0,4).Select(i=>{
            var block=group.Children.Single(b=>b.Owner!.Label=="Block"+(i+1));
            var rank=lru.Children.Single(q=>q.Owner!.Label=="Way "+i);
            return new WayEntry(i,F.Word(group.Bus("V"+i))!=0,(int)F.Word(group.Bus("T"+i)),(int)F.Word(lru.Bus("R"+i)),
               Enumerable.Range(1,4).Select(n=>F.Word(block.Pin("Out"+n))).ToArray(),
               F.Word(group.Bus("H"+i))!=0,F.Word(group.Bus("Enable"+(i+1)))!=0,block,rank);
        }).ToArray();
    }
    public string CurrentComment(int stage){
        if(Isolated)return "单独驱动 Cache 顶层端口，保持原版的 Clk 与 Reset 时序。";
        var s=Slots[Math.Clamp(stage,0,4)];
        if(!s.Valid)return "该级的 Valid 为 0。数据线即使非零，也不能据此写回。";
        if(!s.InProgram)return "取指超出了所载入的地址区间。教学控制台在最后一条指令离开时暂停。";
        return Program.Lines[Program.Index(s.Pc)].Comment;
    }
}

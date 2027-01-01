namespace ChipLab.Engine;

// A stage mask denotes data dependence, not a transition count. In particular a
// selected zero is active even if it had exactly the same voltage one tick ago.
public sealed class Activity
{
    public Computer C{get;}
    public Fabric F=>C.F;
    public byte[] Nodes{get;}
    public byte[] Units{get;}
    // Reading Q does not imply that the same stage writes this register.
    public byte[] Captures{get;}
    public byte[] Parts{get;}
    public int[] FirstActive{get;}
    public int[] Counts{get;}
    public int TopClock{get;private set;}
    public int ActiveDevices{get;private set;}
    public int ActiveCells{get;private set;}
    public int SelectedStage=>Math.Min(4,C.Scope);
    public bool CacheLive=>C.Linked&&!C.End&&C.Memory.Active&&(C.Isolated||Live(8));
    public int Focus=>C.Sampling?31:1<<SelectedStage;
    public string StageLabel=>C.Sampling?"上升沿":C.Isolated?"访存":Computer.StagesZh[SelectedStage];
    public byte VisibleMask=>C.Piped||C.Sampling?(byte)31:(byte)Focus;
    int bit;
    readonly (Part Part,string Label,int Origin)[] stages;
    public Activity(Computer computer){
        C=computer;Nodes=new byte[F.Values.Length];Units=new byte[F.Units.Length];Captures=new byte[Units.Length];
        Parts=new byte[F.Source.Parts.Count];FirstActive=new int[Parts.Length];Counts=new int[Parts.Length];
        stages=C.Piped?F.Cpu.Parts.Where(q=>q.Name=="Register").Select(p=>{
            var output=p.Port(0);
            string tag=F.Cpu.Parts.First(t=>t.Name=="Tunnel"&&t.Port(0).AsSpan().SequenceEqual(output)).Label;
            int src=tag.StartsWith("D_")?0:tag.StartsWith("E_")?1:tag.StartsWith("M_")?2:3;
            return(p,tag,src);
        }).ToArray():[];
        Refresh();
    }
    public byte ForBus(int[] bus){
        int result=0;foreach(int k in bus)result|=Nodes[k];return (byte)result;
    }
    public bool Live(int mask)=>(mask&VisibleMask)!=0;
    public bool Primary(int mask)=>(mask&Focus)!=0;
    public bool Live(Part part)=>Live(Parts[part.Id]);
    void FlagPart(Part p,int index){
        for(Part? a=p;a!=null;a=a.Parent.Owner){
            Parts[a.Id]|=(byte)bit;
            if(index>=0&&(FirstActive[a.Id]<0||Primary(bit)&&!Primary(Units[FirstActive[a.Id]])))FirstActive[a.Id]=index;
        }
    }
    void Flag(int index){
        byte before=Units[index];Units[index]|=(byte)bit;
        var p=F.Owner(index);
        FlagPart(p,index);
        if(!Live(before)&&Live(bit)){
            ActiveCells++;ActiveDevices+=F.Units[index].Design.Count;
            for(Part? a=p;a!=null;a=a.Parent.Owner)Counts[a.Id]++;
        }
    }
    void Walk(int v){
        if((Nodes[v]&bit)!=0)return;
        Nodes[v]|=(byte)bit;
        int i=F.Drivers[v];
        if(i<0)return;
        Flag(i);
        ref readonly var c=ref F.Units[i];
        if(c.Kind==Kind.FlipFlop)return;
        if(c.Kind==Kind.Mux){
            Walk(c.C);Walk(F.Values[c.C]==1?c.B:c.A);return;
        }
        Walk(c.A);if(c.Design.InputCount>=2)Walk(c.B);
    }
    void Bus(int[] values){foreach(int q in values)Walk(q);}
    void Sink(int index){
        ref readonly var q=ref F.Units[index];
        Captures[index]|=(byte)bit;
        Flag(index);Walk(q.B);Walk(q.C);Walk(q.Clock);
        if(F.Values[q.B]!=0)Walk(q.A);
        Nodes[q.Y]|=(byte)bit;
    }
    void Capture(Part p){
        for(int i=p.First;i<p.End;i++){
            ref readonly var c=ref F.Units[i];
            if(c.Kind==Kind.FlipFlop&&(F.Values[c.B]==1||F.Values[c.C]==1))Sink(i);
        }
    }
    public void Refresh(){
        Array.Clear(Units);Array.Clear(Captures);Array.Clear(Nodes);Array.Clear(Parts);Array.Clear(Counts);Array.Fill(FirstActive,-1);
        TopClock=C.Cycle;ActiveDevices=ActiveCells=0;
        if(C.End)return;
        if(!C.Isolated)Cpu();
        if(C.Extended)ProtectedSystem();
        if(C.Linked&&C.Memory.Active)Memory();
        // Mark endpoints with no gates of their own, e.g. clock, splitters and
        // named tunnels, only when the concrete bus participates in this trace.
        foreach(var p in F.Source.Parts){
            if(p.Count!=0||p.Name=="Text")continue;
            int stages=0;
            foreach(var pins in p.Pins)stages|=ForBus(pins);
            Parts[p.Id]=(byte)stages;
        }
    }
    void Cpu(){
        var b=F.Cpu;bool pipe=C.Piped;
        void Trace(string key)=>Bus(b.Bus(key));
        bool Valid(int i)=>C.Slots[i].Valid&&C.Slots[i].InProgram;
        var stage=C.Slots;
        if(Valid(0)){
            bit=1;
            Trace("PC");Trace("Instr");Trace(pipe?"F_PC4":"PCplus4");
        }
        if(Valid(1)){
            bit=2;
            int t=Asm.CorePath(stage[1].Ir,C.Extended);
            if(pipe){Trace("D_IR");Trace("D_Type");Trace("Stall");Trace("D_Advance");Trace("Flush");
                if(t is 8 or 9)Trace("D_Cond");
                if(t>=8)Trace("D_Target");
                if(C.Flush)Capture(b.Sub("PC"));
            }
            else Trace("type");
            var grf=b.Sub("GRF-32");
            if(t is 1 or 2 or 3 or 4 or 6 or 7 or 8 or 9 or 12 or 13)Bus(pipe?b.Bus("D_A"):grf.Port("RD1"));
            if(t is 1 or 2 or 7 or 8 or 9)Bus(pipe?b.Bus("D_B"):grf.Port("RD2"));
            if(t is >=3 and <=7)Bus(b.Sub("EXT").Pins[^1]);
            if(t is 8 or 9)Trace(pipe?"D_I16":"imm16");
            if(t is 10 or 11)Trace(pipe?"D_I26":"imm26");
            foreach(var key in pipe?new[]{"D_NPC","D_RegWr","D_Src","D_Dest","D_Store","D_Load"}:new[]{"NPC_Sel","RegWrite","ALUsrc","RegAddr","MemWrite","MemtoReg"})Trace(key);
        }
        if(Valid(2)){
            bit=4;
            int kind=Asm.CorePath(stage[2].Ir,C.Extended);
            if(pipe)Trace("E_IR");
            if(kind is >=1 and <=7)Bus(b.Sub("ALU").Port("outputA"));
            if(!pipe&&kind is 8 or 9)Bus(b.Sub("ALU").Port("zero"));
            if(kind is 11 or 13)Trace(pipe?"E_PC4":"PCplus4");
            if(!pipe){Bus(b.Sub("NPC").Port("NPC"));Capture(b.Sub("PC"));}
        }
        if(pipe){
            bit=1;
            if(!C.Flush)Capture(b.Sub("PC"));
            bit=2;Trace("Stall");
            foreach(var (p,tag,src) in stages){
                bool valid=Valid(src);
                // Trace data that actually survives into the next valid slot.
                // Valid bits themselves still capture bubbles and redirects.
                bool validWire=tag.EndsWith("_V",StringComparison.Ordinal);
                if(src==0&&(C.Stall||C.Flush))valid=false;
                if(src==1&&C.Stall)valid=false;
                if(C.Extended&&F.Sys("redirect")!=0&&(src<3||F.Sys("issue_ok")==0))valid=false;
                if(!valid&&!validWire)continue;
                bit=1<<src;
                Capture(p);
            }
        }
        if(Valid(3)){
            bit=8;
            if(pipe)Trace("M_IR");
            if(C.Memory.Active){
                var dm=b.Sub("DM");FlagPart(dm,-1);
                Bus(dm.Port("Addr"));Bus(dm.Port("WE"));
                if(C.Memory.Writing)Bus(dm.Port("WD"));
                if(C.Memory.Reading)Bus(dm.Port("Data"));
                if(!C.Linked&&C.Memory.Writing)Capture(dm);
                if(F.Source.Adapter!=null){
                    FlagPart(F.Source.Adapter,-1);
                    foreach(var q in F.Source.Adapter.Pins.Take(5))Bus(q);
                    if(C.Linked){
                        Bus(F.Cache.Pin("MemRead"));Bus(F.Cache.Pin("MemWrite"));
                    }
                }
            }else if(pipe)Trace("M_Value");
        }
        if(Valid(4)){
            bit=16;
            if(pipe)Trace("W_IR");
            Bus(C.Extended?F.SystemBus!["wb_we"]:b.Pin("RegWrite"));
            if(C.Writing){
                Bus(C.Extended?F.SystemBus!["wb_data"]:b.Pin("RegData"));Bus(C.Extended?F.SystemBus!["wb_rd"]:b.Pin("RegAddr"));
                Capture(b.Sub("GRF-32"));
            }
            if(!pipe)Capture(b.Sub("PC"));
        }
    }
    void ProtectedSystem(){
        var s=F.SystemBus!;
        void Track(params string[] names){foreach(var n in names)Bus(s[n]);}
        bit=1;Track("next_pc");
        bit=4;
        uint ex=C.Slots[2].Ir;
        if(C.Slots[2].Valid&&(ex>>26==8||(ex&0xfc00003f) is 32 or 34))Track("overflow");
        bit=8;
        Track("exception","bus_hold","bus_valid");
        if(F.Sys("bus_valid")!=0)Track("bus_ready","vaddr","bus_store","bus_accept");
        if(F.Sys("tlb_lookup")!=0){
            Track("tlb_hit","tlb_set","tlb_way","tlb_miss","tlb_invalid","tlb_mod");
            Bus(F.Cache.Pin("MemAddr"));
        }
        if(F.Sys("exception")!=0)Track("fault_code","vector","issue_pc");
        if(F.Sys("priv")!=0&&C.Slots[3].Valid){
            Track("issue_ir","issue_ok");
            if(F.Sys("mfc0")!=0)Track("cp_read");
            if(F.Sys("mtc0")!=0)Track("cp_write");
            if(F.Sys("eret")!=0)Track("epc","exl","ack");
        }
        foreach(var module in s.Modules){
            bit=module.Name is "Retirement" or "Interrupts"?16:8;
            Capture(module);
        }
        bit=16;Track("interrupt","wb_valid","wb_we");
        if(F.Sys("interrupt")!=0)Track("winner","vector","next_pc");
    }
    void Memory(){
        var cache=F.Cache;var group=C.Group;
        // The isolated bench splits the same access by observation point.
        // When the cache is connected to a CPU all of these belong to MEM.
        void Phase(int stage){bit=C.Isolated?1<<stage:8;}
        Phase(0);
        foreach(var pin in new[]{"MemAddr","MemWrite","MemRead"})Bus(cache.Pin(pin));
        foreach(var name in new[]{"Set","Off","Tag","E"+C.Set})Bus(cache.Bus(name));
        Bus(group.Bus("Enable"));
        Phase(1);
        for(int i=0;i<4;i++)Bus(group.Bus("H"+i));
        Bus(cache.Bus("Found"));Bus(group.Bus("Found"));
        Phase(2);
        foreach(var name in new[]{"Way","HitWay","Touch","Put","Enable"})Bus(group.Bus(name));
        for(int i=0;i<4;i++)Bus(group.Bus("Enable"+(i+1)));
        Phase(3);
        if(C.Memory.Writing)Bus(cache.Pin("MemData"));
        Bus(cache.Pin("OutData"));
        if(C.Memory.Writing||!C.Hit){
            Capture(C.Ways()[C.Way].Block.Owner!);
            if(C.Memory.Writing)Capture(cache.Sub("RAM"));
        }
        Phase(4);
        Bus(cache.Bus("Count"));Bus(cache.Bus("CountHit"));
        Capture(group.Sub("LRU"));
        foreach(var p in cache.Parts.Where(p=>p.Name=="Counter"))Capture(p);
    }
    public int FindCell(Part part,int lane=-1){
        if(part.Count==0){
            foreach(var port in part.Pins)foreach(int wire in port)
                if(F.Drivers[wire]>=0&&Live(Nodes[wire]))return F.Drivers[wire];
            foreach(var port in part.Pins)foreach(int wire in port)
                if(F.Drivers[wire]>=0)return F.Drivers[wire];
            return -1;
        }
        int any=-1,lit=-1;
        for(int j=part.First;j<part.End;j++){
            if(lane>=0&&F.Units[j].Lane!=lane)continue;
            if(any<0)any=j;
            if(Primary(Units[j]))return j;
            if(lit<0&&Live(Units[j]))lit=j;
        }
        return lit>=0?lit:any>=0?any:part.First;
    }
    public int[] Cone(int start,int depth=4,int limit=127){
        HashSet<int> seen=[];
        void WalkCell(int idx,int n){
            if(idx<0||seen.Count>=limit||!seen.Add(idx)||n<=0)return;
            var c=F.Units[idx];
            for(int i=0;i<c.Design.InputCount;i++)WalkCell(F.Drivers[c.Input(i)],n-1);
        }
        WalkCell(start,depth);return seen.ToArray();
    }
}

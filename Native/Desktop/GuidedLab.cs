using ChipLab.Course;
namespace ChipLab.Desktop;

// These traces are intentionally isolated from the user's Computer. No cursor
// in the course overlay is allowed to issue an edge on the main Fabric.
internal static class GuidedLab
{
    public const string Load="loaduse",Rank="rank";
    public static bool Supports(string id)=>id is Load or Rank;
    internal sealed record Beat(int Clock,uint Pc,Slot[] Slots,bool Stall,uint Address,uint Input,bool ForwardA,
        bool Reading,bool Hit,uint Word,int Reg,uint Wd,bool Retired)
    {
        public string Stage(int k)=>Slots[k] is {Valid:true,InProgram:true} s?$"#{s.Token}  {s.Op}":"—";
        public string Code(int k)=>Slots[k] is {Valid:true,InProgram:true} s?s.Label:"气泡";
        public LabBeat AsLab()=>new(Clock,Enumerable.Range(0,5).Select(Stage).ToArray(),Stall?"保持":"推进",Code(2),Stall);
    }
    internal sealed record PipeTrace(int Gap,bool Forward,Image32 Image,Beat[] Beats,uint[] Registers,int Focus,int Use,int LoadAt,int AddAt){
        public int Stalls=>Beats.Count(b=>b.Stall);
        public int Commits=>Beats.Count(b=>b.Retired);
        public int[] Answer{
            get{
                var now=Beats[Focus];var next=Beats[Focus+1];
                return [now.Pc==next.Pc?1:0,now.Slots[1].Token==next.Slots[1].Token?1:0,next.Slots[2].Valid?0:1];
            }
        }
        public string[] Choices=>["PC","IF/ID","ID/EX"];
        public LabProgram Circuit=>Forward?new(Mode.Pipeline,Image,null,Beats.Select(b=>b.AsLab()).ToArray()):
            throw new InvalidOperationException("无旁路是独立的时序推演，目前的电路没有旁路总开关。");
    }
    internal sealed record Line(int Way,bool Valid,int Tag,int Rank){
        public int Start=>Tag*64;
        public int Block=>Start/16;
    }
    internal sealed record Visit(uint Address,int Set,int Tag,int Way,bool Hit,Line[] Before,Line[] After);
    internal sealed record CacheTrace(LabRun Run,Visit[] Visits,int Victim){
        public int Focus=>Visits.Length-1;
        public string Sequence=>string.Join("   →   ",Visits.Select(v=>v.Address));
    }
    static readonly Dictionary<(int,bool),PipeTrace> pipes=[];
    static readonly Dictionary<int,CacheTrace> caches=[];
    static readonly Dictionary<int,LabProgram> singles=[];
    static void Require(bool test,string why){
        if(!test)throw new InvalidDataException("实验前提没有成立。"+why);
    }
    static bool Is(Slot s,string op)=>s.Valid&&s.InProgram&&s.Op==op;
    static string Code(int gap){
        const string independent="addiu $s3, $s3, 1";
        // The setup has no RAW stalls even under WB-before-ID without
        // forwarding. The only changed demand is the one being studied.
        var lines=new List<string>{
            "ori $t3, $zero, 21","ori $s0, $zero, 32","ori $t2, $zero, 7",
            "ori $s1, $zero, 1","sw $t3, 0($s0)","lw $t0, 0($s0)"};
        if(gap==1)lines.Add(independent);
        if(gap==2)lines.Add("ori $s1, $zero, 1");
        lines.Add("addu $t1, $t0, $t2");
        if(gap!=1)lines.Add(independent);
        return string.Join("\n",lines);
    }
    static List<Beat> RunReal(Computer c){
        var beats=new List<Beat>();
        while(!c.End&&c.Cycle<32){
            var f=c.F;
            uint addr=f.Word(f.Cpu.Sub("ALU").Port("outputA"));
            uint input=f.Word(f.Cpu.Sub("ALU").Port(1));uint pc=f.Pc;
            bool forwarded=c.Piped&&f.Bus("FW_A")==1&&f.Bus("FM_A")==0;
            var t=c.Tick()??throw new InvalidDataException("未得到时钟记录");
            beats.Add(new(t.Cycle,pc,t.Slots,t.Stalled,addr,input,forwarded,t.Mem.Reading,t.Hit,t.Value,t.WriteReg,t.WriteData,t.Committed));
        }
        Require(c.End&&c.Retired==c.Program.Words.Length,"请检查程序是否排空、是否完整提交。");
        var store=c.History.Single(t=>t.Mem.Writing);var read=c.History.Single(t=>t.Mem.Reading);
        Require(store.Mem.Address==32&&store.Mem.Data==21&&read.Mem.Address==32&&read.Cycle>store.Cycle&&
            read.Hit&&read.Value==21,"必须先向对齐的字节地址 32 写入 21，再由 lw 在命中时读出同一个字。");
        Require(c.F.Gpr(8)==21&&c.F.Gpr(9)==28&&c.F.Gpr(19)==1,"请核对写回值、偏移与无关指令。");
        return beats;
    }
    internal static PipeTrace Pipeline(CourseTopic topic,int gap,bool forward){
        if(topic.Id!=Load||gap is <0 or >2)throw new ArgumentOutOfRangeException(nameof(gap));
        if(pipes.TryGetValue((gap,forward),out var saved))return saved;
        Image32 image=Asm.Compile(Code(gap));Beat[] rows;uint[] registers;
        if(forward){
            var c=Computer.Create(App.ModelFolder,Mode.Pipeline,image);
            rows=[..RunReal(c)];registers=Enumerable.Range(0,32).Select(k=>c.F.Gpr(k)).ToArray();
            var reference=LabModel.Run(topic,[0,gap==0?0:1,0]);
            Require(reference.Answer==rows.Count(r=>r.Stall),"课程 hazard 模型与预热程序的暂停拍数不一致。");
            var single=Computer.Create(App.ModelFolder,Mode.Single,image);
            var steps=RunReal(single);
            Require(Enumerable.Range(0,32).All(k=>single.F.Gpr(k)==registers[k]),"单周期与流水线的最终寄存器不同。");
            Require(Results(rows).SequenceEqual(Results(steps)),"有效提交的 PC、写地址或写数据不一致。");
            singles[gap]=new(Mode.Single,image,null,steps.Select(r=>r.AsLab()).ToArray());
        }else{
            var actual=Pipeline(topic,gap,true);
            (rows,registers)=WithoutForwarding(image);
            Require(actual.Registers.SequenceEqual(registers)&&Results(rows).SequenceEqual(Results(actual.Beats)),
                "无转发推演与有转发电路提交结果不同。请先检查 WB 与 ID 同拍的先写后读。");
        }
        int pause=Array.FindIndex(rows,b=>Is(b.Slots[2],"lw"));
        int consumer=Array.FindIndex(rows,b=>Is(b.Slots[2],"addu"));
        Require(pause>=0&&consumer>pause&&rows[pause].Address==32&&rows[consumer].Input==21,
            "需要让 lw 在 EX 产生地址，并让 addu 在 EX 读到加载的数据。");
        int token=rows[pause].Slots[2].Token;int uses=rows[consumer].Slots[2].Token;
        Require(rows[pause+1].Reading&&rows[pause+1].Hit&&rows[pause+1].Word==21&&
            rows[pause+1].Slots[3].Token==token&&rows[pause+2].Slots[4].Token==token,
            "前提不满足。加载必须命中且无额外总线等待。");
        var trace=new PipeTrace(gap,forward,image,rows,registers,pause,consumer,token,uses);
        Require(gap!=0||Is(rows[pause].Slots[1],"addu")&&rows[pause].Slots[1].Token==uses&&trace.Answer.SequenceEqual(new[]{1,1,1}),
            "紧邻的消费者必须在 ID 被保持，并向 EX 注入气泡。");
        Require(trace.Stalls==(forward?1:2)-(gap==0?0:1)&&trace.Commits==image.Words.Length&&rows.Length==trace.Stalls+4+trace.Commits,
            "检查相邻两条指令的距离，以及流水线的填充和排空。");
        Require(!forward||rows[consumer].ForwardA&&rows[consumer].Slots[4].Token==token,
            "当前没有从 MEM/WB 到 EX 的实际前递证据。");
        pipes[(gap,forward)]=trace;return trace;
    }
    static IEnumerable<(uint,int,uint)> Results(IEnumerable<Beat> b)=>b.Where(s=>s.Retired)
        .Select(s=>(s.Slots[4].Pc,s.Reg>0?s.Reg:0,s.Reg>0?s.Wd:0u));
    public static LabProgram Single(int gap)=>singles[gap];

    // Counterfactual only. Fixed, straight-line demonstration, WB before ID.
    // No UI signal here is offered as a measurement on a modified die.
    static (Beat[],uint[]) WithoutForwarding(Image32 program){
        var words=program.Words;int count=words.Length;
        int[] stage=[0,-1,-1,-1,-1];int fetch=1,clock=1;
        var id=new int[count];id[0]=1;
        var registers=new uint[32];var value=new uint[count];var a=new uint[count];var b=new uint[count];
        var warmed=new Dictionary<uint,uint>();var history=new List<Beat>();
        int Op(int n)=>n<0?-1:(int)(words[n]>>26);
        int Rs(int n)=>(int)(words[n]>>21&31);
        int Rt(int n)=>(int)(words[n]>>16&31);
        int Target(int n)=>Op(n) switch{-1 or 43=>0,0=>(int)(words[n]>>11&31),13 or 9 or 35=>Rt(n),
            _=>throw new InvalidDataException("教学调度遇到本实验范围外的指令。")};
        while(stage.Any(p=>p>=0)&&clock<=32){
            int d=stage[1],e=stage[2],m=stage[3],w=stage[4];
            var slots=stage.Select((n,k)=>n<0?new Slot(k,0,0,false,false,0):
                new Slot(k,program.Lines[n].Pc,words[n],true,true,id[n])).ToArray();
            int dst=Target(w);
            if(dst>0)registers[dst]=value[w];
            bool reads=Op(m)==35;
            bool hit=false;uint loaded=0;
            if(Op(m)==43)warmed[value[m]]=b[m];
            if(reads){
                hit=warmed.TryGetValue(value[m],out loaded);
                Require(hit&&value[m]==32&&loaded==21,"无旁路对照必须使用同一个已预热的字。");
                value[m]=loaded;
            }
            if(e>=0){
                uint immediate=words[e]&65535;
                value[e]=Op(e) switch{13=>a[e]|immediate,35 or 43 or 9=>unchecked(a[e]+(uint)(short)immediate),
                    0 when (words[e]&63)==33=>unchecked(a[e]+b[e]),_=>throw new InvalidDataException("未定义的 EX 运算")};
            }
            bool Need(int wr)=>d>=0&&wr>0&&(wr==Rs(d)||((Op(d) is 43 or 0)&&wr==Rt(d)));
            bool wait=Need(Target(e))||Need(Target(m));
            if(d>=0&&!wait){a[d]=registers[Rs(d)];b[d]=registers[Rt(d)];}
            history.Add(new(clock,stage[0]>=0?slots[0].Pc:program.Lines[^1].Pc+4,slots,wait,
                e<0?0:value[e],e<0?0:a[e],false,reads,hit,loaded,dst,w<0?0:value[w],w>=0));
            stage[4]=m;stage[3]=e;stage[2]=wait?-1:d;
            if(!wait){
                stage[1]=stage[0];stage[0]=fetch<count?fetch++:-1;
                if(stage[0]>=0)id[stage[0]]=clock+1;
            }
            clock++;
        }
        return ([..history],registers);
    }
    internal static CacheTrace Lru(CourseTopic topic,int touch){
        if(topic.Id!=Rank||touch is not (0 or 1))throw new ArgumentOutOfRangeException(nameof(touch));
        if(caches.TryGetValue(touch,out var prior))return prior;
        var run=LabModel.Run(topic,[0,touch,0]);var seq=run.Circuit!.Requests!;
        Require(seq.Select(a=>a.Address).SequenceEqual(new uint[]{0,64,128,192,(uint)touch*64,256}),"本课固定组号 0、块内偏移 0。");
        var cache=Computer.Create(App.ModelFolder,Mode.Cache,run.Circuit.Image);
        cache.SetRequests(seq);
        var rows=new List<Visit>();
        Line[] Snap()=>cache.Ways(0).Select(w=>new Line(w.Index,w.Valid,w.Tag,w.Rank)).ToArray();
        foreach(var op in seq){
            var before=Snap();int set=cache.Set,tag=cache.Tag,way=cache.Way;
            bool hit=cache.Hit;var tick=cache.Tick()!;
            var after=Snap();
            Require(set==0&&tick.Hit==hit&&tick.Way==way&&after[way].Valid&&after[way].Tag==tag&&after[way].Rank==3,
                "请检查地址拆分、命中比较或最近使用秩。");
            rows.Add(new(op.Address,set,tag,way,hit,before,after));
        }
        var change=rows[4];var last=rows[^1];var victim=last.Before[last.Way];
        Require(rows[0].Before.All(w=>!w.Valid)&&rows.Count(q=>q.Hit)==1&&change.Hit&&!last.Hit&&
            change.Before.All(w=>w.Valid)&&change.After.All(w=>change.Before[w.Way].Tag==w.Tag)&&
            last.Before.All(w=>w.Valid)&&last.Before.Select(w=>w.Rank).Order().SequenceEqual(Enumerable.Range(0,4))&&
            victim.Rank==0&&victim.Tag==run.Answer&&last.After[last.Way].Tag==4,"替换项与课上 LRU 排名不一致。");
        return caches[touch]=new(run,[..rows],victim.Start);
    }
}

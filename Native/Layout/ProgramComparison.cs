using ChipLab.Engine;
using System.Text;
using System.Text.Json;
using System.IO.Compression;
using System.Security.Cryptography;

namespace ChipLab.Silicon;

// An input value is captured with its clock index. In particular an IRQ at
// cycle 8 need not interrupt the same instruction on two microarchitectures.
public sealed record ProgramTrial(string Title,Image32 Program,MemoryPath Memory,KeyValuePair<int,ExternalPins>[] Inputs,
    int MaxCommits=1024,int MaxClocks=6144)
{
    public bool SystemCore=>Program.Extended;
    public bool Linked=>Memory==MemoryPath.Linked;
    public bool AbsoluteIRQ=>Inputs.Any(kv=>kv.Value.Irq!=0);
    public string Profile=>SystemCore?"系统核  ·  CP0 / DTLB / Cache":Linked?"基础核  ·  Cache + 4 KiB":"基础核  ·  128 B DM";
    public string Fingerprint=>Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{
        Program.MainCount,Program.HandlerCount,Program.Extended,Program.Words,Program.WaitStates,Program.InterruptAfter,Program.IrqMask,Memory,Inputs
    })));
    public static ProgramTrial Snapshot(Computer c,string title){
        if(c.Isolated)throw new ArgumentException("请先打开 CPU 的汇编程序");
        return new(title,c.Program,c.F.Source.Memory,c.Stimulus.ToArray());
    }
    public bool SameProgram(Computer c)=>!c.Isolated&&c.Extended==SystemCore&&c.F.Source.Memory==Memory&&
        c.Program.MainCount==Program.MainCount&&c.Program.HandlerCount==Program.HandlerCount&&
        c.Program.WaitStates==Program.WaitStates&&c.Program.InterruptAfter==Program.InterruptAfter&&
        c.Program.IrqMask==Program.IrqMask&&c.Program.Words.SequenceEqual(Program.Words);
    public bool Matches(Computer c)=>SameProgram(c)&&c.Stimulus.SequenceEqual(Inputs);
    public void Supply(Computer c){
        if(!SameProgram(c))throw new ArgumentException("程序版本不同");
        foreach(var (time,pins) in Inputs)c.Schedule(time,pins);
    }
}
public sealed record CircuitReading(string Key,string Gds,string Geometry,int Serial,long Samples,long Comparisons,int Stored);
public sealed record TrialRecord(ReplayTrace Cycles,uint[][] Commits,uint[][] Requests,uint[][] Faults,
    uint[] RAM,uint[] CP0,uint[][] Entries,bool Drained,CircuitReading? Physical);
public sealed record TrialIssue(string Kind,int Number,int Column,string Left,string Right,int Single,int Pipeline,string Reason);
public enum TrialMode{Teaching,Board,SoC}

public sealed class ProgramComparison
{
    public ProgramTrial Spec{get;}
    public TrialMode ModeUsed{get;}
    public TrialRecord[] Results{get;}
    public ReplayTrace[] Traces=>Results.Select(v=>v.Cycles).ToArray();
    public ReplayFixture View{get;}
    public bool Exhausted=>Results.All(t=>t.Drained);
    public bool Limited=>!Exhausted;
    public bool HasOracle{get;private set;}
    public bool Complete=>Exhausted&&HasOracle&&Disagreement==null;
    public string Boundary{get;private set;}="";
    public TrialIssue? Disagreement{get;private set;}
    public string Label=>ModeUsed switch{TrialMode.SoC=>"整片布线后网表",TrialMode.Board=>"分片布线后网表",_=>"课程门电路"};
    public static ProgramComparison Run(ProgramTrial input,string folder,string silicon,TrialMode mode=TrialMode.Teaching,
            CancellationToken stop=default,Action<string>? report=null){
        if(mode==TrialMode.SoC&&!input.SystemCore)throw new ArgumentException("只有系统版有整片合并网表");
        TrialRecord Test(Mode how){
            stop.ThrowIfCancellationRequested();
            var tag=how==Mode.Single?"单周期":"流水线";
            report?.Invoke(tag+"    ·    建立隔离副本");
            var c=Computer.Create(folder,how,input.Program,input.Memory,input.SystemCore);
            input.Supply(c);
            if(mode!=TrialMode.Teaching){
                report?.Invoke(tag+"    ·    连接时钟并从串行口装入程序");
                c.Attach(new ClockBoard(c.F,mode==TrialMode.SoC,key=>{
                    stop.ThrowIfCancellationRequested();
                    return new Die(Path.Combine(silicon,key+".die.gz"));
                }));
            }
            return Observe(c,input,stop,n=>report?.Invoke($"{tag}    ·    第 {n:N0} 拍"));
        }
        var single=Test(Mode.Single);
        var pipe=Test(Mode.Pipeline);
        stop.ThrowIfCancellationRequested();
        return new(input,single,pipe,mode);
    }
    // Exercise the interactive collector without rebuilding either machine.
    // This overload only accepts isolated test machines, not a live session.
    public static ProgramComparison Verify(ProgramTrial spec,Computer a,Computer b){
        if(a.Mode!=Mode.Single||b.Mode!=Mode.Pipeline||a.Hardware!=null||b.Hardware!=null)
            throw new ArgumentException("expected separate teaching cores");
        TrialRecord Test(Computer c){
            c.Load(spec.Program);spec.Supply(c);return Observe(c,spec,default,null);
        }
        return new(spec,Test(a),Test(b),TrialMode.Teaching);
    }

    static TrialRecord Observe(Computer c,ProgramTrial spec,CancellationToken stop,Action<int>? progress){
        if(!spec.Matches(c)||c.Cycle!=1||spec.MaxClocks is <1 or >25000||spec.MaxCommits is <1 or >10000)
            throw new ArgumentException("双核对照的输入或长度不符");
        var f=c.F;
        var places=new Dictionary<int,IssueSpot>();
        var written=new List<uint[]>();var faults=new List<uint[]>();var requests=new List<uint[]>();
        var commits=new List<CommitSpot>();var traps=new List<int>();var data=new List<int>();var ticks=new List<ReplayBeat>();
        int held=0,stalls=0,flush=0;
        uint S(string code)=>c.Extended?f.Sys(code):0;
        uint mask=c.Linked?0xffcu:0x7cu;
        while(!c.End&&c.Cycle<=spec.MaxClocks&&commits.Count<spec.MaxCommits){
            stop.ThrowIfCancellationRequested();
            var issue=c.Slots[3];var wb=c.Slots[4];int cycle=c.Cycle;
            if(cycle==1||cycle%64==0)progress?.Invoke(cycle);
            if(c.Held)held++;else if(c.Stall)stalls++;
            if(c.Flush)flush++;
            var access=c.Memory;uint va=c.Extended?S("vaddr"):access.Address,pa=access.Address&mask;
            if(issue.InProgram&&issue.Token!=0&&!c.Held)
                places[issue.Token]=new(cycle,issue.Pc,issue.Ir,S("entry_hi"),S("tlb_set"),S("tlb_target"),
                    S("tlb_lru"),va,pa,c.Linked&&c.Hit,S("tlb_hit")!=0);
            if(access.Active){
                requests.Add([access.Writing?1u:0u,va,pa,access.Writing?access.Data:c.CurrentData,c.Linked&&c.Hit?1u:0u]);data.Add(cycle);
            }
            var t=c.Tick()!;var action=t.SystemEvent.GetValueOrDefault();
            ticks.Add(new(cycle,t.Slots.Select(s=>s.Token).ToArray(),t.Committed?commits.Count:-1,
                action.Held,t.Stalled,t.Flushed||action.Redirect,action.Interrupt||action.Exception,
                t.HasMemory,c.Linked&&t.Hit,issue.Ir,issue.Pc,t.Slots[0].Pc));
            if(t.Committed){
                if(!places.TryGetValue(wb.Token,out var at)||wb.Pc!=at.Pc||wb.Ir!=at.Word)
                    throw new InvalidDataException($"{c.Mode} C{cycle} 的 MEM 和 WB 没有同一指令标识");
                uint[] row=new uint[34];row[0]=wb.Pc;row[1]=wb.Ir;
                for(int j=0;j<32;j++)row[j+2]=f.Gpr(j);
                written.Add(row);commits.Add(new(cycle,wb.Token,at,t.WriteReg,t.WriteData));
            }
            if(action.Interrupt||action.Exception){
                traps.Add(cycle);
                faults.Add([S("exc_code"),action.Interrupt?S("epc"):action.Pc,S("epc"),f.Pc,S("badvaddr")]);
            }
        }
        var transcript=new ReplayTrace(commits.ToArray(),traps.ToArray(),data.ToArray(),held,stalls,flush,ticks.ToArray());
        var ram=new uint[c.Linked?1024:32];
        for(int j=0;j<ram.Length;j++)ram[j]=f.RamWord((uint)j*4);
        uint[] cp=c.Extended?[S("index"),S("entry_lo"),S("badvaddr"),S("entry_hi"),S("status"),S("cause"),S("epc"),
            ..Enumerable.Range(0,4).Select(j=>(uint)f.Values[f.SystemBus!["tlb_lru"][j]])]:[];
        var tlb=new List<uint[]>();
        if(c.Extended)for(int j=0;j<8;j++){
            var slot=f.SystemBus!["slot"+j];
            tlb.Add([f.Values[slot[39]],f.Word(slot[..32]),f.Word(slot[32..35])|(f.Word(slot[35..39])<<8)]);
        }
        CircuitReading? circuit=null;
        if(c.Hardware is ClockBoard board){
            var pc=board.Processor!;
            if(board.Ticks!=ticks.Count||board.Ticks>0&&board.Samples==0)throw new InvalidDataException("硬件时钟采样计数不符");
            circuit=new(pc.Die.Key,pc.Die.Report.Gds,pc.Die.Hash,pc.SerialPulses,board.Samples,board.Comparisons,board.OnCount);
        }
        return new(transcript,written.ToArray(),requests.ToArray(),faults.ToArray(),ram,cp,tlb.ToArray(),c.End,circuit);
    }

    ProgramComparison(ProgramTrial spec,TrialRecord sc,TrialRecord pipe,TrialMode mode){
        Spec=spec;Results=[sc,pipe];ModeUsed=mode;
        var p=spec.Program;
        View=new(-1,spec.Title,p.WaitStates,p.InterruptAfter,p.IrqMask,0,
            p.Lines.Take(p.MainCount).Select(l=>l.Word).ToArray(),p.Lines.Skip(p.MainCount).Select(l=>l.Word).ToArray(),
            Results.Select(r=>r.Cycles.Timing.Length).ToArray(),sc.Commits,sc.Faults,sc.Requests,sc.RAM,sc.CP0,sc.Entries);
        static string H(uint v)=>"0x"+v.ToString("X8");
        if(spec.AbsoluteIRQ)Boundary="外部 IRQ 按绝对时钟输入，可能落在两个核的不同提交边界。本次直接比较时序电路，未用指令解释器判定中断时机。";
        if(Limited)Boundary+="已达到本次执行上限。只检查共同提交前缀，不判定最终内存或完成状态。";
        void Rows(string name,uint[][] x,uint[][] y,Func<TrialRecord,int[]> clocks,string[] fields,bool reference=false){
            if(Disagreement!=null)return;
            int[] left=clocks(sc),right=clocks(pipe);
            void Mismatch(int nr,int col,string a,string b){
                string desc=(reference?"独立指令解释器与单周期":"单周期与流水线")+"的"+name+"不同";
                if(col>=0)desc+="    ·    "+(name=="主存"?"地址 "+Asm.Hex((uint)col*4,3):col<fields.Length?fields[col]:Asm.R(col-2));
                Disagreement=new(name,nr+1,col,a,b,nr<left.Length?left[nr]:sc.Cycles.Timing.Length,
                    nr<right.Length?right[nr]:pipe.Cycles.Timing.Length,desc);
            }
            int common=Math.Min(x.Length,y.Length);
            for(int j=0;j<common;j++){
                if(x[j].Length!=y[j].Length)throw new InvalidDataException("对照记录位宽不符");
                for(int k=0;k<x[j].Length;k++)if(x[j][k]!=y[j][k]){
                    Mismatch(j,k,H(x[j][k]),H(y[j][k]));return;
                }
            }
            if(x.Length!=y.Length&&!Limited)Mismatch(common,-1,x.Length+" 条",y.Length+" 条");
        }
        static int[] Comm(TrialRecord s)=>s.Cycles.Commits.Select(e=>e.Cycle).ToArray();
        static int[] Access(TrialRecord s)=>s.Cycles.Accesses;
        static int[] Fault(TrialRecord s)=>s.Cycles.Faults;
        static int[] Final(TrialRecord s)=>[];
        string[] gpr=["PC","指令字"],bus=["写使能","VA","PA","数据","命中"],exc=["异常码","出错位置","EPC","入口","BadVAddr"];
        string[] regs=["Index","EntryLo","BadVAddr","EntryHi","Status","Cause","EPC","LRU 0","LRU 1","LRU 2","LRU 3"],entry=["存在位","EntryHi","EntryLo"];
        Rows("提交",sc.Commits,pipe.Commits,Comm,gpr);
        if(Exhausted){
            Rows("异常与中断",sc.Faults,pipe.Faults,Fault,exc);
            Rows("访存",sc.Requests,pipe.Requests,Access,bus);
            Rows("主存",[sc.RAM],[pipe.RAM],Final,[]);
            Rows("CP0",[sc.CP0],[pipe.CP0],Final,regs);
            Rows("TLB",sc.Entries,pipe.Entries,Final,entry);
        }
        if(spec.AbsoluteIRQ||Disagreement!=null)return;
        var oracle=new InstructionReference(p,spec.Memory,spec.MaxClocks+1);
        if(oracle.Unknown){Boundary+="基础核遇到未定义编码，仅对比两套电路实际结果。";return;}
        if(oracle.Limited&&Exhausted){Boundary+="指令解释器未在限定步数内结束。";return;}
        uint[][] written=oracle.Log.Select(e=>(uint[])[e.Pc,e.Word,..e.Gpr]).ToArray();
        Rows("提交",written,sc.Commits,Comm,gpr,true);
        if(Limited)return;
        var hits=new List<uint>[]{[],[],[],[]};
        uint[] RefAccess(InstructionReference.Access ev){
            uint line=ev.Physical>>4;var ways=hits[line&3];
            bool hit=ways.Remove(line);
            if(ways.Count==4)ways.RemoveAt(0);
            ways.Add(line);
            return [ev.Write?1u:0u,ev.Virtual,ev.Physical,ev.Data,spec.Linked&&hit?1u:0u];
        }
        Rows("异常与中断",oracle.Traps.Select(e=>(uint[])[(uint)e.Code,e.Pc,e.Return,e.Vector,e.Bad]).ToArray(),sc.Faults,Fault,exc,true);
        Rows("访存",oracle.Bus.Select(RefAccess).ToArray(),sc.Requests,Access,bus,true);
        Rows("主存",[oracle.Ram[..sc.RAM.Length]],[sc.RAM],Final,[],true);
        if(p.Extended){
            uint[] cp=[oracle.Index,oracle.Lo,oracle.Bad,oracle.Hi,oracle.Status,oracle.Cause,oracle.Epc,..oracle.Victim.Select(i=>(uint)i)];
            Rows("CP0",[cp],[sc.CP0],Final,regs,true);
            var pages=oracle.Entries.Select(e=>e==null?new uint[3]:[1u,e.Hi,e.Lo]).ToArray();
            Rows("TLB",pages,sc.Entries,Final,entry,true);
        }
        HasOracle=true;
    }
    public void Export(Stream destination){
        using var archive=new ZipArchive(destination,ZipArchiveMode.Create,true);
        void Add(string name,byte[] data){var e=archive.CreateEntry(name);using var target=e.Open();target.Write(data);}
        static byte[] JSON<T>(T value)=>JsonSerializer.SerializeToUtf8Bytes(value,new JsonSerializerOptions{WriteIndented=true});
        Add("program.asm",Encoding.UTF8.GetBytes(Spec.Program.Source));
        Add("program.hex",Encoding.ASCII.GetBytes(Spec.Program.LogisimImage));
        Add("comparison.json",JSON(new{Spec,Spec.Fingerprint,Complete,Exhausted,HasOracle,Boundary,Disagreement,mode=Label,View.Clocks}));
        for(int k=0;k<2;k++){
            string label=k==0?"sc":"pipe";var r=Results[k];
            Add(label+".json",JSON(r));
            var csv=new StringBuilder();
            csv.AppendLine("retirement,issue_cycle,commit_cycle,token,pc,word,"+string.Join(',',Enumerable.Range(0,32).Select(n=>"r"+n)));
            for(int j=0;j<r.Commits.Length;j++){
                var t=r.Cycles.Commits[j];
                csv.AppendLine($"{j+1},{t.Issue.Cycle},{t.Cycle},{t.Token},"+string.Join(',',r.Commits[j].Select(v=>"0x"+v.ToString("X8"))));
            }
            Add(label+".csv",Encoding.UTF8.GetBytes(csv.ToString()));
        }
    }
}

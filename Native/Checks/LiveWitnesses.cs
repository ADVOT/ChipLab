using ChipLab.Engine;
using ChipLab.Silicon;
using System.Text.Json;
using System.Numerics;
using System.Security.Cryptography;

static partial class SiliconChecks
{
    static IEnumerable<GateTrial> Workloads(string id,ReplayFixture[] deck){
        if(id is "cache" or "bank"){
            yield return new("四路冲突与替换",Queue:Computer.ExampleTrace);
            var sequence=new List<Request>();
            foreach(uint pattern in new uint[]{0xffffffff,0}){
                for(uint addr=0;addr<4096;addr+=4){
                    sequence.Add(new(false,true,addr,pattern));
                    sequence.Add(new(true,false,addr,0));
                }
            }
            yield return new("逐字写入全一、清零并读回",Queue:sequence.ToArray());
            var random=new Random(203416);
            var lines=new List<Request>();
            for(int j=0;j<512;j++){
                uint addr=4*(uint)random.Next(1024);
                lines.Add(new(false,true,addr,(uint)random.NextInt64(1L<<32)));
                lines.Add(new(true,false,addr,0));
            }
            yield return new("随机地址写入与回读",Queue:lines.ToArray());
            yield break;
        }
        foreach(var demo in Asm.Demos)yield return new(demo.Title,demo.Source);
        foreach(int value in new[]{-1,0x5555,-21846}){
            string source=string.Join("\n",Enumerable.Range(1,31).Select(i=>$"addiu ${i}, $zero, {value}"));
            yield return new($"写遍 31 个通用寄存器  /  {value}",source);
        }
        // Zero, ones, checkerboard patterns through both read ports, including
        // the register numbers seldom touched by the classroom programs.
        for(int chunk=0;chunk<4;chunk++){
            List<string> body=[];
            for(int j=0;j<8;j++){
                int k=chunk*8+j;
                body.Add($"addiu ${k}, $zero, -1");
                body.Add($"addu ${k}, ${k}, $zero");
                body.Add($"subu ${k}, $zero, ${k}");
                body.Add($"addu $zero, ${k}, ${k}");
            }
            yield return new($"逐端口回读 R{chunk*8} 至 R{chunk*8+7}",string.Join("\n",body));
        }
        for(int chunk=0;chunk<4;chunk++){
            List<string> body=[];
            for(int j=0;j<8;j++){
                int k=chunk*8+j;
                body.Add($"addiu ${k}, $zero, -1");
                body.Add($"addu $zero, ${k}, ${k}");
                body.Add($"subu $zero, ${k}, ${k}");
                body.Add($"addu ${k}, $zero, $zero");
            }
            yield return new($"双读同址与写零 R{chunk*8} 至 R{chunk*8+7}",string.Join("\n",body));
        }
        if(id is "corex" or "pipex" or "mx1" or "mx5")
            foreach(var r in deck)yield return new($"#{r.Id:D3} · {r.Caption}",Fixture:r.Id);
        if(id is "mx1" or "mx5" or "cpu" or "pipe" or "corex" or "pipex"){
            // Keep each jump cheap in the desktop inspector. Each program
            // covers 128 words. An excluded zero register always reads zero.
            bool full=id is "mx1" or "mx5";
            for(int j=0;j<(full?8:1);j++)
                yield return new($"读写主存 0x{j*512:X3} 至 0x{j*512+508:X3}",
                    $"addiu $t0, $zero, {j*512}\naddiu $t1, $zero, {j*512+512}\naddiu $t2, $zero, -1\n"+
                    "sweep: sw $t2, 0($t0)\nlw $t3, 0($t0)\naddiu $t0, $t0, 4\nbne $t0, $t1, sweep");
        }
    }
    // Exercise both physical memory paths. Do not reuse a snapshot from a
    // different wiring profile when replaying the same CPU placement.
    static IEnumerable<GateTrial> AdditionalTrials(string id){
        if(id is "adder" or "alu" or "grf" or "cache" or "bank")yield break;
        bool core=id is "cpu" or "pipe";
        // Targets outside the loaded program exercise real PC bits on the
        // final cycle. The machine stops when the last instruction retires.
        foreach(uint dest in new uint[]{0xfffffffc,0x7ffffffc,0xaaaaaaa8,0x55555554,0xfffffff4,0x0003fffc}){
            yield return new($"间接跳转边界 · {dest:X8}",
                $"lui $31, {dest>>16}\nori $31, $31, {dest&65535}\njalr $30, $31");
        }
        yield return new("J 型最高字地址","jal 0x0ffffffc");
        yield return new("相对分支 · 正向极限","beq $zero, $zero, 32767");
        yield return new("相对分支 · 负向极限","beq $zero, $zero, -32768");
        for(int page=0;page<4;page++){
            var lines=new List<string>();
            for(int k=0;k<8;k++){
                int reg=8*page+k;
                lines.Add($"addiu ${reg}, $zero, -1");
                lines.Add($"addu ${reg}, ${reg}, ${reg}");
                lines.Add($"addiu ${reg}, ${reg}, -1");
                lines.Add($"bne ${reg}, $zero, 0");
            }
            yield return new($"旁路同时命中 · R{page*8} 至 R{page*8+7}",string.Join('\n',lines));
        }
        if(!core){
            // Exercise the data fields of all eight entries using explicit
            // indexes, then probe and read back before overwriting the slot.
            foreach(int index in Enumerable.Range(0,8)){
                uint hi=0xfffffcffu|((uint)(index&3)<<8);
                yield return new($"TLB 逐项写入与读回 · 路 {index>>2} 组 {index&3}",
                    $"addiu $8, $zero, {index}\nmtc0 $8, Index\nlui $9, 0xffff\nori $9, $9, {hi&65535}\n"+
                    "mtc0 $9, EntryHi\nori $10, $zero, 0xf07\nmtc0 $10, EntryLo\ntlbwi\n"+
                    "tlbp\nmfc0 $11, Index\ntlbr\nmfc0 $12, EntryHi\nmfc0 $13, EntryLo\n"+
                    "mtc0 $zero, EntryHi\nmtc0 $zero, EntryLo\ntlbwi\n"+
                    "mtc0 $9, EPC\nmfc0 $14, EPC\nmtc0 $zero, EPC");
            }
            yield return new("CP0 屏蔽位 · 全部中断源",
                ".irq 3, IP2, IP3, IP4, IP5, IP6, IP7\nori $8, $zero, 0xfc01\nmtc0 $8, Status\n"+
                "mfc0 $9, Status\naddiu $10, $zero, 1\naddiu $11, $zero, -1\n.kernel\nmfc0 $26, Cause\nmfc0 $27, EPC\neret");
            yield return new("DTLB 高位虚拟地址 · 未命中并保存 BadVAddr",
                "lui $8, 1\nori $8, $8, 0xfc01\nmtc0 $8, Status\naddiu $9, $zero, -4\nlw $10, 0($9)\n"+
                ".kernel\nmfc0 $26, BadVAddr\nmfc0 $27, EPC\naddiu $27, $27, 4\nmtc0 $27, EPC\neret");
        }else{
            foreach(string pattern in new[]{"-1","0x5555","-21846"})
                yield return new("原版 DM · 32 字写入再读回 "+pattern,
                    $"addiu $8, $zero, 0\naddiu $9, $zero, 128\naddiu $10, $zero, {pattern}\n"+
                    "store: sw $10, 0($8)\naddiu $8, $8, 4\nbne $8, $9, store\n"+
                    "addiu $8, $zero, 0\ncheck: lw $11, 0($8)\naddiu $8, $8, 4\nbne $8, $9, check\n"+
                    "addiu $8, $zero, 0\nclear: sw $zero, 0($8)\naddiu $8, $8, 4\nbne $8, $9, clear",
                    Original:true);
        }
    }
    public static void RecordActive(string folder,string[] keys){
        var deck=ReplayFixture.Read("Evidence");
        static string Hash(string file){using var f=File.OpenRead(file);return Convert.ToHexStringLower(SHA256.HashData(f));}
        foreach(var id in keys){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var mode=id switch{"pipe" or "pipex" or "mx5"=>Mode.Pipeline,"cache" or "bank"=>Mode.Cache,_=>Mode.Single};
            bool system=id is "corex" or "pipex" or "mx1" or "mx5";
            var workload=Workloads(id,deck).Concat(AdditionalTrials(id)).Concat(PinStand.Fixtures(id)).ToArray();
            var c=Computer.Create(folder,mode,system?Asm.CompileSystem("nop"):Asm.Compile("nop"),MemoryPath.Linked,system);
            var chips=new Dictionary<string,Die>();
            Die Open(string k)=>chips.TryGetValue(k,out var loaded)?loaded:chips[k]=new Die("Silicon/"+k+".die.gz");
            var die=Open(id);
            var wired=new Hardwired(die);
            int[] offsets=ActivationBook.Offsets(die);
            int[] first=new int[offsets[^1]],seen=new int[die.Chips.Length],possible=new int[seen.Length];
            int n=0,vectors=0;
            int[] active=new int[die.Chips.Length];
            int[] counts=new int[workload.Length];
            long frames=0;int total=0;
            for(int i=0;i<seen.Length;i++){
                if(offsets[i]==offsets[i+1])continue;
                if((possible[i]=ActivationBook.AllowedMask(die.Chips[i],wired))==0)throw new InvalidDataException("conflicting fixed inputs");
                active[n++]=i;
            }
            var cut=id is "adder" or "alu" or "grf";
            ClockBoard? board=cut?null:new ClockBoard(c.F,id is "mx1" or "mx5",Open);
            if(board!=null)c.Attach(board);
            var socket=board?.Placed(id,0);
            var layout=socket?.Map??new PhysicalState(die,c.F);
            var linked=c;var linkMap=layout;
            Computer? original=null;PhysicalState? originalMap=null;
            void Record(int test,int edge,byte[]? bench=null){
                if(edge>131071)throw new InvalidDataException("clock address");
                if(bench==null&&socket==null)layout.Compute();
                var levels=bench??socket?.Chip.V??layout.Signals;
                int stamp=new GateMoment(test,edge).Encode();
                int remaining=0;
                // Saturated truth tables no longer need sampling. The mask is
                // local and conservative, with no reachability assumptions.
                for(int k=0;k<n;k++){
                    int j=active[k],row=die.Chips[j].Vector(levels),bit=1<<row;
                    if((possible[j]&bit)==0)throw new InvalidDataException("sample violates structural constants "+die.Chips[j].Name);
                    if((seen[j]&bit)==0){first[offsets[j]+row]=stamp;vectors++;seen[j]|=bit;}
                    if(seen[j]!=possible[j])active[remaining++]=j;
                }
                n=remaining;frames++;
            }
            int[]? functional=null;
            int regularVectors=0;
            foreach(var (test,trial) in workload.Index()){
                if(trial.Bench>=0){
                    if(functional==null){functional=(int[])seen.Clone();regularVectors=vectors;}
                    var stand=new PinStand(die,trial.Bench);
                    for(int e=0;e<=2*stand.Clocks;e++){stand.Seek(e);Record(test,e,stand.Levels);}
                    counts[test]=stand.Clocks;total+=stand.Clocks;
                    continue;
                }
                if(trial.Original&&c.Linked){
                    if(system||cut||mode==Mode.Cache)throw new InvalidDataException("DM path");
                    original=c=Computer.Create(folder,mode,Asm.Compile("nop"),MemoryPath.Original);
                    board=new ClockBoard(c.F,false,Open);c.Attach(board);
                    socket=board.Placed(id,0)!;originalMap=layout=socket.Map;
                }
                trial.Load(c,deck);
                Record(test,0);
                while(!c.End){
                    int t=c.Cycle;
                    if(t>4096)throw new InvalidDataException("runaway "+trial.Name);
                    var mem=c.Memory;
                    c.EdgeStep();Record(test,2*t-1);
                    if(!c.F.High||!c.EdgeStep()||c.F.High)throw new InvalidDataException("edges");
                    Record(test,2*t);
                    if(c.Isolated&&test>=1&&mem.Reading&&c.History[^1].Value!=trial.Queue![t-2].Data)throw new InvalidDataException("memory sweep readback");
                }
                counts[test]=c.History.Count;total+=counts[test];
                if(trial.Fixture>=0&&counts[test]!=deck[trial.Fixture].Clocks[c.Piped?1:0])throw new InvalidDataException("program ID");
                if(trial.Name.StartsWith("读写主存")&&(c.F.Gpr(11)!=uint.MaxValue||c.F.Gpr(8)!=c.F.Gpr(9)))throw new InvalidDataException("DRAM sweep");
                if(trial.Original){
                    var reads=c.History.Where(t=>t.Mem.Reading).ToArray();
                    var writes=c.History.Where(t=>t.Mem.Writing).ToArray();
                    var order=Enumerable.Range(0,32).Select(j=>(uint)j*4).ToArray();
                    uint value=c.F.Gpr(10);
                    if(!reads.Select(t=>t.Mem.Address).SequenceEqual(order)||reads.Any(t=>t.Value!=value)||
                        !writes.Select(t=>t.Mem.Address).SequenceEqual(order.Concat(order))||
                        writes.Take(32).Any(t=>t.Mem.Data!=value)||writes.Skip(32).Any(t=>t.Mem.Data!=0)||
                        c.F.Dm!.Rows.Any(row=>c.F.Word(row)!=0)||c.F.Gpr(11)!=value)
                        throw new InvalidDataException("DM walk "+trial.Name+" writes="+writes.Length+" reads="+reads.Length);
                }
                if(trial.Name.StartsWith("TLB 逐项")&&(c.F.Gpr(11)!=c.F.Gpr(8)||c.F.Gpr(12)!=c.F.Gpr(9)||c.F.Gpr(13)!=0xf07||c.F.Gpr(14)!=c.F.Gpr(9)))
                    throw new InvalidDataException($"TLB readback {c.F.Gpr(11):X} {c.F.Gpr(12):X} {c.F.Gpr(13):X} {c.F.Gpr(14):X}");
                if(trial.Name.StartsWith("DTLB 高位")&&c.F.Gpr(26)!=0xfffffffc)throw new InvalidDataException("BadVAddr readback");
                if((test+1)%50==0)Console.WriteLine($"{id}: {test+1}/{workload.Length} · {vectors} distinct local states, {timer.Elapsed.TotalSeconds:N1}s");
            }
            int both=0,constant=0,unknown=0,inProgram=0;
            foreach(var cell in die.Chips){
                var m=cell.M;int i=cell.Index;
                foreach(var t in m.Mos){
                    int on=ActivationBook.OnMask(m,t);
                    if((functional![i]&on)!=0&&(functional[i]&~on)!=0)inProgram++;
                    if((seen[i]&on)!=0&&(seen[i]&~on)!=0)both++;
                    else if((possible[i]&on)==0||(possible[i]&~on)==0)constant++;
                    else unknown++;
                }
            }
            if(both+constant+unknown!=die.Report.Transistors||frames!=workload.Length+total*2L||seen.Sum(r=>(long)BitOperations.PopCount((uint)r))!=vectors)
                throw new InvalidDataException("coverage totals");
            var meta=new Exposure(die.Report.Gds,die.Hash,id,system?Hash("Evidence/replays.gz"):"",mode,system,!cut,
                workload,counts,both,constant,unknown,vectors,frames,inProgram,vectors-regularVectors);
            string name=$"Evidence/{id}.live";
            ActivationBook.Save(name+".gz",meta,first);
            var paths=Directory.GetFiles("Engine","*.cs").Select(s=>s.Replace('\\','/'))
                .Concat(new[]{"Layout/ActivationBook.cs","Layout/PinStand.cs","Checks/LiveWitnesses.cs","Layout/Hardwired.cs","Layout/ClockDie.cs",
                  "Layout/ClockBoard.cs","Layout/PhysicalState.cs","Layout/Die.cs","Layout/Blueprint.cs","Layout/Replay.cs",
                  "Models/cpu.json","Models/pipe.json","Models/lru.json"})
                .Concat(chips.Keys.Select(k=>"Silicon/"+k+".die.gz"));
            var sha=Hash(name+".gz");
            File.WriteAllText(name+".json",JsonSerializer.Serialize(new{result="CHECKING",sha}));
            var book=new ActivationBook(die,"Evidence",sha);
            // Re-run every distinct address, independently of the routed clock.
            // Never inject a saved gate value. One vector covers all G, D, S
            // and B nodes at once as defined by the switch-level master.
            linked.Attach(null);original?.Attach(null);
            int examples=0,distinct=0;
            int loadedCase=-1;
            PinStand? verify=null;
            foreach(var group in book.Addresses().GroupBy(x=>x.Stamp).OrderBy(v=>v.Key)){
                var where=GateMoment.Decode(group.Key);var trial=workload[where.Case];
                if(loadedCase!=where.Case){
                    loadedCase=where.Case;
                    verify=trial.Bench<0?null:new PinStand(die,trial.Bench,true);
                    if(verify==null){
                        c=trial.Original?original!:linked;
                        layout=trial.Original?originalMap!:linkMap;
                        trial.Load(c,deck);
                    }
                }
                byte[] levels;
                if(verify!=null){
                    verify.Seek(where.Edge);levels=verify.Levels;
                }else{
                    ActivationBook.Seek(c,where);layout.Compute();levels=layout.Signals;
                }
                foreach(var point in group){
                    var cell=die.Chips[point.Cell];
                    if(cell.Vector(levels)!=point.Vector)
                        throw new InvalidDataException($"重新执行 {trial.Name} E{where.Edge} {cell.Name} 预期输入 {point.Vector} 实际 {cell.Vector(levels)}");
                    examples++;
                }
                distinct++;
            }
            if(examples!=vectors)throw new InvalidDataException("未全部复演");
            File.WriteAllText(name+".json",JsonSerializer.Serialize(new{
                key=id,result="PASS",gds=meta.Gds,sha,both,constant,unknown,vectors,frames,programs=counts.Length,
                board=!cut,clocks=total,files=paths.ToDictionary(p=>p,Hash),deck=meta.Suite,examples,distinct,inProgram,benchVectors=meta.BenchVectors}));
            Console.WriteLine($"PASS {id} {frames} stable samples / {vectors} distinct vectors, {both} toggled {constant} constrained {unknown} unconfirmed, {examples} replayed. {inProgram} both without pin fixtures.");
        }
    }
}

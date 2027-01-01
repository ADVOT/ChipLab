using ChipLab.Engine;
using System.Text;
using System.Text.Json;

static partial class Integrated
{
    public static List<(string Title,Image32 Image)> ExtendedCases(){
        var list=Asm.SystemDemos.Select(d=>(d.Title,Image:Asm.CompileSystem(d.Source))).ToList();
        void Add(string title,string source)=>list.Add((title,Asm.CompileSystem(source)));
        const string handler="""
            .kernel
            mfc0 $k0, Cause
            mfc0 $k1, EPC
            addiu $s0, $s0, 1
            eret
            """;
        const string skip="""
            .kernel
            mfc0 $k0, Cause
            mfc0 $k1, EPC
            addiu $k1, $k1, 4
            mtc0 $k1, EPC
            eret
            """;
        Add("IRQ-before-store",".irq 1, IP3\n.wait 3\nli $t0,15\nsw $t0,16($zero)\nlw $v0,16($zero)\n"+handler);
        Add("IRQ-after-store",".irq 2, IP6\n.wait 2\nli $t0,95\nsw $t0,16($zero)\nlw $v0,16($zero)\n"+handler);
        Add("IRQ-after-load",".irq 3, IP7\n.wait 1\nli $t0,24\nsw $t0,12($zero)\nlw $v0,12($zero)\nadd $t1,$v0,$v0\n"+handler);
        Add("IRQ-masked-two-lines",".irq 2, IP2, IP7\nli $t0,0xfc00\nmtc0 $t0,Status\nmfc0 $t1,Cause\nori $t0,$t0,1\nmtc0 $t0,Status\nli $s3,10\nli $s4,11\n"+handler);
        Add("IRQ-mtc0-load-forward",".wait 1\nli $t0,0x1234\nsw $t0,0($zero)\nlw $v0,0($zero)\nmtc0 $v0,EPC\nmfc0 $k1,EPC\nmfc0 $k0,PRId");
        Add("signed-ov",".wait 2\nlui $t0,0x8000\nli $t1,1\nsub $s0,$t0,$t1\naddi $s1,$t0,-1\nadd $v0,$t0,$t1\n"+skip);
        Add("fetch-adel","li $t0,0x3003\njr $t0\nli $s0,9\n.kernel\nmfc0 $k0,BadVAddr\nli $k1,0x3008\nmtc0 $k1,EPC\neret");
        Add("IRQ-vs-young-fault",".irq 1, IP5\nli $t1,3\nsw $t1,1($zero)\nli $v0,11\n.kernel\nmfc0 $k0,Cause\nli $k1,0x2000\nbeq $k0,$k1,resume\nmfc0 $k1,EPC\naddiu $k1,$k1,4\nmtc0 $k1,EPC\nresume: eret");
        Add("IRQ-at-jal",".irq 1, IP6\njal f\nli $t2,2\nj tail\nf: addiu $t3,$ra,4\njr $ra\ntail: addu $v0,$t2,$t3\n"+handler);
        Add("IRQ-at-branch-load",".irq 4, IP4\n.wait 3\nli $t0,5\nsw $t0,0($zero)\nlw $t1,0($zero)\nbeq $t1,$t0,yes\nsw $zero,0($zero)\nyes: lw $s1,0($zero)\n"+handler);
        const string setup="li $t0,0x2101\nmtc0 $t0,EntryHi\nli $s0,5\nmtc0 $s0,Index\n";
        const string enable="mtc0 $s1,EntryLo\ntlbwi\nlui $t1,1\nmtc0 $t1,Status\n";
        Add("TLB-Index-Mod",setup+"li $s1,0x0a02\n"+enable+"lw $t4,0x2100($zero)\nsw $t0,0x2100($zero)\ntlbp\nmfc0 $s2,Index\ntlbr\nmfc0 $s3,EntryLo\n"+skip);
        Add("TLB-Invalid",setup+"li $s1,0x0d04\n"+enable+"lw $t4,0x2100($zero)\nsw $t0,0x2100($zero)\n"+skip);
        Add("TLB-ASID",setup+"li $s1,0x0b06\n"+enable+"li $t0,0x2102\nmtc0 $t0,EntryHi\ntlbp\nmfc0 $t2,Index\nlw $t4,0x2100($zero)\n"+skip);
        Add("TLB-global",setup+"li $s1,0x0b07\n"+enable+"li $t0,0x2102\nmtc0 $t0,EntryHi\nsw $t0,0x2100($zero)\ntlbp\nmfc0 $t2,Index\nlw $t4,0x2100($zero)\n"+skip);
        Add("TLB-address-priority","lui $t0,1\nmtc0 $t0,Status\nlw $t2,0x1003($zero)\nsw $t0,0x1002($zero)\n"+skip);
        Add("nested-EXL","li $s0,1\nsyscall\nli $v0,44\n.kernel\nbeq $s0,$zero,return\nli $s0,0\nbreak\nreturn: mfc0 $k0,EPC\naddiu $k0,$k0,4\nmtc0 $k0,EPC\neret");
        foreach(var (title,image) in Cases())if(title!="unaligned-jr")
            Add("base-"+title,".wait "+(list.Count%4)+"\n"+image.Source);
        return list;
    }
    public static void Privileged(string folder,bool trace){
        var tests=ExtendedCases();
        var systems=new[]{Mode.Single,Mode.Pipeline}.Select(m=>Computer.Create(folder,m,tests[0].Image,extended:true)).ToArray();
        var evidence=systems.Select(c=>new ChannelEvidence(c.F)).ToArray();
        var addresses=new HashSet<uint>();
        var commits=new List<string>();var summary=new List<object>();var vectors=new StringBuilder();
        int[] allCycles=[0,0];int allFaults=0,allBus=0;
        foreach(var (id,(title,program)) in tests.Index()){
            var reference=new SystemOracle(program);
            int[] cycles=[0,0];var lines=new StringBuilder();
            foreach(var (num,c) in systems.Index()){
                c.Load(program);var f=c.F;var init=f.Values.ToArray();
                int na=0,nf=0,holds=0,flushes=0;
                uint S(string n)=>f.Sys(n);
                string sample=$"{title}/{c.Mode}";
                while(!c.End){
                    string tag=$"{sample}/cycle{c.Cycle}";
                    if(c.Cycle>550)throw new InvalidDataException(tag+" failed to drain");
                    var wb=c.Slots[4];var mem=c.Memory;int already=c.Retired;
                    evidence[num].Observe(f);
                    if(trace)Console.WriteLine($"{tag} fetch {f.Pc:X8} {Asm.Disassemble(f.Instruction,f.Pc,true)} issue {S("issue_pc"):X8} commit {wb.Pc:X8} {c.Committing} hold {c.Held} we {c.WriteReg}={c.WriteData:X8} SR {S("status"):X} EPC {S("epc"):X} / irq {S("interrupt")} exc {S("exception")} code {S("fault_code")} target {S("next_pc"):X}");
                    if(c.Held){
                        if(c.Writing||c.Committing||mem.Active)throw new InvalidDataException(tag+" stalled side effect");
                        holds++;
                    }
                    if(c.Flush)flushes++;
                    if(mem.Active){
                        var item=reference.Bus[na++];addresses.Add(mem.Address);
                        Equal(mem.Address,item.Physical,tag+" PA");Equal(S("vaddr"),item.Virtual,tag+" VA");
                        Equal(mem.Writing?1u:0u,item.Write?1u:0u,tag+" direction");
                        Equal(mem.Writing?mem.Data:c.OutData,item.Data,tag+" access data");
                    }
                    uint[] v=[f.Pc,f.Instruction,mem.Address,mem.Data,
                        mem.Reading?1u:0,mem.Writing?1u:0,c.OutData,c.Hit?1u:0,c.Hits,c.Total,S("stall"),S("flush"),
                        S("wb_pc"),S("wb_ir"),S("wb_valid"),S("wb_we"),S("wb_rd"),S("wb_data"),c.Committing?1u:0,
                        S("status"),S("cause"),S("epc"),S("badvaddr"),S("vaddr"),S("tlb_hit"),S("exception"),S("interrupt"),
                        S("bus_valid"),S("bus_ready"),S("bus_accept"),S("bus_hold"),S("bus_store"),S("redirect")];
                    lines.Append(string.Join(" ",v.Select(n=>n.ToString("x")))).Append('\n');
                    uint pc=f.Pc;var before=c.Slots;
                    Tick row=c.Tick()!;var action=row.SystemEvent!.Value;
                    if(action.Held){
                        if(pc!=f.Pc||!before.Zip(c.Slots).All(p=>p.First.Pc==p.Second.Pc&&p.First.Valid==p.Second.Valid&&p.First.Ir==p.Second.Ir))
                            throw new InvalidDataException(tag+" pipeline changed while waiting");
                    }
                    if(row.Committed){
                        if(already>=reference.Log.Count)throw new InvalidDataException(tag+" extra commit");
                        var expected=reference.Log[already];Equal(wb.Pc,expected.Pc,tag+" PC");Equal(wb.Ir,expected.Word,tag+" IR");
                        for(int j=0;j<32;j++)Equal(f.Gpr(j),expected.Gpr[j],tag+" GPR "+j+" "+wb.Label);
                        if(num==0)commits.Add($"{id} {already} {wb.Pc:X8} {wb.Ir:X8} "+string.Join(" ",expected.Gpr.Select(x=>x.ToString("X8"))));
                    }
                    if(action.Exception||action.Interrupt){
                        if(nf>=reference.Traps.Count)throw new InvalidDataException(tag+" extra trap");
                        var ex=reference.Traps[nf++];Equal(S("exc_code"),(uint)ex.Code,tag+" exception");
                        Equal(S("epc"),ex.Return,tag+" EPC");Equal(S("badvaddr"),ex.Bad,tag+" BadVAddr");Equal(f.Pc,ex.Vector,tag+" vector");
                        if(S("exl")!=1)throw new InvalidDataException(tag+" EXL");
                    }
                }
                if(c.Retired!=reference.Log.Count||na!=reference.Bus.Count||nf!=reference.Traps.Count||holds!=na*program.WaitStates)
                    throw new InvalidDataException($"{sample} commit {c.Retired}/{reference.Log.Count} access {na}/{reference.Bus.Count} trap {nf}/{reference.Traps.Count} waits {holds}");
                Equal(S("status"),reference.Status,sample+" status");Equal(S("cause"),reference.Cause,sample+" cause");
                Equal(S("epc"),reference.Epc,sample+" EPC");Equal(S("index"),reference.Index,sample+" Index");
                Equal(S("entry_hi"),reference.Hi,sample+" EntryHi");Equal(S("entry_lo"),reference.Lo,sample+" EntryLo");
                Equal(c.Total,(uint)na,sample+" cache request count");
                for(uint k=0;k<1024;k++)Equal(f.RamWord(k*4),reference.Ram[k],sample+" RAM "+k);
                for(int j=0;j<8;j++){
                    var q=f.SystemBus!["slot"+j];var e=reference.Entries[j];
                    Equal(f.Word(q[..32]),e?.Hi??0,sample+" TLB tag");Equal(f.Word(q[32..35]),(e?.Lo??0)&7,sample+" TLB flags");
                    Equal(f.Word(q[35..39]),(e?.Lo??0)>>8,sample+" TLB frame");Equal(f.Values[q[39]],e==null?0u:1u,sample+" TLB presence");
                }
                for(int k=0;k<4;k++)Equal(f.Values[f.SystemBus!["tlb_lru"][k]],(uint)reference.Victim[k],sample+" TLB LRU");
                cycles[num]=f.ClockCount;allCycles[num]+=f.ClockCount;
                if(id<Asm.SystemDemos.Length){
                    c.Seek(0);if(!init.SequenceEqual(f.Values))throw new InvalidDataException(sample+" rewind");
                }
            }
            var words=string.Concat(program.Words.Reverse().Select(n=>n.ToString("x8")));
            vectors.Append($"{id} {program.MainCount} {program.HandlerCount} {cycles[0]} {cycles[1]} {reference.Log.Count} {program.WaitStates} {program.InterruptAfter} {program.IrqMask} {words}\n")
                .Append(lines).Append(string.Join(" ",reference.Ram.Select(v=>v.ToString("x")))).Append('\n');
            allFaults+=reference.Traps.Count;allBus+=reference.Bus.Count;
            summary.Add(new{title,program.Source,cycles,retired=reference.Log.Count,accesses=reference.Bus.Count,exceptions=reference.Traps});
            Console.WriteLine($"PASS {id,2} {title} {cycles[0]} / {cycles[1]} clocks, {reference.Log.Count} commits, {reference.Traps.Count} traps");
        }
        foreach(var (i,c) in systems.Index()){
            string id=i==0?"corex":"pipex";
            Finish(c.F,evidence[i],id);
            var report=Qualification.All(c.F);
            var detail=new ArchitectureReport(evidence[i].Fingerprint,tests.Count,allCycles[i],commits.Count,commits.Count*32,
                tests.Count*1024,Asm.SystemDemos.Length,allBus,addresses.Count,0,evidence[i].Samples);
            var options=new JsonSerializerOptions{WriteIndented=true};
            File.WriteAllText($"Evidence/{id}.qualification.json",JsonSerializer.Serialize(report,options));
            File.WriteAllText($"Evidence/{id}.independent.json",JsonSerializer.Serialize(detail,options));
        }
        var root=Directory.CreateDirectory("../ASIC/benches/extended").FullName;
        File.WriteAllLines(Path.Combine(root,"commits.hex"),commits);
        File.WriteAllText(Path.Combine(root,"soc.hex"),vectors.ToString());
        File.WriteAllText(Path.Combine(root,"programs.json"),JsonSerializer.Serialize(summary,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"PASS Independent ISA + privileged oracle. Programs={tests.Count} cycles={allCycles[0]}/{allCycles[1]} commits={commits.Count} traps={allFaults} accesses={allBus}.");
    }
}

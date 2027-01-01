using ChipLab.Silicon;
using System.Text.Json;
using System.IO.Compression;

static partial class SiliconChecks
{
    static IEnumerable<ReachTrial> ReachPrograms(string key){
        const uint loop=0x1000ffff,jr=0x01000008,eret=0x42000018;
        bool system=key is not ("cpu" or "pipe"),board=key is "mx1" or "mx5";
        bool wide=key is "pipe" or "pipex" or "mx5";
        int index=0;
        ReachTrial Trial(string name,string note,uint[] user,int cycles=21,ReachPin[]? io=null,uint[]? handler=null){
            var words=new uint[system?64:32];user.CopyTo(words,0);
            if(system)(handler??[eret]).CopyTo(words,32);
            var pins=new List<ReachPin>();
            if(!board&&system)pins.Add(new(0,"use_cache",1));
            if(io!=null)pins.AddRange(io);
            return new(name,note,words,++index%2==0,cycles,pins.ToArray());
        }
        // Explore the PC alignment path through JR and through register-link feedback.
        foreach(uint a in new uint[]{0x3043,0xffffffff,0x7fffffff,0x80000003,0xfffeffff,0x3001,0x307e,0xffffffc3,0x0ffffffd,0x00000002,0xfffefffe,0x80000183}){
            uint[] code=new uint[32];
            code[0]=0x3c080000|(a>>16);code[1]=0x35080000|(a&65535);code[2]=jr;
            int slot=(int)(a>>2)&31;
            if(slot>2)code[slot]=0x0c000c07;
            if(slot!=7)code[7]=0x03e00008;
            yield return Trial($"JR  →  {a:X8}",system?
                "利用错误对齐的指令地址测试取指异常、BadVAddr 和异常返回。":
                "故意给 JR 一个非对齐目标，观察课堂电路实际接线。可能离开有效取指区，不能按标准 ISA 解释后续结果。",code);
        }
        if(!system){
            foreach(uint a in new uint[]{0xfffffffc,0x7ffffffc,0xffffff80,0x80000000,0x0000fffc,0x0ffffffc,0xffff0000,0x0000307c}){
                uint[] code=new uint[32];
                code[0]=0x3c080000|(a>>16);code[1]=0x35080000|(a&65535);code[2]=jr;
                code[31]=0x10008000;code[3]=0x0fffffff;
                yield return Trial($"取指地址进位  {a:X8}","测试 PC + 4、负分支位移和教学指令存储器的译码边界。离开课程地址区间后只检查引脚。",code);
            }
            if(wide)yield return Trial("指令字 bit 30","用非课程编码把 bit 30 送入取指和流水寄存器。只观察实际电路数据，不赋予它指令语义。",
                [0x40000000,0xffffffff,0x7fffffff,loop]);
            yield return Trial("JAL 与寄存器链接","保留目标跳转、链接和回跳时的真实流水寄存器状态。",
                [0x0c000c05,0x27e80003,0x01004809,0x01200008,0,0x03e00008]);
            yield break;
        }
        yield return Trial("IP7 至 IP2 并发","外部中断线同时拉高一拍。观察异常返回和剩余中断依次被服务。",
            [0x3408fc01,0x40886000,loop],128,[new(10,"hw_irq",63),new(11,"hw_irq",0)]);
        for(int j=0;j<6;j++){
            uint bit=1u<<j;
            yield return Trial($"IP{j+2} 移交","定时请求与其他外设引脚交错，观察优先级、屏蔽和处理中的请求。",
                [0x3408fc01,0x40886000,0x2409ffff,0xac090000,0x8c0a0000,loop],80,
                [new(0,"timer_irq",bit),new(0,"irq_after",3),new(0,"bus_wait",3),
                 new(4,"bus_busy",1),new(11,"bus_busy",0),new(16,"hw_irq",63^bit),new(18,"hw_irq",0)]);
        }
        foreach(uint a in new uint[]{0xffffffff,0x7fffffff,0x80000003,0x80000183,0xbfc00403,0x0000304b}){
            yield return Trial($"EPC 写入  {a:X8}","用 MTC0 和 ERET 检查 EPC 写入、非对齐异常和处理程序返回。",
                [0x3c080000|(a>>16),0x35080000|(a&65535),0x40887000,eret],36);
        }
        foreach(uint a in new uint[]{0xffffffab,0xffffffa3,0x7fffffa3,0xfffdffa7,0x800001ff,0xbfc0046f,0x8000006f}){
            uint[] block=Enumerable.Repeat(0x1000ffffu,32).ToArray();
            uint[] code=block.ToArray();
            code[0]=0x3c080000|(a>>16);code[1]=0x35080000|(a&65535);code[2]=jr;
            yield return Trial($"分支加法器  {a:X8}","把带负位移的 BEQ 放入两个指令区。强制取指异常前的数据通路仍会计算分支目标，实际不会因这条指令提交跳转。",
                code,19,handler:block);
        }
        uint[] indexed=[0x2409ffff,0x40895000,0x40891000,
            ..Enumerable.Range(0,8).SelectMany(n=>new uint[]{0x34080000u+(uint)n,0x40880000,0x42000002}),loop];
        yield return Trial("TLBWI 的索引和标签","先让 EntryHi 的组号固定为 3，再依次向 8 个索引写入。检查组号位能否独立存储。组号不匹配的条目无法正常查中。",
            indexed,180);
        uint[] replace=[..Enumerable.Range(0,4).SelectMany(n=>new uint[]{0x34080000u+((uint)n<<8),0x40885000,0x42000006,
            0x35081000,0x40885000,0x42000006}),loop];
        yield return Trial("TLBWR 按虚页号选组","在每组写入两个不同的标签，观察命中组号与空路选择。",replace,180);
        if(board){
            // Exercise both independent 10-bit counters in the in-die LRU.
            // A cold miss is followed by repeated hits. The branch targets
            // the original LW. There is no dependence on the loaded value.
            yield return Trial("Cache 访问与命中计数回卷","从空缓存反复读取同一个地址，观察两只十位计数器先后越过 511、1023，再回到零。",
                [0x8c080000,0x1000fffe],wide?4000:2400);
        }
        yield return Trial("提交计数跨过 FFFF","持续执行回到自身的 BEQ。用定时请求检查 16 位提交计数的进位、回卷、中断与返回。",
            [loop],wide?131200:65600,[new(0,"timer_irq",63),new(0,"irq_after",65535)]);
    }
    public static void ReachChecks(string[] keys){
        foreach(var key in keys){
            var d=new Die($"Silicon/{key}.die.gz");
            var cut=new GateCut(new ActivationBook(d,"Evidence"),"Evidence");
            var port=new SequentialPort(new ClockDie(d));var clock=port.Clock;
            var programs=ReachPrograms(key).ToArray();
            var todo=cut.Outcomes.Where(q=>!q.Value.Impossible).Select(q=>{
                var c=d.Chips[d.LocateDevice(q.Key)];
                return (id:q.Key,cell:c,pin:c.M.Mos[q.Key-c.FirstDevice].Gate,target:q.Value.Gate);
            }).ToList();
            var hits=new List<Reached>();var totals=new List<ReachCount>();
            string path=$"Evidence/{key}.reach";
            using(var file=File.Create(path+".gz"))
            using(var zip=new GZipStream(file,CompressionLevel.Fastest))
            using(var trace=new BinaryWriter(zip)){
                trace.Write("CLREACH1"u8);trace.Write(clock.Image.Length);
                foreach(var f in clock.Image)trace.Write(f.Q);
                foreach(var (j,trial) in programs.Index()){
                    int before=hits.Count,changes=0,commits=0,irqs=0,faults=0;
                    port.Boot(trial.Words,trial.Ones);
                    trace.Write(j);trace.Write(trial.Cycles);
                    void Look(){
                        bool cross=(port.Cycle%1024==0||port.Cycle==trial.Cycles);
                        for(int i=todo.Count-1;i>=0;i--){
                            var a=todo[i];int vector=a.cell.Vector(port.Levels);
                            if(a.cell.M.States[vector][a.pin]!=a.target)continue;
                            var (pc,ir,valid)=ReachFile.Ports(clock);
                            hits.Add(new(a.id,j,port.Cycle,clock.High,cut.Vector(a.id,port.Levels),pc,ir,valid));
                            todo.RemoveAt(i);cross=true;
                        }
                        if(cross)port.Audit();
                    }
                    trial.Apply(port);Look();
                    for(int t=0;t<trial.Cycles;t++){
                        if(ReachFile.Ports(clock).Valid)commits++;
                        if(key is not ("cpu" or "pipe")){
                            if(clock.Read("interrupt")!=0)irqs++;
                            if(clock.Read("exception")!=0)faults++;
                        }
                        int[] delta=port.Rise();trace.Write(delta.Length);
                        foreach(int q in delta)trace.Write(q);
                        changes+=delta.Length;Look();port.Fall();trial.Apply(port);Look();
                    }
                    int added=hits.Count-before;
                    totals.Add(new(j,added,changes,commits,irqs,faults,port.Audits,port.Evaluations));
                    if(added>0||trial.Cycles>200)
                        Console.WriteLine($"{key} #{j} {trial.Name} +{added}, {todo.Count} left   {commits} valid, {irqs} IRQ, {faults} fault, {changes} Q changes");
                    if(trial.Cycles>60000&&(commits<65537||irqs<1||faults!=0))
                        throw new InvalidDataException("未到达定时回卷");
                }
            }
            string[] sources=["Layout/ReachFile.cs","Layout/SequentialPort.cs","Layout/ClockDie.cs",
                "Checks/ReachChecks.cs",$"Evidence/{key}.cut.json"];
            var data=new ReachResult(1,key,d.Report.Gds,d.Hash,cut.Sha,ReachFile.Hash(path+".gz"),
                cut.Info.Possible,todo.Count,programs,totals.ToArray(),hits.ToArray(),sources.ToDictionary(a=>a,ReachFile.Hash));
            File.WriteAllText(path+".json",JsonSerializer.Serialize(data));
            var book=new ReachFile(cut,"Evidence");
            foreach(var record in hits.GroupBy(w=>w.Trial).Select(g=>g.OrderBy(a=>a.Cycle).Last()))
                book.Seek(record.Device);
            Console.WriteLine($"PASS {key} {programs.Length} reset/serial cases {totals.Sum(t=>t.Audits)} full net checks, {hits.Count} new MOS stable levels, {todo.Count} unresolved.");
        }
    }
}

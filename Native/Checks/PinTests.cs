using ChipLab.Engine;
using ChipLab.Silicon;
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

static partial class Integrated
{
    static readonly string[] PinFields=["stall","flush","wb_pc","wb_ir","wb_valid","wb_we","wb_rd","wb_data",
        "status","cause","epc","badvaddr","vaddr","tlb_hit","exception","interrupt",
        "bus_valid","bus_ready","bus_accept","bus_hold","bus_store","redirect"];
    static string PinVector(Computer c){
        var f=c.F;var m=c.Memory;
        uint[] data=[f.Pc,f.Instruction,m.Address,m.Data,m.Reading?1u:0,m.Writing?1u:0,c.OutData,c.Hit?1u:0,c.Hits,c.Total,
                     ..PinFields[..8].Select(f.Sys),c.Committing?1u:0,..PinFields[8..].Select(f.Sys),
                     c.Pins.Busy?1u:0,c.Pins.Irq];
        if(data.Length!=35)throw new InvalidDataException();
        return string.Join(' ',data.Select(v=>v.ToString("x")));
    }
    public static void PinTests(string folder,string[] keys)
    {
        const string source="""
            li $t0, 42
            addiu $t1, $zero, 24
            sw $t0, 0($t1)
            lw $v0, 0($t1)
            addu $v1, $v0, $t0
            addiu $s1, $s1, 1
            addiu $s2, $s2, 2
            addiu $s3, $s3, 3
            addiu $s4, $s4, 4
            .kernel
            mfc0 $k0, Cause
            mfc0 $k1, EPC
            addiu $s0, $s0, 1
            eret
            """;
        var tests=new (string Title,string Setup,byte Mask,int After)[]
        {
            ("IP2…7 · simultaneous priority","",63,1),
            ("timer and pin on the same edge",".irq 1, IP6\n",6,1),
            ("busy · hold, release, no repeated transaction",".wait 1\n",0,0),
            ("IRQ during an outstanding store",".wait 2\n",8,3),
            ("pending request while IE=0","li $s5,0xfc00\nmtc0 $s5,Status\nli $s5,0xfc01\nmtc0 $s5,Status\n",33,3),
            ("busy beyond fixed latency · pending IP7",".wait 3\n",32,3)
        };
        var outDir=Directory.CreateDirectory("../ASIC/benches/inputs").FullName;
        var rows=new StringBuilder();
        var log=new List<string>();var summaries=new List<object>();
        var initial=Asm.CompileSystem(source);
        var computers=new[]{Mode.Single,Mode.Pipeline}.Select(m=>Computer.Create(folder,m,initial,extended:true)).ToArray();
        var chips=new List<(int N,PhysicalState State)>();
        foreach(var key in keys){
            int n=key is "mx5" or "pipex"?1:0;
            var d=new Die("Silicon/"+key+".die.gz");
            chips.Add((n,new PhysicalState(d,computers[n].F)));
        }
        var samples=new int[2];int checkedPins=0;
        foreach(var (id,test) in tests.Index()){
            var image=Asm.CompileSystem(test.Setup+source);
            // Architectural prediction is independent of clock count. These
            // pulses are chosen for known architectural boundaries. For a
            // request during a held store that boundary is *after* the store.
            var oracle=new SystemOracle(image with {InterruptAfter=(uint)test.After,IrqMask=image.IrqMask|test.Mask});
            var vectors=new StringBuilder();var cycles=new int[2];var stimuli=new List<object>();
            foreach(var (n,c) in computers.Index()){
                c.Load(image);
                var f=c.F;
                var traces=new List<(byte[] Levels,byte[] Previous)>();
                uint mask=test.Mask|image.IrqMask;
                if(id==0)c.Schedule(1,new(test.Mask,false));
                if(id==1)c.Schedule(c.Piped?5:1,new(test.Mask,false));
                bool pending=id is 3 or 4 or 5;
                int stalls=0,traps=0,transfers=0,requests=0;
                uint S(string key)=>f.Sys(key);
                var phys=chips.Where(pair=>pair.N==n).Select(pair=>pair.State).ToArray();
                void Verify(){
                    foreach(var ps in phys){
                        ps.Compute();samples[n]++;
                        foreach(string key in new[]{"hw_irq","bus_busy"}){
                            var bits=f.SystemBus![key];
                            foreach(var (i,w) in bits.Index()){
                                string name=bits.Length==1?key:$"{key}[{i}]";
                                int net=Array.IndexOf(ps.Die.Nets,name);
                                if(net<0||ps.Signals[net]!=f.Values[w]||ps.Prior[net]!=f.PreviousLevels[w])
                                    throw new InvalidDataException("unmatched input "+name);
                                checkedPins++;
                            }
                        }
                    }
                }
                while(!c.End){
                    string tag=test.Title+" "+c.Mode+" C"+c.Cycle;
                    if(c.Cycle>350)throw new InvalidDataException(tag);
                    if(id is 2 or 5&&S("bus_valid")==1&&S("outstanding")==0){
                        c.Schedule(c.Cycle,new(0,true),id==2?4:6);requests++;
                    }
                    if(pending&&(id==4?S("ie")==0:S("outstanding")==1&&S("bus_store")==1)){
                        c.Schedule(c.Cycle,c.Pins with {Irq=test.Mask});pending=false;
                    }
                    if(id==1&&c.Pins.Irq!=0&&S("irq_pulse")!=1)throw new InvalidDataException(tag+" timer skew");
                    if(c.Pins.Irq!=S("hw_irq")||c.Pins.Busy!=(S("bus_busy")==1))throw new InvalidDataException(tag+" pin schedule");
                    if(c.Pins.Busy&&S("bus_ready")!=0)throw new InvalidDataException(tag+" back pressure ignored");
                    var wb=c.Slots[4];
                    int before=c.Retired;
                    if(c.Held){
                        if(c.Memory.Active||c.Committing||c.Writing||S("bus_accept")!=0)throw new InvalidDataException(tag+" stalled side effect");
                        stalls++;
                    }
                    if(c.Memory.Active){
                        var access=oracle.Bus[transfers++];
                        if(c.Memory.Writing!=access.Write||access.Physical!=c.Memory.Address||
                           access.Data!=(access.Write?c.Memory.Data:c.OutData))throw new InvalidDataException(tag+" access");
                    }
                    Verify();
                    traces.Add((SHA256.HashData(f.Values),SHA256.HashData(f.PreviousLevels)));
                    vectors.AppendLine(PinVector(c));
                    var row=c.Tick()!;var e=row.SystemEvent!.Value;
                    if(e.NextPc!=f.Pc||e.Held&&e.PcBefore!=f.Pc||e.Input!=c.PinsAt(row.Cycle)||e.Accepted!=row.Mem.Active)
                        throw new InvalidDataException(tag+" incorrect history");
                    if(e.Exception)throw new InvalidDataException(tag+" unexpected fault");
                    if(e.Interrupt){
                        var ex=oracle.Traps[traps++];
                        uint winner=1u<<System.Numerics.BitOperations.Log2(mask);
                        if(e.Winner!=winner)throw new InvalidDataException(tag+" priority");
                        mask&=~winner;
                        Equal(ex.Return,S("epc"),tag+" EPC");Equal(ex.Vector,f.Pc,tag+" vector");
                    }
                    if(row.Committed){
                        var record=oracle.Log[before];
                        Equal(record.Pc,wb.Pc,tag+" PC");Equal(record.Word,wb.Ir,tag+" instruction");
                        for(int r=0;r<32;r++)Equal(record.Gpr[r],f.Gpr(r),tag+" GPR "+r);
                        if(n==0)log.Add($"{id} {before} {wb.Pc:X8} {wb.Ir:X8} "+string.Join(" ",record.Gpr.Select(x=>x.ToString("X8"))));
                    }
                }
                if(pending||traps!=oracle.Traps.Count||transfers!=2||c.Total!=2||c.Retired!=oracle.Log.Count||S("cause")!=oracle.Cause||
                   id is 2 or 5&&(requests!=2||stalls!=(id==2?8:12)))throw new InvalidDataException(test.Title+" missing coverage "+traps+" "+transfers+" "+stalls);
                for(uint j=0;j<1024;j++)Equal(oracle.Ram[j],f.RamWord(j*4),test.Title+" RAM "+j);
                cycles[n]=c.History.Count;
                var end=SHA256.HashData(f.Values);
                stimuli.Add(new{cycles=cycles[n],stalls,traps,transfers,inputs=c.Stimulus.Select(x=>new{cycle=x.Key,irq=x.Value.Irq,busy=x.Value.Busy}).ToArray()});
                // Reconstruct every preceding electrical state, not only Q.
                for(int j=cycles[n]-1;j>=0;j--){
                    c.Undo();
                    if(!SHA256.HashData(f.Values).SequenceEqual(traces[j].Levels)||!SHA256.HashData(f.PreviousLevels).SequenceEqual(traces[j].Previous))
                        throw new InvalidDataException(test.Title+" C"+(j+1)+" reverse input");
                }
                c.Seek(cycles[n]);if(!end.SequenceEqual(SHA256.HashData(f.Values)))throw new InvalidDataException("seek forward with pins");
                c.Reset();
                while(!c.End){c.EdgeStep();c.EdgeStep();}
                if(!end.SequenceEqual(SHA256.HashData(f.Values)))throw new InvalidDataException("edge restore with pins");
                c.Seek(0);c.CancelPending();
                if(c.Stimulus.Any()||S("hw_irq")!=0||S("bus_busy")!=0)throw new InvalidDataException("reset pins");
            }
            string hex=string.Concat(image.Words.Reverse().Select(v=>v.ToString("x8")));
            rows.AppendLine($"{id} {image.MainCount} {image.HandlerCount} {cycles[0]} {cycles[1]} {oracle.Log.Count} {image.WaitStates} {image.InterruptAfter} {image.IrqMask} {hex}")
                .Append(vectors).AppendLine(string.Join(" ",oracle.Ram.Select(v=>v.ToString("x"))));
            summaries.Add(new{title=test.Title,image.Source,cycles,retired=oracle.Log.Count,accesses=oracle.Bus.Count,exceptions=oracle.Traps,stimuli});
            Console.WriteLine($"PASS {test.Title} · clocks {cycles[0]} / {cycles[1]}, {oracle.Log.Count} commits, {oracle.Traps.Count} interrupts");
        }
        if(keys.Length==0){
            File.WriteAllText(Path.Combine(outDir,"soc.hex"),rows.ToString().Replace("\r",""));
            File.WriteAllLines(Path.Combine(outDir,"commits.hex"),log);
            File.WriteAllText(Path.Combine(outDir,"programs.json"),JsonSerializer.Serialize(summaries,new JsonSerializerOptions{WriteIndented=true}));
        }else{
            if(rows.ToString().Replace("\r","")!=File.ReadAllText(Path.Combine(outDir,"soc.hex")))throw new InvalidDataException("inconsistent stimulus");
            foreach(var (n,s) in chips)File.WriteAllText("Evidence/"+s.Die.Key+".pins.json",JsonSerializer.Serialize(new{
                result="PASS",gds=s.Die.Report.Gds,samples=samples[n]/chips.Count(q=>q.N==n),vector=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(outDir,"soc.hex")))).ToLowerInvariant()}));
            Console.WriteLine($"PASS {checkedPins} GDS port checks");
        }
    }
}

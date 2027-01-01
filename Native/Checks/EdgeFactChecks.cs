using ChipLab.Engine;

internal static class EdgeFactChecks
{
    static void Check(bool ok,string text){
        if(!ok)throw new InvalidDataException(text);
    }
    public static void Run(string folder){
        foreach(uint op in new uint[]{4,5}){
            for(int n=short.MinValue;n<=short.MaxValue;n++){
                uint code=(op<<26)|(uint)(n&0xffff);
                string line=Asm.Disassemble(code,Asm.Base);
                if(Asm.Compile(line).Words[0]!=code||!line.Contains(Asm.Hex(unchecked((uint)(0x3004L+4L*n)),4)))
                    throw new InvalidDataException($"disassembly {code:X8} / {line}");
            }
            Console.WriteLine($"PASS op={op}, 65536 signed offsets and targets at PC 0x3000, rs=rt=0");
        }
        foreach(var d in Asm.Demos)CheckListing(Asm.Compile(d.Source));
        foreach(var d in Asm.SystemDemos)CheckListing(Asm.CompileSystem(d.Source));
        CheckListing(Asm.CompileSystem(".wait 3\n.irq 2, IP2, IP6\nnop\n.kernel\nbne $k0,$zero,-1\n.word 0x08000c00\n.word 0x40807800"));
        CheckListing(Asm.Compile(".word 0x03e10008\n.word 0x00210061\n.word 0x1234ffff\n.word 0x3c260001"));
        Console.WriteLine("PASS all built-in listings, shared handler, multi-IRQ, wait states, noncanonical ROM words");
        foreach(var mode in new[]{Mode.Single,Mode.Pipeline}){
            var b=Computer.Create(folder,mode,Asm.Compile("nop"));
            var alt=b.Fork();
            void Pair(string name,string source,int valueReg,uint expected){
                var im=Asm.Compile(source);
                var again=Asm.Compile(string.Join('\n',im.Lines.Select(l=>l.Text)));
                Check(im.Words.SequenceEqual(again.Words),name+" ROM");
                b.Load(im);alt.Load(again);
                while(!b.End&&b.Cycle<100){
                    var a=b.Tick()!;var t=alt.Tick();
                    Check(t!=null&&a.Committed==t.Committed&&a.WriteReg==t.WriteReg&&a.WriteData==t.WriteData&&
                        a.Slots.SequenceEqual(t.Slots)&&a.Mem==t.Mem&&a.SampledPc==t.SampledPc,name+" path");
                }
                Check(b.End&&alt.End&&b.F.Values.AsSpan().SequenceEqual(alt.F.Values)&&b.F.Gpr(valueReg)==expected,name+" register or memory");
            }
            Pair("skip","beq $zero,$zero,target\naddiu $t1,$zero,7\ntarget: addiu $t0,$zero,9",8,9);
            Pair("demo",Asm.Demos[0].Source,2,21);
            Pair("back","li $t0,3\nback: addiu $t0,$t0,-1\nbne $t0,$zero,back\nsw $t0,0($zero)",8,0);
            if(mode==Mode.Pipeline)Check(b.History.Any(t=>t.Slots[0].Pc==t.Slots[4].Pc&&t.Slots[4].Token>0&&
                t.Slots[0].Token!=t.Slots[4].Token),"two occurrences of same instruction");
            foreach(string op in new[]{"beq","bne"}){
                foreach(bool taken in new[]{true,false}){
                    string r=taken==(op=="beq")?"$zero":"$t1";
                    Pair(op+" forward",$"li $t1,1\n{op} $zero,{r},end\nli $t0,9\nend:sw $t0,8($zero)",8,taken?0u:9u);
                    Pair(op+" zero",$"li $t1,1\n{op} $zero,{r},0\nli $t0,7",8,7);
                }
            }
            Pair("beq back","li $t0,2\nagain: addiu $t0,$t0,-1\nbeq $t0,$zero,exit\nbeq $zero,$zero,again\nexit: li $t2,19",10,19);
            Console.WriteLine($"PASS {mode} forward, backward and zero, taken and untaken, identical slots, writes, memory, final levels. skip=$t0=9, demo=$v0=21");
            var sys=Computer.Create(folder,mode,Asm.CompileSystem("nop"),MemoryPath.Linked,true);
            foreach(var c in new[]{b,sys}){
                c.Load(c.Extended?Asm.CompileSystem("addiu $zero,$zero,42"):Asm.Compile("addiu $zero,$zero,42"));
                c.Seek(c.Piped?4:0);
                var x=c.Observe();var z=c.Tick()!;
                Check(x.ZeroWrite&&!x.RegisterWrite&&x.Commit&&z.Committed&&!z.RegisterWrite&&c.F.Gpr(0)==0,"$zero");
            }
            foreach(var (second,count,flips,last) in new[]{("$t0,$zero,32",2,1,64u),("$t1,$zero,32",1,1,64u),("$t0,$zero,0",2,2,0u)}){
                b.Load(Asm.Compile($"addiu $t0,$zero,32\naddiu {second}\naddu $t1,$t0,$t0"));
                b.Seek(20);
                var samples=b.History.Where(t=>t.RegisterWrite&&t.WriteReg==8).ToArray();
                Check(samples.Length==count&&samples.Count(t=>((t.PriorRegister^t.SampledRegister)&32)!=0)==flips&&b.F.Gpr(9)==last,second);
                Console.WriteLine($"PASS {mode} {second}, writes={count}, changes={flips}, final $t1={last}");
            }
            foreach(var (name,program) in Asm.SystemDemos.Select(d=>(d.Title,d.Source)).Prepend(("PRId","mfc0 $t0,PRId"))){
                var c=sys;c.Load(Asm.CompileSystem(program));int n=0;
                while(!c.End&&c.Cycle<=180){
                    var x=c.Observe();var d=x.Flow;
                    var before=c.Total;var t=c.Tick()!;
                    Check(x.PreviewPc==c.F.Pc&&t.SampledPc==c.F.Pc&&t.Decision==d,$"{name} C{x.Cycle} PC preview {x.PreviewPc:X} actual {c.F.Pc:X}");
                    Check(t.RegisterWrite==x.RegisterWrite&&t.Committed==x.Commit&&(!x.RegisterWrite||
                        (t.WriteReg==x.Destination&&t.SampledRegister==x.Data&&c.F.Gpr(x.Destination)==x.Data)),"register");
                    Check(t.Mem.Writing==x.Store&&t.Mem.Reading==x.Load&&c.Total==before+(x.Store||x.Load?1:0),"accepted read or write");
                    if(x.Store)n++;
                    if(d.BusHold){
                        Check(!x.Commit&&!x.Store&&!x.Load&&!d.Bubble&&x.Pc==c.F.Pc&&t.Slots.SequenceEqual(c.Slots),"global hold");
                    }
                    if(d.Bubble)Check(c.Piped&&!c.Slots[2].Valid&&c.Slots[1].Token==t.Slots[1].Token,"ID/EX bubble");
                    if(name==Asm.SystemDemos[3].Title&&c.Piped){
                        if(x.Cycle is >=6 and <=8)Check(d.BusHold&&!d.Interlock&&!d.Bubble&&!x.RegisterWrite,"bus only");
                        if(x.Cycle==9)Check(x.Store&&x.RegisterWrite&&x.Wb.Token==2&&x.Issue.Token==3,"simultaneous WB/MEM");
                        if(x.Cycle is >=14 and <=16)Check(d.BusHold&&d.LoadUse&&!d.Bubble,"concurrent causes");
                        if(x.Cycle==17)Check(!d.BusHold&&d.Bubble&&x.Store&&x.Commit,"release + bubble");
                    }
                    if(name==Asm.SystemDemos[2].Title&&d.Exception)
                        Check(x.FaultCode==12&&x.RegisterWrite==c.Piped&&(!c.Piped||x.Destination==8),"younger exception vs WB");
                    if(name==Asm.SystemDemos[1].Title&&d.Exception)
                        Check(x.RawStore&&!x.Accepted&&!x.Store&&c.F.Pc==Asm.Refill,"refill");
                    if(d.Exception||d.BusHold||x.Store||x.CpRead||d.Interrupt||d.Bubble){
                        c.Undo();
                        Check(c.Observe()==x&&c.Total==before,"undo " + name);
                        var again=c.Tick()!;
                        Check(again.SampledPc==t.SampledPc&&again.SampledRegister==t.SampledRegister&&again.Mem==t.Mem&&
                            again.Changed.Changes.SequenceEqual(t.Changed.Changes),"resample "+name);
                    }
                }
                Check(c.End,"did not drain "+name);
                if(name=="PRId")Check(c.F.Gpr(8)==257,"PRId");
                if(name==Asm.SystemDemos[1].Title)Check(n==1&&c.History.Single(t=>t.Mem.Writing).Mem is {Address:0x304,Data:42},"single accepted TLB retry");
                if(name==Asm.SystemDemos[2].Title)Check(c.F.Gpr(16)==0&&c.F.Gpr(8)==0x80000000,"overflow");
                Console.WriteLine($"PASS {mode} {name}, {c.History.Count} edges, {c.Retired} commits, {n} stores, preview/readback/undo");
            }
        }
        static void CheckListing(Image32 image){
            var source=Asm.Reassembly(image);
            var copy=image.Extended?Asm.CompileSystem(source):Asm.Compile(source);
            Check(image.Words.SequenceEqual(copy.Words)&&image.MainCount==copy.MainCount&&image.HandlerCount==copy.HandlerCount&&
                image.WaitStates==copy.WaitStates&&image.InterruptAfter==copy.InterruptAfter&&image.IrqMask==copy.IrqMask,"roundtrip");
        }
    }
}

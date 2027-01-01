using ChipLab.Engine;
using System.Text.Json;
static partial class Integrated
{
    static void Equal(uint x,uint y,string msg){
        if(x!=y)throw new InvalidDataException($"{msg}: actual {x:X8} expected {y:X8}");
    }
    // Independent architectural interpreter, used only as a test oracle.
    sealed class Isa {
        public uint Pc=0x3000;
        public uint[] R=new uint[32],Ram=new uint[1024];
        public List<(bool Write,uint Address,uint Data)> Access=[];
        public int Count=0;
        public List<(uint Pc,uint Ir,uint[] Gpr)> Commits=[];
        public Isa(Image32 image){
            while(Pc>=0x3000&&Pc<0x3000+4*image.Lines.Length&&Pc%4==0){
                if(++Count>512)throw new Exception("test program loop");
                uint p=Pc,w=image.Lines[(Pc-0x3000)/4].Word;
                int op=(int)(w>>26),fn=(int)(w&63),a=(int)(w>>21&31),b=(int)(w>>16&31),d=(int)(w>>11&31);
                uint target=R[a],u=R[a]+(uint)(short)w;Pc+=4;
                switch(op){
                    case 0:
                        if(w==0)break;
                        if(fn==33)R[d]=R[a]+R[b];
                        else if(fn==35)R[d]=R[a]-R[b];
                        else if(fn is 8 or 9){if(fn==9)R[d]=Pc;Pc=target;}
                        else throw new Exception("Unknown R instruction");
                        break;
                    case 9:R[b]=u;break;
                    case 13:R[b]=R[a]|(w&65535);break;
                    case 15:R[b]=w<<16;break;
                    case 35:R[b]=Ram[u>>2&1023];Access.Add((false,u,R[b]));break;
                    case 43:Ram[u>>2&1023]=R[b];Access.Add((true,u,R[b]));break;
                    case 4:case 5:if((R[a]==R[b])==(op==4))Pc+=(uint)((short)w*4);break;
                    case 2:case 3:if(op==3)R[31]=Pc;Pc=(p&0xf0000000)|((w&0x3ffffff)<<2);break;
                    default:throw new Exception("Unknown instruction");
                }
                R[0]=0;Commits.Add((p,w,(uint[])R.Clone()));
            }
        }
    }
    static void Finish(Fabric f,ChannelEvidence evidence,string id){
        var report=DeviceAudit.CheckAll(f,evidence);
        Console.WriteLine($"Full binding {id}: {report.Switches:N0} devices / {report.ObservedOnAndOff:N0} changed / {report.Samples} low + high samples");
        evidence.Save("Evidence/"+id+".coverage.gz",f);
        File.WriteAllText("Evidence/"+id+".audit.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
    }
    static List<(string Title,Image32 Image)> Cases(){
        var sets=Asm.Demos.Select(d=>(d.Title,Image:Asm.Compile(d.Source))).ToList();
        sets.Add(("rom-window",Asm.Compile("sw $t0,0($zero)\n"+string.Join('\n',Enumerable.Repeat("addiu $t0,$t0,1",31)))));
        sets.Add(("redirect-at-31",Asm.Compile("j last\nback: j exit\n"+string.Join('\n',Enumerable.Repeat("nop",29))+"\nlast: beq $zero,$zero,back\nexit:")));
        sets.Add(("load-to-jalr",Asm.Compile("ori $t0,$zero,0x3014\nsw $t0,24($zero)\nlw $t1,24($zero)\njalr $s0,$t1\nsw $zero,24($zero)\naddiu $t1,$s0,4")));
        sets.Add(("never-write-zero",Asm.Compile("lw $zero,0($zero)\nbeq $zero,$zero,go\nsw $zero,8($zero)\ngo: addiu $zero,$zero,2\nbeq $zero,$zero,end\naddiu $a0,$a0,1\nend: nop")));
        sets.Add(("forward-newest",Asm.Compile("addiu $t1,$zero,1\naddiu $t1,$zero,2\naddu $t2,$t1,$t1\nsw $t2,8($zero)\nlw $t2,8($zero)\nsw $t2,0($t2)\nlw $v0,4($zero)")));
        sets.Add(("unaligned-jr",Asm.Compile("ori $t1,$zero,0x3003\njr $t1\nsw $t1,0($zero)")));
        var rng=new Random(3042);
        for(int n=0;n<8;n++){
            var src=new List<string>();
            for(int i=0;i<26;i++){
                int a=rng.Next(32),b=rng.Next(32),d=rng.Next(32),imm=rng.Next(-32768,32768),addr=rng.Next(0,1024)*4;
                src.Add(rng.Next(8) switch{0=>$"lui {a},{imm&0xffff}",1=>$"ori {a},{b},{imm&0xffff}",2=>$"addu {a},{b},{d}",3=>$"subu {a},{b},{d}",4=>$"lw {a},{addr}(zero)",5=>$"sw {a},{addr}(zero)",_=>$"addiu {a},{b},{imm}"});
            }
            sets.Add(("random"+n,Asm.Compile(string.Join('\n',src))));
        }
        return sets;
    }
    public static void Run(string folder,bool checkMemory){
        var sets=Cases();
        foreach(Mode m in new[]{Mode.Single,Mode.Pipeline}){
            var r=Computer.Create(folder,m,sets[0].Image);
            var f=r.F;var id=r.Piped?"pipe":"cpu";int cycles=0;
            var evidence=ChannelEvidence.Load("Evidence/"+id+".coverage.gz",f);
            int firstSample=evidence.Samples,commits=0,allAccess=0;
            var visited=new HashSet<uint>();
            foreach(var sample in sets){
                r.Load(sample.Image);
                if(!Asm.Compile(sample.Image.LogisimImage).Words.SequenceEqual(sample.Image.Words))throw new Exception("ROM roundtrip");
                var result=new Isa(sample.Image);
                var initial=f.Values.ToArray();
                int accesses=0;
                while(!r.End){
                    if(r.Cycle>300)throw new Exception("did not drain "+sample.Title);
                    evidence.Observe(f);
                    if(r.Memory.Active){
                        var expected=result.Access[accesses++];visited.Add(expected.Address);allAccess++;
                        if(expected.Write!=r.Memory.Writing||expected.Address!=r.Memory.Address)throw new InvalidDataException($"wrong memory control {sample.Title} {r.Cycle}");
                        Equal(expected.Write?r.Memory.Data:r.OutData,expected.Data,$"{sample.Title} data");
                        var ways=r.Ways();
                        Equal((uint)ways.Count(w=>w.Compare),r.Hit?1u:0u,"tag comparator");
                        if(r.Hit)Equal((uint)r.Way,(uint)ways.Single(w=>w.Compare).Index,"hit way");
                        if(!r.Hit||r.Memory.Writing)Equal((uint)ways.Count(w=>w.Enable),1,"write one hot");
                    }
                    int completed=r.Retired;
                    var wb=r.Slots[4];
                    r.Tick();cycles++;
                    if(r.Retired>completed){
                        var step=result.Commits[completed];commits++;
                        Equal(wb.Pc,step.Pc,sample.Title+" retired PC");
                        Equal(wb.Ir,step.Ir,sample.Title+" retired IR");
                        for(int lane=0;lane<32;lane++)Equal(f.Gpr(lane),step.Gpr[lane],$"{sample.Title} commit {completed} R{lane}");
                    }
                }
                if(r.Piped){
                    int expectedHolds=sample.Title switch{
                        "比较器前移到 ID"=>3,"lw 到 sw 的两条路径"=>1,"load-to-jalr"=>2,
                        "never-write-zero"=>0,"forward-newest"=>1,"写入、命中与回读"=>3,_=>-1
                    };
                    if(expectedHolds>=0)Equal((uint)r.History.Count(t=>t.Stalled),(uint)expectedHolds,sample.Title+" stall count");
                    if(sample.Title=="比较器前移到 ID")Equal((uint)r.History.Count(t=>t.Flushed),1,"one IF flush");
                }
                Equal((uint)r.Retired,(uint)result.Count,sample.Title+" retired");
                Equal((uint)accesses,(uint)result.Access.Count,"accesses");
                for(int i=0;i<32;i++)Equal(f.Gpr(i),result.R[i],$"{sample.Title} reg {i}");
                for(uint i=0;i<4096;i+=4)Equal(f.RamWord(i),result.Ram[i>>2],$"{sample.Title} RAM {i}");
                if(!sample.Title.StartsWith("random"))Console.WriteLine($" {id} {sample.Title}: {r.Retired} insns, {r.Cycle-1} clocks, {r.Hits}/{r.Total} hits");
                while(r.History.Count!=0)r.Undo();
                if(!initial.SequenceEqual(f.Values))throw new InvalidDataException("time reversal");
            }
            Console.WriteLine($"PASS {m} {sets.Count} programs, {cycles} clocks, every retired PC/IR + all 32 registers, all 1024 words and bit-identical reverse execution");
            Finish(f,evidence,id);
            var detail=new ArchitectureReport(evidence.Fingerprint,sets.Count,cycles,commits,commits*32,sets.Count*1024,sets.Count,allAccess,visited.Count,firstSample,evidence.Samples);
            File.WriteAllText("Evidence/"+id+".independent.json",JsonSerializer.Serialize(detail,new JsonSerializerOptions{WriteIndented=true}));
        }
        if(checkMemory)MemorySweep(folder);
    }
    public static void MemorySweep(string folder){
        var c=Computer.Create(folder,Mode.Cache,Asm.Compile("nop"));var f=c.F;
        var coverage=ChannelEvidence.Load("Evidence/cache.coverage.gz",f);
        int firstSample=coverage.Samples;
        var master=new uint[1024];
        var addresses=Enumerable.Range(0,1024).Select(x=>(uint)x).ToArray();
        var reqs=new List<Request>();
        for(int pass=0;pass<2;pass++){
            foreach(uint i in addresses)reqs.Add(new(false,true,i*4,pass==0?0xA55A0000u+i:~(0xA55A0000u+i)));
            foreach(uint i in addresses.OrderBy(x=>x*313%1024))reqs.Add(new(true,false,i*4,0));
        }
        c.SetRequests(reqs);
        var ranks=Enumerable.Range(0,4).Select(_=>new List<uint>()).ToArray();
        uint hits=0,total=0;
        while(!c.End){
            var q=c.Memory;
            var row=ranks[c.Set];var block=q.Address/16;
            bool hit=row.Remove(block);
            if(hit)hits++;
            if(c.Hit!=hit)throw new InvalidDataException($"LRU at C{c.Cycle}");
            row.Add(block);if(row.Count>4)row.RemoveAt(0);
            if(q.Writing)master[q.Address>>2]=q.Data;
            Equal(c.OutData,master[q.Address>>2],"Cache data "+c.Cycle);
            coverage.Observe(f);c.Tick();total++;
            Equal(f.RamWord(q.Address),master[q.Address>>2],"RAM word");
            Equal(c.Hits,hits&1023,"hits at C"+total);Equal(c.Total,total&1023,"count at C"+total);
        }
        Console.WriteLine($"PASS Cache: {total} transactions, 1024 word addresses, complementary patterns, independent LRU and modulo-1024 counters");
        Finish(f,coverage,"cache");
        var detail=new ArchitectureReport(coverage.Fingerprint,1,(int)total,0,0,(int)total,0,(int)total,master.Length,firstSample,coverage.Samples);
        File.WriteAllText("Evidence/cache.independent.json",JsonSerializer.Serialize(detail,new JsonSerializerOptions{WriteIndented=true}));
    }
}

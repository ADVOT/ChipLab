using ChipLab.Silicon;
using ChipLab.Engine;
using System.Text.Json;
using System.Security.Cryptography;
static partial class SiliconChecks
{
    public static void Board(string models,string[] keys){
        string Hash(string file)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant();
        foreach(string key in keys){
            bool flat=key is "mx1" or "mx5";
            bool extended=flat||key is "corex" or "pipex";
            var mode=key switch{"cache"=>Mode.Cache,"cpu" or "corex" or "mx1"=>Mode.Single,_=>Mode.Pipeline};
            var demos=extended?Asm.SystemDemos:Asm.Demos;
            var images=demos.Select(d=>extended?Asm.CompileSystem(d.Source):Asm.Compile(d.Source)).ToArray();
            int clocks=0,submits=0,frames=0,cold=0,back=0,eliminated=0;
            long samples=0,checks=0,loaded=0,transitions=0;
            Dictionary<string,string> layouts=new();
            int storage=0,ops=0,serial=0;
            object? privateRead=null;
            void Scenario(MemoryPath path){
                var c=Computer.Create(models,mode,images[0],path,extended);
                Die Read(string id){
                    var die=new Die("Silicon/"+id+".die.gz");layouts[id]=die.Hash;return die;
                }
                var b=new ClockBoard(c.F,flat,Read);
                storage=b.OnCount;ops=b.Dies.Sum(t=>t.Gates);serial=b.Processor?.Image.Length??0;
                eliminated=b.TiedOff;
                void Check(bool ok,string e){if(!ok)throw new InvalidDataException(key+" "+e);}
                void Compare(){
                    Check(c.F.ClockCount==b.Ticks&&b.Dies.All(t=>t.High==c.F.High),"clock disagreement");
                    foreach(var s in b.Sockets){
                        s.Map.Compute();
                        Check(s.Chip.V.AsSpan().SequenceEqual(s.Map.Signals),s.Key+" all physical wires");
                        checks+=s.Chip.V.Length;
                    }
                }
                if(!c.End)c.EdgeStep();
                c.Attach(b);Compare();
                if(c.F.High)c.EdgeStep();
                foreach(var (j,program) in images.Take(c.Isolated?1:images.Length).Index()){
                    c.Load(program);
                    if(extended&&j==3)c.Schedule(2,new(0,true),7);
                    if(extended&&j==4)c.Schedule(3,new(0x20,false),4);
                    cold++;loaded+=b.Processor?.SerialComparisons??0;
                    Compare();
                    c.EdgeStep();Compare();
                    var snap=b.Dies.Select(d=>(byte[])d.V.Clone()).ToArray();
                    c.ReverseEdge();Compare();back++;
                    c.EdgeStep();
                    Check(b.Dies.Select((q,i)=>snap[i].SequenceEqual(q.V)).All(t=>t),"rising replay");
                    c.EdgeStep();Compare();c.ReverseEdge();Compare();c.EdgeStep();
                    if(c.Isolated)c.Inject(new(true,false,0,0));
                    int guard=0;
                    while(!c.End&&guard++<300){
                        if(guard==2){c.Attach(null);c.Tick();c.Attach(b);Compare();}
                        else c.Tick();
                        if(c.Cycle%8==0)Compare();
                    }
                    Check(c.End,"program termination");Compare();
                    clocks+=c.History.Count;submits+=c.Retired;
                    int last=c.History.Count;
                    c.Seek(Math.Max(0,last-3));back+=Math.Min(3,last);Compare();
                    c.Seek(last);Compare();
                    samples+=b.Samples;checks+=b.Comparisons;frames+=b.VerifiedFrames;transitions+=b.ChangedQ;
                }
                Check(b.TiedOff==98304+(flat?1024:0)&&b.DetachedReadBits==(key=="mx1"?5:0),"omission partition");
                if(key=="mx1"){
                    // Exercise every held address bit, a stalled request, and
                    // reverse stepping against an independent teaching run.
                    c.Load(Asm.CompileSystem(".wait 2\nori $t0, $zero, 124\nsw $t0, 0($zero)\nlw $t1, 0($zero)\naddu $t2, $t1, $t0"));
                    var f=c.F;
                    var addr=f.Dm!.Address.Select(y=>f.Units[f.Drivers[y]].A).ToArray();
                    var oracle=c.Fork();
                    int high=0,low=0,held=0,steps=0;
                    void Same(){
                        Check(f.Values.AsSpan().SequenceEqual(oracle.F.Values)&&
                              f.Preview.AsSpan().SequenceEqual(oracle.F.Preview),"teaching values after physical edge");
                        int value=(int)f.Word(addr);
                        high|=value;low|=~value&31;
                    }
                    Same();
                    while(!c.End&&steps++<24){
                        if(c.Held)held++;
                        oracle.Tick();c.Tick();Same();
                    }
                    Check(c.End&&oracle.End&&held==4&&high==31&&low==31,"all private read history bits exercised");
                    while(c.History.Count>0){oracle.Undo();c.Undo();Same();}
                    // Neither an accidental new state bit nor a bad reference
                    // next address may slip past the edge guard.
                    int blocked=0;
                    foreach(int y in addr.Append(f.Dm.Rows[0][0]).Append(f.MainRam[0].Rows[1][0])){
                        bool failed=false;f.Preview[y]^=1;
                        try{c.Tick();}catch(InvalidDataException){failed=true;}
                        finally{f.Preview[y]^=1;}
                        Check(failed&&b.Ticks==0&&c.History.Count==0&&f.ClockCount==0,"omitted bit mutation");
                        blocked++;
                    }
                    Same();Compare();
                    privateRead=new {addr,steps,held,high,low,blocked,reverse=steps};
                    Console.WriteLine($"PASS {key} {addr.Length} detached DM address bits, {steps} forward + reverse, {held} waits, {blocked} bad D values blocked");
                }
                // A deliberate disagreement must stop before the rising edge.
                c.Reset();
                if(c.End)throw new InvalidDataException("mutation needs one active edge");
                int retires=c.Retired;
                var first=b.Dies[0];int n=first.Storage[0].Q;
                byte initial=first.V[n];bool caught=false;int before=b.Ticks;
                first.V[n]^=1;
                try{c.Tick();}catch(InvalidDataException){caught=true;}
                first.V[n]=initial;
                Check(caught&&b.Ticks==before&&c.Retired==retires&&c.History.Count==0&&c.F.ClockCount==0,"wrong bit not blocked");
                c.Attach(null);
            }
            Scenario(MemoryPath.Linked);
            if(!extended&&mode!=Mode.Cache)Scenario(MemoryPath.Original);
            var files=Directory.GetFiles("Engine","*.cs").Select(n=>n.Replace('\\','/'))
                .Concat(new[]{"Layout/ClockBoard.cs","Layout/ClockDie.cs","Layout/Die.cs","Layout/PhysicalState.cs",
                   "Layout/Blueprint.cs","Models/cpu.json","Models/pipe.json","Models/lru.json","Checks/BoardChecks.cs"})
                .ToDictionary(n=>n,n=>Hash(n));
            File.WriteAllText($"Evidence/{key}.boot.json",JsonSerializer.Serialize(new{result="PASS",key,flat,layouts,files,
                storage,ops,serial,clocks,submits,frames,cold,back,eliminated,samples,checks,loaded,transitions,privateRead,mutation=true}));
            Console.WriteLine($"PASS {key} {cold} cold boots, {clocks} clocks {submits} commits, {storage} FFs, {checks} comparisons, {back} reverse, {loaded} D during serial boot, mutation blocked.");
        }
    }
}

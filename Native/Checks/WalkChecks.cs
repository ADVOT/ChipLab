using ChipLab.Engine;
using System.Text.Json;
using System.Security.Cryptography;

static partial class SiliconChecks
{
    public static void Walks(string models){
        int instructions=0,stages=0,buses=0,edges=0,commits=0,holds=0,flushed=0,faults=0,addu=0,isolated=0,profiles=0;
        void Check(bool good,string name){if(!good)throw new InvalidDataException("动态指令 "+name);}
        void Verify(Computer c,int token){
            var f=c.F;
            int count=c.History.Count;long before=f.Revision;var bits=(byte[])f.Values.Clone();
            var story=new InstructionWalk(c,token);
            Check(f.Revision==before&&c.History.Count==count&&bits.SequenceEqual(f.Values),"read-only");
            Check(story.Complete&&story.Token==token,"finish");
            if(c.Isolated){isolated++;Check(story.Steps.Count==5&&story.LastCycle==token,"Cache");}
            else instructions++;
            if(story.Steps[^1].Retired)commits++;
            if(story.Steps[^1].Squashed)flushed++;
            if(story.Result=="异常")faults++;
            var copy=c.Fork();
            foreach(var step in story.Steps){
                stages++;copy.Seek(step.Cycle-1);
                if(!copy.Isolated)Check(copy.Slots[step.Stage].Token==token,"fetch token");
                if(step.Repeated)holds++;
                Check(step.Buses.Length>0,"empty "+step.Caption);
                foreach(var bus in step.Buses){
                    buses++;
                    Check(copy.F.Word(bus.Wires)==bus.Value&&Fabric.Read(bus.Wires,copy.F.PreviousLevels)==bus.Previous,
                        step.Caption+" "+bus.Label);
                    foreach(int wire in bus.Wires)Check(copy.F.Drivers[wire]!=-3,"unbound");
                }
                if(step.Stage==2&&story.Slot.Label.StartsWith("addu ")&&step.Buses.FirstOrDefault(x=>x.Label=="Sum") is {} sum){
                    uint a=step.Buses.First(b=>b.Label=="ALU A").Value,b=step.Buses.First(b=>b.Label=="ALU B").Value;
                    uint cin=0,carry=0;
                    for(int k=0;k<32;k++){
                        uint input=((a>>k)&1)+((b>>k)&1)+cin;
                        cin=input>>1;carry|=cin<<k;
                    }
                    Check(sum.Value==unchecked(a+b)&&step.Buses.First(x=>x.Label=="C1…C32").Value==carry,"actual carry wires");addu++;
                }
            }
            copy.Seek(story.LastCycle);var edge=copy.History[^1];edges++;
            if(!c.Isolated){
                bool done=edge.Committed&&edge.Slots[4].Token==token;
                Check(done==story.Steps[^1].Retired,"commit marker");
                Check(!copy.Slots.Any(s=>s.Token==token),"token survived");
            }
        }
        foreach(var mode in Enum.GetValues<Mode>()){
            if(mode==Mode.Cache){
                var mem=Computer.Create(models,mode,Asm.Compile(Asm.Demos[0].Source));
                while(!mem.End){Verify(mem,mem.Cycle);mem.Tick();}
                continue;
            }
            foreach(var ext in new[]{false,true}){
                var demos=ext?Asm.SystemDemos:Asm.Demos;
                var images=demos.Select(q=>ext?Asm.CompileSystem(q.Source):Asm.Compile(q.Source)).ToArray();
                var c=Computer.Create(models,mode,images[0],MemoryPath.Linked,ext);profiles++;
                foreach(var (i,image) in images.Index()){
                    c.Load(image);
                    if(ext&&i==3)c.Schedule(2,new(0,true),7);
                    var seen=new HashSet<int>();
                    while(!c.End&&c.Cycle<200){
                        int t=c.Slots[0].Token;
                        if(t>0&&seen.Add(t))Verify(c,t);
                        c.Tick();
                    }
                    Check(c.End,"demo limit "+i+" "+mode);
                    var last=c.History.LastOrDefault(h=>h.Committed);
                    if(last!=null){
                        int t=last.Slots[4].Token;
                        var past=new InstructionWalk(c,t);
                        Check(past.LastCycle==last.Cycle&&past.Steps.All(s=>s.Recorded),"history");
                    }
                }
            }
            var classic=Computer.Create(models,mode,Asm.Compile(Asm.Demos[0].Source),MemoryPath.Original);
            classic.EdgeStep();Verify(classic,InstructionWalk.Choose(classic,1));Check(classic.F.High,"clock phase");
        }
        Check(addu>0&&flushed>0&&holds>0&&faults>0&&isolated>0,"coverage");
        var result=new{status="PASS",profiles,instructions,addu,isolated,stages,buses,edges,commits,holds,flushed,faults,
            sources=Directory.GetFiles("Engine","*.cs").Select(p=>p.Replace('\\','/'))
                .Concat(new[]{"Checks/WalkChecks.cs","Models/cpu.json","Models/lru.json","Models/pipe.json"}).Order()
                .ToDictionary(p=>p,p=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))).ToLowerInvariant())};
        File.WriteAllText("Evidence/walks.json",JsonSerializer.Serialize(result));
        Console.WriteLine($"PASS {instructions} dynamic instructions · {addu} addu · {isolated} isolated requests · {stages} views · {buses} samples · {commits} commits · {holds} repeated · {flushed} squashed · {faults} exceptions");
    }
}

using System.Text.Json;
using System.IO.Compression;
using ChipLab.Engine;
using ChipLab.Silicon;
using System.Security.Cryptography;

static partial class SiliconChecks
{
    public static void CompareSamples(string models,bool silicon,bool flat){
        static void Need(bool b,string s){if(!b)throw new InvalidDataException(s);}
        static string Hash(string file){using var f=File.OpenRead(file);return Convert.ToHexStringLower(SHA256.HashData(f));}
        var suite=ReplayFixture.Read("Evidence");
        var scans=new List<object>();
        int tests=0,demos=0,retirements=0;
        static bool Same(uint[][] a,uint[][] b)=>a.Length==b.Length&&a.Zip(b).All(p=>p.First.SequenceEqual(p.Second));
        string sample="ori $t0,$zero,17\nsw $t0,132($zero)\nlw $s1,4($zero)\nlw $s2,132($zero)\nsw $s2,135($zero)\nlw $s3,132($zero)";
        var baseImage=Asm.Compile(sample);
        var data=new[] {new ProgramTrial("地址别名",baseImage,MemoryPath.Original,[]),
            new ProgramTrial("写分配",baseImage,MemoryPath.Linked,[]),
            new ProgramTrial("系统翻译",Asm.CompileSystem(Asm.SystemDemos[1].Source),MemoryPath.Linked,[])};
        void Verify(ProgramComparison pair){
            var err=pair.Disagreement;
            Need(pair.Complete,"test "+pair.Spec.Title+" : "+err+" "+pair.Boundary);
            retirements+=pair.View.Commits.Length;tests++;
            if(pair.Spec.Program==baseImage){
                var last=pair.View.Commits[^1];
                Need(last[2+17]==(pair.Spec.Linked?0u:17u)&&last[2+18]==17&&last[2+19]==17,"memory mapping");
            }
        }
        if(!silicon&&!flat){
            foreach(var batch in data){
                var cores=new[]{Mode.Single,Mode.Pipeline}.Select(how=>Computer.Create(models,how,batch.Program,batch.Memory,batch.SystemCore)).ToArray();
                ProgramComparison Check(ProgramTrial r)=>ProgramComparison.Verify(r,cores[0],cores[1]);
                Verify(Check(batch));
                foreach(var demo in batch.SystemCore?Asm.SystemDemos:Asm.Demos){
                    var image=batch.SystemCore?Asm.CompileSystem(demo.Source):Asm.Compile(demo.Source);
                    Verify(Check(batch with{Title=demo.Title,Program=image}));demos++;
                }
                Console.WriteLine($"PASS {batch.Profile} {demos} cumulative demo cases");
                if(!batch.SystemCore){
                    var loop=Check(batch with{Program=Asm.Compile("cycle: addiu $t0,$t0,1\nj cycle"),MaxCommits=32});
                    Need(loop.Limited&&!loop.Complete&&loop.Disagreement==null&&loop.View.Commits.Length==32,"infinite program label");
                    continue;
                }
                var absolute=Check(batch with{Program=Asm.CompileSystem("addiu $t0,$zero,7\naddiu $t1,$t0,3\naddiu $t2,$t1,1\n.kernel\neret"),
                    Inputs=[new(2,new ExternalPins(1,false))]});
                Need(!absolute.HasOracle&&!absolute.Complete&&absolute.Exhausted&&absolute.Disagreement!=null,"absolute interrupt comparison must disclose offset");
                foreach(var fx in suite){
                    var inputs=Enumerable.Range(1,fx.Clocks.Max()).Where(n=>(fx.Busy>>((n-1)&31)&1)!=0)
                        .Select(n=>new KeyValuePair<int,ExternalPins>(n,new ExternalPins(0,true))).ToArray();
                    var pair=Check(batch with{Title=fx.Name,Program=fx.Program(),Inputs=inputs});
                    Verify(pair);
                    var q=pair.View;
                    Need(q.Clocks.SequenceEqual(fx.Clocks)&&Same(q.Commits,fx.Commits)&&Same(q.Requests,fx.Requests)&&
                         Same(q.Faults,fx.Faults)&&q.FinalCP.SequenceEqual(fx.FinalCP)&&q.FinalRAM.SequenceEqual(fx.FinalRAM)&&
                         Same(q.Entries,fx.Entries),"Python instruction oracle mismatch "+fx.Id);
                    if(fx.Id%60==59)Console.WriteLine($"PASS {fx.Id+1} dynamic traces, including pins and independent Python comparison");
                }
            }
        }else{
            foreach(var trial in data.Where(q=>!flat||q.SystemCore)){
                var pair=ProgramComparison.Run(trial,models,"Silicon",flat?TrialMode.SoC:TrialMode.Board);
                Verify(pair);
                using var output=new MemoryStream();pair.Export(output);
                output.Position=0;using var zip=new ZipArchive(output,ZipArchiveMode.Read);
                Need(zip.Entries.Count==7&&pair.Results.All(a=>a.Physical is {Comparisons:>0,Samples:>0} &&
                    a.Physical.Serial==(trial.SystemCore?2048:1024)),"physical test");
                scans.Add(new{trial.Fingerprint,pair.View.Clocks,readings=pair.Results.Select(x=>x.Physical)});
                Console.WriteLine($"PASS {pair.Label} {trial.Profile} {string.Join('/',pair.View.Clocks)} clocks, {pair.Results.Sum(n=>n.Physical!.Samples)} samples");
            }
        }
        string tag=flat?"soc":silicon?"board":"logic";
        string[] files=["Evidence/replays.gz","Layout/InstructionReference.cs","Layout/ProgramComparison.cs",
            "Layout/ClockBoard.cs","Layout/ClockDie.cs","Checks/ComparisonChecks.cs"];
        File.WriteAllText($"Evidence/compare-{tag}.json",JsonSerializer.Serialize(new{result="PASS",tag,scans,tests,demos,retirements,
            files=files.ToDictionary(f=>f,Hash)},new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine($"PASS comparison {tests} programs and {retirements} architectural commits");
    }
}

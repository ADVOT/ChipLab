using System.Text.Json;
using ChipLab.Engine;
using ChipLab.Silicon;
static partial class SiliconChecks
{
    public static void EpcCheck(string folder,string[] keys){
        foreach(var k in keys){
            var die=new Die(Path.Combine("Silicon",k+".die.gz"));
            var x=new EpcExperiment(die,"Silicon","Evidence",folder);
            var c=Computer.Create(folder,x.Pipelined?Mode.Pipeline:Mode.Single,EpcExperiment.Image(0),extended:true);
            for(int n=0;n<4;n++){
                c.Load(EpcExperiment.Image(n));x.Trigger(c,n);
                var rows=x.Samples[n];
                for(int j=6;j>=0;j--){
                    var ref0=rows[j];c.Seek(ref0.Cycle-1);
                    if(c.F.Sys("wb_pc")!=ref0.Pc||c.F.Sys("epc")!=ref0.Before||c.F.Sys("cause")!=ref0.Cause||
                         (c.F.Sys("interrupt")==1)!=ref0.Irq)throw new InvalidOperationException($"EXL rewind {n} {j}");
                    c.EdgeStep();
                    if(c.F.Sys("epc")!=ref0.After)throw new InvalidOperationException($"EXL rising edge {n} {j}");
                    c.ReverseEdge();
                }
            }
            File.WriteAllText(Path.Combine("Evidence",k+".exception-check.json"),JsonSerializer.Serialize(
                new{key=k,result="PASS",atlas=die.Hash,gds=die.Report.Gds,views=x.Evidence.Reports,
                    edges=x.ClockEdges,probes=x.LevelChecks,rewind=28,paths=x.Paths.Select(w=>w.Path.Length),
                    gates=x.Paths.Select(w=>w.Finish.Title(die)),inst=x.Route?.Name,rows=x.Samples}));
            Console.WriteLine($"PASS {k} EXL 4 scenarios · 28 commits · {x.ClockEdges} cycles · {x.LevelChecks} digital checks · {x.Paths.Length} electrode paths");
        }
    }
}

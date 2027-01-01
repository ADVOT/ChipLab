using ChipLab.Engine;
using ChipLab.Silicon;
using System.Text.Json;
using System.Security.Cryptography;

static partial class SiliconChecks
{
    // Do not use Fork() here. The EXTERNAL instruction loader, actual routed
    // D pins and board clock are the only path by which the machine may advance.
    public static void ClockSuite(string folder,string[] keys){
        static string Hash(string path){
            using var s=File.OpenRead(path);
            return Convert.ToHexStringLower(SHA256.HashData(s));
        }
        var fixtures=ReplayFixture.Read("Evidence");
        foreach(var key in keys){
            bool flat=key is "mx1" or "mx5";
            bool pipe=key switch{
                "corex" or "mx1"=>false,"pipex" or "mx5"=>true,_=>throw new ArgumentException(key)};
            var c=Computer.Create(folder,pipe?Mode.Pipeline:Mode.Single,fixtures[0].Program(),MemoryPath.Linked,true);
            var layouts=new Dictionary<string,string>();
            Die Read(string name){
                var die=new Die("Silicon/"+name+".die.gz");
                layouts[name]=die.Hash;
                return die;
            }
            var board=new ClockBoard(c.F,flat,Read);
            c.Attach(board);
            long comparisons=0,signals=0,serial=0,changes=0,sampled=0,frames=0;
            int commits=0,clocks=0,traps=0,accesses=0,held=0;
            List<int[]> totals=[];
            var started=System.Diagnostics.Stopwatch.StartNew();
            foreach(var item in fixtures){
                var trace=item.Check(c,isolated:false);
                if(!item.Matches(c)||board.Processor?.SerialPulses!=2048||board.Ticks!=c.History.Count||
                    board.Ticks!=trace.Timing.Length||board.VerifiedFrames<board.Ticks+1||
                    board.Samples!=(long)board.Ticks*board.OnCount||board.OneDie!=flat)
                    throw new InvalidDataException(key+" incomplete board "+item.Id);
                foreach(var s in board.Sockets){
                    s.Map.Compute();
                    if(!s.Chip.V.AsSpan().SequenceEqual(s.Map.Signals))
                        throw new InvalidDataException($"{key} #{item.Id} {s.Tag} final physical wires disagree");
                    signals+=s.Chip.V.Length;
                }
                comparisons+=board.Comparisons;
                serial+=board.Processor.SerialComparisons;
                changes+=board.ChangedQ;sampled+=board.Samples;frames+=board.VerifiedFrames;
                commits+=trace.Commits.Length;clocks+=board.Ticks;
                traps+=trace.Faults.Length;accesses+=trace.Accesses.Length;held+=trace.Held;
                totals.Add([item.Id,board.Ticks,trace.Commits.Length,trace.Faults.Length,trace.Accesses.Length,trace.Held]);
                if(totals.Count%50==0)Console.WriteLine($"{key} {totals.Count} programs, {clocks} clocks, {started.Elapsed.TotalSeconds:F1}s");
            }
            var files=Directory.GetFiles("Engine","*.cs").Select(n=>n.Replace('\\','/'))
                .Concat(new[]{"Layout/ClockBoard.cs","Layout/ClockDie.cs","Layout/Die.cs","Layout/PhysicalState.cs",
                    "Layout/Blueprint.cs","Layout/Replay.cs","Checks/ClockSuite.cs","Evidence/replays.gz",
                    "Evidence/replays.json","Models/cpu.json","Models/pipe.json","Models/lru.json"})
                .Concat(layouts.Keys.Select(k=>"Silicon/"+k+".die.gz")).ToDictionary(n=>n,n=>Hash(n));
            File.WriteAllText($"Evidence/{key}.clock-suite.json",JsonSerializer.Serialize(new{
                result="PASS",key,flat,layouts,files,programs=fixtures.Length,commits,clocks,traps,accesses,held,
                comparisons,serial,sampled,changes,signals,frames,totals,storage=board.OnCount,
                shift=2048*fixtures.Length}));
            Console.WriteLine($"PASS {key} {clocks} routed clocks {commits} commits, {traps} traps, {accesses} memory operations, {comparisons} comparisons, {signals} final nets.");
        }
    }
}

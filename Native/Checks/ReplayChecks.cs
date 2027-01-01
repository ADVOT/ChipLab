using ChipLab.Engine;
using ChipLab.Silicon;
using System.Text.Json;
using System.Security.Cryptography;

static partial class SiliconChecks
{
    public static void Replays(string folder){
        var suite=ReplayFixture.Read("Evidence");
        var systems=new[]{Mode.Single,Mode.Pipeline}.Select(m=>Computer.Create(folder,m,suite[0].Program(),extended:true)).ToArray();
        int total=0,topics=0;
        foreach(var item in suite.OrderBy(p=>p.Id==58?-1:p.Id)){
            var traces=systems.Select(c=>item.Check(c)).ToArray();
            if(systems.Any(c=>c.Cycle!=1||c.History.Count!=0||c.Stimulus.Any()))throw new InvalidDataException("preview affected the debugger");
            if(item.Family=="replace"){
                foreach(var trace in traces){
                    var writes=trace.Commits.Where(c=>c.Issue.Word==0x42000006).Select(c=>c.Issue.Target).ToArray();
                    uint set=(item.Main[0]>>8)&3;
                    if(!writes.SequenceEqual(new[]{set,set+4,set+4}))throw new InvalidDataException("wrong LRU group");
                    topics++;
                }
            }
            if(item.Id==58)Console.WriteLine($"P58 second tlbwr SC C{traces[0].Commits[9].Issue.Cycle}, PIPE C{traces[1].Commits[9].Issue.Cycle}");
            total+=item.Commits.Length;
        }
        string Hash(string file)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
        var files=new[]{"Layout/Replay.cs","Checks/ReplayChecks.cs","Evidence/replays.gz","Evidence/replays.json","Evidence/stress.json"};
        File.WriteAllText("Evidence/replay-checks.json",JsonSerializer.Serialize(new{result="PASS",programs=suite.Length,commits=total,topics,inputs=files.ToDictionary(x=>x,Hash)}));
        Console.WriteLine($"PASS preview {suite.Length} × 2 • {total} aligned commits • {topics} TLB sequences");
    }
}

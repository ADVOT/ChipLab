using ChipLab.Silicon;
using System.Text.Json;

static partial class SiliconChecks
{
    public static void ReachReplay(string[] keys){
        foreach(var key in keys){
            var d=new Die($"Silicon/{key}.die.gz");
            var book=new ActivationBook(d,"Evidence");var cut=new GateCut(book,"Evidence");
            var audit=new ReachReview(cut,"Evidence");var p=audit.Proof;
            if(p.Both!=book.Meta.Both+audit.Data.Hits.Count||p.Fixed!=book.Meta.Constant+cut.Info.Fixed+audit.Blocked.Count)
                throw new InvalidDataException("稳态分类不符");
            int samples=0,moments=0;var programs=new List<int>();
            foreach(var group in audit.Data.Hits.Values.GroupBy(w=>w.Trial)){
                var w=group.OrderBy(w=>w.Cycle).Last();
                var line=new ReachTimeline(audit,w.Device);
                foreach(int e in new[]{0,line.TargetEdge,line.End,Math.Min(line.End,2049),line.End/2,line.TargetEdge}.Distinct()){
                    var frames=line.Window(e);
                    if(frames.Single(x=>x.Edge==e).Edge!=e||frames.Zip(frames.Skip(1)).Any(t=>t.Second.Edge!=t.First.Edge+1))
                        throw new InvalidDataException("时钟索引错误");
                    moments+=frames.Length;
                }
                var actual=audit.Data.Seek(w.Device);
                var sample=line.Window(line.TargetEdge).Single(r=>r.Edge==line.TargetEdge);
                if(actual.Vector!=sample.Vector||actual.Changes!=sample.Changes&&sample.High)
                    throw new InvalidDataException("从复位运行的检测结果有误");
                programs.Add(w.Trial);samples++;
            }
            string[] paths=["Checks/ReachTests.cs","Layout/ReachReview.cs","Layout/ReachTimeline.cs",$"Evidence/{key}.reach-check.json"];
            var data=new{key,atlas=d.Hash,gds=d.Report.Gds,result="PASS",samples,moments,programs,
                devices=audit.Data.Hits.Count,excluded=audit.Blocked.Count,files=paths.ToDictionary(k=>k,ReachFile.Hash)};
            File.WriteAllText($"Evidence/{key}.reach-play.json",JsonSerializer.Serialize(data));
            Console.WriteLine($"PASS {key} {samples} hit programs from cold boot, {moments} randomly accessed moments, {audit.Blocked.Count} MOS excluded by induction.");
        }
    }
}

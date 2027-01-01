using ChipLab.Silicon;
using System.Text.Json;
using System.Security.Cryptography;
static partial class SiliconChecks
{
    public static void GateCuts(string[] keys){
        static string Sha(string path){
            using var f=File.OpenRead(path);return Convert.ToHexStringLower(SHA256.HashData(f));
        }
        foreach(string key in keys){
            var d=new Die($"Silicon/{key}.die.gz");
            var book=new ActivationBook(d,"Evidence");var cut=new GateCut(book,"Evidence");var h=cut.Info;
            int count=cut.VerifyAll();
            string[] files=["Layout/GateCut.cs","Checks/GateCutTests.cs","Layout/ActivationBook.cs","Layout/PhysicalState.cs",
                "Layout/Die.cs",$"Evidence/{key}.cut.json",$"Evidence/{key}.live.json"];
            var cert=new{result="PASS",key,gds=h.Gds,live=h.Live,sha=cut.Sha,fixedGates=h.Fixed,verified=count,frames=h.Frames,
                files=files.ToDictionary(k=>k,Sha)};
            File.WriteAllText($"Evidence/{key}.cut-replay.json",JsonSerializer.Serialize(cert));
            Console.WriteLine($"PASS {key} {h.Frames} static cut models, {count} target transitions re-evaluated, {h.Fixed} excluded, no CPU reachability claim.");
        }
    }
}

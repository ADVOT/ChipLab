using ChipLab.Silicon;
using System.Security.Cryptography;
using System.Text.Json;
static partial class SiliconChecks
{
    public static void Cold(string[] keys){
        foreach(string key in keys){
            var d=new Die($"Silicon/{key}.die.gz");
            var die=new ClockDie(d);uint[] words=new uint[die.Image.Length/32];
            var rng=new Random(3876321);for(int j=0;j<words.Length;j++)words[j]=(uint)rng.NextInt64(0,1L<<32);
            long checks=0;
            void History(){
                if(die.SerialPulses!=32*words.Length)throw new InvalidDataException("serial length");
                for(int p=0;p<=die.SerialPulses;p++)for(int i=0;i<die.Image.Length;i++){
                    int n=die.Image.Length-p+i;
                    int want=i<p?(int)(words[n/32]>>(n%32)&1):-1;
                    if(die.Shifted(p,i)!=want)throw new InvalidDataException($"shift history p {p} bit {i}");
                    checks++;
                }
            }
            die.ColdLoad(words);History();
            var snapshot=(byte[])die.V.Clone();
            die.ColdLoad(words,true);History();
            if(!die.V.SequenceEqual(snapshot))throw new InvalidDataException("initial state changed boot result");
            string Hash(string file)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant();
            File.WriteAllText($"Evidence/{key}.cold.json",JsonSerializer.Serialize(new{
                result="PASS",key,atlas=d.Hash,checks,seeds=2,pulses=die.SerialPulses,ff=die.Storage.Length,
                cone=die.LoadLogic,compared=2*die.SerialComparisons,
                files=new[]{"Layout/ClockDie.cs","Layout/Die.cs","Checks/ColdChecks.cs"}.ToDictionary(n=>n,Hash)}));
            Console.WriteLine($"PASS cold load {key} {die.LoadLogic} shift operations, {die.SerialPulses} serial edges, {die.Storage.Length} FFs, {die.SerialComparisons} comparisons");
        }
    }
}

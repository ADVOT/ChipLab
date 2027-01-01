using ChipLab.Engine;
using ChipLab.Silicon;

static partial class SiliconChecks
{
    public static void Edges(string folder)
    {
        foreach(var m in Enum.GetValues<Mode>()){
            var c=Computer.Create(folder,m,Asm.Compile(Asm.Demos[0].Source));
            var f=c.F;
            var states=new List<byte[]>();
            while(!c.End&&states.Count<24){
                states.Add((byte[])f.Values.Clone());
                int n=c.Retired;
                if(!c.EdgeStep()||!f.High||f.ClockCount!=states.Count||!states[^1].SequenceEqual(f.PreviousLevels))
                    throw new InvalidOperationException("Rising edge does not match clock "+m);
                int commits=c.Retired;
                var stable=f.Values.ToArray();
                if(!c.EdgeStep()||f.High||commits!=c.Retired||f.ClockCount!=states.Count)throw new Exception("falling edge");
                stable[f.Source.Clk]=0;
                if(!stable.SequenceEqual(f.Values))throw new Exception("state changed on falling edge");
            }
            for(int j=states.Count-1;j>=0;j--){
                c.ReverseEdge();
                if(!f.High)throw new Exception("undo falling");
                c.ReverseEdge();
                if(!states[j].SequenceEqual(f.Values)||!states[Math.Max(j-1,0)].SequenceEqual(f.PreviousLevels))
                    throw new InvalidDataException("Clock reconstruction "+m+" "+j);
            }
            Console.WriteLine($"PASS {m}: {states.Count} rising and falling edge pairs. Undo recovers all prior electrical vectors.");
        }
    }
}

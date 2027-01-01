using ChipLab.Silicon;
using System.Security.Cryptography;
using System.Text.Json;

static partial class SiliconChecks
{
    public static void VolumeTest(string[] keys){
        static string Hash(string p)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p)));
        var models=HeightProfile.Load("Silicon/stack.json");
        var process=ProcessData.Load("Silicon");
        if(keys.Length==0)keys=Directory.GetFiles("Silicon","*.die.gz").Select(p=>Path.GetFileName(p).Split('.')[0]).Order().ToArray();
        foreach(var k in keys){
            var d=new Die($"Silicon/{k}.die.gz");
            var groups=new HashSet<(int,int)>();
            int boxes=0,devices=0,channel=0,flanks=0,shared=0,tied=0;
            var zsets=models.Select(p=>new VolumeStack(d,p,process)).ToArray();
            foreach(var c in d.Chips){
                int id=c.MasterId;
                var terms=zsets[0].Terminals[id];terms.Verify(c);
                flanks+=2*c.M.Mos.Length;shared+=terms.Shared;tied+=terms.Tied;
                if(groups.Add((id,c.Flip)))foreach(var set in zsets){
                    var master=set.Templates[id];
                    for(int j=0;j<c.M.Mos.Length;j++){
                        var t=c.M.Mos[j];var target=c.DeviceBox(j);
                        var members=master.Where(b=>b.Mos==j).ToArray();
                        var ch=members.Single(b=>b.Material==MaterialTag.Channel);
                        if(c.Transform(ch.XY)!=target||ch.Node!=t.Gate||ch.Top!=0)throw new InvalidDataException("channel registration");
                        var gate=members.Where(p=>p.Material==MaterialTag.Gate).ToArray();
                        var ox=members.Where(p=>p.Material==MaterialTag.Oxide).ToArray();
                        if(VolumeStack.Minus(target,gate.Select(p=>c.Transform(p.XY))).Any()||gate.Length==0||gate.Length!=ox.Length)
                            throw new InvalidDataException("gate registration");
                        foreach(var p in gate){
                            var window=c.Transform(p.XY);
                            if(StackPatch.Meet(target,window)!=window||p.Node!=t.Gate||
                               !ox.Any(o=>p.XY==o.XY&&o.Bottom==0&&o.Top==p.Bottom&&o.Top==process.Oxides[t.Model].EquivalentNm))
                                throw new InvalidDataException("oxide registration");
                        }
                        if(!members.Any(p=>p.Material==MaterialTag.GateBody&&p.Node==t.Bulk&&p.XY==ch.XY))
                            throw new InvalidDataException("body registration");
                        channel++;
                    }
                }
                for(int j=0;j<c.M.Mos.Length;j++){
                    var a=c.DeviceBox(j);
                    if(d.LocateDevice(c.FirstDevice+j)!=c.Index||a.Width!=c.M.Mos[j].Rect.Width||a.Height!=c.M.Mos[j].Rect.Height)
                        throw new InvalidDataException("3D pick index "+c.Name);
                    devices++;
                }
                boxes=checked(boxes+zsets[0].Templates[id].Length);
            }
            if(devices!=d.Report.Transistors||channel<=0||boxes<devices)throw new InvalidDataException("volume inventory");
            var sources=new[]{"Silicon/stack.json","Silicon/materials.json","Layout/StackModel.cs","Layout/Die.cs",
                "Layout/VolumeStack.cs","Layout/ActiveEdges.cs","Checks/VolumeChecks.cs"}.ToDictionary(p=>p,Hash);
            File.WriteAllText("Evidence/"+k+".volume.json",JsonSerializer.Serialize(new{
                result="PASS",key=k,gds=d.Report.Gds,atlas=d.Hash,devices,profiles=models.Length,orientations=groups.Count,
                templatesChecked=channel,localPrisms=boxes,flanks,shared,tied,sources
            },new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"PASS {k} {devices:N0} placed MOS, {flanks:N0} D/S edges, {shared:N0} shared rectangles, {channel:N0} oriented channels (two height profiles), {boxes:N0} instanced local prisms.");
        }
    }
}

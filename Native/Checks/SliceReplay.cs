using ChipLab.Silicon;
using ChipLab.Engine;
using System.Security.Cryptography;
using System.Text.Json;
static partial class SiliconChecks
{
    public static void SliceReplay(string folder,string[] keys){
        string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        foreach(string id in keys){
            bool flat=id is "mx1" or "mx5";
            bool extended=flat||id is "corex" or "pipex";
            bool pipe=id is "pipe" or "pipex" or "mx5";
            var demo=Asm.Demos[1];
            var c=Computer.Create(folder,pipe?Mode.Pipeline:Mode.Single,extended?Asm.CompileSystem(demo.Source):Asm.Compile(demo.Source),extended:extended);
            var b=new ClockBoard(c.F,flat,key=>new Die($"Silicon/{key}.die.gz"));c.Attach(b);
            var slot=b.Placed(id)!;var d=slot.Chip.Die;
            byte[] initial=[];
            while(!c.End&&c.Cycle<12&&c.Slots[2].Pc!=Asm.Base+12){initial=(byte[])slot.Chip.V.Clone();c.Tick();}
            if(c.Slots[2].Ir!=0x012A4021)throw new InvalidDataException("addu");
            var final=slot.Chip.V.ToArray();
            int clock=c.Cycle,wb=-1;
            while(!c.End&&c.Cycle<40){
                var x=c.Tick();
                if(x is {Committed:true,WriteReg:8,WriteData:0x80000000})wb=x.Cycle;
            }
            if(wb<clock||c.F.Gpr(8)!=0x80000000||c.F.RamWord(0)!=0x80000000)throw new InvalidDataException("retirement");
            string root="../ASIC/runs/"+id+"/slice";
            string delays=Hash("Silicon/"+id+".delay.gz"),magic=Hash("Silicon/"+id+".magic.gz");
            var paths=Directory.GetDirectories(root).Where(s=>File.Exists(s+"/verified.json")).OrderBy(s=>Path.GetFileName(s)=="tt"?0:1).ThenBy(s=>s).ToArray();
            ExtractedTrace? baseline=null;
            foreach(string dir in paths){
                var name=Path.GetFileName(dir);bool pulse=name.StartsWith("no");
                string corner=pulse?"tt":name;
                using var doc=JsonDocument.Parse(File.ReadAllBytes(dir+"/verified.json"));var report=doc.RootElement;
                var a=new ExtractedTrace(d,"Silicon",corner,report.GetProperty("trace").GetString(),pulse?name:"");
                var s=a.Header.Slice!;
                if(report.GetProperty("result").GetString()!="PASS"||s.Program!=demo.Source||s.Clock!=clock||s.Submitted!=wb||
                   s.Delay!=delays||s.Origin!=magic||report.GetProperty("samples").GetInt32()!=a.Count)
                    throw new InvalidDataException("stale experiment");
                if(name=="tt")baseline=a;
                double vdd=a.Header.Vdd;
                int nodes=0,transistors=0,weak=0,floating=0,edges=0,changed=0;
                foreach((int t,byte[] levels) in new[]{(0,initial),(a.Count-1,final)}){
                    foreach(int j in a.Channels.Keys){
                        var cell=d.Chips[j];var m=cell.M;
                        var vector=cell.State(levels);
                        var kind=DriveStrength.Classify(m,vector);
                        double Volts(int i)=>a.Value(a.PointOf(cell,i),t);
                        for(int i=0;i<m.Nodes.Length;i++){
                            if(i>=m.Pins.Length&&!m.Mos.Any(tx=>tx.Gate==i)&&kind[i]!=LinkKind.Driven){
                                if(kind[i]==LinkKind.Floating)floating++;else weak++;
                                continue;
                            }
                            if(vector[i]<0||Math.Abs(Volts(i)-vector[i]*vdd)>.2*vdd+.000051)
                                throw new InvalidDataException($"voltage mismatch {cell.Name} {m.Nodes[i]} t{t}");
                            nodes++;
                        }
                        foreach(var tx in m.Mos){
                            if(tx.Conducts(vector)!=((Volts(tx.Gate)>.5*vdd)!=tx.P))throw new InvalidDataException("gate "+tx.Id);
                            transistors++;
                        }
                    }
                }
                if(transistors!=2*s.Mos||floating!=a.Header.Summary.FloatingExcluded||weak!=a.Header.Summary.PassLimited)
                    throw new InvalidDataException($"node classes {floating} and {weak}");
                double largest=0;
                foreach(var w in s.Outputs.Values){
                    int row=w.Row(a);var inst=d.Chips[d.ByName[w.Instance]];
                    int net=inst.Nets[inst.M.OutPins.Single()];
                    if(initial[net]!=w.Initial||final[net]!=w.Final)throw new InvalidDataException("wrong endpoint "+w.Tag);
                    int j=0;
                    for(int i=1;i<a.Count;i++){
                        double x=a.Value(row,i-1),y=a.Value(row,i),half=.5*vdd;
                        if((x<half)==(y<half))continue;
                        double time=a.Time[i-1]+(a.Time[i]-a.Time[i-1])*(half-x)/(y-x);
                        double diff=Math.Abs(w.Analog[j][0]-time);largest=Math.Max(largest,diff);
                        if(diff>.2||w.Analog[j][1]!=(y>x?1:0))throw new InvalidDataException("incorrect crossing "+w.Tag);
                        j++;
                    }
                    if(j!=w.Analog.Length)throw new InvalidDataException("missing crossing "+w.Tag);
                    edges+=j;
                }
                if(pulse){
                    var origin=baseline!.Header.Slice!;
                    var bits=name[2..].Split('-').Select(int.Parse).ToHashSet();
                    if(report.GetProperty("control").GetString()!=baseline.Hash||!a.Header.Labels.SequenceEqual(baseline.Header.Labels)||a.End!=baseline.End)
                        throw new InvalidDataException("control reference");
                    foreach(var (tag,baseWave) in origin.Inputs){
                        var evts=s.Inputs[tag];
                        if(evts.Length==baseWave.Length&&evts.Zip(baseWave).All(pair=>pair.First.SequenceEqual(pair.Second)))continue;
                        var owner=d.Chips[d.ByName[tag.Split(':')[0]]];
                        if(!bits.Contains(s.CellsByBit[owner.Name])||!tag.EndsWith(":B")||evts.Length!=1||baseWave.Length!=3||
                           evts[0][1]!=baseWave[0][1]||evts[0][1]!=baseWave[2][1])throw new InvalidDataException("unexpected pulse "+tag);
                        changed++;
                    }
                    if(changed!=bits.Count*2||changed==0)throw new InvalidDataException("wrong number of cut inputs");
                }
                int stages=0;
                for(int bit=0;bit<32;bit++){
                    var p=s.Find(a,bit,"P")!;var sum=s.Find(a,bit,"SUM")!;
                    if(p==null||sum==null||!sum.M.InPins.Any(pin=>s.Predecessor(a,sum,pin)==p))throw new InvalidDataException("P / SUM "+bit);
                    if(bit>0){
                        var cin=s.Find(a,bit-1,"OUT");
                        if(cin==null||!sum.M.InPins.Any(pin=>s.Predecessor(a,sum,pin)==cin))throw new InvalidDataException("CIN "+bit);
                    }
                    if(bit<31){
                        var co=s.Find(a,bit,"OUT");var g=s.Find(a,bit,"G");
                        if(co==null||g==null||!co.M.InPins.Any(pin=>s.Predecessor(a,co,pin)==g))throw new InvalidDataException("G "+bit);
                        if(bit>0){
                            var h=s.Find(a,bit,"H");
                            if(h==null||!co.M.InPins.Any(pin=>s.Predecessor(a,co,pin)==h)||
                               !h.M.InPins.Any(pin=>s.Predecessor(a,h,pin)==p)||!h.M.InPins.Any(pin=>s.Predecessor(a,h,pin)==s.Find(a,bit-1,"OUT")))
                                throw new InvalidDataException("propagate "+bit);
                        }
                    }
                    stages++;
                }
                var data=new{result="PASS",key=id,corner,variant=name,gds=d.Report.Gds,atlas=d.Hash,trace=a.Hash,
                    samples=a.Count,nodes,transistors,weak,floating,edges,largest,changed,clock,wb,stages,
                    files=new[]{"Layout/SliceInfo.cs","Layout/ExtractedTrace.cs","Checks/SliceReplay.cs"}.ToDictionary(n=>n,Hash)};
                File.WriteAllText($"Evidence/{id}.{name}.slice.json",JsonSerializer.Serialize(data));
                Console.WriteLine($"PASS {id} {name} · {nodes} rails {transistors} gates {edges} crossings error ≤ {largest:F4} ps · {changed} cut inputs");
            }
        }
    }
}

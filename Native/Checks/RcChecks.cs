using ChipLab.Silicon;
using System.Text.Json;
using System.Security.Cryptography;

static partial class SiliconChecks
{
    public static void Rc(string[] keys){
        string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        if(keys.Length==0)keys=Directory.GetFiles("Silicon","*.rc").Select(f=>Path.GetFileName(f).Split('.')[0]).Order().ToArray();
        if(keys.Length==0)throw new InvalidDataException("No RC data");
        foreach(string k in keys)Test(k);
        void Test(string k){
            var d=new Die($"Silicon/{k}.die.gz");
            var map=PortMap.Load(d,$"Silicon/{k}.ports.json");
            var atlas=new RcAtlas(d,map,$"Silicon/{k}.rc");
            var fixedWires=new Hardwired(d);
            int carry=-1;
            string carryFile=$"../verification/adder/{k}.json";
            if(k is "cpu" or "pipe" or "corex" or "pipex" or "mx1" or "mx5" or "alu" or "adder"){
                using var doc=JsonDocument.Parse(File.ReadAllBytes(carryFile));
                var trace=doc.RootElement;
                var row=trace.GetProperty("details")[0].GetProperty("rows").EnumerateArray()
                    .Single(a=>a.GetProperty("bit").GetInt32()==15&&a.GetProperty("signal").GetString()=="carry_out");
                carry=Array.IndexOf(d.Nets,row.GetProperty("net").GetString());
                if(carry<2||trace.GetProperty("atlas").GetString()!=d.Hash||
                    row.GetProperty("instance").GetString()!=d.Chips[d.Driver[carry]].Name||
                    fixedWires.Fixed[carry]>=0)throw new InvalidDataException("unverified C16");
            }
            var tests=new List<object>();
            var stats=new List<object>();
            for(int corner=0;corner<3;corner++){
                var cfg=atlas.Header.Variants[corner];
                int pins=0,nets=0,nodes=0,r=0,c=0,nchecks=0,big=0;
                double error=0,largestCap=0;int possibleHighC=0,fixedHighC=0,possibleFanout=0,fixedFanout=0;
                var selected=new (RcResult? Value,int Index)[6];
                void Sample(RcResult q,int i,string why){
                    var t=q.Tree;
                    if(i<=0||t.Nodes[i].Code< -1||q.MomentFs[i]<=0)throw new InvalidDataException("missing RC observation");
                    tests.Add(new{key=k,temporal=why,rc=cfg.Rc,pvt=atlas.Header.Liberty[q.Pvt].Id,rise=q.Rise,
                        net=t.Name,netId=t.Net,constant=fixedWires.Fixed[t.Net],drive=t.Label(0),sink=t.Label(i),momentFs=q.MomentFs[i],ground=t.Ground,
                        coupled=t.Coupled,loads=q.Loads,seriesOhms=t.Ohms[i],taps=t.Nodes.Length});
                }
                foreach(var t in atlas.Nets(corner)){
                    nodes+=t.Nodes.Length;r+=t.Edges.Length;c+=t.Neighbors.Length;
                    big=Math.Max(big,t.Nodes.Length);
                    if(t.Net!=nets+2)throw new InvalidDataException("RC network order");
                    nets++;
                    for(int j=0;j<t.Nodes.Length;j++)if(t.Nodes[j].Code>=-1)pins++;
                    bool held=fixedWires.Fixed[t.Net]>=0;
                    if(atlas.PinCount(t.Net)-1>12){if(held)fixedFanout++;else possibleFanout++;}
                    double peak=0;
                    for(int j=0;j<6;j++){
                        var sol=t.Solve(j>>1,(j&1)==0);
                        peak=Math.Max(peak,sol.Below[0]);
                        Span<double> sum=new double[t.Nodes.Length];
                        // Check the independent conductance equations G*t=C
                        // on every non-source node instead of repeating the
                        // solver's subtree-capacitance recurrence.
                        foreach(var link in t.Edges){
                            double flow=(sol.MomentFs[link.A]-sol.MomentFs[link.B])/link.Ohms;
                            sum[link.A]+=flow;sum[link.B]-=flow;
                        }
                        if(sol.MomentFs[0]!=0||Math.Abs(sol.Below[0]-sol.Loads-t.Ground-t.Coupled)>1e-7)
                            throw new InvalidDataException(t.Name+" input capacitance");
                        for(int i=1;i<t.Nodes.Length;i++){
                            nchecks++;
                            double x=Math.Abs(sum[i]-sol.Shunt[i]);
                            if(!double.IsFinite(x)||x>1e-7||sol.MomentFs[i]<0)throw new InvalidDataException($"{t.Name} {i} residual {x}");
                            error=Math.Max(error,x);
                            if(t.Nodes[i].Code< -1)continue;
                            var old=selected[j];
                            if(!held&&(old.Value==null||sol.MomentFs[i]>old.Value.MomentFs[old.Index]))selected[j]=(sol,i);
                            if(t.Net==carry&&t.Nodes[i].IsPin&&!d.Chips[t.Nodes[i].Cell].M.Auxiliary)Sample(sol,i,"addu.C16");
                        }
                    }
                    if(!held)largestCap=Math.Max(largestCap,peak);
                    if(peak>200){if(held)fixedHighC++;else possibleHighC++;}
                }
                if(cfg.Terminals!=pins||cfg.Nodes!=nodes||cfg.MaxNodes!=big||cfg.Resistors!=r||
                    cfg.Coupling*2!=c||nets!=d.Nets.Length-2||nchecks!=6*r)throw new InvalidDataException("SPEF coverage");
                foreach(var (solution,i) in selected){
                    var a=solution!;var timed=atlas.Read(a.Tree.Net,corner).Solve(a.Pvt,a.Rise);
                    if(!timed.MomentFs.SequenceEqual(a.MomentFs))throw new InvalidDataException("RC random access");
                    Sample(timed,i,"max-moment");
                }
                stats.Add(new{rc=cfg.Rc,nodes,resistors=r,coupling=c/2,nets,pins,nchecks,maxError=error,possibleHighC,possibleFanout,fixedHighC,fixedFanout,largestCap});
            }
            string report=Path.Combine("Evidence",k+".rc.json");
            File.WriteAllText(report,JsonSerializer.Serialize(new{result="PASS",key=k,atlas=d.Hash,rc=atlas.Hash,
                carry=carry<0?"":Hash(carryFile),constantCount=fixedWires.Fixed.Skip(2).Count(t=>t>=0),constants=Hash("Layout/Hardwired.cs"),solver=Hash("Layout/RcAtlas.cs"),harness=Hash("Checks/RcChecks.cs"),stats,tests}));
            Console.WriteLine($"PASS {k} {d.Nets.Length-2} networks × 3 RC × 3 PVT × 2 edges, {tests.Count} RC reference points.");
        }
    }
}

using ChipLab.Silicon;
using System.Text.Json;

static partial class SiliconChecks
{
    public static void Transient(string[] keys){
        foreach(string key in new[]{"basics","adder"}){
            foreach(string corner in new[]{"tt","ss","ff"}){
                string name=key+"."+corner;
                if(keys.Length>0&&!keys.Contains(name)&&!keys.Contains(key))continue;
                using var doc=JsonDocument.Parse(File.ReadAllBytes("../ASIC/runs/"+key+"/pex/"+corner+"/verified.json"));
                var report=doc.RootElement;
                var d=new Die("Silicon/"+key+".die.gz");
                var a=new ExtractedTrace(d,"Silicon",corner,report.GetProperty("trace").GetString());
                if(a.Header.Gds!=report.GetProperty("gds").GetString()||report.GetProperty("devices").GetInt32()!=d.Report.Transistors||
                   report.GetProperty("steps").GetInt32()!=a.Count||report.GetProperty("result").GetString()!="PASS")throw new InvalidDataException("ngspice provenance");
                int nodes=0,limited=0,floating=0,outside=0,transistors=0,portChecks=0,ncross=0,midpoint=0;
                var seq=a.Steps().ToArray();
                var nets=new byte[d.Nets.Length];nets[1]=1;
                // Independently clock and propagate the *placed GDS* graph.
                // Compare every unique gate and all logic MOS controls to
                // the actual quantized voltage archive used by the desktop.
                for(int n=0;n<seq.Length;n++){
                    var (start,iv,ov)=seq[n];
                    int t=a.At((n==seq.Length-1?a.End:seq[n+1].Ps)-200);
                    if(a.Time[t]<(n==seq.Length-1?a.End:seq[n+1].Ps)-200)t++;
                    if(t>=a.Count||a.Time[t]<=start)throw new InvalidDataException("sample outside step");
                    foreach(var (pin,v) in iv)nets[d.Header.Ports[pin]]=(byte)v;
                    void Solve(){
                        foreach(int j in d.Order){
                            var c=d.Chips[j];var state=c.State(nets);
                            foreach(int k in c.M.OutPins)nets[c.Nets[k]]=(byte)state[k];
                        }
                    }
                    Solve();
                    foreach(int j in d.Storage){
                        var c=d.Chips[j];int q=c.Nets[c.M.OutPins.Single()];
                        if(nets[c.Nets[c.M.Clear]]==0)nets[q]=0;
                        else if(n>0&&iv["clk"]==1&&seq[n-1].Inputs["clk"]==0)nets[q]=nets[c.Nets[c.M.D]];
                    }
                    Solve();
                    bool InBand(int bit,double x)=>bit==1?x>=a.Header.Vdd*.8-.000051:x<=a.Header.Vdd*.2+.000051;
                    foreach(var (pin,v) in iv.Concat(ov)){
                        if(nets[d.Header.Ports[pin]]!=v||!InBand(v,a.Value(a.Port(pin),t)))throw new InvalidDataException("terminal "+pin+" "+n);
                        portChecks++;
                    }
                    foreach(int i in a.Channels.Keys){
                        var c=d.Chips[i];var state=c.State(nets);var link=DriveStrength.Classify(c.M,state);
                        double V(int j)=>a.Value(a.PointOf(c,j),t);
                        for(int j=0;j<state.Length;j++){
                            string label=c.M.Nodes[j];
                            if(c.M.Mos.Any(f=>f.Gate==j)||j<c.M.Pins.Length||link[j]==LinkKind.Driven){
                                if(state[j]<0||!InBand(state[j],V(j)))throw new InvalidDataException($"{name} {n} {c.Name}.{label} digital {state[j]} analog {V(j)}");
                                nodes++;
                            }else if(link[j]==LinkKind.Floating)floating++;
                            else{
                                limited++;
                                if(!InBand(state[j],V(j)))outside++;
                                if((V(j)>a.Header.Vdd*.5)!=(state[j]==1))midpoint++;
                            }
                        }
                        foreach(var f in c.M.Mos){
                            if(f.Conducts(state)!=((V(f.Gate)>a.Header.Vdd*.5)!=f.P))throw new InvalidDataException("gate "+f.Id);
                            transistors++;
                        }
                    }
                }
                var e=a.Header.Summary;
                if(limited!=e.PassLimited||floating!=e.FloatingExcluded||outside!=e.PassOutsideRails||midpoint!=e.PassOppositeHalf||
                   transistors!=d.Report.LogicMos*seq.Length)throw new InvalidDataException($"node classes or MOS {limited}/{e.PassLimited} {floating}/{e.FloatingExcluded} {outside}/{e.PassOutsideRails} {transistors}/{d.Report.LogicMos*seq.Length}");
                foreach(var launch in e.Edges){
                    foreach(var carry in launch.Carry){
                        int row=a.Pin(carry.Instance,"X");int t=a.At(carry.Time);
                        if(a.Time[t]>=carry.Time)t--;
                        if(t<0||t+1>=a.Count||(a.Value(row,t)<a.Header.Vdd*.5)!=launch.Rise||
                             (a.Value(row,t+1)>a.Header.Vdd*.5)!=launch.Rise)throw new InvalidDataException("threshold bracket");
                        double frac=(a.Header.Vdd*.5-a.Value(row,t))/(a.Value(row,t+1)-a.Value(row,t));
                        double observed=a.Time[t]+frac*(a.Time[t+1]-a.Time[t]);
                        if(Math.Abs(observed-carry.Time)>.2)throw new InvalidDataException("50% crossing");
                        ncross++;
                    }
                }
                if(ncross!=(key=="adder"?63:0))throw new InvalidDataException("carry edges");
                var data=new{result="PASS",key,corner,gds=a.Header.Gds,atlas=d.Hash,trace=a.Hash,samples=a.Count,steps=seq.Length,
                    nodes,transistors,limited,floating,outside,midpoint,portChecks,crossings=ncross};
                File.WriteAllText("Evidence/"+name+".transient.json",JsonSerializer.Serialize(data,new JsonSerializerOptions{WriteIndented=true}));
                Console.WriteLine($"PASS {name} · {a.Count} samples · {transistors} logical MOS checks, {nodes} digital node samples, {limited} weak, {floating} Z, {ncross} carry crossings");
            }
        }
    }
}

using System.Text.Json;
using System.Security.Cryptography;
using ChipLab.Engine;
using ChipLab.Silicon;
static partial class SiliconChecks
{
    // Select a physical cone from the one real CPU, not the separate adder
    // design. Feed ONLY boundary arrivals into the subsequent SPICE run.
    public static void MakeSlice(string folder,string[] keys){
        foreach(string id in keys){
            bool flat=id is "mx1" or "mx5";
            bool extended=flat||id is "corex" or "pipex";
            bool pipe=id is "pipe" or "pipex" or "mx5";
            var demo=Asm.Demos[1];
            var c=Computer.Create(folder,pipe?Mode.Pipeline:Mode.Single,
                extended?Asm.CompileSystem(demo.Source):Asm.Compile(demo.Source),extended:extended);
            var b=new ClockBoard(c.F,flat,key=>new Die($"Silicon/{key}.die.gz"));c.Attach(b);
            var slot=b.Placed(id)!;
            var die=slot.Chip.Die;
            var sdf=new DelayAtlas(die,$"Silicon/{id}.delay.gz");
            var magic=new MagicTrace(die,$"Silicon/{id}.magic.gz");
            byte[] prior=[];
            while(!c.End&&c.Cycle<=12&&c.Slots[2].Pc!=Asm.Base+12){prior=(byte[])slot.Chip.V.Clone();c.Tick();}
            if(!c.Slots[2].InProgram||c.Slots[2].Op!="addu"||c.Slots[2].Ir!=0x012A4021)
                throw new InvalidDataException("wrong event");
            c.JumpScope(2);
            var act=new Activity(c);act.Refresh();
            var ps=slot.Map;ps.Compute(routed:slot.Chip.V);ps.Trace(act);
            if(!prior.SequenceEqual(ps.Prior))throw new InvalidDataException("previous routed board vector");
            var gates=new HashSet<int>();
            var tr=new CarryTrace(new Propagation(ps));
            if(tr.A!=0x7fffffff||tr.B!=1||tr.Sum!=0x80000000)throw new InvalidDataException("wrong operands");
            for(int u=tr.Adder.First;u<tr.Adder.End;u++)if(ps.PickOf(u)>=0)gates.Add(ps.PickOf(u));
            // Inserted re-powering gates between two Adder cells belong to
            // the extracted slice as well. Detect a hidden feedback path.
            var inside=new bool[die.Chips.Length];
            foreach(int j in die.Order){
                var cell=die.Chips[j];
                inside[j]=gates.Contains(j)||cell.M.InPins.Any(pin=>die.Driver[cell.Nets[pin]] is int i&&i>=0&&inside[i]);
            }
            void ClosePath(int n){
                int j=die.Driver[n];
                if(j<0||!inside[j]||!gates.Add(j))return;
                var cue=die.Chips[j];
                if(cue.M.Sequential||!cue.M.Name.Contains("buf"))throw new InvalidDataException("hidden dependency "+cue.Name);
                foreach(int i in cue.M.InPins)ClosePath(cue.Nets[i]);
            }
            foreach(int j in gates.ToArray())foreach(int k in die.Chips[j].M.InPins)ClosePath(die.Chips[j].Nets[k]);
            var cells=gates.Order().Select(i=>die.Chips[i]).ToArray();
            var driven=new HashSet<int>();var signals=new HashSet<int>();
            var membership=new List<object>();
            var sources=new List<(Placement Cell,int Pin,string Label)>();
            foreach(var cell in cells){
                if(cell.M.OutPins.Length!=1||cell.M.Sequential||cell.M.Auxiliary)throw new InvalidDataException("unmodeled "+cell.Name);
                int u=ps.UnitOf[cell.Index];
                foreach(int k in cell.M.InPins.Concat(cell.M.OutPins)){
                    int n=cell.Nets[k];
                    if(n<2)throw new InvalidDataException("terminal "+cell.Name);
                    signals.Add(n);
                    if(k==cell.M.OutPins[0]){
                        if(!driven.Add(n)||die.Driver[n]!=cell.Index)throw new InvalidDataException("two outputs");
                    }
                    else if(!gates.Contains(die.Driver[n]))sources.Add((cell,k,cell.Name+":"+cell.M.Nodes[k]));
                }
                membership.Add(new{cell.Name,master=cell.M.Name,first=cell.FirstDevice,magic=magic.Call(cell),
                    reference=magic.Uses[cell.Index].Line,local=u,bit=u>=0?c.F.Units[u].Lane:-1,
                    stage=ps.Stages[cell.Index],pins=cell.M.Pins.Select((name,k)=>(name,net:die.Nets[cell.Nets[k]])).ToDictionary(a=>a.name,a=>a.net)});
            }
            object Watch(TraceSignal v)=>new{net=die.Nets[v.Net],cell=die.Chips[v.Instance].Name,initial=v.Input,final=v.Final};
            var watches=new Dictionary<string,object>();
            for(int i=0;i<32;i++){
                watches["S"+i]=Watch(tr.Sums[i]);
                if(tr.Carries[i].Present)watches["C"+(i+1)]=Watch(tr.Carries[i]);
            }
            var events=new Dictionary<string,object>();
            foreach(var (k,corner) in sdf.Header.Corners.Index()){
                string code=corner.Id.Split('_')[1];
                if(!corner.Id.StartsWith(code switch{"tt"=>"nom_","ff"=>"min_","ss"=>"max_",_=>"!"}))continue;
                var w=new Propagation(ps,sdf,k);var a=new CarryTrace(w);
                w.Seek(-1);
                var wave=new Dictionary<string,List<int[]>>();
                foreach(var (cell,pin,tag) in sources)wave[tag]=[new[]{0,w.DeviceState(cell)[pin]}];
                var dig=driven.ToDictionary(i=>die.Nets[i],i=>new List<int[]>{new[]{0,(int)ps.Prior[i]}});
                for(int i=0;i<w.Count;i++){
                    w.Seek(i);
                    foreach(var (cell,pin,tag) in sources){
                        if(!w.LocalChange(cell.Index))continue;
                        int now=w.DeviceState(cell)[pin];var edges=wave[tag];
                        if(edges[^1][1]!=now)edges.Add([w.TimePs,now]);
                    }
                    foreach(var v in w.Waves[i])if(driven.Contains(v.Net))dig[die.Nets[v.Net]].Add([w.TimePs,v.After]);
                }
                foreach(var (cell,pin,tag) in sources)
                    if(wave[tag][^1][1]!=ps.Signals[cell.Nets[pin]])throw new InvalidDataException("sink terminal "+tag);
                events[code]=new{corner=corner.Id,corner.Sha256,last=a.Last,inputs=wave,digital=dig};
            }
            int clock=c.Cycle,retirements=c.Retired;
            uint op=c.Slots[2].Ir;
            int submitted=-1;
            while(!c.End&&c.Cycle<60){
                var t=c.Tick();
                if(t is {Committed:true,WriteReg:8}&&t.WriteData==0x80000000)submitted=t.Cycle;
            }
            if(!c.End||c.F.Gpr(8)!=0x80000000||c.F.RamWord(0)!=0x80000000||submitted<clock||events.Count!=3)
                throw new InvalidDataException("missing commit or RAM");
            string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
            string target=$"../ASIC/runs/{id}/slice";Directory.CreateDirectory(target);
            var files=new[]{"Checks/AdderSlice.cs","Layout/CarryTrace.cs","Layout/TimedPropagation.cs","Layout/Propagation.cs","Layout/DelayAtlas.cs"}
                .ToDictionary(name=>name,Hash);
            File.WriteAllText(target+"/stimulus.json",JsonSerializer.Serialize(new{
                result="PASS",key=id,gds=die.Report.Gds,atlas=die.Hash,origin=magic.Hash,delay=Hash($"Silicon/{id}.delay.gz"),
                program=demo.Source,words=c.Program.Words,op,clock,submitted,retirements,flat,files,
                cells=membership,signals=signals.Order().ToDictionary(n=>die.Nets[n],n=>new[]{ps.Prior[n]+0,ps.Signals[n]+0}),
                watches,events
            }));
            Console.WriteLine($"PASS slice {id} EX C{clock} WB C{submitted} · {cells.Length} gates {cells.Sum(z=>z.M.Mos.Length)} MOS {driven.Count} nets {sources.Count} boundary pins");
        }
    }
}

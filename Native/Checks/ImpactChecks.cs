using ChipLab.Engine;
using ChipLab.Silicon;
using System.Text.Json;

static partial class SiliconChecks
{
    // Deliberately separate full sweep. Use pin names and Boolean identities,
    // never the physical switch-state tables or the incremental load index.
    static void VerifyDifference(NetImpact trial){
        var d=trial.Die;var x=(byte[])trial.Original.Clone();int source=trial.Source;
        x[source]^=1;
        foreach(int j in d.Order){
            var c=d.Chips[j];var m=c.M;
            int Pin(string name)=>x[c.Nets[Array.IndexOf(m.Pins,name)]];
            int[] pins=m.OutPins;
            foreach(int k in pins){
                int n=c.Nets[k];if(n<0||n==source)continue;
                var cells=m.Name.AsSpan(0,m.Name.LastIndexOf('_'));
                x[n]=(byte)(cells switch{
                    "buf" or "clkbuf"=>Pin("A"),
                    "inv" or "clkinv" or "clkinvlp" or "bufinv"=>1-Pin("A"),
                    "mux2"=>Pin("S")==1?Pin("A1"):Pin("A0"),
                    "and2"=>Pin("A")&Pin("B"),"or2"=>Pin("A")|Pin("B"),
                    "xor2"=>Pin("A")^Pin("B"),
                    "nand2"=>1-(Pin("A")&Pin("B")),"nor2"=>1-(Pin("A")|Pin("B")),
                    "conb"=>m.Pins[k]=="HI"?1:0,
                    _=>throw new InvalidDataException(m.Name)
                });
            }
        }
        if(!trial.Trial.AsSpan().SequenceEqual(x)||!trial.Original.AsSpan().SequenceEqual(trial.State.Signals)||
            trial.Changed.Length!=Enumerable.Range(0,x.Length).Count(n=>trial.Original[n]!=x[n])||trial.Changed.Distinct().Count()!=trial.Changed.Length)
            throw new InvalidDataException("difference sweep "+d.Key+" "+d.Nets[source]);
        var stop=trial.Stops.ToHashSet();
        if(stop.Count!=trial.Stops.Length)throw new InvalidDataException("duplicate end");
        bool Changed(int n)=>n>=0&&x[n]!=trial.Original[n];
        foreach(var t in trial.State.Plan.Ports.Where(p=>p.Output))
            for(int bit=0;bit<t.Bits.Length;bit++){
                string name=t.At(bit);int net=d.Header.Ports[name];
                if(Changed(net)!=stop.Remove(new(ImpactKind.Output,-1,-1,net,name)))throw new InvalidDataException("output "+name);
            }
        foreach(int j in d.Storage){
            var c=d.Chips[j];int clr=c.M.Clear;
            bool reset=clr>=0&&(x[c.Nets[clr]]==0||trial.Original[c.Nets[clr]]==0);
            foreach(int k in c.M.InPins){
                int n=c.Nets[k];if(!Changed(n))continue;
                var kind=c.M.Pins[k] switch{
                    "D"=>reset?ImpactKind.ClearedD:ImpactKind.D,"RESET_B"=>ImpactKind.Reset,"CLK"=>ImpactKind.Clock,
                    _=>throw new InvalidDataException("sequential type")
                };
                if(!stop.Remove(new(kind,j,k,n)))throw new InvalidDataException("omitted receiver "+c.Name);
            }
        }
        if(stop.Any(k=>k.Kind!=ImpactKind.Masked))throw new InvalidDataException("extra endpoint");
        foreach(var k in stop){
            var c=d.Chips[k.Cell];
            if(c.M.OutPins.Any(p=>Changed(c.Nets[p]))||!Changed(k.Net))throw new InvalidDataException("false masking");
        }
        foreach(var k in trial.Stops.Take(64).Concat(trial.Stops.TakeLast(4))){
            var path=trial.Path(k);
            if(path.First().Net!=source||path.Last().Load!=k.Cell||path.Last().Net!=k.Net)throw new InvalidDataException("bad path");
            for(int i=0;i<path.Length;i++){
                var l=path[i];
                if((i>0&&l.Driver!=path[i-1].Load)||l.Driver!=d.Driver[l.Net]||!Changed(l.Net)||
                    l.Load>=0&&d.Chips[l.Load].Nets[l.Pin]!=l.Net)throw new InvalidDataException("bad connectivity");
            }
        }
    }
    public static void Impact(string folder,string[] list){
        foreach(string key in list){
            var d=new Die("Silicon/"+key+".die.gz");
            bool ext=key is "corex" or "pipex" or "mx1" or "mx5";
            var mode=key switch{"cache" or "bank"=>Mode.Cache,"pipe" or "pipex" or "mx5"=>Mode.Pipeline,_=>Mode.Single};
            var image=ext?Asm.CompileSystem(Asm.Demos[1].Source):Asm.Compile(Asm.Demos[1].Source);
            var c=Computer.Create(folder,mode,image,extended:ext);
            if(!c.Isolated&&key!="grf")while(c.Cycle<=12&&c.Slots[2].Pc!=Asm.Base+12)c.Tick();
            var state=new PhysicalState(d,c.F);
            state.Compute();
            var old=(byte[])c.F.Values.Clone();int count=0,across=0,controls=0,masked=0,checks=0;long nets=0;
            object? carry=null;
            NetImpact? witness=null;
            NetImpact Run(int n){
                var v=new NetImpact(state,n);
                VerifyDifference(v);
                count++;nets+=d.Nets.Length;
                across+=v.Stops.Count(k=>k.Kind==ImpactKind.D);controls+=v.Stops.Count(k=>k.Kind is ImpactKind.Reset or ImpactKind.Clock);
                masked+=v.Stops.Count(k=>k.Kind==ImpactKind.Masked);checks+=v.Stops.Count(k=>k.Kind==ImpactKind.Output);
                return v;
            }
            if(state.Plan.Processor||key is "adder" or "alu"){
                var alu=new CarryTrace(new Propagation(state));var trial=witness=Run(alu.Carries[15].Net);
                for(int bit=0;bit<32;bit++){
                    if(trial.Different(alu.Sums[bit].Net)!=(bit>=16))throw new InvalidDataException("C16→S"+bit);
                }
                var sampled=trial.Stops.Where(k=>k.Kind==ImpactKind.D).ToArray();
                string[] names=sampled.Select(k=>trial.Endpoint(k)).ToArray();
                if(state.Plan.Processor&&!c.Piped&&
                    !names.Order().SequenceEqual(Enumerable.Range(16,16).Select(k=>"$t0["+k+"]").Order()))
                    throw new InvalidDataException("write targets "+string.Join(",",names));
                if(c.Piped&&sampled.Length<16)throw new InvalidDataException("pipeline destination");
                carry=new{source=d.Nets[trial.Source],changed=trial.Changed.Length,affected=trial.AffectedMosGates,data=names,
                    outputs=trial.Stops.Where(t=>t.Kind==ImpactKind.Output).Select(t=>t.Port).ToArray(),
                    maxDepth=trial.Depth.Max(),changedSumBits=16};
            }
            var ports=d.Header.Ports;
            witness??=Run(ports[key switch{"cache"=>"mem_write","bank"=>"wd[3]","grf"=>"we",_=>throw new InvalidDataException()}]);
            var bench=new DirectoryInfo("../ASIC/runs/"+key+"/difference");bench.Create();
            var stimulus=state.Plan.Ports.Where(t=>!t.Output).ToDictionary(t=>t.Name,
                t=>string.Concat(Enumerable.Range(0,t.Bits.Length).Reverse().Select(i=>state.Signals[ports[t.At(i)]].ToString())));
            var fixture=new{key,clock=c.Cycle,stimulus,source=d.Nets[witness.Source],from=witness.Original[witness.Source],
                changed=witness.Changed.Length,gds=d.Report.Gds,atlas=d.Hash};
            File.WriteAllText(Path.Combine(bench.FullName,"case.json"),JsonSerializer.Serialize(fixture));
            using(var sw=new StreamWriter(Path.Combine(bench.FullName,"reference.tsv"),false,new System.Text.UTF8Encoding(false))){
                sw.NewLine="\n";
                for(int i=2;i<d.Nets.Length;i++)sw.WriteLine($"{d.Nets[i]}\t{witness.Original[i]}\t{witness.Trial[i]}");
            }
            foreach(string pin in new[]{"clk","rst","we","mem_write","addr_word[2]","a[2]","a1[3]","im_load","hw_irq[0]"})if(ports.TryGetValue(pin,out int n)){
                var v=Run(n);
                if(pin=="clk"&&v.Stops.Count(e=>e.Kind==ImpactKind.Clock)!=d.Storage.Length)throw new InvalidDataException("clock tree");
            }
            for(int n=0;n<12;n++)Run(2+((136601*n+22273)%(d.Nets.Length-2)));
            if(!old.AsSpan().SequenceEqual(c.F.Values)||masked==0||d.Storage.Length>0&&controls<d.Storage.Length)
                throw new InvalidDataException("impact coverage "+key);
            var data=new{result="PASS",key,fixture,gds=d.Report.Gds,atlas=d.Hash,trials=count,nets,masked,across,controls,checks,carry};
            File.WriteAllText("Evidence/"+key+".difference.json",JsonSerializer.Serialize(data,new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"PASS {key} · {count} net forces · {nets} values · {across} D, {controls} controls, {checks} port, {masked} masked");
        }
    }
}

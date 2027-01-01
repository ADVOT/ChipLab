namespace ChipLab.Silicon;

public sealed record SliceSignal(string Tag,string Node,int Initial,int Final,double[][] Analog,int[][] Digital)
{
    public double? First=>Analog.Length>0?Analog[0][0]:null;
    public double? Last=>Analog.Length>0?Analog[^1][0]:null;
    public string Instance=>Tag.Split(':')[0];
    public string Port=>Tag.Split(':')[1];
    public int Row(ExtractedTrace trace)=>trace.Pin(Instance,Port);
}

public sealed record SliceInfo(int Cells,int Mos,int Resistors,int Coupled,int Quiet,int Ground,int Loads,int Drivers,
        int PortCount,int First,int Last,int Events,int Stop,int Clock,int Submitted,uint Op,int Ramp,string Program,
        string Corner,string Rc,string Sdf,string Origin,string Delay,string Spef,string? Experiment,
        Dictionary<string,string> Watches,Dictionary<string,SliceSignal> Outputs,Dictionary<string,int[][]> Inputs,
        Dictionary<string,int> CellsByBit,int TotalAnalog,int TotalDigital,int Windows)
{
    public SliceSignal Watch(string name)=>Outputs[Watches[name]];
    public string Label(string net)=>Watches.FirstOrDefault(p=>p.Value==net).Key??net;
    public string Name=>string.IsNullOrEmpty(Experiment)?"原始边界":"去掉 "+string.Join("、",Experiment[2..].Split('-').Select(t=>"B"+t))+" 脉冲";
    public void Verify(ExtractedTrace t,string variation){
        var h=t.Header;var d=t.Die;
        void Need(bool ok,string tag){if(!ok)throw new InvalidDataException("CPU 局部瞬态 · "+tag);}
        Need((Experiment??"")==variation&&Op==0x012A4021&&Clock>0&&Submitted>=Clock&&Stop==Math.Round(t.End)&&
             Corner==h.Corner&&Rc==h.Rc&&First>0&&First<Last&&Last<Stop&&Ramp==h.Ramp&&
             Cells==t.Channels.Count&&Mos==t.Channels.Keys.Sum(i=>d.Chips[i].M.Mos.Length)&&
             new[]{Sdf,Origin,Delay,Spef}.All(v=>v.Length==64)&&h.Source.Length==0&&h.Summary.Edges.Length==0,"scope");
        Need(Drivers==Outputs.Count&&Drivers==Cells&&PortCount==Inputs.Count&&Resistors>0&&
             Inputs.Count==h.Ports.Count&&Inputs.Keys.All(h.Ports.ContainsKey)&&
             TotalAnalog==Outputs.Sum(a=>a.Value.Analog.Length)&&TotalDigital==Outputs.Sum(a=>a.Value.Digital.Length)&&
             Windows==Outputs.Count(e=>e.Value.Analog.Length!=e.Value.Digital.Length),"coverage");
        HashSet<string> outputs=[];int ins=0;
        foreach(int j in t.Channels.Keys){
            var c=d.Chips[j];
            Need(!c.M.Sequential&&c.M.OutPins.Length==1&&CellsByBit.ContainsKey(c.Name),"master");
            foreach(int k in c.M.InPins){
                string label=c.Name+":"+c.M.Nodes[k];
                int net=c.Nets[k];bool external=!t.Channels.ContainsKey(d.Driver[net]);
                Need(external==Inputs.ContainsKey(label),"boundary "+label);
                if(!external)continue;
                ins++;
                var source=Inputs[label];
                Need(h.Ports[label]==t.PointOf(c,k)&&source.Length!=0&&source[0][0]==0,"pin "+label);
                int last=-Ramp;int previous=-1;
                foreach(int[] point in source){
                    Need(point.Length==2&&point[0]-last>=Ramp&&point[0]<Stop&&point[1] is 0 or 1&&point[1]!=previous,"source ramp");
                    last=point[0];previous=point[1];
                }
            }
            int p=c.M.OutPins[0];string name=d.Nets[c.Nets[p]];var rec=Outputs[name];
            Need(outputs.Add(name)&&rec.Tag==c.Name+":"+c.M.Nodes[p]&&h.Labels[t.PointOf(c,p)]==rec.Node,"output map "+name);
            double time=-1;int value=rec.Initial;
            foreach(var edge in rec.Analog){
                Need(edge.Length==2&&edge[0]>time&&edge[0]<=Stop&&edge[1]==1-value,"edge "+name);
                time=edge[0];value=(int)edge[1];
            }
            Need(value==rec.Final&&value is 0 or 1,"final "+name);
        }
        Need(ins==PortCount&&outputs.Count==Outputs.Count,"binding");
        for(int bit=0;bit<32;bit++){
            var sum=Watch("S"+bit);
            Need(CellsByBit[sum.Instance]==bit&&sum.Final==(bit==31?1:0),"sum "+bit);
            if(bit<31||Watches.ContainsKey("C32")){
                var cout=Watch("C"+(bit+1));
                Need(CellsByBit[cout.Instance]==bit&&cout.Final==(bit==31?0:1),"carry "+bit);
            }
        }
    }
    // Each source here is an actual cell output. A carry's recursive driver
    // may be separated from its receiver by an inserted buffer.
    public Placement? Predecessor(ExtractedTrace t,Placement cell,int pin){
        int start=cell.Nets[pin];
        for(int k=0;k<12;k++){
            int j=t.Die.Driver[start];
            if(!t.Channels.ContainsKey(j))return null;
            var prev=t.Die.Chips[j];
            if(!prev.M.Name.Contains("buf")||prev.M.InPins.Length!=1)return prev;
            start=prev.Nets[prev.M.InPins[0]];
        }
        throw new InvalidDataException("过长的缓冲链");
    }
    public Placement? Find(ExtractedTrace t,int bit,string role){
        if(role=="SUM")return t.Die.Chips[t.Die.ByName[Watch("S"+bit).Instance]];
        if(role=="OUT")return Watches.TryGetValue("C"+(bit+1),out string? net)?t.Die.Chips[t.Die.ByName[Outputs[net].Instance]]:null;
        foreach(var (tag,lane) in CellsByBit){
            if(bit!=lane)continue;
            var c=t.Die.Chips[t.Die.ByName[tag]];
            if(role=="P"&&c.M.Name.StartsWith("xor2_")&&tag!=Watch("S"+bit).Instance)return c;
            if((role=="G"||role=="H")&&c.M.Name.StartsWith("and2_")){
                bool operand=c.M.InPins.All(k=>Inputs.ContainsKey(c.Name+":"+c.M.Nodes[k]));
                if(operand==(role=="G"))return c;
            }
        }
        return null;
    }
}

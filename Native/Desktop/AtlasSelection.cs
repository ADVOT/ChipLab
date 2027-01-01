using ChipLab.Silicon;
using static ChipLab.Desktop.CircuitBook;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    CircuitJoin? displayJoin;
    CircuitJoin? ChartIndex(){
        var m=Glass;
        if(m==null||m.S.F!=F)return null;
        if(displayJoin?.State!=m.S)displayJoin=new(m.S);
        return displayJoin;
    }
    MemoryArray? ChartMemory(Part p)=>p.Name is "ROM" or "RAM"?F.Design.Arrays.FirstOrDefault(a=>a.Part==p):null;
    int ChartAddress(MemoryArray memory,int? row)=>row.HasValue?Math.Clamp(row.Value,0,memory.Rows.Length-1):(int)F.Word(memory.Address);
    int[] ChartWord(Part p,int? row){
        if(IsSystemPart(p)||p.Symbol.Ports.Length!=p.Pins.Length)return [];
        if(ChartMemory(p) is {} m)return m.Rows[ChartAddress(m,row)];
        if(p.Name is "Adder" or "Subtractor")return p.Pins[2];
        if(p.Name=="Multiplexer")return p.Pins[^1];
        if(p.Name is "Register" or "Counter")return p.Pins[0];
        return p.Pins.Where((b,k)=>p.Symbol.Ports[k].Dir=="o").OrderByDescending(a=>a.Length).FirstOrDefault()??[];
    }
    int ChartOutputUnit(Part p,int bit,int? row){
        int[] wires=ChartWord(p,row);
        if((uint)bit>=(uint)wires.Length)return -1;
        int u=F.Drivers[wires[bit]];
        return u>=p.First&&u<p.End?u:-1;
    }
    int ChartCandidate(Part? p,int[]? bits){
        int idx=-1,best=-1;
        if(bits is {Length:>0}){
            foreach(int n in bits){
                int u=F.Drivers[n];if(u<0)continue;
                int score=(F.Values[n]!=F.PreviousLevels[n]?4:0)+(Flow.Primary(Flow.Nodes[n])?6:Flow.Nodes[n]>0?3:0)+
                    (p!=null&&u>=p.First&&u<p.End?3:0)+(F.Values[n]!=0?1:0);
                if(score>best){best=score;idx=u;}
            }
            return idx;
        }
        if(p==null)return -1;
        if(p.Count==0)return p.Pins.Length==0?-1:ChartCandidate(null,p.Pins[0]);
        if(p.Name=="GRF-32"&&!C.Isolated&&C.Observe() is {RegisterWrite:true} x)
            return RegisterGate(x.Destination,LaneFor(followLane,F.Gpr(x.Destination),x.Data));
        if(p.Child?.Name=="GRF-Word"&&!C.Isolated&&C.Observe() is {RegisterWrite:true} wb&&
            Book[p.Parent].Word.TryGetValue(p,out int word)&&word==wb.Destination)
            return RegisterGate(word,LaneFor(followLane,F.Gpr(word),wb.Data));
        if(p.Child==null&&p.Name=="Register"||p.Child?.Name=="GRF-Word"){
            for(int i=p.First;i<p.End;i++){
                ref readonly var c=ref F.Units[i];if(c.Kind!=Kind.FlipFlop)continue;
                int score=(F.Preview[c.Y]!=F.Values[c.Y]?100:0)+(F.Values[c.B]!=0?40:0)+
                          (F.Values[c.A]!=0?8:0)+(Flow.Units[i]>0?4:0);
                if(score>best){best=score;idx=i;}
            }
            if(idx>=0)return idx;
        }
        return Flow.FindCell(p);
    }
    int ChartActual(AtlasState s){
        var h=s.Here;
        if(h.Place>=0&&h.Kind is ChartKind.Logic or ChartKind.Cell or ChartKind.Sheet or ChartKind.Bits)return h.Place;
        var j=ChartIndex();
        if(j==null)return -1;
        var part=ChartSelection(h);
        // The physical inspector is authoritative for a particular instance.
        // Do not pick a different lane of the same MUX by activity score.
        var scope=quadOpen?quad?.Inside:Glass;
        if(h.Kind==ChartKind.Sheet&&scope is {Cell:>=0}&&scope.S==j.State){
            int actual=scope.Cell;
            if(h.Mark==null&&h.Bus==null)return actual;
            int gate=UnitFor(scope,actual);
            if(h.Gate<0&&h.Bus==null&&part!=null&&gate>=part.First&&gate<part.End)return actual;
        }
        int u=h.Gate>=0?h.Gate:ChartCandidate(part,h.Bus);
        if(u>=0)return j.Main(u);
        if(h.Bus is {Length:1} bus)return j.Memory(bus[0]);
        return -1;
    }
    void ChartBind(AtlasState s,int j,int mos=-1,int net=-1,int node=-1){
        if(Glass is not {} m||j<0||j>=m.D.Chips.Length)return;
        s.LastCell=j;s.KeepCell=true;s.Elsewhere=null;s.NoSymbol=false;
        try{
            if(quadOpen&&quad!=null){
                QuadChoose(j,mos,net,node:node);quadActive=3;
                // A MOS click changes identity only. Explicit "compare" can
                // still frame the cell via ChartReality; a repeated click must
                // not clear a hand-set section, film or magnification.
            }else{
                m.AutoPick=false;m.Select(j,mos<0?DemoMos(m,j):mos,net,node);
                following=false;
            }
        }finally{s.KeepCell=false;}
        if(s.Here.Kind==ChartKind.Cell&&s.Here.Place==j&&m.Mos>=0){s.Here.Index=m.Mos;s.Here.Node=node;}
    }
    // A removed gate, an alias with no receiving terminal, or a bank outside
    // this die must not leave a convincing but unrelated transistor selected.
    void ChartUnplaced(AtlasState s,Part? part,int gate,int[]? bits){
        var join=ChartIndex();
        s.Note=join==null?"缺少当前版图":ChartNotPlaced(part,gate,join);
        s.LastCell=-1;s.NoSymbol=false;s.Elsewhere=null;
        following=false;unit=mos=-1;selected=part;wire=bits;
        if(quadOpen&&quad is {} q){
            q.RequestPick=false;q.Choice=null;q.Pin=null;q.ActivePad=0;
            q.Main.AutoPick=false;q.Main.Select(-1);
        }else if(Glass is {} m){m.AutoPick=false;m.Select(-1);}
    }
    void ChartPlace(AtlasState s,AtlasPage h,int gate,int j){
        if(j>=0)ChartBind(s,j);
        else ChartUnplaced(s,gate>=0?F.Owner(gate):h.Mark,gate,h.Bus);
    }
    void ChartHistory(AtlasState s){
        var h=s.Here;
        if(h.Mark==null&&h.Bus==null&&h.Gate<0)return;
        if(s.History.Count>=80)s.History.RemoveAt(0);
        var v=h.View;
        SheetLens? lens=h.Kind==ChartKind.Sheet&&v.Area.Width>0&&v.Area.Height>0&&v.Fit==h.Extent?
            new(v.Zoom,v.Angle,v.Inverse.Transform(ChartCenter(v.Area))):null;
        s.History.Add((h.Block,h.Mark,h.Bus,h.Gate,h.Bit,h.Row,h.Pin,h.Bundle,h.Lane,lens));
    }
    void ChartChoose(AtlasState s,Part? p,int[]? bits=null,int pin=-1,bool save=true){
        if(save)ChartHistory(s);
        var h=s.Here;
        if(p!=null&&p.Parent!=h.Block){ChartPath(s,p.Parent,p);h=s.Here;}
        if(bits==null&&p?.Name is "Tunnel" or "Pin" or "Probe"&&p.Pins.Length>0){bits=p.Pins[0];pin=0;}
        s.Elsewhere=null;s.NoSymbol=false;
        h.MarkPart(p,bits,pin);s.ByHand=true;s.Close();s.Note="";s.TraceWire=-1;
        following=false;
        var index=ChartIndex();
        int u=ChartCandidate(p,bits),j=index?.Main(u)??-1;
        int net=-1;
        if(bits is {Length:>0}&&index!=null){
            int n=u>=0?F.Units[u].Y:bits[0];s.TraceWire=n;
            net=index.Driven.Net(n);
            if(j<0&&net>=2)j=ActiveTerminal(Glass!,net);
            if(j>=0&&index.Teacher(j)!=u)s.Note="端口或线别名 · 定位到实际端子";
        }
        if(j>=0){
            if(h.Kind==ChartKind.Sheet){h.Place=j;h.Gate=index!.Teacher(j);h.GroupSelection=bits is {Length:>1}||bits==null&&p is {Count:>1};}
            ChartBind(s,j,net:net);
        }
        else ChartUnplaced(s,p,u,bits);
        selected=p;wire=bits;
        ChartSync(s);
    }
    string ChartNotPlaced(Part? p,int u,CircuitJoin index){
        if(p!=null&&p.Parent.Name=="DM"&&index.State.Plan.Monolithic)return "私有 DM 在整片中被移除";
        if(u>=0&&OutsideDie(u))return "主存位在独立 bank 版图";
        if(p?.Count==0)return "仅连接或常量 · 无独立标准单元";
        return index.Mapping(u);
    }
    bool ChartReverseWord(AtlasPage h,Part p,int j,int gate,int output){
        int bit;
        if(Book.Storage(output,out var pos)&&pos.Memory.Part==p){
            h.Row=pos.Row;bit=pos.Bit;
        }else{
            if(ChartMemory(p)!=null)return false; // The read mux and decoder are not storage.
            var wires=ChartWord(p,null);
            bit=Array.IndexOf(wires,output);
            if(bit<0||Array.LastIndexOf(wires,output)!=bit)return false;
        }
        h.Place=j;h.Gate=gate;h.Bus=[output];h.Bit=bit;
        return true;
    }
    void ChartFromPhysical(AtlasState s,QuadSet q){
        int j=q.Inside.Cell;
        if(j<0)return;
        var join=ChartIndex();if(join==null)return;
        int u=join.Teacher(j);
        if(u<0){
            if(s.Here.Kind==ChartKind.Cell&&s.Here.Place==j){
                s.Here.Index=Math.Max(0,q.Inside.Mos);s.Here.Node=q.Inside.Node;return;
            }
            int prog=join.ProgramWire(j);
            if(prog>=0&&s.Root==F.Source.Cpu&&F.Rom is {} im){
                ChartPath(s,im.Part.Parent,im.Part);
                if(!ChartReverseWord(s.Here,im.Part,j,-1,prog))throw new InvalidDataException("装载链没有对应的指令存储位");
                s.Note="指令存储器 · 装载链";s.TraceWire=prog;return;
            }
            int n=join.OriginalOf(q.Inside.Net);
            int parent=UnitFor(q.Inside,j);
            var part=parent>=0?F.Owner(parent):null;
            if(part!=null&&!IsSystemPart(part)&&InCache(part)==(s.Root==F.Cache)&&Book[part.Parent].Titles.ContainsKey(part)){
                ChartPath(s,part.Parent,part);
                if(n<0)n=join.OriginalOf(FirstOutput(q.Inside.D.Chips[j]));
            }else{
                part=null;
                // A CTS or power cell need not be part of the circuit we came from.
                if(s.Path.Count>1){ChartHistory(s);ChartPath(s,s.Root);}
            }
            s.Here.MarkPart(part,n>=0?[n]:null);s.TraceWire=n;s.Here.Place=j;
            s.Note="物理辅助单元 · 无独立原图符号";
            return;
        }
        var owner=F.Owner(u);
        if(IsSystemPart(owner)&&s.Root==F.Source.Cpu){
            if(s.Here.Kind is ChartKind.Logic or ChartKind.Cell&&s.Here.Gate==u){
                s.Here.Place=j;s.Here.Node=q.Inside.Node;s.Here.Index=Math.Max(0,q.Inside.Mos);
                if(s.Here.Kind==ChartKind.Cell)s.Here.Name=q.Inside.D.Chips[j].Name;
            }else ChartSystemLocate(s,u,j,true);
            return;
        }
        if(!Book[owner.Parent].Titles.ContainsKey(owner)){ClearDrawing(s,j,"适配或扩展逻辑 · 底版无独立符号");return;}
        if(InCache(owner)!=(s.Root==F.Cache)){ClearDrawing(s,j,"该实例属于"+(InCache(owner)?" Cache":" CPU")+" 原图");return;}
        if(s.Here.Kind is ChartKind.Logic or ChartKind.Cell&&s.Here.Gate==u){
            s.Here.Place=j;s.Here.Node=q.Inside.Node;s.Here.Index=Math.Max(0,q.Inside.Mos);
            if(s.Here.Kind==ChartKind.Cell)s.Here.Name=q.Inside.D.Chips[j].Name;
            return;
        }
        if(s.Here.Block!=owner.Parent||s.Here.Kind!=ChartKind.Sheet)ChartPath(s,owner.Parent,owner);
        s.Here.MarkPart(owner);s.ByHand=true;
        int w=join.OriginalOf(q.Inside.Net);
        s.Here.Place=j;s.Here.Gate=u;
        if(!ChartReverseWord(s.Here,owner,j,u,F.Units[u].Y))s.Here.Bus=w>=0?[w]:null;
        s.TraceWire=s.Here.Bus is [var probe]?probe:-1;
        s.Note=join.Mapping(u,j);

    }
    void ChartBackLink(AtlasState s){
        if(s.History.Count==0){ChartGo(s,s.Path.Count-2);return;}
        var item=s.History[^1];s.History.RemoveAt(s.History.Count-1);
        if(item.Gate>=0&&IsSystemPart(item.Part)){
            ChartSystemFocus(s,item.Gate,true,false);return;
        }
        ChartPath(s,item.Page,item.Part);
        if(item.Lens is {} lens){
            var page=s.Here;
            page.View.Angle=lens.Angle;page.View.Zoom=lens.Zoom;page.View.Recalc();
            page.Pivot=lens.Center;
        }else if(item.Part!=null)s.Here.Pivot=ChartCenter(BoundsOf(item.Part.Shape().Box));
        ChartChoose(s,item.Part,item.Bus,item.Pin,save:false);
        if(item.Lane!=-1&&item.Bundle!=null&&item.Bus is [var thread])ChartTapThread(s.Here,item.Bundle,thread,item.Lane);
        if(item.Lens==null&&(item.Gate>=0||item.Row.HasValue)&&item.Part!=null&&item.Bit>=0&&item.Part.Child==null){
            ChartExpand(s,item.Part);
            if(s.Here.Kind==ChartKind.Bits){
                s.Here.Row=item.Row;
                ChartBit(s,item.Part,item.Bit,item.Gate,ChartBitBox(item.Bit));
            }
        }
    }
    void ChartLocal(AtlasState s){
        int j=ChartActual(s);
        var p=s.Here.Mark??ChartSelection(s.Here);
        if(quadOpen&&quad is {} q){
            if(j<0){Notify("当前线段没有单独的映射实例。请先点到某一位。");return;}
            ChartBind(s,j);q.Diagram=false;q.Page=0;scene.InvalidateVisual();return;
        }
        int u=s.Here.Gate>=0?s.Here.Gate:ChartCandidate(p,s.Here.Bus);
        if(p==null&&u>=0)p=F.Owner(u);
        if(p==null||u<0||p.Count==0){Notify("此处是接线或外部端子，没有独立的逻辑门");return;}
        GateMap(p,u);
    }
    void ChartReality(AtlasState s,int j,int mos=-1){
        if(j<0||Glass==null){
            int u=s.Here.Gate;
            if(u>=0&&WhichBank(u) is int b&&b>=0&&HasBank){OpenMacro("bank",b,u);return;}
            Notify("没有可确认的物理实例，保留在逻辑图。");return;
        }
        var die=Glass.D;
        if(!quadOpen)QuadToggle();
        if(quad==null||quad.Inside.D!=die){Notify("当前芯片范围已改变，请重新选择。");return;}
        var q=quad;
        q.Diagram=true;q.Spatial=true;
        if(mos<0&&q.Inside.Cell==j)mos=q.Inside.Mos;
        var target=die.Chips[j];
        bool same=s.Here.Kind==ChartKind.Cell&&s.Here.Place==j;
        if(same&&ChannelDrawing(target.M).Available)s.Here.Network=true;
        if(same&&mos>=0&&mos<target.M.Mos.Length){
            int n=s.Here.Index==mos&&s.Here.Node>=0?s.Here.Node:target.M.Mos[mos].Gate;
            ChartEndpoint(s,s.Here,target,mos,n);
        }else if(q.Main.Cell==j&&q.Main.Mos==mos)ChartBind(s,j,mos,q.Main.Net,q.Main.Node);
        else ChartBind(s,j,mos);
        PickPair(1,3);PickPair(2,4);SetSpace(SpaceMode.Pair,3);
        q.ShowLocal=q.Chase=true;QuadFocusInside(q);FrameDevice(q);
        q.FramePair=same&&mos>=0;InspectPairedDevice(q);
        scene.InvalidateVisual();
    }
    string ChartTip(AtlasState s,Part p){
        var src=Book[p.Parent];var lanes=ChartWord(p,null);
        string heading=src.Title(p)+"   ·   "+p.Name+" @ "+p.Shape().Pos[0]+", "+p.Shape().Pos[1];
        string sample=lanes.Length>0?$"\n{src.Name(lanes)}   {ChartText(s,lanes)}    /    {lanes.Length} bit":"";
        if(p.Name=="Multiplexer"){
            int a=MuxWays(p);string sel=ChartText(s,p.Pins[a]);
            sample="\nSel = "+sel+"   ·   "+ChartMux(s,p)+sample;
        }else if(p.Name=="Register"&&!MapTransient){
            if(!p.Pins[0].Any(n=>MaskedWord(F.Drivers[n])))sample+="   →   "+CircuitBook.Format(Fabric.Read(p.Pins[0],F.Preview),p.Pins[0].Length);
        }else if(!MapTransient&&src.Word.TryGetValue(p,out int r))sample=$"\n当前 {Hex(F.Gpr(r))}"+(C.Writing&&C.WriteReg==r?"   →   "+Hex(C.WriteData):"");
        else if(p.Name is "Pin" or "Tunnel"&&p.Pins.Length!=0)sample="\n"+ChartText(s,p.Pins[0])+"   /   "+p.Pins[0].Length+" bit";
        return heading+sample+"\n"+(p.Child!=null?"双击或滚轮放大，原位展开子电路":ChartStepAllowed(p)?"双击展开内部位与逻辑门":"单击追踪相连端子");
    }
    string ChartMux(AtlasState s,Part p){
        int ways=MuxWays(p);
        if(ways==0||ChartValue(s,p.Pins[ways]) is not uint sel||sel>=ways)return "未取得选择信号";
        bool enable=p.Pins.Length>ways+2;
        if(enable&&ChartValue(s,p.Pins[ways+1]) is not 1u)return "使能未开或未映射";
        if(F.Design.Biases.Any(b=>b.Part==p&&b.Port==sel))return "选中悬空 D"+sel+" · 见底版约定";
        return "选 D"+sel+"   "+ChartText(s,p.Pins[sel]);
    }
}

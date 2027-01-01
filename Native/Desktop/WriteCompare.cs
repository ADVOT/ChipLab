using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    readonly record struct ComparedBit(Part Storage,int Word,int Lane,int Unit,CircuitJoin.Feedback Loop);
    ComparedBit? CompareBit(QuadSet? q){
        if(q==null||C.Isolated||space!=SpaceMode.Pair||Math.Min(leftPair,rightPair)!=2||Math.Max(leftPair,rightPair)!=3||
            q.Distribution||!q.Diagram||q.Inside.Wave!=null||Atlas.Here is not {Kind:ChartKind.Logic,Gate:>=0} h)return null;
        var owner=F.Owner(h.Gate);
        if(owner.Name!="Register"||owner.Parent.Owner is not {} word||word.Parent!=F.Cpu.Sub("GRF-32").Child||
            !Book[word.Parent].Word.TryGetValue(word,out int reg)||reg==0||owner.Pins[0].Length!=32)return null;
        int lane=Array.IndexOf(owner.Pins[0],F.Units[h.Gate].Y);
        if(lane<0||ChartIndex()?.Loop(h.Gate) is not {} path||q.Inside.Cell!=path.Mux&&q.Inside.Cell!=path.Dff)return null;
        return new(owner,reg,lane,h.Gate,path);
    }
    // The word is sampled at its real source, while each target bit is taken
    // from the specific GRF storage symbol and its own verified feedback loop.
    double BusRibbon(Ink i,QuadSet q,Rect region,CycleFacts facts){
        if(i.Surface==null||region.Width<321||region.Height<297||CompareBit(q) is not {} b)return 0;
        bool two=region.Width<540;
        double height=two?124:97;
        var area=new Rect(region.Left,region.Bottom-height,region.Width,height);
        int count=two?16:32;double cell=(area.Width-22)/count;
        double start=area.X+11;
        var bus=C.Extended?F.SystemBus!["wb_data"]:F.Cpu.Sub("GRF-32").Port("WD");
        string port=C.Extended?"wb_data":"WD";
        var value=F.Word(bus);
        i.Rect(area.X,area.Y,area.Width,height,Pane);i.L(area.X,area.Y,area.Right,area.Y,Line2);
        i.T(port+"   "+Hex(value),start,area.Y+7,13.5,MapWrite,true,1,area.Width*.48);
        string target=facts.RegisterWrite?"待写 "+Asm.R(facts.Destination):WbReason(facts);
        i.T(target+"    ·    锁定 R"+b.Word+"["+b.Lane+"]",area.Right-12,area.Y+7,12.5,Gold,true,0,area.Width*.51,1);
        var index=ChartIndex()!;
        for(int n=0;n<32;n++){
            int lane=31-n,col=n%count,group=n/count;
            double x=start+col*cell,y=area.Y+33+group*30;
            var box=new Rect(x,y,cell-(lane%4==0?2.5:.75),26);
            int u=ChartOutputUnit(b.Storage,lane,null);
            bool enabled=u>=0&&index.Main(u)>=0;
            bool on=b.Lane==lane;int bit=F.Values[bus[lane]];
            i.Rect(box.X,box.Y,box.Width,box.Height,on?Alpha(MapPick,.19):i.Over(box)?Lift:bit==1?NavFill:Bg,1.4,
                on?MapPick:i.Over(box)?Nav:Line,on?1.9:.8);
            i.T(bit.ToString(),box.Left+box.Width*.5,y+4,13.1,on?MapPick:bit==1?Mint:Sub,true,1,box.Width,.5);
            if(!two&&(lane%4==0||lane==31||on))i.T(lane.ToString(),box.Left+box.Width*.5,y+28,11.5,on?Gold:Sub,true,1,cell+1,.5);
            i.Target(box,"compare-bit-"+lane,()=>{
                if(!enabled||index.Loop(u)==null){Notify("该位没有已确认的独立反馈回路。");return;}
                ChartJumpGate(Atlas,u);quadActive=3;scene.InvalidateVisual();
            },$"{port}[{lane}] = {bit}    /    R{b.Word}[{lane}] = {F.Values[b.Storage.Pins[0][lane]]}\n点选同一寄存器的该位，时钟不变。");
        }
        i.T(two?"高行 31–16    ·    低行 15–0    /    选一位核对反馈":"高位在左    /    点任意位，在另一窗核对同一寄存器的选择端和当前 Q。",start,area.Bottom-21,11.8,Sub,false,0,area.Width-20);
        return height;
    }
    void CompareReader(Ink i,QuadSet q,AtlasState s,ComparedBit bit,Rect area,bool mini){
        var m=q.Inside;var p=bit.Loop;
        var mux=m.D.Chips[p.Mux];var ff=m.D.Chips[p.Dff];var a=m.Local(mux);var b=m.Local(ff);
        double x=area.X+10,y=area.Y+8;
        i.Rect(area.X,area.Y,area.Width,area.Height,Pane);i.L(area.X,area.Y,area.Right,area.Y,Line2);
        string feed=mux.Name+"."+mux.M.Pins[p.SelPin]+" = "+ChannelLevel(a[p.SelPin]);
        bool concise=area.Height<100;
        bool withMap=mini&&area.Width>=(concise?510:466);
        double side=withMap?Math.Min(132,area.Width*.21):0;
        double room=area.Width-side-21;
        double head=concise?Math.Clamp(room*.38,104,164):0;
        void Port(Rect box,string role,Placement chip,int node){
            int net=chip.PinNet(node);
            string title=chip.Name+"."+chip.M.Pins[node]+"  ·  "+(net>=0?m.D.Nets[net]:"无外部网");
            i.Target(box,"compare-pin-"+role,()=>TraceBit(q,bit,role),
                title+"\n"+PinUse(role)+"\n点开真实布线，保持位号和当前时钟。");
        }
        var sel=new Rect(x,y,concise?head-5:room,concise?27:24);
        if(i.Over(sel))i.Rect(x,y,sel.Width,sel.Height,Lift,2,MapControl);
        if(concise)i.T(Asm.R(bit.Word)+"["+bit.Lane+"]  S="+ChannelLevel(a[p.SelPin]),x+3,y+4,12.8,MapControl,true,1,head-8);
        else{
            i.T(Asm.R(bit.Word)+"["+bit.Lane+"]    /    "+feed,x+2,y+1,13.6,MapControl,true,1,room-103);
            i.T("点引脚看布线 ↗",x+room-3,y+1,12.4,Nav,true,0,100,1);
        }
        Port(sel,"S",mux,p.SelPin);
        double cell=(room-head)/4;
        foreach(var (k,(pin,n)) in new[]{("A0",a[p.HoldPin]),("A1",a[p.DataPin]),("D",b[p.DPin]),("Q",b[p.QPin])}.Index()){
            bool selected=k<2&&a[p.SelPin]==k;
            var box=new Rect(x+head+k*cell,y+(concise?0:27),cell-(concise?3:6),concise?27:33);
            i.Rect(box.Left,box.Top,box.Width,box.Height,i.Over(box)?Lift:selected?NavFill:Bg,3,i.Over(box)?Nav:selected?MapPick:Line2);
            Port(box,pin,k<2?mux:ff,k switch{0=>p.HoldPin,1=>p.DataPin,2=>p.DPin,_=>p.QPin});
            i.T(pin,box.Left+(concise?5:8),box.Top+(concise?4:6),concise?12.2:13.4,selected?MapPick:Sub,true,1);
            i.T(ChannelLevel(n),box.Right-(concise?5:9),box.Top+(concise?3:4),concise?14:16.5,k==3?Mint:Bright,true,1,22,1);
        }
        void Jump(string name,string id,Action go,int order){
            double width=room*.5;
            var r=new Rect(x+width*order,y+(concise?34:67),width-5,29);
            i.Rect(r.X,r.Y,r.Width,r.Height,i.Over(r)?Lift:Pane,2,Line2);
            i.T(name,r.X+r.Width/2,r.Y+5,12.3,Nav,true,0,r.Width-9,.5);
            i.Target(r,"compare-"+id,go,name);
        }
        Jump("回到讲解与预测","back",()=>{SetSpace(SpaceMode.Lead,3);ShowDock(1);},0);
        Jump("展开选择器 CMOS","cmos",()=>{ChartInspectCell(s,p.Mux);ChartReality(s,p.Mux);},1);
        if(withMap)ChartMini(i,s,new(area.Right-side,y,side-10,Math.Min(91,area.Height-18)),true);
    }
}

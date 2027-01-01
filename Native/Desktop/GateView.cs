using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    Part? gatePart;
    int gateFocus=-1;
    int[] gateLoads=[];
    bool IsAdd=>gatePart?.Name is "Adder" or "Subtractor"&&gatePart.Child==null;
    int LogicLevel(int wire){
        if(Glass is { Wave:not null } m){
            int src=F.Drivers[wire];int j=m.S.PickOf(src);
            if(j>=0){
                var c=m.D.Chips[j];int n=c.Nets[c.M.OutPins[0]];
                if(n>=0)return m.V[n];
            }
        }
        return F.Values[wire];
    }
    int FindAddGate(Part p,int bit,Kind op,int index=0){
        for(int j=p.First;j<p.End;j++){
            var u=F.Units[j];
            if(u.Lane==bit&&u.Kind==op&&index--==0)return j;
        }
        return -1;
    }
    void GateMap(Part p,int index=-1){
        if(p.Count==0){Notify("此器件是一段连接或端口，未引入逻辑门");return;}
        if(onSheet){SaveDiagram();onSheet=false;aimSymbol=-1;}
        int start=index>=0?index:Flow.FindCell(p);if(start<0)start=p.First;
        if(IsSystemPart(p)&&(tier!=3||area!=Area.Cpu))ChangeView(Area.Cpu,3);
        else if(tier!=3||area!=(InCache(p)?Area.Cache:Area.Cpu))Enter(p.Parent,p);
        SaveDiagram();
        gatePart=F.Owner(start);
        if(gatePart.Count==0)gatePart=p;
        circuit=gatePart.Parent;
        FocusGate(start);FitDiagram();RestoreDiagram();SetToolbar();Sync();
    }
    void FocusGate(int index){
        if(index<0||index>=F.Units.Length)return;
        Stop();
        var p=F.Owner(index);
        if(IsCircuitSheet){
            if(!IsSystemPart(p)){onSheet=false;aimSymbol=-1;FitDiagram();}
            else if(gatePart!=p){aimSymbol=index;}
        }
        if(gatePart!=p){gatePart=p;circuit=p.Parent;if(!onSheet)FitDiagram();}
        gateFocus=unit=index;
        selected=p;following=false;wire=null;
        var list=new List<int>();
        int output=F.Units[index].Y;
        for(int j=0;j<F.Units.Length;j++){
            ref readonly var s=ref F.Units[j];
            for(int k=0;k<s.Design.InputCount;k++)if(s.Input(k)==output){list.Add(j);break;}
        }
        gateLoads=list.ToArray();
        inspectorScroll.ScrollToHome();SetToolbar();Sync();
    }
    int GateBit=>gateFocus<0?0:Math.Clamp(F.Units[gateFocus].Lane,0,Math.Max(0,gatePart!.Port(0).Length-1));
    void GateInspector(){
        if(gateFocus<0||gatePart==null)return;
        var q=F.Units[gateFocus];var p=F.Owner(gateFocus);
        Small($"L3    /    {q.Kind}    /    教学门 {gateFocus+1}",Gold);
        Head(q.Design.Label);
        TextLine(q.Design.Formula,Ice,13);
        TextLine(p.Path);
        Pair("逻辑输出","N"+q.Y+"   =   "+LogicLevel(q.Y),Mint);
        if(q.Lane>=0)Pair("位号",q.Lane.ToString());
        if(IsSystemPart(p)){
            if(IsCircuitSheet){
                var spot=GateSheet().Gates.Single(r=>r[0]==gateFocus);
                Pair("扩展图实例",$"U{spot[4]:D6}",Gold);
                Pair("Logisim 坐标",$"({spot[2]}, {spot[3]})",Ice);
                Op("查看上游和下游",()=>GateMap(p,gateFocus),"layers");
            }else Op("定位到扩展原理图",()=>OpenExtensionSheet(p,gateFocus),"layers");
        }
        int j=Glass is Micro m?LayoutCell(m,gateFocus):-1;
        if(j>=0&&Glass is Micro scope){
            var c=scope.D.Chips[j];
            Pair("布线后实例",c.Name,Lilac);
            Pair("工艺单元",c.M.Name);
            Pair("物理晶体管",c.M.Mos.Length+" 只");
            Op("进入这扇门的版图",()=>ShowCell(gateFocus),"probe",true);
        }else if(Glass==null){
            TextLine("当前未载入相应版图，暂时只显示数字逻辑。",Gold);
        }else if(WhichBank(gateFocus)>=0&&C.Linked&&HasBank){
            Op("定位到主存版图",()=>ShowCell(gateFocus),"probe",true);
        }else{
            TextLine(OutsideDie(gateFocus)?"此门在 Cache 核外。总线选择、独立存储体和底版的不可达行分别处理。":"此门没有独立放置的实例。检查综合优化、直连或固定电平。",Gold);
        }
        if(IsAdd){
            int bit=GateBit;
            Section($"第 {bit} 位   /   进位");
            int sum=FindAddGate(p,bit,Kind.Xor,1),carry=FindAddGate(p,bit,Kind.Or);
            if(sum>=0&&carry>=0){
                Pair("输入进位",LogicLevel(F.Units[sum].B).ToString());
                Pair("输出进位",LogicLevel(F.Units[carry].Y).ToString());
                Pair("当前和位",LogicLevel(F.Units[sum].Y).ToString());
            }
            if(ContainsAdder&&p.Name=="Adder"&&p.Parent==F.Cpu.Sub("ALU").Child)Op("查看 32 位进位波形    ·    A",CarryDialog,"time");
            Dual("‹  低一位","高一位  ›",()=>MoveGateBit(-1),()=>MoveGateBit(1));
        }
        Section("输入与上游");
        for(int k=0;k<q.Design.InputCount;k++){
            int src=q.Input(k),owner=F.Drivers[src];
            string name=q.Design.Names[k+2];
            Pair(name+"   N"+src,LogicLevel(src)+(owner>=0?"   ←  U"+(owner+1):owner==-2?"   固定":"   端口"),Ice,true,
                owner>=0?F.Owner(owner).Path:"顶层输入或常量",owner>=0?()=>FocusGate(owner):null);
        }
        Section("输出负载   /   "+gateLoads.Length);
        foreach(int dest in gateLoads.Take(14)){
            var dn=F.Units[dest];
            Pair("U"+(dest+1),dn.Kind+"  → N"+dn.Y,Ice,true,F.Owner(dest).Path,()=>FocusGate(dest));
        }
        if(gateLoads.Length>14)Op("查看全部负载",()=>{
            var page=Sheet("下游   /   N"+q.Y,"点击后切换到对应门。",720,630);
            foreach(int dest in gateLoads)SheetLink(page,$"U{dest+1}   ·   {F.Units[dest].Kind}",F.Owner(dest).Path,()=>{CloseSheet();FocusGate(dest);});
        });
        Dual(IsSystemPart(p)?"系统模块":"定位电路","教学开关",()=>{if(IsSystemPart(p))ReturnToSystem();else Enter(p.Parent,p);},()=>ShowCell(gateFocus,q.FirstMos));
    }
    void MoveGateBit(int shift){
        if(!IsAdd||gatePart==null)return;
        int lane=Math.Clamp(GateBit+shift,0,gatePart.Port(0).Length-1);
        var op=F.Units[gateFocus].Kind;
        int j=FindAddGate(gatePart,lane,op);
        if(j<0)j=FindAddGate(gatePart,lane,Kind.Xor);
        FocusGate(j);
    }
    string LogicColor(int n){
        if(Glass is { Trace:TraceView.Toggle } m){
            int chip=m.S.PickOf(F.Drivers[n]);
            if(chip>=0){
                var c=m.D.Chips[chip];int net=c.Nets[c.M.OutPins[0]];
                if(net>=0)return m.V[net]==m.Old[net]?Dim:m.V[net]==1?Gold:Ice;
            }
        }
        return Flow.Live(Flow.Nodes[n])?(LogicLevel(n)==1?Mint:Ice):LogicLevel(n)==1?"#639A8D":"#617D98";
    }
    static void GateBody(Ink i,Kind op,double x,double y,string fill,string ink,double pen){
        // x,y is the center. D and Y are true port locations, the small
        // circles are inversions, never signal transitions.
        bool neg=op is Kind.Nand or Kind.Nor or Kind.Invert;
        double ex=neg?34:45;
        using(var dc=new GatePath(i,x,y,fill,ink,pen)){
            switch(op){
                case Kind.And:case Kind.Nand:
                    dc.Start(-45,-31);dc.Line(-4,-31);dc.Bezier(ex,-31,ex,31,-4,31);dc.Line(-45,31);
                    break;
                case Kind.Or:case Kind.Nor:case Kind.Xor:
                    dc.Start(-44,-31);dc.Bezier(1,-31,19,-29,ex,0);
                    dc.Bezier(19,29,1,31,-44,31);dc.Bezier(-27,10,-27,-10,-44,-31);
                    break;
                case Kind.Buffer:case Kind.Invert:dc.Start(-45,-32);dc.Line(ex,0);dc.Line(-45,32);break;
                case Kind.Mux:dc.Start(-45,-39);dc.Line(45,-24);dc.Line(45,24);dc.Line(-45,39);break;
                default:dc.Start(-45,-38);dc.Line(45,-38);dc.Line(45,38);dc.Line(-45,38);break;
            }
        }
        if(neg)i.Circle(x+40,y,5.4,fill,ink,pen);
        if(op is Kind.And or Kind.Nand)i.L(x-4+(ex+4)*.75,y,x+ex,y,ink,pen);
        if(op==Kind.Xor){
            var geo=new StreamGeometry();
            using(var g=geo.Open()){
                g.BeginFigure(new(x-52,y-31),false,false);
                g.BezierTo(new(x-35,y-10),new(x-35,y+10),new(x-52,y+31),true,false);
            }
            geo.Freeze();i.D.DrawGeometry(null,Stroke(ink,pen),geo);
        }
    }
    sealed class GatePath : IDisposable
    {
        readonly Ink i;readonly double x,y;readonly string fill,color;readonly double stroke;
        readonly StreamGeometry path=new();
        readonly StreamGeometryContext g;
        public GatePath(Ink i,double x,double y,string fill,string color,double stroke){
            this.i=i;this.x=x;this.y=y;this.fill=fill;this.color=color;this.stroke=stroke;g=path.Open();
        }
        public void Start(double u,double v)=>g.BeginFigure(new(x+u,y+v),true,true);
        public void Line(double u,double v)=>g.LineTo(new(x+u,y+v),true,false);
        public void Bezier(double a,double b,double c,double d,double e,double f)=>g.BezierTo(new(x+a,y+b),new(x+c,y+d),new(x+e,y+f),true,false);
        public void Dispose(){g.Close();path.Freeze();i.D.DrawGeometry(B(fill),Stroke(color,stroke),path);}
    }
    void LogicGate(Ink i,int j,double x,double y,bool showId=true){
        var u=F.Units[j];var output=u.Y;var kind=u.Kind;bool pick=j==gateFocus;
        string tint=pick?Gold:LogicColor(output);
        var box=new Rect(x-56,y-45,113,101);
        bool hover=i.Over(Map(box));
        GateBody(i,kind,x,y,pick?"#3A3022":hover?Lift:"#152735",tint,pick?2.8:2);
        string name=kind switch{Kind.Invert=>"1",Kind.FlipFlop=>"D  Q",Kind.Buffer=>"1",Kind.Mux=>"MUX",_=>kind.ToString().ToUpperInvariant()};
        i.T(name,x+(kind==Kind.Invert?-18:0),y-10,kind==Kind.FlipFlop?16:14.1,tint,true,1,69,.5);
        if(showId)i.T("U"+(j+1),x,y+40,12.8,pick?Gold:Sub,true,1,105,.5);
        i.Circle(x+51,y,4,LogicColor(output),Pane,1);
        Attach(i,box,"gate-"+j,()=>FocusGate(j),$"U{j+1}  /  {kind}    N{output} = {LogicLevel(output)}\n{F.Owner(j).Path}\n双击定位物理实例",()=>ShowCell(j));
    }
    void LogicWire(Ink i,int net,params Point[] points){
        string ink=LogicColor(net);
        i.Poly(points,"",Alpha(ink,.17),7,false);i.Poly(points,"",ink,2.2,false);
    }
    void LogicNode(Ink i,int n,string name,double x,double y){
        string ink=LogicColor(n);i.Rect(x,y-18,91,36,"#101E2A",5,ink,1.3);
        i.T(name,x+9,y-10,13.7,ink,true,1,52);
        i.T(LogicLevel(n).ToString(),x+74,y-12,17.8,Bright,true,1,0,.5);
        int source=F.Drivers[n];
        Attach(i,new(x,y-18,91,36),"logic-n"+n,()=>{if(source>=0)FocusGate(source);else Notify("N"+n+" 是常量或输入端口");},$"{name}   /   N{n} = {LogicLevel(n)}");
    }
    void DrawGates(Ink i){
        if(gatePart is not Part part||gateFocus<0)return;
        Rect frame=new(7,47,Math.Max(1,i.W-14),Math.Max(20,i.H-89));
        SetMap(new(0,0,940,515),frame);
        i.Clip(frame);i.Transform(MapMatrix());
        if(IsAdd)DrawSlice(i,part);else DrawNeighbors(i);
        i.Pop();i.Pop();
        i.Rect(0,0,i.W,42,Pane);i.L(0,41,i.W,41,Line);
        i.T("‹  "+part.Parent.Name+"    /    "+part.Name,16,11,13.3,Gold,true,0,i.W-200);
        i.Target(new(10,4,i.W-196,34),"return-gates",()=>Enter(part.Parent,part),"回到 Logisim 器件");
        i.T(IsAdd?$"bit {GateBit}    /    {part.Port(0).Length} 位":"相邻逻辑级",i.W-15,10,13,Sub,true,1,165,1);
        i.Rect(0,i.H-34,i.W,34,Pane);
        i.T("点选逻辑门查看输入与输出  ·  双击进入实际版图",15,i.H-26,12,Sub);
        if(i.W>620)i.T(Glass?.Wave is Propagation w?Points(w):"逻辑网表   /   实时数字值",i.W-14,i.H-26,12.2,Dim,false,0,0,1);
    }
    void DrawSlice(Ink i,Part part){
        int b=GateBit;
        int xor0=FindAddGate(part,b,Kind.Xor),sum=FindAddGate(part,b,Kind.Xor,1);
        int gen=FindAddGate(part,b,Kind.And),prop=FindAddGate(part,b,Kind.And,1),carry=FindAddGate(part,b,Kind.Or);
        if(new[]{xor0,sum,gen,prop,carry}.Min()<0){DrawNeighbors(i);return;}
        var left=F.Units[xor0];var right=F.Units[sum];var plus=F.Units[carry];
        int a=left.A,other=left.B,c=right.B;
        if(plus.A!=F.Units[gen].Y||plus.B!=F.Units[prop].Y||right.A!=left.Y||F.Units[gen].A!=a||
           F.Units[gen].B!=other||F.Units[prop].A!=c||F.Units[prop].B!=left.Y){
            DrawNeighbors(i);return;
        }
        int width=part.Port(0).Length;double span=Math.Min(49,902d/width);
        i.T("低位   →   逐位进位",19,4,14.5,Sub,true);
        i.T("点击任一位，追踪这一位的全加器",919,5,13.3,Dim,false,0,0,1);
        for(int lane=0;lane<width;lane++){
            int j=FindAddGate(part,lane,Kind.Or);if(j<0)continue;
            int n=F.Units[j].Y;double x=19+lane*span;
            string tint=LogicColor(n);var box=new Rect(x,32,span-2,54);
            i.Rect(box.X,box.Y,box.Width,box.Height,lane==b?"#403422":LogicLevel(n)!=0?"#164336":"#162433",3,lane==b?Gold:Line2,lane==b?2:1);
            i.T(lane.ToString(),x+(span-2)/2,36,11,lane==b?Gold:Sub,false,1,span-2,.5);
            i.T(LogicLevel(n).ToString(),x+(span-2)/2,54,16,tint,true,1,span-2,.5);
            Attach(i,box,"carry"+lane,()=>FocusGate(j),$"C{lane+1} = {LogicLevel(n)}    U{j+1} 的输出");
        }
        i.T("X = A ⊕ B",290,101,14,Sub,true,1,0,.5);
        i.T("S = X ⊕ Cin",541,101,14,Sub,true,1,0,.5);
        LogicWire(i,a,new(116,156),new(180,156),new(180,163),new(256,163));
        LogicWire(i,other,new(116,220),new(204,220),new(204,195),new(256,195));
        LogicWire(i,a,new(156,156),new(156,382),new(245,382));
        LogicWire(i,other,new(187,220),new(187,414),new(245,414));
        i.Circle(156,156,4,LogicColor(a));i.Circle(187,220,4,LogicColor(other));
        LogicWire(i,left.Y,new(335,179),new(389,179),new(389,163),new(507,163));
        LogicWire(i,left.Y,new(366,179),new(366,304),new(496,304));
        i.Circle(366,179,4.4,LogicColor(left.Y));
        LogicWire(i,c,new(116,278),new(425,278),new(425,195),new(507,195));
        LogicWire(i,c,new(425,278),new(425,272),new(496,272));i.Circle(425,278,4.4,LogicColor(c));
        LogicWire(i,F.Units[gen].Y,new(335,398),new(641,398),new(641,366),new(689,366));
        LogicWire(i,F.Units[prop].Y,new(586,288),new(663,288),new(663,334),new(689,334));
        LogicWire(i,right.Y,new(586,179),new(826,179));
        LogicWire(i,plus.Y,new(768,350),new(826,350));
        LogicGate(i,xor0,290,179);LogicGate(i,gen,290,398);
        LogicGate(i,sum,541,179);LogicGate(i,prop,541,288);LogicGate(i,carry,723,350);
        LogicNode(i,a,"A"+b,25,156);LogicNode(i,other,(part.Name=="Subtractor"?"~B":"B")+b,25,220);
        LogicNode(i,c,"C"+b,25,278);LogicNode(i,right.Y,"S"+b,826,179);LogicNode(i,plus.Y,"C"+(b+1),826,350);
        i.T("Cout = A·B + Cin·(A ⊕ B)",917,464,16.2,Sub,true,1,0,1);
        i.T("亮点表示相连，交叉处无点表示跨线。",22,465,14.2,Dim);
    }
    void DrawNeighbors(Ink i){
        var q=F.Units[gateFocus];int count=q.Design.InputCount;
        i.T("输入与驱动端",26,15,15.6,Sub,true);
        i.T("选中的门",461,15,15.6,Gold,true,0,0,.5);
        i.T("直接负载   /   "+gateLoads.Length,900,15,15.6,Sub,true,0,0,1);
        for(int k=0;k<count;k++){
            int n=q.Input(k),src=F.Drivers[n];
            double y=57+(k+.5)*415/count;
            double pin=260+(k-(count-1)*.5)*(count>=3?16:30);
            double elbow=297+k*21;
            LogicWire(i,n,new(210,y),new(elbow,y),new(elbow,pin),new(430,pin));
            if(src>=0)LogicGate(i,src,165,y);
            else LogicNode(i,n,F.Drivers[n]==-2?"常量":"外部",119,y);
            i.T(q.Design.Names[k+2],268,y-27,13,LogicColor(n),true,1,0,1);
            i.T("N"+n+" = "+LogicLevel(n),23,y-12,14.4,LogicColor(n),true,1,96);
        }
        int f=Math.Min(4,gateLoads.Length);
        LogicWire(i,q.Y,new(506,260),new(642,260));
        i.T("N"+q.Y+" = "+LogicLevel(q.Y),524,230,14,LogicColor(q.Y),true,1);
        if(f==0)LogicNode(i,q.Y,"Y",642,260);
        for(int j=0;j<f;j++){
            int dest=gateLoads[j];var u=F.Units[dest];
            int pin=Enumerable.Range(0,u.Design.InputCount).First(k=>u.Input(k)==q.Y);
            double y=56+(j+.5)*414/f;
            LogicWire(i,q.Y,new(642,260),new(642,y),new(735,y));
            i.T(u.Design.Names[pin+2],693,y-26,12.8,LogicColor(q.Y),true,1);
            LogicGate(i,dest,770,y);
            i.T("N"+u.Y,835,y-10,13.3,Sub,true,1,98);
        }
        if(f>1)i.Circle(642,260,4,LogicColor(q.Y));
        LogicGate(i,gateFocus,461,260);
        i.T(q.Design.Formula,465,355,14.5,Gold,true,1,287,.5);
        i.T("一跳邻接视图，只绘制相连的信号。其余引脚可在对应门内查看。",20,489,13,Dim);
        if(gateLoads.Length>f)i.T($"另有 {gateLoads.Length-f} 个负载  →",912,488,13,Ice,true,0,0,1);
    }
}

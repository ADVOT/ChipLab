using ChipLab.Silicon;
using static ChipLab.Desktop.CircuitBook;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void ChartFollowPlacement(AtlasState s,AtlasPage page,int gate,int j){
        page.Place=j;s.Note="";
        if(page.Kind==ChartKind.Logic&&gate>=0){
            page.Gate=gate;page.Bus=[F.Units[gate].Y];page.Pin=-1;
            s.TraceWire=F.Units[gate].Y;
        }
        ChartPlace(s,page,gate,j);
        ChartSync(s);
    }
    static void MapArrow(Ink i,string color,double pen,params Point[] points){
        if(points.Length<2)return;
        i.Poly(points,"",color,pen,false);
        Point a=points[^1];var d=a-points[^2];
        if(d.Length<4)return;
        d.Normalize();Vector perp=new(-d.Y,d.X);
        i.Poly([a,a-d*9+perp*4,a-d*9-perp*4],color);
    }
    static string GateShort(Kind type)=>type switch{
        Kind.FlipFlop=>"D   Q",Kind.Buffer=>"BUF",Kind.Invert=>"INV",Kind.Mux=>"MUX",_=>type.ToString().ToUpperInvariant()
    };
    void MapHeading(Ink i,string title,string hint,string badge,string color=MapData){
        i.T(title,20,11,19,Bright,true,0,529);
        i.T(badge,805,14,15.1,color,true,0,252,1);
        i.T(hint,21,43,14.6,Sub,false,0,780);
        i.L(19,75,806,75,Line2,1);
    }
    void ChartLogic(Ink i,AtlasState s,QuadSet? q,AtlasPage page,View2D v,bool hit){
        var join=ChartIndex();
        Part p=page.Entrance!;
        var bits=ChartWord(p,page.Row);
        int u=page.Gate;
        // Keep an adder lane in view while selecting its internal gates.
        // Other explicit gate jumps (e.g. the RAM read mux) retain their own source.
        if(p.Name=="Adder"&&page.Bit>=0&&ChartOutputUnit(p,page.Bit,page.Row) is int sum&&sum>=0)u=sum;
        i.Transform(v.Transform);
        if(u>=0&&join?.Loop(u) is {} feedback&&Glass is {} m)
            ChartFlip(i,s,page,v,hit,m,u,feedback);
        else if(u>=0&&p.Name=="Adder"&&ChartAdder(i,s,page,v,hit,p,u)){}
        else if(page.Gate>=0)ChartCone(i,s,page,v,hit);
        else if(page.Place>=0&&join!=null&&page.Bit>=0&&page.Bit<bits.Length){
            int n=bits[page.Bit];int[] group=join.MemoryGroup(n);
            MapHeading(i,$"指令存储器  /  字 {page.Row}  /  bit {page.Bit}","ROM 符号在芯片里对应串行加载链。运行期间由本位反馈，装载时取上一位。",join.Die.Key.ToUpperInvariant()+"  ·  IM");
            double left=109;
            var order=group.OrderBy(j=>join.Die.Chips[j].M.Sequential).ToArray();
            foreach(int id in order){
                var c=join.Die.Chips[id];var r=new Rect(left,119,251,208);
                i.Rect(r.X,r.Y,r.Width,r.Height,Pane,8,page.Place==id?MapPick:Line2,1.6);
                i.T(c.Name,left+15,131,17,Bright,true,1,225);
                i.T(c.M.Name,left+15,157,15,Ice,true,1,225);
                int row=0;
                foreach(int k in c.M.InPins.Concat(c.M.OutPins)){
                    int net=c.Nets[k];
                    i.T(c.M.Pins[k]+"  "+(net>=0?join.Die.Nets[net]:"NC"),left+15,192+row*26,13.8,Sub,false,1,190);
                    i.T(net>=0?Glass!.Local(c)[k].ToString():"—",left+228,192+row*26,14.2,MapData,true,1,35,1);row++;
                }
                if(hit)ChartZone(i,s,v,r,"im-"+id,()=>ChartFollowPlacement(s,page,-1,id),c.Name+" · 进入此装载单元",()=>ChartCell(s,-1,id,r));
                left+=340;
            }
            if(order.Length==2){
                var a=join.Die.Chips[order[0]];var z=join.Die.Chips[order[1]];
                if(z.M.D>=0&&a.M.OutPins.Any(k=>a.Nets[k]>=0&&a.Nets[k]==z.Nets[z.M.D]))
                    MapArrow(i,MapData,2,new Point(360,211),new Point(449,211));
            }
            i.T("运行时 Q = "+ChartText(s,[n])+"   ·   单击定位，双击展开对应标准单元",413,378,16,Mint,true,0,746,.5);
        }else{
            MapHeading(i,"没有独立实现可供展开","该输出属于连接别名、片外存储或当前网表未保留的逻辑。","未绑定",Gold);
            i.T("请返回原图，沿输入或输出端子继续。",413,204,19,Sub,true,0,746,.5);
        }
        i.Pop();
    }
    void ChartFlip(Ink i,AtlasState s,AtlasPage h,View2D v,bool hit,Micro m,int gate,CircuitJoin.Feedback path){
        var mux=m.D.Chips[path.Mux];var ff=m.D.Chips[path.Dff];
        int[] pins=m.Local(mux);int[] pinsQ=m.Local(ff);
        bool high=pins[path.SelPin]==1;
        int old=pinsQ[path.QPin],data=pins[path.DataPin],d=pinsQ[path.DPin],x=pins[path.OutPin];
        bool clear=ff.M.Clear>=0&&pinsQ[ff.M.Clear]==0;
        bool pending=MaskedWord(gate);
        bool known=pins[path.SelPin] is 0 or 1;
        string next=m.Wave!=null?"传播中":C.End?"已停止":pending?"待预测":!known?"选通未知":clear?"异步清零":high?"写入   "+d:"原值保持";
        string context=h.Entrance!.Parent.Owner is {} parent&&Book[parent.Parent].Word.TryGetValue(parent,out int r)?
            $"R{r}   {Asm.R(r)}":Book[h.Block].Title(h.Entrance);
        if(h.Row is int word)context+=" · 字 "+word;
        MapHeading(i,$"{context}    /    bit {h.Bit}    ·    存储回路",
            $"{mux.Name}.{mux.M.Pins[path.SelPin]} = {ChannelLevel(pins[path.SelPin])}    ·    "+(pending?"先根据两路输入预测 Q 的变化。":!known?"未知选通，暂不判定输入。":high?"取 A1 的新数据。":"取 A0 的旧 Q 反馈。")+"实线按单元引脚核对。",next,MapWrite);
        const int cy=220,xf=562,xm=320;
        string off=Sub;string update=known&&high?MapData:off,hold=known&&!high?MapData:off;
        int clk=pinsQ[ff.M.Clock];int rst=ff.M.Clear<0?1:pinsQ[ff.M.Clear];
        string tag(int n)=>n>=0?m.D.Nets[n]:"未接";
        string link=path.ToData.Length==0?tag(mux.Nets[path.OutPin]):"缓冲 ×"+path.ToData.Length;
        string back=path.Return.Length==0?tag(ff.Nets[path.QPin]):"缓冲 ×"+path.Return.Length;
        i.T("反馈  ·  "+back,443,93,13.4,hold,true,1,383,.5);
        MapArrow(i,hold,high?1.7:2.8,new Point(692,cy),new Point(692,121),new Point(210,121),new Point(210,cy-18),new Point(275,cy-18));
        MapArrow(i,update,high?2.8:1.7,new Point(155,cy+18),new Point(275,cy+18));
        i.Rect(22,cy-8,133,52,high?"#133632":"#10202C",5,update,1.25);
        i.T("写入数据",31,cy+3,14,Sub,true,0,82);
        i.T(data.ToString(),138,cy,21,high?MapData:Sub,true,1,32,1);
        i.T(tag(mux.Nets[path.DataPin]),90,cy+51,12.8,Sub,false,1,156,.5);
        MapArrow(i,MapData,2.65,new Point(365,cy),new Point(517,cy));
        i.T("X "+x+"     D "+d,440,cy-30,15,MapData,true,1,140,.5);
        i.T(link,441,cy+10,12.3,Sub,false,1,135,.5);
        MapArrow(i,MapData,2.65,new Point(607,cy),new Point(734,cy));
        i.Circle(692,cy,4.3,MapData);
        i.Rect(734,cy-23,72,46,"#143537",6,MapData);
        i.T("Q  "+old,770,cy-13,17.5,MapData,true,1,64,.5);
        MapArrow(i,MapControl,2.3,new Point(320,351),new Point(320,252));
        MapArrow(i,MapClock,2.3,new Point(542,351),new Point(542,258));
        if(ff.M.Clear>=0)MapArrow(i,MapClock,1.7,new Point(593,350),new Point(593,258));
        i.T(mux.Name+"."+mux.M.Pins[path.SelPin]+" = "+ChannelLevel(pins[path.SelPin]),320,353,16,MapControl,true,1,259,.5);
        i.T(tag(mux.Nets[path.SelPin]),320,378,12.5,Sub,false,1,174,.5);
        i.T("CLK "+clk,539,353,13.7,MapClock,true,1,68,1);
        if(ff.M.Clear>=0)i.T("RESET_B "+rst,594,353,13.7,MapClock,true,1,132);
        void Gate(Placement c,Kind kind,double cx,string name){
            var r=new Rect(cx-54,cy-55,108,108);bool active=h.Place==c.Index,over=hit&&HoverQuad(i,v,r);
            GateBody(i,kind,cx,cy,active?"#392E1D":over?Lift:"#142937",active?MapPick:over?Bright:MapData,active?2.8:1.9);
            if(kind==Kind.Mux){
                i.T("0",cx-34,cy-29,13.2,high?Sub:MapData,true,1);
                i.T("1",cx-34,cy+6,13.2,high?MapData:Sub,true,1);
            }
            i.T(name,cx+(kind==Kind.Mux?5:0),cy-12,16.8,active?MapPick:Bright,true,1,74,.5);
            i.T(c.Name,cx,cy-76,15.8,active?MapPick:Bright,true,1,160,.5);
            i.T(c.M.Name,cx,cy-56,12.8,Sub,false,1,152,.5);
            if(hit)ChartZone(i,s,v,r,"ff-"+(kind==Kind.Mux?"mux":"storage"),()=>ChartFollowPlacement(s,h,gate,c.Index),
                c.Name+"   ·   "+c.M.Name+"\n"+c.M.Mos.Length+" 只 MOS   ·   双击进入真实单元",()=>ChartCell(s,gate,c.Index,r),3);
        }
        Gate(mux,Kind.Mux,xm,"MUX");Gate(ff,Kind.FlipFlop,xf,"D    Q");
        i.L(20,405,805,405,Line2);
        string outcome=m.Wave!=null?"门脚为此时刻的传播样本，不预测写入":C.End?"程序已停止。可回到先前的上升沿检查 Q。":
            pending?"比较选择器两路输入、S 和当前 Q，在讲解栏提交预测。":!known||d is not (0 or 1)||old is not (0 or 1)?"读数不确定，暂不预测翻转。":clear?"清零有效":high?
            old==d?"写使能有效，D 与 Q 相同，这一位会采样但不会翻转。":$"写使能有效，下个上升沿 Q 将从 {old} 变成 {d}。":
            "使能未开，选择 Q 反馈。本位在下个上升沿保持。";
        i.T(outcome,21,416,14.4,MapWrite,true,0,602);
        i.T("一位  /  两个实例",806,416,13.4,Sub,true,0,184,1);
    }

    void ChartGlyph(Ink i,AtlasState s,AtlasPage page,View2D v,bool hit,int u,Point at,double size=1){
        ref readonly var cell=ref F.Units[u];int n=cell.Y;
        var join=ChartIndex();int j=join?.Main(u)??-1;
        var a=j>=0?join!.Die.Chips[j]:null;
        var r=new Rect(at.X-65*size,at.Y-58*size,130*size,120*size);
        bool picked=page.Gate==u;
        bool lit=MapTransient||ChartMode(s)==TraceView.Toggle?ChartFlips(s,[n])!=0:(ChartMask(s)&Flow.Units[u])!=0;
        string color=picked?MapPick:lit?MapData:Sub;
        if(hit&&HoverQuad(i,v,r))color=Bright;
        var m=Matrix.Identity;m.Scale(size,size);m.Translate(at.X,at.Y);
        i.Transform(m);
        GateBody(i,cell.Kind,0,0,picked?"#392F21":lit?"#14362F":"#142431",color,2.3);
        i.T(GateShort(cell.Kind),cell.Kind is Kind.Invert or Kind.Buffer?-15:0,-12,15.4,color,true,1,66,.5);
        i.T(a?.Name??"教学门 "+(u+1),0,-60,14.8,color,true,1,159,.5);
        i.T(ChartText(s,[n]),0,37,16.2,color,true,1,94,.5);
        i.Pop();
        if(hit)ChartZone(i,s,v,r,"unit-"+u,()=>ChartFollowPlacement(s,page,u,j),
            "教学门 "+(u+1)+" · N"+n+"\n"+(a!=null?a.Name+"  "+a.M.Name+" · "+join!.Mapping(u,j):"当前版图没有此门的直接映射"),
            j>=0?()=>ChartCell(s,u,j,r):()=>{ChartFollowPlacement(s,page,u,-1);Notify(s.Note);},3);
    }
    bool ChartAdder(Ink i,AtlasState s,AtlasPage page,View2D v,bool hit,Part p,int sum){
        int bit=page.Bit;
        if((uint)bit>=p.Pins[2].Length||F.Units[sum].Kind!=Kind.Xor)return false;
        int a=p.Pins[0][bit],b=p.Pins[1][bit],x=F.Units[sum].A,cin=F.Units[sum].B;
        int first=F.Drivers[x],carry=FindAddGate(p,bit,Kind.Or);
        if(first<0||carry<0)return false;
        int g=F.Drivers[F.Units[carry].A],r=F.Drivers[F.Units[carry].B];
        bool Match(int u,Kind k,int left,int right)=>u>=p.First&&u<p.End&&F.Units[u].Kind==k&&F.Units[u].A==left&&F.Units[u].B==right;
        if(!Match(first,Kind.Xor,a,b)||!Match(g,Kind.And,a,b)||!Match(r,Kind.And,cin,x))return false;
        MapHeading(i,$"1 位全加器    /    bit {bit}","由底版实际的 2 个异或、2 个与门和 1 个或门组成。点进位可沿 32 位加法器前后移动。","逻辑网 · 实例可查");
        string hue(int node)=>(MapTransient||ChartMode(s)==TraceView.Toggle?ChartFlips(s,[node])!=0:(ChartMask(s)&Flow.Nodes[node])!=0)?MapData:MapCold;
        void Path(int n,params Point[] points)=>MapArrow(i,hue(n),2.2,points);
        void Link(int n,double y,string title,bool left,Action? slide=null){
            var box=new Rect(left?12:692,y-18,121,36);
            i.Rect(box.X,box.Y,box.Width,box.Height,slide!=null&&hit&&HoverQuad(i,v,box)?Lift:Pane,5,slide!=null?MapClock:Line2);
            i.T(title,box.X+9,y-11,14.6,slide!=null?MapClock:Sub,true,1,81);
            i.T(ChartText(s,[n]),box.Right-11,y-12,15.8,hue(n),true,1,34,1);
            if(hit&&slide!=null)QuadZone(i,v,box,"map-carry-"+(left?"in":"out"),slide,"沿已连接的进位线查看相邻一位");
        }
        void NextBit(int lane){
            int u=ChartOutputUnit(p,lane,null);
            if(u<0)return;
            page.Bit=lane;page.Gate=u;page.Bus=[F.Units[u].Y];page.Name="bit "+lane;
            var prior=s.Path[^2];if(prior.Kind==ChartKind.Bits){prior.Bit=lane;prior.Gate=u;prior.Place=ChartIndex()?.Main(u)??-1;page.Portal=ChartBitBox(lane);}
            ChartFollowPlacement(s,page,u,ChartIndex()?.Main(u)??-1);
        }
        Link(a,123,"A"+bit,true);Link(b,190,"B"+bit,true);
        Link(cin,390,(bit>0?"‹ ":"")+"C"+bit,true,bit>0?()=>NextBit(bit-1):null);
        int sumNet=F.Units[sum].Y,carryNet=F.Units[carry].Y;
        Link(sumNet,151,"S"+bit,false);
        bool next=bit+1<p.Pins[2].Length&&F.Drivers[p.Pins[2][bit+1]] is int nextSum&&nextSum>=0&&F.Units[nextSum].B==carryNet;
        Link(carryNet,326,"C"+(bit+1)+(next?"  ›":""),false,next?()=>NextBit(bit+1):null);
        Path(a,new(133,123),new(182,123),new(182,139),new(229,139));
        Path(b,new(133,190),new(203,190),new(203,163),new(229,163));
        Path(a,new(165,123),new(165,269),new(229,269));
        Path(b,new(191,190),new(191,293),new(229,293));
        i.Circle(165,123,3.3,hue(a));i.Circle(191,190,3.3,hue(b));
        Path(x,new(302,151),new(398,151),new(398,139),new(512,139));
        Path(x,new(357,151),new(357,295),new(383,295));
        i.Circle(357,151,3.3,hue(x));
        Path(cin,new(133,390),new(375,390),new(375,319),new(383,319));
        Path(cin,new(333,390),new(333,217),new(477,217),new(477,163),new(512,163));
        i.Circle(333,390,3.3,hue(cin));
        Path(F.Units[g].Y,new(302,281),new(318,281),new(318,236),new(522,236),new(522,314),new(550,314));
        Path(F.Units[r].Y,new(456,307),new(483,307),new(483,338),new(550,338));
        Path(sumNet,new(585,151),new(692,151));
        Path(carryNet,new(623,326),new(692,326));
        ChartGlyph(i,s,page,v,hit,first,new(266,151),.82);ChartGlyph(i,s,page,v,hit,g,new(266,281),.82);
        ChartGlyph(i,s,page,v,hit,r,new(420,307),.82);ChartGlyph(i,s,page,v,hit,sum,new(549,151),.82);
        ChartGlyph(i,s,page,v,hit,carry,new(587,326),.82);
        i.T("S = A ⊕ B ⊕ Cᵢ      Cₒ = (A ∧ B) ∨ ((A ⊕ B) ∧ Cᵢ)",408,418,15.6,Sub,false,0,780,.5);
        return true;
    }
    void ChartCone(Ink i,AtlasState s,AtlasPage page,View2D v,bool hit){
        int center=page.Gate;var cell=F.Units[center];var owner=F.Owner(center);
        bool mux=cell.Kind==Kind.Mux;
        string origin="教学门 "+(center+1)+"  ·  "+owner.Title+(page.Bit>=0?"   /   第 "+page.Bit+" 位":"   /   内部逻辑");
        MapHeading(i,origin,mux?"选择端 C 取 0 时选 A，取 1 时选 B。只高亮当前选中的输入支路与选择端。":
            "按实际节点连接展开相邻的门。单击选择节点，双击进入对应的物理标准单元。",ChartIndex()?.Mapping(center)??"教学逻辑");
        int count=cell.Design.InputCount;
        int? sel=mux?(int?)ChartValue(s,[cell.C]):null;
        var loads=ChartLoads(center);int total=loads.Length;
        int start=Math.Min(Math.Max(0,total-1)/3,Math.Max(0,page.Index))*3;
        var shown=loads.Skip(start).Take(3).ToArray();
        double y0=244;
        string role(int pin)=>cell.Kind switch{
            Kind.Mux=>pin==2?"C 选通":pin==0?"A  /  0":"B  /  1",
            Kind.FlipFlop=>new[]{"D","WE","RST","CLK"}[pin],_=>((char)('A'+pin)).ToString()
        };
        void End(int u,int n,Rect r,string tag,bool upstream){
            var part=u>=0?F.Owner(u):null;
            var join=ChartIndex();int j=join?.Main(u)??-1;
            var label=IsSystemPart(part)?part!.Name:part!=null&&part.Parent.Layout!=null?Book[part.Parent].Title(part):F.Drivers[n]==-2?"固定电平":"外部输入";
            var color=upstream?Ice:Mint;
            i.Rect(r.X,r.Y,r.Width,r.Height,hit&&HoverQuad(i,v,r)?Lift:Pane,6,Line2);
            i.T(label,r.Left+10,r.Top+5,13.9,color,true,0,r.Width-63);
            i.T(ChartText(s,[n]),r.Right-12,r.Top+3,16.8,Bright,true,1,40,1);
            i.T(tag+"  N"+n,r.Left+10,r.Top+27,13.3,Sub,true,1,r.Width-18);
            i.T(j>=0?join!.Die.Chips[j].Name+"  "+join.Die.Chips[j].M.Name:u>=0?"教学门 "+(u+1):"原图引脚",r.Left+10,r.Top+46,13,Dim,false,1,r.Width-16);
            if(hit&&u>=0)ChartZone(i,s,v,r,"cone-"+u+"-"+n,()=>{
                ChartPoint(s,part!,[n]);
            },part!.Path+"\n单击回到原图，双击进入此门",()=>ChartJumpGate(s,u),2);
        }
        for(int pin=0;pin<count;pin++){
            int n=cell.Input(pin);int src=F.Drivers[n];
            double top=y0+(pin-(count-1)*.5)*Math.Min(95,224.0/Math.Max(1,count-1));
            double tip=y0+(pin-(count-1)*.5)*Math.Min(25,51.0/Math.Max(1,count-1));
            bool active=MapTransient||ChartMode(s)==TraceView.Toggle?ChartFlips(s,[n])>0:!mux||pin==2||pin==sel;
            string ink=!active?MapCold:mux&&pin==2?MapControl:MapData;
            End(src,n,new(16,top-34,207,68),role(pin),true);
            double bend=260+pin*17;
            MapArrow(i,ink,2.25,new Point(223,top),new Point(bend,top),new Point(bend,tip),new Point(361,tip));
            i.T(role(pin),350,tip-18,12.3,ink,true,0,75,1);
        }
        ChartGlyph(i,s,page,v,hit,center,new(410,y0),1.08);
        MapArrow(i,MapData,2.3,new Point(459,y0),new Point(557,y0));
        i.T("N"+cell.Y,505,y0-25,13.2,Sub,true,1,91,.5);
        if(shown.Length==0)i.T("无后续逻辑门",605,y0-11,15,Bright,true,0,190);
        for(int index=0;index<shown.Length;index++){
            int u=shown[index];double y=y0+(index-(shown.Length-1)*.5)*94;
            End(u,cell.Y,new(598,y-34,211,68),"接收",false);
            MapArrow(i,MapData,2.1,new Point(554,y0),new Point(554,y),new Point(598,y));
        }
        if(shown.Length>1)i.Circle(554,y0,3.5,MapData);
        var btn=new Rect(564,393,243,42);
        i.T($"{total} 个接收端"+(total>3?$"    {start/3+1}/{(total+2)/3}  下一页 ›":""),801,406,14.4,Ice,true,0,230,1);
        if(total>3&&hit)QuadZone(i,v,btn,"map-cone-next",()=>{page.Index=(start/3+1)%((total+2)/3);scene.InvalidateVisual();},"逐页核对全部负载");
    }
    Fabric? loadsFabric;int savedGate=-1;int[] savedLoads=[];
    int[] ChartLoads(int gate){
        if(loadsFabric==F&&savedGate==gate)return savedLoads;
        loadsFabric=F;savedGate=gate;
        var list=new List<int>();int n=F.Units[gate].Y;
        for(int u=0;u<F.Units.Length;u++){
            ref readonly var c=ref F.Units[u];
            for(int k=0;k<c.Design.InputCount;k++)if(c.Input(k)==n){list.Add(u);break;}
        }
        return savedLoads=list.ToArray();
    }
    void ChartJumpGate(AtlasState s,int u){
        var p=F.Owner(u);
        if(IsSystemPart(p)){
            if(ChartIntegrated&&s.Root==F.Cache)s=ChartDomain(false);
            ChartSystemFocus(s,u);ChartSystemLogic(s,u);return;
        }
        if(InCache(p)!=(s.Root==F.Cache)){
            if(ChartIntegrated)s=ChartDomain(InCache(p));
            else{ChartPoint(s,p);s=Atlas;}
        }
        ChartHistory(s);ChartPath(s,p.Parent,p,true);
        var cell=F.Units[u];
        int j=ChartIndex()?.Main(u)??-1;
        var page=new AtlasPage(p.Parent,"教学门 "+(u+1),p,ChartKind.Logic){Gate=u,Place=j,Mark=p,Bit=cell.Lane,Bus=[cell.Y]};
        ChartReverseWord(page,p,j,u,cell.Y);
        ChartPlace(s,page,u,j);ChartPush(s,page);
    }
}

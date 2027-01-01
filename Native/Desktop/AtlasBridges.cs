using static ChipLab.Desktop.CircuitBook;
using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Display a small set of current data paths. The end positions are the
    // two real tunnel sockets. Virtual hops have no propagation delay.
    readonly record struct MapArc(TunnelBridge Link,Point A,Point B,string Color,int Score,bool Selected,bool Strong);
    List<MapArc> ChartBridges(Ink i,AtlasState s,AtlasPage page,View2D view,bool paper,int[]? selected,
                             Part? hovered,CircuitBook.Span? line,CircuitDestinations.Branch? branch){
        var result=new List<MapArc>();
        if(!s.ShowBridges)return result;
        var src=Book[page.Block];if(src.Bridges.Length==0)return result;
        int mask=ChartMask(s);
        bool flips=MapTransient||ChartMode(s)==TraceView.Toggle;
        var camera=view.Transform;
        Point Socket(Part t){
            var point=t.Shape().Ports[0].At;
            return camera.Transform(new Point(point[0],point[1]));
        }
        foreach(var link in src.Bridges){
            bool chosen=SameBus(selected,link.Bits)||page.Tapped&&selected is [var bit]&&link.Bits.Contains(bit);
            bool over=hovered==link.To||hovered==link.From||SameBus(line?.Bits,link.Bits);
            bool toward=branch?.Bridges.Contains(link)==true;
            // Signal equality may light many tunnel copies. In a selected
            // write path only the hop to a confirmed receiver is highlighted.
            if(branch!=null&&!toward&&!over)continue;
            bool focus=over||chosen||toward;
            var kind=src.KindOf(link.Bits);
            int active=Flow.ForBus(link.Bits);
            bool primary=Flow.Primary(active);
            if(!focus){
                if(selected!=null||kind==SignalKind.Clock)continue;
                if(flips?ChartFlips(s,link.Bits)==0:(active&mask)==0)continue;
                if(link.Bits.Length<4&&(!primary||kind!=SignalKind.Control))continue;
            }
            bool Receives(Port port){
                var p=port.Part;
                if((Flow.Parts[p.Id]&mask)==0)return false;
                if(p.Name=="Multiplexer"&&port.Index<MuxWays(p))return F.Word(p.Pins[MuxWays(p)])==port.Index;
                if(p.Name=="Register"&&port.Index!=0&&src.Registers.TryGetValue(p,out var storage))
                    return storage.Any(c=>F.Drivers[c.Y]>=0&&(Flow.Captures[F.Drivers[c.Y]]&mask)!=0);
                return true;
            }
            bool consumer=link.Directed&&link.Receivers.Any(Receives);
            if(!flips&&!focus&&link.Receivers.Length>0&&link.Directed&&!consumer)continue;
            var a=Socket(link.From);var b=Socket(link.To);
            if(!view.Area.Contains(a)||!view.Area.Contains(b)||(b-a).Length<(focus?24:65))continue;
            int priority=(focus?10000:0)+(primary?1500:0)+(link.Directed?210:0)+Math.Min(32,link.Bits.Length)*12;
            if(!flips&&consumer&&link.Receivers.Any(p=>p.Part.Name is "Multiplexer" or "ALU"))priority+=260;
            if(link.Label is "E_OpB" or "E_ALU")priority+=315;
            if(link.Label is "Instr" or "PC" or "RegData" or "E_FA" or "E_FB" or "M_Result" or "W_Value"
                or "OutData" or "MemAddr" or "MemData" or "Way" or "Found")priority+=320;
            result.Add(new(link,a,b,toward?MapPending(paper):focus?MapChosen(paper):MapTone(kind,paper),priority,focus,primary||flips));
        }
        int budget=Math.Clamp((int)(view.Area.Width*view.Area.Height/128000),2,7);
        var ordered=new List<MapArc>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var arc in result.OrderByDescending(x=>x.Score).ThenBy(x=>(x.A-x.B).Length)){
            if(!arc.Selected&&(!seen.Add(arc.Link.Label)||budget--<=0))continue;
            ordered.Add(arc);
        }
        return ordered;
    }
    static (Point,Point) ChartBend(MapArc a){
        var delta=a.B-a.A;
        double dist=Math.Min(82,delta.Length*.25);
        double side=a.Link.From.Id%2==0?dist:-dist;
        if(Math.Abs(delta.Y)>Math.Abs(delta.X))
            return (a.A+new Vector(side,delta.Y*.25),a.B+new Vector(side,-delta.Y*.25));
        return (a.A+new Vector(delta.X*.25,side),a.B+new Vector(-delta.X*.25,side));
    }
    void ChartDrawBridges(Ink i,List<MapArc> arcs,AtlasState s,bool hit,bool paper){
        foreach(var a in arcs.OrderBy(p=>p.Selected)){
            var (c1,c2)=ChartBend(a);
            double weight=a.Selected?2.1:a.Strong?1.65:1.33;
            var ink=Alpha(a.Color,a.Selected?.98:a.Strong?.77:.49);
            var curve=new StreamGeometry();
            using(var w=curve.Open()){
                w.BeginFigure(a.A,false,false);
                w.BezierTo(c1,c2,a.B,true,true);
            }
            curve.Freeze();
            var pen=new Pen(B(ink).CloneCurrentValue(),weight){DashStyle=new DashStyle([3.3,3.0],0),DashCap=PenLineCap.Round};
            pen.Freeze();i.D.DrawGeometry(null,pen,curve);
            string back=paper?"#FFFFFF":"#0D1B25";
            i.Circle(a.A.X,a.A.Y,2.65,back,a.Color,1.3);
            if(a.Link.Directed){
                var d=a.B-c2;d.Normalize();
                var t=a.B-d*4;Vector n=new(-d.Y,d.X);
                i.Poly([t,t-d*8+n*3.65,t-d*8-n*3.65],ink);
            }else i.Circle(a.B.X,a.B.Y,2.65,back,a.Color,1.3);
            if(hit&&i.Surface is {} surf){
                var area=ChartPad(curve.Bounds,5,5);
                var hitPen=new Pen(Brushes.White,9);hitPen.Freeze();
                var link=a.Link;
                surf.Zones.Add(new(area,"map-tunnel-"+link.From.Id+"-"+link.To.Id,
                    ()=>ChartChoose(s,null,link.Bits),
                    link.Label+"    "+ChartText(s,link.Bits)+"    "+link.Bits.Length+" bit\n虚线表示同页隧道关联，非新增走线。"+
                    (link.Directed?"已核对唯一驱动端。":"未确定驱动方向。")+"\n双击定位另一端",
                    ()=>ChartPoint(s,(surf.Pointer-a.A).Length<(surf.Pointer-a.B).Length?link.To:link.From,link.Bits,0),
                    p=>curve.StrokeContains(hitPen,p)));
            }
        }
    }
    HashSet<int> ChartBridgeTags(Ink i,AtlasState s,View2D view,bool hit,bool paper,List<Rect> placed,List<MapArc> arcs){
        var done=new HashSet<int>();
        foreach(var a in arcs){
            var bridge=a.Link;
            if(done.Contains(bridge.Bits[0]))continue;
            var (c1,c2)=ChartBend(a);
            Point Center(double t){
                double h=1-t;
                return new(a.A.X*h*h*h+3*c1.X*t*h*h+3*c2.X*t*t*h+a.B.X*t*t*t,
                           a.A.Y*h*h*h+3*c1.Y*t*h*h+3*c2.Y*t*t*h+a.B.Y*t*t*t);
            }
            var value=ChartText(s,bridge.Bits);
            string text=bridge.Label+(!s.ShowValues||value=="—"?"":"  "+value);
            double fs=view.Area.Width<670?10.6:12;
            double width=ChartWidth(text,fs)+15,h=fs+8;
            var label=ChartLabelSpace(placed,view.Area,width,h,Center(.5),Center(.36),Center(.64),Center(.76),Center(.24));
            if(label.IsEmpty)continue;
            string back=paper?"#F6FAFF":"#0E1B27";
            i.Rect(label.X,label.Y,width,h,back,4,Alpha(a.Color,.6),1);
            i.T(text,label.X+width*.5,label.Top+1.8,fs,a.Color,true,1,width-6,.5);
            done.Add(bridge.Bits[0]);
            if(hit)i.Target(label,"map-hop-"+bridge.From.Id+"-"+bridge.To.Id,()=>ChartChoose(s,null,bridge.Bits),
                "同一根信号线   ·   "+bridge.Label+"   "+bridge.Bits.Length+" 位\n查看隧道相连的全部端子",()=>{
                    ChartChoose(s,null,bridge.Bits);ChartMenu(s,RouteMode.Terminals);
                });
        }
        return done;
    }
}

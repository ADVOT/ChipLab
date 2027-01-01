using ChipLab.Silicon;
using static ChipLab.Desktop.CircuitBook;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    const string MapData="#62DFAC",MapControl="#FFAD64",MapClock="#70B9FF",MapWrite="#CB9CFF",MapPick="#FFDA69",MapCold="#526C7F";
    static string MapTone(SignalKind kind,bool paper=false)=>kind switch{
        SignalKind.Clock=>paper?"#135BA3":MapClock,SignalKind.Control=>paper?"#B45416":MapControl,
        _=>paper?"#087858":MapData
    };
    static string MapChosen(bool paper)=>paper?"#946400":MapPick;
    static string MapPending(bool paper)=>paper?"#7838A9":MapWrite;
    static string MapKind(SignalKind role)=>role switch{SignalKind.Clock=>"同步",SignalKind.Control=>"控制",_=>"数据"};
    static string MapLabel(TraceView mode)=>mode switch{TraceView.Toggle=>"实际翻转",TraceView.Conducting=>"器件导通",_=>"数据依赖"};
    byte ChartMask(AtlasState s)=>quadOpen&&!C.Isolated?(byte)DisplayMask:s.StageOnly||tracked>0?(byte)Flow.Focus:(byte)31;
    TraceView ChartMode(AtlasState s)=>quadOpen&&quad!=null?quad.Trace:s.Trace;
    Micro? ChartEventScope=>quadOpen?quad?.Inside:tier==3&&gatePart==null?Glass:null;
    bool MapTransient=>ChartEventScope?.Wave!=null;
    void ChartReplay(int direction){
        if(ChartEventScope is not {Wave:{} w} m)return;
        if(direction==0)m.Wave=null;
        else w.Seek(Math.Clamp(w.Index+direction,-1,w.Count-1));
        scene.InvalidateVisual();
    }
    uint? ChartValue(AtlasState s,int[] bus,bool prior=false){
        if(bus.Length is 0 or >32)return null;
        if(ChartEventScope is {Wave:not null} scope)
            return s.Sources?.Read(bus,prior?scope.Old:scope.V);
        return Fabric.Read(bus,prior?F.PreviousLevels:F.Values);
    }
    string ChartText(AtlasState s,int[] bus,bool prior=false)=>
        ChartValue(s,bus,prior) is uint v?CircuitBook.Format(v,bus.Length):"—";
    int ChartFlips(AtlasState s,int[] bits){
        if(ChartEventScope is {Wave:not null} scope){
            int tally=0;
            foreach(int w in bits)if(s.Sources?.Net(w) is int n&&n>=0&&scope.V[n]!=scope.Old[n])tally++;
            return tally;
        }
        int count=0;foreach(int w in bits)if(F.Values[w]!=F.PreviousLevels[w])count++;
        return count;
    }
    HashSet<int> mapWrites=[];
    HashSet<int> mapNext=[];
    Fabric? mapWriteFabric;long mapWriteEpoch=-1;int mapWriteScope=-1;
    void ChartWrites(AtlasState s){
        int mask=ChartMask(s);
        if(mapWriteFabric==F&&mapWriteEpoch==F.Revision&&mapWriteScope==mask)return;
        mapWriteFabric=F;mapWriteEpoch=F.Revision;mapWriteScope=mask;
        mapWrites.Clear();mapNext.Clear();
        if(C.End)return;
        foreach(int u in F.Storage){
            if((Flow.Captures[u]&mask)==0)continue;
            ref readonly var c=ref F.Units[u];
            if(F.Values[c.B]==0&&F.Values[c.C]==0)continue;
            var p=F.Owner(u);
            if(C.Linked&&p.Parent.Name=="DM")continue;
            mapNext.Add(c.Y);
            while(p!=null&&mapWrites.Add(p.Id))p=p.Parent.Owner;
        }
    }
    bool ChartEnabled(int n){
        int u=F.Drivers[n];
        if(u<0||C.End)return false;
        ref readonly var c=ref F.Units[u];
        return c.Kind==Kind.FlipFlop&&(F.Values[c.B]!=0||F.Values[c.C]!=0)&&
            (!C.Linked||F.Owner(u).Parent.Name!="DM");
    }
    static double ChartDistance(Point p,Rect r){
        double dx=p.X-Math.Clamp(p.X,r.Left,r.Right),dy=p.Y-Math.Clamp(p.Y,r.Top,r.Bottom);
        return Math.Sqrt(dx*dx+dy*dy);
    }
    static bool ChartVisible(Rect r,Rect screen)=>!r.IsEmpty&&r.IntersectsWith(screen);
    static bool IsJunction(Part p)=>p.Name is "Tunnel" or "Pin" or "Probe" or "Text" or "Splitter" or "Constant" or "Clock";
    static bool SameBus(int[]? a,int[]? b)=>a!=null&&b!=null&&a.AsSpan().SequenceEqual(b);
    (Part? Element,CircuitBook.Span? Line) ChartNear(CircuitBook.Page src,View2D view,Point pt){
        if(!view.Area.Contains(pt))return default;
        var x=view.Inverse.Transform(pt);double scale=Math.Sqrt(Math.Abs(view.Transform.Determinant));
        double pad=Math.Clamp(2.6/scale,.4,10);
        Part? chosen=null;double area=double.MaxValue;
        foreach(var p in src.Block.Drawn()){
            if(p.Name=="Text")continue;
            var r=BoundsOf(p.Shape().Box);
            if(ChartDistance(x,r)>pad)continue;
            double weight=r.Width*r.Height;
            if(weight<area){chosen=p;area=weight;}
        }
        if(chosen!=null)return(chosen,null);
        double best=Math.Min(12,5.5/scale);CircuitBook.Span? span=null;
        foreach(var w in src.Wires){
            if(w.Bits.Length==0)continue;
            double d=ChartDistance(x,w.Bounds);
            if(d>=best)continue;best=d;span=w;
        }
        return(null,span);
    }
    Part? ChartSelection(AtlasPage page){
        if(atlasView is {} drawing&&drawing.Here==page&&(drawing.NoSymbol||drawing.Elsewhere!=null))return null;
        if(page.Mark!=null||page.Bus!=null||page.Place>=0)return page.Mark;
        if(quadOpen&&quad!=null&&quad.Inside.Cell>=0){
            int u=UnitFor(quad.Inside,quad.Inside.Cell);
            if(u>=0){
                for(Part? p=F.Owner(u);p!=null;p=p.Parent.Owner)
                    if(p.Parent==page.Block&&Book[page.Block].Titles.ContainsKey(p))return p;
            }
        }
        if(selected?.Parent==page.Block&&Book[page.Block].Titles.ContainsKey(selected))return selected;
        return null;
    }
    Rect ChartMarker(AtlasState s,AtlasPage page){
        if(page.Kind==ChartKind.Extension&&page.Gate>=0)return SystemDrawing.RectOfGate(SystemMap.Gate[page.Gate]);
        if(page.Kind==ChartKind.Sheet){
            var src=Book[page.Block];
            if(page.Bus is {Length:>0} bus&&src.Segments.TryGetValue(bus[0],out var spans)){
                var line=spans.Where(w=>SameBus(bus,w.Bits)).MaxBy(w=>w.Bounds.Width+w.Bounds.Height);
                if(line!=null)return ChartPad(line.Bounds,3,3);
            }
            if(ChartSelection(page) is {} p)return BoundsOf(p.Shape().Box);
        }else if(page.Kind==ChartKind.Bits&&page.Bit>=0)return ChartBitBox(page.Bit);
        return page.Extent;
    }
    readonly record struct ChartSegment(CircuitBook.Span Line,Point Start,Point End,string Color,bool Chosen,bool Flipped,int Mask,bool Primary);
    void ChartSheet(Ink i,AtlasState s,QuadSet? q,AtlasPage page,View2D view,bool hit,bool paper){
        var b=page.Block;var src=Book[b];
        if(SheetWhenReady(b,paper) is not {} art)return;
        var bounds=Rect.Transform(view.Area,view.Inverse);
        var mat=view.Transform;double z=Math.Sqrt(Math.Abs(mat.Determinant));
        bool tiny=view.Area.Width<415||view.Area.Height<207;
        bool sample=MapTransient;
        var mode=ChartMode(s);
        int mask=ChartMask(s);
        var route=page==s.Here&&mode==TraceView.Dependency?ChartDataPath(s):null;
        var branch=route is {Selected:>=0}?route.OnSheet(src):null;
        var chosen=ChartSelection(page);
        if(chosen?.Parent!=b)chosen=null;
        var selectedBits=page.Bus;
        if(selectedBits==null&&chosen?.Name is "Pin" or "Tunnel" or "Probe"&&chosen.Pins.Length>0)selectedBits=chosen.Pins[0];
        bool returning=PrimaryPipe&&b==F.Cpu&&selectedBits is {Length:32}&&SameBus(selectedBits,F.Cpu.Bus("RegData"));
        var hover=hit?ChartNear(src,view,i.Pointer):default;
        var live=new List<ChartSegment>();
        var tags=new List<(Part P,Rect Rect,int Rank,string Name,string Ink)>();
        var occupied=new List<Rect>();
        var arcs=tiny?[]:ChartBridges(i,s,page,view,paper,selectedBits,hover.Element,hover.Line,branch);
        i.Transform(mat);
        if(paper)i.Rect(src.Bounds.X,src.Bounds.Y,src.Bounds.Width,src.Bounds.Height,"#FFFFFF");
        i.D.PushOpacity(paper?.82:.89);i.D.DrawDrawing(art.Lines);i.Pop();
        foreach(var ln in src.Wires){
            if(!ln.Bounds.IntersectsWith(bounds)||ln.Bits.Length==0)continue;
            int all=Flow.ForBus(ln.Bits);
            bool exact=SameBus(ln.Bits,selectedBits);
            bool partial=!exact&&selectedBits!=null&&Overlap(ln.Bits,selectedBits);
            bool focus=exact||hover.Line==ln||page.Tapped&&partial;
            bool picked=focus||partial;
            bool changed=ChartFlips(s,page.Tapped&&picked?selectedBits!:ln.Bits)>0;
            bool active=sample||mode==TraceView.Toggle?changed:(all&mask)!=0;
            bool top=(all&Flow.Focus)!=0;
            bool toward=branch?.Spans.Contains(ln)==true;
            if(!picked&&!active&&!toward)continue;
            string color=picked?MapChosen(paper):MapTone(ln.Role,paper);
            var a=ln.Segment.Ends;
            var p=new Point(a[0],a[1]);var e=new Point(a[2],a[3]);
            var entry=new ChartSegment(ln,p,e,color,focus,changed,all,top);
            live.Add(entry);
        }
        // Draw secondary conductors first and a selected bus last. Markers
        // show observed endpoint changes; direction is never inferred from
        // the arbitrary order of the two stored wire coordinates.
        foreach(var x in live.OrderBy(t=>t.Chosen?3:t.Primary?2:1)){
            var ln=x.Line;
            double stroke=Math.Max(tiny?1.03:ln.Bits.Length>1?2.25:1.6,(ln.Bits.Length>1?2.65:1.42)*z);
            if(x.Chosen)stroke=Math.Max(3,stroke*1.23);
            double emph=x.Primary||x.Chosen||mode==TraceView.Toggle?1:.75;
            if(!tiny&&branch?.Spans.Contains(ln)==true){
                i.L(x.Start,x.End,Alpha(MapPending(paper),.44),(stroke+5)/z);
            }
            if(!tiny&&(x.Primary||x.Chosen))i.L(x.Start,x.End,Alpha(x.Color,paper?.12:.15),(stroke+3)/z);
            i.L(x.Start,x.End,Alpha(x.Color,emph),stroke/z);
            var chord=x.End-x.Start;double length=chord.Length*z;
            if(!tiny&&s.ShowArrows&&length>(x.Chosen?45:z<.8?101:79)){
                int sense=src.Direction.Sense(ln,page.Tapped&&x.Chosen?selectedBits![0]:-1);
                if(sense!=0){
                    var d=chord;d.Normalize();d*=sense;
                    var at=x.Start+chord*(x.Flipped?.72:.55);
                    double size=Math.Clamp(stroke*z*1.65+2.6,5.1,8.1)/z;
                    var across=new Vector(-d.Y,d.X);
                    i.Poly([at+d*size,at-d*size*.69+across*size*.85,at-d*size*.36,at-d*size*.69-across*size*.85],
                        x.Color,paper?"#FCFEFF":"#0B1720",.93/z);
                }
            }
            if(x.Flipped&&!tiny&&length>66){
                var h=x.Start+(x.End-x.Start)*.5;
                i.Circle(h.X,h.Y,3.2/z,paper?"#FFFFFF":"#101925",x.Color,1.45/z);
            }
        }
        if(arcs.Count>0){
            i.Pop();ChartDrawBridges(i,arcs,s,hit,paper);i.Transform(mat);
        }
        if(hit){
            // No boxes around long diagonal areas. A span responds only
            // inside a fixed screen-distance from its true source line.
            foreach(var ln in src.Wires){
                if(ln.Bits.Length==0||!ln.Bounds.IntersectsWith(bounds))continue;
                var area=ChartPad(ln.Bounds,Math.Min(14,4.7/z),Math.Min(14,4.7/z));
                string tip=ln.Tag+"    "+ChartText(s,ln.Bits)+"   /   "+ln.Bits.Length+" bit\n"+MapKind(ln.Role)+
                    "   ·   "+ChartFlips(s,ln.Bits)+" 位翻转"+(src.Direction.Sense(ln)!=0?"   ·   箭头指向接收端":"   ·   只标连通")+ "   ·   单击追踪";
                QuadZone(i,view,area,"map-wire-"+ln.Segment.Ends[0]+"-"+ln.Segment.Ends[1]+"-"+ln.Segment.Ends[2]+"-"+ln.Segment.Ends[3],
                    ()=>ChartChoose(s,null,ln.Bits),tip,()=>{ChartChoose(s,null,ln.Bits);ChartMenu(s,RouteMode.Terminals);});
            }
        }
        var hits=new List<(Part P,Rect R)>();
        var rendered=b.Drawn();
        for(int id=0;id<rendered.Length;id++){
            var p=rendered[id];var r=BoundsOf(p.Shape().Box);
            if(!r.IntersectsWith(bounds)&&!art.Parts[id].Bounds.IntersectsWith(bounds))continue;
            bool marked=chosen==p;
            if(!marked&&p==hover.Element){
                var over=ChartPad(r,2/z,2/z);
                i.Rect(over.X,over.Y,over.Width,over.Height,Alpha(Ice,.1),1/z,Ice,1.25/z);
            }
            if(p.Name=="Text"){
                i.D.DrawDrawing(art.Parts[id]);
                if(!tiny&&z>.42)occupied.Add(ChartPad(Rect.Transform(r,mat),2,2));
                continue;
            }
            int stages=Flow.Parts[p.Id]&mask;
            bool write=!sample&&mapWrites.Contains(p.Id);
            bool changing=mode==TraceView.Toggle||sample;
            bool hot=changing?p.Pins.Any(bus=>ChartFlips(s,bus)>0):stages!=0;
            bool active=marked||hot||write;
            string tint=marked?MapChosen(paper):write?MapPending(paper):
                p.Name is "Controller" or "Control" or "Decoder"?MapTone(SignalKind.Control,paper):
                p.Name=="Clock"?MapTone(SignalKind.Clock,paper):MapTone(SignalKind.Data,paper);
            bool shape=!IsJunction(p);
            if(marked||shape&&(hot||write)){
                var glow=ChartPad(r,marked?2.7/z:1/z,marked?2.7/z:1/z);
                i.Rect(glow.Left,glow.Top,glow.Width,glow.Height,Alpha(tint,marked?.18:.09),2/z);
            }
            bool faint=!active&&!paper&&p.Name!="Text";
            if(faint)i.D.PushOpacity(.67);
            i.D.DrawDrawing(art.Parts[id]);if(faint)i.Pop();
            if(marked||shape&&(write||hot&&z>.24)){
                var halo=ChartPad(r,marked?2.4/z:1.1/z,marked?2.4/z:1.1/z);
                if(marked&&tiny){
                    // Keep a legible keyline even at less than 1/6 sheet scale.
                    i.Rect(halo.Left,halo.Top,halo.Width,halo.Height,"",.8/z,paper?"#473308":"#111518",4.65/z);
                    i.Rect(halo.Left,halo.Top,halo.Width,halo.Height,Alpha(MapPick,.13),.8/z,"#FFCE52",2.56/z);
                }else i.Rect(halo.Left,halo.Top,halo.Width,halo.Height,"",2.5/z,
                    Alpha(tint,marked?1:write?.96:.56),(marked?1.95:write?1.48:1.12)/z);
            }
            if(write&&shape&&!tiny){
                double rad=Math.Clamp(r.Width*z*.18,2.6,5.5)/z;
                i.Circle(r.Right,r.Top,rad,MapPending(paper),paper?"#FFFFFF":Bg,1/z);
            }
            if(hit&&p.Name!="Text")hits.Add((p,r));
            if(tiny||p.Name=="Text")continue;
            var rect=Rect.Transform(r,mat);
            if(shape||z>.83)occupied.Add(ChartPad(rect,2,2));
            bool major=p.Child!=null||p.Name=="Register"&&p.Pins[0].Length>1;
            if(major&&z<1.15||marked&&shape){
                var title=src.Titles[p];
                int rank=marked?40:write?30:p.Child!=null?20:10;
                if(!sample&&p.Child!=null&&p.Name=="GRF-32"&&!C.Isolated&&!C.End&&C.Committing&&C.WriteReg>0)title+="   "+Asm.R(C.WriteReg);
                if(p.Name=="Register"&&p.Label.Length==0&&p.Parent.Name=="GRF-Word")title="REG · 32";
                if(p.Name=="Cache Group"&&C.Memory.Active&&p.Child==C.Group)title+=C.Hit?"  命中":"  缺失";
                if(returning&&p.Name=="GRF-32"&&SameBus(p.Port("WD"),selectedBits)){
                    title="GRF · WD";rank=65;tint=MapChosen(paper);active=true;
                }
                if(returning&&p.Name=="Register"&&SameBus(p.Port(0),selectedBits)){
                    title="WB · RegData";rank=66;tint=MapChosen(paper);active=true;
                }
                if(hot)rank+=5;
                tags.Add((p,rect,rank,title,active?tint:paper?"#3B556D":"#A1B6C9"));
            }
        }
        if(hit){
            foreach(var (p,r) in hits.OrderByDescending(h=>h.R.Width*h.R.Height)){
                var place=ChartPad(r,Math.Clamp(2.35/z,0,9),Math.Clamp(2.35/z,0,9));
                var tip=ChartTip(s,p);
                ChartZone(i,s,view,place,"part-"+p.Id,()=>ChartChoose(s,p),tip,
                    ChartStepAllowed(p)?()=>ChartExpand(s,p):null);
                if(z>1.4||chosen==p&&z>.65){
                    for(int j=0;j<p.Pins.Length;j++){
                        var pin=p.Shape().Ports[j];var bits=p.Pins[j];if(bits.Length==0)continue;
                        int k=j;bool mark=SameBus(bits,selectedBits)||page.Tapped&&bits.Contains(selectedBits![0]);
                        double x=pin.At[0],y=pin.At[1],diameter=(mark?5:3.9)/z;
                        var point=new Rect(x-diameter,y-diameter,diameter*2,diameter*2);
                        var clr=mark?MapChosen(paper):MapTone(src.KindOf(bits),paper);
                        if(mark||hover.Element==p||z>2.6)i.Circle(x,y,diameter*.75,clr,paper?"#FFFFFF":Bg,1/z);
                        QuadZone(i,view,point,"map-pin-"+p.Id+"-"+j,()=>ChartChoose(s,p,bits,k),
                            $"{src.Title(p)}  /  {PinName(p,k)}    {ChartText(s,bits)}\n{bits.Length} bit   ·   {src.Name(bits)}   ·   查看相连端子",
                            ()=>{ChartChoose(s,p,bits,k);ChartMenu(s,RouteMode.Terminals);});
                    }
                }
            }
        }
        i.Pop();
        if(!tiny){
            if(hit&&!s.FloatingMap.IsEmpty)occupied.Add(ChartPad(s.FloatingMap,4,4));
            ChartLabels(i,s,view,hit,paper,tags,occupied,live,arcs);
        }
    }

    static double ChartWidth(string label,double font)=>Math.Ceiling(label.Sum(ch=>ch>255?font:font*.585));
    static Rect ChartLabelSpace(List<Rect> placed,Rect bound,double w,double h,params Point[] centers){
        foreach(var c in centers){
            var r=new Rect(c.X-w*.5,c.Y-h*.5,w,h);
            if(!bound.Contains(r)||placed.Any(t=>t.IntersectsWith(r)))continue;
            placed.Add(ChartPad(r,4,3));return r;
        }
        return Rect.Empty;
    }
    void ChartLabels(Ink i,AtlasState s,View2D v,bool hit,bool paper,
        List<(Part P,Rect Rect,int Rank,string Name,string Ink)> tags,List<Rect> occupied,List<ChartSegment> live,List<MapArc> arcs){
        bool dense=v.Area.Width<675||v.Area.Height<340;
        string back=paper?"#F4FBFE":"#101F2C";
        double font=dense?10.5:12.2;
        int count=0;
        foreach(var (p,r,_,name,c) in tags.OrderByDescending(a=>a.Rank)){
            if(!v.Area.IntersectsWith(r)||count>=(p.Name=="GRF-Word"?32:dense?7:18))continue;
            var center=ChartCenter(r);
            double w=Math.Min(150,ChartWidth(name,font)+13),h=font+7;
            double u=w/2+4,t=h/2+4;
            var label=name=="WB · RegData"?
                ChartLabelSpace(occupied,v.Area,w,h,
                    new(r.Left-u,center.Y),new(Math.Min(center.X,v.Area.Right-u),r.Top-t),
                    new(Math.Min(center.X,v.Area.Right-u),r.Bottom+t),
                    new(r.Left-u,r.Top-t),new(r.Left-u,r.Bottom+t),new(r.Right+u,center.Y),
                    new(r.Right+u,r.Top-t),new(r.Right+u,r.Bottom+t)) :
                p.Name=="GRF-Word"?
                ChartLabelSpace(occupied,v.Area,w,h,new(r.Right+u,center.Y),new(r.Left-u,center.Y),new(center.X,r.Y-t),new(center.X,r.Bottom+t)):
                ChartLabelSpace(occupied,v.Area,w,h,new(center.X,r.Y-t),new(center.X,r.Bottom+t),
                    new(r.Right+u,center.Y),new(r.Left-u,center.Y));
            if(label.IsEmpty)continue;
            count++;
            i.Rect(label.X,label.Y,w,h,back,3.5,Alpha(c,.47));
            i.T(name,label.X+w/2,label.Y+1.25,font,c,true,0,w-4,.5);
            if(hit){
                Action? enter=ChartStepAllowed(p)?()=>ChartExpand(s,p):null;
                i.Target(label,"map-caption-"+p.Id,()=>ChartChoose(s,p),ChartTip(s,p),enter);
                if(enter!=null)s.Hot.Add(new(Rect.Transform(label,v.Inverse),enter,"caption-"+p.Id,0));
            }
        }
        var visited=ChartBridgeTags(i,s,v,hit,paper,occupied,arcs);
        if(!s.ShowValues)return;
        int budget=dense?5:v.Area.Width>1250?19:12;
        foreach(var a in live.OrderByDescending(a=>(a.Chosen?30000:0)+(a.Primary?1500:0)+
                (a.Line.Tag.StartsWith('N')?0:900)+(a.Flipped?640:0)+a.Line.Bits.Length*12+Math.Min(780,(a.End-a.Start).Length))){
            if(budget<=0)break;
            var bits=a.Line.Bits;
            if(bits.Length==0||visited.Contains(bits[0]))continue;
            Point start=v.Transform.Transform(a.Start),end=v.Transform.Transform(a.End);
            if(!a.Chosen&&(end-start).Length<(dense?65:74))continue;
            string name=a.Line.Tag;
            string value=ChartText(s,bits);
            if(value=="—"&&!a.Chosen)continue;
            bool named=!(name.StartsWith("N",StringComparison.Ordinal)&&name.Length>1&&char.IsDigit(name[1]));
            string text=named&&name.Length<=13?name+" "+value:value;
            if(s.Here.Tapped&&s.Here.Bus is [var tap]&&bits.Contains(tap))
                text=(named&&name.Length<=10?name:"")+ChartSlots(bits,tap)+"  "+ChartText(s,[tap]);
            double fs=font-.15,w=ChartWidth(text,fs)+11,h=fs+7;
            Point mid=new(Math.Clamp((start.X+end.X)/2,v.Area.Left,v.Area.Right),Math.Clamp((start.Y+end.Y)/2,v.Area.Top,v.Area.Bottom));
            bool hor=Math.Abs(end.X-start.X)>=Math.Abs(end.Y-start.Y);
            Vector x=hor?new(0,h*.5+4):new(w*.5+5,0);
            Vector dir=end-start;dir.Normalize();
            var r=ChartLabelSpace(occupied,v.Area,w,h,mid-x,mid+x,mid+dir*24-x,mid-dir*24+x,
                mid+dir*39+x,mid-dir*39-x);
            if(r.IsEmpty)continue;
            var point=ChartCenter(r);
            double d=Math.Clamp(Vector.Multiply(point-start,dir),0,(start-end).Length);
            var anchor=start+dir*d;
            if(!v.Area.Contains(anchor))continue;
            i.L(point,anchor,Alpha(a.Color,.55),.9);i.Circle(anchor.X,anchor.Y,2.1,a.Color);
            i.Rect(r.X,r.Y,w,h,paper?"#F0F8FA":"#0F1B27",3.5,Alpha(a.Color,.35));
            i.T(text,r.X+w*.5,r.Y+1.6,fs,a.Color,true,1,w-3,.5);
            if(hit)i.Target(r,"map-value-"+bits[0],()=>ChartChoose(s,null,bits),
                name+"   ·   "+bits.Length+" bit\n上次稳定值 "+ChartText(s,bits,true)+"   →   "+value,
                ()=>{ChartChoose(s,null,bits);ChartMenu(s,RouteMode.Terminals);});
            budget--;visited.Add(bits[0]);
        }
    }
}

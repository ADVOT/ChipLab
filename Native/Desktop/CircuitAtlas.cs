using ChipLab.Silicon;
using static ChipLab.Desktop.CircuitBook;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    enum ChartKind{Sheet,Bits,Logic,Cell,Extension}
    enum RouteMode{None,Sources,Loads,Terminals,Lineage,Trail,Samples,Stops,Legend,Writes}
    readonly record struct SheetLens(double Zoom,double Angle,Point Center);
    sealed class AtlasPage(Block block,string name,Part? entrance=null,ChartKind kind=ChartKind.Sheet)
    {
        public readonly Block Block=block;
        public string Name=name;
        public readonly Part? Entrance=entrance;
        public readonly ChartKind Kind=kind;
        public readonly View2D View=new();
        public Rect Portal=entrance==null?Rect.Empty:BoundsOf(entrance.Shape().Box);
        public Rect Extent=kind==ChartKind.Sheet?BoundsOf(block.Sheet().Box):new(0,0,826,456);
        public int Bit=-1,Gate=-1,Place=-1,Index,Node=-1;
        public bool Network=true,GroupSelection;
        public bool Detached=>Kind==ChartKind.Cell&&Gate<0&&Mark==null;
        public Part? Mark;
        public int[]? Bus;
        public int Pin=-1,Lane=-1,ExtensionGate=-1;
        public int[]? Bundle;
        public bool Tapped=>Kind==ChartKind.Sheet&&Lane!=-1&&Bus is {Length:1};
        public int? Row;
        public Rect? Aim,FrameOnce;
        public Point? Pivot;
        public void MarkPart(Part? p,int[]? bus=null,int pin=-1){
            Mark=p;Bus=bus;Pin=pin;GroupSelection=false;FrameOnce=null;
            if(Kind==ChartKind.Sheet){Row=null;Bit=Gate=Place=Lane=ExtensionGate=-1;Bundle=bus is {Length:>1}?bus:null;}
        }
    }
    sealed record AtlasHot(Rect Box,Action Enter,string Id,int Rank);
    sealed class AtlasState(Block root){
        public readonly Block Root=root;
        public readonly List<AtlasPage> Path=[new(root,root.Path)];
        public AtlasPage Here=>Path[^1];
        public bool ExpandedSystem=>Path.Count>1&&Path[1].Kind==ChartKind.Extension;
        public readonly List<AtlasHot> Hot=[];
        public readonly List<(Block Page,Part? Part,int[]? Bus,int Gate,int Bit,int? Row,int Pin,int[]? Bundle,int Lane,SheetLens? Lens)> History=[];
        public Rect Field,Mini,Panel,FloatingMap=Rect.Empty;
        public int LastCell=-1,Scroll,Stage=-1;
        public bool Offered,ModuleOpen;
        public ModuleBrowser? Browser;
        public View2D Camera=>ModuleOpen&&Browser!=null?Browser.Current.View:Here.View;
        public bool Rail,Compact,StageOnly,ShowValues=true,ByHand,ShowBridges=true,ShowArrows=true;
        public RouteMode Menu;
        public TraceView Trace;
        public DrivenSignals? Sources;
        public PhysicalState? State;
        public int TraceWire=-1;
        public bool KeepCell;
        public Part? Elsewhere;
        public bool NoSymbol;
        public AtlasPage? Departing;
        public long Started;
        public string Note="";
        public int[]? Ribbon;
        public Part? RibbonPart;
        public void Close(){Menu=RouteMode.None;Scroll=0;Rail=false;}
        public void Open(RouteMode mode){Scroll=0;Menu=Menu==mode?RouteMode.None:mode;Rail=Menu!=RouteMode.None;}
        public void Reset(){
            ModuleOpen=false;Offered=true;
            if(Path.Count>1)Path.RemoveRange(1,Path.Count-1);
            Here.View.Reset();Here.MarkPart(null);Here.Aim=null;Here.Pivot=null;
            Close();ByHand=false;KeepCell=false;Elsewhere=null;NoSymbol=false;Started=0;Departing=null;Hot.Clear();
            TraceWire=-1;Ribbon=null;RibbonPart=null;Note="";
        }
    }
    CircuitBook? mapBook;
    CircuitBook Book=>mapBook?.F==F?mapBook:mapBook=new(F);
    AtlasState? atlasView,processorDrawing,cacheDrawing;
    Fabric? mapFabric;
    bool chartMemorySide;
    bool ChartIntegrated=>C.Extended&&area==Area.Cpu&&Glass?.S?.Plan.Monolithic==true;
    AtlasState Atlas{
        get{
            if(mapFabric!=F){
                mapFabric=F;processorDrawing=cacheDrawing=null;chartMemorySide=false;
                displayJoin=null;extraDiagram=null;mapBook=null;
            }
            bool memory=area==Area.Cache||C.Isolated||chartMemorySide&&ChartIntegrated;
            var state=memory?cacheDrawing??=new(F.Cache):processorDrawing??=new(F.Cpu);
            // Never reuse placement IDs after changing the die (cutout ↔ SoC).
            if(Glass is {} m&&state.State!=null&&state.State!=m.S){
                state.Reset();state.LastCell=-1;state.State=m.S;state.Sources=null;
            }
            return atlasView=state;
        }
    }
    AtlasState ChartDomain(bool memory,bool show=false){
        chartMemorySide=memory&&ChartIntegrated;
        var s=Atlas;
        if(show){
            var m=quadOpen?quad?.Inside:Glass;
            s.LastCell=m?.Cell??-1;s.Close();
            if(m!=null&&s.Here.Place>=0){
                int node=s.Here.Kind==ChartKind.Cell?s.Here.Node:-1;
                ChartBind(s,s.Here.Place,s.Here.Kind==ChartKind.Cell?s.Here.Index:-1,
                    net:node>=0?m.D.Chips[s.Here.Place].PinNet(node):-1,node:node);
            }
            if(!quadOpen){circuit=s.Here.Block;selected=s.Here.Mark;wire=s.Here.Bus;}
            ChartSync(s);
        }
        return s;
    }
    AtlasState ChartDomainFor(AtlasState s,QuadSet q){
        if(!ChartIntegrated||q.Inside.Cell<0)return s;
        int u=UnitFor(q.Inside,q.Inside.Cell);
        if(u>=0)return ChartDomain(InCache(F.Owner(u)));
        if(q.Inside.S.ProgramIndex[q.Inside.Cell]>=0)return ChartDomain(false);
        return s;
    }
    bool AtlasOn=>quadOpen?quad is {Diagram:true}&&space!=SpaceMode.Stack&&
        (space!=SpaceMode.Full||lead==3):tier==3&&gatePart==null&&!IsCircuitSheet;
    readonly DispatcherTimer atlasPulse=new(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
    AtlasState? animating;
    void ChartFrame(object? sender,EventArgs e){
        if(animating==null||animating!=atlasView||!AtlasOn||Environment.TickCount64-animating.Started>=215){
            if(animating!=null){animating.Departing=null;animating.Started=0;}
            atlasPulse.Stop();animating=null;
        }
        scene.InvalidateVisual();
    }
    void ChartMotion(AtlasState s,AtlasPage? departing=null){
        s.Hot.Clear();s.Departing=null;s.Started=0;
        if(!App.Testing&&training?.Busy!=true&&SystemParameters.ClientAreaAnimation){
            s.Started=Environment.TickCount64;s.Departing=departing;
            animating=s;
            atlasPulse.Tick-=ChartFrame;atlasPulse.Tick+=ChartFrame;atlasPulse.Start();
        }
        scene.InvalidateVisual();
    }
    static Point ChartCenter(Rect r)=>new(r.Left+r.Width/2,r.Top+r.Height/2);
    static Rect ChartPad(Rect r,double x,double y){if(!r.IsEmpty)r.Inflate(x,y);return r;}
    static Rect ChartMix(Rect a,Rect b,double t)=>new(a.X+t*(b.X-a.X),a.Y+t*(b.Y-a.Y),
        Math.Max(1,a.Width+t*(b.Width-a.Width)),Math.Max(1,a.Height+t*(b.Height-a.Height)));
    static Rect ChartFit(Rect sceneRect,Rect room){
        double k=Math.Min(room.Width/sceneRect.Width,room.Height/sceneRect.Height);
        return new(room.X+(room.Width-sceneRect.Width*k)/2,room.Y+(room.Height-sceneRect.Height*k)/2,sceneRect.Width*k,sceneRect.Height*k);
    }
    static bool ChartStepAllowed(Part p)=>Expands(p)&&p.Count>0||p.Child!=null;
    void ChartSync(AtlasState s){
        if(quadOpen){quadActive=3;if(quad!=null)quad.Block=s.Here.Block;}
        else if(tier==3){
            circuit=s.Here.Block;
            var p=s.Here.Mark;
            if(p!=null||!following){selected=p;wire=s.Here.Bus;}
            inspectorScroll.ScrollToHome();
        }
        SetToolbar();Sync();
    }
    void ChartGo(AtlasState s,int depth,bool motion=true){
        depth=Math.Clamp(depth,0,s.Path.Count-1);
        if(depth==s.Path.Count-1){
            s.Here.View.Reset();s.Close();scene.InvalidateVisual();return;
        }
        var from=s.Path[depth+1];
        s.Path.RemoveRange(depth+1,s.Path.Count-depth-1);
        if(from.Kind==ChartKind.Extension||from.Detached){s.Here.MarkPart(null);motion=false;}
        else if(s.Here.Kind==ChartKind.Sheet)s.Here.MarkPart(from.Entrance);
        else if(s.Here.Kind==ChartKind.Bits&&s.Here.Entrance is {} ep&&s.Here.Bit>=0){
            var bus=ChartWord(ep,s.Here.Row);
            if(s.Here.Bit<bus.Length)s.Here.MarkPart(ep,[bus[s.Here.Bit]]);
        }
        s.ByHand=true;s.Close();s.TraceWire=-1;s.Note="";
        if(motion)ChartMotion(s,from);else{s.Departing=null;s.Started=0;s.Hot.Clear();}
        ChartSync(s);
    }
    void ChartHome(AtlasState s){
        s.Reset();
        if(!quadOpen){circuit=s.Root;selected=null;wire=null;FitDiagram();}
        ChartSync(s);
    }
    void ChartPath(AtlasState s,Block b,Part? p=null,bool aim=false){
        var owners=Owners(b).ToArray();
        if((owners.FirstOrDefault()?.Parent??b)!=s.Root)return;
        s.Reset();var parent=s.Here;
        foreach(var a in owners){
            parent.MarkPart(a);
            var child=new AtlasPage(a.Child!,Book[a.Parent].Title(a),a);
            s.Path.Add(child);parent=child;
        }
        parent.MarkPart(p);s.ByHand=p!=null;
        if(p!=null&&aim)parent.Aim=BoundsOf(p.Shape().Box);
    }
    void ChartToggle(){
        if(quad is not {} q)return;
        if(q.Diagram){q.Diagram=false;scene.InvalidateVisual();return;}
        q.Diagram=true;var s=Atlas;
        s=ChartDomainFor(s,q);
        if(s.LastCell!=q.Inside.Cell||s.Here.Mark==null&&s.Here.Bus==null&&s.Elsewhere==null&&!s.NoSymbol)ChartFromPhysical(s,q);
        s.LastCell=q.Inside.Cell;q.Block=s.Here.Block;scene.InvalidateVisual();
    }
    void ChartPush(AtlasState s,AtlasPage page,bool motion=true){
        if(s.Path.Count>=18){Notify("已到此电路的最深层");return;}
        s.Close();s.ByHand=true;s.TraceWire=-1;s.Path.Add(page);
        if(motion)ChartMotion(s);
        else{s.Departing=null;s.Started=0;s.Hot.Clear();}
        ChartSync(s);
    }
    void ChartExpand(AtlasState s,Part p){
        if(!ChartStepAllowed(p)||s.Here.Block!=p.Parent)return;
        var src=s.Here;
        bool fixedBit=src.Mark==p&&src.Bit>=0&&src.Place>=0&&src.Bus is {Length:1}&&
            ChartWord(p,src.Row) is {} w&&src.Bit<w.Length&&w[src.Bit]==src.Bus[0];
        if(!fixedBit){
            if(src.Mark!=p||src.Bus!=null||following)ChartChoose(s,p);
            src.MarkPart(p);
        }
        following=false;
        if(p.Child!=null){
            ChartPush(s,new(p.Child,Book[p.Parent].Title(p),p));return;
        }
        var lanes=ChartWord(p,null);
        if(lanes.Length>1||p.Name is "RAM" or "ROM" or "Register" or "Counter"){
            var page=new AtlasPage(p.Parent,Book[p.Parent].Title(p),p,ChartKind.Bits){Mark=p};
            if(fixedBit){
                page.Row=src.Row;page.Bit=src.Bit;page.Bus=src.Bus;page.Gate=src.Gate;page.Place=src.Place;
            }
            ChartPush(s,page);return;
        }
        int idx=ChartOutputUnit(p,0,null);
        if(idx<0)idx=Flow.FindCell(p);
        ChartBit(s,p,0,idx,BoundsOf(p.Shape().Box));
    }
    void ChartZone(Ink i,AtlasState s,View2D v,Rect r,string key,Action click,string tip,Action? enter=null,int rank=1){
        if(i.Surface==null||!s.Field.IntersectsWith(v.Area))return;
        QuadZone(i,v,r,"map-"+key,click,tip,enter);
        if(enter!=null){
            var world=Rect.Transform(r,v.Transform);world.Intersect(s.Field);
            if(!world.IsEmpty)s.Hot.Add(new(r,enter,key,rank));
        }
    }
    void ChartPan(Point pt,Vector shift){
        var s=Atlas;var page=s.Here;
        if(s.ModuleOpen){
            if(s.Mini.Contains(pt-shift)){ModuleRecenter(s,pt);return;}
            if(s.Browser!=null&&s.Field.Contains(pt-shift)){
                var camera=s.Camera;camera.Pan+=shift;ClampCamera(camera);camera.Recalc();scene.InvalidateVisual();
            }
            return;
        }
        if(s.Mini.Contains(pt-shift)){ChartMiniPoint(s,pt);return;}
        if(!s.Field.Contains(pt-shift))return;
        page.FrameOnce=null;page.View.Pan+=shift;ClampCamera(page.View);page.View.Recalc();scene.InvalidateVisual();
    }
    static void ClampCamera(View2D v){
        if(v.Area.Width<=0||v.Area.Height<=0)return;
        v.Recalc();var r=Rect.Transform(v.Fit,v.Transform);
        double x=(v.Area.Width+r.Width)*.5-Math.Min(54,v.Area.Width*.27);
        double y=(v.Area.Height+r.Height)*.5-Math.Min(54,v.Area.Height*.27);
        v.Pan=new(Math.Clamp(v.Pan.X,-x,x),Math.Clamp(v.Pan.Y,-y,y));
    }
    void ChartTurn(double delta){
        var m=Atlas.Camera;var r=Matrix.Identity;r.Rotate(delta);
        m.Pan=r.Transform(m.Pan);m.Angle=(m.Angle+delta+360)%360;
        m.Recalc();scene.InvalidateVisual();
    }
    void ChartWheel(Point point,double delta){
        if(delta==0)return;
        var s=Atlas;var page=s.Here;var v=page.View;
        if(s.Panel.Contains(point)&&s.Menu!=RouteMode.None){
            s.Scroll=Math.Max(0,s.Scroll-Math.Sign(delta)*2);scene.InvalidateVisual();return;
        }
        if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){ChartTurn(delta*9);return;}
        if(s.ModuleOpen){ModuleWheel(s,point,delta);return;}
        page.FrameOnce=null;
        if(!s.Field.Contains(point))point=ChartCenter(s.Field);
        if(s.Started!=0&&!App.Testing&&Environment.TickCount64-s.Started<155)return;
        if(delta<0&&s.Path.Count>1&&v.Zoom*Math.Pow(1.223,delta)<.79){
            ChartGo(s,s.Path.Count-2);return;
        }
        if(delta>0){
            Point source=v.Inverse.Transform(point);
            var item=s.Hot.Where(h=>h.Box.Contains(source)).OrderByDescending(h=>h.Rank)
                .ThenBy(h=>h.Box.Width*h.Box.Height).FirstOrDefault();
            if(item!=null){
                var b=Rect.Transform(item.Box,v.Transform);
                double size=Math.Max(b.Width/v.Area.Width,b.Height/v.Area.Height);
                if((page.Kind==ChartKind.Extension?size>=.49||(v.Zoom>36&&size>.17):(v.Zoom>=1.24&&size>=.225)||v.Zoom>=5.8||size>.46)){item.Enter();return;}
            }
        }
        v.Wheel(point,delta);ClampCamera(v);v.Recalc();scene.InvalidateVisual();
    }
    void ChartAnchor(AtlasState s,View2D v,Rect dest,AtlasPage page,bool real){
        if(real&&v.Area.Width>0&&v.Area.Height>0&&v.Fit==page.Extent&&v.Area!=dest){
            // Preserve the same point at the optical centre. A resize only
            // changes the uniform fit scale, not the chip-space translation.
            double prior=Math.Sqrt(Math.Abs(v.Transform.Determinant));
            v.Set(page.Extent,dest);
            if(prior>0)v.Pan*=Math.Sqrt(Math.Abs(v.Transform.Determinant))/prior;
        }
        v.Set(page.Extent,dest);
        if(!real)return;
        if(page.FrameOnce is Rect goalBox&&page==s.Here&&dest.Width>40&&dest.Height>40){
            // Consume once in the interactive sheet. A thumbnail must not
            // consume the request, and subsequent pans belong to the reader.
            page.FrameOnce=null;
            var visible=ChartPad(dest,-9,-8);
            var bounds=Rect.Transform(goalBox,v.Transform);
            if(!visible.Contains(bounds)||s.FloatingMap.IntersectsWith(bounds)){
                double Scale(Rect a)=>Math.Min(a.Width/Math.Max(.01,bounds.Width),a.Height/Math.Max(.01,bounds.Height));
                // The floating overview really covers part of a narrow sheet.
                // Choose the bigger unobstructed fit beside or beneath it.
                if(!s.FloatingMap.IsEmpty){
                    var left=visible;left.Width=Math.Max(1,s.FloatingMap.Left-visible.Left-12);
                    var under=visible;under.Y=s.FloatingMap.Bottom+8;
                    under.Height=Math.Max(1,visible.Bottom-under.Top);
                    visible=Scale(left)>=Scale(under)?left:under;
                }
                v.Zoom=Math.Clamp(v.Zoom*Scale(visible),.52,40);
                v.Recalc();v.Pan+=ChartCenter(visible)-v.Transform.Transform(ChartCenter(goalBox));
                ClampCamera(v);v.Recalc();
            }
        }
        if(page.Aim is Rect r){
            double ratio=Math.Sqrt(Math.Abs(v.Transform.Determinant))/v.Zoom;
            double goal=Math.Min(dest.Width/Math.Max(285,r.Width*2.8),dest.Height/Math.Max(212,r.Height*2.8));
            v.Zoom=Math.Clamp(goal/ratio,1,40);v.Recalc();page.Pivot=ChartCenter(r);page.Aim=null;
        }
        if(page.Pivot is Point target){
            v.Pan+=ChartCenter(dest)-v.Transform.Transform(target);page.Pivot=null;
            ClampCamera(v);v.Recalc();
        }
    }
    void ChartSingle(Ink i){
        var s=Atlas;
        if(s.State==null&&Glass!=null)s.State=Glass.S;
        if(ChartEventScope is {Wave:not null} scope)s.Sources??=new(scope.S);
        if(s.Here.Block!=circuit)ChartPath(s,circuit,selected?.Parent==circuit?selected:null);
        if(pendingPart is Part p&&p.Parent==circuit){
            if(s.Here.Kind!=ChartKind.Sheet)ChartPath(s,circuit,p);
            s.Here.MarkPart(p);s.Here.Aim=BoundsOf(p.Shape().Box);pendingPart=null;
        }
        if(s.Here.Kind==ChartKind.Sheet&&!following&&selected!=s.Here.Mark&&selected?.Parent==circuit)s.Here.MarkPart(selected,wire);
        ChartDraw(i,null,new(0,0,i.W,i.H));
        var v=s.Camera;
        if(v.Area.Width<=0||v.Area.Height<=0)return;
        SetMap(v.Fit,v.Area);zoom=v.Zoom;pan=v.Pan;diagramAngle=v.Angle;
        baseScale=Math.Sqrt(Math.Abs(v.Transform.Determinant))/zoom;
    }

    string ChartDraw(Ink i,QuadSet? q,Rect box){
        var s=Atlas;
        bool real=i.Surface!=null&&!stackDrawing;
        if(box.Width<80||box.Height<62)return "Logisim";
        ChartWrites(s);
        if(CanShowModules(s)){
            if(!s.Offered&&real){
                s.Offered=true;
                s.ModuleOpen=following&&s.Path.Count==1&&s.Here.Kind==ChartKind.Sheet&&!s.Rail&&s.Menu==RouteMode.None;
            }
            if(s.ModuleOpen)return DrawModules(i,s,q,box,real);
        }
        var page=s.Here;
        bool slim=box.Width<610||box.Height<306;
        bool micro=!real||box.Height<185||box.Width<326;
        double top=micro?0:slim?27:36,bottom=micro?0:slim?27:36;
        double rail=micro?0:box.Width>=862&&box.Height>403&&q!=null?Math.Clamp(.214*box.Width,194,251):0;
        bool expanded=real&&(s.Menu!=RouteMode.None||s.Rail);
        bool overlay=rail==0&&expanded&&!micro;
        double pane=overlay?Math.Min(266,box.Width*.72):rail;
        var sheet=new Rect(box.X,box.Y+top,box.Width-rail,Math.Max(32,box.Height-top-bottom));
        var panel=pane>0?new Rect(box.Right-pane,sheet.Top,pane,sheet.Height):Rect.Empty;
        double reserve=real&&!micro&&!overlay&&s.Departing==null?PinReaderHeight(q,page,sheet):0;
        var compare=real&&!micro&&!overlay&&s.Departing==null&&sheet.Height>=243?CompareBit(q):null;
        if(compare!=null)reserve=sheet.Height<359?78:113;
        var inspector=new Rect(sheet.Left,sheet.Bottom-reserve,sheet.Width,reserve);
        if(reserve>0)sheet.Height-=reserve;
        if(real){
            s.Hot.Clear();s.Mini=Rect.Empty;s.Field=sheet;s.Panel=panel;s.Compact=slim;
            s.FloatingMap=!micro&&panel.IsEmpty&&sheet.Width>=375&&sheet.Height>=175&&reserve==0?
                new Rect(sheet.Right-(slim?99:136)-7,sheet.Top+7,slim?99:136,slim?65:89):Rect.Empty;
        }
        i.Rect(box.X,box.Y,box.Width,box.Height,"#0A141E");
        i.Clip(sheet);
        bool paper=LightMode||!quadOpen&&originalColors;
        if(paper)i.Rect(sheet.X,sheet.Y,sheet.Width,sheet.Height,"#F9FBFD");
        var field=ChartPad(sheet,-Math.Min(10,sheet.Width*.04),-Math.Min(7,sheet.Height*.04));
        int depth=s.Path.Count-1;
        var child=s.Departing??page;
        var parent=s.Departing!=null?page:depth==0||page.Kind==ChartKind.Extension||page.Detached?null:s.Path[^2];
        double t=s.Started==0?1:Math.Clamp((Environment.TickCount64-s.Started)/210.0,0,1);
        t=t*t*(3-2*t);
        if(s.Departing!=null)t=1-t;
        if(!real){t=1;child=page;parent=null;}
        var dest=field;
        bool context=real&&parent!=null&&!micro&&sheet.Width>410&&sheet.Height>220;
        if(parent!=null){
            var underlying=parent.View;
            if(underlying.Area.Width<=0||underlying.Fit!=parent.Extent)
                underlying.Set(parent.Extent,field);
            else if(!underlying.Area.IntersectsWith(field)||Math.Abs(underlying.Area.Width-field.Width)>2)
                ChartAnchor(s,underlying,field,parent,true);
            var start=Rect.Transform(child.Portal,underlying.Transform);
            if(start.IsEmpty||!field.IntersectsWith(start))start=new(ChartCenter(sheet),new Size(1,1));
            else start.Intersect(field);
            var frame=ChartMix(start,context?ChartPad(field,-Math.Min(24,field.Width*.034),-Math.Min(16,field.Height*.034)):field,t);
            if(context||t<1){
                i.D.PushOpacity(Math.Clamp(1-.53*t,0,1));
                ChartPageDraw(i,s,q,parent,underlying,false,paper);i.Pop();
                if(child.Kind==ChartKind.Sheet&&child.Entrance!=null)
                    ChartPortals(i,child,underlying,frame,t,paper);
                var border=ChartPad(frame,3,3);
                i.Rect(border.X,border.Y,border.Width,border.Height,paper?"#FDFEFF":"#0D1924",5,paper?"#82A1AD":"#395668",1.15);
            }
            dest=frame;
        }
        var view=real?child.View:new View2D();
        if(!real&&page.View.Area.Width>0){
            view.Angle=page.View.Angle;view.Zoom=page.View.Zoom;
            view.Set(page.Extent,dest);
            var keep=page.View.Inverse.Transform(ChartCenter(page.View.Area));
            view.Pan=ChartCenter(dest)-view.Transform.Transform(keep);
        }
        ChartAnchor(s,view,dest,child,real);
        i.Clip(dest);
        if(t<1)i.D.PushOpacity(Math.Max(.04,t));
        ChartPageDraw(i,s,q,child,view,real&&s.Departing==null&&t>=.87,paper);
        if(child==page&&t>=.9)ChartLocator(i,s,view,real,paper);
        if(t<1)i.Pop();
        i.Pop();i.Pop();
        if(!micro){
            if(compare is {} data)CompareReader(i,q!,s,data,inspector,panel.IsEmpty);
            else if(reserve>0)PinReader(i,s,q!,page,inspector,panel.IsEmpty);
            ChartTop(i,s,q,box,top);
            ChartBottom(i,s,q,box,bottom);
            if(!panel.IsEmpty)ChartPanel(i,s,q,panel);
            else if(real&&!s.FloatingMap.IsEmpty)ChartMini(i,s,s.FloatingMap,true);
        }
        if(stackDrawing){
            var r=ChartMarker(s,page);
            linkTo[3]=view.Transform.Transform(ChartCenter(r));
        }
        return ChartFooter(s,q);
    }
    void ChartPageDraw(Ink i,AtlasState s,QuadSet? q,AtlasPage page,View2D v,bool hit,bool paper){
        switch(page.Kind){
            case ChartKind.Extension:ChartExtension(i,s,page,v,hit,paper);break;
            case ChartKind.Sheet:ChartSheet(i,s,q,page,v,hit,paper);break;
            case ChartKind.Bits:ChartBits(i,s,q,page,v,hit);break;
            case ChartKind.Logic:ChartLogic(i,s,q,page,v,hit);break;
            case ChartKind.Cell:ChartSilicon(i,s,q,page,v,hit);break;
        }
    }
    void ChartPortals(Ink i,AtlasPage child,View2D outer,Rect frame,double amount,bool paper){
        var e=child.Entrance!;
        if(frame.Width<=2||frame.Height<=2)return;
        var camera=new View2D{Angle=child.View.Angle,Zoom=child.View.Zoom,Pan=child.View.Pan};
        camera.Set(child.Extent,frame);
        foreach(var (k,end) in e.Shape().Ports.Index()){
            if(end.Inside is not {Length:2} point)continue;
            var a=outer.Transform.Transform(new Point(end.At[0],end.At[1]));
            var b=camera.Transform.Transform(new Point(point[0],point[1]));
            if(!frame.Contains(b)||frame.Contains(a)||!outer.Area.Contains(a))continue;
            var col=Flow.Live(Flow.ForBus(e.Pins[k]))?paper?"#087F62":MapData:paper?"#5E7182":Sub;
            i.L(a,b,Alpha(col,.36*amount),1.5);
        }
    }
}

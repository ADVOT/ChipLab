using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // The layer cameras own only view state. Both masks and all live labels
    // are backed by the same evaluated physical state for this edge.
    bool quadOpen;
    int quadActive=4;
    QuadSet? quad;
    sealed class QuadSet
    {
        public readonly Micro Main,Outside,Inside;
        public readonly Rect[] Frames=new Rect[5];
        public readonly View2D Architecture=new(), Gates=new(), Sheet=new(), Package=new();
        // Fit-only frame. It never shares the placement map's zoom, pan or saved pose.
        public readonly View2D PathFrame=new();
        public bool CarrierOn,Membership=true;
        public Footprint? Footprint;
        public OutputPair? PendingPair;
        public bool? Spatial;
        public bool Distribution,StageOnly;
        public PlacementView? Geography;
        public bool Diagram=true,ShowLocal=true,Chase=true,FramePair;
        public int Anchor=-1,ActivePad,Page;
        public Block? Block;
        public DrivenSignals? Source;
        public TraceView Trace=TraceView.Dependency;
        public int Revision=-1,LastScope=-1;
        public DrawingPick? Choice;
        public PinOrigin? Pin;
        public BitReturn? BackToBit;
        public bool RequestPick;
        public bool WasFollowing;
        public int LinkedCell=-2,LinkedNet=-2;
        public FollowTarget? LinkedTarget;
        public QuadSet(Micro source){
            Main=source;CarrierOn=source.Substrate!=null;
            Outside=new(source,true);
            Inside=new(source,false){DeviceMode=true,Mask=Films.Local};
        }
        public View2D Map(int layer)=>layer==1?Package:layer==2?Architecture:Diagram?Sheet:Gates;
        public bool UsesDie(int k)=>k==4||(k==1&&!CarrierOn);
        public Micro Photo(int layer)=>layer==1?Outside:Inside;
        public int At(Point p){
            for(int k=1;k<=4;k++)if(Frames[k].Contains(p))return k;
            return 0;
        }
    }
    sealed class View2D
    {
        public Matrix Transform=Matrix.Identity,Inverse=Matrix.Identity;
        public double Zoom=1,Angle;
        public Vector Pan;
        public Rect Fit,Area;
        public void Reset(){Zoom=1;Angle=0;Pan=new();Recalc();}
        public void Set(Rect extent,Rect area){Fit=extent;Area=area;Recalc();}
        public void Recalc(){
            if(Fit.Width<=0||Fit.Height<=0||Area.Width<=0||Area.Height<=0)return;
            double c=Math.Abs(Math.Cos(Angle*Math.PI/180)),s=Math.Abs(Math.Sin(Angle*Math.PI/180));
            double scale=Zoom*Math.Min(Area.Width/(c*Fit.Width+s*Fit.Height),Area.Height/(s*Fit.Width+c*Fit.Height));
            var f=Matrix.Identity;
            f.Translate(-Fit.Left-Fit.Width/2,-Fit.Top-Fit.Height/2);f.Scale(scale,scale);
            f.Rotate(Angle);f.Translate(Pan.X+Area.Left+Area.Width/2,Pan.Y+Area.Top+Area.Height/2);
            Transform=f;f.Invert();Inverse=f;
        }
        public void Wheel(Point pt,double delta){
            var a=Inverse.Transform(pt);Zoom=Math.Clamp(Zoom*Math.Pow(1.223,delta),.52,46);
            Recalc();Pan+=pt-Transform.Transform(a);Recalc();
        }
    }
    void QuadToggle(){
        if(quadOpen){QuadClose();SetToolbar();Sync();return;}
        if(!HasLayers)ChangeView(C.Isolated?Area.Cache:Area.Cpu);
        var priorScope=tier is 3 or 4?Glass:null;
        var replay=priorScope?.Wave;long revision=F.Revision;
        if(tier!=0){
            var from=Glass;
            bool keep=from is {Cell:>=0,AutoPick:false}&&macro=="";
            int cell=from?.Cell??-1,fet=from?.Mos??-1,net=from?.Net??-1,node=from?.Node??-1;
            ChangeView(area,0,reset:false);
            if(keep&&Glass==from&&from!=null){
                following=false;from.AutoPick=false;from.Select(cell,fet,net,node);
            }
        }
        if(Glass is not {} m){Notify("需要本对象经过校验的物理数据。"+MissingDie);return;}
        quadOpen=true;
        quadActive=4;
        quad=new(m);
        if(m.Cell<0||following||m.AutoPick){m.AutoPick=true;following=true;}
        else following=false;
        if(m==priorScope&&replay!=null&&revision==F.Revision){
            m.Wave=replay;following=m.AutoPick=false;quad.Trace=TraceView.Toggle;
        }else m.Wave=null;
        SetToolbar();Sync();
    }
    void QuadClose(){
        StopTour();DiscardBitWalk();
        if(quad!=null)quad.Main.Wave=null;
        if(stacked is {} deck)deck.Main.StackPlate=deck.Outside.RingFull;
        ExitPresets();ExitStudy();guided=null;stacked=null;volume?.Close();volume=null;volumeProblem=null;quadOpen=false;quad=null;
    }
    string QuadTraceName()=>quad?.Trace switch{TraceView.Toggle=>"实际翻转",TraceView.Conducting=>"开关导通",_=>"数据依赖"};
    void QuadChangeTrace(){
        if(quad==null)return;
        SetTraceMode(quad,(TraceView)(((int)quad.Trace+1)%3));
    }
    void QuadFollow(){
        if(quad is not {} q)return;
        following=!following;q.Main.AutoPick=following;
        if(following)ResumeAutoPick(q);
        SetToolbar();Sync();
    }
    void ResumeAutoPick(QuadSet q){
        following=q.Main.AutoPick=true;q.Main.Wave=null;q.Chase=true;q.Anchor=-1;q.ActivePad=0;q.Page=0;
        q.Pin=null;q.Choice=null;q.WasFollowing=false;selected=null;wire=null;
    }
    static int FirstOutput(Placement c)=>c.M.OutPins.Select(k=>c.Nets[k]).FirstOrDefault(n=>n>=0,-1);
    static int ReceiverMos(Micro m,int index,int n){
        if(index<0||n<2)return -1;
        var c=m.D.Chips[index];
        foreach(int pin in c.M.InPins){
            if(c.Nets[pin]!=n)continue;
            // Prefer the member of the CMOS pair which is enabled by
            // the final drive. Keep this same physical site during rewind.
            int first=Array.FindIndex(c.M.Mos,t=>t.Gate==pin&&t.P==(m.S.Signals[n]==0));
            return first>=0?first:Array.FindIndex(c.M.Mos,t=>t.Gate==pin);
        }
        return -1;
    }
    static int ActiveTerminal(Micro m,int net){
        int driver=m.D.Driver[net];
        if(driver>=0)return driver;
        if(net<2)return -1;
        // Net order can put a passive antenna diode before the actual
        // clock input buffer. Prefer an electrically receiving MOS gate.
        var sinks=m.D.Loads[net];
        foreach(int j in sinks)if(ReceiverMos(m,j,net)>=0)return j;
        return sinks.FirstOrDefault(j=>m.D.Chips[j].M.Mos.Length>0,sinks.FirstOrDefault(-1));
    }
    static int DemoMos(Micro m,int index){
        if(index<0)return -1;
        var c=m.D.Chips[index];var ts=c.M.Mos;var state=c.State(m.S.Signals);
        if(ts.Length==0)return -1;
        var best=0;int score=-1;
        for(int j=0;j<ts.Length;j++){
            var t=ts[j];
            int s=(t.Conducts(state)?2:0)+(c.M.OutPins.Any(k=>k==t.Source||k==t.Drain)?4:0)+(c.M.InPins.Contains(t.Gate)?1:0);
            if(s>score){best=j;score=s;}
        }
        return best;
    }
    static int UnitFor(Micro m,int cell){
        if(cell<0)return -1;
        int u=m.S.UnitOf[cell];if(u>=0)return u;
        int n=FirstOutput(m.D.Chips[cell]);
        return n>=0&&m.S.DriverSource[n]>=0?m.S.UnitOf[m.S.DriverSource[n]]:-1;
    }
    int QuadCarry(Micro m,int bit){
        if(area!=Area.Cpu||C.Isolated)return -1;
        var adder=F.Cpu.Child("ALU").Parts.Single(p=>p.Name=="Adder");
        return m.S.PickOf(FindAddGate(adder,bit,Kind.Or));
    }
    void QuadSync(){
        if(!quadOpen||Glass==null)return;
        if(quad==null||quad.Main!=Glass||quad.Outside.S!=Glass.S)quad=new(Glass);
        var q=quad;var main=q.Main;
        if(storage is {} s){
            main.AutoPick=following=false;
            main.Select(s.Here,s.Selected,main.D.Chips[s.Here].PinNet(s.Target),s.Target);
        }
        if(following&&main.Wave!=null)main.Wave=null;
        if(main.Wave!=null)q.Source??=new(main.S);
        if(following&&AutoTarget==null&&focusStage==2&&ContainsAdder&&C.Slots[2].InProgram&&C.Slots[2].Op is "addu" or "addiu" or "subu"){
            int pick=QuadCarry(main,15);
            if(pick>=0)main.Select(pick);
        }
        foreach(var m in new[]{q.Inside,q.Outside}){
            m.LastScope=main.LastScope;m.Revision=main.Revision;m.Trace=q.Trace;
            m.Wave=main.Wave;m.Timing=main.Timing;m.Corner=main.Corner;
            int n=main.Net>=0?main.Net:main.Node>=0?-1:main.Chip is {} c?FirstOutput(c):-1;
            int t=main.Mos>=0||AutoTarget!=null?main.Mos:DemoMos(main,main.Cell);
            m.Select(main.Cell,t,n,main.Node,main.MaskAt);
        }
        q.Outside.SiteId=q.ActivePad;
        if(q.Anchor!=main.Cell){
            q.Anchor=main.Cell;q.Page=0;
            if(q.Chase&&q.ShowLocal&&(!following||allowMoves))QuadFocusInside(q);
        }
        q.Revision=main.S.Epoch;q.LastScope=C.Scope;
        if(storage is {} sample){sample.Read(q.Inside,F.High);return;}
        bool manual=q.RequestPick;
        SyncDrawing(q);
        RememberPin(q,manual);
    }
    static void QuadFocusInside(QuadSet q){
        var m=q.Inside;
        if(m.Chip is not {} c)return;
        if(m.Field.Width<1)m.Frame(new(0,0,530,260));
        m.FrameBox(c.Bounds.Expand(90),.85);
    }
    void QuadChoose(int cell,int mos=-1,int net=-1,int pad=0,bool chase=true,DrawingPick? choice=null,int node=-1){
        if(quad is not {} q)return;
        var m=q.Main;
        if(cell<0&&net>=0){
            cell=ActiveTerminal(m,net);
        }
        if(cell<0&&net<0)return;
        if(node>=0){
            if(cell<0||node>=m.D.Chips[cell].M.Nodes.Length)return;
            net=m.D.Chips[cell].PinNet(node);
        }
        if(mos<0&&cell>=0){
            mos=ReceiverMos(m,cell,net);
            if(mos<0)mos=DemoMos(m,cell);
        }
        bool moved=m.Cell!=cell||m.Mos!=mos;
        q.Choice=choice;q.RequestPick=true;
        m.AutoPick=false;m.Select(cell,mos,net,node);
        following=false;q.ActivePad=pad;
        if(chase&&cell>=0&&moved&&q.Chase){
            q.ShowLocal=true;q.Anchor=-1;q.Inside.DeviceMode=true;q.Inside.Mask=Films.Local;
        }
        int u=UnitFor(m,cell);
        if(u>=0)ChooseCell(u,true);
        else{unit=-1;selected=null;}
        SetToolbar();Sync();
    }
    void QuadChoosePart(Part p,string key,string label,int[]? terminal=null){
        if(quad is not {} q)return;
        var m=q.Main;
        var choice=new DrawingPick(key,label,p,terminal);
        if(terminal!=null&&ChartIndex() is {} index){
            // The selected input is anchored to its true bus, even when
            // its driving instance belongs to another module.
            int u0=ChartCandidate(p,terminal);
            int n=u0>=0?index.Driven.Net(F.Units[u0].Y):-1;
            if(n<2)n=terminal.Select(w=>index.Driven.Net(w)).FirstOrDefault(w=>w>=2,-1);
            if(n>=2){QuadChoose(-1,net:n,choice:choice);return;}
            if(u0>=0&&index.Main(u0)>=0){QuadChoose(index.Main(u0),choice:choice);return;}
            UnmappedPick(q,choice);return;
        }
        int best=-1,rank=-1;
        int Try(int uid)=>uid>=0?m.S.PickOf(uid):-1;
        int entry=Try(Flow.FindCell(p));
        if(entry>=0){best=entry;rank=0;}
        if(ContainsAdder&&p==F.Cpu.Sub("ALU")&&QuadCarry(m,15) is var carry&&carry>=0&&Flow.Live(m.S.Stages[carry])){
            QuadChoose(carry,choice:choice);return;
        }
        for(int u=p.First;u<p.End;u++){
            int j=Try(u);if(j<0)continue;
            int net=FirstOutput(m.D.Chips[j]);
            int score=(Flow.Primary(m.S.Stages[j])?16:Flow.Live(m.S.Stages[j])?8:0)+
                (net>1&&m.S.Signals[net]!=m.S.Prior[net]?4:0)+(j==entry?2:0)+(m.D.Chips[j].M.Sequential?1:0);
            if(score>rank){best=j;rank=score;if(rank>=22)break;}
        }
        if(best>=0){QuadChoose(best,choice:choice);return;}
        UnmappedPick(q,choice);
    }
    bool IsPathPane(QuadSet q,int k)=>k==2&&area==Area.Cpu&&!q.Distribution;
    void QuadFit(int k){
        if(quad is not {} q)return;
        if(space==SpaceMode.Stack){stackScale=1;stackPan=default;stackYaw=-22;stackPitch=28;scene.InvalidateVisual();return;}
        if(IsPathPane(q,k))return;
        quadActive=k;
        if(k==3&&q.Diagram){ModuleFit(Atlas);return;}
        if(q.UsesDie(k)){
            q.Photo(k).Reset();if(k==4&&volume?.M==q.Inside)volume.Whole();
            if(k==4){q.ShowLocal=q.Chase=false;q.Inside.Mask=Films.Main;q.Inside.DeviceMode=false;}
        }else q.Map(k).Reset();
        scene.InvalidateVisual();
    }
    void QuadRotate(int k,double by){
        if(quad is not {} q||IsPathPane(q,k))return;
        quadActive=k;
        if(k==3&&q.Diagram){ChartTurn(by);return;}
        if(k==4&&HasVolume){volume!.Camera.Yaw+=by;scene.InvalidateVisual();return;}
        if(q.UsesDie(k)){var m=q.Photo(k);m.Angle=(m.Angle+by)%360;m.Frame(m.Field);}
        else{var map=q.Map(k);map.Angle=(map.Angle+by)%360;map.Recalc();}
        scene.InvalidateVisual();
    }
    void MoveStack(Vector shift,bool panOnly){
        if(panOnly)stackPan+=shift;
        else{stackYaw=(stackYaw+shift.X*.4)%360;stackPitch=Math.Clamp(stackPitch-shift.Y*.19,12,65);}
        scene.InvalidateVisual();
    }
    void QuadDrag(Point pt,Vector shift){
        if(quad is not {} q)return;
        if(HasVolume&&volume!.Inspecting&&scene.DragKey=="space-film-height"){volume.HeightAt(pt,true);return;}
        if(space==SpaceMode.Stack){
            MoveStack(shift,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));return;
        }
        if(space==SpaceMode.Lead){
            if(scene.DragKey=="space-grip"){dockWidthHint=scene.ActualWidth-pt.X-6;scene.InvalidateVisual();return;}
            if(dockText.Contains(scene.DragOrigin)){ScrollDock(-shift.Y);return;}
        }
        if(HasVolume&&volume!.Plan.Contains(scene.DragOrigin)){volume.MoveCut(pt);return;}
        // Keep a drag that started on the fixed overview from moving an adjacent camera.
        int k=q.At(scene.IsMouseCaptured?scene.DragOrigin:pt-shift);
        if(k==0||space==SpaceMode.Lead&&k!=lead)return;
        if(IsPathPane(q,k)){if(scene.IsMouseCaptured)scene.Cursor=Cursors.Arrow;return;}
        quadActive=k;
        if(k==3&&q.Diagram){ChartPan(pt,shift);return;}
        if(k==4&&HasVolume){VolumeDrag(shift);return;}
        if(q.UsesDie(k)){q.Photo(k).Pan(shift);if(k==4)q.Chase=false;}
        else{var v=q.Map(k);v.Pan+=shift;v.Recalc();}
        scene.InvalidateVisual();
    }
    void QuadWheel(Point pt,double delta){
        if(quad is not {} q)return;
        if(HasVolume&&volume!.Inspecting&&scene.Hit(pt)?.Key=="space-film-height"){
            volume.HeightBy(delta*(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?.1:1));return;
        }
        if(space==SpaceMode.Lead&&dockText.Contains(pt)){ScrollDock(-delta*52);return;}
        if(space==SpaceMode.Stack){stackScale=Math.Clamp(stackScale*Math.Pow(1.14,delta),.48,4);scene.InvalidateVisual();return;}
        int k=q.At(pt);if(k==0||space==SpaceMode.Lead&&k!=lead||IsPathPane(q,k))return;
        quadActive=k;
        if(k==3&&q.Diagram){ChartWheel(pt,delta);return;}
        if(k==4&&HasVolume){VolumeScroll(pt,delta);return;}
        if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){QuadRotate(k,delta*10);return;}
        if(q.UsesDie(k)){
            var m=q.Photo(k);m.ScaleAt(pt,delta);
            if(k==4){
                q.Chase=false;
                if(m.Scale>.016&&!q.ShowLocal){q.ShowLocal=true;m.Mask=Films.Local;m.DeviceMode=true;}
                if(m.Scale<.004&&q.ShowLocal){q.ShowLocal=false;m.Mask=Films.Main;m.DeviceMode=false;}
            }
        }else q.Map(k).Wheel(pt,delta);
        scene.InvalidateVisual();
    }
    void QuadOpenTier(int k){
        if(quad is not {} q)return;
        var m=q.Main;var seen=q.Inside;
        int uid=UnitFor(m,seen.Cell),chip=seen.Cell,tx=seen.Mos,n=seen.Net;
        bool auto=following;
        Part? p=uid>=0?F.Owner(uid):null;
        bool match=p!=null&&InCache(p)==(area==Area.Cache);
        if(k==4){
            var active=m.Wave;
            ChangeView(area,4,reset:false);
            if(m!=Glass)return;
            m.Wave=active;
            m.Probing=false;m.Trace=q.Trace;m.Mask=seen.Mask;m.DeviceMode=seen.DeviceMode;
            m.Angle=seen.Angle;m.Zoom=seen.Zoom;m.X=seen.X;m.Y=seen.Y;
            if(chip>=0||n>=0)LockGlass(m,chip,tx,n);
            else Sync();
        }else if(k==3&&q.Diagram){
            var s=Atlas;var h=s.Here;var sample=m.Wave;
            ChangeView(area,3);
            if(Glass==m)m.Wave=sample;
            circuit=h.Block;selected=h.Mark;wire=h.Bus;following=auto;pendingPart=null;
            SetToolbar();Sync();return;
        }else if(k==3&&p!=null&&match){
            if(p.Name=="Pin"||p.Count==0){ChangeView(area,3,p);return;}
            ChangeView(area,3,p);
            if(!IsSystemPart(p))GateMap(p,uid);
        }else{
            ChangeView(area,k);
            if(k==1&&AtCarrier){
                if(q.ActivePad>0)ChooseContact(q.ActivePad,true);
                else if(!q.CarrierOn)Pose(CarrierPose.Plan);
            }
            if(k==2&&match&&!auto&&p!=null){
                while(p.Parent!=RootBlock&&p.Parent.Owner!=null)p=p.Parent.Owner;
                if(p.Parent==RootBlock)SelectPart(p);
            }
        }
    }
}

using ChipLab.Silicon;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // A separate camera, layer selection and stopped net per chip. Coordinates
    // are never re-tiled to look like a floorplan. y grows upwards in GDS.
    sealed class Micro
    {
        public readonly Die D;
        public readonly PortMap? Ports;
        public int PortFocus=-1;
        public MaskWalk? Wire;
        public MagicTrace? Provenance;
        public RcAtlas? Extracted;
        public Hardwired? Wired;
        public RcWave[]? Experiments;
        public readonly ProbeFrame? Probe;
        public readonly string? ProbeRemark;
        public readonly Carrier? Substrate;
        public readonly string? CarrierRemark;
        public bool Probing,ShowWindows=true;
        public int SiteId;
        public ProbeFrame? Ring=>Probing?Probe:null;
        public NmRect Extent=>Ring?.Bounds??new NmRect(0,0,D.Width,D.Height);
        public double FitFactor=>Ring!=null?Math.Min(D.Width,D.Height)/(double)Ring.Side:1;
        public double RelativeZoom=>Zoom/FitFactor;
        public Lens? RingFull;
        public BitmapSource? RingPhoto;
        public string RingMark="";
        public PhysicalState S=null!;
        public LogicBench? Bench;
        public long Snapshot=>Bench?.Epoch??S.Epoch;
        public long Revision=-1;
        public int Cell=-1,Mos=-1,Net=-1,Node=-1,MaskAt=-1;
        // Breakpoints belong to the physical simulation. Each camera can
        // select a different net without creating an unobserved private stop.
        sealed class Breakpoints{
            public int Net=-1;
            public readonly List<DeviceWatch> Watches=[];
        }
        readonly Breakpoints stops;
        public int Break{get=>stops.Net;set=>stops.Net=value;}
        public List<DeviceWatch> Watches=>stops.Watches;
        public bool DeviceMode,LayerMenu,Legend=true,AutoPick=true,ShowBranch;
        public DrivePath? Branch=>Mos>=0&&Chip is Placement c?DrivePath.Find(c.M,Local(c),Mos):null;
        public int LeftFilter;
        public uint Mask=Films.Main;
        public TraceView? Trace=TraceView.Dependency;
        public Propagation? Wave;
        public DelayAtlas? Timing;
        public int Corner=-1;
        public bool UserDelay;
        public int[] Local(Placement c,bool old=false)=>Wave?.DeviceState(c,old)??c.State(old?Old:V);
        public double X,Y,Angle,Zoom=1;
        public Lens? Full,Detail;
        public BitmapSource? FullPhoto,DetailPhoto,Thumbnail;
        public string FullMark="",DetailMark="",ThumbMark="";
        public Rect Field;
        public double Scale;
        public Matrix ToScreen,ToLayout;
        public int LastScope=-1;
        // Additional independent cameras share the verified netlist and
        // physical state. No second copy of the design is simulated.
        public Micro(Micro source,bool frame){
            D=source.D;S=source.S;stops=source.stops;Ports=source.Ports;Probe=source.Probe;
            Substrate=source.Substrate;CarrierRemark=source.CarrierRemark;
            ProbeRemark=source.ProbeRemark;Probing=frame&&Probe!=null;Reset();
        }
        internal string? StaticStamp;
        internal (long Start,long Die,long Package,long Plate) Prepared;
        // Single-owner cache. Only the unexposed template can enter a new
        // page. Previously used lenses stay with this page's main camera.
        internal Lens? StackPlate;
        public Micro(Micro template){
            D=template.D;Ports=template.Ports;Probe=template.Probe;Substrate=template.Substrate;
            ProbeRemark=template.ProbeRemark;CarrierRemark=template.CarrierRemark;
            StaticStamp=template.StaticStamp;stops=new();Reset();
        }
        public Micro(Die die){
            D=die;stops=new();
            string path=Path.Combine(App.Data,"Silicon",die.Key+".ports.json");
            if(File.Exists(path))Ports=PortMap.Load(die,path);
            path=Path.Combine(App.Data,"Silicon",die.Key+".probe.json");
            if(Ports!=null&&File.Exists(path)){
                try{Probe=new(die,Ports,path,Path.Combine(App.Data,"Evidence",die.Key+".probe.json"));}
                catch(Exception ex)when(ex is IOException or InvalidDataException or System.Text.Json.JsonException){
                    // Rebuilding the independent passive wrapper must never put
                    // a pad from a different GDS revision on the verified core.
                    ProbeRemark="仅显示核心。已停用探针外圈，原因是"+ex.Message;
                }
            }
            if(Probe!=null&&File.Exists(Path.Combine(App.Data,"Silicon",die.Key+".carrier.json"))){
                try{Substrate=Carrier.Load(Probe,Path.Combine(App.Data,"Silicon"),App.Evidence);}
                catch(Exception ex)when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or ArgumentException){
                    if(App.Testing)throw;
                    CarrierRemark="封装载板已停用。"+ex.Message;
                }
            }
            Reset();
        }
        public void Reset(){var q=Extent;X=q.X;Y=q.Y;Angle=0;Zoom=FitFactor;}
        public void Frame(Rect r){
            Field=r;
            Scale=Math.Min(r.Width/D.Width,r.Height/D.Height)*Zoom;
            double cx=r.Left+r.Width/2,cy=r.Top+r.Height/2;
            Matrix f=new(Scale,0,0,-Scale,cx-X*Scale,cy+Y*Scale);
            f.RotateAt(Angle,cx,cy);ToScreen=f;
            f.Invert();ToLayout=f;
        }
        public void Pan(Vector delta){
            var v=ToLayout.Transform(delta);
            X-=v.X;Y-=v.Y;Clamp();
        }
        public void ScaleAt(Point pt,double amt){
            var a=ToLayout.Transform(pt);
            Zoom=Math.Clamp(Zoom*Math.Pow(1.364,amt),.35*FitFactor,Math.Max(2,6*D.Width/Math.Max(1,Field.Width)));
            Frame(Field);var b=ToLayout.Transform(pt);X+=a.X-b.X;Y+=a.Y-b.Y;Clamp();
        }
        void Clamp(){
            var b=Extent;X=Math.Clamp(X,b.Left,b.Right);Y=Math.Clamp(Y,b.Bottom,b.Top);
            Frame(Field);
        }
        public void FrameBox(NmRect box,double fill=.68){
            X=box.X;Y=box.Y;
            var w=Math.Max(200,box.Width);var h=Math.Max(200,box.Height);
            double fw=Math.Max(200,Field.Width),fh=Math.Max(200,Field.Height);
            Zoom=Math.Clamp(fill*Math.Min(fw/w,fh/h)/Math.Min(fw/D.Width,fh/D.Height),.6*FitFactor,8*D.Width/fw);
            if(Field.Width>0)Frame(Field);
        }
        public Point[] Corners(NmRect b)=>[ToScreen.Transform(new Point(b.Left,b.Top)),
            ToScreen.Transform(new Point(b.Right,b.Top)),ToScreen.Transform(new Point(b.Right,b.Bottom)),
            ToScreen.Transform(new Point(b.Left,b.Bottom))];
        public void Select(int j,int m=-1,int n=-1,int node=-1,int mask=-1){
            Wire=null;
            if(Cell!=j||m<0)ShowBranch=false;
            if(n!=PortFocus||n<0)PortFocus=-1;
            if(SiteId>0&&(Ring==null||Ring.Pads[SiteId-1].Net!=n||j>=0))SiteId=0;
            Cell=j;Net=n;Node=node;Mos=m;MaskAt=mask;
        }
        public int DeviceId=>Cell<0||Mos<0?-1:D.Chips[Cell].FirstDevice+Mos;
        public Placement? Chip=>Cell>=0?D.Chips[Cell]:null;
        public Device? Fet=>Mos>=0?Chip?.M.Mos[Mos]:null;
        public byte[] V=>Bench?.V??Wave?.Levels??S.Signals;
        public byte[] Old=>Bench?.Prior??Wave?.Before??S.Prior;
        public int Channel(Placement c,int pin)=>Local(c)[pin];
        public Lens FieldOfView(bool preview,bool? withPads=null){
            var probe=(withPads??(!preview&&Probing))?Probe:null;
            if(probe!=null&&(preview||RelativeZoom<1.72)){
                if(RingFull==null||RingFull.Mask!=Mask){
                    RingFull=Lens.Plate(D,probe.View(1416),Mask,App.Evidence,probe);
                    RingMark="";RingPhoto=null;
                }
                return RingFull;
            }
            if(preview||probe==null&&Zoom<1.72){
                if(Full==null||Full.Mask!=Mask){
                    Full=Lens.Plate(D,Lens.FullView(D),Mask,App.Evidence);
                    FullMark=ThumbMark="";FullPhoto=Thumbnail=null;
                }
                return Full;
            }
            var b=Rect.Transform(Field,ToLayout);
            double desired=Math.Min(Scale*1.33,5);
            if(Detail!=null&&Detail.Probe==probe&&Detail.Mask==Mask&&desired/Detail.P.PixelsPerNm is >.73 and <1.36){
                var b0=Detail.P.Bounds;
                if(b0.Left<=b.Left&&b0.Right>=b.Right&&b0.Bottom<=b.Top&&b0.Top>=b.Bottom)return Detail;
            }
            double u=Math.Min(1.2,Math.Sqrt(5e6/(b.Width*b.Height*desired*desired)));
            if(u<1.0){desired*=u;u=1.0;}
            var p=new Projection((int)Math.Ceiling(b.Width*desired*u)+1,(int)Math.Ceiling(b.Height*desired*u)+1,
                b.X-b.Width*(u-1)*.5,b.Bottom+b.Height*(u-1)*.5,desired);
            Detail=new(D,p,Mask,probe);DetailMark="";DetailPhoto=null;return Detail;
        }
        public BitmapSource Expose(Lens lens,int stage,bool miniature=false){
            string key=$"{S.Epoch},{LastScope},{(int?)Trace},{stage},{Corner},{Wave?.Index},{Cell},{Mos},{Node},{Net},{Mask},{ShowBranch},{Wire?.Label}";
            bool full=lens==Full;
            bool ring=lens==RingFull;
            if(ring&&RingMark==key&&RingPhoto!=null)return RingPhoto;
            if(!ring&&miniature&&ThumbMark==key&&Thumbnail!=null)return Thumbnail;
            if(!miniature&&full&&FullMark==key&&FullPhoto!=null)return FullPhoto;
            if(!ring&&!miniature&&!full&&DetailMark==key&&DetailPhoto!=null)return DetailPhoto;
            if(miniature&&full&&FullMark==key&&FullPhoto!=null)return FullPhoto;
            lens.Walk=Wire;
            lens.SelectedCell=Cell;lens.SelectedMos=Mos;lens.Branch=ShowBranch?Branch:null;
            lens.SelectedNet=Net;lens.SelectedNode=Node;lens.Focus=stage;
            lens.Expose(S,Trace==TraceView.Toggle&&!HasReference(this)?null:Trace,Wave);
            var image=Optics.Image(lens);
            if(ring){RingMark=key;RingPhoto=image;}
            else if(full){
                FullMark=ThumbMark=key;FullPhoto=Thumbnail=image;
            }else{DetailMark=key;DetailPhoto=image;}
            return image;
        }
    }

    readonly Dictionary<string,Micro> scopes=[];
    readonly Dictionary<string,string> siliconErrors=[];
    bool idealView;
    string DieId=>macro!=""?macro:area==Area.Cache?"cache":FullChip?ChipKey:SourceId;
    string MissingDie=>siliconErrors.GetValueOrDefault(ScopeKey,"没有随程序安装对应的物理版图索引");
    bool RealLayer=>tier==4&&!idealView;
    Micro? Glass=>scopes.GetValueOrDefault(ScopeKey);
    Micro? BindLayout(){
        if(!HasLayers)return null;
        if(App.LogicOnly&&tier<4&&C.Extended&&area==Area.Cpu)return null;
        string id=ScopeKey;
        if(siliconErrors.ContainsKey(id))return null;
        try{
            if(!scopes.TryGetValue(id,out var m)){
                if(FullChip)scopes.Remove(C.Piped?"mx1":"mx5");
                var die=Powered?.Placed(DieId,ramBank)?.Chip.Die??(macro=="bank"?(bankGeometry??=new Die(Optics.FileName("bank"))):new Die(Optics.FileName(DieId)));
                scopes.Add(id,m=new(die){StaticStamp=Powered==null?DesignStamp(DieId):null});
            }
            if(m.S==null||m.S.F!=F){
                m.S=Powered?.Placed(DieId,ramBank)?.Map??new(m.D,F,macro=="bank"?ramBank:0);m.Revision=-1;m.LastScope=-1;
                m.FullMark=m.DetailMark=m.ThumbMark=m.RingMark="";m.Wave=null;
            }
            bool changed=m.Revision!=F.Revision;
            if(changed){
                var source=Powered?.Placed(m.D.Key,ramBank);
                if(source!=null&&source.Chip.Die.Hash!=m.D.Hash)throw new InvalidDataException("运行网表与显示的版图不符");
                m.S.Compute(routed:source?.Chip.V);m.Revision=F.Revision;m.Wave=null;
            }
            if(changed||m.LastScope!=C.Scope){m.S.Trace(Flow);m.LastScope=C.Scope;}
            return m;
        }catch(Exception ex)when(ex is IOException or InvalidDataException or KeyNotFoundException or JsonException or InvalidOperationException){
            scopes.Remove(id);siliconErrors[id]=ex.Message;
            if(App.Testing)throw;
            Notify("实测版图不可用 · "+ex.Message);return null;
        }
    }
    int MicroStage(Micro m)=>m.Trace!=TraceView.Dependency?-1:DisplayFocus;
    int LayoutCell(Micro m,int idx){
        int direct=m.S.PickOf(idx);if(direct>=0)return direct;
        if(idx<0||idx>=F.Units.Length)return -1;
        int node=F.Units[idx].Y;
        int port=Array.IndexOf(m.S.WireOf,node);
        return port>=0?m.D.Driver[port]:-1;
    }
    void SyncLayout(){
        if(!HasLayers||tier==4&&idealView)return;
        var m=BindLayout();if(m==null)return;
        if(tier==1&&m.Substrate==null)board.Silicon(m.Expose(m.FieldOfView(true,true),MicroStage(m),true));
        if((following||m.Cell<0&&m.Net<0)&&!PlaceObservation(m)){
            int target=LayoutCell(m,unit>=0&&tier==4?unit:FindLive());
            if(target<0){
                int st=MicroStage(m);
                for(int i=0;i<m.S.Stages.Length;i++){
                    if((m.S.Stages[i]&(st<0?31:1<<st))!=0&&m.D.Chips[i].M.Mos.Length>0){target=i;break;}
                }
            }
            if(target>=0&&m.AutoPick)m.Select(target);
        }
        if(tier==1&&m.Substrate is {} package)CarrierSync(m,package);
    }
    void ThumbnailDie(Ink i,Rect r,bool? frame=null){
        if(Glass is not Micro m){
            i.Rect(r.X,r.Y,r.Width,r.Height,Pane,2,Line2);
            i.T("缺少可验证的 GDS",r.X+r.Width*.5,r.Y+r.Height*.43,18,Sub,true,0,r.Width*.9,.5);
            return;
        }
        var lens=m.FieldOfView(true,frame??m.Probing);
        var pic=m.Expose(lens,MicroStage(m),true);
        i.D.DrawImage(pic,r);
        i.Rect(r.X,r.Y,r.Width,r.Height,"",0,"#B8B78A",1.45);
    }
    void UnlockGlass(){
        if(Glass is Micro m){m.AutoPick=true;m.Select(-1);m.DeviceMode=false;}
    }
    void LockGlass(Micro m,int idx,int tx=-1,int net=-1,int node=-1,int layer=-1,bool zoomIn=false){
        m.AutoPick=false;m.Select(idx,tx,net,node,layer);following=false;
        if(idx>=0){
            int u=m.S.UnitOf[idx];var p=m.D.Chips[idx];
            if(u<0&&p.M.OutPins.Length==1){
                int pin=p.Nets[p.M.OutPins[0]];
                if(pin>1&&m.S.DriverSource[pin]>=0)u=m.S.UnitOf[m.S.DriverSource[pin]];
            }
            if(u>=0){
                ChooseCell(u,true);circuit=F.Owner(u).Parent;
            }else{unit=-1;mos=-1;selected=null;}
            if(zoomIn){
                m.FrameBox(tx<0?p.Bounds.Expand(390):p.DeviceBox(tx).Expand(620),.74);
            }
        }
        inspectorScroll.ScrollToHome();SetToolbar();Sync();
    }
    void AimDie(int index){
        idealView=false;
        var m=BindLayout();
        if(m==null){Sync();return;}
        int j=LayoutCell(m,index);
        if(j<0){
            m.AutoPick=false;m.Select(-1);following=false;
            Notify("这个教学节点位于核外，或已被综合消除。没有可对应的物理单元。");
            Sync();return;
        }
        LockGlass(m,j,zoomIn:true);
    }
    void EnterMicro(int idx){
        var m=Glass;if(m==null)return;
        var c=m.D.Chips[idx];
        if(c.M.Mos.Length==0){LockGlass(m,idx,zoomIn:true);return;}
        m.Mask=Films.Local;m.DeviceMode=true;
        LockGlass(m,idx,zoomIn:true);
    }
    void CenterNet(){
        var m=Glass;if(m==null||m.Net<0)return;
        int x=int.MaxValue,y=int.MaxValue,r=int.MinValue,t=int.MinValue;
        void Add(NmRect q){
            x=Math.Min(x,q.Left);y=Math.Min(y,q.Bottom);r=Math.Max(r,q.Right);t=Math.Max(t,q.Top);
        }
        foreach(int j in m.D.NetRoutes[m.Net])Add(m.D.Routes[j].Rect);
        if(m.D.Driver[m.Net]>=0)Add(m.D.Chips[m.D.Driver[m.Net]].Bounds);
        foreach(int j in m.D.Loads[m.Net])Add(m.D.Chips[j].Bounds);
        if(m.Ring is ProbeFrame frame&&frame.Traces.TryGetValue(m.Net,out var traces))
            foreach(int k in traces)Add(frame.Shapes[k].Mask.Rect);
        if(r<=x){Notify("该端点没有可缩放的公共线网");return;}
        m.FrameBox(new NmRect(x,y,r,t).Expand(440),.82);
        scene.InvalidateVisual();
    }
    void RotateView(double angle){
        if(RealLayer&&Glass is Micro m){
            m.Angle=(m.Angle+angle+360)%360;m.Frame(m.Field);scene.InvalidateVisual();return;
        }
        RotateDiagram(angle);
    }
}

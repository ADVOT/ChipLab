using System.Windows.Media.Media3D;
using ChipLab.Silicon;

namespace ChipLab.Desktop;

enum CarrierPose { ThreeQuarter,Plan,Bottom,Bond,Through }
sealed class CarrierCamera
{
    public readonly Viewport3D View=new(){IsHitTestVisible=false,ClipToBounds=true,Visibility=Visibility.Collapsed};
    public Carrier? Assembly{get;private set;}
    public CarrierPose Mode{get;private set;}
    public bool Open{get;private set;}
    public bool Underside=>pitch<0;
    public bool Transparent{get;private set;}
    public bool LidVisible=>!Open&&!Transparent;
    public int Selected{get;private set;}
    public CarrierBranch? Active=>Assembly!=null&&Selected>0?Assembly.Pins[Selected-1]:null;
    public int Triangles{get;private set;}
    public double Scale=>View.ActualWidth/camera.Width;
    public bool Present=>Assembly!=null&&View.Visibility==Visibility.Visible;
    public Action? Changed;
    readonly Dictionary<string,Material> metals=[];
    readonly Dictionary<MeshGeometry3D,int> hits=[];
    readonly OrthographicCamera camera=new(){NearPlaneDistance=.2,FarPlaneDistance=180};
    readonly Model3DGroup world=new(),baseParts=new(),cap=new();
    readonly ImageBrush print=new(){Stretch=Stretch.Fill};
    readonly List<GeometryModel3D> traces=[];
    Point3D pivot,aim;
    Vector3D right,up;
    double yaw,pitch,zoom=1,panX,panY,span=1;
    public CarrierCamera(){
        // Keep the viewport live. Caching an entire 3D scene at macro zoom
        // allocates outside the visible area on some WPF renderers.
        View.Camera=camera;View.Children.Add(new ModelVisual3D{Content=world});
        View.SizeChanged+=(_,_)=>Update();
    }
    static Material MaterialOf(string code,byte shine=0,byte glow=0){
        var g=new MaterialGroup();
        g.Children.Add(new DiffuseMaterial(Original(code)));
        if(shine>0)g.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(shine,shine,shine)),34));
        if(glow>0){
            var color=Original(code).Color;float f=glow/255f;
            g.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromScRgb(1,color.ScR*f,color.ScG*f,color.ScB*f))));
        }
        g.Freeze();return g;
    }
    Material Finish(string shade){
        if(!metals.TryGetValue(shade,out var material)){
            material=MaterialOf(shade,108,(byte)(shade==Copper||shade==Return?0:74));metals.Add(shade,material);
        }
        return material;
    }
    const string Copper="#D6A963",Return="#A98047";
    GeometryModel3D Install(Model3DGroup parent,MeshGeometry3D mesh,Material material,int id=0){
        var item=new GeometryModel3D(mesh,material){BackMaterial=material};
        parent.Children.Add(item);hits.Add(mesh,id);
        Triangles+=mesh.TriangleIndices.Count/3;return item;
    }
    void Box(Model3DGroup group,string color,double x,double y,double w,double h,double z1,double z2,byte shine=10,int id=0){
        var part=new CarrierMesh();part.Cuboid(x,y,w,h,z1,z2);Install(group,part.Finish(),MaterialOf(color,shine),id);
    }
    static Material Label(Carrier c,string title){
        using var surfaceInk=MaterialView();
        var v=new DrawingVisual();
        using(var dc=v.RenderOpen()){
            var i=new Ink(dc,960,960,1,null);
            i.Rect(0,0,960,960,"#222D38");
            i.Rect(25,25,910,910,"",22,"#465360",4);
            // Laser-marking artwork, deliberately isolated from mask geometry.
            i.T("ChipLab",98,125,113,"#BED0D6",true);
            i.T(title,105,289,53,"#93ACB7",true,1,759);
            i.L(105,403,852,403,"#4D6271",4);
            i.T(c.Frame.Die.Key.ToUpperInvariant()+"   /   SKY130",105,460,44,"#8EAAB4",true,1);
            i.T("LGA   "+c.Pins.Length,105,520,43,"#91AEB9",false,1);
            i.T(c.Frame.Die.Report.Gds[..12].ToUpperInvariant(),105,707,37,"#98AAB6",false,1);
            i.T("DESIGN MODEL",105,775,32,"#89A8B4",true,1);
            i.Circle(92,90,22,"#8BA3B0");
        }
        var pic=new RenderTargetBitmap(960,960,96,96,PixelFormats.Pbgra32);pic.Render(v);pic.Freeze();
        var m=new DiffuseMaterial(new ImageBrush(pic));m.Freeze();return m;
    }
    public void Detach(){
        View.Visibility=Visibility.Collapsed;Assembly=null;
        print.ImageSource=null;world.Children.Clear();baseParts.Children.Clear();cap.Children.Clear();
        traces.Clear();hits.Clear();Triangles=0;Selected=0;
    }
    public void Build(Carrier c,string title){
        Detach();Assembly=c;
        var a=c.Size;double w=c.Side,h=c.Frame.Side;
        world.Children.Add(new AmbientLight(Color.FromRgb(91,98,113)));
        world.Children.Add(new DirectionalLight(Color.FromRgb(202,210,222),new(.24,.56,-1)));
        world.Children.Add(new DirectionalLight(Color.FromRgb(165,132,88),new(-.65,-.24,-.43)));
        world.Children.Add(new DirectionalLight(Color.FromRgb(201,219,243),new(-.42,-.35,1)));
        Box(baseParts,"#164649",0,0,w,w,-a.Carrier-a.LineHeight,-a.LineHeight,21);
        var marker=new CarrierMesh();marker.Post(-w/2+450000,w/2-450000,264000,-a.LineHeight,0);
        Install(baseParts,marker.Finish(),MaterialOf("#F5F0D4"));
        Box(world,"#847051",0,0,h,h,-a.LineHeight,a.Attach,36,-1);
        Box(world,"#596778",0,0,h,h,a.Attach,a.Attach+a.Die-1000,90,-1);
        var die=new EmissiveMaterial(print);
        Install(world,CarrierMesh.Picture(h,a.Attach+a.Die),die,-1);
        foreach(var pin in c.Pins)traces.Add(Install(world,CarrierMesh.Net(c,pin),Finish(Copper),pin.Id));
        // Outer frame with a hollow cavity under a removable cover.
        double rim=(c.Cap-c.Cavity)*.5,edge=(c.Cap+c.Cavity)*.25;
        foreach(int s in new[]{-1,1}){
            Box(cap,"#334151",edge*s,0,rim,c.Cap,0,a.Ceiling,50,-2);
            Box(cap,"#344350",0,edge*s,c.Cavity,rim,0,a.Ceiling,56,-2);
        }
        Box(cap,"#5C6671",0,0,c.Cap,c.Cap,a.Ceiling,a.Cover-1000,85,-2);
        Install(cap,CarrierMesh.Picture(c.Cap,a.Cover),Label(c,title),-2);
        world.Children.Add(baseParts);world.Children.Add(cap);
        Mode=CarrierPose.ThreeQuarter;Open=false;Transparent=false;View.Visibility=Visibility.Visible;
        Select((c.Frame.Pads.FirstOrDefault(p=>p.Name=="clk")??c.Frame.Pads.First(p=>!p.Supply)).Id);
        SetPose(CarrierPose.ThreeQuarter);
    }
    public void Signal(BitmapSource image,Func<PadSite,string?> accent){
        if(Assembly==null)return;
        if(print.ImageSource!=image)print.ImageSource=image;
        foreach(var pin in Assembly.Pins){
            var color=pin.Id==Selected?"#FFF4AF":accent(pin.Pad)??(pin.Pad.Supply?Return:Copper);
            var m=Finish(color);var shape=traces[pin.Id-1];
            if(m!=shape.Material)shape.Material=shape.BackMaterial=m;
        }
    }
    public void Select(int id){
        if(Assembly==null||id<=0||id>Assembly.Pins.Length)return;
        Selected=id;
        if(Mode==CarrierPose.Bond)SetPose(CarrierPose.Bond);
    }
    public void Lid(bool open){
        if(!open)Transparent=false;
        Open=open;
        if(open&&world.Children.Contains(cap))world.Children.Remove(cap);
        if(!open&&!world.Children.Contains(cap))world.Children.Add(cap);
        if(!Transparent&&!world.Children.Contains(baseParts))world.Children.Add(baseParts);
        if(!open&&Mode is CarrierPose.Bond or CarrierPose.Through)SetPose(CarrierPose.ThreeQuarter);
    }
    public void SeeThrough(bool value){
        Transparent=value;
        if(value){Lid(true);world.Children.Remove(baseParts);}
        else if(!world.Children.Contains(baseParts))world.Children.Add(baseParts);
    }

    public void SetPose(CarrierPose pose){
        var model=Assembly;
        if(model==null)return;
        Mode=pose;zoom=1;panX=panY=0;pivot=new Point3D(0,0,.13);
        span=model.Side/1e6;
        yaw=18;pitch=51;
        SeeThrough(pose==CarrierPose.Through);
        switch(pose){
            case CarrierPose.Plan:
                Lid(true);pitch=90;yaw=0;break;
            case CarrierPose.Bottom:
                yaw=180;pitch=-90;break;
            case CarrierPose.Bond when Active is {} t:
                Lid(true);yaw=t.Pad.Side switch{"W"=>164,"S"=>-106,"E"=>-16,_=>74};
                pitch=35;span=1.53;
                pivot=CarrierMesh.PointAt([(t.Source[0]+t.Finger[0])/2,(t.Source[1]+t.Finger[1])/2],205000);
                break;
            case CarrierPose.Through:
                pitch=27;yaw=24;break;
        }
        Update();
    }
    public void Rotate(Vector delta){
        yaw=(yaw-delta.X*.38)%360;pitch=Math.Clamp(pitch+delta.Y*.34,-90,90);Update();
    }
    public void Move(Vector delta){
        panX-=delta.X/Scale;panY+=delta.Y/Scale;Update();
    }
    public void Zoom(Point at,double amount){
        if(View.ActualWidth<2)return;
        double old=Scale;
        zoom=Math.Clamp(zoom*Math.Pow(1.24,amount),.6,Mode==CarrierPose.Bond?14:160);
        Update();
        panX+=(at.X-View.ActualWidth/2)*(1/old-1/Scale);
        panY-=(at.Y-View.ActualHeight/2)*(1/old-1/Scale);
        Update();
    }
    void Update(){
        if(Assembly==null||View.ActualHeight<1||View.ActualWidth<1)return;
        double az=yaw*Math.PI/180,e=pitch*Math.PI/180;
        right=new(Math.Cos(az),Math.Sin(az),0);
        var plane=new Vector3D(-right.Y,right.X,0);var z=new Vector3D(0,0,1);
        up=plane*Math.Sin(e)+z*Math.Cos(e);
        var look=plane*Math.Cos(e)-z*Math.Sin(e);
        aim=pivot+right*panX+up*panY;
        double ratio=View.ActualWidth/View.ActualHeight;
        double w=span*(Math.Abs(right.X)+Math.Abs(right.Y));
        double h=w*Math.Abs(Math.Sin(e))+(Mode==CarrierPose.Bond?.52:1.05)*Math.Abs(Math.Cos(e));
        double extent=Math.Max(w*1.085,h*ratio*1.26);
        camera.Width=extent/zoom;camera.LookDirection=look;camera.UpDirection=up;
        camera.Position=aim-80*look;
        Changed?.Invoke();
    }
    public Point Project(Point3D p){
        var v=p-aim;
        return new Point(View.ActualWidth*.5+Vector3D.DotProduct(v,right)*Scale,View.ActualHeight*.5-Vector3D.DotProduct(v,up)*Scale);
    }
    public Point Project(CarrierBranch pin,bool land){
        var a=Assembly!.Size;
        return Project(land?CarrierMesh.PointAt(pin.Land,-a.Carrier-a.LineHeight*2):CarrierMesh.PointAt(pin.Finger,0));
    }
    public Point? DiePoint(Point at){
        var c=Assembly;
        if(c==null||!Open||pitch<=1||Scale<=0)return null;
        var origin=aim+right*((at.X-View.ActualWidth/2)/Scale)-up*((at.Y-View.ActualHeight/2)/Scale);
        var dir=camera.LookDirection;double z=(c.Size.Attach+c.Size.Die)/1e6;
        var pos=origin+dir*((z-origin.Z)/dir.Z);
        var frame=c.Frame;
        double x=pos.X*1e6+frame.Side/2d-frame.DX,y=pos.Y*1e6+frame.Side/2d-frame.DY;
        return frame.Bounds.Contains((int)x,(int)y)?new Point(x,y):null;
    }
    public int Pick(Point point,bool near=true){
        var a=Assembly;if(a==null||!Present)return 0;
        int selected=0;double dist=double.MaxValue;
        VisualTreeHelper.HitTest(View,null,r=>{
            if(r is RayMeshGeometry3DHitTestResult hit&&hit.DistanceToRayOrigin<dist&&hits.TryGetValue(hit.MeshHit,out int branch)){
                selected=branch;dist=hit.DistanceToRayOrigin;
            }
            return HitTestResultBehavior.Continue;
        },new PointHitTestParameters(point));
        if(selected!=0||!near)return selected;
        // A forgiving hit radius is limited to the visible endpoints.
        // Geometry hits above always take priority, including lid and die.
        double best=42;
        foreach(var branch in a.Pins){
            if(Underside||Open||Transparent){
                double error=(Project(branch,Underside)-point).LengthSquared;
                if(error<best){best=error;selected=branch.Id;}
            }
            if(!Underside){
                double error=(Project(CarrierMesh.PointAt(branch.Land,0))-point).LengthSquared;
                if(error<best){best=error;selected=branch.Id;}
            }
        }
        return selected;
    }
}

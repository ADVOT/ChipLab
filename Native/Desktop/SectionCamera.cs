using System.Windows.Media.Media3D;
using ChipLab.Silicon;
using MaskPatch=ChipLab.Silicon.StackPatch;
namespace ChipLab.Desktop;

// Every solid is clipped from a named GDS shape. A material batch can
// contain many independent rectangles; the hit face retains its source ID.
sealed class SectionCamera:Grid
{
    readonly Viewport3D view=new(){ClipToBounds=true,IsHitTestVisible=false};
    readonly OrthographicCamera camera=new(){NearPlaneDistance=1,FarPlaneDistance=500};
    readonly Model3DGroup root=new();
    readonly Sketch scale;
    readonly Dictionary<MeshGeometry3D,SliceShape[]> keys=[];
    Vector3D right,up;
    Point3D origin;
    double yaw=-26,pitch=32,range=1,panX,panY,zoom=1;
    Point pressed,previous;
    bool moved,panning;
    double zMin,zMax,xMin,xMax,yMin,yMax;
    int mode;
    public int Cut=>mode;
    public int Count{get;private set;}
    public string Note="";
    public Action<Ink>? Annotate;
    public Action<SliceShape>? Choose;
    public Action<SliceShape?>? Hover;
    public Action<int>? Scrub;
    public SectionCamera(){
        Background=Gradient("#162639","#08111B",72);
        ClipToBounds=true;
        view.Camera=camera;view.Children.Add(new ModelVisual3D{Content=root});
        Children.Add(view);
        scale=new Sketch{Draw=Legend,IsHitTestVisible=false};Children.Add(scale);
        SizeChanged+=(_,_)=>Update();
        MouseDown+=(_,e)=>{
            if(e.ChangedButton!=MouseButton.Left&&e.ChangedButton!=MouseButton.Right)return;
            pressed=previous=e.GetPosition(this);moved=false;
            panning=e.ChangedButton==MouseButton.Right||mode!=0||Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            CaptureMouse();e.Handled=true;
        };
        MouseMove+=(_,e)=>{
            var pt=e.GetPosition(this);
            if(IsMouseCaptured){
                if(!moved&&(pressed-pt).Length<3)return;
                moved=true;
                var delta=pt-previous;previous=pt;
                if(!panning){
                    yaw+=delta.X*.42;pitch=Math.Clamp(pitch+delta.Y*.38,-89.9,89.9);
                }else{double unit=camera.Width/Math.Max(1,ActualWidth);panX-=delta.X*unit;panY+=delta.Y*unit;}
                Update();return;
            }
            var h=Pick(pt);Hover?.Invoke(h);Cursor=h.HasValue?Cursors.Hand:Cursors.SizeAll;
        };
        MouseLeave+=(_,_)=>Hover?.Invoke(null);
        MouseUp+=(_,e)=>{
            if(!IsMouseCaptured)return;
            ReleaseMouseCapture();
            if(!moved&&e.ChangedButton==MouseButton.Left&&Pick(e.GetPosition(this)) is SliceShape t)Choose?.Invoke(t);
            e.Handled=true;
        };
        PreviewMouseWheel+=(_,e)=>{
            if(mode!=0&&Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))Scrub?.Invoke(e.Delta>0?1:-1);
            else Zoom(e.GetPosition(this),Math.Pow(1.22,e.Delta/120.0));
            e.Handled=true;
        };
    }
    void Legend(Ink i){
        if(i.W<160||i.H<115)return;
        Annotate?.Invoke(i);
        var a=new Point(i.W-47,mode==0?i.H-47:46);
        foreach(var (v,t,color) in new (Vector3D,string,string)[]{(new(1,0,0),"X",Gold),(new(0,1,0),"Y",Mint),(new(0,0,1),"Z",Ice)}){
            double x=Vector3D.DotProduct(v,right),y=-Vector3D.DotProduct(v,up);
            if(x*x+y*y<.04)continue;
            i.L(a.X,a.Y,a.X+x*24,a.Y+y*24,color,1.5);
            i.T(t,a.X+x*34,a.Y+y*34-7,11.7,color,true,1,15,.5);
        }
        if(camera.Width<=0)return;
        double want=80*camera.Width/i.W;
        double dec=Math.Pow(10,Math.Floor(Math.Log10(want)));
        double u=dec*(want>=5*dec?5:want>=2*dec?2:1);
        double x1=16,x2=x1+u*i.W/camera.Width,yy=i.H-21;
        i.Rect(7,i.H-36,Math.Max(47,x2-14)+92,27,"#BC0A131E",4);
        i.L(x1,yy,x2,yy,Sub,1.4);i.L(x1,yy-4,x1,yy+4,Sub);i.L(x2,yy-4,x2,yy+4,Sub);
        i.T(u>=1?$"{u:g3} μm":$"{u*1000:g3} nm",x2+9,yy-9,12.3,Bright,true,1);
        if(Note!=""){
            double w=Math.Min(i.W-24,Note.Length*8.2+27);
            i.Rect(10,10,w,27,"#DD0D1825",5);
            i.T(Note,20,15,11.9,Ice,true,1,w-12);
        }
        if(Count==0)i.T("切面没有可见图形",i.W*.5,i.H*.5-10,14,Sub,true,0,0,.5);
    }
    public void Fit(int cut=0,bool plan=false){
        zoom=1;panX=panY=0;mode=cut;
        yaw=cut==2?90:cut==1||plan?0:-26;pitch=cut!=0?0:plan?90:32;
        Update();
    }
    public void Zoom(Point pt,double ratio){
        double old=camera.Width;
        zoom=Math.Clamp(zoom*ratio,.40,80);Update();
        double delta=(old-camera.Width)/Math.Max(1,ActualWidth);
        panX+=(pt.X-ActualWidth*.5)*delta;panY+=(ActualHeight*.5-pt.Y)*delta;
        Update();
    }
    public Point Project(Point3D pt){
        var v=pt-origin;
        return new(ActualWidth*.5+Vector3D.DotProduct(v,right)*ActualWidth/camera.Width,
                   ActualHeight*.5-Vector3D.DotProduct(v,up)*ActualWidth/camera.Width);
    }
    void Update(){
        if(ActualWidth<1||ActualHeight<1)return;
        double phi=yaw*Math.PI/180,el=pitch*Math.PI/180,cos=Math.Cos(phi),sin=Math.Sin(phi);
        right=new(cos,sin,0);
        var horizontal=new Vector3D(-sin,cos,0);
        var z=new Vector3D(0,0,1);
        up=horizontal*Math.Sin(el)+z*Math.Cos(el);
        var aim=horizontal*Math.Cos(el)-z*Math.Sin(el);
        Point3D mid=new((xMax+xMin)*.5,(yMax+yMin)*.5,(zMax+zMin)*.5);
        double Span(Vector3D v)=>Math.Abs(v.X)*(xMax-xMin)+Math.Abs(v.Y)*(yMax-yMin)+Math.Abs(v.Z)*(zMax-zMin);
        range=Math.Max(.08,Math.Max(Span(right),Span(up)*ActualWidth/ActualHeight));
        origin=mid+right*panX+up*panY;
        camera.LookDirection=aim;camera.Position=origin-aim*150;
        camera.UpDirection=up;camera.Width=range*1.13/zoom;
        scale.InvalidateVisual();
    }
    public SliceShape? Pick(Point at){
        SliceShape? found=null;double dist=double.MaxValue;
        VisualTreeHelper.HitTest(view,null,r=>{
            if(r is RayMeshGeometry3DHitTestResult h&&h.DistanceToRayOrigin<dist&&keys.TryGetValue(h.MeshHit,out var table)){
                int n=h.VertexIndex1/24;
                if(n!=h.VertexIndex2/24||n!=h.VertexIndex3/24)throw new InvalidDataException("Mixed face indices");
                found=table[n];dist=h.DistanceToRayOrigin;
            }
            return HitTestResultBehavior.Continue;
        },new PointHitTestParameters(at));
        return found;
    }
    public Point3D Location(NmRect r,HeightBand v)=>new((r.X-patch.X)*.001,(r.Y-patch.Y)*.001,v.Top*.001);
    NmRect patch;
    public void Build(MaskPatch data,IEnumerable<SliceShape> slice,HeightProfile profile,Func<SliceShape,string> color){
        root.Children.Clear();keys.Clear();Count=0;patch=data.Window;
        root.Children.Add(new AmbientLight(Color.FromRgb(112,119,130)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(205,202,194),new(-.45,.46,-.84)));
        root.Children.Add(new DirectionalLight(Color.FromRgb(82,106,137),new(.72,-.69,.31)));
        xMin=yMin=zMin=double.MaxValue;xMax=yMax=zMax=double.MinValue;
        foreach(var group in slice.GroupBy(color)){
            var entries=group.ToArray();int n=entries.Length;
            var pt=new Point3DCollection(n*24);var ix=new Int32Collection(n*36);var normals=new Vector3DCollection(n*24);
            Count+=n;
            foreach(var b in entries){
                var r=b.Rect;var layer=profile[b.Band];
                double x=(r.Left-patch.X)*.001,u=(r.Right-patch.X)*.001;
                double y=(r.Bottom-patch.Y)*.001,v=(r.Top-patch.Y)*.001;
                double z=layer.Bottom*.001,w=layer.Top*.001;
                xMin=Math.Min(x,xMin);xMax=Math.Max(u,xMax);yMin=Math.Min(y,yMin);yMax=Math.Max(v,yMax);
                zMin=Math.Min(z,zMin);zMax=Math.Max(w,zMax);
                void Face(Vector3D normal,Point3D a,Point3D p,Point3D q,Point3D t){
                    int i=pt.Count;pt.Add(a);pt.Add(p);pt.Add(q);pt.Add(t);
                    for(int k=0;k<4;k++)normals.Add(normal);
                    ix.Add(i);ix.Add(i+1);ix.Add(i+2);ix.Add(i+2);ix.Add(i+3);ix.Add(i);
                }
                Face(new(0,0,1),new(x,y,w),new(u,y,w),new(u,v,w),new(x,v,w));
                Face(new(0,0,-1),new(x,v,z),new(u,v,z),new(u,y,z),new(x,y,z));
                Face(new(0,-1,0),new(x,y,z),new(u,y,z),new(u,y,w),new(x,y,w));
                Face(new(0,1,0),new(u,v,z),new(x,v,z),new(x,v,w),new(u,v,w));
                Face(new(-1,0,0),new(x,v,z),new(x,y,z),new(x,y,w),new(x,v,w));
                Face(new(1,0,0),new(u,y,z),new(u,v,z),new(u,v,w),new(u,y,w));
            }
            var mesh=new MeshGeometry3D{Positions=pt,TriangleIndices=ix,Normals=normals};mesh.Freeze();
            var mat=new MaterialGroup();mat.Children.Add(new DiffuseMaterial(Original(group.Key)));
            mat.Children.Add(new SpecularMaterial(Original("#222932"),33));mat.Freeze();
            var model=new GeometryModel3D(mesh,mat);model.Freeze();root.Children.Add(model);keys.Add(mesh,entries);
        }
        if(Count==0){xMin=yMin=zMin=0;xMax=yMax=zMax=1;}
        Update();scale.InvalidateVisual();
    }
}

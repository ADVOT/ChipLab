using System.Buffers.Binary;
using System.Text.Json;
using System.Windows.Media.Media3D;
using System.Windows.Media.Animation;

namespace ChipLab.Desktop;

public enum Area { Board, Cpu, Cache, Ram, Time }

// Read the uncompressed Blender scene directly. Coordinates remain in the
// author's Y-up world. Labels, hit tests and signal overlays share this camera.
sealed class Board3D
{
    public readonly Viewport3D View=new(){IsHitTestVisible=false,ClipToBounds=true};
    readonly Model3DGroup scene=new();
    readonly Dictionary<string,Model3DGroup> pieces=[];
    readonly Dictionary<MeshGeometry3D,string> names=[];
    readonly OrthographicCamera camera=new(){NearPlaneDistance=.1,FarPlaneDistance=160};
    readonly TranslateTransform3D lid=new();
    readonly Dictionary<Area,(double Yaw,double Pitch,double Zoom,bool Lid)> cameras=[];
    readonly ImageBrush silicon=new(){Stretch=Stretch.Fill};
    GeometryModel3D? dieMesh;
    MeshGeometry3D? plate;
    void DisplayDie(){
        if(dieMesh!=null)scene.Children.Remove(dieMesh);
        if(plate!=null)names.Remove(plate);
        dieMesh=null;plate=null;
        if(Area is not (Area.Cpu or Area.Cache)||silicon.ImageSource==null)return;
        double x=Area==Area.Cpu?-3.73:0,y=Area==Area.Cpu?.638:.633;
        double a=(Area==Area.Cpu?1.144:1.00);
        double ratio=silicon.ImageSource.Height/silicon.ImageSource.Width;
        double dx=a/Math.Max(1,ratio),dz=dx*ratio;
        plate=new(){
            Positions=new Point3DCollection([new(x-dx,y,-dz),new(x+dx,y,-dz),new(x+dx,y,dz),new(x-dx,y,dz)]),
            TextureCoordinates=new PointCollection([new(0,0),new(1,0),new(1,1),new(0,1)]),
            TriangleIndices=new Int32Collection([0,2,1,0,3,2])
        };
        plate.Freeze();names[plate]=Area==Area.Cpu?"CPU_Die":"CACHE_Die";
        var mat=new MaterialGroup();
        mat.Children.Add(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(5,10,11))));
        mat.Children.Add(new EmissiveMaterial(silicon));
        dieMesh=new(plate,mat){BackMaterial=new DiffuseMaterial(Original("#273635"))};
        if(Area==Area.Cache)dieMesh.Transform=lid;
        if(Area==Area.Cpu||LidRaised)scene.Children.Add(dieMesh);
    }
    public void Silicon(BitmapSource? image){
        bool change=dieMesh==null||image==null||silicon.ImageSource==null||silicon.ImageSource.Width!=image.Width||silicon.ImageSource.Height!=image.Height;
        silicon.ImageSource=image;
        if(change)DisplayDie();
    }
    Point3D target;
    Vector3D right,up;
    double yaw,pitch,width;
    public bool LidRaised{get;private set;}
    public bool FacesUp=>pitch>.13;
    public double LidY=>.951+lid.OffsetY;
    public event Action? Motion;
    public double Magnification{get;private set;}=1;
    public Area Area{get;private set;}
    // Only frozen geometry crosses dispatchers. Viewport, material overrides,
    // selection, the die, camera and animated lid remain local to each page.
    internal sealed record Kit(Dictionary<string,Model3DGroup> Groups,Dictionary<MeshGeometry3D,string> Names);
    internal static Kit ReadKit(){
        var file=Path.Combine(App.ModelFolder,"board.glb");
        var pieces=new Dictionary<string,Model3DGroup>();
        var names=new Dictionary<MeshGeometry3D,string>();
        var bytes=File.ReadAllBytes(file);
        if(BitConverter.ToUInt32(bytes,0)!=0x46546c67||BitConverter.ToUInt32(bytes,4)!=2)throw new InvalidDataException("GLB 2.0 格式不符");
        int n=BitConverter.ToInt32(bytes,12);
        using var json=JsonDocument.Parse(bytes.AsMemory(20,n));
        var doc=json.RootElement;int blob=28+n;
        var nodes=doc.GetProperty("nodes");var meshes=doc.GetProperty("meshes");
        var mats=new List<Material>();
        foreach(var mat in doc.GetProperty("materials").EnumerateArray()){
            var p=mat.GetProperty("pbrMetallicRoughness");
            var col=p.GetProperty("baseColorFactor");
            var baseColor=Color.FromScRgb(1,col[0].GetSingle(),col[1].GetSingle(),col[2].GetSingle());
            double metallic=p.TryGetProperty("metallicFactor",out var m)?m.GetDouble():1;
            double rough=p.TryGetProperty("roughnessFactor",out var r)?r.GetDouble():1;
            byte channel=(byte)(9+112*metallic*(1-rough));
            var material=new MaterialGroup();
            material.Children.Add(new DiffuseMaterial(new SolidColorBrush(baseColor)));
            material.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(channel,channel,channel)),8+72*(1-rough)));
            if(mat.GetProperty("name").GetString()=="LED")material.Children.Add(new EmissiveMaterial(new SolidColorBrush(Color.FromRgb(56,184,148))));
            material.Freeze();mats.Add(material);
        }
        (int offset,int count,int stride,int type) Read(int index,int size){
            var a=doc.GetProperty("accessors")[index];var v=doc.GetProperty("bufferViews")[a.GetProperty("bufferView").GetInt32()];
            int offset=blob+(v.TryGetProperty("byteOffset",out var o)?o.GetInt32():0)+(a.TryGetProperty("byteOffset",out var ao)?ao.GetInt32():0);
            int type=a.GetProperty("componentType").GetInt32();
            int stride=v.TryGetProperty("byteStride",out var s)?s.GetInt32():(type==5123?2:4)*size;
            return (offset,a.GetProperty("count").GetInt32(),stride,type);
        }
        Point3D V(int address)=>new(BitConverter.ToSingle(bytes,address),BitConverter.ToSingle(bytes,address+4),BitConverter.ToSingle(bytes,address+8));
        foreach(var id in doc.GetProperty("scenes")[0].GetProperty("nodes").EnumerateArray()){
            var node=nodes[id.GetInt32()];
            var group=new Model3DGroup();
            foreach(var index in node.GetProperty("children").EnumerateArray()){
                var child=nodes[index.GetInt32()];
                // The original Blender placeholder blocks are omitted. The live
                // ASIC view is the only source for a die overlay.
                if(child.GetProperty("name").GetString() is "CPU_Logic" or "CPU_Gates" or "CPU_Edge")continue;
                foreach(var part in meshes[child.GetProperty("mesh").GetInt32()].GetProperty("primitives").EnumerateArray()){
                    var a=part.GetProperty("attributes");
                    var pos=Read(a.GetProperty("POSITION").GetInt32(),3);var nor=Read(a.GetProperty("NORMAL").GetInt32(),3);
                    var ind=Read(part.GetProperty("indices").GetInt32(),1);
                    var positions=new Point3DCollection(pos.count);var normals=new Vector3DCollection(nor.count);var indices=new Int32Collection(ind.count);
                    for(int i=0;i<pos.count;i++){positions.Add(V(pos.offset+i*pos.stride));normals.Add((Vector3D)V(nor.offset+i*nor.stride));}
                    for(int i=0;i<ind.count;i++){
                        int start=ind.offset+i*ind.stride;
                        indices.Add(ind.type==5123?BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(start,2)):BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(start,4)));
                    }
                    var mesh=new MeshGeometry3D{Positions=positions,Normals=normals,TriangleIndices=indices};mesh.Freeze();
                    names[mesh]=child.GetProperty("name").GetString()!;
                    var mat=mats[part.GetProperty("material").GetInt32()];
                    var model=new GeometryModel3D(mesh,mat){BackMaterial=mat};
                    model.Freeze();group.Children.Add(model);
                }
            }
            var name=node.GetProperty("name").GetString()!;
            group.Freeze();
            pieces[name]=group;
        }
        return new(pieces,names);
    }
    public Board3D(Kit source){
        foreach(var (mesh,name) in source.Names)names.Add(mesh,name);
        foreach(var (name,group) in source.Groups){
            if(name!="LID"){pieces[name]=group;continue;}
            var moving=new Model3DGroup{Transform=lid};
            moving.Children.Add(group);
            pieces.Add(name,moving);
        }
        lid.Changed+=(_,_)=>Motion?.Invoke();
        View.Camera=camera;
        View.Children.Add(new ModelVisual3D{Content=scene});
        View.SizeChanged+=(_,_)=>{Update();Motion?.Invoke();};
        Show(Area.Board);
    }
    public void Show(Area area){
        if(width>0)cameras[Area]=(yaw,pitch,Magnification,LidRaised);
        Area=area;scene.Children.Clear();
        scene.Children.Add(new AmbientLight(Color.FromRgb(113,130,149)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(154,153,147),new Vector3D(.58,-1,-.55)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(58,79,94),new Vector3D(-.42,-.35,.9)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(37,46,53),new Vector3D(-.9,-.12,-.2)));
        foreach(var (k,p) in pieces){
            if(area==Area.Board||area==Area.Cpu&&(k=="CPU"||k=="LID")||area==Area.Cache&&k=="CACHE"||area==Area.Ram&&k.StartsWith("DIMM"))scene.Children.Add(p);
        }
        if(cameras.TryGetValue(area,out var c)){
            yaw=c.Yaw;pitch=c.Pitch;Magnification=c.Zoom;SetLid(c.Lid,false);
        }else{SetLid(false,false);Fit();}
        DisplayDie();
    }
    public void Fit(){
        Magnification=1;
        yaw=Area==Area.Board?-.29:Area==Area.Cache?-.46:-.61;
        pitch=Area==Area.Board?.84:.76;Update();
    }
    public void Rotate(Vector distance){
        yaw+=distance.X*.008;pitch=Math.Clamp(pitch+distance.Y*.007,-1.53,1.53);
        Update();
    }
    public void Zoom(double delta){
        Magnification=Math.Clamp(Magnification*Math.Pow(1.13,delta),.64,4.5);Update();
    }
    public void SetLid(bool raised,bool animate=true){
        LidRaised=raised;
        if(Area==Area.Cache&&dieMesh!=null){
            if(raised&&!scene.Children.Contains(dieMesh))scene.Children.Add(dieMesh);
            if(!raised)scene.Children.Remove(dieMesh);
        }
        double old=lid.OffsetY;
        lid.BeginAnimation(TranslateTransform3D.OffsetYProperty,null);
        lid.OffsetY=raised?1.72:0;
        if(animate&&!App.Testing&&SystemParameters.ClientAreaAnimation)
            lid.BeginAnimation(TranslateTransform3D.OffsetYProperty,new DoubleAnimation(old,lid.OffsetY,TimeSpan.FromMilliseconds(340)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseInOut}});
        Update();
    }
    void Update(){
        double ratio=View.ActualWidth/Math.Max(1,View.ActualHeight);
        target=Area switch{Area.Cpu=>new(-3.73,LidRaised?1.38:.66,0),Area.Cache=>new(0,LidRaised?1.27:.48,0),Area.Ram=>new(3.72,1,0),_=>new(0,.44,0)};
        width=(Area==Area.Board?Math.Max(14.8,ratio*9.55):Area==Area.Ram?Math.Max(6.25,5.1*ratio):Math.Max(5.88,ratio*(LidRaised?6.6:5.4)))/Magnification;
        var outward=new Vector3D(Math.Sin(yaw)*Math.Cos(pitch),Math.Sin(pitch),Math.Cos(yaw)*Math.Cos(pitch));
        right=Vector3D.CrossProduct(new(0,1,0),outward);right.Normalize();
        up=Vector3D.CrossProduct(outward,right);up.Normalize();
        camera.LookDirection=-outward;camera.UpDirection=up;camera.Position=target+outward*58;camera.Width=width;
    }
    public Point Project(double x,double y,double z){
        Vector3D d=new Point3D(x,y,z)-target;
        return new((.5+Vector3D.DotProduct(d,right)/width)*View.ActualWidth,View.ActualHeight/2-Vector3D.DotProduct(d,up)/width*View.ActualWidth);
    }
    public string Pick(Point pt){
        string picked="";double nearest=double.PositiveInfinity;
        VisualTreeHelper.HitTest(View,null,r=>{
            if(r is RayMeshGeometry3DHitTestResult hit&&hit.DistanceToRayOrigin<nearest&&names.TryGetValue(hit.MeshHit,out string? name)){
                nearest=hit.DistanceToRayOrigin;picked=name;
            }
            return HitTestResultBehavior.Continue;
        },new PointHitTestParameters(pt));return picked;
    }
}

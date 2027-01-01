using System.Windows.Media.Media3D;
using ChipLab.Silicon;

namespace ChipLab.Desktop;

// All input geometry is in nm. WPF world coordinates are in mm.
// Distinct vertices for adjacent planes preserve the metal edges.
sealed class CarrierMesh
{
    readonly MeshGeometry3D mesh=new();
    static Point3D Metric(double x,double y,double z)=>new(x/1e6,y/1e6,z/1e6);
    public static Point3D PointAt(int[] q,double height)=>Metric(q[0],q[1],height);

    void Indices(int a,int b,int c,int d){
        var list=mesh.TriangleIndices;
        list.Add(a);list.Add(b);list.Add(c);
        list.Add(a);list.Add(c);list.Add(d);
    }
    void Face(Point3D a,Point3D b,Point3D c,Point3D d){
        int i=mesh.Positions.Count;
        mesh.Positions.Add(a);mesh.Positions.Add(b);mesh.Positions.Add(c);mesh.Positions.Add(d);
        Indices(i,i+1,i+2,i+3);
    }
    public MeshGeometry3D Finish(){
        mesh.Freeze();return mesh;
    }
    public void Cuboid(double x,double y,double width,double height,double bottom,double top){
        double a=x-width/2,b=y-height/2,c=a+width,d=b+height;
        var p=Metric(a,b,bottom);var q=Metric(c,b,bottom);var r=Metric(c,d,bottom);var s=Metric(a,d,bottom);
        var u=Metric(a,b,top);var v=Metric(c,b,top);var w=Metric(c,d,top);var z=Metric(a,d,top);
        Face(u,v,w,z);Face(s,r,q,p);
        Face(p,q,v,u);Face(q,r,w,v);Face(r,s,z,w);Face(s,p,u,z);
    }
    public void Post(double x,double y,double diameter,double bottom,double top,int sides=24){
        double r=diameter/2;
        int start=mesh.Positions.Count;
        for(int j=0;j<sides;j++){
            var (s,c)=Math.SinCos(Math.Tau*j/sides);
            mesh.Positions.Add(Metric(x+c*r,y+s*r,bottom));
            mesh.Positions.Add(Metric(x+c*r,y+s*r,top));
        }
        for(int j=0;j<sides;j++){
            int a=start+2*j,b=start+2*((j+1)%sides);
            Indices(a,b,b+1,a+1);
        }
        for(int i=0;i<2;i++){
            int mid=mesh.Positions.Count;
            mesh.Positions.Add(Metric(x,y,i==0?bottom:top));
            for(int j=0;j<sides;j++)mesh.Positions.Add(mesh.Positions[start+2*j+i]);
            var t=mesh.TriangleIndices;
            for(int j=0;j<sides;j++){
                int a=mid+1+j,b=mid+1+(j+1)%sides;
                t.Add(mid);t.Add(i==0?b:a);t.Add(i==0?a:b);
            }
        }
    }
    // The path uses flush ends and mitred joins, matching GDS PATH type 0.
    void Trace(CarrierStack size,CarrierBranch branch){
        var xy=branch.Path;
        Vector Orthogonal(int i){
            int n=Math.Clamp(i,1,xy.Length-1);
            var v=new Vector(xy[n-1][1]-xy[n][1],xy[n][0]-xy[n-1][0]);v.Normalize();return v;
        }
        var profile=new Point3D[4];
        for(int j=0;j<xy.Length;j++){
            var normal=Orthogonal(j);var next=Orthogonal(j+1);
            var offset=(normal+next)*(size.Trace*.5/(1+normal*next));
            double x=xy[j][0],y=xy[j][1];
            var a=Metric(x-offset.X,y-offset.Y,0);var b=Metric(x+offset.X,y+offset.Y,0);
            var c=Metric(x+offset.X,y+offset.Y,-size.LineHeight);var d=Metric(x-offset.X,y-offset.Y,-size.LineHeight);
            if(j>0){
                Face(profile[0],a,b,profile[1]);Face(profile[2],c,d,profile[3]);
                Face(profile[1],b,c,profile[2]);Face(profile[3],d,a,profile[0]);
            }
            profile[0]=a;profile[1]=b;profile[2]=c;profile[3]=d;
        }
    }
    // A circular wire on the exported centreline. Its cross-section remains
    // perpendicular to the local tangent, including at the vertical heel.
    void Bond(Carrier model,CarrierBranch branch){
        var points=branch.Curve(model.Profile).Select(p=>Metric(p.X,p.Y,p.Z)).ToArray();
        var lateral=branch.Vertical?new Vector3D(1,0,0):new Vector3D(0,1,0);
        const int sides=8;
        double radius=model.Size.Wire/2e6;
        for(int i=0;i<points.Length;i++){
            var tangent=points[Math.Min(i+1,points.Length-1)]-points[Math.Max(0,i-1)];
            tangent.Normalize();var axis=Vector3D.CrossProduct(tangent,lateral);
            int start=mesh.Positions.Count;
            for(int j=0;j<sides;j++){
                var (s,c)=Math.SinCos(Math.Tau*j/sides);
                mesh.Positions.Add(points[i]+radius*(lateral*c+axis*s));
            }
            if(i==0)continue;
            for(int j=0;j<sides;j++){
                int a=start+j,b=start+(j+1)%sides;Indices(a-sides,b-sides,b,a);
            }
        }
    }
    public static MeshGeometry3D Net(Carrier model,CarrierBranch branch){
        var g=new CarrierMesh();var a=model.Size;
        int top=a.Die+a.Attach;
        void Block(int[] p,int width,int length,int min,int max){
            g.Cuboid(p[0],p[1],branch.Vertical?width:length,branch.Vertical?length:width,min,max);
        }
        var land=branch.Land;var ball=branch.Source;
        g.Post(land[0],land[1],a.Land,-a.Carrier-2*a.LineHeight,-a.Carrier-a.LineHeight);
        g.Post(land[0],land[1],a.Via,-a.Carrier-a.LineHeight,-a.LineHeight,16);
        g.Trace(a,branch);
        Block(land,a.UpperPad,a.UpperPad,-a.LineHeight,0);
        Block(branch.Finger,a.FingerW,a.FingerL,-a.LineHeight,0);
        Block(branch.Finger,a.StitchW,a.StitchL,0,a.Wire/2);
        g.Post(ball[0],ball[1],a.Ball,top,top+a.Wire,16);
        g.Bond(model,branch);
        return g.Finish();
    }
    public static MeshGeometry3D Picture(double side,double height){
        var m=new CarrierMesh();double v=side*.5;
        m.Face(Metric(-v,-v,height),Metric(v,-v,height),Metric(v,v,height),Metric(-v,v,height));
        m.mesh.TextureCoordinates=new PointCollection([new(0,1),new(1,1),new(1,0),new(0,0)]);
        return m.Finish();
    }
}

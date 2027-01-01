using ChipLab.Silicon;

namespace ChipLab.Desktop;

// Only the translation and the field of view may change during a trip.
// Capture in layout coordinates, not DIPs: the device remains the same
// after a DPI change, an oblique rotation or a resize.
readonly record struct GatePose(double X,double Y,double Z,double Span)
{
    internal static GatePose Read(DieCamera a)=>new(a.X,a.Y,a.Z,a.Span);
    internal void Apply(DieCamera a){
        (a.X,a.Y,a.Z,a.Span)=(X,Y,Z,Span);
        a.Limit();
    }
    internal static GatePose Tween(GatePose a,GatePose b,double t){
        if(t<=0||a==b)return a;
        if(t>=1)return b;
        t=t*t*(3-2*t);
        double size=a.Span==b.Span?a.Span:Math.Exp(Math.Log(a.Span)+(Math.Log(b.Span)-Math.Log(a.Span))*t);
        // Interpolate the projected offsets, keeping a very small feature
        // visible at departure and arrival even across several zoom levels.
        double u=Math.Abs(b.Span-a.Span)<=a.Span*1e-8?t:(size-a.Span)/(b.Span-a.Span);
        return new(a.X+(b.X-a.X)*u,a.Y+(b.Y-a.Y)*u,a.Z+(b.Z-a.Z)*u,size);
    }
}

enum JourneyKind { Hold, Pan, Overview }
readonly record struct GateJourney(GatePose Start,GatePose Both,GatePose End,JourneyKind Kind)
{
    internal const int Preview=308,Pause=245,Fade=490;
    internal int Leg=>Kind switch{
        JourneyKind.Hold=>0,JourneyKind.Pan=>202,
        _=>(int)Math.Clamp(202+Math.Log2(Math.Max(1,Both.Span/Start.Span))*39,232,492)
    };
    internal int Land=>Preview+(Kind==JourneyKind.Overview?Leg*2+Pause:Leg);
    internal GatePose At(double ms){
        double d=ms-Preview;
        if(d<=0)return Start;
        if(ms>=Land)return End;
        if(Kind!=JourneyKind.Overview)return GatePose.Tween(Start,End,d/Leg);
        if(d<Leg)return GatePose.Tween(Start,Both,d/Leg);
        return GatePose.Tween(Both,End,(d-Leg-Pause)/Leg);
    }
    internal static NmRect Union(NmRect a,NmRect b)=>new(Math.Min(a.Left,b.Left),Math.Min(a.Bottom,b.Bottom),
        Math.Max(a.Right,b.Right),Math.Max(a.Top,b.Top));

    internal static Rect Box(DieCamera camera,NmRect b,double z){
        var r=new Rect(camera.Project(b.Left,b.Bottom,z),camera.Project(b.Right,b.Top,z));
        r.Union(camera.Project(b.Left,b.Top,z));r.Union(camera.Project(b.Right,b.Bottom,z));
        return r;
    }
    internal static GatePose Fit(DieCamera a,NmRect b,double z,double factor){
        var lens=new DieCamera(a.Die){Field=a.Field,Extent=a.Extent,Gain=a.Gain,Yaw=a.Yaw,Pitch=a.Pitch};
        lens.Frame(b,z,factor);
        return GatePose.Read(lens);
    }
    internal static GateJourney Plan(DieCamera a,NmRect old,NmRect next,double z,bool fixedView){
        var start=GatePose.Read(a);
        var safe=a.Field;
        safe.Inflate(-Math.Min(26,safe.Width*.08),-Math.Min(26,safe.Height*.14));
        Rect from=Box(a,old,z),to=Box(a,next,z);
        if(fixedView||safe.Contains(to)&&safe.Contains(from))return new(start,start,start,JourneyKind.Hold);
        var both=Rect.Union(from,to);
        if(both.Width<=safe.Width&&both.Height<=safe.Height){
            // Minimum translation keeping the origin inside the inner frame.
            double moveX=Math.Clamp(0,safe.Left-both.Left,safe.Right-both.Right);
            double moveY=Math.Clamp(0,safe.Top-both.Top,safe.Bottom-both.Bottom);
            var center=a.At(a.Center-new Vector(moveX,moveY),a.Z);
            var shift=start with{X=center.X,Y=center.Y};
            return new(start,shift,shift,JourneyKind.Pan);
        }
        var span=Union(old,next);
        // Pull back to the real envelope, pause with both gates visible and
        // return to precisely the user's initial magnification and attitude.
        var wide=Fit(a,span.Expand(95),z,1.21);
        wide=wide with{Span=Math.Max(start.Span,wide.Span)};
        var end=new GatePose(next.X,next.Y,z,start.Span);
        return new(start,wide,end,JourneyKind.Overview);
    }
}

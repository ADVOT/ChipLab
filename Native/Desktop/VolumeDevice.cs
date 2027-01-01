using ChipLab.Silicon;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
namespace ChipLab.Desktop;

[StructLayout(LayoutKind.Sequential)]
internal readonly struct GpuPrism
{
    public readonly float X0,Y0,Z0,X1,Y1,Z1;
    public readonly uint Material;
    public GpuPrism(NmRect rect,double z0,double z1,uint color){
        X0=rect.Left;Y0=rect.Bottom;X1=rect.Right;Y1=rect.Top;Z0=(float)z0;Z1=(float)z1;Material=color;
    }
}
internal sealed class VolumeDevice:SafeHandleZeroOrMinusOneIsInvalid
{
    const string Library="ChipLab.Volume.dll";
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr clv_create(int soft,[Out,MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.U2)]char[] name,int size,[Out]byte[] err);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr clv_create_named([MarshalAs(UnmanagedType.LPWStr)]string adapter,
        [Out,MarshalAs(UnmanagedType.LPArray,ArraySubType=UnmanagedType.U2)]char[] name,int size,[Out]byte[] err);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern int clv_low_memory(VolumeDevice device);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern int clv_render2(VolumeDevice device,int w,int h,[In]GpuPrism[]? boxes,int count,[In]float[] uniform,
        [In]int[]? texture,int tw,int th,nint back,int stride,[Out]byte[] error);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern int clv_pick(VolumeDevice device,int x,int y);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern void clv_times(VolumeDevice device,[Out]long[] elapsed);
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern int clv_read_ids(VolumeDevice device,int w,int h,[Out]int[] ids,int capacity);
    internal int[] InspectIds(int w,int h){
        var ids=new int[checked(w*h)];
        if(clv_read_ids(this,w,h,ids,ids.Length)!=1)throw new InvalidDataException("读取三维拾取编号失败");
        return ids;
    }
    internal double[] LastTimings(){
        long[] ns=new long[3];clv_times(this,ns);
        return ns.Select(t=>1000d*t/System.Diagnostics.Stopwatch.Frequency).ToArray();
    }
    [DllImport(Library,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl)]
    static extern void clv_destroy(IntPtr device);
    public readonly string Adapter;
    public readonly bool Limited;
    WriteableBitmap? image,spare,motionBack;
    internal bool AvoidedBusyBuffer{get;private set;}
    internal double AcquireMs{get;private set;}
    internal double PresentMs{get;private set;}
    byte[] error=new byte[1024];
    int[]? buffer;
    BitmapSource? uploaded;
    string Error=>Encoding.UTF8.GetString(error).TrimEnd('\0');
    public VolumeDevice(bool software=false):base(true){
        if(Marshal.SizeOf<GpuPrism>()!=28)throw new InvalidDataException("GPU instance buffer");
        var name=new char[180];
        // An explicitly named adapter is only for independent observations.
        // The interactive desktop keeps the established selection policy.
        var inspect=App.TestName=="--observe-journey"||App.TestName=="--capture-focus"&&App.TestArgs.Contains("optics");
        var target=inspect?App.TestArgs.FirstOrDefault(v=>v.StartsWith("adapter=",StringComparison.Ordinal)):null;
        SetHandle(!software&&target!=null?clv_create_named(target[8..],name,name.Length,error):
            clv_create(software?1:0,name,name.Length,error));
        if(IsInvalid)throw new InvalidOperationException(Error);
        Adapter=new string(name).TrimEnd('\0');
        Limited=clv_low_memory(this)!=0;
    }
    public BitmapSource Render(int w,int h,float[] view,GpuPrism[]? instances,int n,BitmapSource? picture){
        if(view.Length!=28||n<0||n>(instances?.Length??0))throw new InvalidDataException("3D 数组越界");
        int[]? push=null;int pw=0,ph=0;
        if(picture!=null&&uploaded!=picture){
            pw=picture.PixelWidth;ph=picture.PixelHeight;
            int len=checked(pw*ph);if(buffer==null||buffer.Length<len)buffer=new int[len];
            picture.CopyPixels(buffer,pw*4,0);push=buffer;
        }
        long start=System.Diagnostics.Stopwatch.GetTimestamp();
        if(image==null||image.PixelWidth!=w||image.PixelHeight!=h){
            if(spare!=null&&spare.PixelWidth==w&&spare.PixelHeight==h)(image,spare)=(spare,image);
            else{
                // Reuse the two fixed-size WPF back buffers during a drag.
                // Pixel size must match exactly for presentation and picking.
                spare=image!=null&&w*h+image.PixelWidth*image.PixelHeight<=6_000_000&&
                    Math.Abs(image.PixelWidth*h-image.PixelHeight*w)<=Math.Max(w,image.PixelWidth)*2?image:null;
                image=new WriteableBitmap(w,h,96,96,PixelFormats.Bgra32,null);
            }
        }
        // WPF can still be reading the previous back buffer when the next
        // pose is ready. Never wait on that surface during a view change
        // or move. Reuse a size match or draw into a fresh surface.
        AvoidedBusyBuffer=false;
        if(!image.TryLock(new Duration(TimeSpan.Zero))){
            AvoidedBusyBuffer=true;
            var held=image;
            if(motionBack is {} next&&next.PixelWidth==w&&next.PixelHeight==h&&
                next.TryLock(new Duration(TimeSpan.Zero)))image=next;
            else{
                image=new WriteableBitmap(w,h,96,96,PixelFormats.Bgra32,null);
                image.Lock();
            }
            motionBack=w*h<=1_750_000?held:null;
        }
        AcquireMs=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long present=0;
        try{
            if(clv_render2(this,w,h,instances,n,view,push,pw,ph,image.BackBuffer,image.BackBufferStride,error)!=0)
                throw new InvalidOperationException(Error);
            present=System.Diagnostics.Stopwatch.GetTimestamp();
            image.AddDirtyRect(new Int32Rect(0,0,w,h));if(picture!=null)uploaded=picture;
        }finally{image.Unlock();}
        PresentMs=System.Diagnostics.Stopwatch.GetElapsedTime(present).TotalMilliseconds;
        return image;
    }
    public int Probe(int x,int y)=>clv_pick(this,x,y);
    protected override bool ReleaseHandle(){clv_destroy(handle);return true;}
}

internal sealed class DieCamera
{
    public readonly Die Die;
    public Rect Field=new(0,0,600,380);
    public double X,Y,Z,Yaw=-16,Pitch=41,Gain=1;
    // Horizontal span divided by the shorter side. Set in nm, independent of the viewport.
    public double Span;
    public double Px=>Math.Min(Field.Width,Field.Height)/Span;
    public double CS=>Math.Cos(Yaw*Math.PI/180);
    public double SN=>Math.Sin(Yaw*Math.PI/180);
    public double Tilt=>Math.Cos(Pitch*Math.PI/180);
    public double Lift=>Math.Sin(Pitch*Math.PI/180);
    public Point Center=>new(Field.X+Field.Width*.5,Field.Y+Field.Height*.5);
    public NmRect Extent;
    public double MaxSpan=>Math.Max(Extent.Width,Extent.Height)*3d;
    public DieCamera(Die d){Die=d;Extent=new(0,0,d.Width,d.Height);All();}
    public void All(){
        X=Extent.X;Y=Extent.Y;Z=0;Yaw=-12;Pitch=35;Gain=1;
        double w=Extent.Width*Math.Abs(CS)+Extent.Height*Math.Abs(SN);
        double h=(Extent.Width*Math.Abs(SN)+Extent.Height*Math.Abs(CS))*Tilt+8050;
        Span=Math.Max(w/Field.Width,h/Field.Height)*Math.Min(Field.Width,Field.Height)*1.12;
    }
    public void Frame(NmRect b,double z=0,double amount=1.33){
        X=b.X;Y=b.Y;Z=z;
        double w=Math.Abs(CS)*b.Width+Math.Abs(SN)*b.Height;
        double h=(Math.Abs(SN)*b.Width+Math.Abs(CS)*b.Height)*Tilt+Math.Min(b.Height,1200)*Lift;
        Span=Math.Clamp(Math.Max(w/Field.Width,h/Field.Height)*Math.Min(Field.Width,Field.Height)*amount,300,MaxSpan);
    }
    public Point Project(double x,double y,double z){
        double a=x-X,b=y-Y;
        return Center+new Vector((CS*a+SN*b)*Px,-((-SN*a+CS*b)*Tilt+(z-Z)*Gain*Lift)*Px);
    }
    public Point At(Point pt,double z=0){
        var v=pt-Center;
        double a=v.X/Px,b=(-v.Y/Px-(z-Z)*Gain*Lift)/Tilt;
        return new(X+CS*a-SN*b,Y+SN*a+CS*b);
    }
    public void Limit(){
        X=Math.Clamp(X,Extent.Left,Extent.Right);Y=Math.Clamp(Y,Extent.Bottom,Extent.Top);
        Span=Math.Clamp(Span,30,MaxSpan);
    }
    public void Shift(Vector screen){
        var p=At(Center-screen,Z);X=p.X;Y=p.Y;Limit();
    }
    public void Scroll(Point pt,double delta,double anchorZ){
        var a=At(pt,anchorZ);
        Span=Math.Clamp(Span*Math.Pow(1.295,-delta),30,MaxSpan);
        var b=At(pt,anchorZ);X+=a.X-b.X;Y+=a.Y-b.Y;Limit();
    }
    public void Orbit(Vector screen){
        Yaw=(Yaw+screen.X*.30)%360;Pitch=Math.Clamp(Pitch+screen.Y*.25,0,86);
    }
    public NmRect Window(double bottom,double top){
        double ax=Field.Width/(2*Px),ay=Field.Height/(2*Px* Tilt);
        double dx=Math.Abs(CS)*ax+Math.Abs(SN)*ay,dy=Math.Abs(SN)*ax+Math.Abs(CS)*ay;
        var p=At(Center,bottom);var q=At(Center,top);
        return new((int)Math.Floor(Math.Min(p.X,q.X)-dx),(int)Math.Floor(Math.Min(p.Y,q.Y)-dy),
                   (int)Math.Ceiling(Math.Max(p.X,q.X)+dx),(int)Math.Ceiling(Math.Max(p.Y,q.Y)+dy));
    }
    public float[] FrameData(Projection image,double bottom,double top){
        double depth=(Field.Height/Px*Lift+2*Math.Max(Math.Abs(top-Z),Math.Abs(bottom-Z))*Gain)/Tilt+512;
        return [(float)X,(float)Y,(float)Z,(float)Gain,
            (float)CS,(float)SN,0,(float)(2*Px/Field.Width),
            (float)(-SN*Tilt),(float)(CS*Tilt),(float)Lift,(float)(2*Px/Field.Height),
            (float)(SN*Lift),(float)(-CS*Lift),(float)Tilt,(float)(.98/depth),
            (float)image.Left,(float)image.Top,(float)(image.PixelsPerNm/image.Width),(float)(image.PixelsPerNm/image.Height),
            (float)(1/Px),1.08f,0,0,
            0,0,0,0];
    }
}

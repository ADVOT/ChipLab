using System.Diagnostics;
using System.IO.MemoryMappedFiles;

namespace ChipLab.Desktop;

// Optional output of the off-screen verification client only. A monitor that
// stops presenting can leave PrintWindow permanently white. In that case read
// the real, fully laid-out WPF visual tree, including the native D3D image.
// Two buffers keep a complete frame available during the next render. The
// receiver is read-only and checks the PID, sequence and two QPC stamps.
internal sealed class ObserverSurface:IDisposable
{
    readonly FrameworkElement visual;
    readonly MemoryMappedFile memory;
    readonly MemoryMappedViewAccessor writer;
    readonly RenderTargetBitmap bitmap;
    readonly Sketch scene;
    bool requested,busy,disposed;
    readonly int bytes,pitch;
    readonly Int32Rect area;
    long seq;
    public object Description{get;}
    public static ObserverSurface? Create(FrameworkElement root,Sketch scene)=>
        App.Observation!=null&&App.TestArgs.Contains("visual")?new ObserverSurface(root,scene):null;
    ObserverSurface(FrameworkElement root,Sketch canvas){
        visual=root;scene=canvas;var dpi=VisualTreeHelper.GetDpi(root);
        int w=(int)Math.Round(root.ActualWidth*dpi.DpiScaleX),h=(int)Math.Round(root.ActualHeight*dpi.DpiScaleY);
        area=new(0,0,w,h);pitch=checked(4*w);bytes=checked(pitch*h);
        string id=@"Local\ChipLab.View."+Environment.ProcessId+"."+Guid.NewGuid().ToString("N");
        Description=new{kind="VisualTree",map=id,width=w,height=h};
        bitmap=new(w,h,96*dpi.DpiScaleX,96*dpi.DpiScaleY,PixelFormats.Pbgra32);
        memory=MemoryMappedFile.CreateNew(id,64L+2*bytes,MemoryMappedFileAccess.ReadWrite);
        writer=memory.CreateViewAccessor(0,64L+2*bytes,MemoryMappedFileAccess.ReadWrite);
        scene.FrameSubmitted+=QueueFrame;QueueFrame();
    }
    void QueueFrame(){
        if(busy||requested||disposed)return;
        requested=true;
        visual.Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(Render));
    }
    void Render(){
        if(disposed)return;
        busy=true;requested=false;
        long begin=Stopwatch.GetTimestamp();
        long n=++seq;int slot=(int)(n&1);
        visual.UpdateLayout();
        bitmap.Clear();bitmap.Render(visual);
        var address=writer.SafeMemoryMappedViewHandle.DangerousGetHandle()+(int)writer.PointerOffset;
        bitmap.CopyPixels(area,address+64+bytes*slot,bytes,pitch);
        writer.Write(8+slot*16,begin);
        writer.Write(16+slot*16,Stopwatch.GetTimestamp());
        Thread.MemoryBarrier();writer.Write(0,n);busy=false;
    }
    public void Dispose(){
        scene.FrameSubmitted-=QueueFrame;disposed=true;
        writer.Dispose();memory.Dispose();
    }
}

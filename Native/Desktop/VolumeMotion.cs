using ChipLab.Silicon;
using System.Diagnostics;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    sealed partial class VolumeScene
    {
        public Action? RequestFrame;
        public bool Refining{get;private set;}
        public bool Deferred=>RequestFrame!=null&&(!App.Testing||App.TestName=="--capture-flight");
        public Task? Loading{get;private set;}
        public bool Zooming=>zoomClock?.IsEnabled==true;
        readonly LinkedList<Lens> surfaces=new();
        string? failed;
        bool closed;
        static Lens Surface(Die d,Projection p,uint mask)=>Lens.PrepareSurface(d,p,mask)();
        static Projection WindowView(NmRect window){
            double edge=Math.Max(window.Width,window.Height);
            double scale=1536/edge;
            var part=window.Expand((int)(edge*.175));
            return new((int)Math.Ceiling(part.Width*scale),(int)Math.Ceiling(part.Height*scale),part.Left,part.Top,scale);
        }
        Lens? ReadySurface(NmRect window,uint mask){
            double scale=1536.0/Math.Max(window.Width,window.Height);
            foreach(var l in surfaces){
                if(l.Mask!=mask||!Includes(l.P.Bounds,window))continue;
                double ratio=scale/l.P.PixelsPerNm;
                if(ratio is >.48 and <1.68)return l;
            }
            return null;
        }
        void Keep(Lens item){
            surfaces.AddFirst(item);
            while(surfaces.Count>2)surfaces.RemoveLast();
        }
        uint SplitMask(int limit)=>Mask&Films.Main&((1u<<Math.Min(VisibleTop+1,limit))-1);
        // This plate belongs to one immutable die. It contains no signal,
        // stage, selection, pick IDs or sampled register values. Keep all real
        // routes above the split as separate solids and both XY markers live.
        sealed record TransitPlate(Projection P,uint Mask,BitmapSource Photo,double Ms,bool FromGdsFile){
            public int Split=>Mask==Lens.Submetal?16:14;
        }
        TransitPlate? transit;
        Task<TransitPlate?>? preparingTransit;
        uint requestedMask,unavailable;
        public bool Travelling;
        bool projectedTrip;
        public bool IsolateBit;
        public int ReadCell=-1,ReadNet=-1;
        // The verified, neutral surface file covers layers 0..15. An explicit
        // ceiling or a missing layer must use a separately rasterized mask.
        internal uint TravelMask=>Ceiling<0&&(Mask&Lens.Submetal)==Lens.Submetal&&M.D.Report.Transistors>=Lens.LargePlate
            ?Lens.Submetal:Mask&Films.Main&((1u<<Math.Min(14,Ceiling<0?14:Ceiling+1))-1);
        double TransitStart=>ReducedLight?22000:38000;
        void TakeTransit(){
            // A saturated software GPU can keep a dispatcher continuation
            // queued for several frames. Poll only a *completed* worker task.
            if(preparingTransit is not {IsCompleted:true} job)return;
            preparingTransit=null;
            if(!job.IsCompletedSuccessfully||job.Result==null){
                _=job.Exception;unavailable=requestedMask;return;
            }
            if(!closed&&job.Result.Mask==TravelMask)transit=job.Result;
        }
        internal static Lens ReadTransit(Die die,Projection view,uint mask,Func<Stream> open,Func<Lens> raster){
            if(mask==Lens.Submetal){
                try{
                    using var stream=open();
                    return Lens.FromPlate(die,view,mask,stream);
                }catch(Exception ex)when(ex is IOException or InvalidDataException or FormatException or UnauthorizedAccessException){
                    // Reject the entire file before using any of its pixels.
                }
            }
            return raster();
        }
        public void WarmTransit(){
            TakeTransit();
            uint mask=TravelMask;
            if(closed||!Deferred||mask==unavailable||mask==0||transit?.Mask==mask||preparingTransit!=null)return;
            try{
                long start=Stopwatch.GetTimestamp();
                // SpatialDirectory uses mutable stamps. Snapshot its lists on
                // this dispatcher, then rasterize only the read-only geometry.
                var die=M.D;
                var projection=Projection.All(die,1536);
                var source=Lens.PrepareSurface(die,projection,mask);
                requestedMask=mask;
                preparingTransit=Task.Run<TransitPlate?>(()=>{
                    // Lens.Plate's default miss path walks mutable spatial indexes.
                    // Decode just the checked file here. On a miss, use the snapshot.
                    var lens=ReadTransit(die,projection,mask,
                        ()=>File.OpenRead(Path.Combine(App.Evidence,die.Key+".optical-surface.gz")),source);
                    var image=Optics.Image(lens);
                    return new TransitPlate(lens.P,mask,image,Stopwatch.GetElapsedTime(start).TotalMilliseconds,lens.Precomputed);
                });
                ObserveWarmup(preparingTransit);
            }catch(Exception ex)when(ex is InvalidDataException or ArgumentException or InvalidOperationException){
                unavailable=mask; // optional mip failed; normal drawing remains authoritative
            }
        }
        void PrepareTile(NmRect window){
            Refining=false;
            projectedTrip=Travelling&&!Inspecting&&!Cutaway&&Section==0&&Camera.Span>=TransitStart&&
                transit!=null&&TravelMask==transit.Mask&&SplitMask(transit.Split)==transit.Mask;
            if(projectedTrip){Tier=0;return;}
            if(Tier!=1||!Deferred||!window.Expand(24000).Touches(dieBox))return;
            uint mask=SplitMask(12);
            if(mask==0||ReadySurface(window,mask)!=null||failed!=null)return;
            // During the transfer, use only a matching lower-detail exposure.
            // No stale frame or differently filtered film can be shown as a
            // substitute. A cold start with no compatible image is synchronous.
            if(overview==null||overview.Mask!=SplitMask(16))return;
            Tier=0;Refining=true;
            if(Loading is {IsCompleted:false})return;
            Loading=LoadAsync(WindowView(window),mask);
        }
        async Task LoadAsync(Projection view,uint mask){
            try{
                var load=Lens.PrepareSurface(M.D,view,mask);
                var image=await Task.Run(load);
                if(!closed)Keep(image);
            }catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or InvalidDataException){
                failed=ex.Message;
            }finally{
                if(!closed)RequestFrame?.Invoke();
            }
        }
        DispatcherTimer? zoomClock;
        double left,anchorZ;
        long step;
        Point anchor;
        public void Zoom(Point pt,double delta,double z){
            if(!Deferred||(!SystemParameters.ClientAreaAnimation&&!App.Testing)){
                Camera.Scroll(pt,delta,z);return;
            }
            if(zoomClock==null){
                zoomClock=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(13)};
                zoomClock.Tick+=(_,_)=>TickFlight();
            }
            // Retain the same plane within one wheel gesture. Previously the
            // anchor jumped between metal and polysilicon as auto-hiding ran.
            if(!Zooming||(pt-anchor).Length>5||Math.Sign(delta)!=Math.Sign(left)){
                left=0;anchor=pt;anchorZ=z;step=Stopwatch.GetTimestamp();
            }
            left=Math.Clamp(left+delta,-56,56);zoomClock.Start();
        }
        void TickFlight(){
            long now=Stopwatch.GetTimestamp();
            double t=Stopwatch.GetElapsedTime(step,now).TotalSeconds;step=now;
            double d=left*(1-Math.Exp(-t*27));
            if(Math.Abs(left-d)<.024)d=left;
            left-=d;
            Camera.Scroll(anchor,d,anchorZ);
            if(left==0||Camera.Span<=30&&left>0||Camera.Span>=Camera.MaxSpan&&left<0)CancelZoom();
            RequestFrame?.Invoke();
        }
        public void CancelZoom(){zoomClock?.Stop();left=0;}
        public void Close(){
            closed=true;transit=null;Travelling=false;Motion(false);CancelZoom();RequestFrame=null;surfaces.Clear();
        }
    }
}

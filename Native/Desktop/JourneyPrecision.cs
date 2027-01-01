using ChipLab.Silicon;
using System.Text.Json;
using System.Security.Cryptography;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    async Task ReviewTripControls(string folder,Func<Task> layout,Func<Func<bool>,string,Task> wait){
        var checks=new List<string>();var stills=new List<object>();var inputs=new List<object>();
        void Check(bool pass,string why){
            if(!pass)JourneyPicture(folder,"unexpected");
            ExpectJourney(pass,why);checks.Add(why);
        }
        async Task Tap(string key){
            await layout();ContinuityClick(key);await layout();
        }
        async Task Photo(string name){
            await layout();
            var view=volume!;var m=view.M;
            var shot=JourneyPicture(folder,name);
            var labels=new List<object>();
            if(name is "02-both" or "05-endpoints" or "06-all"){
                var transform=scene.TransformToVisual(content);
                var scale=shot.DpiX/96;
                double[] Box(Rect source){
                    var box=transform.TransformBounds(source);
                    return [box.Left*scale,box.Top*scale,box.Right*scale,box.Bottom*scale];
                }
                (int ink,int dark) Count(double[] box,Color wanted,int inset,bool edge){
                    int x=(int)Math.Ceiling(box[0])+inset,y=(int)Math.Ceiling(box[1])+inset;
                    int w=(int)Math.Floor(box[2])-inset-x,h=(int)Math.Floor(box[3])-inset-y;
                    if(x<0||y<0||w<3||h<3||x+w>shot.PixelWidth||y+h>shot.PixelHeight)return (0,0);
                    var pixels=new byte[4*w*h];shot.CopyPixels(new Int32Rect(x,y,w,h),pixels,4*w,0);
                    int ink=0,dark=0;
                    for(int j=0;j<h;j++)for(int k=0;k<w;k++){
                        if(edge&&j>=5&&k>=5&&j<h-5&&k<w-5)continue;
                        int off=(j*w+k)*4;
                        int b=pixels[off],g=pixels[off+1],r=pixels[off+2];
                        if(Math.Abs(r-wanted.R)+Math.Abs(g-wanted.G)+Math.Abs(b-wanted.B)<92)ink++;
                        if(Math.Max(r,Math.Max(g,b))<85)dark++;
                    }
                    return (ink,dark);
                }
                var pair=view.Labels;
                bool intact=pair.Count==2&&pair[0].Badge.Port=="WB"&&pair[1].Badge.Port=="MEM"&&
                    pair[0].Badge.Cell==m.Cell&&pair[0].Badge.Mos==m.Mos&&
                    pair[1].Badge.Cell==view.LoadSite?.Cell&&pair[1].Badge.Mos==view.LoadSite?.Mos&&
                    !pair[0].Bounds.IntersectsWith(pair[1].Bounds);
                foreach(var site in pair){
                    // ShowLoadSites draws in MaterialView, including in the paper theme.
                    var badge=site.Badge;var fill=Paint.Original(badge.Ink).Color;
                    var mark=Box(badge.Mark);var box=Box(site.Bounds);
                    var (letter,dark)=Count(box,fill,3,false);var border=Count(mark,fill,-2,true).ink;
                    intact&=letter>=24&&border>=5&&dark>=100&&pair.All(q=>!site.Bounds.IntersectsWith(q.Badge.Mark));
                    labels.Add(new{badge.Port,badge.Cell,badge.Mos,badge.Text,badge.Ink,box,mark,letter,dark,border});
                }
                if(!intact)File.WriteAllText(Path.Combine(folder,"label-mismatch.json"),
                    JsonSerializer.Serialize(new{name,m.Cell,m.Mos,source=view.LoadSite?.Cell,labels}));
                Check(intact,name+" both MEM and WB labels, marks and contrast in captured pixels");
            }
            stills.Add(new{name,design=m.D.Key,gds=m.D.Report.Gds,selection=m.DeviceId,cell=m.Chip?.Name,
                m.Net,m.Node,m.Cell,m.Mos,view.Tier,view.VisibleTop,view.IsolateBit,view.AllDependencies,
                view.HasBitScope,view.Travelling,view.ReadCell,view.ReadNet,camera=CameraValues(view.Camera),
                cycle=C.Cycle,C.Scope,C.Retired,F.Revision,word=VisibleLoad()??(storage!=null?StorageWord(storage,m):null),
                geometry=view.Count,gpu=view.Hardware,stage=m.S.ActivityCounts[Math.Min(4,C.Scope)],labels});
        }
        await layout();await StartContinuity(layout);
        var q=quad!;var v=volume!;var a=v.Camera;
        var clock=(C.Cycle,C.Retired,F.Revision,F.High,F.Gpr(10));
        bool Frozen()=>clock==(C.Cycle,C.Retired,F.Revision,F.High,F.Gpr(10))&&!play.IsEnabled;
        var input=(v.M.Cell,v.M.Mos,v.M.Net,v.M.DeviceId);
        var view=(a.Yaw,a.Pitch,a.Gain,a.Span);
        await Photo("01-receive");
        Check(v.LoadSite!=null&&v.IsolateBit&&v.M.V[v.M.Net]==1,"qualified MEM contact");
        await Tap("play-load-step");
        var trip=endpointFlight?.Journey??throw new InvalidOperationException("missing trip");
        await wait(()=>endpointFlight!=null&&endpointFlight.Time>=GateJourney.Preview+trip.Leg,"both sites");
        await Photo("02-both");
        var old=v.LoadSite!;
        Check(Frozen()&&v.Travelling&&v.Tier==0&&v.IsolateBit&&v.ReadCell==old.Cell&&
            v.Camera.Field.Contains(a.Project(old.Gate.X,old.Gate.Y,v.World.Profile[6].Top))&&
            a.Field.Contains(StoragePoint(v,v.M.Chip!,v.M.Mos)),"both real coordinates, reduced detail during motion");
        await wait(()=>endpointFlight==null&&!v.Refining,"write landing");await Photo("03-write");
        var place=(v.M.Cell,v.M.Mos,v.M.Net,v.M.DeviceId);
        var landing=CameraValues(a);
        bool Picked()=>v.Hit(StoragePoint(v,v.M.Chip!,v.M.Mos)) is {Prism.Material:MaterialTag.Gate} hit&&
            hit.Cell==v.M.Cell&&hit.Prism.Mos==v.M.Mos;
        Check(Frozen()&&place.DeviceId==205859&&!v.Travelling&&v.Tier==2&&Picked()&&
            (a.Yaw,a.Pitch,a.Gain,a.Span)==view&&GatePose.Read(a)==trip.End,"landed gold pick T205859 with full precision");
        await Tap("play-load-back");await wait(()=>endpointFlight==null,"back to MEM");await Photo("04-back");
        Check(Frozen()&&C.Scope==3&&input==(v.M.Cell,v.M.Mos,v.M.Net,v.M.DeviceId)&&
            (a.Yaw,a.Pitch,a.Gain,a.Span)==view&&v.Tier==2&&Picked(),"return reaches exact receiving gate");
        await Tap("play-load-step");await wait(()=>endpointFlight==null,"WB again");
        Check(Frozen()&&landing.SequenceEqual(CameraValues(a))&&place==(v.M.Cell,v.M.Mos,v.M.Net,v.M.DeviceId)&&Picked(),
            "round trip repeatability");
        async Task TakeOver(string key,string name,Action movement){
            await layout();
            ContinuityClick(key);
            var live=endpointFlight??throw new InvalidOperationException("no active trip before "+name);
            var deadline=System.Diagnostics.Stopwatch.StartNew();
            // ApplicationIdle can follow the entire journey on an iGPU.
            // Deliver the gesture in the actual WPF input queue while the
            // departure leg is on screen, never after the camera has landed.
            while(ReferenceEquals(endpointFlight,live)&&live.Time<GateJourney.Preview+68){
                if(deadline.Elapsed.TotalSeconds>8)throw new TimeoutException("first leg "+name);
                await Task.Delay(9);
            }
            double queuedAt=live.Time;var queued=deadline.Elapsed.TotalMilliseconds;
            await Dispatcher.InvokeAsync(()=>{
                double waitMs=deadline.Elapsed.TotalMilliseconds-queued;
                inputs.Add(new{name,queuedAt,waitMs,deliveredAt=live.Time,firstLegEnds=GateJourney.Preview+live.Journey.Leg});
                Check(ReferenceEquals(endpointFlight,live)&&v.Travelling&&live.Time>=GateJourney.Preview+68&&
                    live.Time<GateJourney.Preview+live.Journey.Leg&&GatePose.Read(a)!=live.Journey.Start,
                    $"moving on first leg at input dispatch: {name} {queuedAt:F1} to {live.Time:F1}, delay {waitMs:F1}");
                movement();
            },DispatcherPriority.Input);
        }
        await TakeOver("play-load-back","pointer",()=>VolumeDrag(new Vector(18,-9)));
        var manual=CameraValues(a);v.Motion(false);
        await Task.Delay(125);await layout();
        Check(Frozen()&&endpointFlight==null&&!v.Travelling&&manual.SequenceEqual(CameraValues(a)),"drag takes over");
        await TakeOver("play-load-step","wheel",()=>VolumeScroll(a.Center,1));
        await wait(()=>!v.Zooming,"manual scroll");
        Check(Frozen()&&endpointFlight==null&&!v.Travelling,"scroll cancels automatic target");
        var wheelView=(a.Yaw,a.Pitch,a.Gain,a.Span);
        reduceMotion=true;await Tap("play-load-back");
        Check(Frozen()&&C.Scope==3&&endpointFlight==null&&!v.Travelling&&
            wheelView==(a.Yaw,a.Pitch,a.Gain,a.Span)&&v.M.DeviceId==input.DeviceId&&
            a.Field.Contains(StoragePoint(v,v.M.Chip!,v.M.Mos))&&v.MarkedGate==Picked(),
            "manual magnification preserved, marker distinguishes occlusion from a genuine gate pick");
        // A manual change of magnification can intentionally leave metal
        // above a gate. Repeat from the original gate view to test picking.
        await Tap("play-load-step");
        trip.End.Apply(a);scene.InvalidateVisual();await layout();
        Check(Picked()&&v.MarkedGate==true&&Frozen(),"restore original WB pose before static reverse");
        await Tap("play-load-back");
        Check(Frozen()&&C.Scope==3&&endpointFlight==null&&!v.Travelling&&Picked()&&v.MarkedGate==true,"reduced-motion MEM pick");
        reduceMotion=false;await Tap("play-load-step");
        SetTargetPreference(InterfaceView.Data,1);await layout();
        Check(Frozen()&&endpointFlight==null&&!v.Travelling&&VisibleLoad() is {Lane:1}&&
            v.ReadCell<0&&scene.Zones.All(z=>z.Key!="play-load-back"),"new target rejects unrelated MEM endpoint");
        SetTargetPreference(InterfaceView.Data,0);FocusStage(3);await layout();
        if(!allowMoves)ToggleMoves();ToggleMoves();await layout();
        var locked=CameraValues(a);await Tap("play-load-step");
        Check(Frozen()&&pinnedView.Contains(audience)&&locked.SequenceEqual(CameraValues(a))&&
            endpointFlight==null&&v.M.DeviceId==205859,"pinned camera changes observation only");
        await Tap("play-load-back");
        Check(Frozen()&&locked.SequenceEqual(CameraValues(a))&&C.Scope==3&&endpointFlight==null,"pinned reverse");
        pinnedView.Remove(audience);allowMoves=false;
        v.Target(v.M.Cell,v.M.Mos);await layout();reduceMotion=true;await Tap("play-load-step");
        Check(Frozen()&&endpointFlight==null&&Picked()&&v.Tier==2&&v.M.DeviceId==205859,"reduced-motion WB pick");
        var unchanged=(v.M.Cell,v.M.Mos,v.M.Net,v.M.Node);
        QuadFit(4);await Photo("05-endpoints");var panorama=CameraValues(a);
        Check(Frozen()&&v.IsolateBit&&v.Tier==0&&v.ReadCell==old.Cell&&v.HasBitScope,"two endpoint focus on whole-die camera");
        await Tap("play-endpoints");await Photo("06-all");
        Check(Frozen()&&!v.IsolateBit&&v.AllDependencies&&v.Tier==0&&panorama.SequenceEqual(CameraValues(a))&&
            unchanged==(v.M.Cell,v.M.Mos,v.M.Net,v.M.Node),"all dependencies at same selection and viewpoint");
        await Tap("play-endpoints");SetTraceMode(q,TraceView.Toggle);await layout();
        Check(!v.IsolateBit&&!v.HasBitScope&&v.M.Trace==TraceView.Toggle&&Frozen(),"toggle mode not filtered as dependency");
        SetTraceMode(q,TraceView.Dependency);await layout();
        await Tap("play-load-step");await Tap("storage-page-3");await Tap("storage-frame");
        Check(storage?.Page==3&&Frozen(),"verified storage output page, still C4");
        await Tap("storage-process");await Tap("space-film-gate");
        var lens=volume!;var cell=lens.M.Chip!;var pair=storage!.Net.Output;
        var baseShape=lens.Geometry();var sameView=CameraValues(lens.Camera);
        var first=StoragePoint(lens,cell,pair.N);var second=StoragePoint(lens,cell,pair.P);
        var hitA=lens.Hit(first)!.Value;var hitB=lens.Hit(second)!.Value;
        var p=lens.Position(first,hitA);var other=lens.Position(second,hitB);
        var looks=new List<object>();
        foreach(var (id,key) in new[]{("07-process","style"),("08-teaching","teach"),("09-material","base")}){
            await Tap("space-film-"+key);
            Check(lens.Geometry().SequenceEqual(baseShape)&&lens.Hit(first)==hitA&&lens.Hit(second)==hitB&&
                hitA.Prism.Mos==pair.N&&hitB.Prism.Mos==pair.P&&hitA.Cell==cell.Index&&hitB.Cell==cell.Index&&
                sameView.SequenceEqual(CameraValues(lens.Camera))&&Frozen()&&lens.M.DeviceId==205859,id+" same geometry and ID picks");
            await Tap("space-film-measure");VolumeTap(first,false);VolumeTap(second,false);await Photo(id);
            Check(lens.MarkA==p&&lens.MarkB==other&&p.XY(other)>0&&Frozen(),id+" same measured points");
            string digest=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(lens.Geometry())));
            looks.Add(new{id,mode=lens.FinishMode.ToString(),lens.Plain,lens.ProcessColor,hash=digest,
                N=cell.FirstDevice+hitA.Prism.Mos,P=cell.FirstDevice+hitB.Prism.Mos,xy=p.XY(other),p,other,cell.Name});
            await Tap("space-film-measure");
        }
        await Tap("space-film-close");await Tap("storage-close");
        Check(Frozen()&&volume==v&&originEqual(),"all inspections return to source");
        Check(v.LoadSite!=null,"original MEM receipt before reload");
        // Independently rasterize the exact same layer selection on a corrupt,
        // in-memory input. Never edit the installed evidence or the machine.
        var die=v.M.D;var frame=Projection.All(die,1536);
        var (allFilms,ceiling)=(v.Mask,v.Ceiling);
        uint hidden,capped;
        try{
            v.Ceiling=-1;v.Mask=allFilms&~(1u<<6);hidden=v.TravelMask;
            v.Mask=allFilms;v.Ceiling=5;capped=v.TravelMask;
        }finally{v.Mask=allFilms;v.Ceiling=ceiling;}
        Check(hidden==(0x3fffu&~(1u<<6))&&capped==0x3fu&&Frozen(),"hidden poly and explicit ceiling exclude the opaque full projection");
        var rebuild=Lens.PrepareSurface(die,frame,Lens.Submetal);
        var verified=await Task.Run(()=>{
            var fromFile=VolumeScene.ReadTransit(die,frame,Lens.Submetal,
                ()=>File.OpenRead(Path.Combine(App.Evidence,die.Key+".optical-surface.gz")),()=>throw new InvalidDataException("plate missing"));
            var fromLayout=VolumeScene.ReadTransit(die,frame,Lens.Submetal,
                ()=>new MemoryStream(new byte[]{0,1,2,3}),rebuild);
            string Digest(Lens opt)=>Convert.ToHexStringLower(SHA256.HashData(
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(opt.Base.AsSpan())));
            return new{gds=die.Report.Gds,mask=fromLayout.Mask,pixels=fromLayout.Base.Length,hidden,capped,
                loaded=fromFile.Precomputed,rejected=!fromLayout.Precomputed,source=Digest(fromFile),raster=Digest(fromLayout),
                exact=fromFile.Base.AsSpan().SequenceEqual(fromLayout.Base)};
        });
        Check(verified.loaded&&verified.rejected&&verified.exact&&verified.source==verified.raster&&
            Frozen()&&originEqual(),"checked GDS plate equals a fresh raster after corrupt input, all pixels");
        var original=program;
        LoadProgram(original,programName);Run(()=>C.Seek(3));FocusStage(4);await layout();
        Check(v.LoadSite==null&&v.ReadCell<0&&scene.Zones.All(z=>z.Key!="play-load-back"),
            "same image, PC and data after reload cannot reuse old receiving location");
        bool originEqual()=>quad==q&&unchanged==(v.M.Cell,v.M.Mos,v.M.Net,v.M.Node)&&panorama.SequenceEqual(CameraValues(a));
        File.WriteAllText(Path.Combine(folder,"precision.json"),JsonSerializer.Serialize(new{checks,stills,looks,verified,inputs}));
    }
}

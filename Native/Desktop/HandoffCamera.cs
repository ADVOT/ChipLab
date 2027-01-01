using System.Diagnostics;
using ChipLab.Silicon;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Both sites must be from the very same loaded Die. For a split cache,
    // the origin is the CPU-side receiving contact, never a Cache coordinate.
    sealed record ReadSite(LoadWord Word,int Cell,int Mos,int Net,NmRect Gate);
    readonly record struct SiteBadge(string Port,int Cell,int Mos,Rect Mark,string Text,string Ink,int Kind);
    readonly record struct DrawnSite(SiteBadge Badge,Rect Bounds);
    sealed partial class VolumeScene
    {
        public ReadSite? LoadSite;
        public long ReadStamp;
        public Tick? AcceptedRead;
        public Computer? ReadOwner;
        public bool AllDependencies,HasBitScope;
        public bool? MarkedGate;
        public readonly List<DrawnSite> Labels=new(2);
    }
    sealed record SiteFlight(VolumeScene Scene,ReadSite Site,LoadWord Word,int Cell,int Mos,
        GateJourney Journey,long Stamp)
    {
        public double Time;
        public bool SourceShown,BothShown;
        public DispatcherOperation? Queued;
    }
    SiteFlight? endpointFlight;
    DispatcherTimer? endpointTimer;
    long endpointTick;

    void RememberLoad(VolumeScene v,LoadWord load){
        var m=v.M;
        if(load.WriteCycle>0||m.Chip is not {} c||m.Mos<0||m.Net<2||
            AutoTarget is not {Role:TargetRole.Read,Wire:>=0} target||m.V[m.Net]!=load.Bit)return;
        if(load.Split){
            if(!m.D.Header.Ports.TryGetValue(load.Contact,out int net)||net!=m.Net)return;
        }else if(m.S.WireOf[m.Net]!=target.Wire)return;
        var mos=c.M.Mos[m.Mos];
        if(!new[]{mos.Gate,mos.Source,mos.Drain}.Any(k=>c.PinNet(k)==m.Net))return;
        v.LoadSite=new(load,m.Cell,m.Mos,m.Net,c.DeviceBox(m.Mos));
        v.ReadOwner=C;v.ReadStamp=F.Revision;v.AcceptedRead=null;
        if(!reduceMotion&&!C.Piped&&Learning&&!pinnedView.Contains(audience))v.WarmTransit();
    }
    // An identical program can be reloaded or replayed with the same token,
    // PC, address and data. Only the original low phase or its actual receipt
    // may carry this contact through to WB.
    void ValidateReadSite(){
        if(volume is not {LoadSite:{} site} v)return;
        var r=site.Word;
        if(v.ReadOwner==C){
            if(v.AcceptedRead==null&&!F.High&&C.Cycle==r.ReadCycle&&F.Revision==v.ReadStamp)return;
            if(r.ReadCycle>0&&r.ReadCycle<=C.History.Count){
                var tick=C.History[r.ReadCycle-1];
                if(v.AcceptedRead!=null?ReferenceEquals(v.AcceptedRead,tick):RecordedRead(tick,r.Lane)==r){
                    v.AcceptedRead=tick;return;
                }
            }
        }
        v.LoadSite=null;v.AcceptedRead=null;v.ReadOwner=null;
    }
    static bool ReceivedAt(ReadSite s,LoadWord w)=>w.WriteCycle>0&&s.Word==(w with{WriteCycle=0,Sampled=false});
    void CancelEndpoint(){
        if(endpointFlight is {} active){
            active.Queued?.Abort();active.Queued=null;
            active.Scene.Travelling=false;
            scene.InvalidateVisual();
        }
        endpointTimer?.Stop();endpointFlight=null;
    }
    bool EndpointValid(SiteFlight f)=>HasVolume&&quad?.Inside==f.Scene.M&&volume==f.Scene&&F.Revision==f.Stamp&&
        !pinnedView.Contains(audience)&&!reduceMotion&&!f.Scene.Plain&&
        f.Scene.M.Cell==f.Cell&&f.Scene.M.Mos==f.Mos&&VisibleLoad()==f.Word&&storage==null&&
        !f.Scene.Inspecting&&!f.Scene.Ruler&&f.Scene.Section==0&&f.Scene.Chase;
    void EndpointShown(VolumeScene lens){
        if(stepCamera||endpointFlight is not {} f||f.Scene!=lens)return;
        // Count each teaching hold once the corresponding image exists.
        // Late UI work drawing the first frame must not eat into either hold.
        if(!f.SourceShown&&f.Time<GateJourney.Preview){
            f.SourceShown=true;f.Time=0;
        }else{
            double far=GateJourney.Preview+f.Journey.Leg;
            if(f.BothShown||f.Journey.Kind!=JourneyKind.Overview||f.Time<far||f.Time>=far+GateJourney.Pause)return;
            f.BothShown=true;f.Time=far;
        }
        endpointTick=Stopwatch.GetTimestamp();
    }
    void MoveEndpoint(double time){
        if(endpointFlight is not {} f||!EndpointValid(f)){CancelEndpoint();return;}
        f.Time=time;
        if(f.Time<GateJourney.Preview)return;
        f.Scene.Travelling=true;
        f.Journey.At(f.Time).Apply(f.Scene.Camera);
        if(f.Time>=f.Journey.Land)CancelEndpoint();
        scene.InvalidateVisual();
    }
    void LocateWrite(QuadSet q,LoadWord load){
        var lens=volume;
        if(lens?.M==q.Inside)RememberLoad(lens,load);
        FocusStage(4);
        if(quad!=q||lens==null||lens!=volume||lens.M!=q.Inside||lens.LoadSite is not {} read||
           VisibleLoad() is not {} word||!ReceivedAt(read,word)||pinnedView.Contains(audience)||
           lens.M.Chip is not {} target||lens.M.Mos<0||lens.Ruler||lens.Inspecting||lens.Section!=0||lens.Plain||
           SelectedBit(q) is not {} bit||bit.Word!=word.Register||bit.Lane!=word.Lane||bit.Loop.Dff!=lens.M.Cell)return;
        TransferView(lens,read,word,target.DeviceBox(lens.M.Mos));
    }
    bool CanReturnRead(QuadSet q,LoadWord wb)=>!F.High&&!C.Piped&&wb.WriteCycle==C.Cycle&&wb.WriteCycle==wb.ReadCycle&&
        !wb.Sampled&&followPort==InterfaceView.Data&&HasVolume&&volume is {LoadSite:{} site,Plain:false,
            Ruler:false,Inspecting:false,Section:0} v&&v.M==q.Inside&&ReceivedAt(site,wb)&&v.M.Mos>=0&&
        SelectedBit(q) is {} bit&&bit.Word==wb.Register&&bit.Lane==wb.Lane&&bit.Loop.Dff==v.M.Cell&&
        PendingRead(C.Observe(),wb.Lane)==site.Word;
    void ReturnRead(QuadSet q,LoadWord wb){
        if(q!=quad||wb!=VisibleLoad()||!CanReturnRead(q,wb)||volume is not {} v||
            v.LoadSite is not {} read||v.M.Chip is not {} cell)return;
        var m=v.M;var departure=new ReadSite(wb,m.Cell,m.Mos,m.Net,cell.DeviceBox(m.Mos));
        CancelEndpoint();FocusStage(3);
        if(q!=quad||volume!=v||VisibleLoad()!=read.Word||pinnedView.Contains(audience))return;
        RememberLoad(v,read.Word);
        if(v.LoadSite==read&&m.Cell==read.Cell&&m.Mos==read.Mos&&m.Net==read.Net)
            TransferView(v,departure,read.Word,read.Gate);
    }
    void TransferView(VolumeScene lens,ReadSite from,LoadWord word,NmRect target){
        var a=lens.Camera;
        var trip=GateJourney.Plan(a,from.Gate,target,lens.World.Profile[6].Top,false);
        lens.AllDependencies=false;
        lens.CancelZoom();lens.AcknowledgeLocation();
        if(trip.Kind==JourneyKind.Hold)return;
        lens.Chase=true;
        CancelEndpoint();
        if(reduceMotion||!SystemParameters.ClientAreaAnimation&&!stepCamera){
            trip.End.Apply(a);scene.InvalidateVisual();return;
        }
        if(trip.Kind==JourneyKind.Overview)lens.WarmTransit();
        endpointFlight=new(lens,from,word,lens.M.Cell,lens.M.Mos,trip,F.Revision);
        if(stepCamera)return;
        if(endpointTimer==null){
            endpointTimer=new(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(15)};
            endpointTimer.Tick+=(_,_)=>{
                if(endpointFlight is not {} active){CancelEndpoint();return;}
                // Bound the yield to one timer period, even when the OS
                // postpones background dispatcher work during continuous input.
                if(active.Queued is {} queued){
                    if(queued.Status==DispatcherOperationStatus.Pending)queued.Priority=DispatcherPriority.Render;
                    return;
                }
                void Advance(){
                    if(!ReferenceEquals(endpointFlight,active))return;
                    active.Queued=null;
                    long now=Stopwatch.GetTimestamp();
                    double dt=Stopwatch.GetElapsedTime(endpointTick,now).TotalMilliseconds;
                    endpointTick=now;
                    double endOfHold=0;
                    if(active.Time<GateJourney.Preview)endOfHold=GateJourney.Preview;
                    else if(active.Journey.Kind==JourneyKind.Overview){
                        double far=GateJourney.Preview+active.Journey.Leg;
                        if(active.Time>=far&&active.Time<far+GateJourney.Pause)endOfHold=far+GateJourney.Pause;
                    }
                    // Count the full time spent on a motionless shot; keep any
                    // catch-up at its exit to one frame of the following leg.
                    MoveEndpoint(active.Time+Math.Clamp(dt,0,endOfHold>0?endOfHold-active.Time+15:64));
                }
                // The preview has no drawing loop. Once moving, let pending
                // pointer and wheel input run before issuing another redraw.
                // Only one motion update may be queued per flight.
                if(active.Time<GateJourney.Preview)Advance();
                else{
                    active.Queued=Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(Advance));
                }
            };
        }
        endpointTick=Stopwatch.GetTimestamp();endpointTimer.Start();
    }
    void PrepareLoadSites(QuadSet q,VolumeScene v){
        v.Labels.Clear();
        v.HasBitScope=v.IsolateBit=false;v.ReadCell=v.ReadNet=-1;v.MarkedGate=null;
        if(!Learning||!following||v.Plain||v.Inspecting||v.Section!=0||v.Ruler||v.Tour!=null||
            v.M.Trace!=TraceView.Dependency||v.M.Wave!=null||VisibleLoad() is not {} load)return;
        if(load.WriteCycle==0)RememberLoad(v,load);
        if(load.WriteCycle>0){
            if(SelectedBit(q) is not {} bit||bit.Word!=load.Register||bit.Lane!=load.Lane||bit.Loop.Dff!=v.M.Cell)return;
        }else if(v.LoadSite is not {} receipt||receipt.Word!=load||receipt.Cell!=v.M.Cell||receipt.Net!=v.M.Net)return;
        v.HasBitScope=true;
        if(v.AllDependencies)return;
        v.IsolateBit=true;
        if(endpointFlight is {} f&&EndpointValid(f)&&f.Scene==v){
            v.ReadCell=f.Site.Cell;v.ReadNet=f.Site.Net;
        }else if(!load.Sampled&&v.LoadSite is {} site&&(site.Word==load||ReceivedAt(site,load))){
            v.ReadCell=site.Cell;v.ReadNet=site.Net;
        }
    }
    void ShowLoadSites(Ink i,QuadSet q,VolumeScene v,Rect field){
        if(v.Plain||v.Section!=0||v.Inspecting||v.Ruler||v.Panel||v.Tour!=null||v.Pair!=null||
            field.Width<335||field.Height<190||VisibleLoad() is not {} w||v.M.Mos<0||
            v.M.Chip is not {} placement)return;
        if(w.WriteCycle==0)RememberLoad(v,w);
        var a=v.Camera;
        if(w.WriteCycle>0&&(SelectedBit(q) is not {} bit||bit.Word!=w.Register||bit.Lane!=w.Lane||bit.Loop.Dff!=v.M.Cell))return;
        bool incoming=endpointFlight is {} f&&EndpointValid(f);
        SiteBadge? Site(NmRect gate,string port,string label,bool now,bool preview,ReadSite? other=null){
            var r=GateJourney.Box(a,gate,v.World.Profile[6].Top);
            var p=ChartCenter(r);
            if(!field.Contains(p))return null;
            int cell=other?.Cell??v.M.Cell,mos=other?.Mos??v.M.Mos;
            bool gateVisible=!incoming&&v.Tier==2&&v.Hit(p) is {} hit&&
                hit.Prism.Material==MaterialTag.Gate&&hit.Cell==cell&&hit.Prism.Mos==mos;
            if(!gateVisible){
                // Keep the true projected XY even when a conductor hides the gate.
                r=new Rect(p.X-8,p.Y-8,16,16);
                label+="  · XY";
            }else{
                r.Inflate(Math.Max(4,(19-r.Width)/2),Math.Max(4,(19-r.Height)/2));
            }
            if(now)v.MarkedGate=gateVisible;
            return new(port,cell,mos,r,label,preview?"#F2F8FF":now?Gold:"#D5E0EB",preview?1:now?0:2);
        }
        if(w.WriteCycle==0&&(v.LoadSite==null||v.LoadSite.Word!=w))return;
        if(v.Tier==2&&!incoming&&(v.PinLabels||v.View!=Specimen.Free))return;
        var current=Site(placement.DeviceBox(v.M.Mos),w.WriteCycle==0?"MEM":"WB",w.WriteCycle==0?
            "MEM   "+w.Contact+"="+w.Bit:(w.Sampled?"已写  ":"WB 待写  ")+w.Physical+"="+w.Bit,true,incoming);
        SiteBadge? peer=null;
        if(w.WriteCycle>0&&v.LoadSite is {} old&&ReceivedAt(old,w)){
            peer=Site(old.Gate,"MEM",(w.Sampled?"沿前 ":"")+"MEM   "+w.Contact+"="+w.Bit,false,false,old);
        }else if(incoming&&w.WriteCycle==0&&endpointFlight!.Site is {Word.WriteCycle:>0} origin){
            peer=Site(origin.Gate,"WB","WB 待写   "+w.Physical+"="+w.Bit,false,false,origin);
        }
        // Place captions independently from their markers. A distance cutoff
        // loses the source on a narrow whole-die view. Move only the text and
        // avoid both real markers and the other caption; never draw a route.
        void Caption(SiteBadge? item,SiteBadge? other){
            if(item is not {} tag)return;
            var r=tag.Mark;
            const double width=193,height=23;
            double left=field.Left+6,right=field.Right-width-6,top=field.Top+41,bottom=field.Bottom-28-height;
            double x=Math.Clamp(r.Left+(r.Width-width)/2,left,right);
            bool Try(double u,double y){
                if(y<top||y>bottom)return false;
                var label=new Rect(u,y,width,height);
                var pad=label;pad.Inflate(3,3);
                if(pad.IntersectsWith(r)||other is {} mate&&pad.IntersectsWith(mate.Mark)||
                    v.Labels.Count!=0&&pad.IntersectsWith(v.Labels[0].Bounds))return false;
                v.Labels.Add(new(tag,label));
                return true;
            }
            if(Try(x,r.Top-height-6)||Try(x,r.Bottom+6))return;
            // Very close projections and locations near toolbars can require
            // two staggered rows. Prefer the nearest available row and side.
            for(int k=0;k<=Math.Ceiling((bottom-top)/27)+1;k++){
                double hi=Math.Clamp(r.Top-height-6-27*k,top,bottom);
                double lo=Math.Clamp(r.Bottom+6+27*k,top,bottom);
                double near=x-left<=right-x?left:right,far=near==left?right:left;
                if(Try(x,hi)||Try(x,lo)||Try(near,hi)||Try(near,lo)||Try(far,hi)||Try(far,lo))return;
            }
        }
        Caption(current,peer);Caption(peer,current);
        if(peer is {} p)Viewfinder(i,p.Mark,p.Ink,p.Kind);
        if(current is {} c)Viewfinder(i,c.Mark,c.Ink,c.Kind);
        foreach(var site in v.Labels){
            var r=site.Bounds;var t=site.Badge;
            i.Rect(r.X,r.Y,r.Width,r.Height,"#F0121B24",3,t.Ink);
            i.T(t.Text,r.X+r.Width*.5,r.Y+3,12,t.Ink,true,0,r.Width-5,.5);
        }
    }
}

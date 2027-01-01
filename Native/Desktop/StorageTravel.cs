using ChipLab.Silicon;
using System.Diagnostics;
using System.Windows.Threading;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    enum StorageFrame { Entry, Pair, Group, Die }
    enum StorageMotion { Smooth, Static, Fixed }
    sealed record Look(ComparedBit Bit,StorageNetwork Net,int Device)
    {
        public int Cell=>Bit.Loop.Dff;
        public int Page=>Net.Page(Device);
        public int Lane=>Bit.Lane;
    }
    sealed class Transfer(Look origin,Look target,GateJourney route,long revision,VolumeScene scene)
    {
        public readonly Look Origin=origin,Target=target;
        public readonly GateJourney Route=route;
        public readonly long Revision=revision;
        public readonly VolumeScene Scene=scene;
        public double Elapsed;
        public bool Landed,Presented;
    }
    sealed partial class StorageStudy
    {
        public StorageFrame Framing=StorageFrame.Entry;
        public StorageMotion Motion;
        public (double Yaw,double Pitch,double Gain)? InitialOrientation;
        public bool Blind;
        public bool? Map;
        public int InsetCorner=-1;
        public int Hover=-1;
        public Look? Previous;
        public Transfer? Moving;
        public long PositionStamp=-1;
        public double Echo;
        public Look? Next=>Moving is {Landed:false} t?t.Target:null;
        public int IntendedLane=>Next?.Lane??Bit.Lane;
        public Look? Earlier=>Previous?.Cell==Here?Previous:null;
        public Look? Remote=>Next!=null?(Next.Cell!=Here?Next:null):Previous?.Cell!=Here?Previous:null;
        public int Pending=>Next?.Cell==Here?Next.Device:-1;
        public int Aim=>Next!=null?Pending:Hover;
        public Look? Preview=>Next??(Hover<0?null:new(Bit,Net,Hover));
        public int AimPage=>Aim<0?-1:Net.Page(Aim);
        public int Shared{
            get{
                if(Next!=null&&Next.Cell!=Here)return -1;
                int other=AimPage>=0?AimPage:Earlier?.Page??-1;
                if(other<0||Math.Abs(other-Page)!=1)return -1;
                return Math.Min(other,Page) switch{0=>Net.Front,1=>Net.Rear,_=>Net.Common};
            }
        }
        public int ForPage(int page){
            var pair=Net.MainPair(page);
            // A completely open pair still answers "what isolated the
            // node?". Keep that pair visible instead of replacing it with
            // an unrelated conducting device when revisiting after an edge.
            return On(pair.P)==true&&On(pair.N)!=true?pair.P:pair.N;
        }
        public static StorageNetwork.Pair PairFor(Look pick){
            var group=pick.Net.Groups[pick.Page];
            int first=Array.IndexOf(group,pick.Device)&~1;
            return new(group[first],group[first+1]);
        }
        public static NmRect PairBox(Placement c,StorageNetwork.Pair pair)=>
            GateJourney.Union(c.DeviceBox(pair.N),c.DeviceBox(pair.P));
        public NmRect Panorama(Placement c){
            var group=PairBox(c,Net.MainPair(0));
            for(int k=1;k<4;k++)group=GateJourney.Union(group,PairBox(c,Net.MainPair(k)));
            return GateJourney.Union(group,PairBox(c,PairHere));
        }
    }
    static readonly string[] Positions=["输入 D","传输门","保持回路","输出 Q"];
    bool reduceMotion;
    readonly HashSet<Audience> pinnedView=[];
    // The capture harness may tick the same state machine at specified times.
    // No test-only target selection, transforms or alternate renderer.
    bool stepCamera;
    DispatcherTimer? travelTimer;
    long travelClock;
    bool CanTravel(StorageStudy s)=>s.Motion==StorageMotion.Smooth&&
        !reduceMotion&&(SystemParameters.ClientAreaAnimation||stepCamera);
    void StopTravel(bool clear=false){
        travelTimer?.Stop();
        if(storage is not {} s)return;
        s.Moving=null;s.Echo=0;s.Hover=-1;
        if(clear)s.Previous=null;
        scene.InvalidateVisual();
    }
    void StartTravel(){
        if(stepCamera)return;
        if(travelTimer==null){
            travelTimer=new(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(15)};
            travelTimer.Tick+=(_,_)=>{
                long now=Stopwatch.GetTimestamp();
                double ms=Stopwatch.GetElapsedTime(travelClock,now).TotalMilliseconds;
                travelClock=now;
                if(storage?.Moving is not {} trip){travelTimer.Stop();return;}
                // A slow render must not swallow both the departure and the
                // shared view. This is presentation time, never hardware time.
                if(!trip.Presented){
                    if(!scene.IsVisible||volume!=trip.Scene||storage?.Here!=trip.Scene.M.Cell)StopTravel();
                    return;
                }
                TravelTo(trip.Elapsed+Math.Clamp(ms,0,50));
            };
        }
        travelClock=Stopwatch.GetTimestamp();travelTimer.Start();
    }
    void TravelTo(double ms){
        if(storage is not {} s||s.Moving is not {} t)return;
        if(t.Scene!=volume||quad?.Inside!=t.Scene.M||F.Revision!=t.Revision||t.Scene.Inspecting){
            StopTravel(true);return;
        }
        var r=t.Route;
        t.Elapsed=Math.Max(t.Elapsed,ms);
        if(!t.Landed){
            // Leave the first submitted drawing intact during the preview.
            // A high-DPI surface should not be redrawn for an identical pose.
            if(t.Elapsed<GateJourney.Preview)return;
            if(r.Kind!=JourneyKind.Hold){
                var p=r.At(t.Elapsed);
                if(t.Elapsed<r.Land&&p==GatePose.Read(t.Scene.Camera))return;
                p.Apply(t.Scene.Camera);
            }
            if(t.Elapsed>=r.Land){
                t.Landed=true;s.Previous=t.Origin;
                LandStorage(t.Target,false);
                t.Scene.AcknowledgeLocation();
            }
        }
        if(t.Landed){
            s.Echo=Math.Clamp(1-(t.Elapsed-r.Land)/GateJourney.Fade,0,1);
            if(s.Echo<=0){s.Moving=null;travelTimer?.Stop();}
        }
        scene.InvalidateVisual();
    }
    void SettleTravel(){
        if(storage?.Moving is {} route)TravelTo(route.Route.Land+GateJourney.Fade);
    }
    void SelectStorageFrame(StorageFrame frame){
        if(storage is not {} s)return;
        StopTravel();s.Frame=true;s.Framing=frame;scene.InvalidateVisual();
    }
    void SetStorageMotion(StorageMotion mode){
        if(storage is not {} s)return;
        StopTravel();s.Motion=mode;
        s.Echo=mode!=StorageMotion.Smooth&&s.Previous!=null?1:0;
        scene.InvalidateVisual();
    }
    void StorageOptions(){
        if(storage is not {} s)return;
        var p=Sheet("第四层   /   换观察位置","只改变取景。时钟、寄存器和当前样本保持不变。",570,438);
        void Option(string title,string sub,StorageMotion speed)=>SheetLink(p,title,sub,()=>{
            CloseSheet();
            if(speed==StorageMotion.Smooth)reduceMotion=false;
            SetStorageMotion(speed);
        },s.Motion==speed);
        Option("连续取景","先标目标。同屏时只换框，远处先拉远再靠近。",StorageMotion.Smooth);
        Option("关闭动效","直接定位，保留上一处和当前的框。",StorageMotion.Static);
        Option("固定镜头","只换观察点。画外的目标可在局部图里找到。",StorageMotion.Fixed);
        if(reduceMotion)DocLine(p,"全局动效已关闭","选连续取景可恢复镜头过渡，旋转和余辉保持关闭。");
        else if(!SystemParameters.ClientAreaAnimation)DocLine(p,"系统设置","已遵循 Windows 减少动画设置。");
    }
    void PickStorageDevice(int id,bool frame){
        if(storage is not {} s||s.Net.Page(id)<0)return;
        VisitStorage(new(s.Bit,s.Net,id),frame);
    }
    void LandStorage(Look dest,bool frame){
        if(storage is not {} s)return;
        if(s.Here!=dest.Cell){s.Bit=dest.Bit;s.Net=dest.Net;s.DesignCell=-1;}
        CommitStorage(dest.Device,frame);
    }
    void VisitStorage(Look dest,bool frame){
        if(storage is not {} s||quad is not {} q)return;
        StopTravel();
        if(s.Frame||s.DesignCell!=s.Here||volume is not {Ready:true} v||v.M!=q.Inside){
            LandStorage(dest,frame);return;
        }
        var cell=q.Inside.D.Chips[s.Here];
        var there=q.Inside.D.Chips[dest.Cell];
        bool locked=s.Motion==StorageMotion.Fixed||!frame;
        var origin=new Look(s.Bit,s.Net,s.Selected);
        if(origin.Cell==dest.Cell&&origin.Device==dest.Device){
            if(frame&&!locked&&!v.Camera.Field.Contains(StoragePoint(v,cell,dest.Device)))
                SelectStorageFrame(StorageFrame.Pair);
            return;
        }
        v.CancelZoom();v.Chase=false;
        var a=v.Camera;
        double h=v.World.Profile[6].Top;
        var before=StorageStudy.PairBox(cell,s.PairHere);
        var after=StorageStudy.PairBox(there,StorageStudy.PairFor(dest));
        bool detailed=GateJourney.Box(a,before,h).Height>a.Field.Height-50||
            GateJourney.Box(a,before,h).Width>a.Field.Width-50;
        // At high magnification frame individual channels rather than forcing
        // both complementary rows on screen and losing the chosen scale.
        if(detailed){before=cell.DeviceBox(s.Selected);after=there.DeviceBox(dest.Device);}
        var route=GateJourney.Plan(a,before,after,h,locked);
        s.PositionStamp=F.Revision;
        bool special=v.Inspecting||v.Section!=0||v.Ruler||v.AtGate;
        if(frame&&CanTravel(s)&&!locked&&!special){
            s.Moving=new(origin,dest,route,F.Revision,v);
            StartTravel();scene.InvalidateVisual();return;
        }
        if(!special&&!locked&&route.Kind!=JourneyKind.Hold)route.End.Apply(a);
        s.Previous=origin;s.Echo=1;
        if(special&&!locked)s.Framing=StorageFrame.Pair;
        LandStorage(dest,special&&!locked);v.AcknowledgeLocation();
    }
}

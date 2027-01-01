using ChipLab.Silicon;
using System.Windows.Threading;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    bool previousRoutes,drift;
    readonly DispatcherTimer fading=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(410)};
    readonly DispatcherTimer orbit=new(DispatcherPriority.SystemIdle){Interval=TimeSpan.FromMilliseconds(40)};
    long orbitTime;
    void InitMotion(){
        fading.Tick+=(_,_)=>ClearTrail();
        orbit.Tick+=(_,_)=>{
            long now=Environment.TickCount64;
            double dt=Math.Clamp((now-orbitTime)/1000d,0,.12);orbitTime=now;
            if(!drift||!Viewing||!play.IsEnabled){orbit.Stop();return;}
            if(!HasVolume||volume is not {Tier:0,Section:0,Panel:false,More:false,Ruler:false,Tour:null} v||
                space is not (SpaceMode.Lead or SpaceMode.Full)||lead!=4||scene.IsMouseCaptured||!IsVisible||FrameHost.WindowState==WindowState.Minimized)return;
            // Only rotate the camera. No new intermediate digital samples.
            v.Camera.Yaw=(v.Camera.Yaw+dt*1.85)%360;
            scene.InvalidateVisual();
        };
    }
    void StartMotion(){
        orbit.Stop();
        if(drift&&Viewing&&play.IsEnabled){orbitTime=Environment.TickCount64;orbit.Start();}
    }
    void ClearTrail(){
        fading.Stop();
        if(volume?.Previous is null)return;
        volume.DropHistory();scene.InvalidateVisual();
    }
    void CaptureRoutes(){
        if(!previousRoutes||!Viewing||!play.IsEnabled||playUnit!=1||!HasVolume||
            volume is not {Tier:0,Plain:false,Tour:null} v||v.M.Trace!=TraceView.Toggle||
            v.M.Wave!=null||v.M.Bench!=null||!HasReference(v.M)||F.High||C.End){
            ClearTrail();return;
        }
        // Copy only the indices of nets that switched in the previous pair
        // of settled samples. Never overlay stale screen coordinates.
        v.RememberRoutes();fading.Stop();fading.Start();
    }
    void MotionOptions(StackPanel p,QuadSet q){
        SectionLabel(p,"观赏时的可选效果");
        ModeRow(p,(drift?"缓慢旋转 ✓":"缓慢旋转",drift,()=>{CloseSheet();drift=!drift;StartMotion();}),
            (previousRoutes?"上拍余辉 ✓":"上拍余辉",previousRoutes,()=>{CloseSheet();previousRoutes=!previousRoutes;ClearTrail();}),
            ("关闭动效",!drift&&!previousRoutes&&reduceMotion,()=>{CloseSheet();previousRoutes=drift=false;reduceMotion=true;CancelSpread();CancelEndpoint();orbit.Stop();ClearTrail();StopTravel();}));
        SheetLink(p,"采样页连续取景"+(reduceMotion?"   /   已关闭":"   /   已开启"),"换页前标出目标，跟随真实栅区。采样页内可按 Ctrl+9 单独设定。",()=>{
            CloseSheet();reduceMotion=!reduceMotion;if(reduceMotion){CancelSpread();CancelEndpoint();}StopTravel();
        },!reduceMotion);
        DocLine(p,"仅在播放中","观赏时可在第四层全片缓慢转动，手动拖拽或滚轮立即接管。逐拍翻转时可短暂显示上一次样本对中发生翻转的布线，灰紫为历史。暂停、回退、进入调试立即清除。");
        DocLine(p,"精度","数字开关与稳态样本仅用于比较逻辑。颜色和播放速度不代表电流、功耗、温升或真实传播延时。");
    }
    sealed partial class VolumeScene
    {
        public HashSet<int>? Previous{get;private set;}
        int historyStamp;
        public void RememberRoutes(){
            var old=M.Old;var value=M.V;
            Previous??=[];Previous.Clear();
            for(int n=2;n<value.Length;n++)if(old[n]!=value[n]&&M.D.NetRoutes[n].Length>0)Previous.Add(n);
            historyStamp++;
        }
        public void DropHistory(){Previous=null;historyStamp++;}
        public bool HistoryVisible=>Previous is {Count:>0}&&Tier==0&&!Plain&&Tour==null&&M.Trace==TraceView.Toggle&&M.Wave==null;
        public int HistoryPixels{get;private set;}
        void PaintHistory(Lens lens){
            HistoryPixels=0;
            if(!HistoryVisible)return;
            var p=lens.P;
            // Apply a subdued optical tint strictly inside projected route
            // rectangles. Never overwrite current events or selection ink.
            int shade=(int)(163*(1-Math.Clamp((p.PixelsPerNm-.002)/.016,0,1)*.80));
            var prior=M.Old;var current=M.V;
            foreach(int n in Previous!){
                if(prior[n]!=current[n]||n==M.Net)continue;
                foreach(int id in M.D.NetRoutes[n]){
                    var r=M.D.Routes[id];if(!Films.Show(lens.Mask,r.Layer))continue;
                    var box=r.Rect;
                    double x0=p.X(box.Left),x1=p.X(box.Right),y0=p.Y(box.Top),y1=p.Y(box.Bottom);
                    int left=Math.Max(0,(int)Math.Floor(x0)),right=Math.Min(p.Width,(int)Math.Ceiling(x1));
                    int top=Math.Max(0,(int)Math.Floor(y0)),bottom=Math.Min(p.Height,(int)Math.Ceiling(y1));
                    for(int y=top;y<bottom;y++)for(int x=left;x<right;x++){
                        int k=y*p.Width+x,b=lens.Base[k];
                        int red=(b>>16)&255,green=(b>>8)&255,blue=b&255;
                        if(b!=0x0C1519){
                            red+=((9-red)*shade)>>8;green+=((30-green)*shade)>>8;blue+=((38-blue)*shade)>>8;
                        }
                        if(lens.Active[k]!=(red<<16|green<<8|blue))continue;
                        double area=(Math.Min(y+1,y1)-Math.Max(y,y0))*(Math.Min(x+1,x1)-Math.Max(x,x0));
                        int alpha=Math.Clamp((int)(area*312),0,92);
                        if(alpha==0)continue;
                        lens.Active[k]=((red+(((175-red)*alpha)>>8))<<16)|((green+(((155-green)*alpha)>>8))<<8)|(blue+(((203-blue)*alpha)>>8));
                        HistoryPixels++;
                    }
                }
            }
        }
    }
}

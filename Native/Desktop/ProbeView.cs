using ChipLab.Silicon;
using Terminal=ChipLab.Silicon.Terminal;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static string PadLabel(PadSite t)=>$"P{t.Id:D3}";
    static string PadSide(PadSite t)=>t.Side switch{"W"=>"西","S"=>"南","E"=>"东",_=>"北"};
    static string ProbeLevel(Micro m,PadSite t)=>SignalText(m,t.Net);
    void ToggleFrame(){
        if(Glass is not {Probe:not null} m)return;
        bool show=!RealLayer||!m.Probing;
        Stop();CloseSheet();
        if(!RealLayer)ChangeView(area,4,reset:false,cut:macro,bank:ramBank);
        if(Glass!=m)return;
        m.Wire=null;m.Probing=show;m.SiteId=0;m.PortFocus=-1;m.LayerMenu=false;m.DeviceMode=false;
        if(show){m.Mask|=Films.Metals;m.ShowWindows=true;}
        m.Reset();SetToolbar();Sync();
    }
    void OpenPad(Micro m,PadSite site,bool zoom=true){
        Stop();CloseSheet();
        if(!RealLayer)ChangeView(area,4,reset:false,cut:macro,bank:ramBank);
        if(Glass!=m||m.Probe==null)return;
        m.Probing=true;m.PortFocus=-1;m.SiteId=site.Id;m.LayerMenu=false;m.DeviceMode=false;
        if(zoom){
            m.Mask|=Films.Metals;m.ShowWindows=true;
            m.Frame(new Rect(0,54,Math.Max(260,scene.ActualWidth),Math.Max(210,scene.ActualHeight-100)));
            m.FrameBox(site.Window.Expand(9000),.80);
        }
        LockGlass(m,-1,net:site.Net,layer:18);
    }
    void ProbeOverview(Micro m,ProbeFrame probe){
        Pair("探针版外框",Nm(probe.Side)+" 方形",Gold);
        Pair("信号与电源",$"{m.Ports!.Signals} + {probe.Pads.Length-m.Ports.Signals} 个焊盘",Ice,false,"点击端子名可定位真实电路",TerminalView);
        Pair("焊盘间距",Nm(probe.Pitch));
        var clk=probe.Pads.FirstOrDefault(p=>p.Name=="clk")??probe.Pads.First(p=>!p.Supply);
        Op($"放大 {PadLabel(clk)}   ·   {clk.Name}",()=>OpenPad(m,clk),"probe");
        TextLine("外圈来自独立 GDS。按 K 返回核心。焊盘直连核心端子，无 I/O 缓冲和静电保护。L1 的键合与载板走线单独建模。核心时序未计入外部负载。",Sub,12.2);
    }
    void InspectPads(Micro m,Terminal pin){
        if(m.Probe is not ProbeFrame p||!p.Sites.TryGetValue(pin.Net,out var sites)){
            TextLine("本版核心的端子为外部互连接口，不含封装引线。",Dim,11.8);return;
        }
        var site=sites.FirstOrDefault(s=>s.Id==m.SiteId)??sites[0];
        Pair("裸焊盘",PadLabel(site)+"  ·  "+PadSide(site)+"侧"+(sites.Length>1?$"  ×{sites.Length}":""),Ice,false,"定位到外框",()=>OpenPad(m,site));
        if(sites.Length>1){
            int n=(Array.IndexOf(sites,site)+1)%sites.Length;
            Op("同网下一个   ·   "+PadLabel(sites[n]),()=>OpenPad(m,sites[n]),"probe");
        }
        Pair("开口 76/20",Um(site.Window.Width)+" × "+Um(site.Window.Height)+" μm");
        Pair("中心距版图原点",Um(site.Window.X+p.DX)+", "+Um(site.Window.Y+p.DY)+" μm");
        if(site.Length>0)Pair("引线中心线",Nm(site.Length));
        Pair("顶层通孔","170   ·   VIA4");
        TextLine("M5 经 VIA4 连到 M4。金属开口和下方的导体是不同图层。此处显示核心电平，外圈负载未计入 SDF。",Sub,12);
    }
    void DrawRing(Ink i,Micro m,ProbeFrame probe){
        i.Poly(m.Corners(probe.Bounds),"","#AE9770",1.15);
        var pick=m.SiteId;
        foreach(var t in probe.Pads){
            var w=t.Window;
            var a=m.ToScreen.Transform(new Point(w.X,w.Y));
            var size=m.Scale*Math.Min(w.Width,w.Height);
            if(a.X< -size||a.X>i.W+size||a.Y< -size||a.Y>i.H+size)continue;
            bool hot=t.Net==m.Net,active=hot&&(pick==0||pick==t.Id);
            string accent=active?"#FFED9D":t.Supply?"#D9A46A":PinShade(m,t)??"#BAB68E";
            if(m.ShowWindows)i.Poly(m.Corners(w),"",active?accent:Alpha(accent,.62),active?1.7:.72);
            if(!m.Legend||!m.ShowWindows)continue;
            if(size>=44){
                double fs=Math.Clamp(size*.114,11.6,17);
                bool full=size>=100;
                double width=Math.Min(size*.86,208),height=full?55:23;
                i.Rect(a.X-width/2,a.Y-height/2,width,height,"#EA121D24",4,active?accent:null);
                i.T(PadLabel(t),a.X,a.Y-(full?25:9),full?13.5:11.7,accent,true,1,width-2,.5);
                if(full)i.T(t.Name+"   "+m.V[t.Net],a.X,a.Y-2,fs,Bright,true,1,width-6,.5);
            }else if(active){
                i.Circle(a.X,a.Y,Math.Max(size*.90,7.8),"",Gold,1.34);
            }
        }
    }
    void PackagePreview(Ink i,Micro m){
        var p=m.Probe!;
        i.Rect(0,0,600,424,"#132E32",0,"#97B7A4",2);
        i.Rect(12,12,576,400,"",8,"#518878",1.6);
        i.Rect(24,42,342,342,"#0C171B",10,"#AFBB9B",3);
        if(m.Substrate is {} model)DrawContactPlan(i,m,model,new View2D(),new(34,52,322,322));
        else ThumbnailDie(i,new(34,52,322,322),true);
        i.T("ChipLab",391,72,36,"#C2DBD3",true,2,179);
        i.T(area==Area.Cache?"LRU  /  4 WAY":C.Piped?"MIPS  /  PIPE":"MIPS  /  SINGLE",392,132,18,"#A4C0BC",true,1,180);
        i.L(393,172,557,172,"#507D73",1.8);
        i.T("SKY130",393,192,28,"#F0D7A8",true,1,178);
        i.T(m.Substrate==null?$"{p.Pads.Length}  PADS":$"LGA   {p.Pads.Length}",393,240,21,"#C5DDD1",true,1,178);
        i.T(Nm(m.Substrate?.Side??p.Side),393,273,18,"#A2C8B9",false,1,178);
        i.T(m.Substrate==null?"PROBE  /  GDS":"BOND  /  GDS",393,331,16,"#89B7AB",true,1,180);
    }
}

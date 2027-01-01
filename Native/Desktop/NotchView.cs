using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    NotchProof? aimNotch;
    void NotchDialog(){
        var panel=Sheet("同一根线也会报间距错误    /    MX1 · met3.2",
            "观察 CP0 的 EXL 改线。M3 的两个相对边属于同一个网络，弯折形成了窄凹口。左右使用同一坐标和比例，滚轮一起放大，点击固定十字线。",1090);
        try{
            var p=NotchProof.Load(Path.Combine(App.Data,"Silicon"));
            var lab=new Sketch{Height=363,InvalidateOnMove=true};
            var readout=Txt("",13,Sub,false,true);
            var refX=p.After.X;double refY=(p.Before.High+p.After.Low)*.5;
            double zoom=1;bool frozen=false,diff=false;
            double cx=refX,cy=refY;
            string natural="移动指针可读取芯片坐标。金色虚线表示从上边缘量起的 300 nm 要求。";
            void Reset(){frozen=false;zoom=1;cx=refX;cy=refY;readout.Text=natural;lab.InvalidateVisual();}
            lab.Wheel=(_,change)=>{zoom=Math.Clamp(zoom*Math.Pow(1.17,change),.72,5);lab.InvalidateVisual();};
            lab.Pan=(_,delta)=>{
                var scale=Math.Min((lab.ActualWidth-16)*.47/1390,(lab.Height-90)/1250)*zoom;
                cx=Math.Clamp(cx-delta.X/scale,refX-1000,refX+1000);cy=Math.Clamp(cy+delta.Y/scale,refY-1000,refY+1000);
                lab.InvalidateVisual();
            };
            Point held=new();
            lab.Draw=i=>{
                double w=i.W/2-6,h=i.H,scale=Math.Min((i.W-16)*.47/1390,(h-90)/1250)*zoom;
                double top=42,bottom=h-37,mid=(top+bottom)/2;
                double first=i.Pointer.X>w?w+12:0;
                Point World(Point a,double x)=>new(cx+(a.X-x-w/2)/scale,cy-(a.Y-mid)/scale);
                var probe=frozen?held:World(i.Pointer,first);
                bool show=frozen||new Rect(first,top,w,bottom-top).Contains(i.Pointer);
                string material(int[][] boxes)=>boxes.Any(b=>b[0]<=probe.X&&probe.X<b[2]&&b[1]<=probe.Y&&probe.Y<b[3])?"M3":"空隙";
                string msg=show?$"X {probe.X/1000:F4} µm     Y {probe.Y/1000:F4} µm      修复前 {material(p.PriorRects)}    修复后 {material(p.CurrentRects)}"+(frozen?"    ·    再点解除固定":""):natural;
                if(readout.Text!=msg)readout.Text=msg;
                void DrawOne(double x,bool current){
                    var gauge=current?p.After:p.Before;
                    string col=current?Mint:Red;
                    double X(double z)=>x+w/2+(z-cx)*scale;
                    double Y(double z)=>mid-(z-cy)*scale;
                    i.Rect(x,0,w,h,Bg,7,Line);
                    i.T(current?"02   修复后":"01   Magic 反例",x+15,11,13.3,col,true);
                    int margin=gauge.DistanceNm-p.RequiredNm;
                    i.T(margin>=0?$"余量 {margin} nm":$"不足 {-margin} nm",x+w-15,10,14,col,true,1,0,1);
                    var r=new Rect(x+1,top,w-2,bottom-top);
                    i.Clip(r);
                    void Copper(int[][] mask,string color){
                        foreach(var b in mask)i.Rect(X(b[0]),Y(b[3]),(b[2]-b[0])*scale,(b[3]-b[1])*scale,color);
                    }
                    if(diff){
                        Copper(current?p.PriorRects:p.CurrentRects,current?"#723D43":"#175F58");
                    }
                    Copper(current?p.CurrentRects:p.PriorRects,"#965F41");
                    // Both heights come from the exported KLayout edge witnesses.
                    var low=Y(gauge.Low);var high=Y(gauge.High);
                    double right=X(gauge.X),measure=right-64,line=Y(gauge.High-p.RequiredNm);
                    for(double left=x+12;left<x+w-12;left+=10)i.L(left,line,left+5,line,Gold,1.05);
                    foreach(var e in gauge.EdgePairs)i.L(X(e[0]),Y(e[1]),X(e[2]),Y(e[3]),Bright,2.8);
                    foreach(var y in new[]{low,high}){
                        i.L(measure-6,y,right,y,col,1.1);i.Circle(right,y,3,col);
                    }
                    i.L(measure,low,measure,high,col,1.4);
                    foreach(int s in new[]{-1,1}){
                        i.L(measure,high,measure+4*s,high+7,col,1.5);
                        i.L(measure,low,measure+4*s,low-7,col,1.5);
                    }
                    var y0=(low+high)/2;
                    i.Rect(measure-95,y0-13,84,25,"#ED0A131D",4);
                    i.T(gauge.DistanceNm+" nm",measure-52,y0-10,14.2,col,true,1,0,.5);
                    if(show){
                        var px=X(probe.X);var py=Y(probe.Y);
                        if(r.Contains(new Point(px,py))){
                            i.L(px-10,py,px+10,py,Ice,1.25);i.L(px,py-10,px,py+10,Ice,1.25);
                            i.Circle(px,py,4,"",Ice);
                        }
                    }
                    i.Pop();
                    i.Target(r,"notch."+current,()=>{
                        if(!frozen)held=World(lab.Pointer,x);
                        frozen=!frozen;lab.InvalidateVisual();
                    });
                    double length=scale>.55?100:scale>.23?250:500;
                    double dx=length*scale;
                    i.L(x+16,h-18,x+16+dx,h-18,Sub,2);
                    foreach(double xc in new[]{x+16,x+16+dx})i.L(xc,h-22,xc,h-14,Sub);
                    i.T(length+" nm",x+24+dx,h-27,12,Sub,false,1);
                    i.T((current?p.Gds:p.Previous)[..13],x+w-14,h-27,11.8,Dim,false,1,0,1);
                }
                DrawOne(0,false);DrawOne(w+12,true);
            };
            panel.Children.Add(lab);panel.Children.Add(readout.Margin(1,7,0,10));
            var toolbar=new WrapPanel();panel.Children.Add(toolbar);
            void Tools(){
                toolbar.Children.Clear();
                void Add(string title,Action act,bool active=false)=>toolbar.Children.Add(Btn(title,act,accent:active).Margin(0,0,7,5));
                Add("复位视野",Reset);Add("叠加另一版",()=>{diff=!diff;Tools();lab.InvalidateVisual();},diff);
                if(File.Exists(Optics.FileName("mx1")))Add("定位三维 M3",()=>OpenNotch(p),true);
                if(File.Exists(Path.Combine(App.Evidence,"mx1.exception.json")))Add("回到中断实验",()=>EpcTrial("mx1"));
            }
            Tools();Reset();
            DocLine(panel,"先预测，再量边",$"在左图沿上边缘向下量到 {p.RequiredNm} nm，观察标线是否落到下方金属里。下方通孔与包围金属沿 Y 负方向移动 {p.Before.Low-p.After.Low} nm 后，窄口从 {p.Before.DistanceNm} nm 扩至 {p.After.DistanceNm} nm。切到叠加图，青色为另一版新增，红色为另一版移走。",Mint);
            DocLine(panel,"连线与规则",$"{p.Signal} → {p.Head}.A    ·    分支 {p.BranchNm/1000d:F3} µm    ·    {p.ViaCount} 个通孔。修改涉及 M2、V2、M3。两版门级网表、含供电的网表、总支线长度和通孔数相同。");
            DocLine(panel,"检查范围","图中只画 EXL 新分支的 M3 掩膜增量。两版均按整片 GDS 对照八层局部掩膜。局部凹口通过仅说明这条规则在这里满足，整片 DRC、LVS 和时序另见验证记录。三维定位会切换到单周期系统。",Gold);
        }catch(Exception ex){
            if(App.Testing)throw;
            panel.Children.Add(Para("本次测量的依据未能核对。"+ex.Message,13,Red));
        }
    }

    void OpenNotch(NotchProof p){
        CloseSheet();if(quadOpen)QuadToggle();
        if(!C.Extended||C.Isolated)SetProfile(true);
        if(C.Mode!=Mode.Single)Switch(Mode.Single);
        OpenWhole();
        try{
            if(Glass==null)throw new InvalidDataException("缺少 MX1 版图");
            var point=p.Bind(Glass.D);
            VolumeOpen();QuadChoose(point.Cell,net:point.Net,chase:false);
            if(quad==null||quad.Main.D.Report.Gds!=p.Gds)throw new InvalidDataException("当前核心已变化");
            quad.Chase=false;quad.ShowLocal=false;aimNotch=p;
            scene.InvalidateVisual();
        }catch(Exception ex){
            if(App.Testing)throw;
            Sheet("M3 定位暂停",ex.Message);
        }
    }
    void FrameNotch(VolumeScene v){
        if(aimNotch is not {} p)return;
        aimNotch=null;
        if(v.M.D.Report.Gds!=p.Gds)return;
        var c=v.Camera;
        v.Chase=false;v.Ceiling=14;v.Section=0;v.Mask=VolumeStack.All;
        c.Span=2140;c.X=p.After.X;c.Y=(p.After.High+p.After.Low)*.5;
        c.Z=v.World.Profile[14].Top;c.Yaw=0;c.Pitch=14;
        Notify($"MX1  ·  {p.Signal}    M3   {p.After.DistanceNm} nm    ·    俯视可沿 Y 量测");
    }
}

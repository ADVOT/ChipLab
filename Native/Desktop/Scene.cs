using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void DrawBackground(Ink i){
        i.Rect(0,0,i.W,i.H,"#0B121C");
        if(area==Area.Board||tier==1||HasLayers&&tier==0){
            var wash=new RadialGradientBrush(B("#1C3042").Color,B("#0B121C").Color){RadiusX=.68,RadiusY=.7,GradientOrigin=new(.47,.41)};
            i.D.DrawRectangle(wash,null,new(0,0,i.W,i.H));
        }
        for(double x=i.W*.5%32;x<i.W;x+=32)
            for(double y=i.H*.5%32;y<i.H;y+=32)i.Circle(x,y,.72,"#384C6077");
        if(area==Area.Board||tier==1){
            double w=area==Area.Board?i.W*.49:i.W*.36,h=Math.Min(i.H*.35,w*.56);
            var shadow=new RadialGradientBrush(B("#9903070B").Color,B("#0003070B").Color){RadiusX=.51,RadiusY=.47};
            i.D.DrawEllipse(shadow,null,new(i.W*.49,i.H*.55),w,h);
        }
    }
    void DrawScene(Ink i){
        if(AtCarrier){CarrierCaption(i);return;}
        if(area==Area.Board||tier==1){DrawPackage(i);return;}
        if(area==Area.Ram){DrawRam(i);return;}
        if(area==Area.Time){DrawTime(i);return;}
        if(tier==0){if(quadOpen)QuadDraw(i);else DrawStack(i);return;}
        if(tier==2)DrawFloor(i);
        if(tier==3){if(IsCircuitSheet)DrawExtensionSheet(i);else if(gatePart!=null)DrawGates(i);else DrawCircuit(i);}
        if(tier==4){if(idealView)DrawTransistors(i);else DrawMicro(i);}
    }
    void Fit(){
        if(quadOpen){QuadFit(quadActive);return;}
        if(AtlasOn){ModuleFit(Atlas);return;}
        if(AtCarrier){Pose(CarrierPose.ThreeQuarter);return;}
        if(area==Area.Board||tier==1)board.Fit();
        else if(RealLayer)Glass?.Reset();
        else FitDiagram();
        scene.InvalidateVisual();
    }
    void Drag(Point pt,Vector shift){
        if(quadOpen){QuadDrag(pt,shift);return;}
        if(AtlasOn){ChartPan(pt,shift);return;}
        if(AtCarrier){
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))carrier.Move(shift);else carrier.Rotate(shift);
            return;
        }
        if(area==Area.Board||tier==1)board.Rotate(shift);
        else if(RealLayer)Glass?.Pan(shift);
        else if(tier>=2)pan+=shift;
        else if(area==Area.Time){historyDrag+=shift.X;historyRowDrag+=shift.Y;}
        scene.InvalidateVisual();
    }
    void ZoomStep(double delta)=>ZoomBy(new Point(scene.ActualWidth*.5,scene.ActualHeight*.5),delta);
    void ZoomBy(Point pt,double delta){
        if(quadOpen){QuadWheel(pt,delta);return;}
        if(AtlasOn){ChartWheel(pt,delta);return;}
        if(AtCarrier){carrier.Zoom(pt,delta);return;}
        if(area==Area.Board||tier==1)board.Zoom(delta);
        else if(area==Area.Ram){NavigateRam((int)(-Math.Sign(delta))*4);}
        else if(area==Area.Time){ScrollTime(delta);}
        else if(RealLayer&&Glass is Micro m){
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))RotateView(delta*8);
            else m.ScaleAt(pt,delta);
        }
        else if(tier>=2){
            double prev=zoom;
            zoom=Math.Clamp(zoom*Math.Pow(1.21,delta),.34,Math.Max(24,12/Math.Max(.01,baseScale)));
            var delta0=pt-center;pan=delta0-(delta0-pan)*(zoom/prev);
        }
        scene.InvalidateVisual();
    }
    void EmptyTap(Point pt,bool twice){
        if(quadOpen){QuadTap(pt,twice);return;}
        if(AtCarrier){CarrierClick(pt,twice);return;}
        if(area==Area.Board||tier==1){
            var name=board.Pick(pt);
            if(string.IsNullOrEmpty(name))return;
            if(tier==1){
                if(twice&&name.EndsWith("_Die")){ChangeView(area,4);return;}
                physical=name;inspectorScroll.ScrollToHome();Sync();return;
            }
            if(name.StartsWith("CPU_")||name.StartsWith("LID_"))OpenStudy(Area.Cpu);
            else if(name.StartsWith("CACHE_"))OpenStudy(Area.Cache);
            else if(name.StartsWith("DIMM"))ChangeView(Area.Ram);
            else Notify(name.StartsWith("BOARD_")?"主板负责供电和器件互连。点击 CPU、Cache 或内存条继续":"插座承载封装触点，将电源和信号接到板上");
            return;
        }
        if(tier==0&&HasLayers){
            int where=SliceAt(pt);if(where!=0)ChangeView(area,where);return;
        }
        if(RealLayer)PickDie(pt,twice);
        if(AtlasOn&&Atlas.Here.Kind==ChartKind.Sheet&&ChartOnPaper(pt))PickCircuit(pt,twice);
    }
    string? PointHelp(Point q){
        if(quadOpen)return QuadHint(q);
        if(AtCarrier)return CarrierHover(q);
        if(HasLayers&&tier==0){int p=SliceAt(q);return p==0?null:"放大 "+tierNames[p];}
        if(RealLayer)return DieHint(q);
        if(AtlasOn&&Atlas.Here.Kind==ChartKind.Sheet&&ChartOnPaper(q))return CircuitHint(q);
        return null;
    }
    string NowCaption(){
        if(C.End)return C.Isolated?"请求队列已完成":"程序执行完成";
        if(C.Isolated)return C.Memory.ToString();
        var s=C.Slots[focusStage];
        return s.Valid&&s.InProgram?s.Address+"    "+s.Label:s.Label;
    }
    bool BoardCacheTable=>area==Area.Board&&sidebar&&sourceTab==1;
    string BoardReading(){
        if(C.End)return C.Linked&&C.Total>0?$"Cache 命中 {C.Hits} / {C.Total}":Story();
        if(C.Isolated)return $"标签 {C.Tag}   ·   块内字 {C.WordOffset}";
        if(C.Extended&&SystemStory() is string system)return system;
        if(C.Sampling||C.Stall||C.Flush)return Story();
        var ins=C.Slots[focusStage];
        if(!ins.Valid||!ins.InProgram)return Story();
        if(focusStage==0)return "机器码  "+Hex(ins.Ir);
        if(focusStage==3&&Flow.CacheLive){
            if(BoardCacheTable)return $"标签 {C.Tag}   ·   块内字 {C.WordOffset}";
            var m=C.Memory;
            if(m.Writing)return "写入数据  "+Hex(m.Data);
            return (C.Hit?Hex(m.Address,3)+" → ":"读回数据  ")+Hex(C.CurrentData);
        }
        return Story();
    }
    string Story(){
        if(C.End)return C.Isolated?"点击编辑队列，继续访问或从头重放":"所有有效指令已经离开数据通路";
        if(C.Isolated)return $"Tag {C.Tag}   ·   组 {C.Set}   ·   块内字 {C.WordOffset}   ·   "+(C.Hit?"命中":"缺失");
        if(C.Extended&&SystemStory() is string story)return story;
        if(C.Piped&&C.Stall)return (F.Bus("WaitID")!=0?"ID 等待比较或跳转操作数":"load-use 冒险")+"，保持 PC 和 IF/ID，向 EX 插入气泡";
        if(C.Piped&&C.Flush)return "ID 确认转移，冲刷 IF 的一条指令，PC 将转到 "+Hex(F.Bus("D_Target"),4);
        if(C.Sampling)return C.WriteReg>0?$"↑ CLK   {Asm.R(C.WriteReg)} ← {Hex(C.WriteData)}":"↑ CLK   同时锁存已使能的寄存器";
        var s=C.Slots[focusStage];
        if(!s.Valid||!s.InProgram)return C.CurrentComment(focusStage);
        return focusStage switch {
            0=>"PC 送入指令存储器  ·  读出 "+Hex(s.Ir),
            1=>s.Op+"   ·   "+(C.CurrentComment(1)!=""?C.CurrentComment(1):"译码并读取寄存器堆"),
            2=>OpInfo(s.Ir),
            3=>C.Memory.Active?C.Memory+"  ·  "+CacheStatus:"本条指令不访问数据存储器",
            _=>C.WriteReg>0?Asm.R(C.WriteReg)+" ← "+Hex(C.WriteData):"本条指令不改写通用寄存器"
        };
    }
    void DrawPackage(Ink i){
        bool full=area==Area.Board;
        if(board.FacesUp)PackageInk(i,full);
        var mem=C.Memory;bool active=Flow.CacheLive;
        string color=StageColor(focusStage);
        void Edge(double x1,double y1,double z1,double x2,double y2,double z2,string col,bool hot){
            var a=board.Project(x1,y1,z1);var b=board.Project(x2,y2,z2);
            if(hot){
                using var onBoard=MaterialView();
                i.L(a,b,Alpha(col,.165),9);i.L(a,b,col,2.1);
                var middle=a+(b-a)*.52;var delta=b-a;delta.Normalize();var nn=new Vector(-delta.Y,delta.X);
                i.Poly([middle+delta*6,middle-delta*4+nn*4,middle-delta*4-nn*4],col);
                i.Circle(a.X,a.Y,3.5,col);i.Circle(b.X,b.Y,3.5,col);
            }
        }
        if(full){
            // Anchor in the blank margins of the lids, outside the logo and WAY number.
            var p=board.Project(-4.77,board.LidY,-.91);
            var c=board.Project(.35,.65,1.19);var r=board.Project(3.72,1.68,.63);
            if(!C.Isolated){
                if(mem.Reading)Edge(-1,.36,-.17,-2.29,.50,-.17,Gold,active);
                else Edge(-2.29,.50,.17,-1,.36,.17,Gold,active);
            }
            bool ram=active&&(!C.Hit||mem.Writing);
            if(mem.Writing)Edge(1,.4,.15,2.36,.68,.15,Mint,ram);else Edge(2.36,.68,.15,1,.4,.15,Mint,ram);
            // The labels stay in place as activity changes. Idle specifications
            // are available through the same targets in hover and pointer help.
            Rect cpuLabel=Rect.Empty;
            void Plaque(Point pin,Area target,string name,string detail,string tip,string accent,double frac,bool live){
                const double w=132;
                double h=detail.Length==0?36:55;
                double x=Math.Clamp(pin.X-w/2,12,Math.Max(12,i.W-w-12));
                double y=Math.Clamp(i.H*frac,58,Math.Max(58,i.H-66));
                if(target==Area.Ram&&cpuLabel.IntersectsWith(new Rect(x-6,y-6,w+12,h+12)))
                    y=cpuLabel.Bottom+8;
                var bounds=new Rect(x,y,w,h);
                if(target==Area.Cpu)cpuLabel=bounds;
                bool hover=i.Over(bounds);var glow=hover||live?accent:Sub;
                var end=new Point(x+w/2,y<pin.Y?y+h:y);
                i.L(pin,end,Alpha(glow,.73),1.2);
                i.Circle(pin.X,pin.Y,10,Alpha(glow,.17));i.Circle(pin.X,pin.Y,4.5,Bg,glow,2.2);
                i.Rect(x,y,w,h,LightMode?Alpha(Pane,.975):"#F0121E2A",6,hover?glow:live?Alpha(glow,.66):Line2,1.1);
                i.T(name,x+12,y+7,14.5,glow,true);
                if(detail.Length>0)i.T(detail,x+12,y+30,11.9,Sub,false,0,w-18);
                i.T("↗",x+w-12,y+7,14,glow,true,0,0,1);
                i.Target(bounds,"open-"+target,()=>OpenStudy(target),tip);
            }
            if(!C.Isolated)Plaque(p,Area.Cpu,"CPU","",
                "32 位 MIPS · "+ModeName+"  /  PC "+Hex(F.Pc,4)+"\n点开四层。主板用来说明部件关系，实际芯片版图在第 04 层。",color,.177,!C.End);
            Plaque(c,Area.Cache,"Cache",!C.Linked?"已旁路":active&&!BoardCacheTable?$"{CacheStatus} · 组 {C.Set} / 路 {C.Way}":"",
                "4 组 × 4 路，每块 16 B，按 LRU 替换。\n"+(C.Linked?"点开四层，查看命中与替换。":"当前使用原图 DM，访问不经过 Cache。"),Gold,.756,active);
            Plaque(r,Area.Ram,C.Linked?"主存":"原图 DM",ram&&C.Linked&&!BoardCacheTable&&!C.Isolated?Hex(mem.Address,3)+"  ·  "+mem.Op:"",
                (C.Linked?"4 KiB 主存":"128 B 数据存储器")+"，每字 32 位。\n点开阵列，按字节地址查找数据。",Mint,.126,ram&&C.Linked);
            if(!C.Isolated&&training==null)PracticeEntry(i);
            return;
        }
        bool cpu=area==Area.Cpu;
        i.T(cpu?"中央处理器":"四路组相联 Cache",21,19,19,Bright,true);
        void Note(double x,double y,double z,double sx,double sy,string text,string key,string ink){
            var point=board.Project(x,y,z);
            double w=22+text.Length*13,h=28;
            double px=Math.Clamp(i.W*sx-w/2,10,Math.Max(10,i.W-w-10)),py=Math.Clamp(i.H*sy,10,i.H-35);
            var r=new Rect(px,py,w,h);bool on=physical==key||i.Over(r);
            i.Poly([point,new(px+w/2,py+h/2)],"",Alpha(ink,.8),1.2,false);i.Circle(point.X,point.Y,4,ink,Bg);
            i.Rect(px,py,w,h,on?Lift:Pane,5,on?ink:Line2);
            i.T(text,px+w*.5,py+5,12.3,ink,true,0,0,.5);
            i.Target(r,"pkg"+key,()=>{physical=key;inspectorScroll.ScrollToHome();Sync();},"了解"+text);
        }
        if(cpu){
            Note(-2.86,board.LidY,-.96,.76,.133,"散热顶盖","LID_Aluminum",Ice);
            Note(-5.15,.48,1.21,.14,.732,"封装基板","CPU_Green",Mint);
            Note(-2.85,.48,1.47,.79,.804,"连接触点","CPU_Gold",Gold);
            if(board.LidRaised)Note(-3.82,.64,.57,.18,.47,"硅裸片","CPU_Die",Lilac);
        }else{
            if(board.LidRaised)Note(-.42,board.LidY-.32,-.45,.23,.15,"LRU 裸片","CACHE_Die",Lilac);
            else Note(-.4,.65,-.9,.2,.206,"四路示意","CACHE_BlackChip",Mint);
            Note(.73,.6,1.04,.83,.72,"芯片引脚","CACHE_Gold",Gold);
            Note(-.94,.32,1.42,.2,.79,"载板","CACHE_FR4",Ice);
        }
        i.Rect(16,i.H-46,i.W-32,32,"#DC101A24",6,Line);
        string activity=cpu?NowCaption():mem.Active&&C.Linked?$"{CacheStatus}   ·   {mem}   ·   组 {C.Set} / Way {C.Way}":"当前没有 Cache 读写";
        i.Circle(32,i.H-30,3,cpu?!C.End?color:Dim:active?Gold:Dim);
        i.T(activity,44,i.H-40,13,Sub,false,1,i.W-66);
    }
    double zoom=1,baseScale=1;
    Point center,modelCenter;
    Vector pan;
    double Scale=>baseScale*zoom;
    double diagramAngle;
    readonly Dictionary<(string,Area,int,string),(double Zoom,Vector Pan,double Angle)> savedViews=[];
    (string,Area,int,string) ViewKey=>(SourceId,area,tier,SystemFloor?"system":IsCircuitSheet?"system-sheet":tier==3?gatePart?.Path??circuit.Path:"");
    void SaveDiagram(){
        if(tier==2||tier==3)savedViews[ViewKey]=(zoom,pan,diagramAngle);
    }
    void RestoreDiagram(){
        if((tier==2||tier==3)&&savedViews.TryGetValue(ViewKey,out var view))
            (zoom,pan,diagramAngle)=view;
    }
    void FitDiagram(){zoom=1;pan=new();diagramAngle=0;pendingPart=null;}
    void RotateDiagram(double plus){
        if(AtlasOn){ChartTurn(plus);return;}
        if(tier is not (2 or 3))return;
        diagramAngle=(diagramAngle+plus+360)%360;
        var r=Matrix.Identity;r.Rotate(plus);
        pan=r.Transform(pan);scene.InvalidateVisual();
    }
    Point Map(Point p)=>MapMatrix().Transform(p);
    Rect Map(Rect r)=>Rect.Transform(r,MapMatrix());
    Point Unmap(Point q){var t=MapMatrix();t.Invert();return t.Transform(q);}
    void SetMap(Rect src,Rect dest){
        center=new(dest.X+dest.Width/2,dest.Y+dest.Height/2);
        modelCenter=new(src.X+src.Width/2,src.Y+src.Height/2);
        if(diagramAngle is 90 or 270)baseScale=Math.Max(.001,Math.Min(dest.Width/src.Height,dest.Height/src.Width));
        else baseScale=Math.Max(.001,Math.Min(dest.Width/src.Width,dest.Height/src.Height));
    }
    Matrix MapMatrix(){
        Matrix m=new(Scale,0,0,Scale,center.X+pan.X-modelCenter.X*Scale,center.Y+pan.Y-modelCenter.Y*Scale);
        if(diagramAngle!=0)m.RotateAt(diagramAngle,center.X+pan.X,center.Y+pan.Y);
        return m;
    }
    void Attach(Ink i,Rect box,string key,Action tap,string help,Action? twice=null){
        Rect world=Map(box);
        if(!world.IntersectsWith(new Rect(0,0,i.W,i.H)))return;
        i.Target(world,key,tap,help,twice);
    }
}

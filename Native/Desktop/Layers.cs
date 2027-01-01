using System.Windows.Media.Animation;
using System.Diagnostics;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static readonly DependencyProperty spread=DependencyProperty.Register("Spread",typeof(double),typeof(Shell),
        new PropertyMetadata(1d,(o,_)=>((Shell)o).scene.InvalidateVisual()));
    double Spread=>(double)GetValue(spread);
    readonly Dictionary<int,Matrix> sliceMatrices=[];
    const double PlaneW=600,PlaneH=424;
    int spreadGeneration;
    DispatcherTimer? spreadTimer;
    bool waitingForStack,spreading;
    void CancelSpread(){
        spreadGeneration++;spreadTimer?.Stop();spreadTimer=null;
        if(waitingForStack||spreading){
            waitingForStack=spreading=false;
            SetValue(spread,1d);
        }
        ClearSpreadPlanes();
    }
    void Explode(){
        CancelSpread();
        if(App.Testing||!SystemParameters.ClientAreaAnimation||reduceMotion||training is {Busy:true})return;
        // Do not spend the animation on cold loading. Start with one complete
        // compact scene, including its real anchors and picking matrices.
        waitingForStack=true;SetValue(spread,.14d);scene.InvalidateVisual();
        journeyReview?.Mark("compact");
    }
    void StartAfterStack(){
        if(!waitingForStack)return;
        int stamp=spreadGeneration;
        waitingForStack=false;spreading=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render,()=>{
            if(stamp!=spreadGeneration)return;
            if(released||!IsVisible||!quadOpen||space!=SpaceMode.Stack||reduceMotion||!SystemParameters.ClientAreaAnimation){
                CancelSpread();return;
            }
            // The compositor animation clock can advance in large jumps
            // on a throttled display. Drive the real positions and hit tests
            // together. A missed tick must not skip the whole explanation.
            const double duration=460;
            var ease=new CubicEase{EasingMode=EasingMode.EaseInOut};
            var timer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
            long prior=Stopwatch.GetTimestamp();
            double elapsed=0;
            timer.Tick+=(_,_)=>{
                if(stamp!=spreadGeneration){timer.Stop();return;}
                if(released||!IsVisible||!quadOpen||space!=SpaceMode.Stack||reduceMotion||!SystemParameters.ClientAreaAnimation){
                    CancelSpread();return;
                }
                long now=Stopwatch.GetTimestamp();
                elapsed+=Math.Min(48,Stopwatch.GetElapsedTime(prior,now).TotalMilliseconds);
                prior=now;
                if(elapsed<duration){
                    SetValue(spread,.14+.86*ease.Ease(elapsed/duration));
                    return;
                }
                timer.Stop();spreadTimer=null;
                spreading=false;ClearSpreadPlanes();
                SetValue(spread,1d);scene.InvalidateVisual();
                journeyReview?.Mark("settled");
            };
            spreadTimer=timer;
            journeyReview?.Mark("motion");timer.Start();
        });
    }
    int SliceAt(Point pointer){
        for(int k=1;k<=4;k++){
            if(!sliceMatrices.TryGetValue(k,out var m)||!m.HasInverse)continue;
            m.Invert();var local=m.Transform(pointer);
            if(local.X>=-3&&local.X<PlaneW+3&&local.Y>=-5&&local.Y<PlaneH+18)return k;
        }
        return 0;
    }
    int FindLive(){
        var b=RootBlock;
        if(AutoTarget is {} a){
            if(a.Boundary&&a.Role==TargetRole.Read&&a.Port.StartsWith("rd_data["))
                return F.Drivers[F.Source.Link!.Output[a.Lane]];
            return a.Unit;
        }
        if(area==Area.Cpu&&C.Extended&&(F.Sys("trap")!=0||F.Sys("priv")!=0||C.Held||focusStage==3&&F.Sys("tlb_lookup")!=0)){
            var system=SystemFocus();int id=Flow.FindCell(system);if(id>=0)return id;
        }
        var part=FocusPart(b);
        if(part!=null){
            int hit=Flow.FindCell(part);
            if(hit>=0&&(Flow.Live(Flow.Units[hit])||!Enumerable.Range(b.First,b.End-b.First).Any(k=>Flow.Live(Flow.Units[k]))))return hit;
        }
        int candidate=-1;
        for(int j=b.First;j<b.End;j++){
            if(Flow.Primary(Flow.Units[j]))return j;
            if(candidate<0&&Flow.Live(Flow.Units[j]))candidate=j;
        }
        return candidate>=0?candidate:b.First;
    }
    Part? FocusPart(Block b){
        if(b==F.Cache)return C.Group.Owner;
        if(b==F.Cpu&&AutoTarget is {} target){
            if(target.Role==TargetRole.Quiet)return null;
            if(target.Role==TargetRole.Register)return b.Sub("GRF-32");
            if(target.Memory)return b.Sub("DM");
        }
        if(!C.Isolated&&b==F.Cpu){
            string name=focusStage switch{
                0=>"IM",1=>C.Piped&&Asm.Type(C.Slots[1].Ir)>=8?"NPC":"Controller",2=>!C.Piped&&Asm.Type(C.Slots[2].Ir)>=8?"NPC":"ALU",
                3=>C.Memory.Active?"DM":"ALU",_=>C.WriteReg>0?"GRF-32":"PC"
            };
            var q=b.Sub(name);if(Flow.Live(q)||!C.Piped||tier==2)return q;
        }
        return b.Parts.Where(p=>p.Count>0).OrderByDescending(q=>Flow.Primary(Flow.Parts[q.Id])).ThenByDescending(q=>Flow.Counts[q.Id]).FirstOrDefault();
    }
    void DrawStack(Ink i){
        bool cpu=area==Area.Cpu;bool lit=cpu?!C.End:Flow.CacheLive;
        string hot=cpu?StageColor(focusStage):Gold;
        double margin=Math.Clamp(i.W*.036,20,51);
        double left=margin,top=i.H>525?89:60,bottom=i.H>525?68:44;
        double avail=i.H-top-bottom,step=avail/4;
        double width=Math.Min(i.W*.56,step*4.03);
        double depth=Math.Min(width*.354,step*1.05);
        double thick=Math.Clamp(depth*.085,7,17);
        double right=Math.Max(i.W*.615,(i.W+width)*.5-103);
        double cx=Math.Min(i.W*.331,right-width*.5-32),cy=top+avail/2;
        int highlight=SliceAt(i.Pointer);
        if(highlight!=0&&i.Pointer.X>right)highlight=0;
        if(i.Surface?.HoverKey.StartsWith("slice-")==true)int.TryParse(i.Surface.HoverKey[6..],out highlight);
        i.T(cpu?"CPU":"Cache",left,16,24,Bright,true,2);
        double titleLen=cpu?61:85;
        i.T(cpu?ModeName+"   /   32 bit":"4 组 × 4 路   /   16 B 每块",left+titleLen,24,13,Sub);
        i.T("四层联动",i.W-margin,23,13.5,lit?Mint:Sub,true,0,0,1);
        i.Circle(i.W-margin-67,33,3.6,lit?Mint:Dim);
        if(i.H>525)i.T(RootBlock.SheetFile().Original,left,52,12.4,Sub,false,1,i.W-2*margin);
        double h=cy+1.5*step+depth*.4;
        var shadow=new RadialGradientBrush(B("#9B010303").Color,B("#00000000").Color);
        i.D.DrawEllipse(shadow,null,new Point(cx,h),width*.63,depth*.58);
        double atTop=cy-1.5*step,atLow=cy+1.5*step;
        foreach(double x in new[]{cx-width*.47,cx+width*.47})
            for(double y=atTop;y<atLow;y+=8)i.L(x,y,x,y+3,"#485B70",.83);
        var anchor=new Point[5];double z=Spread;
        for(int k=4;k>=1;k--){
            double y=cy+(k-2.5)*(thick+(step-thick)*z);
            double w=width;if(highlight==k)w*=1.035;
            var m=new Matrix(.64*w/PlaneW,-.43*depth/PlaneW,.36*w/PlaneH,.57*depth/PlaneH,cx-.5*w,y-.07*depth);
            sliceMatrices[k]=m;
            var a=m.Transform(new Point(0,0));var b=m.Transform(new Point(PlaneW,0));var c=m.Transform(new Point(PlaneW,PlaneH));var d=m.Transform(new Point(0,PlaneH));
            var dir=new Vector(0,thick);
            anchor[k]=c;
            string edge=tierColors[k];
            i.Poly([a,b,c,d],"",Alpha(edge,highlight==k?.28:.07),highlight==k?9:5.5);
            i.Poly([a,d,d+dir,a+dir],k==1?"#28545B":"#1E3748","#567489",.9);
            i.Poly([d,c,c+dir,d+dir],k==1?"#153A43":"#102635","#395A70",.85);
            i.Transform(m);
            DrawPlane(i,k,lit,hot);
            i.Pop();
            i.Poly([a,b,c,d],"",highlight==k?Bright:Alpha(edge,.78),highlight==k?1.9:1.15);
            if(lit){
                var p=d+(c-d)*(.12+.158*(C.Isolated?C.WordOffset:C.Scope));
                var to=p+(c-d)*.09;
                i.L(p,to,Alpha(hot,.35),7.5);i.L(p,to,hot,2.8);
            }
        }
        double titleX=Math.Max(right,i.W*.626),maxWidth=i.W-titleX-margin;
        int live=FindLive();
        bool valid=live>=0&&Flow.Live(Flow.Units[live]);
        string value=cpu?NowCaption():!C.Linked?"原版 DM 已直连":memHint();
        string memHint()=>C.Memory.Active?$"{C.Memory.Op} {Hex(C.Memory.Address,3)}  /  {CacheStatus}":"空闲，等待访存指令";
        var current=FocusPart(RootBlock);
        string[] english=["","PACKAGE","FUNCTIONAL BLOCKS","LOGISIM","SKY130 HD    /    GDSII"];
        string[] lines=["",value,cpu?(current?.Name??"CPU")+"   ·   "+StageName:C.Memory.Active?$"Tag {C.Tag}   /   组 {C.Set}   /   路 {C.Way}":"比较标签 · LRU · 数据阵列",
            RootBlock.Layout.Name+"   ·   "+Dotted(RootBlock.Drawn().Length)+" 个顶层元件",
            PhysicalSummary];
        for(int k=1;k<=4;k++){
            int layer=k;string tint=tierColors[k];
            double y=cy+(k-2.5)*step;
            var r=new Rect(titleX-12,y-step*.43,maxWidth+22,step*.86);
            bool over=highlight==k;
            if(over)i.Rect(r.X,r.Y,r.Width,r.Height,Alpha(tint,.064),9,Alpha(tint,.42));
            var p=anchor[k];double pinY=y+3;
            i.Poly([p,new(p.X+10,p.Y),new(titleX-25,pinY),new(titleX-12,pinY)],"",Alpha(tint,over?.96:.51),1.2,false);
            i.Circle(p.X,p.Y,3.4,tint);i.Circle(titleX-11,pinY,2,tint);
            bool tall=step>102;
            double sy=y-(tall?33:22);
            if(tall)i.T(english[k],titleX,sy-2,11.3,tint,true,1);
            i.T("0"+k,titleX,sy+(tall?19:0),18,tint,true,1);
            i.T(tierNames[k],titleX+36,sy+(tall?16:-3),17.5,Bright,true);
            i.T("↗",i.W-margin,sy+(tall?17:0),18,over?tint:Dim,false,0,0,1);
            i.T(lines[k],titleX,sy+(tall?49:26),12.4,Sub,false,k==1&&cpu?1:0,maxWidth);
            i.Target(r,"slice-"+k,()=>ChangeView(area,layer),"进入"+tierNames[k]+"  ·  "+k);
        }
        if(i.H>525){
            i.L(margin,i.H-44,i.W-margin,i.H-44,Line);
            i.T(Story(),margin,i.H-32,13,Sub,false,0,i.W-margin*2-190);
            i.T("CLK  "+C.Cycle.ToString("000")+"    /    "+StageName,i.W-margin,i.H-33,13.5,lit?hot:Dim,true,1,0,1);
        }
    }
    void DrawPlane(Ink i,int layer,bool live,string hot){
        bool cpu=area==Area.Cpu;
        string color=tierColors[layer];
        if(layer==1&&Glass is {Probe:not null} section){PackagePreview(i,section);return;}
        if(layer==4){
            i.Rect(0,0,PlaneW,PlaneH,"#0C171B");
            if(Glass is Micro liveDie){
                double scale=Math.Min(PlaneW/liveDie.D.Width,PlaneH/liveDie.D.Height);
                double w=liveDie.D.Width*scale,h=liveDie.D.Height*scale;
                ThumbnailDie(i,new((PlaneW-w)/2,(PlaneH-h)/2,w,h),false);
            }else ThumbnailDie(i,new(0,0,PlaneW,PlaneH),false);
            return;
        }
        i.Rect(0,0,PlaneW,PlaneH,layer==1?"#154846":layer==2?"#153630":layer==3?"#182B3B":"#222337",0,color,1.9);
        i.Rect(7,7,586,410,"",3,Alpha(color,.6),1.5);
        for(int n=0;n<4;n++){
            double x=n%2==0?17:583,y=n<2?17:407;
            i.Circle(x,y,6,"#B9965A");i.Circle(x,y,3,Bg);
        }
        if(layer==1){
            if(Glass is {} preview){
                double scale=Math.Min(362d/preview.D.Width,346d/preview.D.Height);
                var w=scale*preview.D.Width;var h=scale*preview.D.Height;
                ThumbnailDie(i,new((405-w)/2,(424-h)/2,w,h),false);
            }
            i.T(cpu?"MIPS32":"CACHE",410,139,28,Bright,true,1,167);
            i.T("核心版图",411,190,21,Ice,true,0,161);
            i.T("无焊盘数据",411,228,18,Sub,false,0,161);
        }else if(layer==2)MiniFloor(i,live);
        else if(layer==3){
            var b=RootBlock;
            var box=b.Sheet().Box;double sx=542d/box[2],sy=373d/box[3];
            i.Rect(23,21,553,382,"#0F1E2C",0,"#58738A",2);
            i.Transform(new Matrix(sx,0,0,sy,29-box[0]*sx,25-box[1]*sy));CircuitBase(i,b,false);
            PaintActiveWires(i,b,1.9/Math.Min(sx,sy),true);i.Pop();
        }
    }
    void DrawRail(Ink i){
        i.Rect(0,0,i.W,i.H,Pane);i.L(0,.5,i.W,.5,Line);
        double stride=(i.W-14)/4;
        for(int j=0;j<4;j++){
            int k=j+1;double x=7+j*stride,y=6;
            var r=new Rect(x,y,stride-4,i.H-12);
            string hue=tierColors[k];
            bool on=k==tier;
            if(on||i.Over(r))i.Rect(x,y,r.Width,r.Height,on?Alpha(hue,.10):Lift,6,on?Alpha(hue,.53):Line);
            double tw=i.W<650?34:Math.Min(59,r.Width*.35),th=Math.Min(i.H-23,tw*.685);
            double ty=(i.H-th)/2;
            i.Transform(new Matrix(tw/PlaneW,0,0,th/PlaneH,x+8,ty));
            DrawPlane(i,k,!C.End&&(area==Area.Cpu||Flow.CacheLive),StageColor(focusStage));i.Pop();
            double tx=x+17+tw;
            string t=i.W<680?new[]{"","封装","功能","电路","CMOS"}[k]:tierNames[k];
            i.T(t,tx,i.H/2-10,12.4,on?hue:Sub,on,0,Math.Max(18,r.Width-tw-19));
            i.Target(r,"layer"+k,()=>{if(tier!=k)ChangeView(area,k);},tierNames[k]+"  ·  "+k);
        }
    }
}

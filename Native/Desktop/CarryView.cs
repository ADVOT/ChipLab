using ChipLab.Silicon;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    bool ContainsAdder=>area==Area.Cpu&&!C.Isolated&&macro is "" or "alu" or "adder";
    void AdduLab(){
        Stop();CloseSheet();
        if(C.Isolated)Switch(Mode.Single);
        var ex=Asm.Demos[1];LoadProgram(CompileImage(ex.Source),ex.Title);
        systemView=false;
        while(C.Cycle<16&&!C.End&&(!C.Slots[2].InProgram||C.Slots[2].Pc!=Asm.Base+12))C.Tick();
        C.JumpScope(2);
        if(!C.Slots[2].InProgram||C.Slots[2].Op!="addu"){Notify("未能定位到示例的 EX 阶段");return;}
        ChangeView(Area.Cpu,4);Sync();CarryDialog();
    }
    void CarryDialog(){
        Stop();
        if(!ContainsAdder||Glass is not Micro m){Notify("请在 CPU、ALU 或加法器版图中查看");return;}
        if(!m.S.HasPrevious||F.Falling){
            var intro=Sheet("观察 32 位进位链","进位波形比较两个相邻的采样状态。先推进一个时钟或上升沿，再按 A。",578);
            SheetLink(intro,"载入 addu 实验","在当前架构载入程序，停在 0x7FFF FFFF + 1 的执行阶段。",AdduLab);
            return;
        }
        int k=m.Wave?.Corner??m.Corner;
        if(m.Wave!=null&&!m.Wave.Timed)k=-1;
        if(m.Wave==null&&!m.UserDelay&&k<0&&GetDelays(m))k=0;
        void Show(int corner){
            if(corner>=0&&!GetDelays(m))return;
            try{
                var w=m.Wave is {} w0&&w0.Timed==(corner>=0)&&(!w0.Timed||w0.Corner==corner)
                      ?w0:new Propagation(m.S,corner<0?null:m.Timing,Math.Max(0,corner));
                CarrySheet(m,new CarryTrace(w),Show);
            }catch(InvalidDataException ex){
                if(App.Testing)throw;
                Notify("进位波形核对未通过  ·  "+ex.Message);
            }
        }
        Show(k);
    }
    void JumpEvent(Micro m,Propagation w,int net,int group){
        Stop();CloseSheet();
        if(w.Physical!=m.S||w.Epoch!=m.S.Epoch){Notify("这一拍已改变，请重新打开波形");return;}
        if(!RealLayer)ChangeView(Area.Cpu,4,reset:false,cut:macro);
        if(m!=Glass||w.Epoch!=m.S.Epoch)return;
        m.Corner=w.Timed?w.Corner:-1;m.Wave=w;
        m.Trace=TraceView.Toggle;m.Mask=Films.Local;m.DeviceMode=true;m.LayerMenu=false;
        w.Seek(group);
        int cell=m.D.Driver[net];
        if(cell<0&&m.Ports?.Terminals.FirstOrDefault(t=>t.Net==net) is {} t){OpenTerminal(m,t);return;}
        if(cell<0){SelectNet(m,net,true);return;}
        if(m.Field.Width<100)m.Frame(new Rect(0,54,Math.Max(260,scene.ActualWidth),Math.Max(220,scene.ActualHeight-100)));
        LockGlass(m,cell,net:net,zoomIn:true);
    }
    void CarrySheet(Micro m,CarryTrace a,Action<int> onChoose){
        var w=a.Wave;var slot=C.Slots[2];
        string Unit(int time)=>w.Timed?time+" ps":"δ "+time;
        var label=w.Timed?w.Timing!.Header.Corners[w.Corner].Short:"等门延时 δ";
        var p=Sheet("ALU 进位波形    /    "+label,"",1070);
        var top=GridOf([-1,0,8,0,0],[0]);
        top.Add(Txt((slot.InProgram?slot.Address+"   "+slot.Label:"EX 空闲")+"     ·     "+Hex(a.A)+" + "+Hex(a.B)+" + "+a.Cin+" = "+Hex(a.Sum),14.1,Bright,true,true));
        top.Add(Btn("切换时序角",()=>PickTiming(onChoose),tip:"SDF 九组条件或等门延时"),1);
        top.Add(Btn("载入 addu 示例",AdduLab,tip:"在当前架构自动停到 addu 的执行阶段"),3);
        if(CanMeasure(m.D.Key))top.Add(Btn("片内瞬态 · Y",MeasureAdder).Margin(8),4);
        p.Children.Add(top);
        var lines=a.Carries.Concat(a.Sums).Where(t=>t.Present).ToArray();
        int multiple=lines.Count(t=>t.Changes.Count>1),changed=lines.Count(t=>t.Changes.Count!=0);
        int last=Math.Max(1,a.Last);
        double height=96+32*17;
        var chart=new Sketch{Height=height,InvalidateOnMove=true};
        p.Children.Add(chart.Margin(0,8));
        var hint=Txt("选中一条线或一个翻转，查看对应门和真实布线。亮色表示当前有数据依赖。",12.5,Sub,true);
        p.Children.Add(hint.Margin(0,9));
        string detail=a.Last==0?"这两次采样间没有加法输出翻转。":$"{lines.Length} 条实际输出网中，{changed} 条翻转，{multiple} 条翻转超过一次。末次发布在 {Unit(a.Last)}。";
        p.Children.Add(Para(detail+" 时间从本次输入和状态变化起算。横轴显示数字传播估计，未布线的位留空。",12.2,Sub).Margin(0,7));
        chart.Draw=i=>{
            double half=(i.W-14)*.5,dy=17;
            if(half<140)return;
            double band=half-96;
            double X(double x,int t)=>x+41+band*t/last;
            for(int c=0;c<2;c++){
                bool carry=c==0;
                var traces=carry?a.Carries:a.Sums;
                double x0=carry?0:half+14;
                string color=carry?Mint:Ice;
                i.Rect(x0,0,half,height,"#0B151E",7,"#253847");
                i.T(carry?"进位输出   C[i+1]":"和位输出   S[i]",x0+14,9,13.6,color,true);
                i.T(w.Timed?"时间  /  ns":"传播层  /  δ",x0+half-12,11,11.6,Dim,false,0,0,1);
                for(int j=0;j<=4;j++){
                    int t=(int)Math.Round(j*last/4d);
                    double u=X(x0,t);
                    i.L(u,46,u,height-28,"#273541",1);
                    i.T(w.Timed?(t*.001).ToString("0.###"):t.ToString(),u,30,11.3,Sub,false,1,0,.5);
                }
                for(int b=0;b<32;b++){
                    var t=traces[b];double y=56+b*dy;
                    var rect=new Rect(x0+4,y-dy*.5,half-8,dy);
                    bool over=i.Over(rect);
                    if(over||b%4==0)i.Rect(rect.X,rect.Y,rect.Width,rect.Height,over?"#294050":"#152330",2);
                    string name=carry?"C"+(b+1):"S"+b;
                    i.T(name,x0+10,y-7,11.7,t.Used?Bright:Dim,true,1);
                    if(!t.Present){i.T("无独立布线",x0+50,y-8,11.7,Dim);continue;}
                    string tint=t.Used?color:"#7490A1";
                    double Level(int v)=>y+(v==0?4:-4);
                    double left=X(x0,0),bottom=Level(t.Input);
                    foreach(var e in t.Changes){
                        double u=X(x0,e.Time),z=Level(e.To);
                        i.L(left,bottom,u,bottom,tint,1.25);i.L(u,bottom,u,z,tint,1.45);
                        i.Circle(u,z,1.8,t.Changes.Count>1?Gold:tint);
                        left=u;bottom=z;
                    }
                    i.L(left,bottom,X(x0,last),bottom,tint,1.25);
                    i.T(t.Final.ToString(),x0+half-10,y-7,11.7,t.Final==1?Bright:Dim,true,1,0,1);
                    if(t.Changes.Count>1)i.T("×"+t.Changes.Count,x0+half-26,y-7,10.5,Gold,true,1,0,1);
                    int time=(int)Math.Round(Math.Clamp((i.Pointer.X-X(x0,0))/band,0,1)*last);
                    var e0=t.Changes.Count==0?new GateChange(w.Count-1,last,t.Final,t.Final):t.Changes.MinBy(e=>Math.Abs(e.Time-time));
                    string state=t.Changes.Count==0?"稳定 "+t.Final:$"{e0.From} → {e0.To}    {Unit(e0.Time)}";
                    if(over&&t.Changes.Count!=0){
                        var pt=X(x0,e0.Time);
                        i.L(pt,47,pt,height-28,Alpha(Gold,.56),1);i.Circle(pt,Level(e0.To),3.6,Gold,Bright,1);
                    }
                    int group=e0.Group;
                    string info=name+"    "+state+"    /    "+m.D.Chips[t.Instance].Name+"   ·   "+m.D.Nets[t.Net];
                    i.Target(rect,"wave-"+name,()=>JumpEvent(m,w,t.Net,group),info);
                }
                i.T("0",x0+40,height-22,11.3,Sub,false,1);
                i.T(Unit(a.Last),x0+half-41,height-22,11.3,Sub,false,1,0,1);
            }
        };
        chart.MouseMove+=(_,e)=>{
            var pt=e.GetPosition(chart);
            var z=chart.Zones.FirstOrDefault(x=>x.Area.Contains(pt));
            if(z!=null)hint.Text=z.Tip;
        };
    }
}

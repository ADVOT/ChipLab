using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    sealed record MeasuredBit(Tick Edge,int S,int D,int Before,int After);
    sealed class PracticeRun(Fabric machine,Image32 image,int variant,int bit,int gate,int first,bool guided){
        public readonly Fabric Machine=machine;
        public readonly Image32 Image=image;
        public readonly int Variant=variant,Bit=bit,Gate=gate,First=first;
        public readonly bool Guided=guided;
        public int? Prediction;
        public readonly Dictionary<int,MeasuredBit> Reads=[];
        public void Reset(){Reads.Clear();Prediction=null;}
        public void Record(Computer cpu,QEstimate pick,int sel,int d,int after){
            if(pick.Machine!=Machine||pick.Unit!=Gate||cpu.History.LastOrDefault() is not {} edge||edge.Cycle!=pick.Cycle)return;
            Reads[pick.Cycle]=new(edge,sel,d,pick.Before,after);
        }
        public string Question=>Variant switch{
            1=>"第二条写 $t1，$t0["+Bit+"] 翻转几次？",
            2=>"第二条改写 0，$t0["+Bit+"] 翻转几次？",
            _=>"写两次 32，$t0["+Bit+"] 翻转几次？"
        };
    }
    PracticeRun? practice;
    PracticeRun? Practice=>practice?.Machine==F&&ReferenceEquals(practice.Image,C.Program)?practice:null;
    bool MaskedWord(int gate)=>Practice is {} p&&p.Gate==gate&&C.Retired<2&&MaskQ(gate);

    void PracticeEntry(Ink i){
        const double h=36,y=12;
        double w=Math.Min(348,i.W-28),x=i.W-w-14;
        if(w<200)return;
        bool menu=w>=310;
        var line=new Rect(x,y,w,h);
        var r=new Rect(x,y,w-(menu?58:0),h);
        i.Rect(x,y,w,h,i.Over(r)?NavFill:Pane,5,i.Over(line)?Nav:Line2);
        i.T(r.Width>=245?"写两次 32，Q 翻转几次？":"写两次 32",x+12,y+8,13.6,Bright,true,0,r.Width-84);
        i.T("将复位",r.Right-12,y+9,12.1,Gold,true,0,58,1);
        i.Target(r,"board-practice",()=>WritebackLesson(0,5,true),
            "载入写回练习，复位单周期和流水线基础核的执行进度。\n只看当前程序的电路，请点「电路原图」或按 Ctrl+L。");
        if(menu){
            i.L(r.Right,y+6,r.Right,y+h-6,Line2);
            var more=new Rect(r.Right,y,58,h);
            i.T("变式",more.Left+29,y+8,13.2,i.Over(more)?Bright:Nav,true,0,50,.5);
            i.Target(more,"board-variants",PracticeMenu,"更改一个实验条件或从管号反向追踪。打开菜单不复位。");
        }
    }
    void PracticeMenu(){
        Stop();var p=Sheet("写两次 32，Q 翻转几次？",
            "比较前两次提交。每次只改一个条件，第三条始终是 addu $t1, $t0, $t0。选实验会载入程序并复位基础核两种架构。",716,743);
        SheetLink(p,"保留进度看原图    Ctrl+L","只切换观察位置，保持程序、断点和时钟。",()=>{CloseSheet();OpenOriginal();},false,"layers");
        SectionLabel(p,(C.Piped?"五级流水线":"单周期")+"    /    预测、观察、写回");
        SheetLink(p,"原实验    两次写入 32","两条 addiu $t0, $zero, 32，观察 R8 第 5 位。",()=>WritebackLesson(0,5,true));
        SheetLink(p,"只改目的寄存器","第二条用 addiu $t1, $zero, 32，仍观察 R8 第 5 位。",()=>WritebackLesson(1,5,true));
        SheetLink(p,"只改写入数据","第二条用 addiu $t0, $zero, 0，仍观察 R8 第 5 位。",()=>WritebackLesson(2,5,true));
        SheetLink(p,"只改观察位","恢复两次写入 32。把探针移到 R8 第 4 位。",()=>WritebackLesson(0,4,true));
        SectionLabel(p,"单周期基础核    /    从实际器件开始");
        SheetLink(p,"反向追踪    cpu / T179718","从一个栅极找回控制它的网、标准单元、目标寄存器和位号。",()=>SiliconChallenge(false));
        SheetLink(p,"单次开路    cpu / T197972","切到跟踪 addu 的进位，停在 C4。预测开路影响后在独立分支验证。",()=>SiliconChallenge(true));
    }
    bool PracticePanel(DockInk t,QuadSet q,PracticeRun p,int current){
        var h=Atlas.Here;
        bool lane=h.Mark==F.Cpu.Sub("GRF-32")&&h.Lane==p.Bit&&h.Bus is [var bit]&&bit==h.Mark.Port("WD")[p.Bit];
        bool loop=h.Kind==ChartKind.Logic&&h.Gate==p.Gate;
        if(!(lane||loop)||q.Inside.Wave!=null||!q.Diagram)return false;
        if(ChartIndex()?.Loop(p.Gate) is not {} fp)return false;
        if(C.Retired>=2){
            PracticeResult(t,p,fp);return true;
        }
        if(!p.Guided)return false;
        if(C.Cycle<p.First){
            t.Line("这条指令还没到 WB。",Bright,true);
            t.Link("走到第一次写回前","resume-wb",()=>{Run(()=>C.Seek(p.First-1));FocusStage(4);});
            return true;
        }
        if(C.Retired==0&&p.Prediction==null){
            t.Line(p.Question,Bright,true,false,17);
            t.Line((C.Piped?"五级 · 当前看 WB，按 # 号区分在途指令。":"单周期 · IF 至 WB 是一拍内的五个观察点。")+
                "位号从 0 开始。先猜前两次提交期间 Q 一共翻转几次。");
            for(int times=0;times<=2;times++){
                int count=times;
                t.Link("预测翻转 "+times+" 次","turns-"+times,()=>{
                    if(p!=Practice||C.Retired!=0)return;
                    p.Prediction=count;dockScroll=0;scene.InvalidateVisual();
                });
            }
            t.Heading("观察起点");
            t.Line($"WD[{p.Bit}]  →  R8  →  $t0[{p.Bit}]    ·    位号 0 是最低位。",Nav,true);
            t.Link("换一个条件","variants",PracticeMenu);
            return true;
        }
        t.Line($"第 {C.Retired+1} 次提交前    /    观察 R8，不随写地址换位",Nav,true);
        if(F.High){
            t.Line("高相已采样。先回到低相，再预测下一次写入。");
            t.Link("走一个下降沿","fall",()=>Run(()=>OneEdge()));return true;
        }
        FlipStory(t,q,p.Gate,fp);
        t.Link("添加 Q 上升和 $t0 写回断点","pair-stops",()=>PracticeStops(p));
        t.Link("换一个条件","variants",PracticeMenu);TeachLink(t,"dff");return true;
    }
    void PracticeStops(PracticeRun p){
        var set=ChartWatch;
        void Ensure(MapStopKind kind,int[] bus,int reg,string title){
            if(!set.Items.Any(x=>x.Kind==kind&&x.Reg==reg&&x.Bus.SequenceEqual(bus)))set.Items.Add(new(kind,bus,reg,title));
        }
        Ensure(MapStopKind.Rise,[F.Units[p.Gate].Y],-1,"$t0 ["+p.Bit+"] 上升");
        Ensure(MapStopKind.Commit,[],8,"写回 $t0");
        set.Align(C);scene.InvalidateVisual();
        Notify("已添加两个断点。只统计从现在开始的执行。");
    }
    void PracticeResult(DockInk t,PracticeRun p,CircuitJoin.Feedback fp){
        // Rebuild counts from the executed prefix. A seek must never count
        // guesses or a later run as if it belonged to this circuit history.
        var pair=C.History.Where(e=>e.Committed).Take(2).ToArray();
        var writes=pair.Where(e=>e.RegisterWrite&&e.WriteReg==8).ToArray();
        if(pair.Length!=2||writes.Any(x=>x.PriorRegister==null||x.SampledRegister==null)){
            t.Line("提交记录不足，未统计翻转。");return;
        }
        uint mask=1u<<p.Bit;
        int flips=writes.Count(x=>((x.PriorRegister!.Value^x.SampledRegister!.Value)&mask)!=0);
        t.Line($"$t0 写入 {writes.Length} 次    ·    Q 翻转 {flips} 次",Bright,true,false,15.7);
        if(p.Prediction is int guessCount)t.Line($"你预测 {guessCount} 次    /    "+(flips==guessCount?"与实测一致":"沿着 S、D、Q 再核对一次"),flips==guessCount?Mint:Gold,true);
        foreach(var edge in pair){
            string row="C"+edge.Cycle+" ↑   "+(edge.RegisterWrite?Asm.R(edge.WriteReg)+" ← "+edge.WriteData:"无写入");
            if(p.Reads.TryGetValue(edge.Cycle,out var v)&&ReferenceEquals(edge,v.Edge))
                row+=$"    S {v.S}    D {v.D}    Q {v.Before}→{v.After}";
            t.Line(row,Sub,true,true,12.6);
        }
        t.Line(pair[1].WriteReg!=8?"第二条改写 $t1。R8 选择旧 Q 反馈。对照原实验，写回目的地址能解释两次相同的读数。":
            (writes.Length==2&&(writes[1].WriteData&mask)!=(writes[0].WriteData&mask))?"第二条仍选新数据，选中位从 1 降到 0。":
            "两次都选新数据。第二次 D 与旧 Q 相同，写使能有效也能保持原电平。");
        if(C.Retired==2){
            t.Link("执行第三条，核对 $t1","finish",()=>{
                if(p!=Practice||C.Retired!=2)return;
                Run(StepInstruction);dockScroll=0;
            },"沿用当前机器提交结果。",true);
        }else{
            t.Line($"实测   $t0 = {F.Gpr(8)}   ·   $t1 = {F.Gpr(9)}",Mint,true);
            t.Line("第三条将 $t0 和自己相加，结果写入 $t1。");
        }
        t.Link("换一个条件","variants",PracticeMenu);
        t.Link("沿反馈回路回到器件","mux",()=>{OpenOriginal();ChartJumpGate(Atlas,p.Gate);ChartInspectCell(Atlas,fp.Mux);});
        t.Link("查看这两拍的写回","receipts",()=>PracticeEvidence(p,fp));
        TeachLink(t,"dff");
    }
    void PracticeEvidence(PracticeRun p,CircuitJoin.Feedback fp){
        if(Practice!=p||quad==null)return;
        var m=quad.Inside;var mux=m.D.Chips[fp.Mux];var ff=m.D.Chips[fp.Dff];
        var panel=Sheet("前两次提交    /    "+ChartDestinationName(p.Gate),"沿前的 S 和 D 来自本次预测时选中的单元。寄存器实际值来自提交记录。",740);
        DocLine(panel,"选择脚",mux.Name+"."+mux.M.Pins[fp.SelPin]+"    /    "+m.S.Node(mux,fp.SelPin),MapControl);
        DocLine(panel,"存储位",ff.Name+"    /    "+m.S.Node(ff,fp.QPin),Mint);
        foreach(var e in C.History.Where(e=>e.Committed).Take(2)){
            DocLine(panel,"C"+e.Cycle+" ↑    "+Asm.R(e.WriteReg),
                e is {RegisterWrite:true,PriorRegister:uint old,SampledRegister:uint result}?Hex(old)+"  →  "+Hex(result):"未记录寄存器写入",MapWrite);
            if(p.Reads.TryGetValue(e.Cycle,out var v)&&ReferenceEquals(e,v.Edge))
                DocLine(panel,"采样",mux.Name+".S="+v.S+"    "+ff.Name+".D="+v.D+"    Q "+v.Before+" → "+v.After);
            else DocLine(panel,"单元引脚","本次未在该沿前记录门脚，可回到沿前查看。");
            int at=e.Cycle;
            SheetLink(panel,"回到 C"+at+" 沿前","回退实际机器并保留这一个观察位。",()=>{
                CloseSheet();guess=lastBit=null;Run(()=>C.Seek(at-1));FocusStage(4);OpenOriginal();ChartJumpGate(Atlas,p.Gate);ShowDock(1);
            });
        }
    }
}

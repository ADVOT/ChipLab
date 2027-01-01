using static ChipLab.Desktop.CircuitBook;
using MapDevice=ChipLab.Desktop.PipelineProjection.Device;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Only name an instruction pair when the selected, ordered bus really
    // carries that operand. Input selection alone is also possible in a bubble.
    readonly record struct ForwardLink(int Stage,int Register,uint Value);
    bool PrimaryPipe=>C.Piped&&!C.Extended&&!C.Isolated;
    bool InspectForward=>PrimaryPipe&&area==Area.Cpu&&quadOpen&&quad is {Diagram:true}&&
        (space is SpaceMode.Grid or SpaceMode.Stack||space==SpaceMode.Lead&&lead==3||
         space==SpaceMode.Full&&lead==3||space==SpaceMode.Pair&&(leftPair==3||rightPair==3))&&
        atlasView is {ModuleOpen:true,Browser.Current.Name:"Forward"}&&atlasView.Root==F.Cpu;

    ForwardLink? SelectedForward=>InspectForward?Forwarding(atlasView!,atlasView!.Browser!.Current.Pick):null;
    static string BriefNumber(uint n)=>n<100000?n.ToString():$"0x{n:X8}";
    static string PipeName(Slot slot,bool shortName=false)=>Computer.Stages[slot.Stage]+" #"+slot.Token+
        (shortName?"":" "+slot.Op);

    // Keep debug, explicit stage browsing, tracking and edge stepping independent.
    // Only the teaching view changes the observation point on a new active pair.
    void FollowReceivedOperand(){
        if(!Learning||tracked!=0||F.High||C.Scope!=0||SelectedForward==null)return;
        C.JumpScope(2);
    }
    void RevealForwardCode(){
        if(!immersive&&(!sidebar||AutoHideCode)){
            sidebar=forcedCode=true;ResizeSurface();
        }
        scrollFocus=-2;
    }
    void ShowForwardEnd(AtlasState s,ModuleFrame frame,int stage){
        if(s!=atlasView||!s.ModuleOpen||s.Browser?.Current!=frame||
            Forwarding(s,frame.Pick) is not {} pair||stage!=2&&stage!=pair.Stage)return;
        // EnterForwardMux already fitted both signals. A stage change
        // must also preserve any subsequent pan, zoom and rotation.
        FocusStage(stage);
    }
    void EnterForwardMux(AtlasState s,ModuleFrame cur){
        if(!PrimaryPipe||cur.Name!="Forward"||cur.Pick?.Shape.Name!="Multiplexer")return;
        if(Learning){
            RevealForwardCode();
            if(tracked==0&&!F.High&&Forwarding(s,cur.Pick)!=null)C.JumpScope(2);
            Sync();
        }else{listing.InvalidateVisual();stageStrip.InvalidateVisual();}
    }
    void DrawForwardLinks(Ink i,AtlasState s,ModuleFrame cur,Rect box){
        var mux=cur.Pick;
        var link=Forwarding(s,mux);
        var inputs=CurrentEx();
        bool narrow=box.Width<520;
        double size=narrow?11.5:12.5;
        i.Rect(box.X,box.Y,box.Width,box.Height,Pane);
        i.L(box.Left,box.Bottom,box.Right,box.Bottom,Line2);
        if(MapTransient||link==null){
            string label=mux?.Shape.Name=="Multiplexer"?
                ForwardRoute(mux,ChartValue(s,mux.Ports[4].Nodes)):"选 A 或 B 路的 MUX 查看前递";
            if(!MapTransient&&mux?.Shape.Name=="Multiplexer"&&ExReads(mux)&&
               ChartValue(s,mux.Ports[4].Nodes) is uint sel&&sel!=0)label="没有可核对的前递来源";
            if(mux?.Tag=="E_FB"&&inputs is {B.Use:ExUse.None} imm){
                string detail=label+"    B "+BriefNumber(imm.B.Value)+"    ALU "+imm.Equation;
                if(ChartWidth(detail,size)+20<=box.Width)label=detail;
            }
            i.T(label,box.Left+11,box.Top+(box.Height-size*1.45)*.5,size,Sub,true,0,box.Width-20);
            return;
        }
        var path=link.Value;
        double x=box.Left+6;
        void End(int stage,string key,string hint){
            var slot=C.Slots[stage];
            string text=PipeName(slot,box.Width<400);
            double w=Math.Max(narrow?65:99,ChartWidth(text,size)+22);
            var r=new Rect(x,box.Top+3,w,box.Height-6);
            bool here=C.Scope==stage;
            string tone=StageColor(stage);
            if(!here)i.Rect(r.X,r.Y,r.Width,r.Height,Alpha(tone,.045),4,Alpha(tone,.45));
            ChartButton(i,r,text,"forward-"+key,()=>ShowForwardEnd(s,cur,stage),hint+" · "+slot.Label+"。只切换观察点，保留当前时钟和位号。",here,tone,size);
            x+=w;
        }
        End(path.Stage,"from","查看提供数据的指令");
        i.T("→",x+13,box.Y+(box.Height-20)*.5,14,Mint,true,0,26,.5);x+=26;
        End(2,"to","查看收到数据的指令和执行结果");x+=11;
        string bus=path.Stage==4?"RegData":"M_Result";
        string calc=inputs switch{
            {Kind:1 or 2} ex=>"A "+BriefNumber(ex.A.Value)+(ex.Kind==1?" + B ":" − B ")+BriefNumber(ex.B.Value)+" = "+BriefNumber(ex.Result),
            {Kind:7} sw=>"地址 "+sw.Equation+"   待存 "+BriefNumber(sw.B.Value),
            {Kind:3 or 4 or 6} imm=>(imm.Kind==6?"地址 ":"ALU ")+imm.Equation,
            _=>(mux!.Tag=="E_FA"?"A":"B")+"  "+Asm.R(path.Register)+" = "+BriefNumber(path.Value)
        };
        string origin=bus+" "+BriefNumber(path.Value);
        double room=box.Right-x-6;
        string cue=ForwardCue(inputs);
        if(cue!=""&&inputs is {} shown){
            // One fixed-height strip at every stage, so the chip camera
            // and diagram extents cannot move when this cue disappears.
            string tiny=PipeName(C.Slots[C.Scope],true)+" · 点 "+PipeName(C.Slots[2],true);
            string prompt=cue;
            if(ChartWidth(prompt,size)+10>room)prompt=tiny+" 看"+shown.ForwardValues;
            if(ChartWidth(prompt,size)+10>room)prompt=tiny;
            double used=Math.Min(room,ChartWidth(prompt,size)+10);
            var hit=new Rect(x,box.Top+3,used,box.Height-6);
            if(i.Over(hit))i.Rect(x,hit.Top,used,hit.Height,NavFill,3);
            i.T(prompt,x+3,box.Y+(box.Height-size*1.45)*.5,size,Nav,true,0,used-6);
            i.Target(hit,"map-forward-cue",()=>ShowForwardEnd(s,cur,2),cue+"。保留当前时钟、位号和镜头。",caption:prompt);
            x+=used+9;room=box.Right-x-6;
            if(ChartWidth(shown.Equation,size)+8<=room)
                i.T(shown.Equation,x,box.Y+(box.Height-size*1.45)*.5,size,Bright,true,1,room);
            return;
        }
        string reading=origin+"     "+calc;
        if(ChartWidth(reading,size)+8>room)reading=calc;
        if(ChartWidth(reading,size)+8>room)reading=origin;
        if(room>20)i.T(reading,x,box.Y+(box.Height-size*1.45)*.5,size,Bright,true,1,room);
    }
    bool GrfEnabled=>C.Committing&&C.Writing&&C.WriteReg>0;
    // The bus is a combinational observation. An edge receipt comes only from
    // the committed history, never from the candidate now appearing on WD.
    string PipelineReceipt(bool compact){
        if(MapTransient)return "传播中 · 端口电平";
        if(F.High&&C.History.LastOrDefault() is {} prior){
            string prefix="C"+prior.Cycle+" ↑  ";
            if(prior.Committed&&prior.WriteReg>0&&prior.SampledRegister is uint value)
                return prefix+"已写入 "+Asm.R(prior.WriteReg)+" ← "+BriefNumber(value);
            return prefix+"未写寄存器";
        }
        string stage=C.Slots[4] is {Valid:true,InProgram:true} wb?PipeName(wb,compact):"WB 空槽";
        return stage+"   "+(GrfEnabled?"待写 "+Asm.R(C.WriteReg)+" ← "+BriefNumber(C.WriteData):"本拍不写寄存器");
    }
    // Use an existing sheet background. Unregistered near-white colours
    // are treated as foreground ink by the light theme.
    static string ReadingFill(bool paper)=>paper?"#F0F8FA":Pane;
    static string InactivePortInk(bool paper)=>paper?"#3B556D":"#B2C5CC";
    bool DrawWritePort(Ink i,View2D v,MapDevice[] devices,List<Rect> occupied,bool paper){
        // RegData comes from MEM/WB. The separate Writeback box only
        // computes permission. Attach this reading at the actual GRF input.
        var file=devices.FirstOrDefault(d=>d.Shape.Name=="RegisterFile");
        var signal=file?.Ports.FirstOrDefault(p=>!p.Output&&p.Label=="RegData"&&SameBus(p.Nodes,F.Cpu.Bus("RegData")));
        if(file==null||signal==null)return false;
        var t=v.Transform.Transform(signal.At);
        if(!v.Area.Contains(t))return false;
        string text=GrfEnabled?"待写 "+Asm.R(C.WriteReg)+" ← "+BriefNumber(C.WriteData):"本拍不写寄存器";
        string c=GrfEnabled?MapPending(paper):InactivePortInk(paper);
        double fs=v.Area.Width>=800?12.8:11.6;
        double w=ChartWidth(text,fs)+20;
        double x=Math.Clamp(t.X,v.Area.Left+w*.5+4,v.Area.Right-w*.5-4);
        var r=Rect.Transform(file.Frame,v.Transform);
        var a=ChartLabelSpace(occupied,v.Area,w,24,new(x-w*.5-13,r.Bottom+33),new(x,r.Bottom+32),
            new(x-w*.5-13,r.Bottom+60),new(x,r.Top-42));
        if(a.IsEmpty)return false;
        double end=Math.Clamp(t.X,a.X+9,a.Right-9);
        i.L(t.X,t.Y,end,a.Bottom<t.Y?a.Bottom:a.Top,c,1.15);
        i.Circle(t.X,t.Y,2.9,c,paper?"#FFFFFF":Bg,1);
        i.Rect(a.X,a.Y,w,a.Height,ReadingFill(paper),4,Alpha(c,.64));
        i.T(text,a.X+w*.5,a.Y+(a.Height-fs*1.45)*.5,fs,c,true,0,w-6,.5);
        i.Target(a,"map-write-port",()=>FocusStage(4),
            "查看当前 WB 指令。RegData 是写口电平，仍须有效写使能、非零目的寄存器和上升沿才能更新。",caption:text);
        return true;
    }
    void DrawPipeStatus(Ink i,Rect rect,bool showMemory,bool atPort){
        bool small=rect.Width<545;
        var title=PipelineReceipt(small);
        string levels="RegData "+BriefNumber(F.Pin("RegData"))+"   RegWrite "+F.Pin("RegWrite");
        if(atPort){
            string who=C.Slots[4] is {Valid:true,InProgram:true} slot?PipeName(slot,small):"WB 空槽";
            title=who+"     "+levels;
        }
        string color=MapTransient?Sub:F.High?Mint:GrfEnabled?MapWrite:Sub;
        double size=small?11.5:12.4;
        var width=ChartWidth(title,size)+30;
        double x=rect.Right-width-6;
        i.Rect(rect.X,rect.Y,rect.Width,rect.Height,Pane);
        i.L(rect.X,rect.Bottom,rect.Right,rect.Bottom,Line2);
        double y=rect.Top+(rect.Height-size*1.45)*.5;
        i.Rect(x,rect.Top+4,width,rect.Height-8,Alpha(color,.085),4);
        i.T(title,x+width*.5,y,size,color,true,0,width-5,.5);
        string current=atPort?"":levels;
        if(F.High)current="C"+C.Cycle+" 端口   "+current;
        if(showMemory&&!F.High&&C.Slots[3] is {Valid:true,InProgram:true} mem&&C.Memory.Reading){
            string text=PipeName(mem,small)+"  读回 "+BriefNumber(F.Bus("M_RD"));
            current=!atPort&&ChartWidth(text+"      "+current,size)<x-rect.Left-22?text+"      "+current:text;
        }
        if(MapTransient)current="RegData  "+ChartText(Atlas,F.Cpu.Bus("RegData"));
        double available=x-rect.Left-14;
        if(current.Length!=0&&available>=ChartWidth(current,size))i.T(current,rect.Left+9,y,size,Sub,false,0,available);
    }
}

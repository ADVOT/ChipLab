using MapDevice=ChipLab.Desktop.PipelineProjection.Device;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // A switch may present a perfectly real value for a register that this
    // instruction doesn't read. sw consumes B, but not as an ALU operand.
    enum ExUse { None, Alu, Store, Coprocessor }
    ExUse UseInEx(string lane){
        var ex=C.Slots[2];
        if(!ex.Valid||!ex.InProgram)return ExUse.None;
        int kind=Asm.CorePath(ex.Ir,C.Extended);
        return lane switch{
            "E_FA" when kind is 1 or 2 or 3 or 4 or 6 or 7=>ExUse.Alu,
            "E_FB" when kind==7=>ExUse.Store,
            "E_FB" when kind is 1 or 2=>ExUse.Alu,
            "E_FB" when C.Extended&&(ex.Ir&0xffe00000u)==0x40800000u=>ExUse.Coprocessor,
            _=>ExUse.None
        };
    }
    bool ExReads(MapDevice mux)=>UseInEx(mux.Tag)!=ExUse.None;

    readonly record struct ExLane(ExUse Use,uint Value,uint Select,ForwardLink? Source){
        public string Producer=>Source is {} p?Computer.Stages[p.Stage]:Select==0?"ID/EX":"";
        public string Label(string lane)=>Producer==""?lane+" "+BriefNumber(Value):Producer+" → "+lane+" "+BriefNumber(Value);
    }

    // The physical circuit cascades WB then MEM. The displayed four-way
    // mux combines those two selects, with D2 and D3 both wired to MEM.
    ExLane ReadLane(bool b){
        string tag=b?"E_FB":"E_FA";
        var use=UseInEx(tag);
        uint value=F.Bus(tag);
        uint sel=(F.Bus(b?"FM_B":"FM_A")<<1)|F.Bus(b?"FW_B":"FW_A");
        var raw=new ExLane(use,value,sel,null);
        if(!PrimaryPipe||MapTransient||use==ExUse.None||sel is 0 or >3)return raw;
        int reg=(int)(C.Slots[2].Ir>>(b?16:21))&31;
        int stage=sel==1?4:3;
        if(reg==0||C.Slots[stage] is not {Valid:true,InProgram:true,Token:>0}||
           F.Bus(stage==4?"W_CAN":"M_Bypass")==0||F.Bus(stage==4?"W_Dest":"M_Dest")!=reg||
           F.Bus(stage==4?"RegData":"M_Result")!=value)return raw;
        return raw with{Source=new(stage,reg,value)};
    }
    ForwardLink? Forwarding(AtlasState s,MapDevice? mux){
        if(!PrimaryPipe||MapTransient||mux is not {Tag:"E_FA" or "E_FB",Ports.Length:6})return null;
        var lane=ReadLane(mux.Tag=="E_FB");
        if(lane.Source is not {} source||ChartValue(s,mux.Ports[4].Nodes)!=lane.Select)return null;
        var input=mux.Ports[lane.Select].Nodes;
        if(!SameBus(input,F.Cpu.Bus(source.Stage==4?"RegData":"M_Result"))||
           !SameBus(mux.Result,F.Cpu.Bus(mux.Tag))||ChartValue(s,input)!=lane.Value||
           ChartValue(s,mux.Result)!=lane.Value)return null;
        return source;
    }

    // E_OpB is downstream of the immediate selector. Read the output of
    // the ALU from the same settled frame, never recompute it in the UI.
    readonly record struct ExInputs(int Kind,ExLane A,ExLane B,uint Right,uint Result){
        public string Equation=>BriefNumber(A.Value)+(Kind switch{2=>" − ",4=>" OR ",_=>" + "})+
            BriefNumber(Right)+" = "+BriefNumber(Result);
        public string ForwardValues{
            get{
                if(A.Source is {} a&&B.Source is {} b){
                    if(B.Use==ExUse.Store)return "基址 "+BriefNumber(a.Value)+"、待存 "+BriefNumber(b.Value);
                    return a.Value==b.Value?"两路 "+BriefNumber(a.Value):"A "+BriefNumber(a.Value)+"、B "+BriefNumber(b.Value);
                }
                if(A.Source is {} left)return "A 路 "+BriefNumber(left.Value);
                if(B.Source is {} right)return (B.Use==ExUse.Store?"待存数据 ":"B 路 ")+BriefNumber(right.Value);
                return "";
            }
        }
    }
    ExInputs? CurrentEx(){
        if(!PrimaryPipe||F.High||MapTransient||C.End||C.Slots[2] is not {Valid:true,InProgram:true,Token:>0} ex)return null;
        int kind=Asm.CorePath(ex.Ir,false);
        if(kind is not (1 or 2 or 3 or 4 or 6 or 7))return null;
        var a=ReadLane(false);var b=ReadLane(true);
        bool imm=F.Bus("E_Src")!=0;
        uint right=F.Bus("E_OpB");
        if(imm!=(b.Use!=ExUse.Alu)||right!=(imm?F.Bus("E_Imm"):b.Value))return null;
        return new(kind,a,b,right,F.Bus("E_ALU"));
    }
    string? ExLesson(){
        if(CurrentEx() is not {} ex)return null;
        var (kind,a,b,right,_)=ex;
        if(b.Use==ExUse.Store)
            return "A 基址 "+ex.Equation+"\nB 路 "+BriefNumber(b.Value)+" 待存，下一拍访存。";
        if(b.Use==ExUse.Alu){
            if(a.Source==null&&b.Source==null)return null;
            return a.Label("A")+"    "+b.Label("B")+"\n"+ex.Equation;
        }
        if(b.Select==0&&a.Source==null)return null;
        string line=b.Select!=0?"B 路 "+BriefNumber(b.Value)+" 未用":a.Label("A");
        return line+"，选立即数 "+BriefNumber(right)+"\n"+(kind==6?"地址  ":"")+ex.Equation;
    }
    string ForwardCue(ExInputs? inputs){
        if(!Learning||tracked!=0||C.Scope is 2 or >=5||inputs is not {} ex||
            C.Slots[C.Scope] is not {Valid:true,InProgram:true,Token:>0} current)return "";
        string values=ex.ForwardValues;
        if(values=="")return "";
        return "正在看 "+PipeName(current,true)+"，点 "+PipeName(C.Slots[2],true)+" 看"+
            (values[0] is 'A' or 'B'?" ":"")+values;
    }
}

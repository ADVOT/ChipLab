using System.Windows.Automation;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // The optional exercise borrows chapter 10's controls, never its setup.
    // There is exactly one machine, one history and one low/high sample pair.
    sealed record FirstWrite(Computer Host,LoadWord Receipt,int Position,int Chapter,QuadSet Origin);

    LoadWord? PathReceipt(Training t){
        if(t.Detour!=null||t.Explore||t.Alert!=""||Chapter.Id!="path"||t.Step<6||!TutorChart||
            !TutorLw(4)&&!TutorLw(5)||program!=t.Program||!C.Linked||C.Hardware!=null||F.High||bitWalk!=null||
            WriteSource(10,0) is not {Token:4,Pc:0x300C,ReadCycle:4,WriteCycle:4,Register:10,
                Address:0x20,Word:21,Bit:1,Split:true,Sampled:false} load||
            load.Ir!=0x8D0A0000||load.Contact!="rd_data[0]"||quad is not {} q)return null;
        if(!StorageBit(q,VerifiedBit(q,RegisterGate(load.Register,load.Lane)),out var bit,out var net))return null;
        var low=q.Inside.Local(q.Inside.D.Chips[bit.Loop.Dff]);
        return low[net.D]==load.Bit&&low[net.Q]==0&&low[net.Clock]==0?load:null;
    }
    Receipt? CompletedPathWrite(){
        if(training is not {Busy:false,Disposed:false,Explore:false,Detour:null,Matched:true,Step:8} t||
            Chapter.Id!="path"||program!=t.Program||C.Cycle!=5||C.Retired!=4||F.Gpr(10)!=21||
            C.History.LastOrDefault() is not {} tick||ReadReceipt(tick,0) is not
                {Read:{Token:4,Pc:0x300C,Ir:0x8D0A0000,Address:0x20,Word:21,Register:10,Lane:0,
                       ReadCycle:4,WriteCycle:4,Sampled:true,Split:true}} result)return null;
        return result;
    }
    Grid WriteChoices(Training t){
        // Only the two native buttons accept input. The spotlight, prompt, and
        // the remainder of the canvas pass clicks through to the real controls.
        var row=GridOf([-1,8,-1],[33]);
        var study=Btn("追到晶体管",()=>{
            if(t.Offer is {} offer)EnterPathWrite(t,offer);
        },tip:"在沿前观察 R10[0] 的选择器、传输门和保存回路。随时按 Esc 返回。");
        study.Padding=new(5,3,5,3);study.Background=B(NavFill);study.BorderBrush=B(NavLine);
        var next=Btn("继续看结果",()=>FinishPathWrite(t),"right","跳过选做，走过本次上升沿，看 $t2 的结果。",true);
        next.Padding=new(4,3,4,3);
        AutomationProperties.SetAutomationId(study,"coach-write");
        AutomationProperties.SetAutomationId(next,"coach-commit");
        row.Add(study);row.Add(next,2);
        return row;
    }
    void FinishPathWrite(Training t){
        if(training!=t||t.Disposed||t.Busy||t.Matched||t.Offer==null||PathReceipt(t)!=t.Offer)return;
        t.Auto=t.Demonstrating=false;t.Checking=t.Due=0;
        // Stage 5 is the low observation. It never advances CLK. Run the
        // ordinary lesson action once, only from its verified pre-edge state.
        if(t.Step==7&&TutorLw(4)){
            FocusStage(5);CheckPracticeStep();
            if(!t.Matched||!TutorLw(5))return;
            NextPracticeTask();
        }
        if(t.Step!=8||t.Matched||!TutorLw(5)||PathReceipt(t)==null)return;
        TutorNext();CheckPracticeStep();scene.Focus();
    }
    void EnterPathWrite(Training t,LoadWord receipt){
        if(t!=training||t.Busy||t.Disposed||PathReceipt(t)!=receipt||quad is not {} origin)return;
        var mark=new FirstWrite(C,receipt,C.Scope,t.Lesson,origin);
        t.Busy=true;t.Spot.Hide();t.Auto=t.Demonstrating=false;t.Checking=0;
        try{
            if(!OpenWriteBit(origin,receipt,false)){
                t.Alert="未核实这次写入的采样回路，仍停在原图。";return;
            }
            t.Detour=mark;t.Lesson=Array.FindIndex(Lessons,l=>l.Id=="hold");t.Step=0;t.Matched=false;
            t.Receipt="#4  ·  PC 0x300C    地址 0x20 读回 21。rd_data[0]=1，R10[0] 的 D=1、Q=0。";
            t.Alert="";t.NudgeUntil=t.Due=0;
        }finally{
            t.Busy=false;RenderPractice();scene.Focus();
        }
    }
    void ReturnToPath(){
        if(training is not {Detour:{} mark,Disposed:false,Busy:false} t)return;
        t.Busy=true;t.Spot.Hide();t.Auto=t.Demonstrating=t.Matched=false;t.Checking=t.Due=t.NudgeUntil=0;
        try{
            if(storage!=null)LeaveStorage();
            var prior=mark.Receipt;
            bool same=mark.Host==C&&program==t.Program&&quad==mark.Origin&&TutorChart&&
                WriteSource(prior.Register,prior.Lane)==(prior with{Sampled=F.High});
            bool done=same&&F.High&&C.Retired==4&&C.Cycle==5&&F.Gpr(10)==prior.Word;
            bool waiting=same&&!F.High&&TutorLw(mark.Position);
            t.Detour=null;t.Lesson=mark.Chapter;t.Step=done||mark.Position==5?8:7;
            t.Receipt=done?"C4 上升沿已经写入 21，无需再走一沿。":"仍在 C4，D=1、Q=0。回到原图继续观察。";
            t.Alert=done||waiting?"":"来源或样本已变更。未额外走时钟，请重试本步。";
        }finally{
            t.Busy=false;scene.Focus();
        }
        if(t.Alert==""){CheckPracticeStep();if(!t.Matched)RememberStep();}
        RenderPractice();
    }
}

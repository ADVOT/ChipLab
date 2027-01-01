using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // The two published examples are deliberately bound to one exact die.
    // No cross-design T-number guesses, including across different CPU cores.
    const string LessonGds="388dcb9606cdfb8b37fb5bdbdf09f074c03d616647d771bd1a8269370a18913a";
    sealed record DeviceQuestion(Fabric Machine,Image32 Image,int Cycle,int T,int Gate,int Node,bool Fault){
        public int Choice=-1;
    }
    DeviceQuestion? challenge;
    bool CurrentQuestion(Micro m,DeviceQuestion? test)=>test!=null&&test.Machine==F&&ReferenceEquals(test.Image,C.Program)
        &&test.Cycle==C.Cycle&&!F.High&&m.Wave==null&&m.DeviceId==test.T&&m.D.Key=="cpu"&&m.D.Report.Gds==LessonGds;
    void SiliconChallenge(bool fault){
        Stop();CloseSheet();ChangeView(Area.Board);
        if(C.Extended||C.Isolated)SetProfile(false);
        Switch(Mode.Single);systemView=false;watchStart=8;
        if(!fault)WritebackLesson(0,5,false);
        else{
            var d=Asm.Demos[1];LoadProgram(Asm.Compile(d.Source),d.Title);
            C.Seek(3);C.JumpScope(2);ChangeView(Area.Cpu);Sync(true);
        }
        VolumeOpen();ShowDock(1);dockPin=false;
        if(quad is not {} q||q.Inside.D.Key!="cpu"||q.Inside.D.Report.Gds!=LessonGds||ChartIndex() is not {} index){
            Notify("当前版图与课程样本不一致，已停用按固定管号跳转。");return;
        }
        var m=q.Inside;
        int id=fault?197972:179718;
        int j=m.D.LocateDevice(id);
        if(j<0){Notify("此版图没有对应的器件。");return;}
        var c=m.D.Chips[j];int k=id-c.FirstDevice;var t=c.M.Mos[k];int gate=index.Teacher(j);
        if(fault?C.Cycle!=4||C.Slots[2].Op!="addu"||j!=QuadCarry(m,15)||!t.Conducts(m.Local(c)):
            gate<0||index.Loop(gate) is not {} loop||loop.Mux!=j||loop.SelPin!=t.Gate||ChartDestinationName(gate)!="$t0 [5]"){
            Notify("网表端点或时钟条件不一致，未启动本题。");return;
        }
        challenge=new(F,C.Program,C.Cycle,id,gate,t.Gate,fault);
        QuadChoose(j,k,c.PinNet(t.Gate),node:t.Gate);
        q.FramePair=true;InspectPairedDevice(q);scene.InvalidateVisual();
    }
    void QuestionPanel(DockInk t,QuadSet q,DeviceQuestion test){
        var m=q.Inside;var c=m.Chip!;
        int n=test.Node;var f=m.Fet!;
        string net=c.PinNet(n) is int j&&j>=0?m.D.Nets[j]:ChannelName(c.M,n);
        t.Line("cpu   /   T"+test.T+"    ·    C"+C.Cycle,Nav,true,true,14);
        if(test.Fault){
            t.Line("此刻只断开一次 D–S 通道，写回会怎样？",Bright,true,false,15.2);
            t.Line("先预测，再比较无故障、数字开路和两列条件读数。主程序停在同一拍。");
            void Trial(string title,string key,int choice)=>t.Link(title,key,()=>{
                if(!CurrentQuestion(m,test))return;
                test.Choice=choice;DeviceLab(ChannelTrial.Open,FaultExposure.OneEdge);
            });
            Trial("预测   结果不变","same",0);
            Trial("预测   有些位无法确定","unknown",1);
            Trial("预测   整个字确定为零","zero",2);
            if(test.Choice>=0&&lastFault is {} record&&record.Device==test.T&&record.Gds==LessonGds&&record.Start==C.Cycle&&
                record.Test is {Channel:ChannelTrial.Open,Exposure:FaultExposure.OneEdge}&&record.FirstVisible is {} visible)
                t.Line(TrialFeedback(visible,test),Mint,true);
        }else{
            t.Line("从这个栅极出发，哪一位会保存数据？",Bright,true,false,15.2);
            t.Line("G    "+c.Name+"."+c.M.Nodes[n]+"    /    "+net+" = "+ChannelLevel(m.Local(c)[n]),MapControl,true,true);
            t.Link("查看同一栅网与相邻支路","pins",()=>{
                OpenOriginal();ChartInspectCell(Atlas,c.Index,c.PinNet(n));ChartEndpoint(Atlas,Atlas.Here,c,m.Mos,n);ChartReality(Atlas,c.Index,m.Mos);
            });
            if(test.Choice<0){
                t.Line("找到逻辑门和后面的触发器，再选目标。");
                void Pick(int reg,int bit,int option)=>t.Link($"R{reg}  {Asm.R(reg)}  ·  第 {bit} 位","answer-"+option,()=>{
                    if(!CurrentQuestion(m,test))return;
                    test.Choice=option;scene.InvalidateVisual();
                });
                Pick(8,4,0);Pick(8,5,1);Pick(9,5,2);
            }else if(ChartIndex()?.Loop(test.Gate) is {} link){
                var ff=m.D.Chips[link.Dff];
                t.Line((test.Choice==1?"选对了    ":"沿网再看    ")+ChartDestinationName(test.Gate),test.Choice==1?Mint:Gold,true);
                t.Line(c.Name+"."+c.M.Pins[link.OutPin]+" → "+ff.Name+"."+ff.M.Pins[link.DPin]+"。数据保存在触发器。"+f.Type+" 的栅电平只决定这条开关支路能否导通。");
                t.Link("回到这位的 D、Q 与选择器","return-bit",()=>{
                    OpenOriginal();ChartJumpGate(Atlas,test.Gate);ShowDock(1);
                });
            }
        }
        t.Link("选择其他实验","variants",PracticeMenu);
        DeviceStory(t,q,true);
    }
    static string TrialFeedback(FaultCycle edge,DeviceQuestion question){
        var normal=edge.Reference.State.Data;var trial=edge.Digital.State.Data;
        bool match=question.Choice switch{0=>trial.Certain&&normal.Certain&&normal.Bits==trial.Bits,
            1=>trial.Unknown!=0&&trial.Unknown!=uint.MaxValue,2=>trial.Certain&&trial.Bits==0,_=>false};
        return (match?"预测符合":"再看故障列")+"    C"+edge.Cycle+"    正常 "+normal.Hex+"    开路 "+trial.Hex+
            "。X 标出不能唯一确定的位。逐位追踪可以核对进位及后续写回。";
    }
}

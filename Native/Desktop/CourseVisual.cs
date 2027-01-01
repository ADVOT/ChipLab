using ChipLab.Course;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    sealed partial class CourseDesk
    {
        int Visible=>Math.Min(Steps,host.ActualHeight<800?6:9);
        double TableHeight()=>48+Visible*30;
        void Diagram(Ink i){
            if(i.W<380||i.H<32)return;
            int n=Visible,first=Math.Clamp(Cursor-n/2,0,Steps-n);
            var beats=Run.Circuit?.Beats;
            bool active=beats is {Length:>0};
            int fields=active?beats![0].Inputs.Length:1;
            double result=active?Math.Clamp(i.W*.256,168,241):Math.Clamp(i.W*.286,143,270);
            double key=active?58:Math.Clamp(i.W*.18,102,165);
            double span=(i.W-key-result-18)/fields;
            if(span<=0)return;
            i.Rect(1,1,i.W-2,33,"#162534",6);i.L(1,34,i.W-1,34,Line2);
            i.T(active?"时钟":"阶段",13,8,12.6,Sub,true);
            for(int a=0;a<fields;a++){
                string title=fields==5?Computer.Stages[a]+"   "+Computer.StagesZh[a]:fields==4?"路 "+a:active?"当前指令":"过程";
                i.T(title,key+span*a+6,8,12.4,fields>1?StageColors[a]:Sub,true,0,span-6);
            }
            i.T(active?(fields==4?"访问结果":"采样事件"):"观察值",i.W-result,8,12.5,Sub,true);
            for(int row=0;row<n;row++){
                int j=row+first;double y=39+30*row;
                var hit=new Rect(4,y,i.W-8,29);
                bool here=Cursor==j;string bk=here?"#163732":i.Over(hit)?"#1B2C3B":row%2==1?"#101D2A":"#0B131D";
                i.Rect(hit.X,y,hit.Width,hit.Height,bk,3);
                if(here)i.Rect(4,y+2,3,25,Mint,1.5);
                string detail;
                if(active){
                    LabBeat b=beats![j];
                    i.T("C"+b.Cycle,14,y+5,13.6,here?Mint:Sub,true,1,key-17);
                    for(int a=0;a<fields;a++){
                        double x=key+a*span;
                        string s=b.Inputs[a];bool empty=s is "·" or "—";string c=fields>1?StageColors[a]:Ice;
                        if(fields>1&&!empty)i.Rect(x+1,y+2,span-5,24,Alpha(c,here?.14:.075),4,
                            fields==5&&b.Stalled&&a<2?Gold:null,.9);
                        i.T(s,x+7,y+5.2,13.4,empty?Dim:fields>1?c:Bright,!empty,1,span-12);
                    }
                    i.T(b.Outcome,i.W-result,y+5.4,13,b.Stalled?Gold:b.Flushed?Lilac:here?Mint:Bright,here,0,result-14);
                    detail=b.Detail+"\n"+b.Outcome;
                }else{
                    var r=Run.Rows[j];detail=r.Part+"    "+r.How+"    "+r.Result;
                    i.T(r.Part,14,y+5.3,13.1,here?Mint:Sub,true,0,key-12);
                    i.T(r.How,key+6,y+5.2,13.2,Bright,false,0,span-6);
                    string data=r.Result;
                    if(data.Length is >=2 and <=16&&data.All(c=>c is '0' or '1')&&data.Length*14<result-12){
                        for(int a=0;a<data.Length;a++){
                            double x=i.W-result+14*a;
                            i.Rect(x,y+4,12,21,data[a]=='1'?"#1D504A":"#1F2E40",2);
                            i.T(data[a].ToString(),x+2.6,y+6,12.6,data[a]=='1'?Mint:Sub,true,1);
                        }
                    }else i.T(data,i.W-result,y+5.3,13.2,here?Mint:Ice,here,0,result-15);
                }
                i.Target(hit,"lesson.step."+j,()=>Set(j),detail);
            }
            if(Steps>n){
                double fraction=(i.H-44)/Steps;
                i.Rect(i.W-6,38+first*fraction,3,n*fraction,Line2,2);
            }
        }
    }
    Shell? hardwarePreview;
    void LaunchLesson(CourseTopic t,LabRun run,int cursor)=>
        LaunchHardwarePreview(t.Title,w=>w.InstallLesson(t,run,cursor));
    void LaunchHardwarePreview(string title,Action<Shell> install){
        if(hardwarePreview is {IsVisible:true} old){
            old.FrameHost.Activate();Notify("已有一个独立电路窗口。关闭它可再查看另一个实验。");return;
        }
        var window=new WorkbenchWindow{Owner=FrameHost,Title="ChipLab   ·   课程实验   /   "+title,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        if(App.Testing){window.WindowStartupLocation=WindowStartupLocation.Manual;window.WindowState=WindowState.Normal;
            window.Left=-18000;window.Top=-18000;window.ShowInTaskbar=window.ShowActivated=false;window.Width=1450;window.Height=920;}
        hardwarePreview=window.Experiment;
        window.Closed+=(_,_)=>{hardwarePreview=null;courseDesk?.Resume();};
        // Parent Loaded fires before its child. Install after the page initializes the board.
        window.Experiment.Loaded+=(_,_)=>install(window.Experiment);
        window.Show();
    }
    void InstallLesson(CourseTopic topic,LabRun run,int cursor){
        courseLast=topic.Id;
        courseInputs[topic.Id]=run.Values;
        if(run.Circuit is {} data){
            if(data.Machine==Mode.Cache){
                Switch(Mode.Cache);
                C.SetRequests(data.Requests??throw new InvalidDataException("缺少读写请求"));
            }else{
                if(C.Extended!=data.Image.Extended)SetProfile(data.Image.Extended);
                if(C.Mode!=data.Machine)Switch(data.Machine);
                LoadProgram(data.Image,topic.Title);
            }
            C.Seek(data.Beats!=null?cursor:0);
            ChangeView(C.Isolated?Area.Cache:Area.Cpu,2);
            if(Glass!=null)SetSpace(SpaceMode.Grid,2);
            Sync(true);return;
        }
        switch(topic.Jump){
            case "gate":case "logic":OpenLogicBench(topic.Id=="mux"?7:2);break;
            case "add":OpenLogicBench(topic.Id=="ahead"?10:8);break;
            case "register":OpenLogicBench(11);break;
            case "isa":IsaProfile();break;
            case "time":ChangeView(Area.Cpu,4);StaticExplorer();break;
            case "pulse":case "alu":AdduLab();break;
            case "board":ChangeView(Area.Board);break;
            case "memory":ChangeView(Area.Ram);break;
            case "cache":Switch(Mode.Cache);ChangeView(Area.Cache,2);SetSpace(SpaceMode.Grid,2);break;
            case "irq":case "soc":case "tlb":
                StartSystem(Asm.SystemDemos[topic.Jump=="tlb"?1:0]);SetSpace(SpaceMode.Grid,2);break;
            default:
                if(topic.Jump=="pipeline")Switch(Mode.Pipeline);
                ChangeView(Area.Cpu,2);SetSpace(SpaceMode.Grid,2);break;
        }
    }
    sealed partial class CourseDesk
    {
        string RouteCaption()=>Run.Circuit!=null?"在电路中打开":Topic.Jump switch{
            "register"=>"关联 · D 触发器","add"=>"关联 · 全加器","logic" or "gate"=>"关联 · 基础门",
            "isa"=>"查看指令差异","board"=>"查看主板","time"=>"查看实测时序","pulse" or "alu"=>"关联 · addu 进位",
            "memory"=>"查看主存","irq"=>"关联 · 中断示例","tlb"=>"关联 · TLB 示例",
            "cache"=>"打开课上 Cache",_=>"查看关联电路"};
        internal void Resume(){if(send!=null)send.IsEnabled=true;lockAction=false;}
        internal void OpenHardware(){
            if(lockAction&&host.hardwarePreview is {IsVisible:true} opened){
                sourceStatus.Text="独立电路窗口已打开。关闭它后可载入另一组实验。";
                opened.FrameHost.Activate();return;
            }
            if(!EnsureCurrent())return;
            lockAction=true;
            try{
                Mouse.OverrideCursor=Cursors.Wait;
                host.LaunchLesson(Topic,Run,Cursor);
            }catch(Exception ex){Resume();sourceStatus.Text="未能载入电路。"+ex.Message;}
            finally{Mouse.OverrideCursor=null;}
        }
    }
}

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    sealed record EdgeLesson(int Demo,bool Pipe,int Cycle,int Stage,int Watch,string Title,string Question,(int Cycle,int Stage,string Label)[] Stops){
        public string Location=>(Pipe?"五级":"单周期")+"   C"+Cycle;
        public Demo Program=>Demo<0?new Demo("读取 PRId","","mfc0 $t0, PRId"):Asm.SystemDemos[Demo];
    }
    static readonly EdgeLesson[] edgeLessons=[
        new(-1,false,1,4,8,"CP0 读数会写到哪里？","比较原图 RegWrite、wb_we 和 $t0。用 F9 走一个上升沿。",[(1,4,"读 PRId")]),
        new(2,false,5,4,16,"同一个加法结果，add 和 addu 都写吗？","先看 $s0，再回到 C4 比较 $t0。检查哪个控制条件改变了。",
            [(4,4,"addu"),(5,4,"add"),(6,0,"异常入口")]),
        new(3,true,6,4,8,"总线等待了三拍，会写几次？","分开看 WB 的 ori 与 MEM 的 sw。逐拍记录寄存器和访存计数。",
            [(6,4,"首次请求"),(8,3,"再看 MEM"),(9,4,"检查两级"),(10,4,"读回记录")]),
        new(1,false,6,3,8,"TLB 未命中时，这次 sw 写进去了吗？","从虚址 0x1204 追到重试。对照 MemWrite、bus_accept 和 Cache.WE。",
            [(6,3,"首次 sw"),(7,0,"重填入口"),(13,3,"重试"),(15,3,"看握手"),(16,4,"核对记录")]),
        new(2,true,8,4,8,"后面的指令出错，前面的还能提交吗？","同一拍有两条指令。对照 MEM、WB 的编号和各自的有效位。",
            [(8,4,"看 WB"),(8,3,"看 MEM"),(9,4,"沿后")]),
        new(3,true,14,1,8,"总线等待和数据相关重叠时，哪一拍插入气泡？","看保持是否优先于 LoadUse。把 C14 和 C17 的 ID、EX 有效位放在一起比较。",
            [(14,1,"两种原因"),(16,1,"看保持"),(17,1,"释放"),(18,2,"看 EX")])
    ];
    EdgeLesson? edgeLesson;
    void EdgeExperiments(bool? separate=null){
        bool own=separate??(FrameHost.Owner==null);
        var p=Sheet("写请求何时生效？","选择一拍，先判断将发生什么。点第二层「依据」查看信号和关键拍，用 F9 走一个时钟沿。",745,785);
        p.Children.Add(Row(Choice("独立窗口",own,()=>EdgeExperiments(true)),
            Choice("本窗载入并复位",!own,()=>EdgeExperiments(false)).Margin(6)));
        p.Children.Add(Para(own?"在新窗口使用教学门级，原程序与时钟保留。按 H 可换成分片或整片网表。":
            "将在本窗载入实验，并复位系统核的单周期和五级进度。基础核程序保留。",12.5,own?Sub:Gold).Margin(0,7));
        foreach(var item in edgeLessons){
            SheetLink(p,item.Location+"    /    "+item.Title,item.Question,()=>{
                if(own)LaunchHardwarePreview(item.Title,w=>w.LoadEdgeLesson(item));
                else LoadEdgeLesson(item);
            },false,"time");
        }
        SheetLink(p,"返回实验库","只浏览题目，当前程序与拍号保持。",Demos,false,"book");
    }
    void LoadEdgeLesson(EdgeLesson lesson){
        Stop();CloseSheet();ChangeView(Area.Board);
        if(!C.Extended)SetProfile(true);
        Switch(lesson.Pipe?Mode.Pipeline:Mode.Single);
        var d=lesson.Program;
        LoadProgram(Asm.CompileSystem(d.Source),d.Title);edgeLesson=lesson;
        watchStart=lesson.Watch;systemView=false;
        C.Seek(lesson.Cycle-1);C.JumpScope(lesson.Stage);
        ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,2);ShowDock(0);
        showTimeline=lesson.Pipe;SizeWorkbench();Sync(true);
    }
    void LessonStops(StackPanel p){
        if(edgeLesson is not {} sample||!C.Extended||C.Piped!=sample.Pipe||!ReferenceEquals(C.Program,program))return;
        var row=new WrapPanel();
        foreach(var at in sample.Stops){
            row.Children.Add(Btn("C"+at.Cycle+"  "+at.Label,()=>{
                CloseSheet();
                Run(()=>{C.Seek(at.Cycle-1);C.JumpScope(at.Stage);});
                FocusStage(at.Stage);watchStart=sample is {Demo:2,Pipe:false}&&at.Cycle==4?8:sample.Watch;
                SetSpace(SpaceMode.Lead,2);Sync(true);
            },tip:"重放到 C"+at.Cycle+" 的上升沿前，保留当前时钟源。",accent:at.Cycle==C.Cycle&&C.Scope==at.Stage&&!F.High).Margin(0,3,5,0));
        }
        p.Children.Add(Para(sample.Question,13.2,Nav).Margin(0,6));
        p.Children.Add(row.Margin(0,5));
    }
}

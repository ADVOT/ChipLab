namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static string PointTitle(LoadPoint step)=>step switch{
        LoadPoint.Store=>"同址写入",LoadPoint.Read=>"命中回读",LoadPoint.WriteBus=>"选通写回总线",
        LoadPoint.Word=>"展开目的位",LoadPoint.Loop=>"反馈与新数据",LoadPoint.Before=>"上升沿之前",
        LoadPoint.After=>"采样后的 Q",LoadPoint.Sum=>"两个源操作数",_=>"加法结果提交"
    };
    string ExplainPoint(LoadLesson t,LoadPoint step){
        var a=C.Piped?t.Pipe:t.Single;
        string dest=Asm.R(a.Register),bit=dest+"["+t.Lane+"]";
        uint from=(a.Prior>>t.Lane)&1,to=(a.Loaded>>t.Lane)&1;
        return step switch{
            LoadPoint.Store=>$"sw   把 {a.Stored} 写到 {Hex(a.Address,4)}。"+(a.Stalled?"同时发生加载后使用，ID 保持。":"下一步看同址读取。"),
            LoadPoint.Read=>$"lw  从 {Hex(a.Address,4)} {(a.Hit?"命中":"缺失")}读出 {a.Loaded}。"+(a.Bubble?"EX 有一个气泡。":"接着看这份数据写到哪里。"),
            LoadPoint.WriteBus=>$"lw   读回 {Hex(a.Loaded)}  →  {dest}。上升沿之前，寄存器仍为 {a.Prior}。",
            LoadPoint.Word=>$"在 {dest} 展开位 {t.Lane}。原图的寄存器、WD 和实际存储位通过网表关联。",
            LoadPoint.Loop=>$"{bit}   S 选择 A0 或 A1 送到 D。点「采样与保持」看 Q 为什么还没变。",
            LoadPoint.Before=>$"{bit}   沿前 Q = {from}。观察输出管的共同栅，下一步核对上升沿。",
            LoadPoint.After=>$"{bit}   沿后 Q {from} → {to}。{dest} 已写为 {a.Loaded}，"+(from==to?"这一位保持。":"这一位发生翻转。"),
            LoadPoint.Sum when C.Piped=>$"addu   此时 {dest} 仍为 {a.BeforeAdd}，从 WB 前递 {a.A} 与 {a.B}，结果 {a.Y}。",
            LoadPoint.Sum=>$"addu   读两次 {dest}。{a.A} + {a.B} = {a.Y}，下一步核对 {Asm.R(a.Destination)}。",
            _=>$"addu   已提交 {Asm.R(a.Destination)} = {a.Saved}。打开双核对照，比较操作数来源。"
        };
    }
    void LessonIndex(){
        if(Tour is not {} t)return;
        var a=C.Piped?t.Pipe:t.Single;
        var p=Sheet("21 怎样变成 42？    /    "+ModeName,
            "按动态指令回看。点一项会在这个实验窗口定位到对应样本，演示中的“上一步”也能退回沿前。切换图层和缩放不走时钟。",760,795);
        ModeRow(p,("双核对照",false,LessonCompare),(t.ShowAll?"所有依赖":"单条路径",t.ShowAll,()=>{
            t.ShowAll=!t.ShowAll;CloseSheet();scene.InvalidateVisual();}),("结束导览",false,CancelLesson));
        DocLine(p,"读回位号","切换 "+Asm.R(a.Register)+" 的位号不走时钟。最后一步在 "+Asm.R(a.Destination)+" 中自动选中实际发生翻转的最低位。");
        void Lane(int n){t.Lane=n;if(OnLessonStep(t))GoToLesson(t.Index);else CloseSheet();}
        ModeRow(p,("位 0",t.Lane==0,()=>Lane(0)),("位 2",t.Lane==2,()=>Lane(2)),("位 4",t.Lane==4,()=>Lane(4)),
            ("其他位…",t.Lane is not (0 or 2 or 4),()=>Prompt("选择位号","0 至 31",t.Lane.ToString(),"定位",s=>Lane((int)Asm.Number(s,0,31)))));
        foreach(var (k,point) in t.Steps(C.Piped).Index()){
            string time=$"C{a.Cycle(point)} "+(LoadTrace.High(point)?"↑":Computer.Stages[LoadTrace.Stage(point)]);
            SheetLink(p,$"{k+1:D2}    {time}     /    {PointTitle(point)}",ExplainPoint(t,point),()=>GoToLesson(k),t.Index==k&&OnLessonStep(t));
        }
    }
    void LessonCompare(){
        if(Tour is not {} t)return;
        var s=t.Single;var r=t.Pipe;
        var p=Sheet("同一组指令，两种时序","两个教学门级实例独立从复位运行同一份程序，按真实请求、目的寄存器和动态指令提交对照。这里的对照读数取自实验副本。切换核型可以在四层窗口核查。",835,749);
        void RowOf(string name,string x,string y,bool title=false){
            var row=GridOf([126,-1,-1],[0]);
            row.Add(Txt(name,13.1,Sub,true));row.Add(Para(x,13.3,title||!C.Piped?Nav:Bright),1);row.Add(Para(y,13.3,title||C.Piped?Nav:Bright),2);
            p.Children.Add(row.Margin(0,9,0,5));
        }
        string Store(LoadTrace u)=>$"C{u.Store}    {Hex(u.Address,4)} ← {u.Stored}";
        string Read(LoadTrace u)=>$"C{u.Read}    {(u.Hit?"命中":"缺失")}    读回 {u.Loaded}";
        string Wb(LoadTrace u)=>$"C{u.Write} ↑    {Asm.R(u.Register)}  {u.Prior} → {u.Loaded}";
        string Result(LoadTrace u)=>$"C{u.Finish} ↑    {Asm.R(u.Destination)} = {u.Saved}";
        string Sum(LoadTrace u)=>$"C{u.Execute}    {u.A} + {u.B} = {u.Y}";
        RowOf("指令","单周期","五级流水线",true);
        RowOf("sw · 访存",Store(s),Store(r));
        RowOf("lw · 访存",Read(s),Read(r));
        RowOf("lw · 写回",Wb(s),Wb(r));
        RowOf("addu · EX",Sum(s),Sum(r));
        RowOf("EX 前寄存器",Asm.R(s.Register)+" = "+s.BeforeAdd,Asm.R(r.Register)+" = "+r.BeforeAdd);
        RowOf("实际来源","寄存器堆双读口",$"FW_A={r.FromA}   FW_B={r.FromB}");
        RowOf("addu · WB",Result(s),Result(r));
        DocLine(p,"为什么能读到",r.Stalled&&r.Bubble&&r.FromA==1&&r.FromB==1?
            $"C{r.Store} 发生加载后使用，C{r.Read} 的 EX 是气泡。C{r.Execute} 的 EX #{r.UsedBy} 取得 WB #{r.Token} 的两路前递，寄存器还没过沿。":
            "对照上方实际采样的冒险与前递控制，当前记录未同时确认两路 WB 前递。",Nav);
        bool ok=s.Address==r.Address&&s.Stored==r.Stored&&s.Register==r.Register&&s.Loaded==r.Loaded&&s.Saved==r.Saved&&s.Destination==r.Destination;
        DocLine(p,"对照范围",(ok?"所列访存、目的寄存器及写回值相同。":"样本存在差异，请检查程序及输入。")+"这组样本不能代替全指令集证明。",ok?Mint:Gold);
        SheetLink(p,C.Piped?"回到单周期同一步":"查看流水线同一步","按当前事件切换。单周期和流水线时钟数不同，遵循各自实际发生的顺序。",OtherTiming);
        SheetLink(p,"返回导览目录","查看全部观察点",LessonIndex);
    }
    void CancelLesson(){
        if(practiceSum){LeavePracticeSum();return;}
        Stop();CloseSheet();loadLesson=null;scene.InvalidateVisual();
    }
    void BitIndex(BitWalk trip,QuadSet q){
        var p=Sheet(BitName(trip.Bit)+"    /    位追踪","各站核对同一个寄存器位。画面间不虚构连续导线。可以随时切回来源，保留当前时钟。",740,754);
        ModeRow(p,("返回来源",false,EndBitWalk),("查看实际位置",false,()=>IdentitySheet(q)));
        string[] notes=["载板中心与外部触点","用准星标出同一位的放置位置","按物理坐标看模块归属","用逻辑示意看写回","展开原图中的寄存器",
            "查看实际选择器、反馈和触发器。点 D 可打开核实过的导体。","同时观察单元原理和实物坐标","沿实际接触查栅极","查看栅状态、导通支路和四端"];
        foreach(var (k,title) in bitStops.Index())
            SheetLink(p,$"{k+1:D2}    {title}",notes[k],()=>{CloseSheet();GoToBitStop(k);},k==trip.Page);
    }
    double GuideHeight(Ink i)=>i.H<370||i.W<400||space is SpaceMode.Full or SpaceMode.Stack||
        bitWalk==null&&Tour==null?0:i.W<910?75:52;
    void GuideStrip(Ink i,QuadSet q,double y,double height){
        var t=Tour;var trip=bitWalk;
        if(height<=0||t==null&&trip==null)return;
        bool drill=trip!=null;
        int step=trip?.Page??t!.Index;
        int count=drill?bitStops.Length:t!.Steps(C.Piped).Length;
        bool at=drill||OnLessonStep(t!);
        var stop=drill?LoadPoint.Store:t!.Steps(C.Piped)[step];
        string stem=drill?BitName(trip!.Bit)+"   ·   "+bitStops[step]:PointTitle(stop);
        string detail=drill?BitStopDescription(trip!,q):at?ExplainPoint(t!,stop):"你已离开导览样本。点「回到这步」恢复，也可以继续自由探索。";
        string title=(drill?"沿位追踪":ModeName+"  ·  21 → 42")+$"    {step+1:D2} / {count:D2}    "+stem+"    ▾";
        bool stack=height>60;
        i.Rect(0,y,i.W,height,NavFill);
        i.L(0,y+height-1,i.W,y+height-1,Line);
        bool canSee=at&&(drill?step>=5:stop is LoadPoint.Loop or LoadPoint.Before or LoadPoint.After);
        double w=(drill?295:318)+(canSee?92:0);
        double x=stack?Math.Max(6,(i.W-w)/2):i.W-w-5;
        double top=y+(stack?43:11);
        double max=(stack?i.W:x)-24;
        i.T(title,12,y+3,12.6,Nav,true,0,max);
        i.T(detail,12,y+(stack?21:23),13.1,Bright,true,0,max);
        i.Target(new(4,y+1,max+10,stack?39:height-3),"play-guide-index",()=>{if(drill)BitIndex(trip!,q);else LessonIndex();},detail+"\n打开目录，选择任意一步");
        void Control(string text,string key,double width,Action act,string note,bool active=false){
            var b=new Rect(x,top,width-4,27);x+=width;
            i.Rect(b.Left,b.Top,b.Width,b.Height,active?Nav:i.Over(b)?Line2:Pane,4,active?Nav:Line2);
            i.T(text,b.X+b.Width*.5,b.Y+4,12.3,active?Bg:Bright,true,0,b.Width-5,.5);
            i.Target(b,"play-guide-"+key,act,note,caption:text);
        }
        if(canSee)Control("采样与保持","storage",92,()=>OpenStorage(q,drill&&step>=7||stop==LoadPoint.After?3:stop==LoadPoint.Loop?0:1),
            "保持当前时刻，按实际接线展开前后两级、时钟和输出支路 · Ctrl+Shift+G");
        if(drill){
            Control("‹ 上一站","prev",71,()=>{if(step==0)EndBitWalk();else GoToBitStop(step-1);},"恢复上一位置及相机，不推进时钟");
            Control(step+1<count?"下一站 ›":"核对两管","next",79,()=>{if(step+1<count)GoToBitStop(step+1);else PairSheet(q);},"按接线深入同一位",true);
            Control("目录","menu",55,()=>BitIndex(trip!,q),"九个位置");
            Control("返回来源","back",89,EndBitWalk,"恢复原来的布局、位号和镜头，保留当前时钟");
        }else{
            Control("‹ 上一步","prev",70,()=>GoToLesson(Math.Max(0,step-1)),"退回上一个实际样本");
            Control(lessonClock.IsEnabled?"暂停":!at?"回到这步":step+1<count?"自动演示":"再看一次","run",77,()=>{
                if(!at)GoToLesson(step);else ToggleExplanations();
            },"自动逐站讲解，每步约 3.5 秒。点画面暂停。",true);
            Control(step+1<count?"下一步 ›":"从头开始","next",77,()=>GoToLesson((step+1)%count),"定位下一步，按标明的时钟回放");
            Control("双核","compare",55,LessonCompare,"对照实际写入时刻、停顿、气泡和前递");
            Control("×","quit",34,CancelLesson,practiceSum?"回到第一课的结课位置 · Esc":"结束导览，继续自由探索");
        }
        i.Rect(0,y+height-2,i.W*(step+1)/count,2,Nav);
    }
}

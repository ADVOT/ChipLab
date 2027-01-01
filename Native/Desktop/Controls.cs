using System.Windows.Controls.Primitives;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    readonly Sketch breadcrumb=new();
    UIElement Header(){
        var grid=GridOf([0,208,0,0,-1,0],[-1]);
        var stamp=new Sketch{Width=24,Height=24,IsHitTestVisible=false,Focusable=false};
        stamp.Draw=i=>DrawLogo(i,0,0,23);
        var logo=Txt("ChipLab",18.8,Bright,true);logo.FontFamily=Brand;
        grid.Add(Row(stamp,logo.Margin(7,-1)).Margin(16,0,12));
        grid.Add(modes.Margin(5,8,6,7),1);
        grid.Add(GuideButton("lab-sidebar",Btn("",ToggleSidebar,"code","程序与寄存器 · Ctrl+Shift+B",flat:true)).Margin(3,6,2,6),2);
        grid.Add(DeviceNavigation(),3);
        breadcrumb.Draw=DrawCrumb;
        breadcrumb.ClipToBounds=true;
        grid.Add(breadcrumb.Margin(6,0,2),4);
        var swap=GuideButton("lab-theme",Btn("",()=>FlipTheme(),tip:"切换明暗主题 · Ctrl + Shift + T",flat:true));
        swap.Content=themeLabel;swap.Padding=new(9,4,9,4);
        var tools=Row(GuideButton("lab-demos",Btn("实验库",Demos,"book","示例和动手实验 · Ctrl + K 按讲义进入",flat:true)),
            GuideButton("lab-course",Btn("课程",()=>CourseDialog(),tip:"按讲义或问题查找 · Ctrl + K",flat:true)),
            GuideButton("lab-proof",Btn("验证",ProofDialog,"audit","查看当前实物编号、完整性和比对范围",flat:true)),
            swap,GuideButton("lab-settings",Btn("",Settings,"settings","实验设置",flat:true)),TutorEntry());
        grid.Add(tools.Margin(5,0,11),5);
        grid.SizeChanged+=(_,_)=>{
            bool compact=grid.ActualWidth<1190;
            grid.ColumnDefinitions[1].Width=new(compact?181:208);
            foreach(var b in tools.Children.OfType<Button>()){
                int w=compact?5:b==tools.Children[^1]?9:10;
                b.Padding=new(w,6,w,6);
            }
        };
        return Hair(grid,new(0,0,0,1),Chrome);
    }
    void ChooseMachine(){
        var panel=Sheet("选择机器","每台机器保留各自的时钟与程序。",463,pause:false);
        foreach(var m in Enum.GetValues<Mode>()){
            string name=m==Mode.Single?"单周期":m==Mode.Pipeline?"五级流水线":"Cache 独立实验";
            string reason=m==Mode.Single?"一条指令，五个观察点，在同一上升沿采样。":m==Mode.Pipeline?
                "逐拍分辨不同指令，检查转发、气泡和冲刷。":"直接向课程四路 LRU 送入请求。";
            SheetLink(panel,name,reason,()=>{CloseSheet();Switch(m);},m==C.Mode);
        }
    }
    internal static void DrawLogo(Ink i,double x,double y,double s){
        Point P(int u,int v)=>new(x+u*s/36,y+v*s/36);
        i.Poly([P(18,1),P(34,10),P(18,19),P(2,10)],Mint);
        i.Poly([P(2,15),P(18,24),P(34,15),P(34,20),P(18,29),P(2,20)],"#4BBCA9");
        i.Poly([P(2,24),P(18,33),P(34,24),P(34,27),P(18,36),P(2,27)],"#438E92");
        i.Poly([P(18,6),P(25,10),P(18,14),P(11,10)],"#112D30");
    }
    void RefreshModes(){
        modes.Children.Clear();
        string name=C.Isolated?"Cache 独立":C.Piped?"五级流水线":"单周期";
        modes.Add(GuideButton("lab-machine",Btn(name+"  ▾",ChooseMachine,tip:"切换机器，保留各自进度",flat:true)));
        modes.Add(GuideButton("lab-profile",Choice(extendedProfile?"系统核 ▾":"基础核 ▾",extendedProfile,Profiles,"选择基础电路或带 CP0 和 TLB 的系统版 · P")),3);
    }
    UIElement Player(){
        var p=GridOf([0,-1,0,-1,0],[-1]);
        var left=Row(clkTxt,runTxt.Margin(15,1),retired.Margin(18,1));
        p.Add(left.Margin(21));
        var actions=Row(Btn("",Restart,"reset","复位 · Ctrl+R",flat:true),
            Btn("",()=>Run(C.Undo),"previous","回退一整拍 · Ctrl+←").Margin(5),
            Btn("",()=>Run(PrevIncrement),"back","按所选步长回退 · ←").Margin(5),playWrap.Margin(8),
            Btn("下一步",()=>Run(NextIncrement),"next","按所选步长前进 · →").Margin(8),
            Btn("下一拍",()=>Run(()=>Forward(true)),"nextClock","提交上升沿并前进一拍 · Ctrl+→ 或 F10").Margin(6),
            Btn("单沿",()=>Run(()=>OneEdge()),tip:"一个时钟边沿 · F9，反向 Shift+F9").Margin(6),
            Btn("提交",()=>Run(StepInstruction),tip:"运行到下一条有效提交，或完成一次 Cache 访问 · F12").Margin(6));
        p.Add(actions,2);
        BindPlaybackTargets(actions);
        p.Add(Row(unitWrap,speedWrap.Margin(7),GuideButton("transport-time",Btn("时序",()=>NavigateDevice(Area.Time),"time","逐拍检查、回放和导出")).Margin(13)).Margin(5,0,18),4);
        return Hair(p,new(),"#111B26");
    }
    void RefreshPlayer(){
        bool playing=play.IsEnabled||lessonClock.IsEnabled;
        RefreshPlayButton(playing);
        speedWrap.Child=GuideButton("transport-speed",Btn((680.0/speeds[speed]).ToString("0.#")+"×",()=>{
            speed=(speed+1)%speeds.Length;play.Interval=TimeSpan.FromMilliseconds(speeds[speed]);RefreshPlayer();
        },tip:"点击循环更换速度，每步 "+speeds[speed]+" ms"));
        RefreshUnit();
    }
    void BindStage(){
        stage.Add(Hair(toolrow,new(0,0,0,1),"#101821"));
        toolrow.Add(toolbar,0,0,2);
        stage.Add(sceneFrame,0,1);
        sceneFrame.Children.Add(underlay);underlay.IsHitTestVisible=false;underlay.Draw=DrawBackground;
        sceneFrame.Children.Add(board.View);board.Motion+=scene.InvalidateVisual;
        sceneFrame.Children.Add(carrier.View);carrier.Changed=scene.InvalidateVisual;
        sceneFrame.Children.Add(scene);
        scene.Draw=DrawScene;scene.Tap=EmptyTap;scene.Intercept=StudyClick;
        scene.Pan=Drag;scene.Wheel=ZoomBy;
        scene.CursorText=PointHelp;
        stage.Add(layerRail,0,2);layerRail.Draw=DrawRail;
        stage.Add(Hair(liveBar,new(0,1,0,0),"#0F1822"),0,3);liveBar.Draw=DrawStatus;
    }
    void SetToolbar(){
        toolbar.Children.Clear();
        SizeWorkbench();breadcrumb.InvalidateVisual();
        void Put(Button b,double margin=3){b.Padding=new(8,5,8,5);toolbar.Children.Add(b.Margin(margin));}

        MarkDestination();
        if(ShowDetails&&HasLayers){
            Put(Btn("切片",()=>ChangeView(area),"layers","返回本设备的单层浏览入口",flat:true),0);
            if(!small)toolbar.Children.Add(caption.Margin(6,0,5));
        }else if(!quadOpen){
            string local=area switch{Area.Board=>C.Isolated?"LRU Cache":sidebar?"MIPS 32":"MIPS 32   /   "+programName,Area.Time=>"指令时序",
                Area.Ram=>"主存阵列",_=>Label(area)+"   /   四层切片"};
            var title=Txt(local,13,Sub,true);title.MaxWidth=small?134:284;
            title.TextTrimming=TextTrimming.CharacterEllipsis;title.ToolTip=area==Area.Board?local+"\n"+RunConditions:local;
            toolbar.Children.Add(title.Margin(12,0,6));
        }
        foreach(var t in toolrow.Children.OfType<StackPanel>().Where(t=>t!=toolbar).ToArray())toolrow.Children.Remove(t);
        var controls=Row();controls.Margin=new(0,0,9,0);
        void Add(Button b,int m=3){b.Padding=new(8,5,8,5);controls.Children.Add(b.Margin(m));}
        if(AtCarrier){
            Add(Btn(carrier.Open?"合上顶盖":"打开顶盖",ToggleLid,carrier.Open?"down":"up","定制 LGA 封装的空腔和载板"));
            Add(Btn("触点",ContactIndex,"search","按信号名或编号查找连接"));
        }
        if(tier==1&&!AtCarrier&&area==Area.Cpu)Add(Btn(board.LidRaised?"合上顶盖":"升起顶盖",ToggleLid,board.LidRaised?"down":"up","查看封装下方的裸片"));
        if(tier==1&&!AtCarrier&&area==Area.Cache)Add(Btn(board.LidRaised?"收起裸片":"展出裸片",ToggleLid,board.LidRaised?"down":"up","单独展示完整 Cache GDS"));
        if(C.Extended&&area==Area.Cpu&&tier is 2 or 3)Add(Choice(SystemFloor?"通路":"CP0",SystemFloor,ToggleSystemFloor,"切换数据通路与 CP0、异常、地址转换和总线 · P"));
        if((RealLayer||tier==1)&&Glass is {Probe:not null} scope)
            Add(Choice("焊盘",RealLayer&&scope.Probing,ToggleFrame,"在真实 GDS 中查看被动焊盘与核心互连 · K"));
        if(tier>=2)Add(Choice("跟随",following,ToggleFollow,"跟随当前信号，选择元件后自动锁定","probe"));
        if(tier==3&&(gatePart==null||IsCircuitSheet)){
            Add(Btn("",SearchDialog,"search","查找模块、端口、隧道或编号 · Ctrl+F",flat:true));
            Add(Btn(originalColors?"暗色":"原色",()=>{originalColors=!originalColors;SetToolbar();scene.InvalidateVisual();},tip:"切换到 Logisim 原始配色"));
        }
        if(tier is 2 or 3||RealLayer)Add(Btn("",()=>RotateView(90),"rotate",tip:"顺时针旋转 90° · R",flat:true),0);
        if(tier==4)Add(Btn(small?"":"索引",()=>{if(idealView)DeviceAtlas();else LayoutCatalog();},"CPU","按模块和编号访问全部器件"));
        if(area==Area.Ram){Add(GuideButton("tools-memory",Choice("跟随访存",ramFollow,()=>{ramFollow=!ramFollow;SetToolbar();Sync();})));Add(GuideButton("tools-address",Btn("转到",AddressInput,"search")));}
        if(C.Extended&&(area==Area.Time||area==Area.Cpu&&tier==2&&SystemFloor))Add(Btn("引脚",StimulusPanel,tip:"设置 IP2 至 IP7 和总线忙信号 · I"));
        if(area==Area.Time){Add(GuideButton("tools-export",Btn("导出记录",ExportHistory,"save")));Add(GuideButton("tools-seek",Btn("跳到",SeekInput,"search")));}
        if(area==Area.Board)Add(GuideButton("tools-chart",Btn("电路原图",OpenOriginal,"layers","打开 Logisim 原图，保留当前程序与时钟 · Ctrl+L")));
        if(area==Area.Board||tier is 1 or 2 or 3 or 4){
            Add(GuideButton("tools-out",Btn("",()=>ZoomStep(-1),"minus","缩小",flat:true)),6);Add(GuideButton("tools-in",Btn("",()=>ZoomStep(1),"plus","放大",flat:true)),0);
            Add(GuideButton("tools-fit",Btn("",Fit,"fit","适应窗口 · Home",flat:true)),0);
        }
        if(tier==0&&HasLayers){
            if(quadOpen){
                Add(Choice(following?"跟随":"已锁定",following,QuadFollow,"切换自动跟随或固定当前物理单元","probe"));
                Add(Btn(QuadTraceName(),QuadChangeTrace,tip:"切换依赖、翻转或导通。四窗共享同一时刻。"));
            }
            Add(Choice(quadOpen?"单层调试":"联动视图",quadOpen,QuadToggle,"四层共用一个时钟，CPU 数据通路自动适配窗口 · Q","layers"));
            if(!quadOpen)Add(Btn("操作说明",ReferenceHelp,"help","完整读图说明 · Shift+F1",flat:true));
        }
        toolrow.Add(controls,2);
    }
    void ToggleLid(){
        if(AtCarrier){
            if(carrier.Underside)carrier.SetPose(CarrierPose.ThreeQuarter);
            carrier.Lid(!carrier.Open);
        }else board.SetLid(!board.LidRaised);
        SetToolbar();RefreshInspector();scene.InvalidateVisual();
    }
    void ToggleFollow(){
        following=!following;
        if(following){if(AtlasOn)Atlas.Reset();if(RealLayer)UnlockGlass();selected=null;wire=null;selGroup=-1;if(tier==3){circuit=RootBlock;gatePart=null;onSheet=false;aimSymbol=-1;}FitDiagram();}
        SetToolbar();Sync();
    }
    void ClockSourceTag(Ink i,double x,string tip){
        var tag=new Rect(x,5,101,27);
        bool active=Powered!=null;
        i.Rect(x,5,tag.Width,tag.Height,active?Teal:i.Over(tag)?Line2:Lift,5,active?"#326057":Line2);
        i.T(CurrentSource+"   ·   H",x+tag.Width*.5,10,11.9,active?Mint:Ice,true,0,tag.Width-6,.5);
        i.Target(tag,"hardware",HardwarePanel,tip+"\n选择时钟由哪套电路驱动，或检查指令装载链 · H");
    }
    void DrawStatus(Ink i){
        string activity=Flow.ActiveCells==0?"空闲":Dotted(Flow.ActiveCells)+" 个单元在路径上";
        if(area==Area.Board){
            ClockSourceTag(i,12,RunConditions+"\n"+activity);
            i.T(BoardReading(),127,9,12.6,C.Stall||C.Flush?Gold:Sub,false,0,Math.Max(1,i.W-140));
            return;
        }
        string col=C.End?Dim:StageColor(focusStage);
        string state=C.End?"完成":C.Sampling?"↑ CLK":C.Isolated?"Cache":Computer.Stages[focusStage];
        i.Circle(19,19,3.6,col);double w=i.T(state,31,10,13,col,true,1);
        string hint=area switch{
            Area.Ram=>"点击单元格，检查这个字的每一位",
            Area.Time=>"点击历史时钟回到该拍，状态随之回退",
            _=>tier switch{
                0 when quadOpen&&quad is {} q&&space!=SpaceMode.Stack&&IsPathPane(q,quadActive)=>
                    "数据通路自动适配  ·  点选模块或端口  ·  Ctrl + L 在原图放大查看",
                0 when quadOpen&&space==SpaceMode.Lead&&lead==2=>"点选查看讲解  ·  滚轮缩放  ·  拖动平移",
                0 when quadOpen&&space==SpaceMode.Lead&&lead==3=>"点线路选位  ·  滚轮深入子电路  ·  右侧查看讲解  ·  Alt + 方向键移动焦点",
                0 when quadOpen&&space==SpaceMode.Lead&&lead==1=>"点引脚追踪信号  ·  切到裸片查看实例位置  ·  滚轮缩放",
                0 when HasVolume&&guided!=null=>"故障分支  ·  [ ] 切换物理节点  ·  Esc 回到逐位表  ·  主程序保持暂停",
                0 when HasVolume&&volume?.Ruler==true=>"测距  ·  点两处表面  ·  Shift 吸附角点  ·  M 返回",
                0 when HasVolume=>"拖动旋转  ·  Shift 拖动平移  ·  滚轮缩放  ·  G 端子  ·  L 图层  ·  C 剖切  ·  M 测距",
                0 when quadOpen&&space==SpaceMode.Stack=>"点切片放大  ·  拖动旋转  ·  滚轮缩放  ·  Ctrl + 1 回总览",
                0 when quadOpen=>quad?.Main.Wave==null?"滚轮缩放  ·  拖动平移  ·  Shift + 滚轮旋转  ·  Q 返回切片":"边沿内数字回放  ·  [ ] 逐事件  ·  Shift + [ ] 追选中门  ·  D 切时序角",
                0=>"点击任一切片放大  ·  四层共享同一时钟",
                1=>"拖动旋转  ·  点击封装部件查看说明",
                2=>"点击分区查看数据  ·  双击进入对应电路",
                3=>"拖动平移  ·  滚轮缩放  ·  双击子电路进入",
                _=>idealView?"理想开关示意  ·  不对应实物布局":"点击查看连接  ·  双击放大  ·  Shift + 滚轮旋转"
            }
        };
        string value=RealLayer&&Glass is Micro scope?scope.Break>=0?"翻转断点  "+scope.D.Nets[scope.Break]:$"{scope.D.Report.Transistors:N0} MOS":activity;
        bool identity=quadOpen&&quad!=null&&guided==null;
        double width=identity?0:i.T(value,i.W-15,10,12,Dim,false,0,0,1);
        double x=w+44;
        ClockSourceTag(i,x,RunConditions);
        if(identity&&i.W>x+235)IdentityStrip(i,quad!,new(x+108,4,i.W-x-116,31),hint);
        else if(i.W-w-width>263)i.T(hint,x+115,10,12,Sub,false,0,i.W-w-width-194);
    }
    void DrawStages(Ink i)=>ClockRail(i);
    readonly Sketch listingHeader=new();
    UIElement BindSidebar(){
        var row=GridOf([-1,0,0],[-1]);
        row.Add(programTitle.Margin(16));
        row.Add(GuideButton("source-list",Btn("",Demos,"down","切换程序或请求模板",flat:true)),1);
        row.Add(GuideButton("source-edit",Btn("",EditSource,"edit","编写汇编或编辑请求队列 · Ctrl+E",flat:true)).Margin(2,0,9),2);
        sidebarGrid.Add(row);
        listingHeader.Draw=i=>{
            i.Rect(0,0,i.W,i.H,"#0F1721");
            double y=(i.H-17)*.5;
            i.T(C.Isolated?"序号":"地址",17,y,12,Sub);
            i.T(C.Isolated?"访问请求":C.Piped?i.W<256?BrowseTag:"指令  /  "+BrowseTag:"指令",70,y,12,C.Piped?Nav:Sub,C.Piped,0,i.W-113);
            i.T(C.Isolated?"状态":"阶段",i.W-12,y,12,Sub,false,0,0,1);
        };
        sidebarGrid.Add(listingHeader,0,1);
        listing.VerticalAlignment=VerticalAlignment.Top;sourceScroll.Content=listing;sourceScroll.ScrollChanged+=(_,_)=>{if(C.Isolated&&C.Requests.Count>100)listing.InvalidateVisual();};listing.Draw=DrawListing;
        sidebarGrid.Add(sourceScroll,0,2);
        sidebarGrid.Add(Hair(tabs,new(0,1,0,0)),0,3);
        watch.Draw=DrawWatch;sidebarGrid.Add(watch,0,4);
        return Hair(sidebarGrid,new(0,0,1,0));
    }
    const double RowPitch=31;
    void RebuildSidebar(){
        programTitle.Text=C.Isolated?"访存请求队列":programName;
        listing.Height=Math.Max(1,C.Isolated?C.Requests.Count:program.Lines.Length)*RowPitch+10;
        sidebarGrid.Children.OfType<Sketch>().First().InvalidateVisual();
        var v=new Grid();
        int from=C.Isolated?1:0;
        foreach(int j in Enumerable.Range(from,3-from)){
            int idx=j;v.ColumnDefinitions.Add(new());
            string name=j==0?"寄存器":j==1?"Cache":"信号";
            var b=Choice(name,j==sourceTab,()=>{
                sourceTab=idx;watchStart=0;RebuildSidebar();watch.InvalidateVisual();
                if(area==Area.Board){scene.InvalidateVisual();liveBar.InvalidateVisual();}
            });
            GuideButton("source-tab-"+j,b);b.Padding=new(2,4,2,4);v.Add(b,j-from);
        }
        tabs.Child=v.Margin(9,4,9,0);
        watch.Wheel=(_,v)=>{if(sourceTab!=0)return;watchStart=Math.Clamp(watchStart-(int)Math.Sign(v)*2,0,30);watch.InvalidateVisual();};
        if(sourceTab==0&&watchStart==0&&selectedRegister<0)watchStart=8;
        scrollFocus=-2;
    }
    int scrollFocus=-2,watchStart=8;
    int ActiveLine=>C.Isolated?C.History.Count:C.Slots[focusStage].Valid&&C.Slots[focusStage].InProgram?program.Index(C.Slots[focusStage].Pc):-1;
    void ScrollToExecution(){
        var line=ActiveLine;
        if(line==scrollFocus||line<0)return;
        scrollFocus=line;
        double top=line*RowPitch;
        if(top<sourceScroll.VerticalOffset||top+RowPitch+8>sourceScroll.VerticalOffset+sourceScroll.ViewportHeight)
            sourceScroll.ScrollToVerticalOffset(Math.Max(0,top-sourceScroll.ViewportHeight/3));
        if(C.Isolated)listing.InvalidateVisual();
    }
    Slot[] InstructionOccurrences(uint pc){
        var available=C.Slots.Where(s=>s.Valid&&s.InProgram&&s.Token!=0&&BreakAddress(s.Pc)==pc);
        return available.OrderByDescending(s=>s.Stage==focusStage).ThenByDescending(s=>s.Stage)
            .Take(C.Piped?5:1).ToArray();
    }
    void DrawListing(Ink i){
        var pair=SelectedForward;
        int count=C.Isolated?C.Requests.Count:program.Lines.Length;
        int first=C.Isolated&&count>100?Math.Max(0,(int)(sourceScroll.VerticalOffset/RowPitch)-3):0;
        int last=C.Isolated&&count>100?Math.Min(count,first+Math.Max(50,(int)(sourceScroll.ViewportHeight/RowPitch)+10)):count;
        for(int n=first;n<last;n++){
            int line=n;double y=n*RowPitch+5;
            bool on=n==ActiveLine&&!C.End;var col=StageColor(focusStage);
            uint pc=C.Isolated?0:program.Lines[n].Pc;
            var r=new Rect(0,y,i.W,RowPitch-1);
            if(on||i.Over(r))i.Rect(0,y,r.Width,r.Height,on?NavFill:Lift);
            if(on)i.Poly([new(5,y+9),new(13,y+15),new(5,y+21)],Nav);
            if(!C.Isolated&&stops.Contains(pc))i.Circle(19,y+15,4,Red);
            else if(!C.Isolated&&i.Over(r))i.Circle(19,y+15,3,"",Dim);
            i.T(C.Isolated?(n+1).ToString("D2"):C.Extended&&n>=program.MainCount?"K+"+((n-program.MainCount)*4).ToString("X2"):pc.ToString("X4"),28,y+6,12.4,on?Nav:Dim,false,1);
            string content=C.Isolated?C.Requests[n].ToString():program.Lines[n].Text;
            if(i.W<256)content=content.Replace(", ",",").Replace("$zero","$0");
            string badge="",occurrences="",destination="";
            double badgeWidth=37;
            if(!C.Isolated){
                var slots=InstructionOccurrences(pc);
                if(slots.Length>0){
                    int active=slots[0].Stage;
                    badge=Computer.Stages[active];col=StageColors[active];
                    if(C.Piped){
                        occurrences=string.Join("    ",slots.Select(s=>Computer.Stages[s.Stage]+" #"+s.Token))+"\n";
                        bool endpoint=pair is {} route&&slots.Any(step=>step.Stage==2||step.Stage==route.Stage);
                    if(endpoint)i.Rect(0,y,3,RowPitch-1,StageColor(active));
                    if(endpoint||on||slots.Length>1||slots[0].Token==tracked){
                            badge+=" #"+slots[0].Token+(slots.Length>1?" +"+(slots.Length-1):"");
                            badgeWidth=badge.Length*7.1+13;
                        }
                    }
                }
                if(Asm.Type(program.Lines[n].Word) is 8 or 9){
                    content=Asm.InstructionText(content);
                    bool shared=C.Extended&&n>=program.MainCount;
                    uint source=shared&&slots.Length>0?slots[0].Pc:pc;
                    uint goal=Asm.BranchTarget(source,program.Lines[n].Word);
                    destination=shared&&slots.Length==0?"向量"+((long)goal-Asm.Kernel).ToString("+0;-0;0")+" B":"目标 "+Asm.Hex(goal,4);
                }
            }else if(n<C.History.Count)badge=C.History[n].Hit?"中":"失";
            else if(on)badge="→";
            double limit=i.W-77-(badge==""?0:badgeWidth);
            bool branch=destination!="";
            if(!branch&&content.Length*6.7>limit)content=content.Replace(", ",",").Replace("$zero","$0");
            double font=i.W<256?11.5:12.4;
            if(C.Piped&&!branch&&pair!=null&&badge!=""&&content.Length>0)
                font=Math.Clamp((limit-2)/(.62*content.Length),10.1,font);
            i.T(content,69,y+(branch?0:6),font,on||badge!=""?Bright:Sub,on,1,branch?i.W-74:limit);
            if(branch)i.T(destination,69,y+14.1,11.5,Nav,true,1,limit);
            if(badge!=""){
                i.T(badge,i.W-10,y+(branch?14.1:6),11.8,col,true,1,badgeWidth-2,1);
            }
            if(C.Isolated){
                i.Target(r,"request"+n,()=>{Run(()=>C.Seek(line));ChangeView(Area.Cache,2);},content+" · 点击回放到本请求");
            }else{
                var rec=program.Lines[n];
                i.Target(r,"program"+n,()=>InspectInstruction(line),occurrences+rec.Text+"\n"+Hex(rec.Word)+"   "+rec.Comment+"\n点指令解码，点地址设取指断点");
                i.Target(new Rect(0,y,61,RowPitch-2),"pc"+n,()=>{
                    if(!stops.Add(pc))stops.Remove(pc);
                    listing.InvalidateVisual();Notify(Hex(pc,4)+(stops.Contains(pc)?"  ·  已添加取指断点":"  ·  已取消断点"));
                },"设置或取消取指断点");
            }
        }
        if(count==0)i.T("编辑队列添加请求",15,12,13,Sub);
    }
    void DrawWatch(Ink i){
        int rows=Math.Max(3,(int)((i.H-34)/24));
        if(sourceTab==0&&!C.Isolated){
            rows=Math.Min(rows,8);
            int start=Math.Clamp(watchStart,0,32-rows);
            i.T($"R{start:D2} — R{start+rows-1:D2}",16,8,11.5,Dim,false,1);
            i.T("↑    ↓",i.W-18,3,15,Sub,false,0,0,1);
            i.Target(new(i.W-80,0,33,27),"regs-up",()=>{watchStart=Math.Max(0,start-rows);watch.InvalidateVisual();},"上一页寄存器");
            i.Target(new(i.W-47,0,40,27),"regs-dn",()=>{watchStart=Math.Min(32-rows,start+rows);watch.InvalidateVisual();},"下一页寄存器");
            var last=C.History.LastOrDefault();
            for(int n=0;n<rows;n++){
                int reg=start+n;var r=new Rect(8,28+n*24,i.W-16,23);
                uint word=F.Gpr(reg);bool write=!C.End&&C.Committing&&C.Writing&&C.WriteReg==reg&&reg>0;
                bool just=last is {RegisterWrite:true}&&last.WriteReg==reg;
                if(i.Over(r)||write)i.Rect(r.X,r.Y,r.Width,r.Height,write?Alpha(MapWrite,.1):Lift);
                i.T(Asm.R(reg),16,r.Y+2,12.9,write?MapWrite:Sub,write,1);
                if(write){
                    string change=word<=99999&&C.WriteData<=99999?$"{word} → {C.WriteData}":$"{word:X} → {C.WriteData:X}";
                    i.T(change,i.W-65,r.Y+2,i.W<268?11.2:12.2,MapWrite,true,1,i.W-118,1);
                    i.T("待写",i.W-16,r.Y+2,11.5,MapWrite,false,0,40,1);
                }else if(just){
                    i.T(Hex(word),i.W-61,r.Y+2,12.5,Bright,true,1,i.W-120,1);
                    i.T("已写",i.W-16,r.Y+2,11.5,Mint,true,0,40,1);
                }else i.T(Hex(word),i.W-18,r.Y+2,12.7,Bright,false,1,0,1);
                string tip=$"R{reg}   {Asm.R(reg)} = {unchecked((int)word)}"+
                    (just?$"\nC{last!.Cycle} ↑ 已写 {Hex(last.PriorRegister!.Value)} → {Hex(word)}":"")+
                    (write?"\n下一上升沿待写 "+Hex(C.WriteData):"")+"\n点左侧名称看电路，点数值看本拍依据";
                i.Target(r,"reg"+reg,()=>GoToRegister(reg),tip);
                i.Target(new Rect(64,r.Y,Math.Max(1,i.W-73),23),"why-reg-"+reg,()=>ExplainEdge(reg),tip);
            }
        }else{
            var mem=C.Memory;
            (string key,string value,string color)[] list=sourceTab==1?[
                ("当前访问",C.Linked?mem.Active?mem.Op+"  "+Hex(mem.Address,3):"空闲":"旁路",mem.Active&&C.Linked?Gold:Sub),
                ("查找结果",CacheStatus,C.Hit&&mem.Active?Mint:Sub),
                ("组 / 路",C.Linked&&mem.Active?$"{C.Set} / {C.Way}":"—",Bright),
                ("命中 / 总数",$"{C.Hits} / {C.Total}",Ice),
                ("读出字",mem.Reading?Hex(C.CurrentData):"—",Sub),
                ("写入字",mem.Writing?Hex(mem.Data):"—",Sub),
                ("策略","写直达 · 写分配",Dim)
            ]:C.Isolated?[
                ("MemRead",F.CachePin("MemRead").ToString(),Mint),("MemWrite",F.CachePin("MemWrite").ToString(),Gold),
                ("Tag / Set / Off",$"{C.Tag} / {C.Set} / {C.WordOffset}",Bright),("Touch",F.Word(C.Group.Bus("Touch")).ToString(),Mint),
                ("Put",F.Word(C.Group.Bus("Put")).ToString(),Mint),("OutData",Hex(C.OutData),Bright)
            ]:C.Extended?[
                ("status",Hex(F.Sys("status")),Ice),("cause",Hex(F.Sys("cause")),Gold),("epc",Hex(F.Sys("epc")),Bright),
                ("badvaddr",Hex(F.Sys("badvaddr")),Lilac),("entry_hi",Hex(F.Sys("entry_hi")),Mint),
                ("entry_lo",Hex(F.Sys("entry_lo")),Mint),("bus_hold",C.Held?"1":"0",C.Held?Gold:Sub)
            ]:[
                ("PC",Hex(F.Pc,4),Ice),("Instr",Hex(F.Instruction),Bright),("RegWrite",C.Writing?"1":"0",Mint),
                ("RegAddr",C.Writing?Asm.R(C.WriteReg):"—",Sub),("RegData",C.Writing?Hex(C.WriteData):"—",Sub),
                (C.Piped?"Stall":"MemWrite",C.Piped?F.Bus("Stall").ToString():F.Pin("MemWrite").ToString(),Gold),
                (C.Piped?"Flush":"MemtoReg",F.Bus(C.Piped?"Flush":"MemtoReg").ToString(),Ice)
            ];
            for(int n=0;n<Math.Min((int)((i.H-13)/24),list.Length);n++){
                double y=10+n*24;var r=new Rect(8,y-1,i.W-16,23);var e=list[n];
                if(i.Over(r))i.Rect(r.X,r.Y,r.Width,r.Height,Lift,4);
                i.T(e.key,16,y,12,Sub);i.T(e.value,i.W-17,y,12.7,e.color,false,sourceTab==2?1:0,0,1);
                i.Target(r,"watch"+n,()=>{
                    if(sourceTab==1)ChangeView(Area.Cache,2);
                    else if(C.Extended)InspectSignal(e.key);
                    else LocateSignal(C.Primary,e.key.Contains('/')?"Tag":e.key);
                },"进入对应电路");
            }
        }
    }
}

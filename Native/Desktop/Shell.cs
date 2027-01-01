using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Text.Json;
using System.Windows.Automation;

namespace ChipLab.Desktop;

public sealed partial class Shell:Grid
{
    const int RunLimit=10000;
    readonly Dictionary<(Mode,MemoryPath,bool),Computer> machines=[];
    readonly Dictionary<string,ChannelEvidence> proofs=[];
    Image32 program;
    string programName=Asm.Demos[0].Title;
    Computer C=null!;
    Activity Flow=null!;
    Fabric F=>C.F;
    MemoryPath path=MemoryPath.Linked;
    Area area=Area.Board;
    int tier;
    Block RootBlock=>area==Area.Cache||C.Isolated?F.Cache:F.Cpu;
    Block circuit=null!;
    Part? selected;
    int[]? wire;
    int unit=-1,mos=-1,selGroup=-1;
    bool following=true,originalColors=false;
    int inspectSet=-1,inspectWay=-1,ramLine,ramBit,sourceTab,selectedRegister=-1;
    bool ramFollow=true;
    string physical="";
    int focusStage=>C.Isolated?3:Math.Min(4,C.Scope);
    string ModeName=>C.Isolated?"独立 Cache":(C.Piped?"五级流水线":"单周期")+(C.Extended?" · 系统":"");
    string SourceId=>ChipLab.Silicon.Blueprint.Key(F);
    string StageName=>C.Sampling?"上升沿采样":C.Isolated?cachePhases[C.Scope]:Computer.StagesZh[focusStage];
    readonly string[] cachePhases=["拆地址","查标签","选路","读写","更新排名","上升沿"];
    readonly string[] tierNames=["切片总览","芯片封装","功能分区","Logisim 电路","晶体管与版图"];
    readonly string[] tierColors=[Mint,Ice,Mint,Gold,Lilac];
    HashSet<uint> stops=[];
    readonly DispatcherTimer play=new(){Interval=TimeSpan.FromMilliseconds(680)};
    readonly DispatcherTimer toastClock=new(){Interval=TimeSpan.FromSeconds(3.8)};
    readonly int[] speeds=[1400,680,320,140,56];
    int speed=1;
    int playUnit;
    bool playClock{get=>playUnit==1;set=>playUnit=value?1:0;}
    bool sidebar=true;
    readonly string[] increments=["逐步","逐拍","单沿","逐条"];
    int FramesRun;
    int tracked,trackCycle;
    string trackName="";
    readonly Board3D board;
    readonly Sketch scene=new(),underlay=new(),layerRail=new(),stageStrip=new(),listing=new(),watch=new(),liveBar=new();
    readonly Grid body=GridOf([282,-1,0],[-1]);
    readonly Grid main=GridOf([-1],[62,-1,78,64]);
    readonly Grid stage=GridOf([-1],[46,-1,0,39]);
    readonly Grid toolrow=GridOf([0,-1,0],[-1]);
    readonly Grid modes=GridOf([0,0,0,0],[-1]);
    readonly Grid sceneFrame=new(){ClipToBounds=true};
    readonly Grid sidebarGrid=GridOf([-1],[49,45,-1,37,194]);
    readonly ScrollViewer sourceScroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    readonly ScrollViewer inspectorScroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    readonly StackPanel inspector=new(){Margin=new(17,16,17,17)};
    readonly Border notice=new(){CornerRadius=new(7),Padding=new(17,10,17,10),BorderThickness=new(1),Background=B("#202F3D"),BorderBrush=B(Line2),VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Center,Visibility=Visibility.Collapsed,IsHitTestVisible=false,Margin=new(10,0,10,16)};
    readonly Border playWrap=new(),speedWrap=new(),unitWrap=new();
    readonly TextBlock caption=Txt("",15,Bright,true),clkTxt=Txt("",15,Bright,true,true),runTxt=Txt("",12,Sub),retired=Txt("",12,Dim);
    readonly TextBlock programTitle=Txt("",13,Bright,true);
    readonly TextBlock status=Txt("",12,Sub);
    readonly Border tabs=new();
    readonly TextBox searchBox=new(){Width=118,FontFamily=Fixed,FontSize=13,VerticalContentAlignment=VerticalAlignment.Center,ToolTip="输入 M 编号或 U 单元编号并回车，如 M12345"};
    readonly Grid content=new();
    readonly StackPanel toolbar=new(){Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    bool laid,small;
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    internal WorkbenchWindow FrameHost {get;}
    bool released;
    internal Shell(WorkbenchWindow host,Computer? snapshot=null){
        FrameHost=host;
        program=snapshot?.Program??Asm.Compile(Asm.Demos[0].Source);
        board=new(host.BoardKit);
        play.Tick+=(_,_)=>PlayTick();
        toastClock.Tick+=(_,_)=>{toastClock.Stop();notice.Visibility=Visibility.Collapsed;};
        if(snapshot!=null){
            path=snapshot.F.Source.Memory;extendedProfile=snapshot.Extended;
            machines[(snapshot.Mode,path,snapshot.Extended)]=snapshot;
        }
        LoadMode(snapshot?.Mode??Mode.Single);
        content.Children.Add(main);Children.Add(content);
        main.Add(Header());main.Add(body,0,1);
        body.Add(BindSidebar());
        body.Add(stage,1);
        inspectorScroll.Content=inspector;inspectorScroll.Width=304;
        body.Add(new Border{Child=inspectorScroll,Background=B(Pane),BorderBrush=B(Line),BorderThickness=new(1,0,0,0)},2);
        BindStage();
        main.Add(new Border{Background=B("#0F1822"),BorderBrush=B(Line),BorderThickness=new(0,1,0,1),Child=stageStrip},0,2);
        stageStrip.Draw=DrawStages;
        main.Add(Player(),0,3);
        sceneFrame.Children.Add(notice);
        SizeChanged+=(_,_)=>{if(laid)ResizeSurface();};
        InitControls();InitMotion();InitTour();
        searchBox.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){DoSearch(searchBox.Text);e.Handled=true;}};
        Loaded+=(_,_)=>{
            if(laid||released)return;
            laid=true;ResizeSurface();
            if(recall!=null){MountRecall();return;}
            if(practiceSum){MountPracticeSum();return;}
            ChangeView(Area.Board);StartOnboarding();
            if(App.Testing&&ReferenceEquals(FrameHost,Application.Current.MainWindow)&&FrameHost.Experiment==this)Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,async ()=>await CaptureRun());
        };
    }
    internal void LeaveCourse()=>courseDesk?.Leave();
    internal void ReleasePage(){
        if(released)return;
        released=true;CancelEntry();CancelSpread();
        if(training is {} t){t.Disposed=true;t.Timer.Stop();}
        transientCancel?.Cancel();compareCancel?.Cancel();faultCancel?.Cancel();
        lessonClock.Stop();DiscardBitWalk();controlDelay.Stop();orbit.Stop();fading.Stop();
        play.Stop();toastClock.Stop();volume?.Close();gpu?.Dispose();
    }
    internal void ResumeExperiment(){
        ApplyChrome();WarmBoard();
        ResizeSurface();scene.InvalidateVisual();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{if(IsVisible&&overlay==null)scene.Focus();});
    }
    static Border Hair(UIElement inner,Thickness edges,string bg=Pane)=>new(){Child=inner,BorderThickness=edges,BorderBrush=B(Line),Background=B(bg)};
    static Border Badge(string text,string color=Mint,string? fill=null){
        return new Border{Child=Txt(text,11,color,true),Padding=new(7,3,7,3),Background=B(fill??Alpha(color,.12)),CornerRadius=new(4),VerticalAlignment=VerticalAlignment.Center};
    }
    static StackPanel Row(params UIElement[] elems){
        var p=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        foreach(var e in elems)p.Children.Add(e);return p;
    }
    static Button Choice(string text,bool selected,Action click,string tip="",string icon=""){
        var b=Btn(text,click,icon,tip,false,true);
        if(selected){
            b.Background=B(NavFill);b.BorderBrush=B(NavLine);b.BorderThickness=new(0,0,0,2);
            foreach(var t in ((StackPanel)b.Content).Children.OfType<TextBlock>()){t.Foreground=B(Nav);t.FontWeight=FontWeights.SemiBold;}
        }
        b.Padding=new(12,6,12,6);return b;
    }
    static string Label(Area a)=>a switch{Area.Board=>"主板",Area.Cpu=>"CPU",Area.Cache=>"Cache",Area.Ram=>"主存",_=>"时序"};
    static string DeviceGlyph(Area a)=>a switch{Area.Board=>"board",Area.Cpu=>"CPU",Area.Cache=>"Cache",Area.Ram=>"RAM",_=>"time"};
    string StageColor(int i)=>C.Isolated?Gold:StageColors[i];
    string Light(int stages){
        if(C.Isolated)return Gold;
        if(Flow.Primary(stages)&&!C.Sampling)return StageColor(focusStage);
        for(int i=0;i<5;i++)if((stages&(1<<i))!=0)return StageColors[i];
        return Mint;
    }
    string LevelColor(int node)=>F.Values[node]!=0?Mint:Ice;
    static string Hex(uint x,int digits=8)=>Asm.Hex(x,digits);
    static string FormatBus(uint value,int bits)=>bits<=4?Asm.Bits(value,bits):Hex(value,(bits+3)/4);
    string BusText(int[] bus)=>FormatBus(F.Word(bus),bus.Length);
    static string Dotted(int n)=>n.ToString("N0");
    string BlockTitle(Block b)=>b.Owner==null?b==F.Cache?"Cache":C.Piped?"Pipeline":"CPU":b.Owner.Label!=""?b.Owner.Label:b.Name;
    string Breadcrumb(Block b){
        var parts=new Stack<string>();for(Block? a=b;a!=null;a=a.Owner?.Parent)parts.Push(BlockTitle(a));return string.Join("  /  ",parts);
    }
    string CacheStatus=>!C.Linked?"原版 DM":!C.Memory.Active?"空闲":C.Hit?"命中":"缺失";
    static string StageList(int mask)=>string.Join(" · ",Enumerable.Range(0,5).Where(i=>(mask&(1<<i))!=0).Select(i=>Computer.Stages[i]));
    static bool InCache(Part part)=>part.Parent.Path.StartsWith("Cache",StringComparison.Ordinal);
    public void Notify(string text){
        if(App.Testing)return;
        notice.Child=Txt(text,13,Bright);notice.Visibility=Visibility.Visible;toastClock.Stop();toastClock.Start();
    }
    void ResizeSurface(){
        small=ActualWidth<1330;
        if(coachTargets.TryGetValue("stepInfo",out var detail))detail.Visibility=ActualWidth<1160?Visibility.Collapsed:Visibility.Visible;
        SizeWorkbench();
        sidebarGrid.RowDefinitions[0].Height=new(41);sidebarGrid.RowDefinitions[1].Height=new(32);
        sidebarGrid.RowDefinitions[4].Height=new(Math.Clamp((ActualHeight-420)*.38,116,215));
        body.ColumnDefinitions[0].Width=new(immersive||!sidebar||AutoHideCode?0:Math.Clamp(ActualWidth*.182,237,295));
        inspectorScroll.Width=Math.Clamp(ActualWidth*.20,266,334);
        InspectorSize();
    }
    bool HasLayers=>area is Area.Cpu or Area.Cache;
    bool ShowDetails=>HasLayers&&tier>0||area==Area.Ram;
    void InspectorSize(){
        inspectorScroll.Visibility=ShowDetails?Visibility.Visible:Visibility.Collapsed;
        body.ColumnDefinitions[2].Width=ShowDetails?GridLength.Auto:new GridLength(0);
        if(body.Children.Count>0)body.Children[0].Visibility=!immersive&&sidebar&&!AutoHideCode?Visibility.Visible:Visibility.Collapsed;
        layerRail.Height=HasLayers&&tier>0?(ActualHeight<810?52:66):0;
        layerRail.Visibility=layerRail.Height>0?Visibility.Visible:Visibility.Collapsed;
    }
    void LoadMode(Mode mode){
        CancelEntry();
        tracked=0;
        var key=(mode,mode==Mode.Cache||extendedProfile?MemoryPath.Linked:path,mode!=Mode.Cache&&extendedProfile);
        if(!machines.TryGetValue(key,out var c)){
            c=Computer.Create(App.ModelFolder,mode,program,key.Item2,key.Item3);machines[key]=c;
        }
        C=c;Flow=new(c);circuit=C.Primary;
        if(!proofs.ContainsKey(SourceId)){
            string src=Path.Combine(App.Evidence,SourceId+".coverage.gz");
            if(File.Exists(src))proofs[SourceId]=ChannelEvidence.Load(src,F);
        }
        unit=mos=selGroup=-1;selected=null;wire=null;inspectSet=inspectWay=-1;
        following=ramFollow=true;sourceTab=C.Isolated?1:0;
        ramLine=0;selectedRegister=-1;
    }
    void Switch(Mode mode,bool force=false){
        if(mode==C.Mode&&!force)return;
        Stop();Mouse.OverrideCursor=Cursors.Wait;
        try{
            var dest=mode==Mode.Cache&&area==Area.Cpu?Area.Cache:area;
            bool keepQuad=quadOpen;var previous=space;int priorLead=lead;
            LoadMode(mode);
            ChangeView(dest,tier);
            if(keepQuad&&HasLayers){QuadToggle();if(previous!=SpaceMode.Grid)SetSpace(previous,priorLead);}
            Notify(ModeName+"  ·  已切到第 "+C.Cycle+" 拍，各实验保留自己的进度");
        }finally{Mouse.OverrideCursor=null;}
    }
    void ChangeView(Area next,int layer=0,Part? target=null,bool reset=true,string cut="",int bank=0){
        CancelEntry();
        if(C.Isolated&&next==Area.Cpu){Notify("切换到单周期或流水线即可查看 CPU");return;}
        if(quadOpen)QuadClose();
        if(next!=Area.Cpu||target!=null&&!InCache(target))chartMemorySide=false;
        SaveDiagram();gatePart=null;onSheet=false;aimSymbol=-1;
        bool same=next==area&&macro==cut&&(cut!="bank"||ramBank==bank);
        macro=layer==4?cut:"";ramBank=bank;
        area=next;tier=HasLayers?Math.Clamp(layer,0,4):0;
        idealView=false;
        if(!same||tier==0||target!=null){
            selected=target;wire=null;physical="";
            unit=mos=selGroup=-1;following=target==null;
            inspectSet=inspectWay=-1;circuit=target?.Parent??RootBlock;
        }
        if(tier>0&&target!=null)circuit=target.Parent;
        if(tier==3&&selected!=null&&selected.Parent!=circuit)circuit=selected.Parent;
        if(tier==4&&unit<0)ChooseCell(selected==null?FindLive():Flow.FindCell(selected),false);
        if(carrier.Present)carrier.Detach();
        bool model=area==Area.Board||tier==1;
        board.View.Visibility=model?Visibility.Visible:Visibility.Collapsed;
        if(model&&(board.Area!=area||reset))board.Show(area);
        if(reset){FitDiagram();if(target==null)RestoreDiagram();}
        if(tier==3&&target!=null)ZoomPart(target);
        inspectorScroll.ScrollToHome();InspectorSize();
        SetToolbar();Sync(true);
        if(AtCarrier)SetToolbar();
        if(next==Area.Board)WarmBoard();
    }
    void Up(){
        if(pendingEntry!=null){CancelEntry();return;}
        if(storage!=null){LeaveStorage();return;}
        if(AtlasOn&&(!quadOpen||quadActive==3)){
            var s=Atlas;
            if(s.ModuleOpen){ModuleUp(s);return;}
            if(s.Menu!=RouteMode.None||s.Rail){s.Close();scene.InvalidateVisual();return;}
            if(s.Path.Count>1){ChartGo(s,s.Path.Count-2);return;}
            if(ChartIntegrated&&s.Root==F.Cache){ChartDomain(false,true);return;}
        }
        if(quadOpen){QuadToggle();return;}
        if(tier==4&&Glass is Micro m&&m.LayerMenu){m.LayerMenu=false;scene.InvalidateVisual();return;}
        if(RealLayer&&Glass is Micro g&&(!g.AutoPick||g.RelativeZoom>1.5)){UnlockGlass();following=true;g.Reset();Sync();SetToolbar();return;}
        if(IsCircuitSheet){GateMap(gatePart!,gateFocus);return;}
        if(tier==3&&gatePart!=null){var old=gatePart;gatePart=null;if(IsSystemPart(old)){ShowSystem();SelectPart(old);}else Enter(old.Parent,old);return;}
        if(tier==3&&circuit.Owner!=null){
            var p=circuit.Owner;following=false;wire=null;selected=p;circuit=p.Parent;FitDiagram();SetToolbar();Sync();return;
        }
        if(tier==4&&macro!=""){if(macro=="bank")ChangeView(Area.Ram);else ChangeView(Area.Cpu,4);return;}
        if(tier==4&&selGroup>=0){selGroup=-1;FitDiagram();Sync();return;}
        if(tier>0)ChangeView(area);
        else if(area!=Area.Board)ChangeView(Area.Board);
    }
    void Sync(bool rebuild=false){
        if(!laid)return;
        if(planeFrame!=null)ClearSpreadPlanes();
        ChartAlign();AdvanceTrack();
        Flow.Refresh();
        resolved=ResolveObservation();ValidateReadSite();
        if(endpointFlight is {} activeFlight&&!EndpointValid(activeFlight))CancelEndpoint();
        if(C.End&&play.IsEnabled&&!(F.High&&playUnit==2))Stop();
        if(ramFollow&&C.Memory.Active)ramLine=(int)(C.Memory.Address&(C.Linked?4092u:124u))/4;
        if(HasLayers&&following){
            if(tier==4){
                int live=FindLive();
                if(live>=0)ChooseCell(live,false);
                else {selected=null;unit=mos=-1;}
            }
            else if(SystemFloor)selected=SystemFocus();
            else if(tier==2||tier==3)selected=FocusPart(tier==3?circuit:RootBlock);
        }
        SyncLayout();
        if(quadOpen)QuadSync();
        if(rebuild){RefreshModes();RebuildSidebar();RefreshPlayer();}
        caption.Text=macro!=""?MacroName:RealLayer&&small?"版图":tier==4&&idealView?"理想开关":tier==3&&gatePart!=null?"逻辑门":HasLayers?tierNames[tier]:area==Area.Board?"主板":area==Area.Ram?"主存":"时序";
        clkTxt.Text=F.High?$"↑ CLK {F.ClockCount:D3}":$"CLK {C.Cycle:D3}";
        RunState();
        if(playCaption!=PlaybackLabel)RefreshPlayButton(play.IsEnabled||lessonClock.IsEnabled);
        retired.Text=C.Isolated?$"请求   {C.History.Count} / {C.Requests.Count}":$"已提交  {C.Retired}";
        listing.InvalidateVisual();listingHeader.InvalidateVisual();watch.InvalidateVisual();stageStrip.InvalidateVisual();liveBar.InvalidateVisual();breadcrumb.InvalidateVisual();
        layerRail.InvalidateVisual();scene.InvalidateVisual();underlay.InvalidateVisual();
        if(ShowDetails)RefreshInspector();
        ScrollToExecution();
        CheckPracticeStep();
    }
    void RunState(){
        runTxt.Text=lessonClock.IsEnabled?"导览中":F.High?"高电平":C.End?"已结束":play.IsEnabled?"运行中":C.Sampling?"沿前采样":"已暂停";
        runTxt.Foreground=B(lessonClock.IsEnabled?Mint:C.End?Sub:play.IsEnabled?Mint:C.Sampling?Gold:Sub);
    }
    void Run(Action act){
        Stop();int count=F.ClockCount;bool high=F.High;
        act();
        if(F.ClockCount>count||F.ClockCount==count&&high&&!F.High)CheckNetStop();
        Sync();
    }
    void Track(int stage){
        Stop();
        if(!C.Piped)return;
        if(tracked!=0&&Array.FindIndex(C.Slots,q=>q.Token==tracked)==stage){
            tracked=0;Sync();Notify("已取消指令追踪");return;
        }
        var slot=C.Slots[stage];
        if(slot.Token==0){Notify("这个流水级当前没有可追踪的指令");return;}
        tracked=slot.Token;trackCycle=C.Cycle;trackName=slot.Address+"  "+slot.Op;
        C.JumpScope(stage);following=true;
        if(quadOpen&&quad!=null)ResumeAutoPick(quad);
        if(HasLayers&&tier==3&&!AtlasOn){circuit=RootBlock;FitDiagram();}
        SetToolbar();Sync();Notify("追踪 "+trackName+"  ·  取指拍 "+tracked);
    }
    void AdvanceTrack(){
        if(tracked==0||trackCycle==C.Cycle)return;
        int pos=Array.FindIndex(C.Slots,s=>s.Token==tracked);
        if(pos>=0){trackCycle=C.Cycle;C.JumpScope(pos);return;}
        var last=C.History.LastOrDefault();bool forward=C.Cycle>trackCycle;
        bool flushed=last!=null&&last.Flushed&&(last.Slots[0].Token==tracked||last.SystemEvent!=null&&last.Slots.Any(s=>s.Token==tracked));
        bool retired=last!=null&&last.Committed&&last.Slots[4].Token==tracked;
        if(retired)flushed=false;
        tracked=0;Stop();
        Notify(trackName+(forward&&flushed?"   ·   控制流改变，这条指令被冲刷":forward&&retired?"   ·   已在第 "+last!.Cycle+" 拍提交":"   ·   已离开追踪时间段"));
    }
    void FocusStage(int n){
        if(n!=5)tracked=0;
        Run(()=>C.JumpScope(n));
    }
    void Restart(){tracked=0;guess=lastBit=null;Practice?.Reset();Run(C.Reset);Notify("复位完成，程序和断点保留");}
    void StepInstruction(){
        if(C.Isolated){C.Tick();return;}
        if(C.End){Notify("程序已结束。点重播从第一条重新运行，或按 Ctrl+← 退回一拍。");return;}
        int before=C.Retired,first=C.Cycle;
        do{
            C.Tick();
            if(CheckNetStop())return;
            if(stops.Contains(BreakAddress(F.Pc))||tracked!=0&&!C.Slots.Any(s=>s.Token==tracked))break;
        }while(!C.End&&C.Retired==before&&C.Cycle-first<64);
        if(C.Retired==before&&!C.End&&!play.IsEnabled)Notify("遇到断点或尚无有效提交");
    }
    void OneEdge(bool backwards=false){
        if(backwards)C.ReverseEdge();
        else if(!C.EdgeStep())Notify("当前执行已结束");
    }
    void NextIncrement(){
        if(playUnit==2)OneEdge();
        else if(playUnit==3)StepInstruction();
        else Forward(playUnit==1);
    }
    void PrevIncrement(){
        if(playUnit==2){OneEdge(true);return;}
        if(playUnit==3){
            if(C.Isolated){C.Undo();return;}
            int n=C.Retired;
            while(C.History.Count>0&&C.Retired==n)C.Undo();
        }else if(playUnit==1)C.Undo();
        else C.Previous();
    }
    void Forward(bool whole){
        if(C.End){Notify(C.Isolated?"请求已完成。可添加访问或点重播。":"程序已结束。点重播从第一条重新运行，或按 Ctrl+← 退回一拍。");return;}
        if(whole){C.Tick();FollowReceivedOperand();}else if(tracked!=0&&!C.Sampling)C.JumpScope(5);else C.Step();
    }
    void Stop(){
        StopTour();
        if(!play.IsEnabled)return;
        play.Stop();orbit.Stop();ClearTrail();WakeControls();RefreshPlayer();runTxt.Text=C.End?"已结束":"已暂停";runTxt.Foreground=B(Sub);
    }
    void TogglePlay(){
        if(lessonClock.IsEnabled){StopTour();return;}
        if(play.IsEnabled){Stop();Sync();return;}
        if(C.End&&!(playUnit==2&&F.High))C.Reset();
        FramesRun=0;play.Interval=TimeSpan.FromMilliseconds(speeds[speed]);play.Start();StartMotion();WakeControls();RefreshPlayer();Sync();
    }
    void PlayTick(){
        CaptureRoutes();int old=C.Cycle;NextIncrement();
        CheckNetStop();
        if(old!=C.Cycle){
            FramesRun+=C.Cycle-old;
            if(!C.Isolated&&stops.Contains(BreakAddress(F.Pc))&&!C.End){Stop();Notify("取指断点   "+Hex(F.Pc,4));}
            if(FramesRun>=RunLimit){Stop();Notify("连续运行已满 10,000 拍，按播放继续");}
        }
        Sync();
    }
    void LoadProgram(Image32 image,string name){
        CancelEntry();WarmBoard();
        Stop();if(storage!=null)LeaveStorage();if(bitWalk!=null)EndBitWalk();loadLesson=null;tracked=0;practice=null;challenge=null;edgeLesson=null;guess=lastBit=null;program=image;programName=name;stops.Clear();
        receiptIndex=null;
        if(volume!=null){volume.LoadSite=null;volume.AcceptedRead=null;volume.ReadOwner=null;}
        foreach(var state in machines.Values.Where(v=>!v.Isolated&&v.Extended==extendedProfile))state.Load(image);
        sourceScroll.ScrollToTop();Sync(true);
    }
    bool ChooseAudience(Key key,bool ctrl){
        if(!ctrl||key is <Key.D6 or >Key.D8)return false;
        ReadAs((Audience)(key-Key.D6));return true;
    }
    internal void KeyboardCommand(object sender,KeyEventArgs e){
        if(pointerSheet!=null){
            if(e.Key is Key.Escape or Key.F1){StopPointerHelp();if(e.Key==Key.F1&&overlay==null&&recall==null)Help();}
            else ButtonGuideKey(e.Key);
            e.Handled=true;return;
        }
        if(welcome==null&&e.Key==Key.OemQuestion&&e.OriginalSource is not TextBox&&
            Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift){
            e.Handled=true;StartButtonGuide();return;
        }
        if(recall!=null&&RecallKey(e))return;
        if(welcome!=null){
            if(e.Key==Key.Escape){e.Handled=true;AnswerWelcome(false);}
            else if(e.Key==Key.F1){e.Handled=true;AnswerWelcome(true);}
            else if(e.Key is not (Key.Tab or Key.Enter or Key.Return or Key.Space or Key.Left or Key.Right or Key.System))
                e.Handled=true;
            return;
        }
        if(pendingEntry!=null&&e.Key==Key.Escape){CancelEntry();e.Handled=true;return;}
        if(training!=null&&e.Key==Key.Escape&&pointerSheet==null&&overlay==null){
            e.Handled=true;if(training.Detour!=null)ReturnToPath();else ExitPractice();return;
        }
        if(training is {Busy:true}){e.Handled=true;return;}
        if(training is {Auto:true}&&e.Key is Key.Space or Key.F5){PausePracticeShow();Stop();e.Handled=true;return;}
        PausePracticeShow();
        if(e.Key==Key.T&&Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)){FlipTheme();e.Handled=true;return;}
        if(overlay!=null){if(e.Key==Key.Escape){e.Handled=true;CloseSheet();}return;}
        if(practiceSum&&e.Key==Key.Escape&&!immersive&&storage==null&&bitWalk==null){
            e.Handled=true;LeavePracticeSum();return;
        }
        if(e.Key==Key.J&&Keyboard.Modifiers==ModifierKeys.Control&&CompletedPathWrite()!=null){e.Handled=true;StartLoadLesson();return;}
        if(training is {Explore:false} t&&!PracticeKey(t,e)){
            e.Handled=true;NudgePractice(t);return;
        }
        if(e.OriginalSource is TextBox){if(e.Key==Key.Escape)scene.Focus();return;}
        if(e.OriginalSource is Button&&e.Key is Key.Enter or Key.Space)return;
        if(training is {Matched:true}&&e.Key==Key.Enter&&scene.KeyboardTarget==""){
            NextPracticeTask();e.Handled=true;return;
        }
        if((Keyboard.Modifiers&ModifierKeys.Alt)!=0)return;
        bool ctrl=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
        if(ctrl&&e.Key==Key.I&&quadOpen){ToggleProcess();e.Handled=true;return;}
        if(HasVolume&&volume!.Inspecting){
            if(!ctrl&&e.Key==Key.C){volume.ThroughGate();scene.InvalidateVisual();e.Handled=true;return;}
            if(e.Key==Key.Escape){ToggleProcess();e.Handled=true;return;}
            if(!ctrl&&e.Key is Key.G or Key.L)volume.ExitProcess();
        }
        if(ctrl&&e.Key==Key.G&&Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)&&quad is {} question){
            if(storage==null)OpenStorage(question);else LeaveStorage();
            e.Handled=true;return;
        }
        if(storage!=null){
            if(e.Key==Key.Escape){if(immersive)SetImmersion(false);else LeaveStorage();e.Handled=true;return;}
            if(e.Key==Key.G){StorageDetails();e.Handled=true;return;}
            if(ctrl&&e.Key==Key.F){StorageBitMenu();e.Handled=true;return;}
            if(e.Key==Key.F11){SetImmersion(!immersive);e.Handled=true;return;}
            if(ctrl&&e.Key==Key.D9){StorageOptions();e.Handled=true;return;}
            if(e.Key==Key.Home){SelectStorageFrame(ctrl?StorageFrame.Die:Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?StorageFrame.Group:StorageFrame.Pair);e.Handled=true;return;}
            if(ctrl&&e.Key is >=Key.D1 and <=Key.D9||e.Key is Key.U or Key.Q or Key.L or Key.P or Key.J or Key.H or Key.C)LeaveStorage();
        }
        if(QuietStage)WakeControls();
        if(ChooseAudience(e.Key,ctrl)){e.Handled=true;return;}
        if(ctrl&&e.Key==Key.D9){if(!quadOpen)QuadToggle();if(quad!=null)PlaybackOptions(quad);e.Handled=true;return;}
        if(ctrl&&e.Key is >=Key.D1 and <=Key.D5){SelectLayout((SpaceMode)(e.Key-Key.D1));e.Handled=true;return;}
        switch(e.Key){
            case Key.K when ctrl:CourseDialog();break;
            case Key.L when ctrl:OpenOriginal();break;
            case Key.U when !ctrl:if(quadOpen&&space!=SpaceMode.Stack)VolumeToggle();else VolumeOpen();break;
            case Key.L when HasVolume:volume!.More=false;volume.Panel=!volume.Panel;scene.InvalidateVisual();break;
            case Key.F when ctrl&&HasVolume:VolumeSearch();break;
            case Key.W or Key.S or Key.A or Key.D when immersive&&HasVolume&&!ctrl:
                var move=e.Key switch{Key.W=>new Vector(0,72),Key.S=>new Vector(0,-72),Key.A=>new Vector(72,0),_=>new Vector(-72,0)};
                CancelEndpoint();StopTravel();volume!.Chase=false;volume.Camera.Shift(move);scene.InvalidateVisual();break;
            case Key.G when ctrl&&quadOpen&&quad!=null:PairSheet(quad);break;
            case Key.G when HasVolume&&!ctrl:TogglePinLabels(volume!);break;
            case Key.M when HasVolume&&!ctrl:volume!.ToggleRuler();break;
            case Key.C when HasVolume&&!ctrl:SelectStudy(volume!,Specimen.Cross);break;
            case Key.Space:TogglePlay();break;
            case Key.Escape when bitWalk!=null&&!immersive:EndBitWalk();break;
            case Key.Escape:if(HasVolume&&volume!.More){volume.More=false;scene.InvalidateVisual();}else if(HasVolume&&volume!.Panel){volume.Panel=false;scene.InvalidateVisual();}else if(HasVolume&&volume!.Ruler)volume.ToggleRuler();else if(guided!=null)LeaveFaultTour(true);else if(immersive)ToggleImmersion();else if(selectSide!=0){selectSide=0;scene.InvalidateVisual();}else if(quadOpen&&space is SpaceMode.Lead or SpaceMode.Pair)SetSpace(SpaceMode.Grid);else Up();break;
            case Key.Right:Run(()=>{if(ctrl)Forward(true);else NextIncrement();});break;
            case Key.Left:Run(()=>{if(ctrl)C.Undo();else PrevIncrement();});break;
            case Key.F2:if((Keyboard.Modifiers&ModifierKeys.Shift)!=0)StaticExplorer();else if(ctrl)ClockExplorer();else SamplingDialog();break;
            case Key.F3 when quadOpen||RealLayer:LocalDialog();break;
            case Key.F4 when (Keyboard.Modifiers&ModifierKeys.Shift)!=0:EpcTrial();break;
            case Key.F4 when quadOpen||RealLayer:ActivationDialog();break;
            case Key.F5:TogglePlay();break;
            case Key.F6 when quadOpen||RealLayer:ScopeDialog();break;
            case Key.F7 when (Keyboard.Modifiers&ModifierKeys.Shift)!=0:JumpDialog();break;
            case Key.F7:if(ctrl)PropertiesDialog();else BuildsDialog();break;
            case Key.F8 when ctrl:CompareCurrent();break;
            case Key.F8:ReplayDialog();break;
            case Key.Q when !ctrl:QuadToggle();break;
            case Key.R when !ctrl&&quadOpen:QuadRotate(quadActive,90);break;
            case Key.H when !ctrl:HardwarePanel();break;
            case Key.J when ctrl:StartLoadLesson();break;
            case Key.J when !ctrl:WalkDialog();break;
            case Key.T:if(C.Piped)Track(focusStage);break;
            case Key.F9:Run(()=>OneEdge((Keyboard.Modifiers&ModifierKeys.Shift)!=0));break;
            case Key.F10:Run(()=>Forward(true));break;
            case Key.F11:ToggleImmersion();break;
            case Key.F12:Run(StepInstruction);break;
            case Key.Home:Fit();break;
            case Key.R when !ctrl&&tier>=2:RotateView(90);break;
            case Key.L when RealLayer&&Glass!=null:Glass.LayerMenu=!Glass.LayerMenu;scene.InvalidateVisual();break;
            case Key.G when RealLayer:DieMenu();break;
            case Key.E when !ctrl&&RealLayer:RcView();break;
            case Key.B when !ctrl&&RealLayer:WireView();break;
            case Key.M when ctrl:Modules(true);break;
            case Key.M when !ctrl&&RealLayer:OriginPanel();break;
            case Key.V when !ctrl&&RealLayer:SwitchLab();break;
            case Key.X when ctrl&&(RealLayer||quadOpen):DeviceLab();break;
            case Key.B when ctrl&&(Keyboard.Modifiers&ModifierKeys.Shift)!=0:ToggleSidebar();break;
            case Key.B when ctrl&&(RealLayer||quadOpen):QuickWatch();break;
            case Key.V when quadOpen&&!ctrl:if(quad is {} qv&&qv.Inside.Cell>=0){qv.Main.AutoPick=following=false;qv.Main.Select(qv.Inside.Cell,qv.Inside.Mos,qv.Inside.Net,qv.Inside.Node);}SwitchLab();break;
            case Key.X when !ctrl&&RealLayer:ImpactView();break;
            case Key.Z when !ctrl&&RealLayer:ShowSection();break;
            case Key.D when quadOpen:QuadTimingMenu();break;
            case Key.OemOpenBrackets when HasVolume&&guided!=null:GoToFaultStep(guided.Index-1);break;
            case Key.OemCloseBrackets when HasVolume&&guided!=null:GoToFaultStep(guided.Index+1);break;
            case Key.OemOpenBrackets when quadOpen:QuadEventStep(-1,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));break;
            case Key.OemCloseBrackets when quadOpen:QuadEventStep(1,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));break;
            case Key.D when RealLayer:TimingMenu();break;
            case Key.OemOpenBrackets when MapTransient:ChartReplay(-1);break;
            case Key.OemCloseBrackets when MapTransient:ChartReplay(1);break;
            case Key.OemOpenBrackets when RealLayer:DieStep(-1);break;
            case Key.OemCloseBrackets when RealLayer:DieStep(1);break;
            case Key.F1:if(ctrl)OpenLogicBench();else if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))ReferenceHelp();else Help();break;
            case Key.F when ctrl&&AtCarrier:ContactIndex();break;
            case Key.Y when !ctrl&&ContainsAdder&&(tier==3||RealLayer||quadOpen):MeasureAdder();break;
            case Key.A when !ctrl&&ContainsAdder&&(tier==3||RealLayer||quadOpen):CarryDialog();break;
            case Key.K when !ctrl&&(tier==1||RealLayer)&&Glass?.Probe!=null:ToggleFrame();break;
            case Key.O when !ctrl&&(tier==1||RealLayer)&&Glass?.Ports!=null:TerminalView();break;
            case Key.I when !ctrl&&C.Extended:StimulusPanel();break;
            case Key.P when !ctrl:if(C.Extended)ToggleSystemFloor();else Profiles();break;
            case Key.B when ctrl:ToggleSidebar();break;
            case Key.E when ctrl:EditSource();break;
            case Key.R when ctrl:Restart();break;
            case Key.F when ctrl:
                if(HasLayers&&tier==4){searchBox.Focus();searchBox.SelectAll();}
                else SearchDialog();
                break;
            case Key.D1:case Key.D2:case Key.D3:case Key.D4:
                if(!HasLayers)return;
                ChangeView(area,e.Key-Key.D0);break;
            default:return;
        }
        e.Handled=true;
    }
    void ToggleSidebar(){sidebar=AutoHideCode||!sidebar;if(immersive)priorSidebar=sidebar;forcedCode=sidebar;ResizeSurface();if(area==Area.Board)SetToolbar();}
}

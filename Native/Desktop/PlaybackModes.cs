using ChipLab.Silicon;
using System.Windows.Threading;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // A view preset has no machine, breakpoint, selection or camera state.
    enum Audience { Watch, Learn, Debug }
    Audience audience=Audience.Debug;
    static readonly string[] AudienceNames=["观赏","教学","调试"];
    string AudienceLabel=>AudienceNames[(int)audience];
    bool Viewing=>quadOpen&&audience==Audience.Watch;
    bool Learning=>quadOpen&&audience==Audience.Learn;
    bool ShowPinList=true,showLensTools=true,showIdentifiers=true,allowMoves=true,showAllReferences=true;
    bool showPinLabels=true,keepControls;
    sealed record ReadLayout(bool Code,bool Force,int Page,bool Pinned,double Width,double Scroll,bool AllRefs,
        bool Pins,bool Tools,bool Numbers,bool Labels,bool Fixed,bool Moves,bool Footprint,bool Stage,bool Whole,
        TraceView Trace,int Step,bool Sort);
    readonly Dictionary<Audience,ReadLayout> views=[];
    ReadLayout CurrentLayout(QuadSet q)=>new(immersive?priorSidebar:sidebar,forcedCode,dockPage,dockPin,dockWidthHint,dockScroll,
        showAllReferences,ShowPinList,showLensTools,showIdentifiers,showPinLabels,keepControls,allowMoves,q.Membership,q.StageOnly,
        wholeCycle,q.Trace,playUnit,sortChanges);
    void ApplyLayout(QuadSet q,ReadLayout view){
        sidebar=view.Code;if(immersive)priorSidebar=view.Code;
        forcedCode=view.Force;dockPage=view.Page;dockPin=view.Pinned;dockWidthHint=view.Width;dockScroll=view.Scroll;
        ShowPinList=view.Pins;showAllReferences=view.AllRefs;showLensTools=view.Tools;showIdentifiers=view.Numbers;
        showPinLabels=view.Labels;keepControls=view.Fixed;allowMoves=view.Moves;q.Membership=view.Footprint;
        q.StageOnly=view.Stage;wholeCycle=view.Whole;sortChanges=view.Sort;
        if(atlasView!=null)atlasView.StageOnly=q.StageOnly;
        if(q.Main.Wave==null)q.Trace=view.Trace;
        playUnit=view.Step;
    }
    void ReadAs(Audience next,bool reset=false){
        if(!quadOpen)QuadToggle();
        if(quad is not {} q)return;
        StopTour();
        if(!reset&&next==audience){WakeControls();return;}
        views[audience]=CurrentLayout(q);
        var original=views[Audience.Debug];
        var layout=!reset&&views.TryGetValue(next,out var prior)?prior:next switch{
            Audience.Watch=>new(false,false,-1,false,0,0,true,false,false,false,false,false,false,false,false,true,TraceView.Toggle,1,false),
            Audience.Learn=>new(false,false,0,false,0,0,false,false,true,false,true,false,false,false,true,false,TraceView.Dependency,0,false),
            _=>original
        };
        if(reset)pinnedView.Remove(next);
        audience=next;
        ApplyLayout(q,layout);
        if(next!=Audience.Watch)ClearTrail();
        StartMotion();
        // A preset switch may not move the user's inspection point, even
        // when returning to a previous automatic camera configuration.
        if(volume?.M==q.Inside)volume.AcknowledgeLocation();
        if(volume!=null){volume.More=false;volume.Panel=false;}
        QuadSync();SetToolbar();RefreshPlayer();ResizeSurface();WakeControls();
        scene.InvalidateVisual();liveBar.InvalidateVisual();
    }
    void ExitPresets(){
        if(quad is {} q&&audience!=Audience.Debug&&views.TryGetValue(Audience.Debug,out var saved)){
            ApplyLayout(q,saved);RefreshPlayer();
        }
        views.Clear();audience=Audience.Debug;
        controlDelay.Stop();orbit.Stop();showControls=true;ClearTrail();
    }
    readonly DispatcherTimer controlDelay=new(){Interval=TimeSpan.FromSeconds(2.4)};
    bool showControls=true;
    bool QuietStage=>Viewing&&immersive;
    bool ShowOverlays=>!QuietStage||keepControls||showControls||scene.KeyboardTarget!=""||!play.IsEnabled||
        volume is {Panel:true} or {More:true} or {Ruler:true}||overlay!=null;
    void WakeControls(){
        controlDelay.Stop();
        if(!showControls){showControls=true;scene.InvalidateVisual();}
        if(QuietStage&&!keepControls&&play.IsEnabled)controlDelay.Start();
    }
    void InitControls(){
        scene.MouseMove+=(_,_)=>{if(QuietStage)WakeControls();};
        scene.GotKeyboardFocus+=(_,_)=>WakeControls();
        controlDelay.Tick+=(_,_)=>{
            controlDelay.Stop();
            if(!QuietStage||!play.IsEnabled||scene.IsMouseCaptured)return;
            if(scene.HoverKey!=""&&scene.Pointer.Y is >0&&(scene.Pointer.Y<55||scene.Pointer.Y>scene.ActualHeight-65)){
                controlDelay.Start();return;
            }
            showControls=false;scene.InvalidateVisual();
        };
    }
    void ModeRow(StackPanel p,params (string Title,bool On,Action Go)[] items){
        var row=GridOf(Enumerable.Repeat(-1d,items.Length).ToArray(),[0]);
        for(int i=0;i<items.Length;i++){
            var item=items[i];var b=Btn(item.Title,item.Go,accent:item.On);
            row.Add(b.Margin(i==0?0:4,4,0,2),i);
        }
        p.Children.Add(row);
    }
    void SetTraceMode(QuadSet q,TraceView mode){
        if(q.Main.Wave!=null){Notify("先在传播时间轴返回稳态，当前事件仍保留。");return;}
        q.Trace=mode;
        if(volume is {} v&&v.M==q.Inside){if(v.Inspecting)v.Signals(true);else v.Plain=false;}
        ClearTrail();SetToolbar();QuadSync();scene.InvalidateVisual();
    }
    void PlaybackOptions(QuadSet q){
        if(q!=quad)return;
        var p=Sheet("观看方式    /    "+AudienceLabel,
            "Ctrl+6 观赏     Ctrl+7 教学     Ctrl+8 调试     Ctrl+9 观看设置     F11 沉浸。三种预设共用当前布局、镜头、程序和时钟。",770,770);
        void Choose(Audience role){CloseSheet();ReadAs(role);}
        void Set(Action go){CloseSheet();go();scene.InvalidateVisual();}
        ModeRow(p,("观赏    逐拍",Viewing,()=>Choose(Audience.Watch)),
            ("教学    逐步",Learning,()=>Choose(Audience.Learn)),("调试    多窗",audience==Audience.Debug,()=>Choose(Audience.Debug)));
        DocLine(p,"主视图",Viewing?"收起两侧栏。按 F11 播放时自动隐藏工具，移动鼠标或按键唤回。":
            Learning?"保留当前操作、下一步提示和一张相关参考图。点联动可显示其余三层。":"保留完整控件和可复制的实例路径。手动调整的辅助区会随预设保存。");
        SectionLabel(p,"图例与比较对象");
        DocLine(p,QuadTraceName(),TraceExplanation(q),Nav);
        ModeRow(p,("依赖",q.Trace==TraceView.Dependency,()=>Set(()=>SetTraceMode(q,TraceView.Dependency))),
            ("翻转",q.Trace==TraceView.Toggle,()=>Set(()=>SetTraceMode(q,TraceView.Toggle))),
            ("导通",q.Trace==TraceView.Conducting,()=>Set(()=>SetTraceMode(q,TraceView.Conducting))),
            (q.Membership?"归属 ✓":"归属",q.Membership,()=>Set(()=>q.Membership=!q.Membership)));
        if(!C.Isolated)ModeRow(p,(ScopeName+"   ⇄",StageWindow,()=>Set(SwitchWindow)),
            (following?"跟随目标":"锁定目标",following,()=>Set(QuadFollow)),(allowMoves?"镜头跟随":pinnedView.Contains(audience)?"固定镜头":"播放固定",allowMoves,()=>Set(ToggleMoves)));
        DocLine(p,"01 与 04","金色分布表示模块全部归属，白色准星定位所选单元。全片依赖按 IF 蓝、ID 紫、EX 青绿、MEM 橙、WB 黄绿显示。开关状态与实际升降另看相应图例。");
        SheetLink(p,"工艺观赏    Ctrl+I",ProcessTip,()=>Set(ToggleProcess),HasVolume&&volume!.Inspecting);
        SectionLabel(p,"显示内容");
        ModeRow(p,(ShowPinList?"触点表 ✓":"触点表",ShowPinList,()=>Set(()=>ShowPinList=!ShowPinList)),
            (showLensTools?"三维工具 ✓":"三维工具",showLensTools,()=>Set(()=>showLensTools=!showLensTools)),
            (showIdentifiers?"完整编号 ✓":"完整编号",showIdentifiers,()=>Set(()=>showIdentifiers=!showIdentifiers)),
            (showPinLabels?"器件标注 ✓":"器件标注",showPinLabels,()=>Set(()=>showPinLabels=!showPinLabels)));
        ModeRow(p,("程序和寄存器",sidebar&&!AutoHideCode,()=>Set(ToggleSidebar)),
            (sortChanges?"暂停按变化排":"稳定触点顺序",sortChanges,()=>Set(()=>sortChanges=!sortChanges)),
            (keepControls?"固定播放栏":"自动收起播放栏",keepControls,()=>Set(()=>{keepControls=!keepControls;WakeControls();})));
        MotionOptions(p,q);
        if(bitWalk!=null)SheetLink(p,"位追踪 · 返回来源","恢复原来的布局与镜头，时钟保持。",EndBitWalk);
        else if(SelectedBit(q) is {} b)SheetLink(p,"追一位    /    "+BitName(b),"载板、模块、原图、触发器、接线和器件。",()=>StartBitWalk(q,b));
        if(!C.Isolated)SheetLink(p,Tour!=null?"返回演示目录":"21 怎样变成 42？    /    Ctrl+J","从同址回读到上升沿，比较单周期与流水线。",StartLoadLesson);
        SheetLink(p,"当前操作与信号",FocusWords(q),()=>OperationSheet(q));
        SheetLink(p,"布局与联动","用 Ctrl+1 至 Ctrl+5 自由切换。点手动锁定后，镜头和选中目标可分别控制。",()=>{CloseSheet();SetSpace(SpaceMode.Lead,quadActive);});
        if(audience!=Audience.Debug)SheetLink(p,"重置这套观看预设","保留当前相机和时钟，恢复默认辅助面板。",()=>{CloseSheet();ReadAs(audience,true);});
    }
    void ToggleMoves(){
        allowMoves=!allowMoves;
        if(allowMoves)pinnedView.Remove(audience);else {pinnedView.Add(audience);CancelEndpoint();}
        if(quad is not {} q)return;
        if(allowMoves){
            q.Chase=true;q.Anchor=-1;q.ShowLocal=true;
            if(volume is {} v&&v.M==q.Inside){v.Chase=true;v.Follow=-1;}
            QuadSync();
        }
        scene.InvalidateVisual();
    }
}

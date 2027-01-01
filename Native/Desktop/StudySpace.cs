using ChipLab.Silicon;
using System.Windows.Media.Animation;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    enum SpaceMode { Grid, Lead, Pair, Full, Stack }
    SpaceMode space,priorSpace;
    int lead=4,leftPair=3,rightPair=4,selectSide;
    bool immersive;
    WindowStyle priorStyle;
    WindowState priorWindow;
    ResizeMode priorResize;
    bool priorMax,priorSidebar;
    static readonly string[] spaceTitles=["总览","主视图","对照","沉浸","展开"];
    static readonly string[] viewTitles=["","封装与裸片","功能模块","逻辑电路","晶体管版图"];
    readonly Rect[] boxes=new Rect[5],fromBoxes=new Rect[5];
    readonly Point[] linkTo=new Point[5];
    readonly Matrix[] stackPose=new Matrix[5];
    double stackYaw=-22,stackPitch=28,stackScale=1;
    Vector stackPan;
    static readonly DependencyProperty spaceBlend=DependencyProperty.Register("SpaceBlend",typeof(double),typeof(Shell),
        new PropertyMetadata(1.0,(o,_)=>((Shell)o).scene.InvalidateVisual()));
    double Blend=>(double)GetValue(spaceBlend);
    void AnimateSpace(bool animate){
        BeginAnimation(spaceBlend,null);
        if(animate&&!App.Testing&&SystemParameters.ClientAreaAnimation)
            BeginAnimation(spaceBlend,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(270)){
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseInOut},FillBehavior=FillBehavior.Stop});
    }
    // Preserve the exact window and source pane that were present on entry.
    // Only window chrome changes. The computer, breakpoints and the four cameras survive.
    void SetImmersion(bool enable){
        if(enable==immersive)return;
        immersive=enable;
        if(enable){
            priorSidebar=sidebar;priorStyle=FrameHost.WindowStyle;priorResize=FrameHost.ResizeMode;priorWindow=FrameHost.WindowState;
            priorMax=FrameHost.Topmost;
            if(!App.Testing){FrameHost.WindowState=WindowState.Normal;FrameHost.WindowStyle=WindowStyle.None;FrameHost.ResizeMode=ResizeMode.NoResize;FrameHost.WindowState=WindowState.Maximized;}
        }else{
            if(!App.Testing){FrameHost.WindowState=WindowState.Normal;FrameHost.WindowStyle=priorStyle;FrameHost.ResizeMode=priorResize;FrameHost.Topmost=priorMax;FrameHost.WindowState=priorWindow;}
            sidebar=priorSidebar;
        }
        foreach(UIElement u in main.Children)if(u!=body)u.Visibility=enable?Visibility.Collapsed:Visibility.Visible;
        foreach(UIElement u in stage.Children)if(u!=sceneFrame&&u!=layerRail)u.Visibility=enable?Visibility.Collapsed:Visibility.Visible;
        stage.RowDefinitions[0].Height=new(enable?0:46);
        stage.RowDefinitions[3].Height=new(enable?0:39);
        ResizeSurface();scene.Focus();
    }
    void ExitStudy(){
        CancelSpread();
        SetImmersion(false);space=SpaceMode.Grid;lead=4;selectSide=0;Array.Clear(boxes);
        AnimateSpace(false);
    }
    void ToggleImmersion(){
        if(immersive){SetSpace(priorSpace,lead);return;}
        int target=quadOpen?space==SpaceMode.Lead?lead:quadActive:HasLayers&&tier>0?tier:4;
        SetSpace(SpaceMode.Full,target);
    }
    void OpenOriginal(){
        if(!quadOpen)QuadToggle();
        if(quadOpen&&quad is {} q){
            if(!q.Diagram)ChartToggle();
            SetSpace(SpaceMode.Lead,3);
            quadActive=3;
            scene.InvalidateVisual();
        }else{
            ChangeView(C.Isolated||area==Area.Cache?Area.Cache:Area.Cpu,3);
        }
    }
    void OpenStudy(Area dest){
        if(!RequestBoard(dest,true))OpenStudyReady(dest);
    }
    void OpenStudyReady(Area dest){
        ChangeView(dest);
        if(HasLayers&&Glass!=null)SetSpace(SpaceMode.Stack,4,unfold:!introducedStack);
    }
    bool introducedStack;
    void SelectLayout(SpaceMode next)=>SetSpace(next,unfold:next==SpaceMode.Stack);
    void SetSpace(SpaceMode next,int target=0,bool unfold=false){
        if(next!=SpaceMode.Stack)CancelSpread();
        if(!quadOpen)QuadToggle();
        if(!quadOpen||quad==null)return;
        if(target<1||target>4)target=space==SpaceMode.Lead?lead:quadActive;
        if(next==SpaceMode.Stack){
            // Switching chips reuses the camera and its four projected planes.
            // Only an explicit unfold (or first entry) can animate their spacing.
            if(unfold||!introducedStack){introducedStack=true;Explode();}
        }
        if(space==next&&target==lead&&selectSide==0)return;
        Array.Copy(boxes,fromBoxes,boxes.Length);
        bool swap=space==SpaceMode.Lead&&next==SpaceMode.Lead&&target!=lead;
        bool animate=swap||space==SpaceMode.Grid&&next==SpaceMode.Lead||space==SpaceMode.Lead&&next==SpaceMode.Grid;
        if(next==SpaceMode.Full&&space!=SpaceMode.Full)priorSpace=space;
        if(next==SpaceMode.Pair&&target!=leftPair&&target!=rightPair)target=rightPair;
        selectSide=0;space=next;lead=quadActive=target;
        SetImmersion(next==SpaceMode.Full);ResizeSurface();AnimateSpace(animate);WakeControls();
        liveBar.InvalidateVisual();breadcrumb.InvalidateVisual();
        scene.InvalidateVisual();SetToolbar();
    }
    void PickPair(int side,int layer){
        if(leftPair==layer||rightPair==layer){
            if((side==1?leftPair:rightPair)!=layer)(leftPair,rightPair)=(rightPair,leftPair);
        }else if(side==1)leftPair=layer;else rightPair=layer;
        selectSide=0;quadActive=layer;scene.InvalidateVisual();
    }
    static bool InsidePlane(Matrix matrix,Point pt,Rect v){
        if(!matrix.HasInverse)return false;
        matrix.Invert();return v.Contains(matrix.Transform(pt));
    }
    const double StoryW=625,StoryH=265;
    int StudyAt(Point pt){
        if(quad==null)return 0;
        if(space==SpaceMode.Stack){
            for(int k=1;k<=4;k++)if(InsidePlane(stackPose[k],pt,new(0,0,StoryW,StoryH)))return k;
            return 0;
        }
        return quad.At(pt);
    }
    bool StudyClick(Point pt,bool twice,Zone? hit){
        if(!quadOpen||quad is not {} q)return false;
        if(storage!=null)return false;
        if(hit?.Key.StartsWith("space-")==true||hit?.Key.StartsWith("play-")==true)return false;
        if(selectSide!=0){selectSide=0;scene.InvalidateVisual();return true;}
        int k=StudyAt(pt);
        if(k==0)return false;
        if(space==SpaceMode.Stack||(space==SpaceMode.Lead&&k!=lead)){SetSpace(SpaceMode.Lead,k);return true;}
        if(k==3&&q.Diagram&&twice&&hit?.Key.StartsWith("map-")==true){
            quadActive=3;(hit.DoubleClick??hit.Action)();return true;
        }
        if(twice&&space==SpaceMode.Lead&&k==lead){ToggleImmersion();return true;}
        quadActive=k;
        if(space!=SpaceMode.Grid)return false;
        if(hit!=null)hit.Action();else QuadTap(pt,false);
        if(quad==q&&overlay==null&&space==SpaceMode.Grid)SetSpace(SpaceMode.Lead,k);
        return true;
    }
    void StudyBar(Ink i,QuadSet q,bool dense,double stripe){
        var m=q.Inside;
        double w=i.W<835?46:55,x=6,y=(stripe-25)/2;
        for(int n=0;n<5;n++){
            int id=n;bool on=(int)space==id;
            var r=new Rect(x,y,w+(n==1?10:0),25);
            if(i.Over(r))i.Rect(r.X,r.Y,r.Width,r.Height,Lift,2);
            if(on)i.L(r.Left+6,stripe-1.5,r.Right-6,stripe-1.5,Nav,2);
            i.T(spaceTitles[n],r.X+r.Width*.5,r.Y+3.2,12.4,on?Nav:Sub,on,0,r.Width-3,.5);
            string tip=new[]{"四个窗口同时观察。点任一层放到左侧","左侧专注操作，右侧三个观察窗继续运行","任意两层并排，点标题可换层","隐藏工作区面板，按 F11 返回","拖动旋转四个活动切片，滚轮缩放，点切片进入主视图"}[n];
            i.Target(r,"space-mode-"+id,()=>SelectLayout((SpaceMode)id),tip+"  ·  Ctrl + "+(id+1),caption:spaceTitles[n]);
            x=r.Right+2;
        }
        if(m.Wave!=null)QuadEventRibbon(i,q,stripe,dense);
        double right=i.W-7;
        void Tool(string label,string key,double width,Action go,string tip,bool active=false){
            if(right-width<x)return;
            right-=width+2;var r=new Rect(right,y,width,25);
            if(i.Over(r)||active)i.Rect(r.X,r.Y,r.Width,r.Height,active?NavFill:Lift,2);
            i.T(label,right+width/2,y+3,12.3,active?Nav:Sub,active,0,width-3,.5);i.Target(r,key,go,tip,caption:label);
        }
        Tool(AudienceLabel+" ▾","play-preset",62,()=>PlaybackOptions(q),"观看方式、图例和辅助面板 · Ctrl+9",audience!=Audience.Debug);
        int count=q.Main.Watches.Count;
        Tool("单层","space-leave",46,QuadToggle,"返回芯片切片 · Q");
        Tool(count>0?"断点 "+count:"单管调试","quad-device",71,()=>DeviceLab(),"四端、上游、器件断点与故障推演 · Ctrl+X",count>0);
        if(m.Wave==null)Tool("传播","quad-event-start",45,()=>QuadEventStart(),"观察上次边沿的实际网表事件。按 D 可切换传播精度。");
        Tool(QuadTraceName(),"space-trace",72,QuadChangeTrace,"数据依赖、实际翻转和开关导通");
        Tool(following?"跟随":"已锁定","space-follow",61,QuadFollow,"锁定只限制随执行更换目标，仍可主动选择",!following);
        if(bitWalk is {} trip)Tool("回来源","play-exit-trip",61,EndBitWalk,"恢复进入位追踪之前的布局，不回退时钟");
        else if(SelectedBit(q) is {} point)Tool("追一位","play-drill",61,()=>StartBitWalk(q,point),"沿当前位追到放置、接线与器件");
        if(space!=SpaceMode.Lead)Tool("讲解","space-explain",47,()=>ShowDock(1),"按当前选择讲解，时钟不变");
        if(right-x>125&&showIdentifiers){
            i.L(x+7,y+4,x+7,y+21,Line);
            string tech=m.D.Key+"   /   "+CurrentSource+(right-x>236?"   ·   "+m.D.Report.Gds[..8]:"");
            i.T(tech,x+20,y+4,11.8,Sub,false,1,right-x-26);
            i.Target(new(x+9,y,right-x-9,25),"space-scope",()=>IdentitySheet(q),RunConditions+"\n"+m.D.Report.Gds);
        }
        i.L(0,stripe-.5,i.W,stripe-.5,Line);
    }
    void LayoutStudy(Ink i,double top,double gap){
        double w=i.W-2*gap,h=i.H-top-gap,half=(w-gap)/2,z=(h-gap)/2;
        Array.Clear(boxes);
        switch(space){
            case SpaceMode.Grid:
                for(int k=1;k<=4;k++)boxes[k]=new(gap+((k-1)%2)*(half+gap),top+((k-1)/2)*(z+gap),half,z);
                break;
            case SpaceMode.Lead:
                LayoutDock(w,h,top,gap);
                break;
            case SpaceMode.Pair:
                boxes[leftPair]=new(gap,top,half,h);boxes[rightPair]=new(gap+half+gap,top,half,h);break;
        }
        double a=Blend;
        if(a>=1)return;
        for(int k=1;k<=4;k++){
            var u=fromBoxes[k];var v=boxes[k];
            if(u.Width<1||v.Width<1)continue;
            boxes[k]=new(u.X+(v.X-u.X)*a,u.Y+(v.Y-u.Y)*a,u.Width+(v.Width-u.Width)*a,u.Height+(v.Height-u.Height)*a);
        }
    }
    void ChoosePane(Ink i){
        if(selectSide==0)return;
        int current=selectSide==1?leftPair:rightPair;var r=boxes[current];
        double x=r.X+8,y=r.Y+34;
        i.Rect(x,y,186,151,"#FB101F2C",7,Line2);
        for(int n=1;n<=4;n++){
            int k=n;var item=new Rect(x+5,y+6+35*(k-1),176,33);
            if(i.Over(item)||current==k)i.Rect(item.X,item.Y,item.Width,item.Height,current==k?Teal:Line2,4);
            i.T("0"+k,item.X+9,item.Y+7,12.8,tierColors[k],true,1);
            i.T(viewTitles[k],item.X+36,item.Y+6,13.2,current==k?Mint:Bright,true);
            i.Target(item,"space-select-"+k,()=>PickPair(selectSide,k),"选择"+viewTitles[k]);
        }
    }
    void FullStudy(Ink i,QuadSet q){
        int k=lead;
        var m=q.Inside;
        bool floatBar=QuietStage&&m.Wave==null;
        double top=floatBar?0:42+(m.Wave!=null?44:0),h=Math.Max(82,i.H-top-(floatBar?0:52));
        var box=new Rect(0,top,i.W,h);q.Frames[k]=box;
        i.Clip(box);
        DrawStudyContent(i,q,k,box);
        i.Pop();
        if(!ShowOverlays&&floatBar)return;
        i.Rect(0,0,i.W,42,"#0D1721");i.L(0,41,i.W,41,Line);
        i.T("0"+k+"   "+viewTitles[k],18,10,14,tierColors[k],true);
        string context=m.Cell>=0?PathLabel(m,m.Cell):m.D.Report.Top;
        context=System.Text.RegularExpressions.Regex.Replace(context,@"@\d+,\d+","").Replace("/","  ›  ");
        if(m.Chip!=null)context+="  ›  "+m.Chip.Name+"  "+m.Chip.M.Name;
        if(m.Fet is {} t)context+="  ›  "+t.Type+"   T"+m.DeviceId;
        double room=Math.Max(60,i.W-474);
        if(showIdentifiers){
            i.T(StatusIdentity(q)+"    ·    "+BrowseTag,159,3,12.5,following?Bright:Gold,true,0,room);
            i.T(context,159,20,11.9,Sub,false,0,room);
        }else{
            i.T(PlaybackTime()+"    "+FocusWords(q),159,3,12.6,Bright,true,0,room);
            i.T(TraceExplanation(q),159,20,11.9,Sub,false,0,room);
        }
        i.Target(new(151,1,room,39),"physical-context",()=>OperationSheet(q),context+"\n打开操作、来源和识别依据");
        if(m.Wave!=null)QuadEventRibbon(i,q,42,false);
        void Click(string label,int id,double x0,double y0,double width,Action act,string tip,bool active=false){
            var r=new Rect(x0,y0,width,31);
            i.Rect(r.X,r.Y,r.Width,r.Height,active?Mint:i.Over(r)?Line2:Lift,6,active?Mint:Line2);
            i.T(label,r.X+width*.5,r.Y+6,12.6,active?Coal:Bright,true,0,width-4,.5);
            i.Target(r,"space-full-"+id,act,tip,caption:label);
        }
        Click(AudienceLabel+" ▾",12,i.W-303,5,70,()=>PlaybackOptions(q),"观看预设与辅助面板 · Ctrl+9");
        Click(QuadTraceName(),10,i.W-225,5,99,QuadChangeTrace,"切换依赖、翻转与导通");
        Click("退出   F11",11,i.W-118,5,104,ToggleImmersion,"恢复此前的布局和窗口");
        double x=i.W*.5-175,y=i.H-42;
        if(floatBar)i.Rect(0,i.H-52,i.W,52,Pane);
        i.L(0,i.H-52,i.W,i.H-52,Line);
        if(x>282){
            i.T(PlaybackTime(),17,y-5,12.5,Nav,true,0,x-29);
            TraceLegend(i,q,new(12,y+13,x-20,23));
        }else i.T(PlaybackTime(),18,y+6,13,Gold,true,1,Math.Max(40,x-35));
        Click("上一拍",1,x,y,64,()=>Run(C.Undo),"Ctrl + ←");
        Click(play.IsEnabled?"暂停":"播放",2,x+71,y,64,TogglePlay,"空格",true);
        Click("下一拍",3,x+142,y,64,()=>Run(()=>Forward(true)),"F10");
        Click("单沿",4,x+213,y,59,()=>Run(()=>OneEdge()),"F9");
        Click("提交",5,x+279,y,65,()=>Run(StepInstruction),"F12");
        if(!IsPathPane(q,k))Click("适应",6,i.W-165,y,62,()=>QuadFit(k),"Home");
        Click(following?"跟随":"锁定",7,i.W-96,y,77,QuadFollow,"跟随当前指令或固定选中的单元");
    }
    string DrawStudyContent(Ink i,QuadSet q,int k,Rect body){
        string caption=k switch{
            1=>QuadOutside(i,q,body),2=>q.Distribution?ModulePicture(i,q,body):QuadArchitecture(i,q,body),
            3=>QuadLogic(i,q,body),_=>QuadSilicon(i,q,body)
        };
        // An unplaced logical selection keeps the camera for orientation,
        // but the viewport is no longer evidence for a particular gate.
        if(k is 1 or 4&&!following&&q.Main.Cell<0&&q.Main.Net<0&&
            (q.Choice!=null||atlasView?.Note is {Length:>0})&&body.Width>145&&body.Height>74){
            string message=body.Width<365?"无对应实例 · 保留视野":"无对应实例    /    保留上次观察位置";
            double w=Math.Min(body.Width-16,body.Width<365?155:238);
            double x=body.X+(body.Width-w)/2,y=body.Bottom-(body.Height>154?65:27);
            i.Rect(x,y,w,23,Pane,2,Line2);
            i.T(message,x+w/2,y+3,12,Gold,true,0,w-7,.5);
            caption=ScopeTag(q);
        }
        return caption;
    }
}

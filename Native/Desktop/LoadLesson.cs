using ChipLab.Silicon;
using System.Windows.Automation;
using System.Windows.Threading;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    enum LoadPoint { Store, Read, WriteBus, Word, Loop, Before, After, Sum, Result }
    sealed record LoadTrace(int Store,int Read,int Write,int Execute,int Finish,int Register,int Destination,
        uint Address,uint Stored,uint Loaded,uint Prior,uint A,uint B,uint Y,uint BeforeAdd,uint Saved,
        bool Hit,bool Stalled,bool Bubble,uint FromA,uint FromB,int Token,int UsedBy,int Accepted)
    {
        public int Cycle(LoadPoint point)=>point switch{
            LoadPoint.Store=>Store,LoadPoint.Read=>Read,LoadPoint.Sum=>Execute,LoadPoint.Result=>Finish,_=>Write
        };
        public static int Stage(LoadPoint point)=>point switch{LoadPoint.Store or LoadPoint.Read=>3,LoadPoint.Sum=>2,_=>4};
        public static bool High(LoadPoint point)=>point is LoadPoint.After or LoadPoint.Result;
        public static LoadTrace ReadProgram(Computer start){
            // Find dynamic occurrences and accepted writes by running a separate
            // educational machine. No physical coordinates or cycles are inferred
            // from a demo name, register number or example value.
            var c=start.Fork();c.Seek(0);
            int store=0,read=0,write=0,ex=0,rd=-1,dest=-1,tok=0,user=0;
            uint addr=0,data=0,loaded=0,old=0,a=0,b=0,y=0,aSrc=0,bSrc=0,reg=0;
            bool hit=false,wait=false,bubble=false;
            var alu=c.F.Cpu.Sub("ALU");
            while(!c.End&&c.Cycle<=80){
                var x=c.Observe();var e=c.Slots[2];
                if(store==0&&x.Store){store=c.Cycle;addr=x.Memory.Address;data=x.Memory.Data;}
                if(store>0&&c.Cycle>store&&read==0&&x.Load&&x.Memory.Address==addr){
                    read=c.Cycle;tok=x.Issue.Token;rd=(int)(x.Issue.Ir>>16&31);loaded=c.CurrentData;hit=c.Hit;
                }
                if(store!=0&&x.Flow.LoadUse&&e.Op=="lw")wait=true;
                if(read!=0&&c.Piped&&!e.Valid&&wait)bubble=true;
                if(read!=0&&x.Wb.Token==tok&&x.RegisterWrite&&x.Destination==rd){
                    write=c.Cycle;old=c.F.Gpr(rd);
                }
                if(read!=0&&ex==0&&e is {InProgram:true,Valid:true}&&e.Op=="addu"&&
                    (e.Ir>>21&31)==rd&&(e.Ir>>16&31)==rd){
                    user=e.Token;ex=c.Cycle;dest=(int)(e.Ir>>11&31);reg=c.F.Gpr(rd);
                    a=c.F.Word(alu.Port(1));b=c.F.Word(alu.Port(2));y=c.F.Word(alu.Port("outputA"));
                    if(c.Piped){aSrc=c.F.Bus("FW_A");bSrc=c.F.Bus("FW_B");}
                }
                if(write!=0&&ex!=0&&x.RegisterWrite&&x.Wb.Token==user&&x.Destination==dest){
                    int finish=c.Cycle;c.Tick();
                    return new(store,read,write,ex,finish,rd,dest,addr,data,loaded,old,a,b,y,reg,c.F.Gpr(dest),hit,wait,bubble,aSrc,bSrc,tok,user,c.Retired);
                }
                c.Tick();
            }
            throw new InvalidDataException("当前示例未出现可复核的同址读写与双源加法。");
        }
    }
    sealed class LoadLesson(Image32 image,LoadTrace single,LoadTrace pipe)
    {
        public readonly Image32 Image=image;
        public readonly LoadTrace Single=single,Pipe=pipe;
        public LoadPoint[] Steps(bool piped)=>piped?
            [LoadPoint.Store,LoadPoint.Read,LoadPoint.WriteBus,LoadPoint.Word,LoadPoint.Loop,LoadPoint.Before,LoadPoint.Sum,LoadPoint.After,LoadPoint.Result]:
            [LoadPoint.Store,LoadPoint.Read,LoadPoint.WriteBus,LoadPoint.Word,LoadPoint.Loop,LoadPoint.Before,LoadPoint.After,LoadPoint.Sum,LoadPoint.Result];
        public int Index;
        public int Lane;
        public bool ShowAll;
    }
    LoadLesson? loadLesson;
    LoadLesson? Tour=>loadLesson is {} live&&quadOpen&&!C.Isolated&&area==Area.Cpu&&!C.Extended&&C.Linked&&
        ReferenceEquals(live.Image,C.Program)&&quad?.Inside.Wave==null?live:null;
    readonly DispatcherTimer lessonClock=new(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(3.5)};
    bool movingLesson,tourInterrupted;
    void InitTour(){
        lessonClock.Tick+=(_,_)=>NextExplanation();
        scene.PreviewMouseDown+=(_,_)=>{if(lessonClock.IsEnabled&&scene.Hit(Mouse.GetPosition(scene))?.Key!="play-guide-run")StopTour();};
        scene.PreviewMouseWheel+=(_,_)=>StopTour();
    }
    void StopTour(){
        if(lessonClock.IsEnabled){
            lessonClock.Stop();
            RefreshPlayer();RunState();scene.InvalidateVisual();
        }
    }
    void PlayTour(){
        lessonClock.Start();
        RefreshPlayer();RunState();scene.InvalidateVisual();
    }
    void NextExplanation(){
        if(Tour is not {} t||bitWalk!=null||overlay!=null||space is SpaceMode.Stack or SpaceMode.Full||
            !OnLessonStep(t)||t.Index+1>=t.Steps(C.Piped).Length){StopTour();return;}
        if(movingLesson)return;
        bool run=lessonClock.IsEnabled;
        movingLesson=true;
        try{
            tourInterrupted=false;
            GoToLesson(t.Index+1);
            if(run&&!tourInterrupted&&t.Index<t.Steps(C.Piped).Length-1&&overlay==null)PlayTour();
        }finally{movingLesson=false;}
    }
    void ToggleExplanations(){
        if(lessonClock.IsEnabled){StopTour();return;}
        if(Tour is not {} t)return;
        Stop();
        if(!OnLessonStep(t)||t.Index==t.Steps(C.Piped).Length-1)GoToLesson(t.Index==t.Steps(C.Piped).Length-1?0:t.Index);
        if(overlay==null)PlayTour();
    }
    // A completed practice can open a second simulation *in this frame*.
    // Its live instructor, source selection, lenses and history stay mounted.
    bool practiceSum,sumPriorLight;
    void MountPracticeSum(){
        content.RowDefinitions.Add(new(){Height=GridLength.Auto});
        content.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});
        Grid.SetRow(main,1);
        var back=Btn("返回第一课",LeavePracticeSum,"back","保留结课时的 C5、选择和镜头 · Esc",flat:true);
        AutomationProperties.SetAutomationId(back,"sum-return");
        var row=Row(back,Txt("选做    /    原练习停在 C5",12.6,Sub).Margin(16,0,0,0));
        content.Add(Hair(row.Margin(11,2,12,2),new(0,0,0,1),Chrome));
        InstallLoadLesson();
        scene.Focus();
    }
    void LeavePracticeSum(){
        if(!practiceSum||released||FrameHost.Current!=this)return;
        Stop();StopPointerHelp();CloseSheet();
        if(immersive)SetImmersion(false);
        if(LightMode!=sumPriorLight)SetTheme(sumPriorLight,false);
        FrameHost.CloseSnapshot(this);
    }
    void StartLoadLesson(){
        Stop();CloseSheet();
        if(Tour!=null){LessonIndex();return;}
        if(CompletedPathWrite()!=null&&FrameHost.Current==this){
            FrameHost.ShowSnapshot(this,new Shell(FrameHost){practiceSum=true,sumPriorLight=LightMode});
            return;
        }
        LaunchHardwarePreview("21 怎样变成 42？",w=>w.InstallLoadLesson());
    }
    void InstallLoadLesson(){
        Stop();CloseSheet();
        if(quadOpen)QuadClose();
        path=MemoryPath.Linked;SetProfile(false);Switch(Mode.Single);
        var demo=Asm.Demos[0];var image=Asm.Compile(demo.Source);
        LoadProgram(image,demo.Title);
        if(!machines.TryGetValue((Mode.Pipeline,MemoryPath.Linked,false),out var alternate))
            machines[(Mode.Pipeline,MemoryPath.Linked,false)]=alternate=Computer.Create(App.ModelFolder,Mode.Pipeline,image);
        var single=LoadTrace.ReadProgram(C);var pipe=LoadTrace.ReadProgram(alternate);
        loadLesson=new(image,single,pipe);
        followPort=InterfaceView.Data;followLane=0;watchStart=8;
        ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,2);
        ReadAs(Audience.Learn);GoToLesson(practiceSum?Array.IndexOf(loadLesson.Steps(false),LoadPoint.Sum):0);
    }
    bool OnLessonStep(LoadLesson t){
        var stop=t.Steps(C.Piped)[t.Index];var a=C.Piped?t.Pipe:t.Single;
        return C.Cycle==a.Cycle(stop)+(LoadTrace.High(stop)?1:0)&&F.High==LoadTrace.High(stop)&&
            (F.High||C.Scope==LoadTrace.Stage(stop));
    }
    void GoToLesson(int index){
        if(storage!=null)LeaveStorage();
        if(bitWalk!=null)EndBitWalk();
        if(Tour is not {} lesson||quad is not {} q)return;
        Stop();CloseSheet();
        var steps=lesson.Steps(C.Piped);
        int prior=lesson.Index;lesson.Index=Math.Clamp(index,0,steps.Length-1);
        var stop=steps[lesson.Index];var trace=C.Piped?lesson.Pipe:lesson.Single;
        int cycle=trace.Cycle(stop),stage=LoadTrace.Stage(stop);
        bool high=LoadTrace.High(stop);
        int gate=RegisterGate(trace.Register,lesson.Lane);
        var selected=VerifiedBit(q,gate);
        // Adjacent diagram stops reuse the very same clock and sample.
        bool keep=stop==LoadPoint.After&&selected is {} active&&q.Inside.Cell==active.Loop.Dff&&
            q.Inside.Mos>=0&&steps[prior] is LoadPoint.Before or LoadPoint.Sum;
        // A repeated visit to the same high sample (e.g. a lane change) must
        // not replay an edge. Timed playback also checks intermediate clocks,
        // including the pipeline cycle between the load and the final sum.
        bool BreakHere(bool fetched){
            bool address=fetched&&!C.End&&stops.Contains(BreakAddress(F.Pc));
            if(!CheckNetStop()&&!address)return false;
            if(address)Notify("取指断点   "+Hex(F.Pc,4));
            tourInterrupted=true;Sync();return true;
        }
        if(!(high&&F.High&&C.Cycle==cycle+1)){
            if(movingLesson&&C.Cycle<=cycle){
                if(F.High){C.EdgeStep();if(BreakHere(false))return;}
                while(C.Cycle<cycle&&!C.End){C.Tick();if(BreakHere(true))return;}
            }else if(C.Cycle!=cycle||F.High)C.Seek(cycle-1);
            C.JumpScope(stage);
            if(high){C.EdgeStep();if(movingLesson&&BreakHere(true))return;}
        }
        tracked=0;
        // The load target and the sum have different destinations. Resolve
        // the latter from its accepted edge, even if the user pinned an
        // unchanged bit of the load earlier in the guide.
        int lane=lesson.Lane;
        if(stop==LoadPoint.Result){
            selected=null;
            if(F.High&&C.History.LastOrDefault() is {RegisterWrite:true,PriorRegister:uint old,SampledRegister:uint data} sum&&
                sum.WriteReg==trace.Destination&&sum.Slots[4].Token==trace.UsedBy){
                lane=LaneFor(-1,old,data);
                gate=RegisterGate(sum.WriteReg,lane);
                selected=VerifiedBit(q,gate);
            }
        }
        followLane=lane;followPort=InterfaceView.Data;
        if(!keep)ResumeAutoPick(q);
        q.Diagram=true;q.Distribution=false;q.ShowLocal=false;q.Chase=false;
        q.StageOnly=true;wholeCycle=false;
        q.Trace=stop==LoadPoint.Result?TraceView.Toggle:stop is LoadPoint.Before or LoadPoint.After?TraceView.Conducting:TraceView.Dependency;
        if(stop is not (LoadPoint.After or LoadPoint.Before))q.PendingPair=null;
        q.BackToBit=null;
        if(volume is {} v){v.Plain=false;v.Panel=v.More=false;}
        if(!keep){var s=ChartDomain(false);s.Reset();s.StageOnly=true;}
        q.WasFollowing=false;
        Sync();
        dockScroll=0;
        if(selected is {} b&&stop is LoadPoint.Word or LoadPoint.Loop or LoadPoint.Before or LoadPoint.After or LoadPoint.Result){
            var s=Atlas;
            if(stop is LoadPoint.Word or LoadPoint.Result){
                SetSpace(SpaceMode.Lead,3);
                ChartPath(s,b.Storage.Parent,b.Storage);
                ChartReverseWord(s.Here,b.Storage,b.Loop.Dff,b.Unit,F.Units[b.Unit].Y);
                ChartExpand(s,b.Storage);ChartPickBit(s,s.Here,b.Storage,b.Lane,false);
            }else if(stop==LoadPoint.Loop){
                ChartJumpGate(s,gate);
                PickPair(1,2);PickPair(2,3);SetSpace(SpaceMode.Pair,3);
            }else{
                var cell=q.Inside.D.Chips[b.Loop.Dff];
                int[] pairIds=Enumerable.Range(0,cell.M.Mos.Length)
                    .Where(k=>!cell.M.Mos[k].P&&(cell.M.Mos[k].Source==b.Loop.QPin||cell.M.Mos[k].Drain==b.Loop.QPin)).ToArray();
                var pairs=pairIds.SelectMany(k=>DirectPairs(q.Inside.D,cell,k)).Where(d=>d.Node==b.Loop.QPin).ToArray();
                int dev=pairs.Length==0?pairIds.FirstOrDefault(-1):pairs[0].N;
                if(keep&&pairs.Any(d=>d.Includes(q.Inside.Mos)))dev=q.Inside.Mos;
                QuadChoose(cell.Index,dev,chase:false,node:b.Loop.QPin);
                if(!keep){ChartInspectCell(s,cell.Index,cell.PinNet(b.Loop.QPin));s.Here.Node=b.Loop.QPin;}
                q.Spatial=true;SetSpace(SpaceMode.Lead,4);
                var pair=pairs.FirstOrDefault(d=>d.Includes(dev));
                if(pair.N!=pair.P){
                    if(!keep||volume?.Pair!=pair)q.PendingPair=pair;
                }else{
                    q.ShowLocal=q.Chase=true;FrameDevice(q);
                }
            }
        }else{
            SetSpace(SpaceMode.Lead,2);
            if(stop is LoadPoint.Word or LoadPoint.Loop or LoadPoint.Before or LoadPoint.After or LoadPoint.Result)
                Notify("此版图未确认对应的位回路。保留实际写回数据。");
        }
        SetToolbar();scene.InvalidateVisual();
    }
    void OtherTiming(){
        if(Tour is not {} t)return;
        var point=t.Steps(C.Piped)[t.Index];var mode=audience;CloseSheet();
        Switch(C.Piped?Mode.Single:Mode.Pipeline);
        if(!quadOpen)SetSpace(SpaceMode.Lead,2);
        ReadAs(mode);GoToLesson(Array.IndexOf(t.Steps(C.Piped),point));
    }
}
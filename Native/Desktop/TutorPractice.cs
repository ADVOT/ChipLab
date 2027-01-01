using System.Text.Json;
using System.Windows.Automation;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Preferences and chapter checkpoints only. No program or circuit data.
    sealed class TutorProgress
    {
        public bool Answered {get;set;}
        public int Revision {get;set;}
        public string? Lesson {get;set;}
        public int Step {get;set;}
        public Dictionary<string,int> Seen {get;set;}=[];
    }
    static string TutorPath=>Path.Combine(App.Capture??App.Observation??App.SettingsDir,"tutorial-v1.json");
    TutorProgress? tutorialProgress;
    TutorProgress Progress=>tutorialProgress??=ReadProgress();
    static TutorProgress DecodeProgress(string json){
        if(JsonSerializer.Deserialize<TutorProgress>(json) is not {Seen:not null} p)return new();
        if(p.Revision>=2)return p;
        // The old question could leave Lesson="path", Step=0 with no attempted
        // action. Keep the board as the first target for that untouched profile.
        int seen=Math.Clamp(p.Seen.GetValueOrDefault("path"),0,7);
        if(seen>0)p.Seen["path"]=seen+2;
        if(p.Lesson=="path")p.Step=seen==0&&p.Step<=0?0:Math.Clamp(p.Step,0,6)+2;
        p.Revision=2;
        return p;
    }
    static TutorProgress ReadProgress(){
        try{
            if(File.Exists(TutorPath)&&new FileInfo(TutorPath).Length<16384)
                return DecodeProgress(File.ReadAllText(TutorPath));
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){}
        return new();
    }
    bool progressWriteError;
    void SaveProgress(){
        try{
            Progress.Revision=2;
            Directory.CreateDirectory(Path.GetDirectoryName(TutorPath)!);
            File.WriteAllText(TutorPath,JsonSerializer.Serialize(Progress));
            progressWriteError=false;
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){
            if(!progressWriteError)Notify("本次可继续练习，进度暂时只保存在这个窗口。");
            progressWriteError=true;
        }
    }
    TutorLesson[]? book;
    TutorLesson[] Lessons=>book??=BuildTutorLessons();
    int LastChapter=>Math.Max(0,Array.FindIndex(Lessons,l=>l.Id==Progress.Lesson));
    int Bookmark(int n)=>Lessons[n].Id==Progress.Lesson?Math.Clamp(Progress.Step,0,Lessons[n].Tasks.Length-1):0;
    int Seen(int n)=>Math.Clamp(Progress.Seen.GetValueOrDefault(Lessons[n].Id),0,Lessons[n].Tasks.Length);

    sealed class Training(int lesson,int step)
    {
        public int Lesson=lesson,Step=step;
        public FirstWrite? Detour;
        public LoadWord? Offer;
        public readonly Canvas Choices=new(){ClipToBounds=true};
        public bool Busy=true,Matched,Auto,Demonstrating,Disposed;
        public long Due,Checking;
        public string Alert="",Receipt="";
        public bool PriorLight,Explore;
        public long NudgeUntil;
        public readonly GuideSpot Spot=new();
        public TextBlock? Fallback;
        public Image32? Program;
        public readonly DispatcherTimer Timer=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(110)};
        public readonly Border Bar=new(){BorderThickness=new(0,1,0,0),BorderBrush=B(NavLine),Background=B(Chrome)};
        public readonly Canvas Surface=new(){IsHitTestVisible=false,ClipToBounds=true};
    }
    Training? training;
    TutorLesson Chapter=>Lessons[training!.Lesson];
    TutorTask TaskHere=>Chapter.Tasks[training!.Step];
    void BeginPractice(int lesson,int step){
        if(released||boardLoading)return;
        CancelEntry();Stop();CloseSheet();StopPointerHelp();
        if(training!=null){_ = PreparePractice(lesson,step);return;}
        if(FrameHost.Practice!=null)return;
        var page=new Shell(FrameHost){
            training=new(lesson,step){PriorLight=LightMode},tutorialProgress=Progress
        };
        FrameHost.EnterPractice(page);
    }
    void ExitPractice(){
        if(training is not {Disposed:false} t)return;
        t.Disposed=true;t.Timer.Stop();
        Stop();StopPointerHelp();
        if(immersive)SetImmersion(false);
        if(LightMode!=t.PriorLight)SetTheme(t.PriorLight,false);
        FrameHost.ExitPractice(this);
    }
    void StartOnboarding(){
        if(training is not {} t){OfferWelcome();return;}
        content.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});
        content.RowDefinitions.Add(new(){Height=GridLength.Auto});
        content.Add(t.Surface);content.Add(t.Choices);
        t.Spot.Install(t.Surface,t.Choices,WriteChoices(t));
        content.Add(t.Bar,0,1);t.Bar.MinHeight=76;
        t.Timer.Tick+=(_,_)=>PracticeHeartbeat(t);
        main.PreviewMouseDown+=GuardPracticeClick;
        // Take over only on an intentional press. A pointer parked over the
        // buttons must not pause an unattended chapter.
        t.Choices.PreviewMouseDown+=(_,_)=>PausePracticeShow();
        t.Choices.GotKeyboardFocus+=(_,_)=>PausePracticeShow();
        main.ToolTipOpening+=(_,e)=>{if(!t.Explore&&overlay==null)e.Handled=true;};
        main.PreviewMouseWheel+=(_,e)=>{
            PausePracticeShow();
            if(!t.Explore&&overlay==null)e.Handled=true;
        };
        t.Surface.SizeChanged+=(_,_)=>FrameTutorTarget(t);
        t.Timer.Start();_ = PreparePractice(t.Lesson,t.Step);
    }
    void RememberStep(){
        var t=training!;
        if(t.Detour!=null)return; // an optional branch must not overwrite the lesson bookmark
        Progress.Answered=true;Progress.Lesson=Chapter.Id;Progress.Step=t.Step;
        if(t.Matched){
            Progress.Seen[Chapter.Id]=Math.Max(Seen(t.Lesson),t.Step+1);
            if(t.Step+1<Chapter.Tasks.Length)Progress.Step++;
            else{
                int next=t.Lesson+1<Lessons.Length?t.Lesson+1:Array.FindIndex(Lessons,x=>Progress.Seen.GetValueOrDefault(x.Id)<x.Tasks.Length);
                Progress.Lesson=next>=0?Lessons[next].Id:null;Progress.Step=next>=0&&Seen(next)<Lessons[next].Tasks.Length?Seen(next):0;
            }
        }
        SaveProgress();
    }
    void ResetPractice(){
        // Only a mounted exercise page is allowed to replace a computer.
        if(training==null||FrameHost.Practice!=this)throw new InvalidOperationException("仅在练习中才能重建示例");
        Stop();if(storage!=null)LeaveStorage();
        if(bitWalk!=null)EndBitWalk();
        if(quadOpen)QuadClose();
        ChangeView(Area.Board);returnDeck=null;
        if(extendedProfile)SetProfile(false);
        path=MemoryPath.Linked;
        if(C.Mode!=Chapter.Machine||!C.Linked)Switch(Chapter.Machine,true);
        foreach(var machine in machines.Values)machine.Attach(null);
        if(C.Isolated)C.SetRequests(Computer.ExampleTrace);
        var example=Asm.Demos[0];LoadProgram(Asm.Compile(example.Source),example.Title);
        training.Program=program;
        leftPair=3;rightPair=4;showTimeline=false;sidebar=true;forcedCode=false;wholeCycle=false;
        speed=1;play.Interval=TimeSpan.FromMilliseconds(speeds[speed]);playUnit=0;
        tracked=0;following=ramFollow=true;showLensTools=true;
        sourceTab=C.Isolated?1:0;watchStart=8;selectedRegister=-1;
        C.Seek(Chapter.Prior);C.JumpScope(Chapter.Stage);
        Chapter.Setup();ResizeSurface();SetToolbar();Sync(true);
    }
    async Task SettleTutor(){
        content.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if(training?.Disposed==false)content.UpdateLayout();
    }
    async Task PreparePractice(int lesson,int step,bool demonstrate=false){
        if(training is not {Disposed:false} t||t.Busy&&t.Program!=null)return;
        t.Detour=null;t.Busy=true;t.Matched=t.Auto=t.Demonstrating=false;
        t.Alert="";t.Checking=0;t.Lesson=lesson;t.Step=Math.Clamp(step,0,Chapter.Tasks.Length-1);
        t.Spot.Hide();t.NudgeUntil=0;t.Receipt="";t.Explore=false;
        t.Bar.Child=Txt("正在准备练习    /    "+Chapter.Title,14,Nav,true).Margin(24);
        main.IsEnabled=false;
        try{
            // Show the exercise title before loading the placed design.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if(t.Disposed)return;
            ResetPractice();
            await SettleTutor();
            for(int n=0;n<t.Step&&!t.Disposed;n++){
                var prior=Chapter.Tasks[n];
                (prior.Replay??prior.Demonstrate)();
                if(pendingEntry!=null)await entering;
                if(t.Disposed)return;
                // On resume, previous moves are checkpoints, not new visible transitions.
                if(storage?.Moving!=null)SettleTravel();
                await SettleTutor();
                if(t.Disposed)return;
                if(!prior.Satisfied())throw new InvalidOperationException("第 "+(n+1)+" 步的起始状态尚未就绪。");
            }
            if(Chapter.Id=="hold"&&storage==null)throw new InvalidOperationException("未能核实这位触发器的接线。");
        }catch(Exception e)when(e is InvalidOperationException or IOException or ArgumentException){
            t.Alert=e.Message;
        }finally{
            t.Busy=false;
            if(!t.Disposed){
                if(overlay==null)main.IsEnabled=true;
                scene.Focus();RenderPractice();RememberStep();CheckPracticeStep();
                if(demonstrate&&t.Alert.Length==0){
                    if(CanShowTask(t))ShowTutorAction();
                    else{t.Alert="当前视图没有准备好。可以重试本步或从目录选择其他练习。";RenderPractice();}
                }
            }
        }
    }
    bool MatchingTask(Training t)=>program==t.Program&&C.Mode==Chapter.Machine&&!C.Extended&&C.Linked&&TaskHere.Satisfied();
    bool CanShowTask(Training t){
        if(program!=t.Program||C.Mode!=Chapter.Machine||C.Extended||!C.Linked||C.Hardware!=null)return false;
        return Chapter.Id switch{
            "hold"=>storage!=null&&storage.Bit.Word==10&&storage.Bit.Lane==0,
            "drill"=>DrillTarget(TaskHere.Target)!=null,
            "die"=>quad!=null&&lead==4&&space==SpaceMode.Lead&&(t.Step==0||HasVolume),
            "map" or "traces"=>quad!=null&&space==SpaceMode.Lead&&lead==3,
            "stop"=>t.Step!=2||C.Cycle==1&&stops.Contains(0x301C),
            _=>true
        };
    }
    void ShowTutorAction(){
        if(training is not {Busy:false,Disposed:false} t||overlay!=null||t.Matched||t.Checking!=0)return;
        if(!CanShowTask(t)||t.Alert.Length!=0){
            if(t.Detour!=null)ReturnToPath();else _=PreparePractice(t.Lesson,t.Step,true);return;
        }
        t.Demonstrating=true;
        t.Checking=Environment.TickCount64+(Chapter.Id=="stop"&&t.Step==2?12500:3000);
        TaskHere.Demonstrate();CheckPracticeStep();
    }
    void CheckPracticeStep(){
        if(training is not {Busy:false,Disposed:false,Explore:false} t||overlay!=null||t.Program==null)return;
        if(t.Detour!=null&&storage==null&&bitWalk==null&&TutorChart){ReturnToPath();return;}
        // A successful check is live. Moving away from the answer removes the
        // success text even if a previous visit has already been bookmarked.
        bool ok=MatchingTask(t);
        if(ok==t.Matched)return;
        t.Matched=ok;
        if(ok){
            if(play.IsEnabled)Stop();
            t.Alert="";t.Checking=0;RememberStep();
            t.Due=Environment.TickCount64+(t.Auto?3300:t.Demonstrating?1450:620);
            if(t.Step+1==Chapter.Tasks.Length)t.Auto=false;
        }else{t.Auto=t.Demonstrating=false;t.Checking=0;}
        RenderPractice();
    }
    void PausePracticeShow(){
        if(training is not {Busy:false} t||!t.Auto&&t.Checking==0)return;
        t.Auto=false;t.Checking=0;t.Demonstrating=false;
        RenderPractice();
    }
    void TogglePracticeShow(){
        if(training is not {Busy:false} t)return;
        if(t.Auto){PausePracticeShow();Stop();return;}
        if(t.Alert.Length!=0){if(t.Detour!=null)ReturnToPath();else _=PreparePractice(t.Lesson,t.Step);return;}
        t.Auto=true;t.Due=Environment.TickCount64+(t.Matched?800:t.Offer!=null?4200:1150);RenderPractice();
    }
    void PracticeHeartbeat(Training t){
        if(t.Disposed||t.Busy||FrameHost.Current!=this||overlay!=null||pointerSheet!=null)return;
        if(t.Explore||pendingEntry!=null){t.Spot.Hide();return;}
        CheckPracticeStep();FrameTutorTarget(t);
        long now=Environment.TickCount64;
        if(t.Checking!=0){
            if(now<t.Checking||storage?.Moving!=null)return;
            t.Auto=t.Demonstrating=false;t.Checking=0;Stop();
            t.Alert=volumeProblem!=null&&Chapter.Id is "die" or "hold"?"三维视图未就绪。可先练其他章节。":
                "当前画面偏离了练习。点「重试本步」可恢复这一步。";
            RenderPractice();return;
        }
        if(now<t.Due||storage?.Moving!=null)return;
        if(t.Matched){
            // No extra confirmation click within a chapter.
            if(t.Step+1<Chapter.Tasks.Length)NextPracticeTask();
        }else if(t.Auto)ShowTutorAction();
    }
    void NextPracticeTask(){
        if(training is not {Busy:false,Matched:true} t||!MatchingTask(t))return;
        if(t.Step+1==Chapter.Tasks.Length){
            if(t.Detour!=null){ReturnToPath();return;}
            if(t.Lesson+1<Lessons.Length)_=PreparePractice(t.Lesson+1,0);
            else ExitPractice();
            return;
        }
        t.Receipt=TaskHere.Result;t.NudgeUntil=0;
        t.Step++;t.Alert="";t.Matched=t.Demonstrating=false;t.Checking=0;
        t.Due=Environment.TickCount64+(t.Auto&&Chapter.Id=="path"&&t.Step==7?4200:1750);
        scene.Focus();RenderPractice();RememberStep();
    }
    void RenderPractice(){
        if(training is not {Busy:false,Disposed:false} t)return;
        var item=TaskHere;bool last=t.Step==Chapter.Tasks.Length-1;
        int n=t.Step+1;
        var row=GridOf([159,-1,0],[-1]);row.Margin=new(14,8,13,8);
        var label=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new(3,0,14,0)};
        var title=Btn(t.Detour!=null?"第一课   /   追位":"目录   "+(t.Lesson+1).ToString("00")+" / "+Lessons.Length,Help,"book","回到新手教程 · F1",flat:true);
        GuideButton("coach-index",title);title.HorizontalAlignment=HorizontalAlignment.Left;title.Padding=new(0,3,3,4);
        label.Children.Add(title);label.Children.Add(Txt(Chapter.Title,12.4,Nav,true));
        var rail=GridOf(Enumerable.Repeat(-1d,Chapter.Tasks.Length).ToArray(),[3]);
        for(int i=0;i<Chapter.Tasks.Length;i++)
            rail.Add(new Border{Background=B(i<t.Step||i==t.Step&&t.Matched?Mint:i==t.Step?Nav:Line2),Margin=new(0,0,3,0)},i);
        label.Children.Add(rail.Margin(0,6,0,2));row.Add(label);
        var center=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        bool warn=t.Alert.Length!=0;
        var heading=GridOf([0,-1],[0]);
        string labelText=t.Matched?(last?"本章完成":t.Demonstrating?"已演示":"做对了"):t.Explore?"自由操作":$"{n:00} / {Chapter.Tasks.Length:00}";
        var badge=Txt(labelText,12.4,t.Matched?Mint:Nav,true);
        heading.Add(badge.Margin(0,0,11));
        string command=t.Matched&&last?(t.Lesson+1<Lessons.Length?"下一课  ·  "+Lessons[t.Lesson+1].Title:"全部练习已完成"):
            t.Matched?"":item.Action;
        var act=Txt(command,14.5,Bright,true);act.ToolTip=command;
        t.Fallback=t.Matched||t.Explore||warn?null:act;
        heading.Add(act,1);center.Children.Add(heading);
        string detail=warn?t.Alert:t.Matched?item.Result:t.Explore?item.Hint:
            t.Receipt!=""?t.Receipt:t.Step==0?"练习进度独立，按 Esc 返回原实验。":"";
        var hint=Para(detail,12.6,warn?Gold:Sub);
        if(detail.Length==0)hint.Visibility=Visibility.Collapsed;
        hint.Margin=new(0,3,0,0);center.Children.Add(hint);
        AutomationProperties.SetLiveSetting(hint,System.Windows.Automation.AutomationLiveSetting.Polite);
        t.Offer=!t.Matched&&t.Step is 7 or 8?PathReceipt(t):null;
        row.Add(center.Margin(0,0,12),1);
        var buttons=Row();
        Button Add(string id,string text,string icon,Action go,string tip,bool primary=false,bool flat=false){
            var b=Btn(text,go,icon,tip,accent:primary,flat:flat);
            b.Padding=new(8,6,8,6);b.MinHeight=32;b.Margin=new(4,0,0,0);
            AutomationProperties.SetAutomationId(b,"coach-"+id);buttons.Children.Add(b);return b;
        }
        if(t.Detour==null&&!t.Matched&&t.Lesson==0&&t.Step==0&&!t.Auto&&!t.Explore){
            var intro=Add("buttons","先认按钮","",StartButtonGuide,"高亮按钮并解释作用，点选不执行 · ?");
            intro.Background=B(NavFill);intro.BorderBrush=B(NavLine);
        }else if(t.Detour==null){
            Add("prev","","back",()=>_ = PreparePractice(t.Lesson,t.Step-1),"回到上一步").IsEnabled=t.Step>0;
        }
        if(t.Detour==null){
            Add("retry","","reset",()=>_ = PreparePractice(t.Lesson,t.Step),"只重置练习，回到本步起点");
        }
        if(t.Detour==null&&(!t.Matched||last||t.Explore)&&!warn&&!t.Auto){
            Add("explore",t.Explore?"恢复引导":"自由操作","",ToggleExploration,
                t.Explore?"按原步骤恢复示例和亮框":"暂时解除点选限制，保留当前练习",flat:!t.Explore);
        }
        if(!(last&&t.Matched)&&!t.Explore)
            Add("auto",t.Auto?"暂停演示":"自动演示","",TogglePracticeShow,"演示本章余下操作，点工作区即可接管",flat:!t.Auto);
        if(CompletedPathWrite() is {} completed){
            Add("revisit","回看这一位","time",()=>RecallWrite(completed),"回看已提交的 R10[0]，不会再执行指令。");
            var sum=Add("add","21 怎样变成 42？","",StartLoadLesson,
                "选做 · 看 addu 同时读取两次 $t2，再写入 $s0。Esc 回到现在的 C5。Ctrl+J");
            sum.Background=B(NavFill);sum.BorderBrush=B(NavLine);
        }
        if(t.Matched&&!t.Explore){
            string next=last?(t.Lesson+1<Lessons.Length?"下一课":"完成练习"):"继续";
            Add("next",next,"right",NextPracticeTask,"本章内会自动前进，也可以按 Enter",true);
        }else if(warn&&t.Detour==null)Add("retry-now","重试本步","",()=>_=PreparePractice(t.Lesson,t.Step),"恢复本步的起点",true);
        else if(!t.Explore&&!warn)Add("show","演示这步","",ShowTutorAction,"让 ChipLab 实际执行当前这一步").IsEnabled=!t.Auto;
        if(t.Detour!=null)Add("return","返回第一课","back",ReturnToPath,
            F.High?"写入已经生效，返回不会再走时钟 · Esc":"先回到原图，保留沿前状态 · Esc",true);
        else Add("exit","退出练习","",ExitPractice,"回到原实验，保留练习进度 · Esc",flat:true);
        row.Add(buttons,2);t.Bar.Child=row;
        if(item.Target=="drill-word"&&!t.Matched&&AtFirstWrite&&Atlas.Here.Block==TutorGrf.Child){
            // R8 can be only a few pixels across on the full GRF sheet.
            Atlas.Here.Aim=BoundsOf(TutorWord.Shape().Box);scene.InvalidateVisual();
        }
        if(item.Target=="pc7"&&!t.Matched){
            double y=7*RowPitch+5;
            if(y<sourceScroll.VerticalOffset||y+RowPitch>sourceScroll.VerticalOffset+sourceScroll.ViewportHeight)
                sourceScroll.ScrollToVerticalOffset(Math.Max(0,y-sourceScroll.ViewportHeight/2));
        }
        FrameTutorTarget(t);
    }
    static Border TutorOutline()=>new(){Visibility=Visibility.Collapsed,IsHitTestVisible=false,BorderBrush=B(Mint),BorderThickness=new(2),CornerRadius=new(4)};
    static void MoveOutline(Border frame,Rect r){
        if(r.IsEmpty||r.Width<2||r.Height<2){frame.Visibility=Visibility.Collapsed;return;}
        r.Inflate(2.5,2.5);
        System.Windows.Controls.Canvas.SetLeft(frame,r.Left);System.Windows.Controls.Canvas.SetTop(frame,r.Top);
        frame.Width=r.Width;frame.Height=r.Height;frame.Visibility=Visibility.Visible;
    }
    Rect OnScreen(FrameworkElement e,Rect rect){
        if(!e.IsVisible||!e.IsDescendantOf(content)||rect.IsEmpty)return Rect.Empty;
        var r=e.TransformToAncestor(content).TransformBounds(rect);
        r.Intersect(new Rect(content.RenderSize));return r;
    }
    Rect TutorBounds(string id){
        if(id.Length==0||overlay!=null)return Rect.Empty;
        if(id.StartsWith("drill-"))return DrillTarget(id) is {} gate?OnScreen(scene,gate.Area):Rect.Empty;
        if(id.StartsWith("nav-")&&Enum.TryParse<Area>(id[4..],out var a)&&deviceTabs.TryGetValue(a,out var tab))return OnScreen(tab,new Rect(tab.RenderSize));
        if(coachTargets.TryGetValue(id,out var e))return OnScreen(e,new Rect(e.RenderSize));
        var sketch=id.StartsWith("stage")||id is "track" or "timeline"?stageStrip:id.StartsWith("pc")?listing:scene;
        if(sketch.Zones.Find(z=>z.Key==id) is not {} zone)return Rect.Empty;
        var r=OnScreen(sketch,zone.Area);
        if(sketch==listing)r.Intersect(OnScreen(sourceScroll,new Rect(sourceScroll.RenderSize)));
        return r;
    }
    void FrameTutorTarget(Training t){
        bool guide=pendingEntry==null&&!t.Disposed&&!t.Busy&&!t.Explore&&t.Alert.Length==0&&overlay==null&&pointerSheet==null&&!t.Matched;
        var r=guide?TutorBounds(TaskHere.Target):Rect.Empty;
        if(r.IsEmpty)t.Spot.Hide();
        else t.Spot.Place(t.Surface,r,t.Step+1,TaskHere,Environment.TickCount64<t.NudgeUntil,t.Auto,t.Offer!=null);
        // The card owns the instruction. Retain a fallback for keyboard-only
        // steps and windows that cannot fit the card beside its target.
        if(t.Fallback is {} text)text.Visibility=t.Spot.Visible?Visibility.Collapsed:Visibility.Visible;
    }
}

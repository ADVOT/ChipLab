using System.Text.Json;
using System.Windows.Automation;
namespace ChipLab.Desktop;

public sealed partial class Shell
{

    // Query the WPF input tree at the same point as the user, then resolve
    // virtual diagram components with the canvas's own topmost hit test.
    string ProbeGuide(string id,Point pt){
        if(content.InputHitTest(pt) is not DependencyObject node)return "background";
        var original=node;
        while(node!=null){
            if(node is Sketch page){
                var hit=page.Hit(content.TranslatePoint(pt,page));
                if(id.StartsWith("drill-")){
                    var target=DrillTarget(id);
                    if(hit!=null&&target!=null&&hit.Key==target.Key&&
                        (id is "drill-mos" or "drill-view"||hit.DoubleClick!=null))return id;
                }
                return hit?.Key??"empty sketch";
            }
            if(node is Button button){
                if(!button.IsEnabled)return "disabled";
                if(coachTargets.TryGetValue(id,out var e)&&(e==button||button.IsDescendantOf(e)))return id;
                return AutomationProperties.GetAutomationId(button);
            }
            node=VisualTreeHelper.GetParent(node);
        }
        return original.GetType().Name;
    }
    // Offscreen acceptance harness. All practice actions go through Shell controls or
    // the same visible "演示这步" button. There are no writes to the user's preferences.
    async Task ReviewTutorial(Action<bool,string> check,Func<string,Task> save,Func<Task> layout,
        Action<Sketch,string> hit,Action<string> press){
        var folder=App.Capture!;
        bool narrow=App.TestArgs.Contains("narrow");
        bool demo=App.TestArgs.Contains("demo");
        FrameHost.Width=narrow?1060:1596;FrameHost.Height=narrow?676:1010;
        await layout();
        var trace=new List<object>();
        static IEnumerable<DependencyObject> Widgets(DependencyObject root){
            yield return root;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach(var item in Widgets(VisualTreeHelper.GetChild(root,i)))yield return item;
        }
        static T Find<T>(DependencyObject root,string id)where T:FrameworkElement=>
            Widgets(root).OfType<T>().FirstOrDefault(b=>AutomationProperties.GetAutomationId(b)==id)??
                throw new InvalidDataException("Missing WPF control "+id);
        static void Click(Button b){
            if(!b.IsEnabled)throw new InvalidDataException("Disabled "+AutomationProperties.GetName(b));
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        void ById(string id)=>Click(Find<Button>(content,id));
        async Task Until(Func<bool> test,string name,int timeout=18000){
            long deadline=Environment.TickCount64+timeout;
            while(!test()){
                if(Environment.TickCount64>deadline)throw new TimeoutException(name);
                await Task.Delay(40);
            }
            await layout();
        }
        var untouched=DecodeProgress("""{"Dismissed":true,"Lesson":"path","Step":0,"Seen":{}}""");
        check(!untouched.Answered&&untouched.Lesson=="path"&&untouched.Step==0&&untouched.Seen.Count==0,
            "legacy dismissal starts at board, without phantom progress");
        var priorBookmark=DecodeProgress("""{"Dismissed":true,"Lesson":"path","Step":2,"Seen":{"path":2,"pipe":4}}""");
        check(!priorBookmark.Answered&&priorBookmark.Step==4&&priorBookmark.Seen["path"]==4&&priorBookmark.Seen["pipe"]==4,
            "legacy in-progress bookmark follows added board actions");
        priorBookmark.Answered=true;
        var reopened=DecodeProgress(JsonSerializer.Serialize(priorBookmark));
        check(reopened.Revision==2&&reopened.Answered&&reopened.Step==4&&reopened.Seen["path"]==4,
            "legacy migration applied only once");
        await save("01-welcome");
        check(AskFirstTime&&welcome!=null,"automatic question on first launch");
        var startButton=Find<Button>(content,"welcome-start");
        check(OnScreen(startButton,new Rect(startButton.RenderSize)).Width>70,"unobstructed first-run action");
        check(welcome!=null&&coachTargets["help"].ActualWidth>70,"discoverable welcome + persistent launcher");
        check(Lessons.Select(l=>l.Id).Distinct().Count()==Lessons.Length&&Notes.All(x=>x.Course==""||Lessons.Any(l=>l.Id==x.Course)),
            $"catalog {Notes.Length} topics and {Lessons.Length} chapters / {Lessons.Sum(l=>l.Tasks.Length)} actions");
        int windows=Application.Current.Windows.Count;
        var windowId=new System.Windows.Interop.WindowInteropHelper(FrameHost).Handle;
        var sourceProgram=C.Program;var originalCycle=C.Cycle;
        check(!main.IsEnabled&&welcome!=null&&windowId!=IntPtr.Zero,"first-use prompt gates the board");
        if(demo){
            ById("welcome-skip");await layout();
            check(welcome==null&&FrameHost.Practice==null&&area==Area.Board&&main.IsEnabled,"familiar goes straight to board");
        }else{
            ById("welcome-start");
            var initial=FrameHost.Practice??throw new InvalidOperationException("First choice did not begin practice.");
            await Until(()=>initial.training is {Busy:false}&&initial.training.Spot.Visible,"first highlight",35000);
            check(initial.IsVisible&&!IsVisible&&initial.training is {Lesson:0,Step:0,Auto:false}&&initial.area==Area.Board&&
                Window.GetWindow(initial)==FrameHost&&Application.Current.Windows.Count==windows,"first choice runs in the same window");
            Click(Find<Button>(initial.content,"coach-exit"));await layout();
            check(initial.released&&initial.training!.Disposed&&!initial.training.Timer.IsEnabled&&IsVisible&&
                  FrameHost.Practice==null,"early exit restores the board and stops the coach");
        }
        check(ReadProgress().Answered&&welcome==null&&C.Program==sourceProgram&&C.Cycle==originalCycle&&
            Application.Current.Windows.Count==windows,"choice persisted, original clock and program unchanged");
        tutorialProgress=null;OfferWelcome();
        check(welcome==null&&Progress.Answered,"no repeated question after reload");
        OpenOriginal();await layout();
        ById("transport-unit-list");await save("02-step-options");press("逐条");await layout();
        check(playUnit==3&&C.Retired==0&&C.Scope==0,"explicit fourth unit, no clock change");
        var anchors=new HashSet<(int,int)>();
        var pcs=new List<uint>();
        while(!C.End&&pcs.Count<14){
            pcs.Add(F.Pc);anchors.Add((quad!.Inside.Cell,quad.Inside.Mos));
            check(C.Scope==0,$"commit mode C{C.Cycle} IF {F.Pc:X} committed {C.Retired}");
            if(C.Cycle==4)await save("03-commit-if");
            ById("transport-next");await layout();
        }
        check(C.Cycle==10&&C.Retired==9&&C.End&&F.Gpr(2)==21&&pcs.SequenceEqual(new uint[]{0x3000,0x3004,0x3008,
            0x300c,0x3010,0x3014,0x3018,0x301c,0x3024})&&playCaption=="重播",
            "clip ends C10, 9 commits, beq skips 3020, distinct IF picks "+anchors.Count);
        await save("04-ended");
        ById("onboarding");await save("05-hub");
        ById("tutorial-tab-1");await save("06-why");
        press("改为逐步");await layout();check(playUnit==0&&C.Cycle==10&&C.End,"diagnostic step change preserves end");
        ById("transport-undo");await layout();
        check(!C.End&&C.Cycle==9&&playCaption=="播放","undo from end updates button without replay");
        SelectIncrement(3);await layout();hit(stageStrip,"step-path");await layout();
        check(playUnit==0&&C.Cycle==9,"one-click step-by-step shortcut preserves C9");
        ById("onboarding");await layout();ById("tutorial-tab-2");await layout();
        var search=Find<TextBox>(content,"command-search");
        foreach(string term in new[]{"教学示意","每拍一条指令","4 KiB","操作手册"})
            check(SearchCommands(term,"").Any(),"search moved board help / "+term);
        search.Text="Ctrl + Shift + G";await layout();
        check(SearchCommands(search.Text,"").First().Title=="采样与保持","keyboard filtering including spaces");
        search.Text="逐条";await save("07-search");
        check(SearchCommands(search.Text,"").Count()>=2,"step search");
        search.Text="nothing-would-match-xyz";await layout();press("显示全部");await layout();
        check(search.Text=="","empty-state recovery");
        press("指哪讲哪");await layout();
        var pos=TutorBounds("next");var n=InspectPointer(new Point(pos.X+pos.Width*.5,pos.Y+pos.Height*.5));
        check(pointerSheet!=null&&n.Detail.Contains("逐步")&&C.Cycle==9,"read-only transport hint "+n.Detail);
        var spot=TutorBounds("stage3");
        check(InspectPointer(new Point(spot.X+10,spot.Y+10)).Title.Contains("访存"),"live sketch target read without advancing");
        await save("08-point");StopPointerHelp();await layout();
        SelectIncrement(3);ById("transport-unit");await layout();
        check(playUnit==0&&C.Cycle==9,"original text-button cycle from commit to path");
        FocusStage(2);if(following)QuadFollow();
        stops.Add(0x3010);
        var before=(program,C,C.Cycle,C.Scope,F.High,C.Retired,F.Revision,F.Pc,quad,following,space,lead,quad!.Inside.Cell,quad.Inside.Mos,LightMode);
        ById("onboarding");await layout();ById("practice-start");
        var w=FrameHost.Practice??throw new InvalidOperationException("Missing practice page");
        var t=w.training!;
        async Task Ready(){
            await Until(()=>!t.Busy,"prepare chapter "+t.Lesson,35000);await w.SettleTutor();w.CheckPracticeStep();
            if(t.Alert!="")throw new InvalidOperationException(t.Alert);
        }
        await Ready();
        async Task Snap(string name){
            await w.SettleTutor();w.FrameTutorTarget(t);await w.SettleTutor();
            double scale=narrow?VisualTreeHelper.GetDpi(w.content).DpiScaleX:1;
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(w.content.ActualWidth*scale),
                (int)Math.Ceiling(w.content.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
            bitmap.Render(w.content);
            var file=new PngBitmapEncoder();file.Frames.Add(BitmapFrame.Create(bitmap));
            using var output=File.Create(Path.Combine(folder,name+".png"));file.Save(output);
        }
        check(C!=w.C&&program!=w.program&&w.C.Cycle==4&&w.playUnit==3&&w.area==Area.Board,"fresh isolated practice on lw");
        check(w.FrameHost==FrameHost&&Window.GetWindow(w)==FrameHost&&!IsVisible&&w.IsVisible&&
              new System.Windows.Interop.WindowInteropHelper(FrameHost).Handle==windowId&&
              Application.Current.Windows.Count==windows,"same HWND throughout practice");
        Click(Find<Button>(t.Bar,"coach-explore"));await w.SettleTutor();
        check(!t.Spot.Visible&&t.Explore,"exploration removes guide screen");
        Click(Find<Button>(t.Bar,"coach-explore"));await Ready();
        check(!t.Explore&&t.Step==0&&t.Spot.Visible,"return from exploration");
        check(!w.AllowedPracticeKey("open-Cpu",Key.F12,ModifierKeys.None)&&
              w.AllowedPracticeKey("next",Key.Right,ModifierKeys.None)&&
              w.AllowedPracticeKey("edge",Key.F9,ModifierKeys.None),"step shortcuts and accidental commit guard");
        await Snap("09-start");
        int restoreTests=0,pointed=0,explained=0,advanced=0,hits=0;
        for(int i=0;i<w.Lessons.Length;i++){
            if(i!=0){await w.PreparePractice(i,0);await Ready();}
            var chapter=w.Chapter;
            for(int j=0;j<chapter.Tasks.Length;j++){
                var step=chapter.Tasks[j];
                await w.SettleTutor();w.FrameTutorTarget(t);
                var r=w.TutorBounds(step.Target);
                check(!r.IsEmpty&&r.Width>2&&r.Height>2,"visible interactive target "+chapter.Id+" "+step.Target);
                if(!r.IsEmpty)pointed++;
                var frame=t.Spot.Placement;
                bool beside=t.Spot.Visible&&t.Spot.Target==r&&new Rect(t.Surface.RenderSize).Contains(frame)&&
                    !frame.IntersectsWith(r)&&t.Spot.Tip==step.Hint&&!t.Surface.IsHitTestVisible;
                check(t.Fallback is {Visibility:Visibility.Collapsed},"no repeated step in footer / "+step.Target);
                if(!beside)await Snap("placement");
                check(beside,$"adjacent guide {chapter.Id}/{j+1}, tip {frame}, focus {r}");
                explained++;
                var probe=new Point(r.X+r.Width*.5,r.Y+r.Height*.5);
                string landed=w.ProbeGuide(step.Target,probe);
                bool correct=landed==step.Target&&w.PracticePointAllowed(t,probe)&&
                    !w.PracticePointAllowed(t,new Point(frame.X+9,frame.Y+9));
                if(!correct)await Snap("hit-"+chapter.Id+"-"+j);
                check(correct,"center resolves "+step.Target+" / got "+landed+" / guidance excludes the caption");
                hits++;
                check(Window.GetWindow(w)==FrameHost&&Application.Current.Windows.Count==windows,"same window "+step.Target);
                check(t.Step==j&&t.Lesson==i&&!t.Matched,$"{chapter.Id} {j+1} awaiting {step.Target} {(r.IsEmpty?"key or demo":"targeted")}");
                if(i==0||j==0||i==2&&j==2||i==8&&j==2||chapter.Id=="drill")await Snap($"lesson-{i+1:00}-{j+1:00}");
                if(!demo&&!r.IsEmpty){
                    if(step.Target.StartsWith("drill-"))w.ActivateDrill(step.Target);
                    else if(w.coachTargets.TryGetValue(step.Target,out var control)){
                        var btn=control is Button b?b:(Button)((Border)control).Child;
                        Click(btn);
                    }else if(step.Target.StartsWith("nav-"))Click(w.deviceTabs[Enum.Parse<Area>(step.Target[4..])]);
                    else{
                        var canvas=step.Target.StartsWith("stage")||step.Target is "track" or "timeline"?w.stageStrip:
                            step.Target.StartsWith("pc")?w.listing:w.scene;
                        hit(canvas,step.Target);
                    }
                }else Click(Find<Button>(t.Bar,"coach-show"));
                await w.SettleTutor();w.CheckPracticeStep();
                if(!t.Matched&&w.play.IsEnabled)await Until(()=>t.Matched||!w.play.IsEnabled,"stop playback");
                if(w.storage?.Moving!=null)await Until(()=>w.storage?.Moving==null,"physical camera arrived");
                await w.SettleTutor();w.CheckPracticeStep();
                if(!t.Matched&&t.Step==j)await Snap("mismatch");
                check((t.Matched||t.Step==j+1)&&step.Satisfied(),$"{chapter.Id} {j+1} {step.Target} OK C{w.C.Cycle}/{w.C.Scope} #{w.C.Retired} {t.Alert}");
                trace.Add(new{chapter=chapter.Id,step=j+1,target=step.Target,framed=!r.IsEmpty,mode=w.ModeName,
                    clock=w.C.Cycle,scope=w.C.Scope,retired=w.C.Retired,high=w.F.High,finished=w.C.End,
                    pc=w.C.Isolated?(uint?)null:w.F.Pc,t2=w.C.Isolated?(uint?)null:w.F.Gpr(10),result=step.Result,
                    gate=w.quad?.Inside.Chip?.Name,device=w.quad?.Inside.DeviceId});
                if(i==0&&j==8||i==2&&j==4||i==8&&j==5||i==9&&j==3||chapter.Id=="drill"&&j+1==chapter.Tasks.Length)await Snap($"result-{chapter.Id}");
                if(i==0&&j==3){
                    int destination=w.Bookmark(i);
                    check(destination==4&&ReadProgress().Step==4,"bookmark at the next action");
                    await w.PreparePractice(i,destination);await Ready();
                    check(!t.Matched&&w.C.Scope==1&&w.C.Retired==3&&w.playUnit==0,"resume reconstructs lw / ID only");
                    restoreTests++;continue;
                }
                if(j+1<chapter.Tasks.Length){
                    if(demo&&t.Matched)Click(Find<Button>(t.Bar,"coach-next"));
                    await Until(()=>t.Step==j+1&&!t.Matched,"next highlight "+step.Target);
                    if(!demo)advanced++;
                }
            }
        }
        await w.PreparePractice(9,5);await Ready();
        check(w.storage is {CompareOld:true}&&w.C.Retired==4&&w.F.Gpr(10)==21,"restore from physical sampling route and prior-edge snapshot");
        await w.PreparePractice(10,6);await Ready();
        check(w.AtTutorMos&&w.C.Retired==0&&w.C.Cycle==1,"reopen exact MOS through original subcircuits");
        check(restoreTests==1&&w.Lessons.All(l=>Progress.Seen[l.Id]==l.Tasks.Length),"all practice steps completed and saved");
        await w.PreparePractice(0,0);await Ready();
        w.TogglePracticeShow();await Until(()=>t.Matched,"timed demonstration starts");
        w.PausePracticeShow();check(!t.Auto&&w.area==Area.Cpu&&w.C.Cycle==4,"auto show yields to manual control");
        if(App.TestArgs.Contains("timed")){
            w.TogglePracticeShow();
            await Until(()=>!t.Auto&&t.Matched&&t.Step==8,"full tutorial demonstration",80000);
            check(w.C.Cycle==5&&w.F.Gpr(10)==21&&w.C.Retired==4,"real timed demonstration ends at C5 with readback");
        }
        w.FlipTheme();
        if(demo)Click(Find<Button>(t.Bar,"coach-exit"));
        else{
            var esc=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),Environment.TickCount,Key.Escape){
                RoutedEvent=Keyboard.PreviewKeyDownEvent
            };
            w.scene.RaiseEvent(esc);
            check(esc.Handled,"Escape handled in the active practice page");
        }
        await layout();
        check(w.released&&t.Disposed&&!t.Timer.IsEnabled&&FrameHost.Practice==null&&IsVisible&&
              Application.Current.Windows.Count==windows&&new System.Windows.Interop.WindowInteropHelper(FrameHost).Handle==windowId,"practice disposed on original HWND");
        check(pointed==explained&&advanced==(demo?0:64),"instruction cards and automatic handoffs");
        var after=(program,C,C.Cycle,C.Scope,F.High,C.Retired,F.Revision,F.Pc,quad,following,space,lead,quad!.Inside.Cell,quad.Inside.Mos,LightMode);
        check(before==after&&stops.SetEquals([0x3010])&&FrameHost.Practice==null&&!play.IsEnabled,"original program, break, clock, pins, input, selection, theme and view intact");
        await save("10-return");
        File.WriteAllText(Path.Combine(folder,"tutorial.json"),JsonSerializer.Serialize(new{narrow,demo,steps=trace.Count,pointed,explained,advanced,hits,sameWindow=true,
            notes=Notes.Length,chapters=Lessons.Length,pcs,anchors=anchors.Count,trace},new JsonSerializerOptions{WriteIndented=true}));
    }
}

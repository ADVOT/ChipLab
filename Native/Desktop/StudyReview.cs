using ChipLab.Course;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    async Task ReviewCourse(Action<bool,string> check,Func<string,Task> save,Func<Task> layout,Action<Sketch,string> hit,Action<string> press){
        SetProfile(false);Switch(Mode.Single);
        var demo=Asm.Demos[0];LoadProgram(Asm.Compile(demo.Source),demo.Title);C.Seek(2);C.JumpScope(2);
        ChangeView(Area.Cpu);OpenOriginal();await layout();
        var a=Atlas;var page=a.Here;var view=page.View;view.Wheel(ChartCenter(view.Area),1.22);
        var current=(C,F.Revision,C.Scope,C.Retired,C.History.Count,lead,area,space,view.Zoom,view.Pan,program,quad!.Inside.Cell);
        var worldCenter=view.Inverse.Transform(ChartCenter(view.Area));
        async Task Live(string label){
            await layout();
            double drift=(view.Inverse.Transform(ChartCenter(view.Area))-worldCenter).Length;
            double dp=(view.Pan-current.Pan).Length;
            check(current==(C,F.Revision,C.Scope,C.Retired,C.History.Count,lead,area,space,view.Zoom,current.Pan,program,quad!.Inside.Cell)
                &&a==Atlas&&page==Atlas.Here&&drift<1e-7&&dp<1e-7,$"parent program, view, gate and clock retained {label} / Δcenter {drift:G4} sheet coordinates Δpan {dp:G4} DIP");
        }
        async Task Push(string name){press(name);await layout();}
        CourseDialog();await layout();var lab=courseDesk!;
        var book=lessons.Value;
        check(lab.catalog.Items.Count==137&&book.Pages==858&&book.Decks.Length==14&&
            lab.catalog.Items.Values.All(v=>v.Before.Length<=3&&v.Before.All(key=>lab.catalog[key].After.Contains(v.Id))),"all 137 IDs, prompts, comparisons, prerequisites and inverses / 858 pages");
        check(lab.catalog["loaduse"].Before.SequenceEqual(new[]{"offset","bypass"})&&lab.catalog["loaduse"].After.Contains("reorder"),"requested knowledge path");
        lab.Find.Text="05-2/56";await save("20-page");
        var run=lab.Piped;var loaduse=lab.Topic;
        check(loaduse.Id=="loaduse"&&lab.panel==LessonPage.Guide&&lab.Active.Position==run.Focus&&run.Focus==7&&
            run.Beats[run.Focus].Slots[1].Op=="addu"&&run.Beats[run.Focus].Slots[2].Op=="lw","page query stops before C8 transition");
        lab.Read(LessonPage.Slides);await save("20-slide");
        string[] slide=CourseDesk.SlideText(book.Decks.Single(d=>d.Code=="05-2"),56);
        check(slide.Any(s=>s.Contains("装载")),"matched local presentation in page order, 05-2 p56");
        lab.Back();lab.Read(LessonPage.Relations);await save("20-related");lab.Visit("offset");await layout();
        check(lab.Topic.Id=="offset","open immediate prerequisite");lab.Back();lab.Back();await layout();
        check(lab.Topic==loaduse&&lab.Find.Text=="05-2/56"&&lab.Active.Position==7,"return from graph with source query and same beat");
        lab.Find.Text="已经有转发，为什么还停一拍？";await save("21-question");
        check(lab.Topic==loaduse&&lab.Piped==run&&lab.Active.Actions.All(x=>x<0)&&!lab.Active.Judged,
            "natural question and page use same experiment, no marked answer");
        await Push("只看一条提示");check(lab.Active.Hint&&!lab.Active.Judged,"one hint without revealing result");
        await Push("预测 PC 保持");await Push("预测 IF/ID 保持");
        await Push("提交预测");check(!lab.Active.Judged&&lab.Warning!="","partial forecast cannot be graded");
        await Push("预测 ID/EX 插入气泡");await save("22-prediction");
        await Push("提交预测");await save("23-freeze");
        int j=lab.Active.Position;
        check(j==8&&run.Beats[j].Reading&&run.Beats[j].Hit&&run.Beats[j].Word==21&&
            run.Beats[j].Slots[1].Token==run.AddAt&&!run.Beats[j].Slots[2].Valid&&lab.Matches(),"hold PC and IF/ID, bubble in EX, actual MEM hit at 32");
        await Push("下一拍");await save("24-forward");
        check(lab.Active.Position==9&&run.Beats[9].ForwardA&&run.Beats[9].Input==21&&run.Beats[9].Address==28&&run.Beats[9].Slots[4].Token==run.LoadAt,
            "same load in WB forwards 21 to same add in EX");
        lab.HardwareAt();await layout();var w=hardwarePreview!;
        check(w.C.Piped&&w.C.History.Count==9&&w.C.F.Bus("FW_A")==1&&w.C.F.Bus("E_FA")==21&&w.C.F.Bus("E_ALU")==28&&w.quadOpen,"independent live hardware starts at chosen beat");
        w.FrameHost.Close();await Live("after five-stage experiment");
        lab.HardwareAt(true);await layout();w=hardwarePreview!;
        check(!w.C.Piped&&!w.C.Isolated&&w.C.Slots[0].Op=="lw"&&w.C.Hit&&w.C.Memory.Address==32&&w.C.CurrentData==21,"single-cycle comparison stops at warmed load");
        w.FrameHost.Close();await Live("after single-cycle experiment");
        lab.Explanation!.Text="lw 先得到地址，MEM 结束才有数据。";lab.Leave();
        check(lab.journal.For("loaduse").Level==0&&lab.journal.For("loaduse").Attempts.Count==1,"correct answer did not set mastery");
        lab.ChangeCondition("p1f");await layout();lab.Predict(0,0);lab.Predict(1,0);lab.Predict(2,0);lab.Grade();await save("25-reorder");
        check(lab.Matches()&&lab.Piped.Stalls==0&&lab.Piped.Commits==run.Commits&&lab.Piped.Beats.Length==12&&lab.Piped.Registers.SequenceEqual(run.Registers),"scheduling saves one clock with same architectural result");
        lab.ChangeCondition("p1n");await layout();lab.Predict(0,0);lab.Predict(1,0);lab.Predict(2,0);lab.Grade();await save("26-no-forward");
        check(!lab.Piped.Forward&&lab.Piped.Stalls==1&&lab.Piped.Registers.SequenceEqual(run.Registers)&&lab.Piped.Beats.Length==13,"no-forward counterfactual is a separate checked WB-before-ID model");
        lab.ChangeCondition("p0f");await layout();
        check(lab.Active.Judged&&lab.Active.Notes.Contains("MEM")&&lab.Active.Position==9,"each variant retains its own explanation and clock");
        var answer=lab.Active;var log=lab.journal.For("loaduse");
        bool mode=LightMode;FlipTheme();await save("26-other-tone");FlipTheme();await layout();
        check(mode==LightMode&&lab.Active==answer&&log.Attempts.Count==3&&log.Level==0,"theme change does not mutate course state");
        lab.Read(LessonPage.Journal);lab.ToggleRedo();lab.ChooseLevel(2);await save("27-notes");
        check(log.Level==2&&log.Revisit&&log.Attempts.Count==3,"mastery and to-do set only by explicit command in isolated test directory");
        lab.Back();lab.Find.Text="LRU 会换出哪个块？";await save("28-cache");
        check(lab.Topic.Id=="rank"&&lab.panel==LessonPage.Guide&&lab.Active.Victim<0&&!lab.Active.Judged&&lab.Active.Position==5&&lab.CacheLesson.Visits.Take(5).Select(x=>x.Address).SequenceEqual(new uint[]{0,64,128,192,0}),"rank from cold cache paused before byte address 256");
        hit(lab.GuidedCanvas!,"guide-block-64");await save("28-choice");await Push("提交预测");await save("29-replace");
        check(lab.Matches()&&lab.CacheLesson.Victim==64&&lab.CacheLesson.Visits[5].Way==2,"victim at 64 is physical way 2, tag 1, block 4, rank 0");
        lab.StepGuide(5);lab.HardwareAt();await layout();w=hardwarePreview!;
        check(w.C.Isolated&&w.C.Cycle==6&&w.C.Set==0&&w.C.Way==2&&w.C.Hits==1&&!w.C.Hit&&w.C.Memory.Address==256,"pre-replacement state in four-layer cache");
        w.FrameHost.Close();await Live("after LRU experiment");
        await Push("重访 64");await layout();
        check(lab.Active.Victim<0&&!lab.Active.Judged&&lab.CacheLesson.Visits[4].Address==64,"second trace restarts before prediction, only fifth address changed");
        hit(lab.GuidedCanvas!,"guide-block-64");await layout();await Push("提交预测");await save("30-retouch");
        check(!lab.Matches()&&lab.CacheLesson.Victim==0&&lab.CacheLesson.Visits[5].Way==3&&lab.journal.For("rank").Level==0,"incorrect attempt scored, no automatic mastery edit");
        await Push("同条件重来");hit(lab.GuidedCanvas!,"guide-block-0");await layout();await Push("提交预测");await save("31-corrected");
        check(lab.Matches()&&lab.journal.For("rank").Attempts.Count==3&&log.Level==2,"cold retry, preserves attempts and manual level");
        lab.Read(LessonPage.Build);await save("32-build");lab.Read(LessonPage.Hardware);await save("33-hardware");
        lab.Read(LessonPage.Questions);await save("33-questions");
        lab.Filter("05-2",89);lab.MoveInput(1,1);lab.Set(2);lab.Mask(true);lab.Answer!.Text="0b1";lab.Judge(false);
        var old=lab.Run.Values;lab.Read(LessonPage.Relations);lab.Visit("branch");lab.Back();lab.Back();await layout();
        check(lab.Topic.Id=="branchhazard"&&lab.PageNumber.Text=="89"&&lab.Cursor==2&&lab.Run.Values.SequenceEqual(old)&&lab.Masked&&lab.Answer?.Text=="0b1"&&lab.Verdict!.Text.StartsWith("正确"),"back restores page 89, edited parameters, visible position, answer and feedback");
        lab.Filter("",0);lab.Find.Text="为什么有转发还会停一拍";await layout();
        lab.StepGuide(9);lab.Leave();CloseSheet();notebook=null;
        var reopened=Notebook.Read();
        check(reopened.For("loaduse").Revisit&&reopened.For("loaduse").Level==2&&reopened.For("rank").Attempts.Count==3&&reopened.Session("p0f").Notes.Contains("MEM")&&reopened.Last?.Query=="为什么有转发还会停一拍","independent notebook reload with full prediction log");
        CourseDialog();await layout();lab=courseDesk!;
        check(lab.Topic.Id=="loaduse"&&lab.panel==LessonPage.Guide&&lab.Active.Position==9&&lab.Active.Judged&&lab.Find.Text=="为什么有转发还会停一拍","last lesson and exact clock restored after window reopen");
        FrameHost.Width=1080;FrameHost.Height=695;await save("34-small");CloseSheet();FrameHost.Width=1596;FrameHost.Height=1010;await Live("after reopening course panel");
        SetSpace(SpaceMode.Lead,2);await layout();
        hit(scene,"quad-unit-alu");await layout();hit(scene,"space-dock-1");await layout();
        long oldRevision=F.Revision;hit(scene,"space-inspect-lesson");await save("35-selected");
        check(courseDesk!.Topic.Id=="alu"&&courseDesk!.Run!=null&&F.Revision==oldRevision,"shared explanation jumps to hardware-specific course topic");
        CloseSheet();await layout();check(quad!.Choice?.Key=="alu"&&lead==2&&F.Revision==oldRevision,"return to selected ALU");
    }
    static void ReviewTraces(Action<bool,string> check){
        var book=lessons.Value;var l=book.Topics.Single(t=>t.Id==GuidedLab.Load);
        foreach(int gap in new[]{0,1,2})foreach(var forward in new[]{true,false}){
            var r=GuidedLab.Pipeline(l,gap,forward);
            check(r.Registers[8]==21&&r.Registers[9]==28&&r.Stalls==(forward?1:2)-(gap==0?0:1),
                $"loaduse / variant {gap} forwarding {forward} / {r.Stalls} stalls C{r.Beats.Length} {r.Commits} commits, EX at C{r.Focus+1} use C{r.Use+1}, actions {string.Join('/',r.Answer)}, r9={r.Registers[9]}");
        }
        var rank=book.Topics.Single(t=>t.Id==GuidedLab.Rank);
        foreach(int touch in new[]{0,1}){
            var r=GuidedLab.Lru(rank,touch);
            check(r.Victim==(touch==0?64:0),$"rank / touch {touch*64} victim {r.Victim} way {r.Visits[^1].Way} / before "+string.Join(", ",r.Visits[^1].Before));
        }
    }
}

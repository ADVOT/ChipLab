using System.Text.Json;
using System.Windows.Automation;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // --capture-map <folder> operands [paper] [narrow]
    // These checks can run from the unpacked desktop, without a source tree.
    async Task ReviewOperands(Action<bool,string> check,Func<string,Task> save,Func<Task> layout){
        var folder=App.Capture!;
        bool narrow=App.TestArgs.Contains("narrow");
        if(narrow){FrameHost.Width=1080;FrameHost.Height=694;}
        string immediate="addiu $t0, $zero, 32\naddiu $t1, $zero, 3\naddiu $t1, $zero, 7\naddu $s1, $t1, $zero";
        string subtract="addiu $t0, $zero, 21\naddiu $t1, $zero, 3\nsubu $s0, $t0, $t1\naddu $s1, $t1, $zero";
        var demo=Asm.Demos[0];
        var rows=new List<object>();
        var seen=new HashSet<string>();
        void Watch(Ink ink,string value){if(ink.Surface==scene)seen.Add(value);}
        Ink.DrawnText+=Watch;
        async Task KeyStep(Key key,int count=1){
            for(int n=0;n<count;n++){PressWindowKey(key);await layout();}
        }
        async Task Hit(string key){
            PressSurface(scene,key);await layout();
        }
        async Task Stage(int n){
            PressSurface(stageStrip,"stage"+n);await layout();
        }
        void AssertTarget(string key){
            var area=scene.Zones.Single(t=>t.Key==key).Area;
            var pt=ChartCenter(area);
            check(new Rect(scene.RenderSize).Contains(area)&&scene.Hit(pt)?.Key==key&&
                content.InputHitTest(scene.TranslatePoint(pt,content))==scene,"visible and clickable "+key);
        }
        async Task Edit(string source){
            EditSource();await layout();
            var edit=LiveWidgets<TextBox>(overlay!).Single(t=>AutomationProperties.GetName(t)=="程序原文");
            edit.Text=source;await layout();
            LiveWidgets<Button>(overlay!).Single(t=>AutomationProperties.GetName(t)=="载入并复位")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await layout();
            check(overlay==null&&C.Cycle==1&&C.Retired==0&&program.Words.SequenceEqual(Asm.Compile(source).Words),
                "editor loaded and reset the real program");
        }
        ModuleFrame Frame()=>Atlas.Browser!.Current;
        async Task Choose(string tag){
            if(Frame().Name!="Forward"){
                var d=Frame().Page.Devices.Single(d=>d.Shape.Name=="Forward");
                await Hit("map-module-device-"+d.Index);
            }
            if(Frame().Pick?.Tag!=tag)await Hit("map-module-find-mux");
            if(Frame().Pick?.Tag!=tag)await Hit("map-module-find-mux");
            check(Frame().Pick?.Tag==tag,"picked "+tag);
        }
        string Cue()=>scene.Zones.SingleOrDefault(z=>z.Key=="map-forward-cue")?.Caption??"";
        async Task Picture(string name){
            seen.Clear();scene.InvalidateVisual();await save(name);
            var cur=Frame();var tip=NextLook();
            var words=seen.Order().ToArray();
            rows.Add(new{name,C.Cycle,C.Retired,C.Scope,F.High,op=C.Slots[2].Label,tip,drawn=seen.Contains(tip),
                cue=Cue(),pick=cur.Pick?.Tag,cur.Lane,cur.View.Zoom,pan=new[]{cur.View.Pan.X,cur.View.Pan.Y},
                a=F.Bus("E_FA"),b=F.Bus("E_FB"),right=F.Bus("E_OpB"),alu=F.Bus("E_ALU"),imm=F.Bus("E_Imm"),
                src=F.Bus("E_Src"),memoryWrite=C.Observe().Store,writeData=F.Pin("MemData"),
                t1=F.Gpr(9),s0=F.Gpr(16),s1=F.Gpr(17),light=LightMode,ActualWidth,ActualHeight,words});
        }
        async Task End(){
            for(int n=0;!C.End&&n<16;n++)await KeyStep(Key.F10);
            check(C.End&&C.Retired==4,"drained four-instruction program");
        }
        try{
            ChangeView(Area.Board);SetProfile(false);Switch(Mode.Pipeline);
            await Edit(immediate);await KeyStep(Key.F10,4);
            OpenOriginal();ReadAs(Audience.Learn,true);await layout();
            await Choose("E_FB");await Stage(2);await Picture("01-immediate");
            check(C.Cycle==5&&C.Slots[2] is {Token:3,Op:"addiu"}&&F.Bus("E_FB")==3&&F.Bus("FM_B")==1&&
                F.Bus("E_OpB")==7&&F.Bus("E_ALU")==7&&SelectedForward==null&&Cue()==""&&
                !scene.Zones.Any(z=>z.Key=="map-forward-to")&&seen.Any(v=>v.Contains("未使用这一路")),
                "C5 real B=3, immediate=7 and no invented forwarding link");
            check(seen.Contains(NextLook())&&NextLook().Contains("3 未用")&&NextLook().Contains("0 + 7 = 7"),
                "unused B and actual ALU inputs shown in the teaching pane");
            await KeyStep(Key.F10);await Choose("E_FA");await Stage(4);await Picture("01b-priority");
            check(C.Cycle==6&&C.Slots[2].Token==4&&CurrentEx() is {A.Select:3,A.Source.Stage:3,A.Value:7,B.Source:null}&&
                F.Bus("RegData")==3&&F.Bus("M_Result")==7&&Cue()=="正在看 WB #2，点 EX #4 看 A 路 7",
                "both selects active, the single consumed value is the newer MEM 7");
            await End();await Picture("02-immediate-end");
            check(F.Gpr(9)==7&&F.Gpr(17)==7,"$t1 and $s1 ended at 7");

            await Edit(subtract);await Choose("E_FA");await KeyStep(Key.F10,4);
            await Picture("03-subtract");
            check(CurrentEx() is {A.Source.Stage:4,A.Value:21,B.Source.Stage:3,B.Value:3,Result:18}&&C.Scope==2&&
                seen.Contains(NextLook())&&NextLook().Contains("WB → A 21")&&NextLook().Contains("MEM → B 3")&&
                NextLook().Contains("21 − 3 = 18"),"separate WB and MEM inputs, 21 minus 3 equals 18");
            await Stage(4);await Picture("04-different");
            check(Cue().Contains("A 21、B 3")&&Cue().Contains("EX #3"),"two different forwarded values");
            await Hit("map-forward-to");await Choose("E_FB");
            check(SelectedForward is {Stage:3,Value:3}&&C.Cycle==5,"B really comes from MEM");
            await End();check(F.Gpr(16)==18,"$s0 ended at 18");

            LoadProgram(Asm.Compile(demo.Source),demo.Title);await layout();await Choose("E_FA");await KeyStep(Key.F10,4);
            await Picture("05-store");
            check(C.Cycle==5&&C.Slots[2].Op=="sw"&&CurrentEx() is {A.Value:32,B.Value:21,Right:0,Result:32}&&
                !C.Observe().Store&&seen.Contains(NextLook())&&NextLook().Contains("32 + 0 = 32")&&NextLook().Contains("21 待存"),
                "sw has address 32 + 0, B carries pending data 21");
            await Stage(0);await Picture("06-store-hint");
            check(Cue().Contains("基址 32、待存 21"),"store cue distinguishes address and data");
            await KeyStep(Key.F10);await Picture("07-store-mem");
            check(C.Cycle==6&&C.Observe() is {Store:true,Address:32,StoreData:21},"store request in MEM only at C6");
            await KeyStep(Key.F10);await Picture("08-bubble");
            check(!C.Slots[2].Valid&&Cue()==""&&SelectedForward==null,"C7 bubble has no cue");

            // Keep one non-default, deliberately nudged camera through each observation.
            var view=Frame().View;
            byte[]? baseline=null;
            async Task StartAtSeven(){
                tracked=0;SelectIncrement(0);
                Run(C.Reset);await layout();
                if(Frame().Lane==0)await Hit("map-module-next");
                await KeyStep(Key.F10,6);
                check(C.Cycle==7&&!F.High&&C.Scope==0&&tracked==0&&Frame().Lane==1&&Frame().Pick?.Tag=="E_FA"&&
                    (!Learning||ChartMode(Atlas)==ChipLab.Silicon.TraceView.Dependency),"C1 + 6 clocks → C7 IF, A[1], untracked");
            }
            foreach(var route in new[]{"clock","edges","steps"}){
                await StartAtSeven();
                if(route=="clock")await KeyStep(Key.F10);
                if(route=="edges"){
                    await KeyStep(Key.F9);
                    check(F.High&&Cue()=="","no cue on the high clock");
                    await KeyStep(Key.F9);
                }
                if(route=="steps")await KeyStep(Key.Right,6);
                await Picture("09-"+route);
                baseline??=F.Values.ToArray();
                check(C.Cycle==8&&C.Retired==3&&!F.High&&F.Gpr(10)==0&&F.Bus("E_FA")==21&&
                    F.Bus("E_FB")==21&&F.Bus("E_ALU")==42&&baseline.SequenceEqual(F.Values),
                    route+" reached the same settled C8 wires");
                if(route=="clock"){
                    check(C.Scope==2&&Cue()==""&&seen.Contains("A  21")&&seen.Contains("B  21"),"whole clock follows EX");
                    await Stage(0);
                }
                string text=Cue();
                check(C.Scope==0&&text=="正在看 IF #8，点 EX #5 看两路 21"&&(route=="clock"||seen.Contains(text)),
                    route+" visible dynamic IF #8 → EX #5 hint");
                AssertTarget("map-forward-to");AssertTarget("map-forward-cue");
                var frame=Frame();var mux=frame.Pick;
                view.Zoom=1.03;view.Pan=new Vector(2,-1);view.Recalc();scene.InvalidateVisual();await layout();
                var camera=view.Transform;
                var stamp=F.Revision;
                await Hit("map-forward-to");await Picture("10-"+route);
                check(C.Scope==2&&C.Slots[2].Token==5&&Cue()==""&&scene.Zones.Any(z=>z.Key=="map-forward-to")&&
                    seen.Contains("A  21")&&seen.Contains("B  21")&&C.Retired==3&&C.Cycle==8&&stamp==F.Revision&&
                    Frame()==frame&&Frame().Lane==1&&Frame().Pick==mux&&Frame().View.Transform==camera&&
                    baseline.SequenceEqual(F.Values),route+" returns both 21s, same MUX, bit, camera, machine and wires");
            }
            await Stage(1);await Picture("11-id");
            check(Cue().Contains("正在看 ID #6"),"cue follows the manually chosen ID slot");
            await Hit("map-forward-cue");check(C.Scope==2&&Cue()=="","the hint also returns to EX");
            await Stage(0);await KeyStep(Key.T);await Picture("12-tracked");
            check(tracked==8&&C.Scope==0&&Cue()=="","manual instruction tracking takes precedence");
            await KeyStep(Key.T);
            await StartAtSeven();
            await KeyStep(Key.T);await KeyStep(Key.F10);
            check(C.Cycle==8&&tracked==6&&C.Scope==1&&C.Slots[1].Token==6&&Cue()=="",
                "tracked IF #6 progresses to ID #6 at C8 without jumping to EX");
            await KeyStep(Key.T);
            ReadAs(Audience.Debug);await layout();
            await StartAtSeven();await KeyStep(Key.F10);await Picture("13-debug");
            check(!Learning&&tracked==0&&C.Scope==0&&Cue()==""&&C.Cycle==8&&baseline!.SequenceEqual(F.Values),
                "debug stage remains independent");
            check(narrow==(ActualWidth<1190)&&LightMode==App.TestArgs.Contains("paper")&&
                Application.Current.Windows.Count==1,"requested theme, viewport and single window");
            check(RecordRuntime(),"actual desktop assemblies and renderer recorded");
        }catch{
            await save("unexpected");throw;
        }finally{
            Ink.DrawnText-=Watch;
            File.WriteAllText(Path.Combine(folder,"operands.json"),JsonSerializer.Serialize(rows));
        }
    }
}

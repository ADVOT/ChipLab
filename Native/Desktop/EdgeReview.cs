using System.Text.Json;
using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    async Task ReviewEdges(Action<bool,string> check,Func<string,Task> save,Func<Task> layout,Action<Sketch,string> hit,Action<string> press){
        int clocks=App.TestArgs.Contains("routed")?2:App.TestArgs.Contains("slices")?1:0;
        bool routed=clocks!=0;
        string report=Path.Combine(App.Capture!,"edge-samples.jsonl");
        File.WriteAllText(report,"");
        var drawn=new HashSet<(string area,string text)>();
        Ink.DrawnText=(ink,text)=>{
            var key=ink.Surface==scene?"scene":ink.Surface==null?"mini":ink.Surface==watch?"watch":
                ink.Surface==stageStrip?"rail":ink.Surface==listing?"program":ink.Surface==liveBar?"live":ink.Surface==listingHeader?"header":"";
            if(key!="")drawn.Add((key,text));
        };
        async Task Frame(string name){
            drawn.Clear();
            scene.InvalidateVisual();watch.InvalidateVisual();listing.InvalidateVisual();stageStrip.InvalidateVisual();liveBar.InvalidateVisual();listingHeader.InvalidateVisual();
            await save(name);
            if(App.TestArgs.Contains("board"))return;
            if(routed){
                string physical=clocks==2?(C.Piped?"mx5":"mx1"):(C.Piped?"pipex":"corex");
                var live=quad?.Inside;
                check(Powered is {Comparisons:>0}&&Powered.OneDie==(clocks==2)&&live?.D.Key==physical&&
                    live.S.Signals.SequenceEqual(Powered.Placed(physical)!.Chip.V),
                    $"{physical} · {name} · C{C.Cycle} · physical levels match, {Powered?.Comparisons} checked bit samples");
            }
            var walk=overlay?.Tag as MaskWalk;
            int[]? Gate(Landing end){
                if(walk==null||end.Cell<0||end.Mos<0)return null;
                var part=walk.Graph.Die.Chips[end.Cell];
                var at=part.Transform(part.M.Mos[end.Mos].Rect);
                return [at.Left,at.Bottom,at.Right,at.Top];
            }
            File.AppendAllText(report,JsonSerializer.Serialize(new{
                name,source=CurrentSource,design=quad?.Inside.D.Key,compared=Powered?.Comparisons,cycle=C.Cycle,high=F.High,commit=C.Retired,cache=C.Total,t0=F.Gpr(8),t1=F.Gpr(9),s0=F.Gpr(16),
                path=walk==null?null:new{
                    layout=walk.Graph.Die.Key,net=walk.Graph.Name,from=walk.Start.Title(walk.Graph.Die),to=walk.Finish.Title(walk.Graph.Die),
                    components=walk.Graph.ComponentCount,openCuts=walk.Graph.OpenCuts,step=walk.Cursor,
                    fromGate=Gate(walk.Start),toGate=Gate(walk.Finish),
                    pieces=walk.Path.Select(j=>walk.Graph.Tiles[j]).Select(v=>new{v.Layer,v.Via,box=new[]{v.Box.Left,v.Box.Bottom,v.Box.Right,v.Box.Top}}).ToArray()
                },
                current=C.Observe(),last=C.History.Count==0?"":EdgeReceipt(C.History[^1]),
                labels=drawn.GroupBy(p=>p.area).ToDictionary(g=>g.Key,g=>g.Select(p=>p.text).ToArray())
            })+"\n");
        }
        bool Has(string area,string word)=>drawn.Any(pair=>pair.area==area&&pair.text.Contains(word,StringComparison.Ordinal));
        async Task Setup(int demo,bool pipe,int cycle,int level=4){
            var item=edgeLessons.Single(c=>c.Demo==demo&&c.Pipe==pipe&&c.Cycle==cycle&&c.Stage==level);
            LoadEdgeLesson(item);
            if(routed&&Powered?.OneDie!=(clocks==2)){await MountBoard(clocks);CloseSheet();}
            await layout();
            check(C.Cycle==cycle&&C.Piped==pipe&&C.Scope==level&&C.Extended&&lead==2,"lesson at "+item.Location+" / "+item.Title);
        }
        async Task Click(Sketch surface,string key){
            var z=surface.Zones.LastOrDefault(z=>z.Key==key)??throw new Exception("no visible "+key);
            var h=surface.Hit(ChartCenter(z.Area));
            check(h?.Key==key,"hit at visible center "+key+" / "+h?.Key);
            hit(surface,key);await layout();
        }
        void Rise()=>Run(()=>C.EdgeStep());
        async Task Mini(string name,string expected){
            long at=F.Revision;
            SetSpace(SpaceMode.Lead,3);await Frame(name+"-mini");
            check(Has("mini",expected)&&F.Revision==at&&scene.Zones.All(z=>!z.Key.StartsWith("edge-")),
                "live miniature "+name+" shows "+expected+" and no hidden actions");
            SetSpace(SpaceMode.Lead,2);await layout();
        }
        try{
            if(App.TestArgs.Contains("board")){
                await ReviewBoard(check,Frame,layout,Click,press,Has);return;
            }
            if(App.TestArgs.Contains("practice")){
                await ReviewPractice(check,Frame,layout,Click,press,Has);return;
            }
            if(App.TestArgs.Contains("terminals")){
                await ReviewTerminalPairs(check,Frame,layout,Click,press,Has);return;
            }
            if(App.TestArgs.Contains("identity")){
                Switch(Mode.Pipeline);SetProfile(true);var demo=Asm.Demos[1];LoadProgram(Asm.CompileSystem(demo.Source),demo.Title);
                await MountBoard(2);CloseSheet();C.Seek(5);C.JumpScope(0);ChangeView(Area.Cpu);Sync(true);
                if(!quadOpen)QuadToggle();
                await layout();var q=quad!;var m=q.Inside;
                SetSpace(SpaceMode.Lead,4);await layout();
                int j=QuadCarry(m,15);QuadChoose(j);var v=volume!;v.Camera.Pitch=42;v.Camera.Yaw=-12;v.Target(m.Cell,m.Mos);
                q.Diagram=false;PickPair(1,3);PickPair(2,4);SetSpace(SpaceMode.Pair,3);
                var first=F.Revision;var snap=m.S.Signals.ToArray();int id=m.DeviceId;
                await Frame("09-lock");
                check(Powered?.OneDie==true&&m.D.Key=="mx5"&&m.S.Signals.SequenceEqual(Powered.Placed("mx5")!.Chip.V),"live mx5 netlist");
                check(Has("live","锁定 mx5 · C6 · EX #4 addu")&&Has("live","C16   n20760   U013298   T2660374")&&
                    Has("header","浏览 IF #6 lw")&&q.Pin is {Cycle:6,Producer:"EX #4 addu"},"live physical identity / "+StatusIdentity(q)+" / "+BrowseTag);
                await Click(liveBar,"physical-context");await Frame("09-basis");
                press("浏览 EX");await layout();
                check(!following&&focusStage==2&&m.Cell==j&&m.DeviceId==id&&C.Cycle==6,"browse the producer without unlocking");
                FocusStage(0);
                SetSpace(SpaceMode.Full,3);await Frame("09-full");
                check(Has("scene","锁定 mx5 · C6 · EX #4 addu")&&Has("scene","浏览 IF #6 lw")&&m.DeviceId==id,"immersive live lock");
                ToggleImmersion();await layout();
                check(F.Revision==first&&m.S.Signals.SequenceEqual(snap),"pair and full leave powered state alone");
                Run(()=>C.Tick());await Frame("09-next");
                check(q.Pin is {Cycle:6,Producer:"EX #4 addu"}&&!Has("live","EX #4 addu")&&C.Cycle==7&&m.DeviceId==id,"lock retains coordinates, not stale sample");
                Run(C.Undo);await Frame("09-undo");
                check(m.S.Signals.SequenceEqual(snap)&&Has("live","EX #4 addu")&&C.Cycle==6&&id==m.DeviceId,"undo restores exact levels and C16 identity");
                await Click(scene,"space-follow");await Frame("09-follow");
                check(following&&q.Pin==null&&q.Main.AutoPick&&C.Cycle==6,"automatic follow re-enabled");
                QuadChoose(j);Track(2);await Frame("09-tracking");
                check(following&&q.Pin==null&&q.Main.AutoPick&&tracked==4&&Has("header","追踪 EX #4 addu"),"track instruction releases stale physical lock");
                OpenOriginal();var s=Atlas;ChartHome(s);var alu=F.Cpu.Sub("ALU");
                ChartChoose(s,alu);await layout();
                check(m.Cell>=0&&ScopeTag(q)=="模块代表实例","module on original diagram is a representative");
                ChartChoose(s,alu,alu.Port(2),2);await layout();
                check(m.Cell>=0&&ScopeTag(q)=="总线代表端点","whole bus selection is a representative");
                var index=ChartIndex()!;
                var dm=F.Cpu.Sub("DM");
                var dead=Enumerable.Range(dm.First,dm.Count).First(x=>index.Main(x)<0);
                var rev=F.Revision;ChartJumpGate(s,dead);await Frame("09-unplaced");
                check(s.Here.Gate==dead&&s.Here.Place<0&&q.Pin==null&&q.Choice==null&&
                    new[]{q.Inside,q.Outside,q.Main}.All(a=>a.Cell<0&&a.Net<0&&a.Mos<0)&&F.Revision==rev&&
                    !Has("live","T2660374")&&s.Note.Length!=0&&Has("mini","无对应实例")&&!Has("scene","-1 位"),"no inherited physical selection for removed DM gate / "+s.Note);
                return;
            }
            await Setup(-1,false,1);await Frame("01-mfc0-before");
            check(Has("scene","wb_we=1")&&Has("scene","待写 $t0")&&Has("scene","wb_data 00000101")&&
                Has("scene","原 RegData 00000000")&&Has("watch","待写")&&Has("watch","0 → 257")&&C.Observe().RegisterWrite,"C1 CP0 to r8, distinct raw and effective labels");
            await Mini("01-before","CP0");
            long start=F.Revision;
            await Click(scene,"quad-effective-rd");CloseSheet();await layout();
            await Click(scene,"quad-effective-npc");CloseSheet();await layout();
            await Click(scene,"quad-raw-npc");CloseSheet();await layout();
            QuadWheel(ChartCenter(quad!.Frames[2]),3);await Frame("01-mfc0-zoom");
            check(Has("scene","待写 $t0")&&F.Revision==start,"effective strip at screen scale");
            await Click(scene,"edge-why");await Frame("01-mfc0-why");
            check(overlay!=null,"explain edge opened");
            press("wb_data");await layout();check(overlay!=null,"wb_data bit inspection");await Frame("01-mfc0-bit");
            press("‹  返回本拍依据");await layout();CloseSheet();await layout();
            QuadFit(2);await layout();
            await Click(scene,"quad-effective-enable");press("联动");await layout();await Frame("01-mfc0-enable");
            check(Atlas.Here.Gate==F.Drivers[F.SystemBus!["wb_we"][0]]&&C.Cycle==1&&F.Revision==start,
                "effective arrow leads to actual wb_we driver without a clock");
            SetSpace(SpaceMode.Lead,2);await layout();Rise();await Frame("01-mfc0-after");
            check(C.End&&F.Gpr(8)==257&&Has("watch","已写")&&Has("scene","已写 $t0=0x00000101"),"sampled r8 after a single rising edge");
            await Mini("01-after","已写 $t0");
            Run(C.ReverseEdge);await layout();
            check(F.Gpr(8)==0&&C.Cycle==1&&C.Observe().Data==257,"undo restores pending CP0");
            await Setup(2,false,5);watchStart=16;await Frame("02-overflow-before");
            check(Has("scene","异常取消")&&Has("scene","wb_we=0")&&Has("scene","80000000")&&!Has("scene","→ $s0"),"cancel younger signed add");
            double wide=FrameHost.Width,tall=FrameHost.Height;FrameHost.Width=1080;FrameHost.Height=702;await Frame("02-overflow-small");
            check(Has("scene","异常取消")&&!Has("scene","→ $s0"),"compact exception message without invalid arrow");
            FrameHost.Width=wide;FrameHost.Height=tall;await layout();
            await Mini("02-before","异常取消");
            await Click(watch,"why-reg-16");await Frame("02-overflow-why");CloseSheet();Rise();await Frame("02-overflow-after");
            check(F.Gpr(16)==0&&F.Pc==Asm.Kernel&&!C.History[^1].Committed&&Has("scene","异常取消"),"no store into s0 after Ov");
            await Mini("02-after","异常取消");
            await Setup(1,false,6,3);await Frame("03-refill-before");
            check(C.Observe() is {RawStore:true,Store:false}&&Has("scene","TLB 未命中")&&Has("scene","0x80000000")&&Has("scene","accept=0"),"TLB cancel and redirect");
            check(Has("scene","WE 0 · 取消")&&F.CachePin("MemWrite")==0,"barred data port despite raw MemWrite");
            await Mini("03-before","TLB 未命中");
            await Click(scene,"quad-raw-store");CloseSheet();await layout();
            await Click(scene,"quad-effective-store");press("联动");await layout();
            check(Atlas.Here.Gate==F.Drivers[F.Cache.Pin("MemWrite")[0]]&&C.Cycle==6,"physical cache enable reached through blocked store");
            SetSpace(SpaceMode.Lead,2);await layout();
            Rise();await Frame("03-refill-after");check(C.Total==0&&F.Pc==Asm.Refill,"no access at miss");
            await Mini("03-after","异常取消");
            Run(()=>C.Seek(12));await Frame("03-refill-hold");check(C.Held&&C.Observe().PreviewPc==0x3014&&C.Observe().PcInput==0x3018,"retrial waits at actual PC");
            Run(()=>C.Seek(14));await Frame("03-refill-ready");
            check(Has("scene","WE 1 · 待写")&&F.CachePin("MemWrite")==1,"only the successful retry presents WE");
            await Mini("03-ready","待写 0x0304");Rise();await Frame("03-refill-done");
            check(C.Total==1&&C.History.Count(t=>t.Mem.Writing)==1&&Has("scene","已写 0x0304")&&Has("scene","0000002A"),"exactly one store of 42");
            await Setup(3,true,6);
            if(!showTimeline)await Click(stageStrip,"timeline");
            for(int n=6;n<=9;n++){
                await Frame("04-wait-"+n);
                var x=C.Observe();
                if(n<9)check(x.Flow.BusHold&&!x.RegisterWrite&&!x.Store&&Has("rail","全级保持")&&!Has("rail","将插气泡")&&
                    Has("scene","wb_we=0")&&Has("scene","accept=0")&&!Has("watch","待写")&&Has("scene","等总线"),"held C"+n+" no repeated writeback, store or bubble");
                else check(x.RegisterWrite&&x.Store&&Has("scene","待写 $t1")&&Has("scene","待写 0x0014")&&Has("watch","待写"),"C9 WB and MEM both enabled");
                check(Has("scene",n==9?"WE 1 · 待写":"WE 0 · 等待"),"qualified Cache write indication at C"+n);
                await Mini("04-wait-"+n,n==9?"待写 0x0014":"等总线");
                if(n==9)Rise();else Run(()=>C.Tick());
            }
            await Frame("04-wait-done");
            check(C.Total==1&&F.Gpr(9)==33&&Has("scene","已写 $t1")&&Has("scene","已写 0x0014"),"one accepted write and prior WB readback");
            await Mini("04-after","已写 $t1");
            Run(()=>C.Seek(13));await Frame("05-both");
            check(Has("rail","等总线 + 相关")&&C.Decision is {BusHold:true,LoadUse:true,Bubble:false},"interlock masked by bus hold");
            Run(()=>C.Seek(16));await Frame("05-release");check(Has("rail","将插气泡")&&C.Decision.Bubble&&C.Memory.Writing,"only unblocked edge inserts a bubble");
            Run(()=>C.Tick());await Frame("05-bubble");check(!C.Slots[2].Valid&&Has("rail","插入气泡")&&Has("rail","全级保持"),"a held empty EX is not a new bubble");
            await Click(stageStrip,"timeline");await Setup(2,true,8);
            await Frame("06-mixed-before");check(C.Observe() is {Flow.Exception:true,RegisterWrite:true,Destination:8}&&Has("scene","待写 $t0"),"older WB survives MEM exception");
            SetSpace(SpaceMode.Lead,3);await Frame("06-mixed-mini");
            check(Has("mini","异常")&&Has("mini","$t0"),"miniature retains older WB during younger exception");
            SetSpace(SpaceMode.Lead,2);Rise();await Frame("06-mixed-after");
            check(F.Gpr(8)==0x80000000&&F.Gpr(16)==0&&Has("scene","异常取消")&&Has("scene","已写 $t0"),"older r8 write and younger trap sampled together");
            if(routed)return;
            ChangeView(Area.Board);SetProfile(false);Switch(Mode.Single);
            LoadProgram(Asm.Compile("beq $zero,$zero,skip   # 保留我写的注释\naddiu $t1,$zero,7\nskip: addiu $t0,$zero,9"),"同一条分支");
            ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,2);Sync(true);
            await Frame("07-displacement");
            check(Has("program","beq $zero, $zero, 1")&&Has("program","目标 0x3008"),"program shows signed displacement and separate byte address");
            await Click(listing,"program0");await Frame("07-calculation");CloseSheet();await layout();
            EditSource();await layout();
            TextBox? VisibleEditor(DependencyObject control){
                if(control is TextBox box&&box.IsVisible)return box;
                for(int j=0;j<VisualTreeHelper.GetChildrenCount(control);j++)
                    if(VisibleEditor(VisualTreeHelper.GetChild(control,j)) is {} result)return result;
                return null;
            }
            var editor=VisibleEditor(overlay!)!;string original=editor.Text;editor.Select(2,5);
            var revBefore=F.Revision;
            press("回编预览");await Frame("07-preview");
            var readable=VisibleEditor(overlay!)!;
            var again=Asm.Compile(readable.Text);
            check(readable.IsReadOnly&&readable!=editor&&readable.Text.Contains("beq $zero, $zero, 1  # 目标 0x3008")&&
                C.Program.Words[0]==0x10000001&&C.Program.Words.SequenceEqual(again.Words),"actual editor preview reassembles byte-identically");
            press("返回原文");await layout();
            check(VisibleEditor(overlay!)==editor&&editor.Text==original&&editor.SelectionStart==2&&editor.SelectionLength==5&&
                original.Contains("skip:")&&F.Revision==revBefore&&C.Retired==0,"preview preserves source labels, caret, selection and live state");
            editor.Text=readable.Text;press("载入并复位");await layout();
            Run(()=>C.Seek(9));await Frame("07-result");
            check(C.End&&F.Gpr(8)==9&&F.Gpr(9)==0&&C.Retired==2,"editor reload skips 0x3004 and writes 9");
            ChangeView(Area.Board);Switch(Mode.Pipeline);
            LoadProgram(Asm.Compile("loop: beq $zero,$zero,loop\nnop"),"循环中的三次取指");C.Seek(4);C.JumpScope(2);
            ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,2);Sync(true);await Frame("07-loop");
            check(InstructionOccurrences(0x3000).Select(v=>v.Token).Order().SequenceEqual(new[]{1,3,5})&&Has("program","EX #3 +2")&&Has("program","目标 0x3000")&&Has("header","浏览 EX #3 beq"),"one static address, three different live tokens");
            await Click(listing,"program0");await Frame("07-chooser");press("追踪  EX");await layout();
            check(tracked==3&&C.Cycle==5&&C.Scope==2,"choose EX explicitly");
            Run(()=>C.Tick());await Frame("07-follow");check(tracked==3&&C.Scope==3,"same token moves into MEM");
            await Setup(3,true,6);await Click(scene,"space-dock-1");await Frame("08-dock");
            check(StudyKey()!="loaduse","bus wait not explained as load-use");
            ChangeView(Area.Board);SetProfile(false);Switch(Mode.Single);
            LoadProgram(Asm.Compile("addiu $zero,$zero,17"),"R0 忽略");watchStart=0;C.JumpScope(4);ChangeView(Area.Cpu);
            SetSpace(SpaceMode.Lead,2);ShowDock(0);Sync(true);await Frame("08-zero");
            check(Has("scene","R0 忽略")&&!Has("watch","待写")&&!Has("scene","→ $zero")&&C.Observe().ZeroWrite,"no effective write arrow to hardwired zero");
            Rise();await Frame("08-zero-after");
            check(C.Retired==1&&F.Gpr(0)==0&&!C.History[0].RegisterWrite&&!Has("watch","已写"),"R0 stays zero after committed operation");
            Run(C.ReverseEdge);Rise();check(C.Retired==1&&C.History.Count==1&&F.Gpr(0)==0,"R0 after rewind and repeat");
            long held=F.Revision;var prior=C.Program;var old=quad;
            Demos();await layout();press("写请求何时生效");await Frame("14-questions");
            press("单周期   C1");await layout();
            check(hardwarePreview is {IsVisible:true} w&&w.C.Extended&&w.C.Cycle==1&&w.C.Observe().CpRead&&w.C.Observe().Data==257&&w.lead==2,
                "new window reaches CP0 directly");
            hardwarePreview!.FrameHost.Close();await layout();
            check(hardwarePreview==null&&quad==old&&C.Program==prior&&held==F.Revision&&F.High,"child left parent program and edge state alone");
            press("本窗载入并复位");await layout();press("五级   C14");await Frame("14-both");
            check(C.Cycle==14&&C.Decision is {BusHold:true,Bubble:false,LoadUse:true}&&C.Scope==1,"two causes at exact stop");
            await Click(scene,"edge-why");await Frame("14-stops");press("C17  释放");await Frame("14-release");
            check(C.Cycle==17&&C.Decision.Bubble&&C.Scope==1&&C.Memory.Writing,"forward lesson jump to release");
            await Click(scene,"edge-why");press("C14  两种原因");await layout();
            check(C.Cycle==14&&C.Decision.BusHold&&C.Scope==1,"return to held request from sampled history");
        }finally{Ink.DrawnText=null;}
    }
}

using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    async Task ReviewBoard(Action<bool,string> check,Func<string,Task> frame,Func<Task> layout,
        Func<Sketch,string,Task> click,Action<string> press,Func<string,string,bool> has){
        bool Zone(string id,string tip)=>scene.Zones.Any(z=>z.Key==id&&z.Tip.Contains(tip)&&scene.Hit(ChartCenter(z.Area))?.Key==id);
        bool Clean()=>!new[]{"教学示意","每拍一条指令","五级并行","4 KiB","Ctrl+L","MIPS 32","addiu","0x3000"}.Any(s=>has("scene",s))
            &&!has("live","拖动旋转")&&!has("live","单元在路径上")&&!has("rail","单周期");
        SetProfile(false);Switch(Mode.Single);ChangeView(Area.Board);
        var demo=Asm.Demos[0];LoadProgram(Asm.Compile(demo.Source),demo.Title);
        C.Seek(0);FocusStage(5);await frame("01-board");
        check(C.Cycle==1&&C.Sampling&&Clean()&&has("rail","addiu")&&has("live","$t0")&&has("live",CurrentSource),
            "C1 / single instruction in the rail, active write and real engine in status");
        check(Zone("open-Cpu","04")&&Zone("open-Cache","4 组")&&Zone("open-Ram","4 KiB")&&
            Zone("board-practice","复位")&&Zone("board-variants","不复位")&&has("scene","将复位"),
            "device hits expose specs on demand and preserve reset warning");
        long rev=F.Revision;
        await click(liveBar,"hardware");check(overlay!=null,"clock source remains selectable");CloseSheet();await layout();
        Help();await layout();press("操作手册");await frame("02-manual");
        check(overlay!=null&&F.Revision==rev,"manual opens from F1 without a clock");
        CloseSheet();await layout();ToggleSidebar();await frame("03-no-code");
        check(toolbar.Children.OfType<TextBlock>().Any(t=>t.Text.Contains(programName))&&has("rail","addiu")&&F.Revision==rev,
            "hidden code still identifies program and instruction");
        ToggleSidebar();FrameHost.Width=1060;FrameHost.Height=676;await layout();
        Run(()=>C.Seek(2));FocusStage(3);await frame("04-store");
        check(!C.Hit&&Flow.CacheLive&&has("scene","缺失")&&Zone("open-Ram","4 KiB")&&has("live","写入数据")&&
            !has("live","缺失")&&!has("live","0x020"),"compact store / RAM address, cache miss and write data each once");
        Run(()=>C.Seek(3));FocusStage(3);await frame("05-hit");
        check(C.Hit&&Flow.CacheLive&&has("scene","命中")&&Zone("open-Cache","LRU")&&!has("live","命中")&&
            has("live","0x00000015"),"compact C4 read / hit shown once and value retained");
        Switch(Mode.Pipeline);Run(()=>C.Seek(5));FocusStage(1);await frame("06-pipeline");
        check(C.Stall&&has("live","保持")&&!has("scene","Stall")&&!has("scene","五级并行"),"pipeline stall explained once");
        Switch(Mode.Cache);await frame("07-cache");
        check(!scene.Zones.Any(z=>z.Key is "open-Cpu" or "board-practice")&&Zone("open-Cache","LRU")&&has("live","标签")&&
            has("watch","查找结果")&&!has("scene","缺失"),"isolated requests use the visible lookup table");
        ToggleSidebar();await frame("07-cache-no-code");
        check(has("scene","缺失")&&has("rail","请求"),"cache result still present if lookup table is hidden");
        ToggleSidebar();
        path=MemoryPath.Original;Switch(Mode.Single);await frame("08-dm");
        check(!C.Linked&&has("scene","已旁路")&&Zone("open-Ram","128 B"),"direct DM bypass stays visible");
    }
    async Task ReviewPractice(Action<bool,string> check,Func<string,Task> frame,Func<Task> layout,
        Func<Sketch,string,Task> click,Action<string> press,Func<string,string,bool> has){
        async Task Tap(string key){
            string id="space-inspect-"+key;
            if(!scene.Zones.Any(z=>z.Key==id)&&dockTravel>0){
                for(int n=0;n<8&&!scene.Zones.Any(z=>z.Key==id)&&dockScroll<dockTravel;n++){
                    ScrollDock(125);await layout();
                }
            }
            await click(scene,id);
        }
        bool pipe=App.TestArgs.Contains("pipe");
        Switch(pipe?Mode.Pipeline:Mode.Single);ChangeView(Area.Board);
        string mark=pipe?"pipe":"cpu";
        await frame("10-"+mark+"-board");
        check(has("scene","写两次 32")&&has("scene","将复位")&&!has("scene","教学示意")&&!has("scene","Ctrl+L")&&
            scene.Zones.Any(z=>z.Key=="board-practice"&&z.Tip.Contains("Ctrl+L")),"compact lesson keeps reset warning and safe alternative");
        var program=C.Program;var epoch=F.Revision;
        await click(scene,"board-variants");await frame("10-"+mark+"-variants");
        press("保留进度看原图");await layout();
        check(F.Revision==epoch&&C.Program==program&&Atlas.Here.Block==F.Cpu,"menu preserves pending program and execution on request");
        ChangeView(Area.Board);await layout();
        await click(scene,"open-Cpu");await frame("10-"+mark+"-slice");
        check(!has("scene","同一设计的四种视图")&&Enumerable.Range(1,4).All(k=>
            scene.Zones.Any(z=>z.Key=="space-plate-"+k&&z.Tip.Contains("同一时钟"))),"four slices explain shared clock on hover");
        foreach(var (variant,bit,choice,writes,changes,t1) in new[]{
            (0,5,"",2,1,64),(1,5,"只改目的",1,1,64),(2,5,"只改写入",2,2,0),(0,4,"只改观察",2,0,64)}){
            string name="11-"+mark+"-"+variant+"-b"+bit;
            ChangeView(Area.Board);await layout();
            if(choice=="")await click(scene,"board-practice");
            else{await click(scene,"board-variants");press(choice);await layout();}
            await frame(name+"-start");
            var lab=Practice!;
            check(lab!=null&&lab.Guided&&lab.Bit==bit&&C.Retired==0&&C.Cycle==(pipe?5:1)&&C.Piped==pipe&&
                Atlas.Here.Lane==bit&&MaskQ(lab.Gate)&&!has("scene","你预测")&&has("scene","翻转 0 次"),mark+" actual WD and hidden result");
            await Tap("turns-"+(variant==1?2:changes));
            if(choice==""){await frame(name+"-before");await Tap("pair-stops");dockScroll=0;scene.InvalidateVisual();await layout();}
            await Tap(bit==5?"yes":"no");await Tap("step");
            await frame(name+"-middle");
            var edge=lab!.Reads[lab.First];
            check(C.Retired==1&&F.Gpr(8)==32&&edge.S==1&&edge.D==edge.After&&edge.After==(bit==5?1:0)&&
                Atlas.Here.Gate==lab.Gate&&Atlas.Here.Bit==bit&&has("scene","待预测")&&
                C.Scope==4&&!has("scene","保持原值")&&!has("scene","会采样但不会翻转")&&!has("scene","下个上升沿 Q 将"),"Q after first commit, same register before second");
            if(choice==""){
                long before=F.Revision;await Tap("compare-wb");await frame(name+"-compare");
                check(space==SpaceMode.Pair&&leftPair==2&&rightPair==3&&Atlas.Here.Gate==lab.Gate&&Atlas.Here.Bit==5&&
                    has("scene","RegData")&&F.Revision==before,"compare WB and feedback at fixed bit and clock");
                check(scene.Zones.Count(z=>z.Key.StartsWith("compare-bit-"))==32,"all 32 real WD lanes");
                var audit=VerifyRegisterWires();
                check(audit.Words==31&&audit.Bits==992&&audit.Paths>=4*992&&F.Revision==before,
                    $"{mark} / {audit.Bits} writable bits / {audit.Paths} feedback connections across {audit.Nets} distinct physical nets");
                foreach(string pin in bitPins){
                    await click(scene,"compare-pin-"+pin);
                    await frame(name+"-wire-"+pin);
                    var g=(overlay?.Tag as MaskWalk)??throw new Exception("missing GDS connection "+pin);
                    var graph=g.Graph;var c=graph.Die.Chips[g.Finish.Cell];
                    string net=graph.Name;
                    check(graph.ComponentCount==1&&graph.OpenCuts==0&&g.Path.Length>0&&g.Path.First()==g.Start.Tile&&
                        g.Path.Last()==g.Finish.Tile&&c.PinNet(g.Finish.Node)==graph.Net&&g.Start.Cell==graph.Die.Driver[graph.Net]&&
                        (c.M.Pins[g.Finish.Node]==(pin=="Q"?"A0":pin))&&F.Revision==before,
                        "GDS "+pin+" / "+net+" / "+g.Start.Title(graph.Die)+" to "+g.Finish.Title(graph.Die)+" / "+g.Path.Length+" pieces");
                    if(!pipe)check(net==(pin switch{"S"=>"net1700","A0" or "Q"=>"n1567","A1"=>"n2614",_=>"di_U004334"}),"single-cycle R8[5] verified net "+pin);
                    if(pin=="S"){
                        press("下一段");await layout();
                        check(overlay?.Tag is MaskWalk {Cursor:0},"advance on a physical wire, not a clock");
                        press("定位 B");await frame(name+"-electrode");
                        var m=quad!.Inside;
                        check(space==SpaceMode.Pair&&leftPair==3&&rightPair==4&&m.Cell==g.Finish.Cell&&m.Mos==g.Finish.Mos&&
                            m.Net==graph.Net&&m.Node==g.Finish.Node&&F.Revision==before&&Atlas.Here.Node==g.Finish.Node&&
                            (pipe||m.DeviceId==179718),"selected same S electrode in L3 and L4 T"+m.DeviceId);
                        await click(scene,"map-bit-return");
                    }else press("回到写回对照");
                    await layout();
                    check(overlay==null&&CompareBit(quad) is {Word:8,Lane:5}&&F.Revision==before&&C.Retired==1&&MaskQ(lab.Gate),
                        "pin "+pin+" returned to same WD[5] and unseen answer");
                }
                double wide=FrameHost.Width,tall=FrameHost.Height;FrameHost.Width=1080;FrameHost.Height=702;
                await frame(name+"-small");check(scene.Zones.Count(z=>z.Key.StartsWith("compare-bit-"))==32&&
                    has("scene","高行 31")&&scene.Zones.Any(z=>z.Key=="compare-back")&&has("scene","A0")&&F.Revision==before,"all WD lanes stay on two rows at 1080 x 702");
                await click(scene,"compare-bit-31");check(CompareBit(quad) is {Word:8,Lane:31},"probe first visible WD lane");
                await click(scene,"compare-bit-0");check(CompareBit(quad) is {Word:8,Lane:0},"probe last visible WD lane");
                FrameHost.Width=wide;FrameHost.Height=tall;await layout();
                await click(scene,"compare-bit-4");await frame(name+"-b4");
                check(CompareBit(quad) is {Word:8,Lane:4} && F.Revision==before,"same word with different bit, no edge");
                await click(scene,"compare-bit-5");await click(scene,"compare-back");
                check(space==SpaceMode.Lead&&lead==3&&Atlas.Here.Gate==lab.Gate&&MaskQ(lab.Gate),"return to WD5 and hidden prediction");
            }
            await Tap(variant==2?"yes":"no");await Tap("step");
            await frame(name+"-pair");
            var read=lab.Reads[lab.First+1];
            check(C.Retired==2&&read.S==(variant==1?0:1)&&read.D==(bit==5&&variant!=2?1:0)&&read.D==read.After&&
                has("scene","$t0 写入 "+writes+" 次    ·    Q 翻转 "+changes+" 次")&&
                has("scene",variant==1?"沿着 S":"与实测一致"),$"{mark} variant {variant} bit {bit} / S={read.S} D={read.D} Q={read.Before}->{read.After} / {writes} writes {changes} flips");
            if(choice==""){
                check(ChartWatch.Items.Count(x=>x.Kind==MapStopKind.Rise&&x.Hits==1)==1&&
                    ChartWatch.Items.Count(x=>x.Kind==MapStopKind.Commit&&x.Hits==2)==1,"Q rise once, write stop twice");
                await Tap("receipts");await frame(name+"-evidence");CloseSheet();await layout();
            }
            await Tap("finish");await frame(name+"-final");
            check(F.Gpr(9)==t1&&C.Retired==3&&has("scene","$t1 = "+t1),"addu retired to R9 = "+t1);
            if(choice==""){
                Run(C.Undo);Run(C.Undo);await frame(name+"-undo");
                check(C.Retired==1&&!has("scene","与实测一致")&&ChartWatch.Items.Single(v=>v.Kind==MapStopKind.Commit).Hits==2,"undo drops future receipt, no false breakpoint");
            }
        }
    }
    // Enumerate the same semantic pins offered by the per-bit inspector.
    // Repeated nets are reconstructed once, across all 31 writable words.
    // Physical connectivity here is checked on the installed die index.
    (int Words,int Bits,int Paths,int Nets) VerifyRegisterWires(){
        var index=ChartIndex()!;var d=index.Die;var grf=F.Cpu.Sub("GRF-32").Child!;
        var bits=new HashSet<(int,int)>();
        var cases=new List<(int Word,int Lane,string Role,int Section,BitSpan Span)>();
        foreach(int u in F.Storage){
            var symbol=F.Owner(u);
            if(symbol.Name!="Register"||symbol.Parent.Owner is not {} word||word.Parent!=grf||
               !Book[grf].Word.TryGetValue(word,out int reg)||reg==0)continue;
            int bit=Array.IndexOf(symbol.Pins[0],F.Units[u].Y);
            if(reg is <1 or >31||bit is <0 or >31||!bits.Add((reg,bit))||ChartOutputUnit(symbol,bit,null)!=u||index.Loop(u) is not {} loop)
                throw new InvalidDataException($"No unique physical feedback loop for R{reg}[{bit}]");
            // Q and A0 are the two ends of the same feedback path.
            foreach(string role in new[]{"S","A0","A1","D"}){
                var chain=BitSpans(d,loop,role)??throw new InvalidDataException($"Unplaced R{reg}[{bit}] {role}");
                for(int i=0;i<chain.Count;i++)cases.Add((reg,bit,role,i,chain[i]));
            }
        }
        var rows=new List<object>();int nets=0;
        foreach(var group in cases.GroupBy(v=>v.Span.Net).OrderBy(v=>v.Key)){
            var g=new Conductor(d,group.Key);
            if(g.ComponentCount!=1||g.OpenCuts!=0)throw new InvalidDataException("Metal/cut continuity "+g.Name);
            nets++;
            foreach(var row in group.OrderBy(v=>v.Word).ThenBy(v=>v.Lane).ThenBy(v=>v.Role,StringComparer.Ordinal).ThenBy(v=>v.Section)){
                var span=row.Span;
                var a=g.Ends.First(e=>e.Cell==span.From&&e.Node==span.OutPin);
                var b=g.Ends.First(e=>e.Cell==span.To&&e.Node==span.InPin);
                var route=g.Path(a,b);
                if(route.Length==0||route[0]!=a.Tile||route[^1]!=b.Tile)throw new InvalidDataException("Missing physical path "+g.Name);
                string Pin(int cell,int n)=>d.Chips[cell].Name+"."+d.Chips[cell].M.Pins[n];
                rows.Add(new{reg=row.Word,bit=row.Lane,role=row.Role,section=row.Section,net=g.Name,
                    driver=Pin(span.From,span.OutPin),load=Pin(span.To,span.InPin),pieces=route.Length,contacts=route.Count(n=>g.Tiles[n].Via)});
            }
        }
        File.WriteAllText(Path.Combine(App.Capture!,"register-connections.json"),System.Text.Json.JsonSerializer.Serialize(new{
            design=d.Key,scope="Installed GDS-derived die index, screen-independent conductor paths, ideal connectivity only. A0 includes Q feedback.",
            bits=bits.Count,paths=rows.Count,nets,rows}));
        return(bits.Select(k=>k.Item1).Distinct().Count(),bits.Count,rows.Count,nets);
    }
    async Task ReviewTerminalPairs(Action<bool,string> check,Func<string,Task> frame,Func<Task> layout,
        Func<Sketch,string,Task> click,Action<string> press,Func<string,string,bool> has){
        async Task Tap(string k)=>await click(scene,"space-inspect-"+k);
        Switch(Mode.Single);ChangeView(Area.Board);await layout();
        await click(scene,"board-variants");press("反向追踪    cpu");await frame("12-reverse");
        var q=quad!;var m=q.Inside;
        check(CurrentQuestion(m,challenge)&&challenge?.T==179718&&m.Chip?.Name=="EU004334"&&m.D.Nets[m.Net]=="net1700"&&
            !has("scene","数据保存在触发器"),"reverse starts on the verified FET, no solution");
        long first=F.Revision;
        await Tap("pins");await frame("12-pair");
        var h=Atlas.Here;var chip=m.Chip!;var fet=m.Fet!;
        void Joint(int node,string message){
            check(quad==q&&h==Atlas.Here&&h.Node==node&&m.DeviceId==179718&&h.Place==m.Cell&&
                new[]{q.Inside,q.Main,q.Outside}.All(a=>a.DeviceId==179718&&a.Node==node&&a.Net==chip.PinNet(node))&&
                F.Revision==first&&C.Cycle==1&&C.Retired==0,message);
        }
        Joint(fet.Gate,"G on actual net1700");
        check(h.Network&&space==SpaceMode.Pair&&leftPair==3&&rightPair==4&&volume?.View==Specimen.Device&&
            scene.Zones.Count(z=>z.Key.StartsWith("map-channel-"))==chip.M.Mos.Length&&has("scene","EU004334.S"),"pair has entire CMOS graph, instance pin and device");
        var camera=volume!.Camera;var pose=(camera.X,camera.Y,camera.Span,camera.Pitch,camera.Yaw);
        double wide=FrameHost.Width,tall=FrameHost.Height;FrameHost.Width=1080;FrameHost.Height=702;
        await frame("12-small");Joint(fet.Gate,"narrow pair keeps same gate");
        check(scene.Zones.Count(z=>z.Key.StartsWith("map-reader-"))==4&&
            scene.Zones.Count(z=>z.Key.StartsWith("map-channel-"))==chip.M.Mos.Length,"four real pins beside 12 MOS at compact size");
        await click(scene,"map-reader-D");Joint(fet.Drain,"narrow terminal hit");
        await click(scene,"map-reader-G");FrameHost.Width=wide;FrameHost.Height=tall;await layout();
        foreach(var (tag,n) in PinsOf(fet)){
            await click(scene,"map-reader-"+tag);await frame("12-"+tag);
            Joint(n,"3 to 4 / "+tag+" "+chip.M.Nodes[n]);
            if(tag=="S")check(m.Net<0&&has("live","内部"),"local source never turns into external X net");
        }
        await click(scene,"space-junction-D");await layout();Joint(fet.Drain,"3D diffusion callout back to D");
        await click(scene,"space-junction-S");await layout();Joint(fet.Source,"3D diffusion callout back to internal S");
        await click(scene,"map-network");await frame("12-table");Joint(fet.Source,"table keeps internal source");
        await click(scene,"map-electrode-0-G");Joint(fet.Gate,"cell table to gate net");
        await click(scene,"map-network");await frame("12-return");
        check(pose==(camera.X,camera.Y,camera.Span,camera.Pitch,camera.Yaw)&&F.Revision==first,"terminal selection and network/table preserve 3D pose");
        await click(scene,"space-volume-more");await click(scene,"space-volume-legend");await frame("12-legend");
        press("实际翻转");await layout();await frame("12-toggle");Joint(fet.Gate,"toggle preserves physical pin");
        check(q.Trace==TraceView.Toggle&&!volume.Plain,"legend selects toggles");
        await click(scene,"space-volume-more");await click(scene,"space-volume-legend");press("开关导通");await layout();await frame("12-conduct");
        check(q.Trace==TraceView.Conducting&&F.Revision==first,"conductance shared and no extra clock");
        await click(scene,"space-volume-more");await click(scene,"space-volume-legend");press("数据依赖");await layout();
        check(q.Trace==TraceView.Dependency&&RecordRuntime(),"native 3D and WPF share the application directory");
        await click(scene,"map-neighbor-4");await frame("12-neighbor");
        check(m.DeviceId==179722&&m.Net==chip.PinNet(fet.Gate)&&m.Node==fet.Gate,"same-net neighbor T179722");
        await click(scene,"map-neighbor-0");Joint(fet.Gate,"return from same net");
        foreach(var mode in new[]{SpaceMode.Grid,SpaceMode.Lead,SpaceMode.Pair,SpaceMode.Full,SpaceMode.Stack,SpaceMode.Pair}){
            SetSpace(mode,mode==SpaceMode.Lead?4:3);await layout();Joint(fet.Gate,"lock across "+mode);
        }
        check(Math.Abs(camera.X-pose.X)<.01&&Math.Abs(camera.Y-pose.Y)<.01&&Math.Abs(camera.Span-pose.Span)<.01,"camera center and scale preserved across modes");
        SetSpace(SpaceMode.Lead,4);ShowDock(1);await layout();await Tap("answer-1");await frame("12-found");
        check(has("scene","$t0 [5]")&&has("scene","数据保存在触发器"),"reverse matches feedback destination");
        await Tap("return-bit");await frame("12-feedback");
        check(Atlas.Here.Bit==5&&Atlas.Here.Gate==Practice!.Gate&&F.Revision==first&&has("scene","EU004334.S"),"back to original bit, no edge");
        ChangeView(Area.Board);await layout();await click(scene,"board-variants");press("单次开路");await frame("13-predict");
        check(C.Cycle==4&&quad?.Inside.DeviceId==197972&&challenge?.Choice==-1,"carry exercise before perturbation");
        var saved=F.Values.ToArray();await Tap("unknown");
        var timer=System.Diagnostics.Stopwatch.StartNew();
        while(lastFault==null&&timer.Elapsed.TotalSeconds<65)await Task.Delay(55);
        await frame("13-open");
        var record=lastFault!;
        check(record.Gds==LessonGds&&record.Device==197972&&record.Cycles.Count(r=>r.Applies)==1&&record.FirstVisible is {} e&&
            e.Reference.State.Data.Bits==0x80000000&&e.Reference.State.Data.Unknown==0&&e.Digital.State.Data.Unknown==0xFFFF0000&&
            e.Digital.State.Data.Bits==0&&TrialFeedback(e,challenge!).Contains("预测符合")&&C.Cycle==4&&saved.SequenceEqual(F.Values),
            "one-edge open / 80000000 vs XXXX0000 / original state untouched");
    }
}

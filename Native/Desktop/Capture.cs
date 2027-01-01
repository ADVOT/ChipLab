using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // Optional native renderer and integration check. Runs only when launched
    // with --capture <directory>. No desktop or other process is captured.
    async Task CaptureRun(){
        if(App.TestName=="--capture-volume"&&App.TestArgs.Contains("benchmark")){
            await ReviewCadence();Application.Current.Shutdown(0);return;
        }
        var report=Path.Combine(App.Capture!,"interaction.txt");
        File.WriteAllText(report,"ChipLab / native WPF verification\n");
        void Check(bool ok,string clue){
            File.AppendAllText(report,(ok?"PASS  ":"FAIL  ")+clue+"\n");if(!ok)throw new InvalidOperationException(clue);
        }
        async Task Layout(){
            content.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            content.UpdateLayout();
        }
        async Task Save(string key){
            await Layout();
            var dpi=VisualTreeHelper.GetDpi(content);
            bool nativeScale=App.TestArgs.Contains("palette")||(App.TestArgs.Contains("playback")||App.TestArgs.Contains("sampling"))&&App.TestArgs.Contains("narrow");
            double sx=nativeScale?dpi.DpiScaleX:1,sy=nativeScale?dpi.DpiScaleY:1;
            var image=new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth*sx),(int)Math.Ceiling(content.ActualHeight*sy),96*sx,96*sy,PixelFormats.Pbgra32);
            image.Render(content);
            var file=new PngBitmapEncoder();file.Frames.Add(BitmapFrame.Create(image));
            using var stream=File.Create(Path.Combine(App.Capture!,key+".png"));
            if(App.TestArgs.Contains("edges")&&App.TestArgs.Contains("gray")&&
                key is "01-mfc0-before" or "02-overflow-before" or "03-refill-before" or "04-wait-7" or "04-wait-9" or "12-pair"){
                var gray=new FormatConvertedBitmap(image,PixelFormats.Gray8,null,0);
                var proof=new PngBitmapEncoder();proof.Frames.Add(BitmapFrame.Create(gray));
                using var streamGray=File.Create(Path.Combine(App.Capture!,key+"-gray.png"));
                proof.Save(streamGray);File.AppendAllText(report,$"Gray8 {key}-gray    {gray.PixelWidth}×{gray.PixelHeight}\n");
            }
            file.Save(stream);File.AppendAllText(report,$"Rendered {key}    {image.PixelWidth}×{image.PixelHeight}    {scene.Zones.Count} hits\n");
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        void Hit(Sketch target,string key){
            var z=target.Zones.FirstOrDefault(q=>q.Key==key)??throw new Exception("Missing interaction "+key);
            z.Action();
        }
        Sketch SheetPlot(string key){
            Sketch? Search(DependencyObject root){
                if(root is Sketch plot&&plot.Zones.Any(z=>z.Key==key))return plot;
                for(int k=0;k<VisualTreeHelper.GetChildrenCount(root);k++)
                    if(Search(VisualTreeHelper.GetChild(root,k)) is {} match)return match;
                return null;
            }
            return Search(overlay!)??throw new InvalidDataException("missing plot "+key);
        }
        void Press(string name){
            Button? Lookup(DependencyObject obj){
                if(obj is Button b&&b.IsEnabled&&System.Windows.Automation.AutomationProperties.GetName(b).StartsWith(name,StringComparison.Ordinal))return b;
                for(int k=0;k<VisualTreeHelper.GetChildrenCount(obj);k++)
                    if(Lookup(VisualTreeHelper.GetChild(obj,k)) is {} result)return result;
                return null;
            }
            Button button=Lookup(overlay!)??throw new InvalidDataException("Missing button "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task QuadTest(){
            Switch(Mode.Single);var demo=Asm.Demos[1];
            LoadProgram(Asm.Compile(demo.Source),demo.Title);
            C.Seek(3);C.JumpScope(2);ChangeView(Area.Cpu);await Layout();
            Hit(liveBar,"hardware");await Layout();Press("分片网表");CloseSheet();await Layout();
            C.JumpScope(2);QuadToggle();await Save("113-synchronized");
            var q=quad!;var m=q.Inside;var outer=q.Outside;
            bool Synced()=>quadOpen&&m.S==outer.S&&m.S==Glass!.S&&q.Revision==m.S.Epoch&&q.LastScope==C.Scope&&
                m.Revision==F.Revision&&outer.Revision==F.Revision&&q.Anchor==m.Cell&&m.Cell==outer.Cell&&
                m.Mos==outer.Mos&&m.Net==outer.Net&&outer.V==m.V&&m.V.AsSpan().SequenceEqual(Powered!.Processor!.V);
            Check(Synced()&&m.Cell==QuadCarry(m,15)&&m.Chip?.M.Name.StartsWith("or2_")==true&&m.V[m.Net]==1,"shared C16 through all four cameras");
            Hit(scene,"quad-2-carry");await Layout();
            int initial=m.Cell,channel=m.DeviceId;
            if(!q.Diagram)Hit(scene,"quad-3-link");await Save("114-logisim");
            Check(q.Diagram&&q.Block?.Name=="ALU"&&Synced(),"correlated Logisim source");
            Hit(scene,"quad-3-link");await Layout();
            Hit(scene,"quad-link-in-0");await Layout();
            Check(m.Cell!=initial&&Synced()&&m.D.Loads[m.Net].Contains(initial),"mapped predecessor at same edge");
            Hit(scene,"quad-unit-alu");await Layout();
            Check(m.Cell==initial&&m.DeviceId==channel,"click ALU to return to actual C16");
            double z=outer.Zoom,az=q.Gates.Angle;
            Hit(scene,"quad-4-turn");await Layout();
            Check(outer.Zoom==z&&outer.Angle==0&&q.Gates.Angle==az&&m.Angle==90,"independent view rotation");
            var bb=m.Chip!.DeviceBox(m.Mos);
            var pt=m.ToScreen.Transform(new Point(bb.X,bb.Y));
            QuadTap(pt,true);await Layout();
            Check(m.DeviceId==channel&&Synced()&&m.Scale>.06,"pick a rotated physical channel");
            Hit(scene,"quad-4-turn");Hit(scene,"quad-4-turn");Hit(scene,"quad-4-turn");
            QuadChangeTrace();await Save("115-toggle");
            Hit(scene,"quad-4-fit");await Layout();
            QuadWheel(new Point(m.Field.X+m.Field.Width/2,m.Field.Y+m.Field.Height/2),1);await Layout();
            Check(m.Zoom>1&&outer.Zoom==z&&m.Angle==0,"independent zoom");
            QuadFit(4);await Save("116-whole");
            byte[] before=m.V.ToArray();
            Run(()=>OneEdge());await Layout();
            Check(Synced()&&F.High&&F.Gpr(8)==0x80000000&&!before.AsSpan().SequenceEqual(m.V)&&m.Cell==initial,"all four views ride the same physical rising edge");
            Run(()=>OneEdge(true));await Layout();
            Check(Synced()&&!F.High&&before.AsSpan().SequenceEqual(m.V),"restore previous edge");
            Hit(scene,"quad-pin-0");await Layout();
            Check(q.ActivePad>0&&outer.Ring!.Pads[q.ActivePad-1].Net==m.Net,"pad to actual routed net");
            Hit(scene,"quad-2-carry");await Layout();QuadChangeTrace();await Save("117-conducting");
            C.JumpScope(2);Sync();await Layout();Hit(scene,"quad-event-start");await Save("122-drive-edge");
            Check(m.Wave is {Timed:true} active&&active==outer.Wave&&active==Glass!.Wave&&active.ChangedHere(m.Net)&&m.V[m.Net]==1&&m.Old[m.Net]==0,"SDF output time shared by cameras");
            var wave=m.Wave!;int drive=wave.Index;
            int load=m.D.Loads[m.Net].First(j=>m.D.Chips[j].M.Name.StartsWith("and2_"));
            var dest=m.D.Chips[load];int pin=dest.M.InPins.Single(p=>dest.Nets[p]==m.Net);
            Check(wave.DeviceState(dest)[pin]==0&&m.V[m.Net]==1,"driver high before receiver");
            QuadChoose(load);await Layout();
            int received=wave.FindLocal(load,1);
            while(received<wave.Count-1&&wave.DeviceState(dest)[pin]==0){
                wave.Seek(received);
                if(wave.DeviceState(dest)[pin]!=0)break;
                received=wave.FindLocal(load,1);
            }
            int arcRow=wave.Timing!.First[load]+Array.IndexOf(dest.M.InPins,pin);
            int arc=wave.Timing.Arc[wave.Corner][arcRow].Wire(true);
            Check(arc==0&&received>drive&&wave.TimeAt(received)-wave.TimeAt(drive)==arc&&wave.DeviceState(dest)[pin]==1,
                "zero ps SDF wire delivered in the next causal group without invented time");
            QuadEventRefresh();await Save("123-receiver");
            var trial=QuadArrival(q)!.Value;
            Hit(scene,"quad-event-example");await Save("125-receive-gap");
            var sink=m.D.Chips[trial.Instance];
            Check(wave.DeviceState(sink)[trial.Pin]!=m.V[m.Net]&&wave.Index==trial.Group,"example receiving pin still shows previous value");
            int arrival=wave.TimeAt(trial.Group)+trial.Ps;
            Check(m.Fet?.Gate==trial.Pin&&m.Channel(sink,trial.Pin)!=m.V[m.Net],"receiver electrode on the selected input");
            int probeDevice=m.DeviceId;
            var scopeTest=ScopeDialog()??throw new InvalidDataException("scope unavailable");
            await Layout();Press("放大附近");await Save("136-wire-scope");
            int line=Array.FindIndex(scopeTest.Channels,t=>t.Name=="T"+probeDevice+"_G");
            int sent=scopeTest.Locate(trial.Group);
            var firstPin=scopeTest.Samples.Skip(sent+1).First(s=>s.Changed.Contains(line));
            Check(firstPin.Stamp==arrival&&scopeTest.DeviceId==probeDevice&&scopeTest.Wave==wave&&wave.Index==trial.Group,
                "scope reads exact delayed receiver without advancing");
            using(var stream=File.Create(Path.Combine(App.Capture!,"addu-scope.vcd")))scopeTest.SaveVcd(stream,false);
            using(var stream=File.Create(Path.Combine(App.Capture!,"addu-all.vcd")))scopeTest.SaveVcd(stream,true);
            using(var stream=File.Create(Path.Combine(App.Capture!,"addu-scope.csv")))scopeTest.SaveTable(stream);
            string digest(byte[] data)=>Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data));
            using(var events=new MemoryStream()){
                using(var writer=new BinaryWriter(events,System.Text.Encoding.ASCII,true))
                    foreach(var (group,items) in wave.Waves.Index())foreach(var change in items){
                        writer.Write(group);writer.Write(wave.TimeAt(group));writer.Write(change.Net);writer.Write((byte)change.After);
                    }
                File.WriteAllText(Path.Combine(App.Capture!,"addu-wave.json"),System.Text.Json.JsonSerializer.Serialize(new{
                    gds=m.D.Report.Gds,corner=scopeTest.Corner,networks=m.D.Nets.Length,changes=wave.Transitions,
                    initial=digest(m.S.Prior),final=digest(m.S.Signals),events=digest(events.ToArray()),
                    device=probeDevice,receiving=m.D.Chips[m.Cell].Name,gate=trial.Pin,net=m.Net,delay=trial.Ps,group=trial.Group}));
            }
            Press("下一事件");await Layout();Press("定位到版图");await Layout();
            Check(wave.Index==scopeTest.Samples[sent+1].Group&&m.DeviceId==probeDevice&&q.Main.Wave==wave&&q.Outside.Wave==wave&&q.Inside.Wave==wave&&q.Anchor==m.Cell&&Powered!.Ticks==3,"waveform linked to same four cameras");
            wave.Seek(trial.Group);QuadEventRefresh();await Layout();
            Hit(scene,"quad-event-arrive");await Layout();
            Check(m.DeviceId==probeDevice&&m.Channel(sink,trial.Pin)==m.V[m.Net]&&wave.TimePs==arrival,"jump directly to the same transistor's gate transition");
            wave.SeekTime(arrival-1);
            Check(wave.DeviceState(sink)[trial.Pin]!=m.V[m.Net],"prior level preserved through the last ps");
            wave.SeekTime(arrival);
            Check(wave.DeviceState(sink)[trial.Pin]==m.V[m.Net]&&trial.Ps>0,"observed physical interconnect latency "+trial.Ps+" ps");
            QuadEventRefresh();await Save("126-arrived");
            Hit(scene,"quad-event-end");await Layout();
            Check(m.V.AsSpan().SequenceEqual(m.S.Signals)&&Powered!.Ticks==3,"SDF events converge without commit");
            Hit(scene,"quad-event-begin");await Layout();
            Check(m.V.AsSpan().SequenceEqual(m.S.Prior),"SDF reverse returns to starting drives");
            Hit(scene,"quad-event-close");await Layout();Hit(scene,"quad-2-carry");await Layout();
            Hit(scene,"quad-4-open");await Layout();
            Check(!quadOpen&&RealLayer&&Glass?.DeviceId==channel,"drill to actual transistor from four views");
            QuadToggle();await Layout();Check(quadOpen&&quad!.Inside.DeviceId==channel,"return with physical selection");
            Switch(Mode.Pipeline);C.Seek(5);C.JumpScope(2);Sync();await Save("118-pipeline");
            Check(quadOpen&&quad!.Inside.D.Key=="pipe"&&quad.Inside.Cell==QuadCarry(quad.Main,15),"pipeline's own layout");
            Switch(Mode.Cache);C.Seek(5);Sync();await Save("119-cache");
            Check(quadOpen&&quad!.Outside.D.Key=="cache"&&quad.Inside.Cell>=0,"cache chip");
            Hit(scene,"quad-event-start");await Save("124-cache-events");
            Check(quad!.Inside.Wave is {Timed:true}&&quad.Inside.Wave==quad.Outside.Wave,"cache event clock shared");
            Hit(scene,"quad-event-close");await Layout();
            Hit(scene,"quad-rank-0-0");await Layout();
            int u=UnitFor(quad!.Inside,quad.Inside.Cell);var p=C.Ways(0)[0].RankBlock.Owner!;
            Check(u>=p.First&&u<p.End,"specific LRU rank register");
            if(!quad.Diagram)Hit(scene,"quad-3-link");await Save("120-rank-source");
            FrameHost.Width=1100;FrameHost.Height=732;await Save("121-small");
            QuadToggle();Check(!quadOpen&&tier==0,"back to slices");
            FrameHost.Width=1596;FrameHost.Height=1010;
        }
        async Task HardwareTest(){
            Switch(Mode.Single);
            var demo=Asm.Demos[1];LoadProgram(Asm.Compile(demo.Source),demo.Title);
            C.Seek(3);ChangeView(Area.Cpu,2);await Layout();
            Hit(liveBar,"hardware");await Layout();Press("分片网表");await Save("101-clock-board");
            Check(Powered is {Ticks:3,OneDie:false,Sockets.Length:6},"reboot and catch up to C4");
            var cpu=Powered!.Processor!;
            Press("回放上电装载");await Save("102-boot");
            Press("上一个沿");await Layout();
            Hit(SheetPlot("shift-16"),"shift-16");await Layout();
            Press("定位运行中的触发器");await Save("103-loaded-flop");
            Check(Glass!=null&&Glass.Cell==cpu.Image[16].Cell&&Glass.Net==cpu.Image[16].Q&&Glass.V[Glass.Net]==cpu.V[Glass.Net],"IM 0 bit 16 → die at same clock");
            Run(()=>OneEdge());
            Check(Powered!.Ticks==4&&cpu.High&&F.High&&F.Gpr(8)==0x80000000,"rising commits GPR");
            Run(()=>OneEdge());
            Check(Powered.Ticks==4&&!cpu.High&&!F.High,"falling preserves Q");
            Run(()=>OneEdge(true));Run(()=>OneEdge(true));
            Check(Powered.Ticks==3&&C.History.Count==3&&!cpu.High&&F.Gpr(8)!=0x80000000,"reverse both edges");
            Hit(liveBar,"hardware");await Layout();Press("教学门级");CloseSheet();await Layout();
            Check(Powered==null&&C.History.Count==3,"teaching engine takes over");
            Switch(Mode.Cache);C.Seek(5);ChangeView(Area.Cache,4);await Layout();
            Hit(liveBar,"hardware");await Layout();Press("分片网表");await Layout();CloseSheet();
            Run(()=>OneEdge());Run(()=>OneEdge());
            Check(Powered is {Ticks:6,Sockets.Length:5}&&Glass!.D.Hash==Powered.Cache!.Die.Hash,"cache-only drives four RAMs");
            await Save("104-cache-board");
            foreach(var mode in new[]{Mode.Single,Mode.Pipeline}){
                Switch(mode);StartSystem(Asm.SystemDemos[1]);C.Seek(3);Sync();await Layout();
                var full=HasChip;
                Hit(liveBar,"hardware");await Layout();
                Press(full?"整片网表":"分片网表");await Layout();
                Check(Powered?.OneDie==full&&Powered!.Ticks==3,"system clock "+mode);
                Press("回放上电装载");await Layout();Press("下一页");await Layout();
                Hit(SheetPlot("shift-513"),"shift-513");await Layout();CloseSheet();
                C.Schedule(5,new(8,true),2);C.Seek(7);Sync();
                Check(Powered!.Ticks==7&&Powered.Processor!.SerialPulses==2048,"system boot and busy + IRQ");
                HardwarePanel();await Save("105-system-"+mode);CloseSheet();
                OpenMacro(Powered.Processor!.Die.Key);await Layout();
                Check(PresentOnBoard&&Glass!=null&&Glass.S.Signals.SequenceEqual(Powered.Processor.V),"actual physical logic on "+mode);
                if(full)await Save("106-whole-"+mode);
                C.Seek(2);Sync();Check(Powered.Ticks==2,"rewind across IRQ");
                HardwarePanel();await Layout();Press("教学门级");CloseSheet();
                ChangeView(Area.Cpu,2);
            }
        }
        async Task WalkTest(){
            Switch(Mode.Single);
            var demo=Asm.Demos[1];LoadProgram(Asm.Compile(demo.Source),demo.Title);
            C.Seek(3);C.JumpScope(2);ChangeView(Area.Cpu,4);await Layout();
            int tick=C.Cycle;
            Hit(stageStrip,"walk");await Save("80-addu");
            Hit(SheetPlot("walk-stage-4"),"walk-stage-4");await Save("81-writeback");
            Hit(SheetPlot("walk-stage-2"),"walk-stage-2");await Layout();
            void EnterBit(string key){
                var zone=SheetPlot(key).Zones.Single(q=>q.Key==key);
                if(zone.DoubleClick==null)throw new InvalidOperationException("walk click");
                zone.DoubleClick();
            }
            Check(C.Cycle==tick&&C.WriteData==0x80000000,"single-cycle inspection did not commit");
            EnterBit("walk-2-15");await Save("82-addu-c16");
            Check(Glass is {ShowBranch:true,DeviceId:>0,Branch.ToOutput:true} scope&&
                scope.Net>=2&&scope.S.Signals[scope.Net]==1&&scope.S.UnitOf[scope.Cell]>=0&&
                F.Units[scope.S.UnitOf[scope.Cell]].Lane==15&&F.Units[scope.S.UnitOf[scope.Cell]].Kind==Kind.Or,
                "C16 bus bit to actual OR and conducting output");
            var live=Glass!;
            var active=live.DeviceId;
            var node=live.Net;var current=live.V[node];
            var tx=live.Fet!;
            if(CanMeasure("cpu","no14")){
                MeasureAdder();await Save("108-electrodes");
                Press("C16 来源");await Save("109-internal-slice");
                Hit(SheetPlot("slice-bit-14"),"slice-bit-14");await Save("110-generate");
                var voltage=(VoltagePlot)SheetPlot("voltage-G14");
                Check(voltage.Data.Header.Slice!.Mos>1000&&voltage.Rows.Length==8&&voltage.SdfMarkers,"addu slice and SDF by bit");
                Press("脉冲对照");await Layout();Press("抑制 B14");await Save("111-cut");
                var no14=(VoltagePlot)SheetPlot("voltage-G14");
                Check(no14.Reference!=null&&!no14.SdfMarkers&&no14.Data.Header.Slice!.Watch("C16").First-no14.Reference.Header.Slice!.Watch("C16").First>1800,"controlled pulse intervention");
                Press("SS  ");await Layout();Press("差异");await Save("112-short-pulse");
                Check(SheetPlot("voltage-S7") is VoltagePlot gap&&gap.Data.Header.Slice!.Windows==1,"SDF pulse suppressed in analog replay");
                Press("定位版图");await Layout();
                Check(overlay==null&&Glass?.Chip?.Name=="U010081"&&Glass.Mos>=0&&C.Cycle==tick,"accurate observed instance and clock");
                PickChannel(active,true);LockGlass(live,live.Cell,live.Mos,node);live.ShowBranch=true;
            }
            OriginPanel();await Save("107-origin");
            Check(live.Provenance!=null&&live.Provenance!.Device(live.Chip!,live.Mos).Names.Length==1,"selected carry FET has exact Magic origin");
            Press("反查提取名");await Layout();
            Check(live.DeviceId==active&&overlay==null,"reverse Magic statement");
            LockGlass(live,live.Cell,live.Mos,node);live.ShowBranch=true;
            SwitchLab();await Save("87-mos");
            Hit(SheetPlot("trial1"),"trial1");await Save("88-open");
            Check(overlay!=null&&active==live.DeviceId&&live.V[node]==current&&tick==C.Cycle,"isolated channel opening preserves CPU");
            int k=Array.FindIndex(live.Chip!.M.Mos,t=>!t.Conducts(live.Local(live.Chip)));
            Check(k>=0,"off device available");
            Hit(SheetPlot("layout-fet-"+k),"layout-fet-"+k);await Layout();
            Hit(SheetPlot("trial2"),"trial2");Hit(SheetPlot("electrode-G"),"electrode-G");await Save("89-short");
            Check(live.DeviceId==active&&live.Net==node&&C.Cycle==tick&&tx==live.Fet,"isolated forced channel and G do not affect selection");
            CloseSheet();
            WireView();await Save("90-carry-net");
            var seg=SheetPlot("wire-row-1").Zones.Single(a=>a.Key=="wire-row-1");
            seg.DoubleClick!();await Save("91-carry-contact");
            Hit(SheetPlot("wire-end-A"),"wire-end-A");await Layout();
            Check(overlay==null&&live.DeviceId==active&&C.Cycle==tick,"same conducting MOS via diffusion anchor");
            WireView();await Layout();
            Hit(SheetPlot("wire-end-B"),"wire-end-B");await Layout();
            Check(live.Net==node&&live.Fet!=null&&live.Cell>=0&&live.DeviceId!=active&&live.Node==live.Fet.Gate,"reached receiver gate over extracted metal");
            await Save("92-carry-receiver");
            WireView();await Layout();
            Press("寄生参数");await Save("94-carry-rc");
            Check(live.Experiments!.Any(a=>a.Trial.Net==node&&a.Trial.Purpose=="addu.C16"&&a.Trial.Sink==live.Chip!.Name+":"+live.Chip.M.Nodes[live.Node]),"original ngspice samples on receiver pin");
            Press("电阻路径");await Save("95-resistors");
            Press("最大 RC");await Layout();Press("SS  ");await Layout();Press("↓  ");await Layout();
            Press("相邻线网");await Save("96-coupling");
            Press("返回布线");await Layout();Press("在版图上高亮");await Save("97-highlight");
            Check(live.Wire?.Graph.Net==node&&live.Wire!.Path.Length>1&&live.V[node]==current&&C.Cycle==tick,"mask path projection preserves clock");
            WireView();await Layout();Press("定位 B");await Layout();
            Check(live.Wire==null&&live.Node==live.Fet!.Gate&&live.Net==node,"return to gate");
            int fixedNet=Enumerable.Range(2,live.D.Nets.Length-2).First(j=>live.Wired!.Fixed[j]>=0&&live.D.Loads[j].Length>12);
            RcView(live,null,fixedNet);await Layout();Press("固定输入来源");await Save("98-constant-proof");CloseSheet();
            Switch(Mode.Pipeline);LoadProgram(Asm.Compile(demo.Source),demo.Title);C.Seek(3);C.JumpScope(0);ChangeView(Area.Cpu,2);await Layout();
            int origin=C.Cycle;var plan=new InstructionWalk(C,origin);WalkDialog();await Layout();
            Hit(SheetPlot("walk-stage-2"),"walk-stage-2");await Save("83-pipeline");
            int row=Array.FindIndex(plan.Steps[2].Buses,b=>b.Label=="C1…C32");
            Check(row>=0&&C.Cycle==origin&&F.Gpr(8)==0,"future EX shown on independent pipeline");
            EnterBit("walk-"+row+"-15");await Save("84-pipeline-mos");
            Check(C.Cycle==origin+2&&C.Slots[2].Token==origin&&tracked==origin&&
                Glass is {ShowBranch:true,Branch.ToOutput:true} gate&&F.Units[gate.S.UnitOf[gate.Cell]].Lane==15,
                "jump to predicted clock, same pipeline occurrence and actual drive channel");
            tracked=0;
            StartSystem(Asm.SystemDemos[3]);await Layout();
            for(int j=0;j<30&&!C.End&&!C.Held;j++)C.Tick();
            C.JumpScope(3);Sync();WalkDialog();await Save("85-bus");
            Check(C.Held&&overlay!=null,"waiting request preserved during preview");CloseSheet();
            SetProfile(false);Switch(Mode.Cache);C.Seek(7);C.JumpScope(1);ChangeView(Area.Cache,2);await Layout();
            FrameHost.Width=1098;FrameHost.Height=755;WalkDialog();await Save("86-cache");
            Hit(SheetPlot("walk-stage-1"),"walk-stage-1");await Layout();
            EnterBit("walk-0-0");await Layout();Check(Glass is {D.Key:"cache",Net:>=2},"group comparator hits physical cache");
            FrameHost.Width=1596;FrameHost.Height=1010;
        }
        async Task ProbeInspection(string prefix){
            var lens=Glass!;
            var frame=lens.Probe!;
            if(frame==null)throw new InvalidDataException("no "+prefix+" probe");
            int cycle=C.Cycle;
            ToggleFrame();Fit();await Layout();
            Check(lens.Probing&&lens.RingFull?.Outer.Count==frame.Shapes.Length,"complete GDS frame "+prefix);
            var t=frame.Pads.FirstOrDefault(p=>!p.Supply&&lens.V[p.Net]!=lens.Old[p.Net]&&p.Direction=="OUTPUT")??frame.Pads.First(p=>p.Name=="clk");
            Point Pt()=>lens.ToScreen.Transform(new Point(t.Window.X,t.Window.Y));
            Check(InspectPoint(lens,Pt()).Pad==t.Id,"exact window pick "+prefix);
            PickDie(Pt(),false);await Save("75-"+prefix+"-probe");
            Check(lens.Net==t.Net&&lens.SiteId==t.Id&&!following&&lens.RingFull!.HighlightedRoutes>0,"selected physical net on frame");
            WireView();await Save("93-"+prefix+"-pad-path");CloseSheet();
            PickDie(Pt(),true);await Save("76-"+prefix+"-landing");
            RotateView(90);await Layout();
            Check(InspectPoint(lens,Pt()).Pad==t.Id&&lens.RelativeZoom>11,"same actual pad after rotation");
            SetFilms((1u<<16)|(1u<<17));await Layout();
            var v=frame.Shapes.First(q=>q.Site==t.Id&&q.Mask.Layer==17).Mask;
            lens.FrameBox(v.Rect.Expand(6200));await Save("77-"+prefix+"-via");
            var sample=InspectPoint(lens,lens.ToScreen.Transform(new Point(v.Rect.X,v.Rect.Y)));
            Check(sample.Layer==17&&sample.Net==t.Net,"via4 exact hit");
            var pin=lens.Ports!.Terminals.First(p=>p.Net==t.Net);
            OpenTerminal(lens,pin);await Save("78-"+prefix+"-corepin");
            Check(lens.PortFocus==t.Net&&lens.SiteId==0&&lens.Field.Contains(lens.ToScreen.Transform(new Point(pin.Box().X,pin.Box().Y))),"jump to matching internal pin");
            DoSearch(PadLabel(t));await Layout();
            Check(lens.SiteId==t.Id&&C.Cycle==cycle,"pad search preserves exact current cycle");
            ToggleFrame();SetFilms(ChipLab.Silicon.Films.Main);UnlockGlass();following=true;Fit();Sync();await Layout();
        }
        async Task Systems(){
            FrameHost.Width=1596;FrameHost.Height=1010;
            ChangeView(Area.Board);Switch(Mode.Single);await Layout();
            Profiles();await Save("43-profiles");CloseSheet();
            StartSystem(Asm.SystemDemos[1]);await Layout();
            Check(SystemFloor&&C.Extended&&C.Linked,"extended single-cycle profile");
            Check(Asm.CompileSystem(program.LogisimImage).Words.SequenceEqual(program.Words),"64-word IM image round trip");
            IsaProfile();await Save("44-instruction-set");CloseSheet();
            for(int j=0;j<40&&!C.End&&F.Sys("exception")==0;j++)C.Tick();
            Check(F.Sys("exception")==1&&F.Sys("tlb_miss")==1&&F.Sys("vaddr")==0x1204,"load/store translation fault");
            uint fault=F.Sys("issue_pc");
            C.JumpScope(3);Sync();await Save("45-translation");
            Hit(scene,"sys-Exceptions");await Layout();
            Check(selected==F.SystemBus!.Section("Exceptions"),"fault block selectable");
            OneEdge();Sync();await Layout();
            Check(F.Pc==Asm.Refill&&F.Sys("epc")==fault&&F.Sys("exl")==1&&F.Sys("badvaddr")==0x1204,"refill vector");
            OneEdge();Sync();await Save("46-refill");
            for(int j=0;j<32&&!C.Held&&!C.End;j++)C.Tick();
            Sync();await Layout();
            Check(C.Held&&F.Sys("tlb_hit")==1&&F.Sys("bus_accept")==0&&C.Total==0,"waiting translated store");
            Hit(scene,"sys-DTLB");await Save("47-mapped");
            Hit(scene,"entry2");await Save("48-tlb-slot");CloseSheet();
            int y=F.SystemBus["slot2"][35];int gateId=F.Drivers[y];
            var tlb=F.SystemBus.Section("DTLB");GateMap(tlb,gateId);await Save("49-pfn-gate");
            Check(gateFocus==gateId&&F.Units[gateId].Kind==Kind.FlipFlop,"mapped frame first bit is a real FF");
            OpenExtensionSheet(tlb,gateId);await Save("50-system-sheet");
            Check(IsCircuitSheet&&scene.Zones.Any(z=>z.Key=="sheet"+gateId),"Logisim symbol coordinates resolve");
            Hit(scene,"sheet"+gateId);await Layout();RotateView(90);await Layout();
            Check(scene.Zones.Any(z=>z.Key=="sheet"+gateId),"rotated bit probe selectable");
            Hit(scene,"sheet-logic");await Layout();Check(gateFocus==gateId&&!IsCircuitSheet,"sheet to logic neighborhood");
            if(!App.LogicOnly){
                ShowCell(gateId);await Save("51-pfn-physical");
                Check(Glass is {Cell:>=0} a&&a.S.UnitOf[a.Cell]==gateId,"TLB storage linked to physical cells");
                var p=Glass!;EnterMicro(p.Cell);await Layout();
                PickChannel(p.Chip!.FirstDevice,true);await Save("52-pfn-transistor");
                Check(p.DeviceId==p.Chip.FirstDevice,"TLB device address");
                OpenMacro(SourceId,target:gateId);await Layout();
                Check(Glass?.D.Key==SourceId&&Glass.S.UnitOf[Glass.Cell]==gateId,"same FF in core layout");
                if(HasChip){
                    OpenWhole(gateId);await Layout();Check(FullChip&&Glass!.S.UnitOf[Glass.Cell]==gateId,"same FF on monolithic die");
                    Fit();await Save("53-one-die");
                }
            }
            ShowSystem();C.Seek(200);Sync();await Layout();
            Check(C.End&&F.Gpr(2)==42&&F.RamWord(0x304)==42&&C.Total==2&&F.Sys("exl")==0,"retry store and load");
            C.Seek(0);Sync();Check(F.Sys("status")==0xfc01&&F.RamWord(0x304)==0&&C.Total==0,"reset by time travel");
            Switch(Mode.Pipeline);StartSystem(Asm.SystemDemos[0]);await Layout();
            for(int j=0;j<40&&!C.End&&F.Sys("interrupt")==0;j++)C.Tick();
            Check(C.Piped&&F.Sys("interrupt")==1&&F.Sys("winner")==32,"pipelined interrupt pending");
            C.JumpScope(4);Sync();await Save("54-irq");
            OneEdge();Sync();await Layout();
            Check(F.Pc==Asm.Interrupt&&F.Sys("epc")==0x3010,"taken branch saves target PC");
            OneEdge();Sync();await Layout();Hit(scene,"sys-CP0");await Save("55-cp0");
            OpenExtensionSheet(F.SystemBus!.Section("CP0"),F.Drivers[F.SystemBus["epc"][4]]);await Save("56-epc");
            if(!App.LogicOnly){
                ChangeView(Area.Cpu,4);Fit();await Save("57-system-pipeline");
                Check(Glass!.D.Key==(HasChip&&preferChip?"mx5":"pipex"),"pipeline physical variant");
            }
            ShowSystem();C.Seek(250);Sync();
            Check(C.End&&F.Gpr(2)==21&&F.Gpr(3)==22&&F.Sys("ip")==0,"interrupt acknowledgement and data return");
            C.Seek(0);Sync();
            C.Schedule(2,new(0,true),3);C.Schedule(3,new(8,true));C.Schedule(5,new(32,false));
            C.Seek(2);Sync();StimulusPanel();await Save("59-inputs");CloseSheet();
            Check(F.Sys("hw_irq")==8&&F.Sys("bus_busy")==1,"driven external inputs");
            if(!App.LogicOnly){
                LocateInput("hw_irq[3]");await Layout();
                Check(Glass?.Ports!=null&&Glass.PortFocus>=0&&Glass.Net==Glass.PortFocus&&Glass.V[Glass.Net]==1,"external pin selected on physical net");
                var irq=Glass!.Ports!.Terminals.Single(t=>t.Name=="hw_irq[3]");
                var b=irq.Box();
                Check(Glass.Field.Contains(Glass.ToScreen.Transform(new Point(b.X,b.Y))),"GDS pin center in view");
                await Save("60-input-wire");
                TerminalView();await Save("61-terminals");CloseSheet();
                var cpin=Glass.Ports.Terminals.Single(t=>t.Name=="clk");
                OpenTerminal(Glass,cpin);await Layout();
                Check(Glass.Net==cpin.Net&&Glass.D.NetRoutes[cpin.Net].Length>0,"port drill to clock root");
                ShowSystem();
            }
            StartSystem(Asm.SystemDemos[2]);C.Seek(180);Sync();
            Check(F.Gpr(8)==0x80000000&&F.Gpr(16)==0&&F.Gpr(2)==42,"signed vs unsigned addition");
            FrameHost.Width=1140;FrameHost.Height=732;await Save("58-system-narrow");
            SetProfile(false);Check(!C.Extended,"profile switch back");
            FrameHost.Width=1596;FrameHost.Height=1010;
        }
        async Task ReplayTest(){
            var first=C;
            ReplayDialog();await Save("127-dual-retirement");
            Check(previewFaults==0&&replayId==58&&replayPair is {} pair&&C==first&&!C.Extended&&C.History.Count==0&&
                pair[0].Commits[9].Issue.Cycle==10&&pair[1].Commits[9].Issue.Cycle==28,"F8 preview only, matched two timing points");
            ReplayList("replace",2);await Save("128-scenarios");
            ReplayOpen(58);await Layout();
            var timing=SheetPlot("beat.0.10");
            Check(timing.Zones.Count==120,"one hit per real clock");
            Hit(timing,"beat.0.10");await Save("129-tlb-write");
            Check(C.Extended&&!C.Piped&&C.Cycle==10&&F.Sys("issue_ir")==0x42000006&&F.Sys("tlb_set")==1&&F.Sys("tlb_target")==5,"set 1, second way, SC");
            ReplayJump(1,28,true,true,false,!App.LogicOnly);await Layout();
            Check(C.Extended&&C.Piped&&C.Cycle==28&&F.Sys("issue_ir")==0x42000006&&F.Sys("tlb_set")==1&&F.Sys("tlb_target")==5,"set 1, second way, MEM");
            if(!App.LogicOnly){
                Check(quadOpen&&quad is {} q&&q.Main.Cell==q.Main.S.PickOf(F.Drivers[F.SystemBus!["tlb_set"][0]]),"actual DTLB signal at the physical mux");
                await Save("130-dtlb-mux");
            }
            ReplayDialog();Check(replayAt==9,"identify the right issue on reopening");
            ReplayJump(1,28,true,true,false);C.Tick();Sync();
            Check(F.Values[F.SystemBus!["slot5"][39]]==1&&F.Values[F.SystemBus!["slot1"][39]]==1,"both ways populated");
            C.Undo();Sync();
            Check(F.Values[F.SystemBus!["slot5"][39]]==0,"undo insertion");
            ReplayOpen(48);await Layout();Check(Replays[48].Faults.Length==8,"fault group");
            var snap=replayPair![1].Faults[0];
            ReplayJump(1,snap,true,false,false);Check(F.Sys("exception")==1&&F.Sys("fault_code")==12,"jump to Ov prior to commit");
            FrameHost.Width=1080;FrameHost.Height=711;await Layout();ReplayPanel(48,5);await Save("131-small-replay");
            FrameHost.Width=1596;FrameHost.Height=1010;await Layout();CloseSheet();
        }
        try{
            if(App.CarrierOnly){
                Switch(Mode.Single);var lab=Asm.Demos[1];
                LoadProgram(Asm.Compile(lab.Source),lab.Title);C.Seek(2);ChangeView(Area.Cpu,1);
                await Save("162-lga-closed");
                var pack=carrier.Assembly!;var carrierGlass=Glass!;
                Check(carrier.Present&&!carrier.Open&&pack.Pins.Length==216&&carrier.Triangles>120000,"actual CPU LGA assembly");
                ToggleLid();await Save("163-lga-open");
                Hit(scene,"carrier-top");await Save("164-lga-plan");
                var probeRing=pack.Frame;
                var coreInFrame=new System.Windows.Media.Media3D.Point3D(
                     (probeRing.DX+carrierGlass.D.Width*.5-probeRing.Side*.5)/1e6,
                     (probeRing.DY+carrierGlass.D.Height*.5-probeRing.Side*.5)/1e6,.275);
                var projected=carrier.DiePoint(carrier.Project(coreInFrame));
                Check(projected.HasValue&&Math.Abs(projected.Value.X-carrierGlass.D.Width*.5)<.01&&
                    Math.Abs(projected.Value.Y-carrierGlass.D.Height*.5)<.01,"inverse ray from carrier into GDS coordinates");
                var clock=pack.Pins.Single(p=>p.Pad.Name=="clk");
                int id=clock.Id;
                var bondPos=carrier.Project(clock,false);
                Check(carrier.Pick(bondPos,false)==id,"geometry hit on gold bond finger");
                CarrierClick(bondPos,false);await Layout();
                Check(carrier.Selected==id&&Glass!.Net==clock.Pad.Net,"package selection to real net");
                var old=carrierGlass.V[clock.Pad.Net];
                Run(()=>OneEdge());await Layout();
                Check(carrier.Selected==id&&carrierGlass.V[clock.Pad.Net]!=old&&carrierGlass.Old[clock.Pad.Net]==old,
                    "pin and assembly follow physical clock");
                Hit(scene,"carrier-wire");await Save("165-gold-wire");
                var face=carrier.Project(clock,false);
                Check(carrier.Pick(face)==id,"finger picked with orthographic rotation");
                long bytes=System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64;
                Check(bytes<1400L*1024*1024,"no whole-scene zoom bitmap, private "+(bytes>>20)+" MiB");
                CarrierFacts();await Save("166-carrier-map");CloseSheet();
                Hit(scene,"carrier-xray");await Save("167-feedthroughs");
                Hit(scene,"carrier-back");await Save("168-lga-bottom");
                foreach(var pin in pack.Pins.Where(t=>t.Id%11==1)){
                    var place=carrier.Project(pin,true);
                    Check(carrier.Pick(place,false)==pin.Id,"mirrored underside P"+pin.Id);
                }
                var bottomPos=carrier.Project(clock,true);
                CarrierClick(bottomPos,true);await Save("169-pad-binding");
                Check(!carrier.Present&&RealLayer&&Glass!.SiteId==id&&Glass.Net==clock.Pad.Net&&Glass.Probing,"underside to GDS aperture");
                QuadToggle();await Layout();var quartet=quad!;
                Check(quartet.CarrierOn&&quartet.Package.Area.Width>40,"physical LGA in four-layer mode");
                QuadRotate(1,75);await Layout();
                var pinPoint=quartet.Package.Transform.Transform(Printed(pack,clock.Land));
                QuadTap(pinPoint,false);await Save("173-carrier-linked");
                Check(quartet.ActivePad==id&&quartet.Inside.Net==clock.Pad.Net&&quartet.Inside.Cell>=0&&quartet.Inside.Fet is {} clkFet&&
                    quartet.Inside.Chip!.Nets[clkFet.Gate]==clock.Pad.Net,"rotated package selects actual MOS receiver of CLK");
                QuadTap(pinPoint,true);await Layout();
                Check(!quartet.CarrierOn&&quartet.ActivePad==id&&quartet.Outside.RelativeZoom>2,"drill through LGA to die pad");
                QuadOpenTier(1);await Layout();
                Check(carrier.Selected==id&&carrier.Open&&carrier.Mode==CarrierPose.Bond,"pad selection preserved into 3D");
                Switch(Mode.Pipeline);C.Seek(5);ChangeView(Area.Cpu,1);await Layout();
                ToggleLid();await Save("170-pipeline-package");
                Check(carrier.Assembly!.Pins.Length==280&&carrier.Assembly.PinLimitReview,"pipeline package and assembly flag");
                Switch(Mode.Cache);C.Seek(6);ChangeView(Area.Cache,1);await Layout();
                Pose(CarrierPose.Plan);await Save("171-cache-package");
                Check(carrier.Assembly!.Pins.Length==236&&carrier.Assembly.Frame==Glass!.Probe,"LRU package");
                ContactIndex();await Save("172-contacts");CloseSheet();
                Application.Current.Shutdown(0);return;
            }
            if(App.CompareOnly){
                Switch(Mode.Single);
                var testImage=Asm.Compile("ori $t0,$zero,17\nsw $t0,132($zero)\nlw $s1,4($zero)\nlw $s2,132($zero)\nsw $s2,135($zero)\nlw $s3,132($zero)");
                LoadProgram(testImage,"地址别名与写分配");C.Seek(1);Sync();
                CompareCurrent();await Save("153-own-program");Press("按分片网表");await compareJob;await Layout();
                Check(own!.Complete&&own.Spec.Linked&&own.Results[0].Physical!=null&&C.Program==testImage&&C.Cycle==2,"isolated linked board comparison");
                Press("下一条");await Save("154-own-result");
                Press("核对与导出");await Save("155-physical-records");
                Press("返回逐次提交");await Layout();Press("流水线 MEM");await Layout();
                Check(C.Mode==Mode.Pipeline&&C.Program==testImage&&C.Cycle==own.Results[1].Cycles.Commits[1].Issue.Cycle,"seek own store to MEM");
                ReplayDialog();await Layout();Check(replayAt==1,"F8 returns to selected own commit");
                CloseSheet();SetProfile(true);StartSystem(Asm.SystemDemos[1]);
                CompareCurrent();await Layout();Press("按课程电路");await compareJob;await Layout();
                Check(own!.Complete&&own.Results[1].Faults.Length>0,"system own reference TLB refill");
                int g=Array.FindIndex(own.View.Commits,t=>t[1] is 0x42000006 or 0x42000002);
                ReplayPanel(-1,g);await Save("156-self-refill");
                Press("流水线 MEM");await Layout();Check(C.Piped&&C.Extended&&C.Cycle==own.Results[1].Cycles.Commits[g].Issue.Cycle,"system custom commit seek");
                var atPins=Asm.CompileSystem("addiu $t0,$zero,7\naddiu $t1,$t0,3\naddiu $t2,$t1,1\n.kernel\neret");
                LoadProgram(atPins,"同一拍的外部请求");C.Schedule(2,new ExternalPins(1,false));Sync();
                CompareCurrent();await Layout();Press("按课程电路");await compareJob;await Save("157-input-difference");
                Check(own!.Disagreement!=null&&!own.HasOracle&&!own.Complete&&C.Cycle==1,"unsynchronized external IRQ is an explicit difference");
                CloseSheet();SetProfile(false);
                LoadProgram(Asm.Compile("cycle: addiu $t0,$t0,1\nj cycle"),"循环上限");
                CompareCurrent();await Layout();Press("64 条");await Layout();Press("按课程电路");await compareJob;await Save("158-loop-prefix");
                Check(own!.Limited&&!own.Complete&&own.Disagreement==null&&own.View.Commits.Length==64,"no completed claim for loop");
                Press("换实验");await Layout();ReplayOpen(58);await Layout();
                Check(replayId==58&&replayAt==9,"built-in fixtures retained");
                Application.Current.Shutdown(0);return;
            }
            if(App.LocalOnly){
                Switch(Mode.Single);var demo=Asm.Demos[1];
                LoadProgram(Asm.Compile(demo.Source),demo.Title);C.Seek(2);C.EdgeStep();
                OpenMacro("cpu");Sync();await Layout();
                var working=Glass!;var measuredCell=working.D.Chips[working.D.ByName["U000048"]];
                PickChannel(measuredCell.FirstDevice,true);
                int cycle=C.Cycle;long prior=working.S.Epoch;
                LocalDialog();await localJob;await Save("145-ngspice");
                var data=lastTestCapture!;
                var reportFile=File.ReadAllText(Path.Combine(App.Evidence,"cpu.local.json"));
                var result=System.Text.Json.JsonDocument.Parse(reportFile).RootElement.GetProperty("results")[0];
                Check(data.Model.Hash==result.GetProperty("Hash").GetString()&&data.Count==result.GetProperty("Count").GetInt32()
                    &&data.Differences.Count==0&&data.Output.Length==1,"matches independent CLI deck and waveform length");
                Press("测四端电流");await terminalJob;await Save("159-terminal-current");
                Check(lastMeter!.Stable&&lastMeter.Measured.Count>1000&&lastMeter.Baseline==data&&lastMeter.Supply.Max()>1e-5,
                    "physical four-terminal measurements with KCL and independent uninstrumented baseline");
                void MeterHit(string id)=>Hit(SheetPlot(id),id);
                MeterHit("amp-t"+(measuredCell.FirstDevice+1));await Layout();
                Press("电源峰值");MeterHit("amp-peak-1");await Layout();
                Press("接线与误差");await Save("160-terminal-details");
                Press("返回四端电流");await Layout();MeterHit("amp-t"+measuredCell.FirstDevice);await Layout();
                Press("原始电压");await Layout();
                Press("下一只");Press("放大附近");await Save("146-xor");
                Hit(SheetPlot("voltage-G  栅"),"voltage-G  栅");await Save("147-receiver");
                Press("返回电压波形");await Layout();Press("改变条件");await Save("148-corners");
                Press("返回电压波形");await Layout();Press("数字示波器");await Layout();
                Press("局部 ngspice");await localJob;
                Check(lastTestCapture!=data&&lastTestCapture!.Model.Hash==data.Model.Hash&&data.Time.SequenceEqual(lastTestCapture.Time)&&
                    data.Samples.Zip(lastTestCapture.Samples).All(x=>x.First.SequenceEqual(x.Second)),"F6 and F3 same samples and PDK");
                Press("回到器件");await Layout();Check(working.DeviceId==measuredCell.FirstDevice+1,"selected channel from voltage measurement");
                TerminalView();await Save("161-core-terminals");
                var clockRoot=working.Ports!.Terminals.Single(t=>t.Name=="clk");
                OpenTerminal(working,clockRoot);await Layout();
                var portBox=clockRoot.Box();
                Check(working.PortFocus==clockRoot.Net&&working.Net==clockRoot.Net&&working.D.NetRoutes[clockRoot.Net].Length>0&&
                    working.Field.Contains(working.ToScreen.Transform(new Point(portBox.X,portBox.Y))),"original port viewer and CLK focus after ammeter");
                FrameHost.Width=1070;FrameHost.Height=725;await Layout();
                var ff=working.D.Chips[working.D.ByName["U004787"]];
                PickChannel(ff.FirstDevice,true);LocalDialog();await localJob;await Save("149-flop");
                Check(lastTestCapture!.Model.Sequential&&lastTestCapture.Differences.Count==0&&lastTestCapture.Output.Length>0,"trigger D and CLK followed by free Q");
                Check(working.S.Epoch==prior&&cycle==C.Cycle,"ngspice and probes leave the CPU untouched");
                CloseSheet();FrameHost.Width=1596;FrameHost.Height=1010;await Layout();
                SamplingDialog();await Layout();Press("主存实验");await Save("150-sampling");
                Press("重算超界条件");await localJob;await Save("151-race");
                var early=lastTestCapture!;
                Check(early.Model.Cell.Name=="U000586"&&early.Differences.Count>0&&early.Model.Scope.Wave.InputDelayPs==0
                    &&early.Model.Scope.Wave.ReadClock(early.Model.Cell.Index) is {Sampled:0,Expected:1},"early input arrives before local CLK and is captured low");
                CloseSheet();SamplingDialog(0,early.Model.Cell.Index);await Layout();Press("重算标准条件");
                await localJob;await Save("152-interface");
                Check(lastTestCapture!.Model.Driver==early.Model.Driver&&lastTestCapture.Output.Length==1&&lastTestCapture.Differences.Count==0
                     &&lastTestCapture.Model.Scope.Wave.ReadClock(early.Model.Cell.Index) is {Sampled:1,Expected:1},"same flop, SDC-compliant input and correct analog Q");
                Application.Current.Shutdown(0);return;
            }
            async Task TestFlight(){
                C.Seek(3);ChangeView(Area.Cpu);await Layout();VolumeOpen();await Layout();
                var q=quad!;var v=volume!;var cam=v.Camera;
                Hit(scene,"space-volume-all");await Layout();
                cam.Pitch=34;cam.Yaw=-16;
                cam.Span=384000;cam.X=v.M.D.Width*.5;cam.Y=v.M.D.Height*.5;
                scene.InvalidateVisual();await Layout();
                var screen=cam.Center+new Vector(-52,43);
                var before=cam.At(screen,0);
                var state=(C.Cycle,q.Inside.S.Epoch);
                var held=q.Inside.Cell;
                v.Zoom(screen,3,0);
                bool loading=false;double drift=0;int observations=0;
                var watch=System.Diagnostics.Stopwatch.StartNew();
                do{
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    await Task.Delay(12);await Layout();
                    drift=Math.Max(drift,(cam.At(screen,0)-before).Length);
                    loading|=v.Loading!=null;observations++;
                }while((v.Zooming||v.Refining||v.Loading is {IsCompleted:false})&&watch.Elapsed.TotalSeconds<12);
                Check(!v.Zooming&&loading&&!v.Refining&&v.Tier==1,"asynchronous medium masks installed");
                Check(drift<.001&&Math.Abs(cam.Span-384000/Math.Pow(1.295,3))<.01,"anchor invariant to < 0.001 nm");
                Check(q.Inside.Cell==held&&state==(C.Cycle,q.Inside.S.Epoch),"flight preserves selection and clock");
                await Save("253-flight");
                var mid=cam.Window(-v.Process.SubstrateCropNm,v.World.Profile[v.VisibleTop].Top);
                var mask=ChipLab.Silicon.Films.Main&((1u<<12)-1);
                var image=new Projection(500,300,mid.Left,mid.Top,300.0/mid.Height);
                var a=new Lens(v.M.D,image,mask);
                var work=Lens.PrepareSurface(v.M.D,image,mask);
                var b=await Task.Run(work);
                Check(a.Base.SequenceEqual(b.Base),"asynchronous pixels equal direct mask raster");
                File.AppendAllText(report,$"{observations} observations, drift {drift:G3} nm, last frame {v.FrameMs:F2} ms\n");
                Application.Current.Shutdown(0);
            }
            if(App.TestName=="--capture-focus"&&App.TestArgs.Contains("palette")){
                await ReviewPalette(Check,Save,Layout,Press);Application.Current.Shutdown(0);return;
            }
            if(App.TestName=="--capture-focus"&&App.TestArgs.Contains("tutorial")){
                await ReviewTutorial(Check,Save,Layout,Hit,Press);
                Application.Current.Shutdown(0);return;
            }
            if(App.TestName=="--capture-focus"&&App.TestArgs.Contains("continuity")){
                await ReviewContinuity(Check,Save,Layout);
                Application.Current.Shutdown(0);return;
            }
            if(App.TestName=="--capture-focus"&&App.TestArgs.Contains("sampling")){
                if(App.TestArgs.Contains("optics"))await ReviewProcess(Check,Save,Layout);
                else await ReviewStorage(Check,Save,Layout);
                Application.Current.Shutdown(0);return;
            }
            if(App.TestName=="--capture-focus"&&App.TestArgs.Contains("playback")){
                await ReviewPlayback(Check,Save,Layout,Hit,Press);Application.Current.Shutdown(0);return;
            }
            if(App.TestName=="--capture-focus"&&App.TestArgs.Contains("edges")){
                await ReviewEdges(Check,Save,Layout,Hit,Press);Application.Current.Shutdown(0);return;
            }
            if(App.TestName=="--capture-focus"&&App.TestArgs.Contains("study")){
                ReviewTraces(Check);await ReviewCourse(Check,Save,Layout,Hit,Press);Application.Current.Shutdown(0);return;
            }
            if(App.TestName=="--capture-focus"&&App.TestArgs.Contains("traces")){
                ReviewTraces(Check);Application.Current.Shutdown(0);return;
            }
            if(App.TestName=="--capture-focus"){
                await ReviewFocus(Check,Save,Layout,Hit,Press);
                Application.Current.Shutdown(0);return;
            }
            if(App.TestName=="--capture-map"){
                if(App.TestArgs.FirstOrDefault()=="finale")await ReviewFinale(Check,Save,Layout);
                else if(App.TestArgs.FirstOrDefault()=="operands")await ReviewOperands(Check,Save,Layout);
                else if(App.TestArgs.FirstOrDefault()=="pipeline")await ReviewPipeline(Check,Save,Layout,Hit);
                else if(App.TestArgs.FirstOrDefault() is string key)await ReviewExtensionMap(key,Check,Save,Layout,Hit);
                else await CheckCircuitMap(Check,Save,Layout,Hit,Press);
                Application.Current.Shutdown(0);return;
            }
            if(App.TestName=="--capture-flight"){await TestFlight();return;}
            async Task TestPadVolume(){
                var key=App.TestArgs.FirstOrDefault()??"cpu";
                bool system=key is "mx1" or "mx5";
                if(system)SetProfile(true);
                Switch(key=="cache"?Mode.Cache:key is "mx5" or "pipe"?Mode.Pipeline:Mode.Single);
                if(system){await MountBoard(2);CloseSheet();}
                C.Seek(3);ChangeView(key=="cache"?Area.Cache:Area.Cpu);await Layout();VolumeOpen();await Layout();
                var q=quad!;var m=q.Inside;var v=volume!;var cam=v.Camera;
                Check(m.D.Key==key&&m.Probe!=null,"verified wrapper available for "+key);
                var ring=m.Probe!;
                Hit(scene,"space-volume-pads");await Save("250-"+key+"-ring");
                Check(v.Tier==0&&v.Probe==ring&&v.WrapperItems==ring.Shapes.Length&&v.Camera.Extent==ring.Bounds,
                    $"{v.WrapperItems} wrapper prisms in translated GDS coordinates · {ring.Pads.Length} pads");
                var pin=ring.Pads.First(p=>!p.Supply&&p.Net>1);
                Check(VolumeFind(v,"P"+pin.Id),"pad index lookup");
                cam.Pitch=0;cam.Yaw=0;scene.InvalidateVisual();await Layout();
                var xy=cam.Project(pin.Window.X,pin.Window.Y,v.World.Profile[18].Top);
                var hit=v.Hit(xy);
                Check(hit?.Net==pin.Net&&hit?.Site==pin.Id&&hit?.Prism.Layer==18&&q.ActivePad==pin.Id&&
                    m.Net==pin.Net&&m.Cell>=0,"M5 at pad window is on the chosen physical signal");
                await Save("251-"+key+"-window");
                VolumeTap(xy,false);await Layout();
                Check(m.Net==pin.Net&&q.Outside.SiteId==pin.Id,"3D selection highlights same terminal on package");
                int end=m.Cell;Hit(scene,"space-volume-gate");await Layout();
                Check(v.Tier==2&&m.Cell==end&&m.Mos>=0&&v.Probe==ring,"same signal at a terminal of the core");
                await Save("252-"+key+"-terminal");
                Hit(scene,"space-volume-site");await Layout();
                Check(q.ActivePad==pin.Id&&cam.X==pin.Window.X&&cam.Y==pin.Window.Y,"device back to its physical pad");
                var power=ring.Pads.First(p=>p.Supply);
                Check(VolumeFind(v,"P"+power.Id),"supply terminal lookup");await Layout();
                Check(m.Cell<0&&m.Net==power.Net&&!VolumeFind(v,"P0")&&!VolumeFind(v,"P"+(ring.Pads.Length+1)),
                    "supply is not assigned to an invented logic cell");
                Hit(scene,"space-volume-pads");await Layout();
                Check(v.WrapperItems==0&&v.Camera.Extent.Left==0&&v.Camera.Extent.Right==m.D.Width,"core restored");
                Application.Current.Shutdown(0);
            }
            if(App.TestName=="--capture-padring"){await TestPadVolume();return;}
            async Task TestVolume(){
                var demo=Asm.Demos[1];LoadProgram(Asm.Compile(demo.Source),demo.Title);
                C.Seek(3);C.JumpScope(2);ChangeView(Area.Cpu);await Layout();VolumeOpen();await Layout();
                var q=quad!;var m=q.Inside;var v=volume!;var cam=v.Camera;int id=m.DeviceId;
                Check(id>0&&m.Cell==QuadCarry(m,15)&&v.World.Die==m.D,"GDS volume contains the active C16 gate");
                File.AppendAllText(report,v.Hardware+"\n");
                void Repaint()=>scene.InvalidateVisual();
                async Task Locate(double yaw,double pitch){
                    cam.Yaw=yaw;cam.Pitch=pitch;
                    Repaint();await Layout();
                    var b=m.Chip!.DeviceBox(m.Mos);
                    id=m.DeviceId;var pt=cam.Project(b.X,b.Y,v.World.Profile[6].Top);
                    var back=cam.At(pt,v.World.Profile[6].Top);
                    var hit=v.Hit(pt);
                    Check((back-new Point(b.X,b.Y)).Length<.001&&hit is {} info&&info.Cell==m.Cell&&info.Prism.Mos==m.Mos,
                        $"exact visible ID T{id} · yaw {yaw}, pitch {pitch} · hit {hit?.Cell}/{hit?.Prism.Mos}");
                }
                await Locate(-16,41);await Locate(63,48);await Locate(165,34);
                Hit(scene,"space-volume-all");await Save("220-whole");
                Check(v.Tier==0&&v.M.DeviceId==id,"entire die in same reference frame");
                var gate=m.Chip!.DeviceBox(m.Mos);
                double[] spans=[380000,190000,98000,64000,18400,9000,4950];
                foreach(double span in spans){
                    cam.X=gate.X;cam.Y=gate.Y;cam.Span=span;Repaint();await Layout();
                    Check(v.M.DeviceId==id&&cam.At(cam.Center).X==gate.X&&cam.At(cam.Center).Y==gate.Y,
                        $"focus at {span} nm · tier {v.Tier} · {v.Count} instances · {v.FrameMs:0.00} ms");
                    if(span is 64000 or 9000)await Save("221-zoom-"+span);
                }
                Check(VolumeFind(v,"T"+id)&&v.Camera.X==gate.X,"coordinate search");
                var savePose=(cam.Yaw,cam.Pitch,cam.Gain);
                cam.Yaw=cam.Pitch=0;Repaint();await Layout();
                Hit(scene,"space-volume-measure");Hit(scene,"space-volume-plain");await Layout();
                var picked=v.Hit(cam.Project(gate.X,gate.Y,v.World.Profile[6].Top))!.Value;
                var rect=picked.Prism.XY;
                foreach(double f in new[]{.19,.81}){
                    var pt=cam.Project(rect.Left+rect.Width*f,rect.Bottom+.32*rect.Height,picked.Prism.Top);
                    var actual=v.Hit(pt)!.Value;
                    Check(actual.Cell==m.Cell&&actual.Prism.Mos==m.Mos,"ruler lands on same physical gate");
                    v.Mark(pt,actual,true);
                }
                var mark=v.MarkA!.Value;
                Check(mark.XY(v.MarkB!.Value)==rect.Width&&mark.Z==v.World.Profile[6].Top,"corner ruler GDS width "+rect.Width+" nm");
                cam.Yaw=31;cam.Pitch=34;cam.Gain=2;Repaint();await Save("254-ruler");
                Check(mark.XY(v.MarkB!.Value)==rect.Width&&v.Plain,"model-level material palette and invariant planar length");
                Hit(scene,"space-volume-measure");Hit(scene,"space-volume-plain");
                (cam.Yaw,cam.Pitch,cam.Gain)=savePose;
                Hit(scene,"space-volume-cut");await Save("222-channel");
                Check(v.Section==1&&v.Cut==gate.Y&&v.Tier==2,"Y clip through gate");
                Hit(scene,"space-volume-layers");await Layout();Hit(scene,"space-film-6");await Save("223-oxide");
                Check(!ChipLab.Silicon.Films.Show(v.Mask,6)&&ChipLab.Silicon.Films.Show(v.Mask,26),"independent gate oxide layer");
                Hit(scene,"space-film-6");Hit(scene,"space-film-102");await Layout();
                v.Section=0;v.ChangeHeights();await Locate(20,45);
                Hit(scene,"space-volume-more");await Layout();Hit(scene,"space-volume-source");await Save("224-parameters");CloseSheet();
                SetSpace(SpaceMode.Full,4);await Save("225-immersion");
                Check(v.M.DeviceId==id&&v.Camera.Span<3600&&v.Profile==1,"immersive view uses same selected channel");
                ToggleImmersion();await Layout();
                Check(VolumeFind(v,"T197972"),"open C16 device for contact review");await Layout();
                Hit(scene,"space-volume-more");await Layout();Hit(scene,"space-volume-ends");cam.Gain=1;cam.Yaw=cam.Pitch=0;Repaint();await Save("255-terminal-edges");
                Check(new[]{"G","S","D"}.All(role=>scene.Zones.Any(z=>z.Key=="space-junction-"+role)),"three unobscured physical terminals");
                var site=m.Chip!;var map=v.World.Terminals[site.MasterId];
                var common=map.Contacts[m.Mos].First(e=>map.At(site,site.Transform(e.Island),e.Node).Length==2);
                var commonBox=common.Strip(site);var point=cam.Project(commonBox.X,commonBox.Y,0);
                var tile=v.Hit(point)!.Value;
                var peer=v.Connections(tile).Single(e=>e.Mos!=m.Mos);
                Check(v.Connections(tile).Length==2&&peer.Node==common.Node,"one active rectangle, two touching electrodes");
                VolumeTap(point,false);await Save("256-shared-diffusion");
                Press("T"+(site.FirstDevice+peer.Mos)+" ");await Layout();
                Check(m.Cell==site.Index&&m.Mos==peer.Mos,"choose other transistor on the real island");
                Hit(scene,"space-volume-layers");await Layout();
                int implant=tile.Prism.Material==MaterialTag.NPlus?1:2;
                Hit(scene,"space-film-"+implant);await Layout();
                Check(v.Hit(point)?.Prism.Material!=tile.Prism.Material,"hide only the selected implant");
                Hit(scene,"space-film-"+implant);Hit(scene,"space-film-102");await Layout();
                Check(v.Hit(point)?.Prism.Material==tile.Prism.Material,"restore implant");
                Hit(scene,"space-volume-cut");await Save("257-body-contact");
                Hit(scene,"space-volume-more");await Layout();Hit(scene,"space-volume-ends");await Layout();
                Check(VolumeFind(v,"T1"),"first transistor selectable");await Layout();await Locate(4,13);
                Check(VolumeFind(v,"T"+m.D.Report.Transistors),"last transistor selectable");await Layout();
                Check(m.DeviceId==m.D.Report.Transistors&&!VolumeFind(v,"T0")&&!VolumeFind(v,"T"+(m.D.Report.Transistors+1)),"die bounds");
                Application.Current.Shutdown(0);
            }
            if(App.TestName=="--capture-volume"){await TestVolume();return;}
            async Task TestBench(){
                var fixture=new ChipLab.Silicon.LogicBench(new ChipLab.Silicon.Die(Optics.FileName("basics")));
                var evidence=fixture.Verify();
                Check(evidence==(32,32,64),"32 independent input and prior Q vectors, 32 switch solves, 64 clock pulses");
                var c=fixture.Die.Chips[fixture.Cells[2]];
                Check(c.M.Mos.Length==4,$"NAND U000002 T{c.FirstDevice} … T{c.FirstDevice+3}");
                OpenLogicBench();await Layout();
                var plot=SheetPlot("bench-gate");
                await Save("226-nand");Hit(plot,"bench-input-0");Hit(plot,"bench-input-1");await Layout();
                Hit(plot,"bench-gate");await Save("227-nand-low");
                Hit(plot,"bench-clock");Hit(plot,"bench-cut");await Layout();
                Hit(plot,"bench-all");await Save("228-basics");
                Hit(plot,"bench-unit");CloseSheet();OpenLogicBench(8);await Save("229-sum");
                Check(SheetPlot("bench-input-2")!=null,"adder slice available");CloseSheet();
                Application.Current.Shutdown(0);
            }
            if(App.TestName=="--capture-bench"){await TestBench();return;}
            async Task TestSpatial(){
                Switch(Mode.Single);
                var demo=Asm.Demos[1];LoadProgram(Asm.Compile(demo.Source),demo.Title);C.Seek(3);C.JumpScope(2);
                OpenStudy(Area.Cpu);Modules(true);await Layout();
                var m=quad!.Inside;
                var map=quad.Geography!.Map;
                Hit(scene,"quad-region-pick-Alu");await Save("230-region");
                Check(map.ByCell[m.Cell]==ChipLab.Silicon.RegionId.Alu&&m.S.Conducting==map.Stats.Sum(r=>r.On),"ALU in actual placement set and device-on sum equal");
                bool active=quad.Geography.ActiveOnly;Hit(scene,"quad-region-mask");await Layout();
                Check(active!=quad.Geography.ActiveOnly,"trace filter");
                Hit(scene,"quad-region-boundary-0");await Layout();Check(m.Net>=2&&m.Chip!.Nets.Contains(m.Net),"boundary on actual endpoint");
                PickPair(1,2);SetSpace(SpaceMode.Pair,2);await Save("231-crossing");
                Check(quad.Inside.Cell==quad.Outside.Cell&&quad.Main.Cell==m.Cell&&volume?.M==m,"from the placement map to actual 3D instance");
                var link=quad.Geography.Selected!.Value;
                Hit(scene,"quad-region-load");await Layout();Check(m.Cell==link.Sink&&m.Net==link.Net,"receiver terminal");
                Hit(scene,"quad-region-drive");await Layout();Check(m.Cell==link.Driver&&m.Net==link.Net,"physical driver terminal");
                Hit(scene,"quad-region-origin");await Layout();Check(m.Cell==link.Origin,"logic origin through buffers");
                Hit(scene,"quad-region-page-0");await Layout();
                Hit(scene,"quad-region-clear");Hit(scene,"quad-region-pick-RegisterFile");await Layout();
                Check(map.ByCell[m.Cell]==ChipLab.Silicon.RegionId.RegisterFile,"GRF belongs to mapped group");
                Hit(scene,"quad-2-regions");await Layout();Check(!quad.Distribution,"return to datapath");
                Application.Current.Shutdown(0);
            }
            if(App.TestName=="--capture-spatial"){await TestSpatial();return;}
            async Task TestFault(){
                Switch(Mode.Single);var demo=Asm.Demos[1];
                LoadProgram(Asm.Compile(demo.Source),demo.Title);
                C.Seek(3);C.JumpScope(2);ChangeView(Area.Cpu);await Layout();VolumeOpen();await Layout();
                var q=quad!;var m=q.Inside;var cg=m.Chip!;
                int gate=m.Cell;
                var state=cg.State(m.V);int t=-1;
                for(int j=0;j<cg.M.Mos.Length;j++){
                    var x=new SwitchSurvey(cg.M,state,j,ChannelTrial.Open);
                    if(cg.M.Mos[j].Conducts(state)&&(x.Equilibria.Length==0||x.Equilibria.Any(p=>p[cg.M.OutPins[0]]<0))){t=j;break;}
                }
                Check(t>=0,"eligible open channel in C16");QuadChoose(gate,t);await Layout();
                int cycle=C.Cycle;var levels=(byte[])C.F.Values.Clone();
                Hit(scene,"quad-device");
                async Task Ready(){
                    var wait=System.Diagnostics.Stopwatch.StartNew();
                    while(lastFault==null&&wait.Elapsed.TotalSeconds<75)await Task.Delay(45);
                    await Layout();Check(lastFault!=null,"fault chart");
                }
                await Ready();await Save("232-open");
                var first=lastFault!.FirstVisible!;
                Check(first.Digital.State.Data.Unknown==0xFFFF0000&&first.High.State.Data.Bits==0x80000000&&first.Low.State.Data.Bits==0x7FFF0000,"independent C16 arithmetic and affected bit mask");
                Press("逐位追踪");await Save("235-path");
                Hit(SheetPlot("ledger-bit-31"),"ledger-bit-31");await Layout();
                Hit(SheetPlot("ledger-bit-16"),"ledger-bit-16");await Layout();
                Press("在三维版图中跟踪");await Layout();
                Check(guided!=null&&volume?.Tour==guided&&guided.Here.Cell==gate,"branch trace enters selected physical source");
                Hit(scene,"fault-tour-next");await Layout();
                Check(guided?.Index==1&&guided.Here.Net==q.Inside.Net,"change physical hop");
                Hit(scene,"fault-tour-fit");await Layout();await Save("236-route");
                Hit(scene,"fault-tour-back");await Layout();
                Hit(SheetPlot("ledger-clock-2"),"ledger-clock-2");await Save("237-readback");
                Press("返回推演");await Layout();
                Hit(SheetPlot("fault-clock-1"),"fault-clock-1");await Save("233-capture");
                Check(C.Cycle==cycle&&levels.SequenceEqual(C.F.Values),"fault run isolated from user state");
                CloseSheet();QuickWatch();Check(q.Main.Watches.Count==1,"gate watch registered");
                var changes=new List<int>();var device=new DeviceWatch(gate,t,WatchCondition.Terminal);
                q.Main.Watches.Add(device);int j0=0;
                while(!C.End&&j0<16){OneEdge();j0++;if(CheckNetStop())changes.Add(j0);Sync();}
                Check(changes.Count>0,"MOS watch stops on a physical terminal change");
                Check(m.Cell==gate&&m.Mos==t,"watch returns to same MOS");
                q.Main.Watches.Clear();C.Seek(3);C.JumpScope(2);Sync();
                DeviceLab(ChannelTrial.Bridge,FaultExposure.Continuous,4);await Ready();await Save("234-stuck");
                Check(lastFault!.Cycles.Length>1&&lastFault.Cycles.All(x=>x.Applies),"persistent branch");
                CloseSheet();
                Application.Current.Shutdown(0);
            }
            if(App.TestName=="--capture-fault"){await TestFault();return;}
            async Task TestMachine(){
                string key=App.TestArgs.FirstOrDefault()??"mx5";
                bool pipe=key=="mx5",cache=key=="cache";
                Switch(cache?Mode.Cache:pipe?Mode.Pipeline:Mode.Single);
                if(!cache){
                    SetProfile(true);var demo=Asm.Demos[1];LoadProgram(Asm.CompileSystem(demo.Source),demo.Title);
                    Check(HasChip,"one-die index installed");await MountBoard(2);
                }else await MountBoard(1);
                CloseSheet();C.Seek(cache?4:pipe?5:3);C.JumpScope(cache?3:2);
                ChangeView(cache?Area.Cache:Area.Cpu);Sync();QuadToggle();await Layout();
                var q=quad!;var m=q.Inside;var b=Powered!.Placed(key)!.Chip;
                Check(m.D.Key==key&&PresentOnBoard&&m.D.Hash==b.Die.Hash,"four-layer data from powered die "+key);
                Check(m.S.Signals.SequenceEqual(b.V)&&m.S==q.Outside.S,"physical levels shared at each layer");
                await Save("235-"+key+"-grid");
                Modules(true);await Layout();var geo=q.Geography!;var groups=geo.Map.Groups;
                void Choose(RegionId id){
                    geo.Page=ModulePage(id);
                    if(!groups.TryGetValue(id,out var g))throw new InvalidOperationException(id.ToString());
                    geo.Filter=id;QuadChoose(geo.Map.Stats[(int)id].Representative);
                }
                Check(groups.ContainsKey(RegionId.Lru)&&groups.ContainsKey(RegionId.CacheLine),"on-die tag, data and rank logic");
                if(!cache){
                    Choose(RegionId.Tlb);await Layout();Check(m.Cell>=0&&m.DeviceId>0,"Tlb indexed");
                    Choose(RegionId.Cp0);await Layout();Check(m.Cell>=0&&m.DeviceId>0,"CP0 indexed");
                    Choose(RegionId.Bus);await Save("236-"+key+"-bus");
                    for(int j=0;j<4;j++){
                        var id=(RegionId)((int)RegionId.Bank0+j);Choose(id);await Layout();
                        Check(m.DeviceId>0&&geo.Map.ByCell[m.Cell]==id&&groups[id].Registers==8192,"bank "+j+" 8192 Q placements on same die");
                    }
                }
                Choose(RegionId.Lru);await Layout();PickPair(1,2);SetSpace(SpaceMode.Pair,2);await Save("237-"+key+"-lru");
                Check(m.Cell>=0&&m.Mos>=0&&volume!.M==m,"LRU device endpoints");
                int id0=m.DeviceId;int clk=C.Cycle;
                C.Tick();Sync();await Layout();
                Check(m.DeviceId==id0&&m.S.Signals.SequenceEqual(b.V)&&C.Cycle==clk+1,"locked MOS after board step");
                C.Undo();Sync();await Layout();
                Check(C.Cycle==clk&&m.DeviceId==id0&&m.S.Signals.SequenceEqual(b.V),"lock and state recover on undo");
                SetSpace(SpaceMode.Lead,4);await Layout();
                var v=volume!;
                Hit(scene,"space-volume-all");await Save("238-"+key+"-whole");
                Check(v.Tier==0,"full die in common coordinates");
                foreach(int n in new[]{1,m.D.Report.Transistors/2,m.D.Report.Transistors}){
                    Check(VolumeFind(v,"T"+n),"address T"+n);v.Camera.Pitch=0;v.Camera.Yaw=0;
                    scene.InvalidateVisual();await Layout();
                    var box=m.Chip!.DeviceBox(m.Mos);var at=v.Camera.Project(box.X,box.Y,v.World.Profile[6].Top);
                    var h=v.Hit(at);Check(h!=null&&h.Value.Cell==m.Cell&&h.Value.Prism.Mos==m.Mos&&m.DeviceId==n&&v.Tier==2,"visible gate T"+n);
                }
                if(!cache){
                    int j=QuadCarry(m,15);QuadChoose(j);v.Camera.Pitch=42;v.Camera.Yaw=-12;v.Target(m.Cell,m.Mos);
                    q.Diagram=false;PickPair(1,3);SetSpace(SpaceMode.Pair,3);
                    await Save("239-"+key+"-addu");
                    Check(m.Cell==j&&m.DeviceId>0&&m.S==q.Main.S&&m.S==q.Outside.S,"adder gate to live three-dimensional volume");
                    var c=m.Chip!;int pin=c.M.OutPins.Single();var initial=c.State(m.V);
                    var tube=Enumerable.Range(0,c.M.Mos.Length).First(t=>{
                        if(!c.M.Mos[t].Conducts(initial))return false;
                        var test=new SwitchSurvey(c.M,initial,t,ChannelTrial.Open);
                        return test.Equilibria.Length==0||test.Equilibria.Any(row=>row[pin]<0);
                    });
                    QuadChoose(j,tube);DeviceLab();
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    while(lastFault==null&&timer.Elapsed.TotalSeconds<95)await Task.Delay(55);
                    await Layout();Check(lastFault is {Monolithic:true}&&lastFault.Atlas==b.Die.Hash,"fault branch bound to powered monolith");
                    var final=lastFault!.Cycles.Single(r=>r.Reference.State.Write.High&&r.Reference.State.Destination.Bits==16);
                    int here=Array.IndexOf(lastFault.Cycles,final);
                    Press("逐位追踪");await Layout();
                    Hit(SheetPlot("ledger-clock-"+here),"ledger-clock-"+here);await Layout();
                    Hit(SheetPlot("ledger-bit-16"),"ledger-bit-16");await Layout();
                    Press("下一处采样");await Save("238a-"+key+"-across");
                    Press("在三维版图中跟踪");await Layout();
                    Check(guided!=null&&guided.Physical.Length==guided.Steps.Length&&guided.Here.Kind==FaultLinkKind.Sample&&
                        guided.Steps[^1].Cycle==final.Cycle&&guided.Steps[^1].Net==b.Die.Header.Ports["wb_data[16]"],
                        "on-die steps from C16 through state and memory to load writeback");
                    Hit(scene,"fault-tour-fit");await Save("238b-"+key+"-fullroute");
                    GoToFaultStep(guided!.Physical.Length-1);await Save("238c-"+key+"-writeback");
                    Check(m.Net==b.Die.Header.Ports["wb_data[16]"]&&m.Cell==guided.Here.Cell,"true registered load output");
                    Hit(scene,"fault-tour-back");await Layout();CloseSheet();await Layout();
                    Check(m.Mos==tube&&m.Cell==j&&C.Cycle==clk&&m.S.Signals.SequenceEqual(b.V),"source restored and powered die unchanged");
                }
                C.Seek(60);Sync();await Layout();
                Check(C.End&&m.S.Signals.SequenceEqual(b.V),"reference and actual gate executor agree at program end");
                File.AppendAllText(report,$"{key}   GDS {m.D.Report.Gds}   atlas {m.D.Hash}   {m.D.Report.Transistors} MOS    {Powered.Comparisons} comparisons\n");
                Application.Current.Shutdown(0);
            }
            if(App.TestName=="--capture-machine"){await TestMachine();return;}
            if(App.TestName=="--capture-notch"){
                Demos();await Layout();Press("M3 凹口");await Layout();
                var proof=NotchProof.Load(Path.Combine(App.Data,"Silicon"));
                Check(proof.Before.DistanceNm==185&&proof.After.DistanceNm==355,"same branch gap 185 → 355 nm, metal3");
                await Save("247-met3");
                Press("叠加另一版");await Save("248-met3-compare");
                if(App.TestArgs.Contains("physical")){
                    Press("定位三维 M3");await Layout();
                    var v=volume!;var m=v.M;
                    Check(m.D.Report.Gds==proof.Gds&&m.D.Nets[m.Net]==proof.Signal&&v.VisibleTop==14,"same M3 and GDS in space");
                    v.Camera.Pitch=0;scene.InvalidateVisual();await Layout();
                    var notchSample=v.Camera.Project(proof.After.X,proof.After.Low-120,v.World.Profile[14].Top);
                    Check(v.Hit(notchSample) is {} found&&found.Prism.Layer==14&&found.Net==m.Net,"physical copper belongs to EXL");
                    await Save("249-met3-space");
                }
                Application.Current.Shutdown(0);return;
            }
            async Task TestCourse(){
                var anchor=C;var initial=C.History.Count;
                Demos();await Layout();Press("课程实验");await Layout();
                var lab=courseDesk!;
                Check(lab.Topic.Id=="loaduse"&&lab.Run.Circuit!.Machine==Mode.Pipeline&&lab.Run.Answer==1,"Load-use at entry");
                await Save("240-course");
                lab.Find.Text="05-2/89";Check(lab.Topic.Id=="branchhazard","page search resolves a range");
                lab.Filter("05-2",89);await Layout();
                Check(lab.Topic.Id=="branchhazard"&&lab.Run.Answer==2,"classroom pipeline p89");
                await Save("241-stall");
                lab.OpenHardware();await Layout();var child=hardwarePreview!;
                Check(child.C.Mode==Mode.Pipeline&&child.C.History.Count==lab.Cursor&&child.C.Stall&&child.quadOpen,"same cycle in child with four views");
                child.FrameHost.Close();await Layout();
                Check(C==anchor&&C.History.Count==initial&&courseDesk==lab,"parent study state unchanged");
                lab.MoveInput(1,1);Check(lab.Run.Answer==1,"independent instruction fills one stall");
                lab.Mask(true);lab.Answer!.Text="0b1";lab.Judge(false);
                Check(lab.Verdict!.Text.StartsWith("正确")&&lab.Trace==null,"concealed solution, binary response");
                await Save("242-challenge");lab.Mask(false);
                lab.Filter("",0);lab.Find.Text="LRU";await Layout();
                lab.Go(lessons.Value.Topics.Single(t=>t.Id=="rank"));
                lab.Set(5);await Save("243-rank");
                lab.OpenHardware();await Layout();child=hardwarePreview!;
                Check(child.C.Isolated&&child.C.Requests.Count==6&&child.C.History.Count==5&&child.C.Total==5&&child.C.Hits==1,"cache state aligned before victim access");
                child.FrameHost.Close();await Layout();
                lab.Filter("03",103);Check(lab.Nav.Children.Count==2,"contents not counted as an exercise");
                lab.Filter("P2",15);Check(lab.Topic.Id=="nonblocking"&&lab.Run.Answer==12,"Icarus independent trace");
                lab.MoveInput(2,-1);Check(lab.Run.Answer==7,"blocking assignment trace");
                await Save("244-verilog");
                lab.Go(lessons.Value.Topics.Single(t=>t.Id=="tlb"),true);
                lab.Set(6);await Save("245-tlb");
                lab.OpenHardware();await Layout();child=hardwarePreview!;
                Check(child.C.Extended&&!child.C.Piped&&child.C.History.Count==6&&child.C.History[5].SystemEvent is {Exception:true,Code:3},"MMU exercise enters precise refill");
                child.FrameHost.Close();await Layout();
                lab.Go(lessons.Value.Topics.Single(t=>t.Id=="floatbits"),true);
                FrameHost.Width=1090;FrameHost.Height=710;await Layout();await Save("246-small");
                Check(lab.Pane.ActualWidth>975&&lab.Trace!.ActualWidth>600,"compact layout");
                Hit(lab.BitsView!,"lesson.bit.31");await Layout();
                Check(lab.Run.Values[0]==1&&lab.Run.Rows.Last().Result=="-178.125","IEEE sign changes numeric value");
                lab.Go(lessons.Value.Topics.Single(t=>t.Id=="rtype"),true);await Layout();
                Hit(lab.BitsView!,"lesson.bit.15");await Layout();
                Check(lab.Run.Circuit!.Image.Words[0]==0x012ac021&&lab.Run.Values[2]==24,"instruction roundtrip through a single rd bit");
                lab.Go(lessons.Value.Topics.Single(t=>t.Id=="addressflow"),true);await Layout();
                Hit(lab.BitsView!,"lesson.bit.5");await Layout();
                Check(lab.Run.Answer==2&&lab.Run.Values[0]==0x1224,"DTLB and Cache address split");
                CloseSheet();
                Application.Current.Shutdown(0);
            }
            if(App.TestName=="--capture-course"){await TestCourse();return;}
            async Task TestStudySpace(){
                Switch(Mode.Single);var demo=Asm.Demos[1];
                LoadProgram(Asm.Compile(demo.Source),demo.Title);C.Seek(3);C.JumpScope(2);
                OpenStudy(Area.Cpu);await Save("213-stack");
                var q=quad!;var m=q.Inside;
                long cycle=C.Cycle;int device=m.DeviceId;
                bool Same()=>m.S==q.Main.S&&q.Outside.S==m.S&&q.Outside.Cell==m.Cell&&q.Outside.Mos==m.Mos&&m.DeviceId==device&&C.Cycle==cycle;
                Check(space==SpaceMode.Stack&&Enumerable.Range(1,4).All(k=>stackPose[k].HasInverse)&&Same(),"one physical state, four 3D planes");
                Hit(scene,"space-plate-4");await Save("214-lead");
                Check(lead==4&&space==SpaceMode.Lead&&boxes[4].Width>boxes[1].Width*3&&Same(),"lead and three live thumbnails");
                Hit(scene,"space-thumb-3");await Save("215-swap");
                Check(lead==3&&Same(),"swap cameras without changing selected transistor");
                Hit(scene,"space-mode-2");await Layout();if(quad!.Diagram){Hit(scene,"quad-3-link");await Layout();}Hit(scene,"quad-gate");await Save("216-dual");
                Check(leftPair==3&&rightPair==4&&Same(),"gate and transistor comparison");
                Hit(scene,"space-pair-3");await Layout();Hit(scene,"space-select-1");await Layout();
                Check(leftPair==1&&rightPair==4&&Same(),"pair selector");
                PickPair(1,3);SetSpace(SpaceMode.Lead,4);await Layout();
                var r=q.Frames[4];StudyClick(new Point(r.Left+20,r.Top+20),true,null);await Save("217-full");
                Check(immersive&&body.ColumnDefinitions[0].ActualWidth==0&&Same(),"immersive mode and active state");
                Hit(scene,"space-full-11");await Layout();
                Check(!immersive&&space==SpaceMode.Lead&&lead==4&&Same(),"restore previous geometry");
                SetSpace(SpaceMode.Grid);await Save("218-grid");
                SetSpace(SpaceMode.Lead,2);Run(()=>Forward(true));await Layout();
                Check(C.Cycle>cycle&&m.S==q.Outside.S&&q.Outside.Cell==m.Cell&&q.Revision==m.S.Epoch,"one clock for all four cameras");
                Switch(Mode.Pipeline);await Layout();Check(quad!.Inside.D.Key=="pipe"&&space==SpaceMode.Lead,"pipeline preserves layout");
                Switch(Mode.Cache);FrameHost.Width=1090;FrameHost.Height=735;await Save("219-compact");
                Check(quad!.Inside.D.Key=="cache"&&space==SpaceMode.Lead&&lead==2,"standalone LRU in compact lead layout");
                Application.Current.Shutdown(0);return;
            }
            if(App.TestName=="--capture-space"){await TestStudySpace();return;}
            if(App.AntennaOnly){
                JumpDialog("mx1");await Save("209-jumper");
                Press("流水线  ·  net34829");await Save("210-loads");
                Check(antennaSelected=="net34829"&&!antennaDelta&&antennaLayer<0,"pin-specific report");
                Press("M1");Press("只看变化");await Save("211-gap");
                Check(antennaDelta&&antennaLayer==1,"M1 difference");
                Press("V1");await Save("212-contacts");
                if(File.Exists(ArtifactFile("mx5","jumper-check.json"))&&File.Exists(Optics.FileName("mx5"))){
                    Press("只看变化");await Layout();Hit(SheetPlot("jumper-via-1"),"jumper-via-1");await Save("213-via");
                    Check(Glass is {} current&&current.Net>=0&&current.D.Nets[current.Net]=="net34829"&&current.D.Key=="mx5","physical V1");
                    JumpDialog();await Layout();Press("查看栅极");await Save("214-gate");
                    Check(Glass is {Mos:>=0} m0&&m0.D.Chips[m0.Cell].Name=="fanout34825","correct load gate");
                    JumpDialog("mx5",2);await Layout();Press("追到驱动端");await Save("215-electrodes");
                    Check(Glass is {Wire:{} path0}&&path0.Graph.Name=="net41680"&&path0.Finish.Side=='G'&&path0.Finish.Title(path0.Graph.Die).StartsWith("wire41679.A "),"source/drain to gate");
                }
                if(File.Exists(ArtifactFile("mx1","jumper-check.json"))&&File.Exists(Optics.FileName("mx1"))){
                    JumpDialog("mx1");await Layout();Press("查看栅极");await Save("216-jumper-single");
                    Check(!C.Piped&&Glass is {Mos:>=0} m1&&m1.D.Chips[m1.Cell].Name=="U036645","single receiver");
                }
                Application.Current.Shutdown(0);return;
            }
            if(App.PropertiesOnly){
                int designs=0,claims=0,models=0,values=0;
                foreach(var (k,_) in Builds){
                    if(!File.Exists(ArtifactFile(k,"validation.json"))||!File.ReadAllText(ArtifactFile(k,"validation.json")).Contains("\"properties\""))continue;
                    var book=ChipLab.Silicon.PropertyBook.Load(App.Evidence,k);
                    var card=ReadBuild(k)!;designs++;claims+=book.passed;models+=book.witnesses;
                    foreach(var g in book.groups){
                        var sv=card.files.Single(x=>x.relative.EndsWith("/contracts/"+g.test+"/harness.sv")).Locate()!;
                        var log=card.files.Single(x=>x.relative.EndsWith("/contracts/"+g.test+"/run.log")).Locate()!;
                        foreach(var assertion in g.All){
                            _=ChipLab.Silicon.PropertyBook.Extract(sv,g,assertion,false);
                            _=ChipLab.Silicon.PropertyBook.Extract(log,g,assertion,true);
                            if(assertion.signals!=null){
                                _=PropertyHint(assertion);
                                foreach(var pin in assertion.signals){
                                    if(pin.Formatted.Replace(" ","")!=pin.bits||pin.Signed<-(1L<<(pin.width-1))||pin.Signed>=(1L<<(pin.width-1)))
                                        throw new InvalidDataException(assertion.id+" bit order");
                                    values++;
                                }
                            }
                        }
                    }
                }
                Check(designs>=4&&claims>0&&models>0&&values>0,$"{designs} property packages, {claims} claims, {models} models, {values} bit vectors");
                PropertiesDialog("basics");await Save("199-property");
                Press("丢掉输入进位");await Layout();Press("信号 cout");await Save("200-carry-counterexample");
                Check(propSignal=="cout"&&propSelected=="mutant_ignore_cin","carry example");
                Press("检查电路  L");await Save("201-harness");Check(propSource==1,"actual premise");
                Press("求解日志  L");await Save("202-solver");Check(propSource==2,"solver evidence");
                if(designs>=8){
                    Press("CPU");await Layout();Press("J 跨越");await Layout();Press("信号 ir");await Save("203-boundary");
                    Check(propSignal=="ir"&&propSelected=="wrong_high","course region");
                    Press("CACHE");await Layout();Press("淘汰最近");await Layout();Press("信号 rank_state");await Save("204-ranks");
                    Check(propSignal=="rank_state"&&propSelected=="mutant_mru","set rank vector");
                    Press("BANK");await Layout();Press("存储体编号偏一");await Save("205-bank-router");
                    Check(propSelected=="mutant_lane_shift","second SAT group");
                    FrameHost.Width=1050;FrameHost.Height=740;await Layout();PropertiesDialog("pipe","wrong_path");await Save("206-flush-small");
                }
                if(designs==12){
                    Check(claims==79&&models==47,"all contracts");
                    FrameHost.Width=1600;FrameHost.Height=998;await Layout();
                    PropertiesDialog("mx5","bad_banks");await Save("207-banks");
                    Press("PIPEX");await Layout();Press("老指令中断");await Save("208-older-irq");
                }
                Application.Current.Shutdown(0);return;
            }
            if(App.EpcOnly){
                Switch(Mode.Single);var initialPhase=C.Cycle;var initialCode=C.Program;
                EpcTrial("pipex");await epcLoad;await Save("193-pipeline-return");
                Check(epcCurrent?.Pipelined==true&&epcCurrent.Samples[0][3].Cycle==11,"pipeline retire point");
                Press("外部 IP7 · 提交 4");await Layout();Hit(SheetPlot("epc-row-4"),"epc-row-4");await Layout();
                Check(epcCommit==4&&epcScenario==3&&C.Cycle==initialPhase&&C.Program==initialCode,"independent board");
                if(File.Exists(Path.Combine(App.Evidence,"corex.exception.json"))){
                    Press("单周期核");await epcLoad;await Layout();Press("中断沿");await Save("194-interrupt-eco");
                    Check(epcCurrent?.Paths.Length==2&&epcCurrent.Inverter!.M.Mos[epcMos].P&&!epcDelta,"two receiver electrodes");
                    Press("比较改线");await Layout();Press("接收端");await Save("195-eco-change");
                    Press("下一通孔");await Save("196-eco-via");Check(epcDelta&&epcLayer>0,"GDS via");
                    Press("载入并定位晶体管");await Save("197-exl-electrode");
                    Check(Glass!.DeviceId==epcCurrent!.Inverter!.FirstDevice+epcMos&&C.F.Sys("interrupt")==1,"physical IP7 at retirement");
                    C.EdgeStep();Check(C.F.Sys("epc")==0x3010,"saved EPC");C.ReverseEdge();Sync();
                    if(File.Exists(Path.Combine(App.Evidence,"mx1.exception.json"))){
                        EpcTrial("mx1");await epcLoad;await Save("198-soc-interrupt");
                        Press("载入并沿线追踪");await Save("199-mx1-wire");
                        Check(Glass!.Wire!=null&&Glass.D.Key=="mx1"&&Glass.Wire.Finish.Side=='G',"package to transistor trace");
                    }
                }
                EpcTrial("pipex",3,3);await epcLoad;await Layout();Press("载入并定位系统视图");await Layout();
                Check(C.F.Sys("wb_pc")==0x300c&&C.F.Sys("interrupt")==1&&C.Piped,"pipeline external pin");
                Application.Current.Shutdown(0);return;
            }
            if(App.StaOnly){
                Switch(Mode.Single);OpenMacro("cpu");C.Seek(2);Sync();await Layout();int staticCycle=C.Cycle;
                StaticExplorer(0);await staScene;await Save("186-static");
                Check(staSelection is {Category:"carry",Late:true}&&staLink!.A.Node=="U010124/X"&&staLink.Walk.Finish.Side=='G',"critical carry trace");
                Press("放大互连");await Save("187-static-segment");Press("上一段");await Layout();
                Press("裕量怎么算");await Save("188-equation");Press("试短周期");await Save("189-negative");
                Check(staTrial<0&&staticCycle==C.Cycle,"what-if is isolated");
                Press("返回静态路径");await staScene;await Layout();Press("内部 · 保持");await Layout();
                Press("裕量怎么算");await Layout();Press("试短周期");await Layout();
                Check(staTrial==staSelection!.Slack&&staTrial>0,"same edge hold");
                Press("返回静态路径");await staScene;await Layout();Press("复位 · 恢复");await Layout();
                Press("SS / max");await Layout();Check(staSelection!.Category=="reset"&&staCorner==8,"slow reset");
                Press("捕获时钟  "+staSelection.Capture.Length/2);await Save("190-recovery");
                Check(staArm==2,"capture clock branch");
                Press("定位电极");await Layout();Check(Glass!.Fet!=null&&staticCycle==C.Cycle,"STA to CLK gate");
                OpenMacro("adder");StaticExplorer();await staScene;await Layout();Press("裕量怎么算");await Save("191-virtual");
                CloseSheet();Switch(Mode.Cache);OpenMacro("cache");StaticExplorer();await staScene;await Layout();
                Press("全组 · 建立");await Save("192-cache-static");Press("沿导体追踪");await Layout();
                Check(Glass!.Wire!=null,"timing to conductor");
                Application.Current.Shutdown(0);return;
            }
            if(App.TreeOnly){
                Switch(Mode.Single);OpenMacro("cpu");C.Seek(2);Sync();await Layout();
                int old=C.Cycle;
                ClockExplorer();await clockScene;await Save("180-tree");
                var leaf=Glass!.D.Chips[treeCell];
                Check(leaf.M.Sequential&&treeRise&&treeCount==Glass.D.Storage.Length,"all clock-tree receivers reached");
                int done=treePs;Press("上一事件");await Layout();
                Check(treePs<done&&treeCount<Glass.D.Storage.Length,"prior clock event");
                Press("最早到达");await Layout();Press("对照两端");await Save("181-clock-compare");
                Press("查看 B 的路径");await clockScene;await Layout();
                Press("看下降沿");await clockScene;await Layout();Check(!treeRise,"independent falling-edge tree");
                var pathTable=SheetPlot("clk-part-0");Hit(pathTable,"clk-part-2");await Save("182-fall");
                Check(treeEdge==2&&C.Cycle==old,"clock tree does not change processor state");
                Press("放大这段");await Task.Delay(280);await Save("183-clock-branch");
                Press("定位接收管");await Save("184-clk-gate");
                Check(Glass.Fet!=null&&Glass.Chip!.PinNet(Glass.Fet.Gate)>1,"jump to input gate of selected clock buffer");
                ClockExplorer();await clockScene;await Layout();
                Press("沿导体追踪");await Save("185-cts-mask");
                Check(Glass.Wire!=null&&Glass.Wire.Finish.Side=='G',"mask path to CLK receiver");
                Application.Current.Shutdown(0);return;
            }
            if(App.ReachOnly){
                SetProfile(true);Switch(Mode.Single);OpenMacro("corex");C.Seek(3);Sync();await Layout();
                var b=ExposureFor(Glass!.D);var reach=GetReach(ReadStatic(b))!;
                int id=reach.Example;var w=reach.Data.Hits[id];
                int prior=C.Cycle,expected=w.Cycle*2-(w.High?1:0);
                PickChannel(id,true);ActivationDialog();await liveJob;await Save("174-reach-record");
                Press("复位实验");await Save("175-reach-menu");
                Press("打开 T");await reachTask;await Save("176-reach-wave");
                Check(shownReach==expected&&reachDevice==id&&expected>30000,"real late threshold hit at expected edge");
                Press("上一沿");await Layout();Check(shownReach==expected-1,"preceding edge");
                Press("下一沿");await Layout();Check(shownReach==expected,"advance back to MOS hit");
                Press("机器码与引脚");await Save("177-reach-code");
                Press("返回波形");await reachTask;await Layout();Press("静态赋值");await Layout();
                Press("从复位回放");await reachTask;await Layout();
                Check(shownReach==expected&&C.Cycle==prior&&Glass.DeviceId==id,"cold experiment does not modify board state");
                CloseSheet();int fixedId=reach.Proof.Excluded[0];PickChannel(fixedId,true);ActivationDialog();await liveJob;await Layout();
                Press("静态约束");await Layout();Press("查看归纳依据");await Save("178-reset-proof");
                CloseSheet();SetProfile(false);Switch(Mode.Pipeline);OpenMacro("pipe");await Layout();
                var baseBook=ExposureFor(Glass!.D);
                var baseReview=GetReach(ReadStatic(baseBook))!;
                int raw=baseReview.Data.Hits.Values.First(q=>baseReview.Data.Meta.Trials[q.Trial].Name.Contains("bit 30")).Device;
                PickChannel(raw,true);ActivationDialog();await liveJob;await Layout();
                Press("相反状态");await reachTask;await Save("179-raw-ir");
                Check(reachDevice==raw&&shownReach>=0&&Glass.DeviceId==raw,"raw bit 30 pin bench with physical pipeline");
                Application.Current.Shutdown(0);return;
            }
            if(App.LiveOnly){
                Switch(Mode.Single);OpenMacro("cpu");C.Seek(3);Sync();await Layout();
                int counter=C.Cycle;var oldImage=C.Program;
                PickChannel(197977,true);ActivationDialog();await liveJob;await Layout();
                Check(liveVerified&&C.Cycle==counter&&C.Program==oldImage,"T197977 preview without editing the running CPU");
                await Save("137-live");
                Press("相反状态");await liveJob;await Layout();
                Check(liveVerified&&C.Cycle==counter,"opposite stable conduction replay");
                Press("载入并定位");await Layout();Press("确认载入");await Layout();
                Check(RealLayer&&Glass?.DeviceId==197977,"jump to circuit vector at the exact site");
                var sat=new ChipLab.Silicon.GateCut(ExposureFor(Glass!.D),App.Evidence);
                int example=sat.Outcomes.First(e=>!e.Value.Impossible).Key;
                PickChannel(example,true);ActivationDialog();await liveJob;await Layout();
                Press("静态约束");await Save("142-static");Press("检查输入和已存 Q");await Save("143-static-q");
                Press("返回静态约束");await Layout();Press("排除示例");await Save("144-unsat");
                Check(C.Cycle>0&&Glass.DeviceId==example,"static examples do not change physical selection");
                OpenMacro("adder");await Layout();
                var a=Glass!;var entry=a.D.Chips[a.D.ByName["input65"]];
                PickChannel(entry.FirstDevice,true);ActivationDialog();await liveJob;await Layout();
                Press("相反状态");await liveJob;await Save("138-independent");
                Check(liveVerified&&Glass?.DeviceId==entry.FirstDevice,"cin independently driven without changing CPU");
                CloseSheet();Switch(Mode.Cache);OpenMacro("cache");await Layout();
                var sheet=Glass!;var useful=sheet.D.Chips.First(x=>x.M.Name=="mux2_1");
                PickChannel(useful.FirstDevice,true);ActivationDialog();await liveJob;
                await Save("139-cache-replay");Check(liveVerified,"independent cache record");
                CloseSheet();SetProfile(true);Switch(Mode.Single);OpenMacro("corex");await Layout();
                ShowSlice(Glass!,"tt",15,0,"",0);await Layout();Press("差异");await Save("140-gap");
                var sig=ReadSlice(Glass!.D,"tt").Header.Slice!.Outputs.Values.Single(q=>q.Instance=="U011139");
                Check(CandidatePulse(sig) is {Analog:true} pulse&&Math.Abs(pulse.End-pulse.Start-76.83)<.1,"76.83 ps pulse precedes final digital event");
                CloseSheet();FrameHost.Width=1080;FrameHost.Height=730;OpenMacro("corex");await Layout();
                var gapCell=Glass!.D.Chips[Glass.D.ByName[sig.Instance]];
                PickChannel(gapCell.FirstDevice,true);ActivationDialog();await liveJob;await Save("141-live-small");
                Check(liveVerified,"system stable replay");
                Application.Current.Shutdown(0);return;
            }
            if(App.FilesOnly){
                BuildsDialog();await Save("132-dies");
                Press("cpu  ");await Save("133-artifacts");
                Press("查看核对范围");await Save("134-scope");Press("返回芯片档案");await Layout();Press("进入显微镜");await Layout();
                Check(RealLayer&&Glass?.D.Key=="cpu","catalog CPU opens exact physical geometry");
                BuildsDialog();await Layout();Press("cache  ");await Layout();Press("进入显微镜");await Layout();
                Check(C.Isolated&&RealLayer&&Glass?.D.Key=="cache","catalog independent cache");
                FrameHost.Width=1030;FrameHost.Height=725;await Layout();BuildsDialog();await Layout();Press("adder  ");await Save("135-adder-small");
                Press("进入显微镜");await Layout();Check(RealLayer&&Glass?.D.Key=="adder","catalog non-system cutout");
                int total=0;
                foreach(var item in Builds){
                    var card=ReadBuild(item.Id);
                    if(card==null)continue;
                    Check(AuditHash(Optics.FileName(item.Id))==card.atlas,"geometry SHA "+item.Id);
                    foreach(var file in card.files){
                        var full=file.Locate();
                        if(full==null||!file.Same(full))throw new InvalidDataException("Missing or stale "+file.relative);
                        total++;
                    }
                }
                Check(total>150,"workspace catalogue files SHA "+total);
                Application.Current.Shutdown(0);return;
            }
            if(App.ReplayOnly){
                await ReplayTest();File.AppendAllText(report,"PASS  dual retirement\n");Application.Current.Shutdown(0);return;
            }
            if(App.QuadOnly){
                await QuadTest();File.AppendAllText(report,"PASS  linked views\n");Application.Current.Shutdown(0);return;
            }
            if(App.ClockOnly){
                await HardwareTest();File.AppendAllText(report,"PASS  native hardware clock\n");Application.Current.Shutdown(0);return;
            }
            if(App.WalkOnly){
                await WalkTest();File.AppendAllText(report,"PASS  instruction walk\n");Application.Current.Shutdown(0);return;
            }
            if(App.ProbeOnly){
                Switch(Mode.Cache);C.Seek(7);ChangeView(Area.Cache,4);await Layout();await ProbeInspection("cache");
                ChangeView(Area.Cache);await Save("79-stack");
                foreach(var mode in new[]{Mode.Single,Mode.Pipeline}){
                    Switch(mode);C.Seek(4);ChangeView(Area.Cpu,4);await Layout();
                    if(Glass?.Probe!=null)await ProbeInspection(C.Piped?"pipe":"cpu");
                }
                Application.Current.Shutdown(0);return;
            }
            if(App.SystemOnly){
                await Systems();File.AppendAllText(report,"PASS  system interaction\n");Application.Current.Shutdown(0);return;
            }
            if(HasTrace("basics")){
                int tick=C.Cycle;
                var bench=ShowVoltage("basics")!;await Save("69-basics-pex");
                bench.Preset(1);bench.Select(bench.Trace.Die.Chips[bench.Trace.Die.ByName["U000011"]],0,1);await Save("70-async-pex");
                Check(bench.Trace.Value(bench.Trace.Port("q"),bench.Trace.At(201000))>1.44&&bench.Trace.Value(bench.Trace.Port("q"),bench.Trace.At(205000))<.36,"DFF async reset in actual PEX archive");
                bench.Select(bench.Trace.Die.Chips[bench.Trace.Die.ByName["U000004"]],0,2);
                bench.Plot.Span(158000,212000);await Save("71-mos-pex");
                Check(bench.Plot.Rows.Length==4&&bench.Plot.Rows[0].Name.StartsWith("G")&&C.Cycle==tick,"MOS waveform independent from program");
                CloseSheet();
            }
            if(HasTrace("adder")){
                var bench=ShowVoltage("adder")!;await Save("72-adder-pex");
                Hit(bench.Plot,"voltage-C24");await Layout();
                Check(bench.Chip.Name==bench.Trace.Header.Summary.Edges[0].Carry[23].Instance,"PEX waveform selects physical carry gate");
                bench.Preset(1);bench.Select(bench.Chip,1,2);await Save("73-full-pex");
                Check(bench.Plot.Rows[2].Channel==bench.Trace.PointOf(bench.Chip,bench.Chip.M.Mos[1].Source),"SPICE waveform matches PDK S electrode");
                CloseSheet();
            }
            await Save("01-board");
            var probe=board.Pick(board.Project(-3.73,.95,0));Check(probe.StartsWith("LID")||probe.StartsWith("CPU"),"CPU geometry hit: "+probe);
            EmptyTap(board.Project(-3.73,.95,0),false);
            await Save("02-cpu-stack");
            for(int k=1;k<=4;k++)Check(SliceAt(sliceMatrices[k].Transform(new Point(300,212)))==k,"CPU slice "+k);
            Hit(scene,"slice-1");ToggleLid();await Save("03-lid");
            Hit(layerRail,"layer2");await Layout();Hit(stageStrip,"stage2");await Save("04-single");
            var alu=F.Cpu.Sub("ALU");
            Hit(scene,"block"+alu.Id);await Layout();Check(selected==alu&&!following,"functional area picked");
            Enter(alu.Child!);await Save("05-alu");
            var add=alu.Child!.Parts.First(p=>p.Name=="Adder");
            var q=BoundsOf(add.Shape().Box);PickCircuit(Map(new Point(q.X+q.Width/2,q.Y+q.Height/2)),false);
            Check(selected==add,"Logisim symbol picked by source coordinates");
            var actual=Asm.Demos[1];
            LoadProgram(Asm.Compile(actual.Source),actual.Title);
            C.Seek(3);C.JumpScope(2);ChangeView(Area.Cpu,4);Fit();
            Check(C.WriteData==0x80000000&&C.WriteReg==8&&F.Gpr(9)==0x7fffffff&&F.Gpr(10)==1,"addu launch t1+t2");
            await Save("25-die");
            var scope=Glass!;
            Check(scope.S.CheckedState==3077&&scope.D.Report.Transistors>0,"physical cross-check loaded");
            Check(scope.Full!.HighlightedRoutes>0&&scope.Full.HighlightedCells>0,"live gate and wire overlay");
            AdduLab();await Save("63-carry");
            Check(overlay!=null&&Glass==scope&&C.WriteData==0x80000000&&C.WriteReg==8,"addu experiment button opens the annotated carry chart");
            Hit(SheetPlot("wave-C16"),"wave-C16");await Save("64-carry-jump");
            int c16=scope.Net;
            var published=scope.Wave!;
            Check(published is {Timed:true}&&published.ChangedHere(c16)&&F.Units[scope.S.UnitOf[scope.Cell]].Lane==15,"C16 published on bit 15");
            var drive=published.Trace(c16,published.Index);
            Check(drive.InputGroup<published.Index&&drive.Inputs.Any(t=>t.Changed&&t.Necessary),"cause of C16 publication");
            EventChain(scope,published,c16,published.Index);await Save("65-carry-history");CloseSheet();
            ImpactView();await Save("74-difference");
            Check(SheetPlot("difference-0")!=null&&C.WriteData==0x80000000&&scope.Wave==published,"non-mutating net difference from selected C16");
            Hit(SheetPlot("difference-1"),"difference-1");await Layout();
            Hit(SheetPlot("difference-hop-0"),"difference-hop-0");await Layout();
            Check(overlay==null&&scope.Net==c16&&scope.Wave==null&&C.WriteData==0x80000000,"jump to physical counterfactual source");
            SetTrace(ChipLab.Silicon.TraceView.Dependency);SetFilms(ChipLab.Silicon.Films.Main);UnlockGlass();following=true;Fit();Sync();await Layout();
            Hit(scene,"opt-raw");await Save("26-unlit");
            Hit(scene,"mask-menu");await Save("27-masks");
            Hit(scene,"mask-done");await Layout();Hit(scene,"opt-path");
            Enter(add.Parent,add);GateMap(add,FindAddGate(add,7,Kind.Xor));
            await Save("28-bit-adder");
            Hit(scene,"carry0");await Layout();
            Check(F.Units[gateFocus].Y==F.Units[FindAddGate(add,1,Kind.Xor,1)].B,"bit-0 cout is bit-1 cin");
            int u=FindAddGate(add,1,Kind.Xor,1);
            FocusGate(u);ShowCell(u);
            await Save("06-cmos");
            int cellIndex=scope.Cell;
            Check(cellIndex>=0&&scope.S.UnitOf[cellIndex]==u,"bit-adder to placed master");
            var chip=scope.Chip!;
            Check(scope.D.ByName[chip.Name]==scope.Cell,"placed instance lookup");
            EnterMicro(scope.Cell);await Save("29-gds-xor");
            var channel=chip.DeviceBox(0);
            var target=new Point(channel.X,channel.Y);
            Point pointer=scope.ToScreen.Transform(target);
            PickDie(pointer,false);await Layout();
            Check(scope.DeviceId==chip.FirstDevice,"click on channel using layout coordinates");
            await Save("30-probe");
            var st=OpenSection()!;await Save("66-section");
            Check(st.View.Count>5&&st.Focus?.Mos==0&&st.Focus.Value.Cell==cellIndex,"selected MOS inside the GDS stack");
            st.Mask=(1u<<4)|(1u<<6);st.Refresh();st.View.Fit(0,true);await Layout();
            var surface=st.View.Location(channel,st.Profile[6]);
            var point=st.View.Project(surface);
            var at=st.View.Pick(point);
            Check(at is {Mos:0,Layer:6}&&at.Value.Cell==cellIndex,"3D gate face resolves to the same transistor");
            st.View.Zoom(point,1.8);await Layout();
            Check((st.View.Project(surface)-point).Length<.002&&st.View.Pick(point)==at,"anchored 3D zoom and face identity");
            st.Mask=ChipLab.Silicon.Films.Local|1u<<10;
            st.SetCut(1);await Save("67-section-x");
            var bandPt=st.View.Project(surface with{Z=st.Profile[6].Height*.0005});
            var cutHit=st.View.Pick(bandPt);
            Check(cutHit is {Mos:0,Layer:6}&&cutHit.Value.Cell==cellIndex,"1 nm X-Z cut selects same channel");
            st.Profile=heights![1];st.Mask=ChipLab.Silicon.Films.Main;
            st.Paint=1;st.SetCut(2);await Save("68-section-y");
            Check(st.View.Count>0&&st.View.Cut==2,"KLayout height model, orthogonal section");
            st.View.Choose!(cutHit!.Value);st.Return();await Layout();
            Check(scope.DeviceId==chip.FirstDevice&&scope.Node==chip.M.Mos[0].Gate,"cross section jumps back to gate node and channel");
            PickChannel(chip.FirstDevice,true);await Layout();
            SetTrace(ChipLab.Silicon.TraceView.Conducting);await Save("31-on");
            RotateView(90);await Layout();
            pointer=scope.ToScreen.Transform(target);
            Check(InspectPoint(scope,pointer).Mos==0,"rotated channel hit");
            var before=scope.ToLayout.Transform(pointer);
            ZoomBy(pointer,1);await Layout();
            Check((before-scope.ToLayout.Transform(pointer)).Length<.001,"zoom anchored in nanometres");
            RotateView(-90);PickChannel(chip.FirstDevice,true);
            await Save("32-channel");
            int branch=Array.FindIndex(chip.M.Mos,t=>ChipLab.Silicon.DrivePath.Find(chip.M,scope.Local(chip),Array.IndexOf(chip.M.Mos,t)) is {ToOutput:true});
            Check(branch>=0,"mapped full-adder MOS drives the output");
            PickChannel(chip.FirstDevice+branch,true);scope.ShowBranch=true;scope.FrameBox(chip.Bounds.Expand(280),.82);Sync();
            await Save("62-channel-branch");Check(scope.Branch?.Devices.Contains(branch)==true,"GDS drive path includes selection");
            DoSearch("T"+scope.D.Report.Transistors);await Layout();
            Check(scope.DeviceId==scope.D.Report.Transistors,"last channel id selectable");
            SelectNet(scope,chip.Nets[chip.M.OutPins[0]],true);
            await Save("33-metal");
            UnlockGlass();following=true;Fit();SetTrace(ChipLab.Silicon.TraceView.Toggle);await Layout();
            Hit(scene,"delta");await Layout();
            var wave=scope.Wave!;
            Check(wave.Index==-1&&wave.Count>1,"delta trace rewound");
            wave.Seek(Math.Min(wave.Count-1,18));Sync();await Save("34-wave");
            wave.Seek(wave.Count-1);Check(wave.Levels.SequenceEqual(scope.S.Signals),"delta convergence");
            SetTrace(ChipLab.Silicon.TraceView.Dependency);
            TimingMenu();await Save("39-corners");CloseSheet();
            Check(GetDelays(scope),"delay bundle linked to GDS");
            ChooseTime(scope,0);
            var timed=scope.Wave!;
            Check(timed.Timed&&timed.Index==-1&&timed.LastTime>0,"timed initial state");
            timed.SeekTime(timed.LastTime/2);Sync();await Save("40-timed");
            Check(timed.TimePs<=timed.LastTime/2,"seek to annotated ps");
            timed.SeekTime(timed.LastTime);
            Check(timed.Levels.SequenceEqual(scope.S.Signals),"SDF timeline settled");
            scope.Corner=-1;SetTrace(ChipLab.Silicon.TraceView.Dependency);
            scope.Break=scope.S.ClockPort;
            OneEdge();Check(CheckNetStop(),"rising clock breakpoint");Sync();
            Check(F.Gpr(8)==0x80000000&&F.High,"addu committed at rising edge");
            OneEdge();Check(CheckNetStop(),"falling clock breakpoint");Sync();
            Check(F.Gpr(8)==0x80000000&&F.Falling,"no falling write");
            scope.Break=-1;OneEdge(true);OneEdge(true);Sync();
            Check(F.Gpr(8)==0&&F.Pc==0x300c,"edge rewind");
            LayoutCatalog("xor2_");await Save("35-lookup");CloseSheet();
            PhysicalReport();await Save("36-report");CloseSheet();
            C.Seek(3);C.JumpScope(2);Sync();
            DieMenu();await Save("41-floorplans");CloseSheet();
            OpenMacro("adder",target:u);await Layout();
            Check(Glass!.D.Key=="adder"&&Glass.S.UnitOf[Glass.Cell]==u,"independent adder placement");
            Fit();await Save("42-adder-cut");
            OpenMacro("alu");Check(Glass!.D.Key=="alu"&&Glass.S.CheckedOutputs>32,"ALU bound");
            OpenMacro("grf");Check(Glass!.S.CheckedState==992,"register macro bound");
            OpenMacro("cpu",target:u);Check(Glass!.S.UnitOf[Glass.Cell]==u,"same bit cell back in whole chip");
            C.Seek(4);C.JumpScope(3);ChangeView(Area.Cache,4);Fit();
            await Save("37-cache-die");
            Check(Glass?.S.CheckedState==2212&&Glass.D.Key=="cache","Cache bound to LRU storage");
            ChangeView(Area.Cache,1);ToggleLid();await Save("38-cache-die3d");
            var original=Asm.Demos[0];LoadProgram(Asm.Compile(original.Source),original.Title);
            ChangeView(Area.Cpu,4);Fit();SetTrace(ChipLab.Silicon.TraceView.Dependency);await Layout();
            if(App.ScopeOnly){
                File.AppendAllText(report,"PASS  silicon interaction\n");Application.Current.Shutdown(0);return;
            }
            FromPart(add);
            Check(mos>0&&F.Owner(unit)==add,"CMOS owner of ALU adder");
            ShowCell(unit,mos,true);await Save("07-branch");
            ChannelPanel();await Save("24-mos-test");CloseSheet();
            ProofDialog();await Save("08-audit");CloseSheet();
            Switch(Mode.Pipeline);C.Seek(5);C.JumpScope(3);ChangeView(Area.Cpu,2);await Save("09-pipe");
            Track(1);
            int depToken=tracked;
            Check(depToken!=0&&C.Stall,"load-use tracking armed");
            Forward(true);Sync();Check(tracked==depToken&&C.Scope==1,"tracked token held through stall");
            Forward(true);Sync();Check(tracked==depToken&&C.Scope==2,"tracked token arrived in EX");
            await Save("23-tracked");
            while(tracked!=0&&!C.End){Forward(true);Sync();}
            Check(C.Retired==5&&F.Gpr(16)==42,"track until selected retirement");
            while(!C.Flush&&!C.End){Forward(true);Sync();}
            int retiredBeforeFlush=C.Retired;
            Check(C.Flush&&C.Slots[0].InProgram,"taken ID comparison has a younger IF token");
            Track(0);Forward(true);Sync();
            Check(tracked==0&&C.History[^1].Flushed&&!C.Slots[1].Valid,"track terminates on squash");
            C.Seek(5);C.JumpScope(3);ChangeView(Area.Cache);await Save("10-cache-stack");
            Hit(scene,"slice-2");await Save("11-cache");
            Hit(scene,"way"+C.Way);await Layout();
            Check(selected==C.Ways()[C.Way].Block.Owner,"correct way in selected set");
            C.Seek(9);C.JumpScope(5);ChangeView(Area.Ram);ramLine=8;ramFollow=false;Sync();await Save("12-ram");
            var first=RamNets(8)[0];ShowCell(F.Drivers[first]);await Save("13-dff");
            Check(F.Units[unit].Kind==Kind.FlipFlop,"address -> exact bit storage cell");
            FindMos("M"+F.Design.MosCount);Check(mos==F.Design.MosCount,"largest MOS address");
            C.Seek(100);ChangeView(Area.Time);await Save("14-timing");
            Check(C.End&&C.Retired==9&&F.Gpr(2)==21&&F.RamWord(36)==42,"pipeline drained, register and RAM values");
            Switch(Mode.Cache);C.Seek(7);ChangeView(Area.Cache,2);await Save("15-lru");
            Check(C.Memory.Address==288&&!C.Hit,"contention address and miss");
            var distinct=new HashSet<int>();
            for(int k=0;k<5;k++){C.JumpScope(k);Sync();distinct.Add(Flow.ActiveCells);}
            Check(distinct.Count>=4,"isolate address, compare, choose, move and rank dependencies");
            Enter(C.Group.Child("LRU"));await Save("16-rank");
            DeviceAtlas();await Save("17-index");CloseSheet();
            SearchDialog();await Layout();CloseSheet();
            EditSource();await Layout();CloseSheet();
            Switch(Mode.Single);ChangeView(Area.Cpu,3);await Save("18-top");
            C.Seek(2);C.JumpScope(3);ChangeView(Area.Cache,2);
            FrameHost.Width=1140;FrameHost.Height=732;await Save("19-narrow");
            Switch(Mode.Pipeline);ChangeView(Area.Cpu,4);await Save("20-narrow-cmos");
            ChangeView(Area.Board);await Save("21-narrow-board");
            ChangeView(Area.Cache);await Save("22-narrow-stack");
            Switch(Mode.Single);ChangeView(Area.Cpu,2);
            path=MemoryPath.Original;Switch(Mode.Single,true);C.Seek(80);Sync();
            Check(C.Retired==9&&F.Gpr(2)==21&&!C.Linked,"original data memory route");
            Check(ReadRequests(WriteRequests(Computer.ExampleTrace)).SequenceEqual(Computer.ExampleTrace),"cache sequence round trip");
            Check(Asm.Compile(program.LogisimImage).Words.SequenceEqual(program.Words),"Logisim ROM round trip");
            await Systems();
            File.AppendAllText(report,"PASS  end-to-end interaction\n");
            Application.Current.Shutdown(0);
        }catch(Exception ex){((App)Application.Current).Fatal(ex);}
    }
}

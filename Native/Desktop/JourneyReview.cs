using System.Diagnostics;
using System.Text.Json;
using System.Security.Cryptography;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Runs in an isolated normal WPF window, without capture/test-mode shortcuts.
    // Measurements describe WPF callbacks and command costs, not monitor FPS.
    sealed class JourneyMeter
    {
        public string Part="first";
        public bool Prewarmed;
        public object? Preparation;
        public void Open(Micro data,CircuitArt art){
            var t=data.Prepared;
            double Ms(long tick)=>Stopwatch.GetElapsedTime(Origin,tick).TotalMilliseconds;
            // Wall times overlap. Negative offsets mean work before the board was shown.
            Preparation=new{geometryStart=Ms(t.Start),dieValidated=Ms(t.Die),packageValidated=Ms(t.Package),
                opticsReady=Ms(t.Plate),drawingStart=Ms(art.Started),drawingReady=Ms(art.Finished),
                design=data.D.Key,dieHash=data.D.Hash,artwork=art.Shapes};
        }
        public int Recordings;
        public readonly List<object> Events=[];
        public readonly List<object> Draws=[];
        public readonly List<object> Flight=[];
        public readonly List<object> Frames=[];
        public readonly List<object> Dispatch=[];
        public readonly List<double> Pulse=[];
        readonly Dictionary<DispatcherOperation,double> pending=new();
        public void Began(object? sender,DispatcherHookEventArgs e){
            pending[e.Operation]=Now;
        }
        public void Ended(object? sender,DispatcherHookEventArgs e){
            var end=Now;
            if(pending.Remove(e.Operation,out double begin)&&end-begin>12)
                Dispatch.Add(new{begin,end,priority=e.Operation.Priority.ToString()});
        }
        public long Origin=Stopwatch.GetTimestamp(),Allocation;
        public double Now=>Stopwatch.GetElapsedTime(Origin).TotalMilliseconds;
        public void Mark(string action)=>Events.Add(new{part=Part,ms=Now,action});
        public long StartDrawing(){
            Allocation=GC.GetAllocatedBytesForCurrentThread();
            return Stopwatch.GetTimestamp();
        }
        public void FinishDrawing(Shell page,long start,bool[] anchors,Point[] marks){
            var elapsed=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var bytes=GC.GetAllocatedBytesForCurrentThread()-Allocation;
            var q=page.quad!;
            Draws.Add(new{part=Part,ms=Now,spread=page.Spread,elapsed,bytes,recordings=Recordings,area=page.area.ToString(),
                alpha=page.sceneFrame.Opacity,cycle=page.C.Cycle,retired=page.C.Retired,revision=page.F.Revision,
                cell=q.Inside.Chip?.Name,device=q.Inside.DeviceId,design=q.Main.D.Key,gds=q.Main.D.Report.Gds,
                anchors=Enumerable.Range(1,4).Select(k=>anchors[k]?new[]{marks[k].X,marks[k].Y}:Array.Empty<double>()).ToArray()});
        }
    }
    JourneyMeter? journeyReview;
    internal async void BeginJourneyReview(object? sender,EventArgs e){
        FrameHost.ContentRendered-=BeginJourneyReview;
        long boardTick=Stopwatch.GetTimestamp();
        var utc=DateTime.UtcNow;
        try{await ReviewJourney(App.Observation!,boardTick,utc);Application.Current.Shutdown(0);}
        catch(Exception ex){((App)Application.Current).Fatal(ex);}
    }
    static void ExpectJourney(bool value,string message){
        if(!value)throw new InvalidDataException(message);
    }
    async Task ReviewJourney(string folder,long boardTick,DateTime boardUtc){
        bool opt(string s)=>App.TestArgs.Contains(s);
        ExpectJourney(!App.Testing&&SystemParameters.ClientAreaAnimation,"Requires ordinary animation mode");
        var meter=new JourneyMeter{Origin=boardTick};
        async Task Layout(){
            content.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);content.UpdateLayout();
        }
        async Task Wait(Func<bool> done,string what){
            var first=Stopwatch.GetTimestamp();
            while(!done()){
                if(Stopwatch.GetElapsedTime(first).TotalSeconds>20)throw new TimeoutException(what);
                await Task.Delay(16);
                if(meter.Part=="flight")meter.Pulse.Add(meter.Now);
            }
            await Layout();
        }
        void Frame(object? o,EventArgs e){
            var flight=endpointFlight;
            meter.Frames.Add(new{part=meter.Part,ms=meter.Now,area=area.ToString(),
                feedback=entryBadge?.IsVisible==true,spread=Spread,span=volume?.Camera.Span,leg=flight?.Time,
                pausedMs=GC.GetTotalPauseDuration().TotalMilliseconds,gc2=GC.CollectionCount(2),
                frameTime=(e as RenderingEventArgs)?.RenderingTime.TotalMilliseconds,
                high=F.High,cycle=C.Cycle,revision=F.Revision});
        }
        void Begin(string part){meter.Part=part;meter.Mark("click");}
        void Hit(string key){
            var z=scene.Zones.LastOrDefault(z=>z.Key==key)??throw new InvalidOperationException("Missing "+key);
            var center=ChartCenter(z.Area);
            ExpectJourney(scene.Hit(center)?.Key==key&&new Rect(scene.RenderSize).Contains(center),"obstructed "+key);
            z.Action();
        }
        async Task Settle(){
            await Layout();
            if(pendingEntry!=null)await entering;
            await Wait(()=>pendingEntry==null&&!waitingForStack&&!spreading&&Spread==1,"unfold");
            await Task.Delay(55);meter.Mark("still");
        }
        void AssertAtClock(int clk,int retired,long rev){
            ExpectJourney(!play.IsEnabled&&C.Cycle==clk&&C.Retired==retired&&F.Revision==rev&&!F.High,
                "clock or netlist changed "+meter.Part);
        }
        void CheckStack(Area dest){
            ExpectJourney(area==dest&&quadOpen&&space==SpaceMode.Stack&&Spread==1&&quad!=null&&
                Glass==quad.Main&&Glass.S.F==F&&Glass.D.Key==BoardDesign(dest)&&NavigationHits(),"wrong chip "+meter.Part);
            for(int k=1;k<=4;k++){
                var zone=scene.Zones.FirstOrDefault(z=>z.Key=="space-plate-"+k);
                ExpectJourney(zone!=null&&scene.Hit(ChartCenter(zone.Area))?.Key==zone.Key,"plate "+k);
            }
        }
        async Task CheckOpening(){
            if(opt("warm"))await Task.Delay(470);
            var rev=F.Revision;var pc=F.Pc;
            var pose=(stackPan,stackYaw,stackPitch,stackScale);
            var stopsAtStart=stops.ToArray();
            journeyReview=meter;
            CompositionTarget.Rendering+=Frame;
            Begin("first");
            if(opt("top"))InvokeDestination(Area.Cpu);
            else Hit("open-Cpu");
            await Settle();CheckStack(Area.Cpu);AssertAtClock(1,0,rev);
            var anchor=quad!.Inside;
            ExpectJourney(anchor.DeviceId==112264&&anchor.Chip?.Name=="U000931","original CPU anchor");
            foreach(var p in new[]{"replay","repeat"}){
                Begin(p);Hit("space-mode-4");await Settle();
                CheckStack(Area.Cpu);AssertAtClock(1,0,rev);
                ExpectJourney((stackPan,stackYaw,stackPitch,stackScale)==pose&&quad!.Inside.DeviceId==112264,"changed viewpoint");
            }
            Begin("board");InvokeDestination(Area.Board);
            await Layout();await Task.Delay(68);ExpectJourney(area==Area.Board,"return");
            Begin("reopen");
            if(opt("top"))InvokeDestination(Area.Cpu);else Hit("open-Cpu");
            await Settle();
            CheckStack(Area.Cpu);AssertAtClock(1,0,rev);
            ExpectJourney((stackPan,stackYaw,stackPitch,stackScale)==pose&&stopsAtStart.SequenceEqual(stops)&&F.Pc==pc&&
                quad!.Inside.DeviceId==112264,"re-entry state");
        }
        async Task CheckInterruption(){
            var checks=new List<string>();
            void Check(bool ok,string label){ExpectJourney(ok,label);checks.Add(label);}
            journeyReview=meter;CompositionTarget.Rendering+=Frame;
            await Layout();
            var theme=LightMode;
            var shelf=boardLibraries.GetOrCreateValue(FrameHost);
            Begin("cancel");Hit("open-Cpu");
            var geometry=pendingEntry?.Geometry;
            var art=pendingEntry?.Art;
            Check(geometry!=null&&art!=null&&entryBadge?.Visibility==Visibility.Visible,"cold feedback");
            OpenStudy(Area.Cpu);
            Check(pendingEntry!.Geometry==geometry&&pendingEntry.Art==art,"one job for repeated click");
            var cancelled=entering;CancelEntry();
            await cancelled;
            Check(area==Area.Board&&entryBadge?.IsVisible==false,"immediate cancellation");
            Begin("theme");Hit("open-Cpu");SetTheme(!theme,false);
            Check(pendingEntry is {} switched&&switched.Paper!=theme&&switched.Art!=art&&switched.Geometry==geometry,
                "new drawing, same validated geometry");
            var former=entering;
            Switch(Mode.Pipeline);await former;await Layout();
            Check(pendingEntry==null&&area==Area.Board&&C.Piped&&shelf.Cpu?.Id==BoardDesign(Area.Cpu),"drop old kernel");
            Begin("reload");Hit("open-Cpu");
            var source=Asm.Demos[0];var pending=entering;
            LoadProgram(Asm.Compile(source.Source),source.Title);await pending;
            Check(pendingEntry==null&&C.Cycle==1&&area==Area.Board,"reload cancels pending selection");
            stops.Add(0x301C);
            Begin("pipeline");Hit("open-Cpu");Run(()=>C.Seek(2));await Settle();CheckStack(Area.Cpu);
            Check(F.Revision==Glass!.Revision&&C.Cycle==3&&Glass.S.F==F&&Glass.D.Key=="pipe","live clock bound to pipeline");
            var pc=F.Pc;var rev=F.Revision;
            Begin("single-plane");Hit("space-mode-4");SetSpace(SpaceMode.Lead,3);await Layout();
            Check(Spread==1&&!waitingForStack&&!spreading&&lead==3,"single layer supersedes unfold");
            Begin("motion-off");SetSpace(SpaceMode.Stack,4,true);reduceMotion=true;CancelSpread();
            await Layout();
            Check(Spread==1&&!waitingForStack&&!spreading,"motion disabled before render");
            Hit("space-mode-4");await Settle();CheckStack(Area.Cpu);
            Check(Spread==1&&!waitingForStack&&!spreading,"static re-entry");
            reduceMotion=false;
            Begin("switch");Hit("space-mode-4");
            await Wait(()=>spreading&&Spread>.165,"first movement");
            NavigateDevice(Area.Cache);await Settle();CheckStack(Area.Cache);
            Check(!spreading&&Glass!.D.Key=="cache"&&pendingEntry==null,"mid-flight switch to Cache");
            Begin("back");NavigateDevice(Area.Cpu);await Settle();CheckStack(Area.Cpu);
            Check(!spreading&&Glass!.D.Key=="pipe"&&C.Cycle==3&&pc==F.Pc&&rev==F.Revision&&stops.SetEquals([0x301Cu]),
                "return without bounce or stale chip");
            Begin("recache");Hit("space-mode-4");await Wait(()=>spreading&&Spread>.155,"opening");
            var old=meter.Recordings;SetTheme(theme,false);await Layout();
            Check(meter.Recordings>=old+4,"invalidate four drawings on theme");
            await Settle();CheckStack(Area.Cpu);
            Check(stops.SetEquals([0x301Cu])&&C.Cycle==3&&F.Pc==pc&&F.Revision==rev,"stops, PC and clock preserved");
            File.WriteAllText(Path.Combine(folder,"checks.json"),JsonSerializer.Serialize(checks));
        }
        async Task CheckFlight(){
            await Layout();await StartContinuity(Layout);if(!opt("instant"))await Task.Delay(130);
            var rev=F.Revision;var v=volume??throw new InvalidOperationException("Missing volume");
            var start=(v.Camera.Yaw,v.Camera.Pitch,v.Camera.Span,v.Camera.Gain);
            ExpectJourney(VisibleLoad() is {Token:4,Register:10,Lane:0,Word:21,WriteCycle:0},"MEM entry");
            v.MeasureFlight=cost=>meter.Flight.Add(new{ms=meter.Now,part=meter.Part,cost});
            journeyReview=meter;CompositionTarget.Rendering+=Frame;
            Dispatcher.Hooks.OperationStarted+=meter.Began;Dispatcher.Hooks.OperationCompleted+=meter.Ended;
            Begin("flight");ContinuityClick("play-load-step");
            var trip=endpointFlight?.Journey??throw new InvalidOperationException("No journey");
            await Wait(()=>endpointFlight==null&&!v.Refining,"WB");meter.Mark("still");
            await Task.Delay(90);
            ExpectJourney(v.M.DeviceId==205859&&v.M.Chip?.Name=="U004787"&&
                VisibleLoad() is {Token:4,WriteCycle:4,Word:21}&&v.Tier==2,"WB selection or precision");
            ExpectJourney((v.Camera.Yaw,v.Camera.Pitch,v.Camera.Span,v.Camera.Gain)==start&&
                GatePose.Read(v.Camera)==trip.End,"WB angle, magnification or destination");
            AssertAtClock(4,3,rev);
            var frame=GateJourney.Box(v.Camera,v.M.Chip!.DeviceBox(v.M.Mos),v.World.Profile[6].Top);
            ExpectJourney(v.Camera.Field.Contains(ChartCenter(frame)),"destination offscreen");
            File.WriteAllText(Path.Combine(folder,"trip.json"),JsonSerializer.Serialize(new{
                preview=GateJourney.Preview,pause=GateJourney.Pause,leg=trip.Leg,land=trip.Land,
                start=trip.Start,far=trip.Both,end=trip.End,angle=v.Camera.Yaw,tilt=v.Camera.Pitch,
                field=new[]{v.Camera.Field.Width,v.Camera.Field.Height},gpu=v.Hardware,
                device=v.M.DeviceId,net=v.M.Net,token=VisibleLoad()!.Token}));
        }
        try{
            if(opt("stack-history"))await ReviewStackWrite(folder,Layout,Wait);
            else if(opt("choices"))await ReviewChoices(folder,Wait);
            else if(opt("precision"))await ReviewTripControls(folder,Layout,Wait);
            else if(opt("history"))await ReviewReceipts(folder,Layout,Wait);
            else if(opt("branch"))await ReviewFirstWrite(folder,Wait);
            else if(opt("flight"))await CheckFlight();
            else if(opt("interrupt"))await CheckInterruption();
            else await CheckOpening();
        }finally{
            CompositionTarget.Rendering-=Frame;journeyReview=null;
            if(volume!=null)volume.MeasureFlight=null;
            Dispatcher.Hooks.OperationStarted-=meter.Began;Dispatcher.Hooks.OperationCompleted-=meter.Ended;
        }
        string Sum(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(App.Data,path)))).ToLowerInvariant();
        using var process=Process.GetCurrentProcess();
        File.WriteAllText(Path.Combine(folder,"result.json"),JsonSerializer.Serialize(new{
            boardMs=(boardUtc-process.StartTime.ToUniversalTime()).TotalMilliseconds,
            launch=new{first=(boardUtc-process.StartTime.ToUniversalTime()).TotalMilliseconds-Stopwatch.GetElapsedTime(FrameHost.SplashTick,boardTick).TotalMilliseconds,
                visible=Stopwatch.GetElapsedTime(FrameHost.SplashTick,boardTick).TotalMilliseconds,
                machine=Stopwatch.GetElapsedTime(App.BootTime,FrameHost.MachineTick).TotalMilliseconds,
                kit=Stopwatch.GetElapsedTime(App.BootTime,FrameHost.ModelTick).TotalMilliseconds,
                mount=Stopwatch.GetElapsedTime(App.BootTime,FrameHost.MountTick).TotalMilliseconds},
            appToBoardMs=Stopwatch.GetElapsedTime(App.BootTime,boardTick).TotalMilliseconds,meter.Preparation,
            desktop=Sum("ChipLab.dll"),renderer=Sum("ChipLab.Volume.dll"),args=App.TestArgs,
            testing=App.Testing,animated=SystemParameters.ClientAreaAnimation,theme=LightMode?"paper":"graphite",
            dpi=VisualTreeHelper.GetDpi(content).DpiScaleX,view=new[]{content.ActualWidth,content.ActualHeight},
            meter.Prewarmed,meter.Events,meter.Draws,meter.Frames,meter.Flight,meter.Dispatch,meter.Pulse,composition=RenderOptions.ProcessRenderMode.ToString(),clock=C.Cycle,retired=C.Retired,pc=F.Pc}));
    }
}

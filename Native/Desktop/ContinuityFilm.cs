using System.Diagnostics;
using System.Text.Json;
using System.Windows.Interop;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Only the private, offscreen --observe-continuity client uses this run.
    // Capture is null. Rendering, camera timers and sampled values are the
    // ordinary desktop path. Only dwell times between actions are scripted.
    internal async void BeginContinuityFilm(object? sender,EventArgs e){
        FrameHost.ContentRendered-=BeginContinuityFilm;
        try{await ContinuityFilm(App.Observation!);Application.Current.Shutdown(0);}
        catch(Exception ex){((App)Application.Current).Fatal(ex);}
    }
    async Task ContinuityFilm(string folder){
        string At(string name)=>Path.Combine(folder,name);
        void Ensure(bool x,string why){if(!x)throw new InvalidDataException(why);}
        async Task Layout(){
            content.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.Loaded);content.UpdateLayout();
        }
        Ensure(!App.Testing&&!stepCamera&&SystemParameters.ClientAreaAnimation,"Ordinary desktop animation required");
        await Layout();await StartContinuity(Layout);
        var dpi=VisualTreeHelper.GetDpi(content);
        using var stream=ObserverSurface.Create(content,scene);
        var win=new{surface=stream?.Description,pid=Environment.ProcessId,hwnd=new WindowInteropHelper(FrameHost).Handle.ToInt64(),
            frequency=Stopwatch.Frequency,dpi=dpi.DpiScaleX,app=Environment.ProcessPath,testing=App.Testing,
            animated=SystemParameters.ClientAreaAnimation,viewport=new[]{content.ActualWidth,content.ActualHeight}};
        File.WriteAllText(At("window.json"),JsonSerializer.Serialize(win));
        for(int n=0;n<1100&&!File.Exists(At("ready"));n++){
            if(n%5==0){content.InvalidateVisual();scene.InvalidateVisual();}
            await Task.Delay(40);
        }
        Ensure(File.Exists(At("ready")),"No window-specific recorder");
        Ensure(VisibleLoad() is {Word:21,Token:4,Lane:0,WriteCycle:0},"Start on the ordinary MEM data contact");
        long initial=F.Revision,final=0;
        bool sampled=false;
        var events=new List<string>();
        string chapter="01-mem";int frames=0;
        void Log(string phase){
            events.Add(JsonSerializer.Serialize(ContinuityState(chapter,phase)));
        }
        void Drawn(object? sender,EventArgs args){frames++;Log("render");}
        void Still(){
            Ensure(!play.IsEnabled&&C.Retired==(sampled?4:3)&&F.High==sampled&&F.Gpr(10)==(sampled?21:0)&&
                C.Cycle==(sampled?5:4)&&F.Revision==(sampled?final:initial),"Unexpected step in "+chapter);
            if(storage is {} s)Ensure(s.Selected==quad!.Inside.Mos&&s.Here==quad.Inside.Cell,"Unsynchronised observation "+chapter);
        }
        async Task WaitForStop(){
            var clock=Stopwatch.StartNew();
            while(storage?.Moving!=null||endpointFlight!=null||volume?.Zooming==true||volume?.Refining==true){
                await Task.Delay(18);
                if(clock.Elapsed.TotalSeconds>10)throw new TimeoutException(chapter);
            }
            await Layout();
        }
        async Task Act(string name,Action fire,int dwell){
            chapter=name;Log("before");
            fire();
            if(name=="15-edge"){sampled=true;final=F.Revision;}
            await Layout();Log("input");Still();
            await WaitForStop();Log("settled");Still();
            await Task.Delay(dwell);Still();Log("hold");
        }
        Task Tap(string name,string key,int dwell)=>Act(name,()=>ContinuityClick(key),dwell);
        Task Page(string name,int index,int dwell)=>Tap(name,"storage-page-"+index,dwell);
        CompositionTarget.Rendering+=Drawn;
        try{
            Log("settled");await Task.Delay(1720);Still();Log("hold");
            await Tap("02-wb","play-load-step",1450);
            Ensure(VisibleLoad() is {ReadCycle:4,WriteCycle:4,Word:21}&&quad!.Inside.DeviceId==205859,"qualified WB destination");
            await Tap("03-input","play-load-step",1480);
            await Tap("04-mask","storage-blind",750);
            var v=volume!;
            var a=v.Camera;
            var camera=CameraValues(a);
            await Page("05-transfer",1,1040);
            await Page("06-feedback",2,1020);
            await Page("07-output",3,1170);
            await Page("08-back-keeper",2,430);
            await Page("09-back-transfer",1,440);
            await Page("10-back-input",0,630);
            await Page("11-jump",3,810);
            Ensure(camera.SequenceEqual(CameraValues(a)),"Changing pages moved the common field of view");
            await Tap("12-pair","storage-frame",350);
            await Act("12-zoom",()=>VolumeScroll(StoragePoint(v,v.M.Chip!,storage!.Selected),3),670);
            var attitude=(a.Yaw,a.Pitch,a.Gain);
            await Page("13-across",0,715);
            await Page("14-return",3,700);
            Ensure(attitude==(a.Yaw,a.Pitch,a.Gain),"Changed orientation during a close-up");
            await Tap("14-wide","storage-group",950);
            camera=CameraValues(a);
            await Tap("15-edge","storage-edge",1770);
            await Tap("16-before","storage-pre",1170);
            await Tap("17-after","storage-post",1200);
            Ensure(camera.SequenceEqual(CameraValues(a))&&v.M.DeviceId==205859,"Edge or snapshot changed the lens");
            await Page("18-connected",1,970);
            await Page("19-driver",3,1050);
            await Tap("20-bit1","storage-next-bit",1500);
            await Tap("21-explain","storage-blind",1000);
            await Tap("22-source","storage-close",1180);
            Ensure(storage==null&&F.High&&C.Retired==4,"Return changed the clock");
        }finally{
            CompositionTarget.Rendering-=Drawn;
            File.WriteAllLines(At("events.jsonl"),events);
        }
        File.WriteAllText(At("result.json"),JsonSerializer.Serialize(new{frames,initial,final,clock=C.Cycle,retired=C.Retired,word=F.Gpr(10)}));
        await Task.Delay(360);
    }
}

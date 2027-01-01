using System.Diagnostics;
using System.Runtime.CompilerServices;
using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Only validated, read-only design data crosses the worker boundary.
    // Each page creates its own signal map, breakpoints, optics and selection.
    sealed record DesignJob(string Id,string Stamp,Task<Micro> Geometry);
    sealed class BoardLibrary
    {
        public DesignJob? Cpu,Cache;
    }
    static readonly ConditionalWeakTable<WorkbenchWindow,BoardLibrary> boardLibraries=new();
    sealed record EntryRequest(Area Destination,Computer Host,string Design,bool Paper,Task<Micro>? Geometry,
        Task<CircuitArt> Art,string Stamp,bool Ready,bool Plaque);
    EntryRequest? pendingEntry;
    Task entering=Task.CompletedTask;
    Border? entryBadge;
    TextBlock? entryTitle;
    int boardEpoch;
    bool warming;
    string BoardDesign(Area dest)=>dest==Area.Cache?"cache":preferChip&&HasChip?ChipKey:SourceId;
    static string AssetKey(string path){
        var f=new FileInfo(path);
        return f.Exists?$"{f.Length}.{f.LastWriteTimeUtc.Ticks}":"-";
    }
    static string DesignStamp(string key){
        string s=Path.Combine(App.Data,"Silicon",key);
        string e=Path.Combine(App.Evidence,key);
        return string.Join('/',AssetKey(s+".die.gz"),AssetKey(s+".ports.json"),AssetKey(s+".probe.json"),
            AssetKey(s+".carrier.json"),AssetKey(e+".probe.json"),AssetKey(e+".artifacts.json"),
            AssetKey(e+".validation.json"),AssetKey(e+".carrier.json"),AssetKey(e+".optical-ring.gz"));
    }
    static Micro OpenBoardGeometry(string key,string stamp){
        long start=Stopwatch.GetTimestamp();
        var die=new Die(Optics.FileName(key));
        long decoded=Stopwatch.GetTimestamp();
        var template=new Micro(die){StaticStamp=stamp};
        long packaged=Stopwatch.GetTimestamp();
        // Build on the same worker before publishing the die. After handoff,
        // only the UI dispatcher may touch the mutable spatial query stamps.
        if(template.Probe is {} ring&&File.Exists(Path.Combine(App.Evidence,key+".optical-ring.gz"))){
            try{template.StackPlate=Lens.Plate(template.D,ring.View(1416),Films.Main,App.Evidence,ring);}
            catch(IOException){/* The normal field-of-view path can rebuild from GDS. */}
        }
        template.Prepared=(start,decoded,packaged,Stopwatch.GetTimestamp());
        return template;
    }
    // The shell always starts on the basic single-cycle board. Start this
    // worker before the GLB and the circuit model are read. The foreground
    // request still chooses its own design key and revalidates both stamps.
    internal static void PrefetchBoard(WorkbenchWindow host){
        if(App.Testing)return;
        try{GeometryFor(host,Area.Cpu,"cpu",DesignStamp("cpu"));}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){/* retry on entry */}
    }
    internal static Computer PrepareInitialMachine(bool paper){
        var host=Computer.Create(App.ModelFolder,Mode.Single,Asm.Compile(Asm.Demos[0].Source),MemoryPath.Linked,false);
        try{ObserveWarmup(CircuitArt.Prepare(host.F.Cpu.File,paper));}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){/* retry on entry */}
        return host;
    }
    static DesignJob GeometryFor(WorkbenchWindow host,Area dest,string key,string stamp){
        // Only the dispatcher owns these slots. Workers return isolated data.
        var shelf=boardLibraries.GetOrCreateValue(host);
        var prior=dest==Area.Cache?shelf.Cache:shelf.Cpu;
        if(prior!=null&&prior.Id==key&&prior.Stamp==stamp&&!prior.Geometry.IsFaulted&&!prior.Geometry.IsCanceled)
            return prior;
        var job=new DesignJob(key,stamp,Task.Run(()=>OpenBoardGeometry(key,stamp)));
        if(dest==Area.Cache)shelf.Cache=job;else shelf.Cpu=job;
        ObserveWarmup(job.Geometry);
        return job;
    }
    // Keep at most one speculative CPU (the selected core) and one Cache.
    // Overlapping click, page entry and prefetch share the same tasks.
    EntryRequest PrepareEntry(Area dest,bool plaque){
        var key=BoardDesign(dest);var file=dest==Area.Cache?F.Cache.File:F.Cpu.SheetFile();
        string stamp=DesignStamp(key);
        bool bound=scopes.TryGetValue(key,out var current)&&current.StaticStamp==stamp;
        var geometry=!bound&&Powered==null?GeometryFor(FrameHost,dest,key,stamp).Geometry:null;
        if(C.Piped&&dest==Area.Cpu)ObserveWarmup(PipelineProjection.Prepare(F,LightMode));
        var art=CircuitArt.Prepare(file,LightMode);
        ObserveWarmup(art);
        return new(dest,C,key,LightMode,geometry,art,stamp,(geometry?.IsCompletedSuccessfully??true)&&art.IsCompletedSuccessfully,plaque);
    }
    static void ObserveWarmup(Task load){
        if(!load.IsCompletedSuccessfully)_=load.ContinueWith(t=>{_=t.Exception;},CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted|TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
    }
    readonly HashSet<Task<CircuitArt>> waitingForArt=[];
    CircuitArt.Sheet? SheetWhenReady(Block block,bool paper){
        var task=CircuitArt.Reading(block.SheetFile(),paper);
        if(task==null||App.Testing)return CircuitArt.Load(block.SheetFile(),paper).Pages[block.Name];
        if(task.IsCompletedSuccessfully)return task.Result.Pages[block.Name];
        if(waitingForArt.Add(task))_=CompleteSheet(task);
        return null;
    }
    async Task CompleteSheet(Task<CircuitArt> pending){
        try{
            await pending;
            if(!released){ClearSpreadPlanes();scene.InvalidateVisual();}
        }catch(Exception error)when(error is IOException or InvalidOperationException or UnauthorizedAccessException
            or InvalidDataException or ArgumentException or FormatException or OverflowException){
            if(!released)Notify("图纸校验未通过 · "+error.Message);
        }finally{waitingForArt.Remove(pending);}
    }
    void WarmBoard(){
        if(App.Testing||released||!laid||warming||area!=Area.Board||!IsVisible||FrameHost.Current!=this)return;
        warming=true;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>{
            warming=false;
            if(released||!IsVisible||area!=Area.Board||FrameHost.Current!=this||pendingEntry!=null)return;
            try{PrepareEntry(C.Isolated?Area.Cache:Area.Cpu,false);}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){/* report on explicit request */}
        });
    }
    void CancelEntry(){
        boardEpoch++;pendingEntry=null;
        if(entryBadge!=null)entryBadge.Visibility=Visibility.Collapsed;
    }
    internal void EntryThemeChanged(){
        bool restart=pendingEntry!=null;
        var before=pendingEntry;
        CancelEntry();ClearSpreadPlanes();
        if(restart&&before!=null)RequestBoard(before.Destination,before.Plaque);
        else WarmBoard();
    }
    void ShowEntryStatus(Area dest){
        if(entryBadge==null){
            entryTitle=Txt("",13.3,Bright,true);
            var stop=Btn("取消",CancelEntry,tip:"留在主板 · Esc",flat:true);
            System.Windows.Automation.AutomationProperties.SetAutomationId(stop,"cancel-entry");
            var row=Row(Icon("CPU",17,Nav),entryTitle.Margin(10,0,16,0),stop);
            entryBadge=Box(row,Pane,NavLine,7,new(13,6,7,6));
            entryBadge.HorizontalAlignment=HorizontalAlignment.Center;
            entryBadge.VerticalAlignment=VerticalAlignment.Bottom;
            entryBadge.Margin=new(0,0,0,23);
            Panel.SetZIndex(entryBadge,101);sceneFrame.Children.Add(entryBadge);
            entryBadge.IsVisibleChanged+=(_,_)=>{if(entryBadge.IsVisible)journeyReview?.Mark("feedback");};
        }
        entryTitle!.Text=introducedStack&&pendingEntry is {Ready:true,Geometry:null}?
            "恢复 "+Label(dest)+" 视角":"正在展开 "+Label(dest)+"   ·   校验版图与电路";
        entryBadge.Visibility=Visibility.Visible;
        training?.Spot.Hide();
    }
    bool RequestBoard(Area dest,bool plaque){
        if(pendingEntry is {} pending&&pending.Destination==dest)return true;
        CancelEntry();
        if(App.Testing||area!=Area.Board||dest is not (Area.Cpu or Area.Cache)||C.Isolated&&dest==Area.Cpu)return false;
        if(released||FrameHost.Current!=this)return true;
        try{
            var request=PrepareEntry(dest,plaque);
            pendingEntry=request;
            if(journeyReview is {Part:"first"} meter)meter.Prewarmed=request.Ready;
            ShowEntryStatus(dest);
            entering=EnterPrepared(request,boardEpoch);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            CancelEntry();Notify("无法读取版图 · "+e.Message);
        }
        return true;
    }
    bool CurrentEntry(EntryRequest job,int epoch)=>boardEpoch==epoch&&ReferenceEquals(pendingEntry,job)&&
        !released&&IsVisible&&FrameHost.Current==this&&job.Host==C&&job.Paper==LightMode&&area==Area.Board&&
        BoardDesign(job.Destination)==job.Design;
    async Task EnterPrepared(EntryRequest request,int epoch){
        bool binding=false;
        try{
            // Let WPF present feedback before any map binding or drawing work,
            // even if background geometry is ready at the time of the click.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if(!CurrentEntry(request,epoch))return;
            journeyReview?.Mark("feedback-rendered");
            var data=request.Geometry==null?null:await request.Geometry;
            await request.Art;
            if(!CurrentEntry(request,epoch))return;
            string key=request.Design;
            if(DesignStamp(key)!=request.Stamp||!request.Art.Result.MatchesCurrent()){
                CancelEntry();Notify("设计文件已更新，请重新打开。");WarmBoard();return;
            }
            journeyReview?.Mark("verified");
            if(journeyReview is {Part:"first"} trace&&data!=null)trace.Open(data,request.Art.Result);
            if(data!=null&&Powered==null){
                if(key is "mx1" or "mx5")scopes.Remove(key=="mx1"?"mx5":"mx1");
                if(!scopes.TryGetValue(key,out var existing)||existing.StaticStamp!=request.Stamp){
                    scopes[key]=new Micro(data){StackPlate=data.StackPlate};
                    data.StackPlate=null;
                }
                siliconErrors.Remove(key);
            }
            binding=true;CancelEntry();
            if(request.Plaque)OpenStudyReady(request.Destination);
            else NavigateReady(request.Destination);
            journeyReview?.Mark("bound");
        }catch(Exception ex)when(ex is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or FormatException or OverflowException or KeyNotFoundException or InvalidOperationException or System.Text.Json.JsonException){
            if(binding||CurrentEntry(request,epoch)){
                CancelEntry();Notify("版图或电路校验失败 · "+ex.Message);
                if(training is {} t){t.Alert="不能校验这份设计，请重试或换一课。";RenderPractice();}
            }else if(App.Observation!=null)throw;
        }finally{
            if(ReferenceEquals(pendingEntry,request))CancelEntry();
        }
    }
}

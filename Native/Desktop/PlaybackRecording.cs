using ChipLab.Silicon;
using System.Diagnostics;
using System.Text.Json;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Sample the live dispatcher playback. Frames are the unmodified WPF
    // content of this process only. No screenshot of the Windows desktop.
    async Task RecordPlayback(Action<bool,string> check,Func<string,Task> frame,Func<Task> layout){
        bool lesson=App.TestArgs.Contains("narrated");
        FrameHost.Height=967;FrameHost.Width=1552;
        if(lesson)InstallLoadLesson();
        else{
            var demo=Asm.Demos[0];LoadProgram(Asm.Compile(demo.Source),demo.Title);
            ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,4);ReadAs(Audience.Learn);
            await layout();QuadFit(4);speed=1;playUnit=0;SetTraceMode(quad!,TraceView.Dependency);
        }
        await layout();scene.FocusTarget("");notice.Visibility=Visibility.Collapsed;
        string path=Path.Combine(App.Capture!,"timestamps.jsonl");
        File.WriteAllText(path,"");
        int ordinal=0;bool busy=false;
        var timer=lesson?lessonClock:play;
        int expected=lesson?9:31;
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var time=Stopwatch.StartNew();
        async void CapturePoint(object? sender,EventArgs e){
            if(busy){done.TrySetException(new InvalidOperationException("样本重叠，请降低录制负荷。"));return;}
            busy=true;
            try{
                int id=ordinal++;
                var moment=time.Elapsed.TotalMilliseconds;
                if(lesson)check(Tour is {} active&&active.Index==id&&OnLessonStep(active),"lesson timer "+id);
                else check(C.Cycle==1+id/6&&C.Scope==id%6&&C.Retired==id/6,"dispatcher step "+id);
                if(id==expected-1){Stop();Sync();}
                string label=$"live-{id:D2}";
                var before=(C.Cycle,C.Scope,F.Revision);
                await frame(label);
                check(before==(C.Cycle,C.Scope,F.Revision),"captured intact "+label);
                File.AppendAllText(path,JsonSerializer.Serialize(new{label,ms=moment,elapsed=time.Elapsed.TotalMilliseconds,
                    cycle=C.Cycle,scope=C.Scope,high=F.High,commit=C.Retired,clock=PlaybackTime(),site=SiteTag(quad!),
                    tier=volume?.Tier,mode=AudienceLabel,actor=lesson?"lessonClock":"play"})+"\n");
                if(id==expected-1)done.TrySetResult();
            }catch(Exception ex){done.TrySetException(ex);}
            finally{busy=false;}
        }
        try{
            timer.Tick+=CapturePoint;
            if(lesson)ToggleExplanations();else TogglePlay();
            CapturePoint(null,EventArgs.Empty);
            await done.Task.WaitAsync(TimeSpan.FromSeconds(70));
            check(ordinal==expected&&F.Gpr(16)==42&&F.Gpr(10)==21&&F.Gpr(8)==32,"uncut run through the add result");
            check(true,"REEL COMPLETE");
        }finally{timer.Tick-=CapturePoint;Stop();}
    }
}

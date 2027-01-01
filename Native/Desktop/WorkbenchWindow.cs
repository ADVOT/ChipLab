namespace ChipLab.Desktop;

// A Shell owns the simulation, camera and controls. A window owns the native
// frame. Guided practice adds a second *page* to that frame, never a second HWND.
internal sealed class WorkbenchWindow : Window
{
    readonly Grid pages=new();
    internal Shell Experiment {get;private set;}=null!;
    internal bool Mounted=>Experiment!=null;
    internal Board3D.Kit BoardKit {get;private set;}=null!;
    internal long SplashTick,ModelTick,MachineTick,MountTick;
    bool closed;
    internal Action<Shell>? ObserveBoard;
    internal Shell? Practice {get;private set;}
    Shell? history;
    internal Shell Current=>history??Practice??Experiment;
    public WorkbenchWindow(bool defer=false){
        Title="ChipLab   ·   计算机组成实验室";
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        MinWidth=1060;MinHeight=676;
        Width=Math.Clamp(SystemParameters.WorkArea.Width*.96,MinWidth,1620);
        Height=Math.Clamp(SystemParameters.WorkArea.Height*.966,MinHeight,1040);
        if(SystemParameters.WorkArea.Width<1230||SystemParameters.WorkArea.Height<772)WindowState=WindowState.Maximized;
        Background=B(Bg);FontFamily=Body;
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
        PreviewKeyDown+=(_,e)=>{if(Mounted)Current.KeyboardCommand(this,e);};
        SourceInitialized+=(_,_)=>Shell.ColorTitleBar(this);
        Closing+=(_,_)=>{if(Mounted)Current.LeaveCourse();};
        Closed+=(_,_)=>{
            closed=true;
            history?.ReleasePage();
            Practice?.ReleasePage();
            Experiment?.ReleasePage();
        };
        if(!defer)Mount(Board3D.ReadKit(),null);
    }
    void Mount(Board3D.Kit kit,Computer? machine){
        BoardKit=kit;
        Experiment=new Shell(this,machine);
        Experiment.ApplyChrome();
        pages.Children.Add(Experiment);
        ObserveBoard?.Invoke(Experiment);ObserveBoard=null;
        Content=pages;
        MountTick=System.Diagnostics.Stopwatch.GetTimestamp();
    }
    // Show the actual application HWND once. The first visual may be painted
    // while the board and simulator are still reading their source data.
    // Never block the board on optional artwork, GDS, a timer or an animation.
    internal async Task Present(){
        if(App.Testing){Mount(Board3D.ReadKit(),null);Show();return;}
        bool paper=LightMode;
        long Now()=>System.Diagnostics.Stopwatch.GetTimestamp();
        var machine=Task.Run(()=>{var value=Shell.PrepareInitialMachine(paper);MachineTick=Now();return value;});
        var model=Task.Run(()=>{var value=Board3D.ReadKit();ModelTick=Now();return value;});
        Shell.PrefetchBoard(this);
        var intro=new OpeningView();
        intro.Report(model.IsCompletedSuccessfully,machine.IsCompletedSuccessfully);
        Content=intro;
        var first=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Painted(object? sender,EventArgs e){
            ContentRendered-=Painted;SplashTick=Now();
            if(App.Observation is {} folder&&App.TestArgs.Contains("launch-photo"))intro.Capture(folder);
            first.TrySetResult();
        }
        ContentRendered+=Painted;
        Closed+=Finish;
        void Finish(object? sender,EventArgs e)=>first.TrySetResult();
        Show();
        await first.Task;
        Closed-=Finish;
        if(!closed&&(!model.IsCompleted||!machine.IsCompleted)){
            await Task.WhenAny(model,machine);
            if(!closed)intro.Report(model.IsCompletedSuccessfully,machine.IsCompletedSuccessfully);
        }
        try{await Task.WhenAll(model,machine);}
        catch when(closed){return;}
        if(closed)return;
        intro.Report(true,true);
        Mount(await model,await machine);
    }
    // A snapshot or an independent guided simulation can cover the lab or
    // completed lesson. The owning page retains its exact machine and lenses.
    internal void ShowSnapshot(Shell owner,Shell page){
        if(history!=null||Current!=owner||page.FrameHost!=this||page==owner)return;
        history=page;
        page.ApplyChrome();owner.Visibility=Visibility.Hidden;
        pages.Children.Add(page);
    }
    internal void CloseSnapshot(Shell page){
        if(history!=page)return;
        page.ReleasePage();
        pages.Children.Remove(page);
        history=null;
        Current.Visibility=Visibility.Visible;
        Current.ResumeExperiment();
    }
    internal void EnterPractice(Shell page){
        if(history!=null||Practice!=null||page.FrameHost!=this||page==Experiment)return;
        Practice=page;page.ApplyChrome();
        // Keep the exact page and its layout alive. Inactive controls are neither
        // hit-testable nor in the keyboard tab sequence.
        Experiment.Visibility=Visibility.Hidden;
        pages.Children.Add(page);
    }
    internal void ExitPractice(Shell page){
        if(history!=null||page!=Practice)return;
        page.ReleasePage();
        pages.Children.Remove(page);
        Practice=null;
        Experiment.Visibility=Visibility.Visible;
        Experiment.ResumeExperiment();
    }
}

// Route each file picker through the window that hosts its page. This keeps
// the existing experiment and data-export code independent of the page stack.
internal static class WorkbenchDialogs
{
    internal static bool? ShowDialog(this Microsoft.Win32.CommonDialog dialog,Shell page)
        =>dialog.ShowDialog(page.FrameHost);
}

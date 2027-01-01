using System.Globalization;
using System.Windows.Interop;

namespace ChipLab.Desktop;
public partial class App:Application
{
    internal static readonly long BootTime=System.Diagnostics.Stopwatch.GetTimestamp();
    static App(){
        // The recorder owns only this off-screen window. Allow its WPF
        // composition to continue if the display disappears during a run.
        // Do not change the renderer, user preferences or machine settings.
        if(Environment.GetCommandLineArgs().ElementAtOrDefault(1) is "--observe-continuity" or "--observe-navigation" or "--observe-journey")
            AppContext.SetSwitch("Switch.System.Windows.Media.ShouldRenderEvenWhenNoDisplayDevicesAreAvailable",true);
    }
    public static readonly string Data=AppContext.BaseDirectory;
    public static readonly string ModelFolder=Path.Combine(Data,"Models");
    public static readonly string Evidence=Path.Combine(Data,"Evidence");
    public static readonly string SettingsDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ChipLab");
    public static string? Capture;
    public static bool Testing=>Capture!=null;
    // The animation observer does not set Capture or change the render mode.
    public static string? Observation;
    public static string TestName="";
    public static string[] TestArgs=[];
    public static bool AntennaOnly,PropertiesOnly,EpcOnly,StaOnly,TreeOnly,ReachOnly,CarrierOnly,CompareOnly,LocalOnly,LiveOnly,FilesOnly,ScopeOnly,SystemOnly,LogicOnly,ProbeOnly,WalkOnly,ClockOnly,QuadOnly,ReplayOnly;
    protected override async void OnStartup(StartupEventArgs e){
        base.OnStartup(e);
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("zh-CN");
        TestName=e.Args.FirstOrDefault()??"";TestArgs=e.Args.Skip(2).ToArray();
        AntennaOnly=TestName=="--capture-jump";
        PropertiesOnly=e.Args.FirstOrDefault()=="--capture-contract";
        EpcOnly=e.Args.FirstOrDefault()=="--capture-epc";
        StaOnly=e.Args.FirstOrDefault()=="--capture-sta";
        TreeOnly=e.Args.FirstOrDefault()=="--capture-tree";
        ReachOnly=e.Args.FirstOrDefault()=="--capture-reach";
        CarrierOnly=e.Args.FirstOrDefault()=="--capture-carrier";
        CompareOnly=e.Args.FirstOrDefault()=="--capture-compare";
        LocalOnly=e.Args.FirstOrDefault()=="--capture-local";
        LiveOnly=e.Args.FirstOrDefault()=="--capture-live";
        FilesOnly=e.Args.FirstOrDefault()=="--capture-files";
        ScopeOnly=e.Args.FirstOrDefault()=="--capture-silicon";
        ReplayOnly=e.Args.FirstOrDefault() is "--capture-replay" or "--capture-replay-logic";
        LogicOnly=e.Args.FirstOrDefault() is "--capture-system-logic" or "--capture-replay-logic";
        SystemOnly=LogicOnly||e.Args.FirstOrDefault()=="--capture-system";
        ProbeOnly=e.Args.FirstOrDefault()=="--capture-probes";
        WalkOnly=e.Args.FirstOrDefault()=="--capture-walk";
        ClockOnly=e.Args.FirstOrDefault()=="--capture-clock";
        QuadOnly=e.Args.FirstOrDefault()=="--capture-quad";
        if(TestName is "--capture-focus" or "--capture-map" or "--capture-bench" or "--capture-spatial" or "--capture-space" or "--capture-volume" or "--capture-machine" or "--capture-course" or "--capture-notch" or "--capture-padring" or "--capture-flight" or "--capture-lesson" or "--capture-fault"||AntennaOnly||PropertiesOnly||EpcOnly||StaOnly||TreeOnly||ReachOnly||CarrierOnly||CompareOnly||LocalOnly||LiveOnly||FilesOnly||e.Args.FirstOrDefault()=="--atlas-images"||ReplayOnly||QuadOnly||ClockOnly||WalkOnly||ProbeOnly||ScopeOnly||SystemOnly||e.Args.FirstOrDefault() is "--capture" or "--layout-output"){
            Capture=Path.GetFullPath(e.Args[1]);Directory.CreateDirectory(Capture);
            RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
        }
        if(TestName is "--observe-navigation" or "--observe-continuity" or "--observe-journey"&&e.Args.Length>=2){
            Observation=Path.GetFullPath(e.Args[1]);Directory.CreateDirectory(Observation);
        }
        if(Environment.GetEnvironmentVariable("CHIPLAB_WARP")=="1")
            RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
        DispatcherUnhandledException+=(_,ev)=>{Fatal(ev.Exception);ev.Handled=true;};
        try{
            if(e.Args.FirstOrDefault()=="--atlas-images"){
                Optics.Catalog(Capture!,e.Args[2..]);Shutdown(0);return;
            }
            if(e.Args.FirstOrDefault()=="--layout-output"){
                Optics.Export(Capture!,e.Args[2..]);Shutdown(0);return;
            }
            Paint.SetTheme(Testing||TestName is "--observe-continuity" or "--observe-journey"?TestArgs.Contains("paper"):Paint.SavedLight(),false);
            var w=new WorkbenchWindow(defer:true);
            MainWindow=w;
            if(Testing||Observation!=null){
                w.ShowActivated=false;w.ShowInTaskbar=false;w.WindowState=WindowState.Normal;
                w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-23000;w.Top=-23000;
                w.Width=1596;w.Height=1010;
            }
            if(Observation is {} dest){
                bool small=TestArgs.Contains("narrow");
                w.Width=small?1080:1240;w.Height=small?694:784;
                if(TestName=="--observe-journey"){
                    if(!small&&TestArgs.Contains("flight")){w.Width=1454;w.Height=908;}
                    w.ObserveBoard=page=>w.ContentRendered+=page.BeginJourneyReview;
                }else if(TestName=="--observe-continuity"){
                    if(!small){w.Width=1454;w.Height=908;}
                    w.ObserveBoard=page=>w.ContentRendered+=page.BeginContinuityFilm;
                }else w.ObserveBoard=page=>w.ContentRendered+=page.BeginNavigationReview;
            }
            await w.Present();
        }catch(Exception ex){Fatal(ex);}
    }
    public void Fatal(Exception ex){
        string folder=Capture??Observation??SettingsDir;
        Directory.CreateDirectory(folder);
        File.AppendAllText(Path.Combine(folder,"ChipLab-error.log"),DateTime.Now+"\n"+ex+"\n");
        if(Capture==null&&Observation==null)MessageBox.Show("程序暂停。错误信息已存到 "+folder+"\n"+ex.Message,"ChipLab",MessageBoxButton.OK,MessageBoxImage.Error);
        Shutdown(1);
    }
}

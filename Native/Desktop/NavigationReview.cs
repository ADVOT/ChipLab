using System.Diagnostics;
using System.Text.Json;
using System.Windows.Interop;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Exercise the retained real buttons while Windows animations are enabled.
    // The observer never advances the simulated computer. A second process can
    // acquire the contents of this HWND only, without touching the desktop.
    internal async void BeginNavigationReview(object? sender,EventArgs e){
        FrameHost.ContentRendered-=BeginNavigationReview;
        try{await CheckNavigation(App.Observation!);Application.Current.Shutdown(0);}
        catch(Exception ex){((App)Application.Current).Fatal(ex);}
    }
    double[][] NavigationTargets()=>deviceTabs.Values.Select(b=>{
        var p=b.TranslatePoint(default,content);
        return new[]{p.X,p.Y,b.ActualWidth,b.ActualHeight};
    }).ToArray();
    bool NavigationHits(){
        foreach(var tab in deviceTabs.Values){
            var p=tab.TranslatePoint(new(tab.ActualWidth/2,tab.ActualHeight/2),content);
            if(content.InputHitTest(p) is not DependencyObject v||v!=tab&&!tab.IsAncestorOf(v))return false;
        }
        return true;
    }
    void InvokeDestination(Area target){
        var peer=new ButtonAutomationPeer(deviceTabs[target]);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)!).Invoke();
    }
    async Task CheckNavigation(string folder){
        static void Ensure(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
        string FileAt(string name)=>Path.Combine(folder,name);
        Ensure(!App.Testing&&SystemParameters.ClientAreaAnimation,"Use normal animation mode with Windows animations enabled.");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var dpi=VisualTreeHelper.GetDpi(content);
        var reference=NavigationTargets();
        int cycle=C.Cycle,retired=C.Retired;long revision=F.Revision;
        var pose=(stackPan,stackYaw,stackPitch,stackScale);
        bool dragged=false;int unfolds=0,commands=0,frames=0;
        string segment="board";double min=1;
        HashSet<string> issued=[];
        var list=new List<string>();
        var clock=Stopwatch.StartNew();
        void Note(string type){
            var boxes=NavigationTargets();
            bool stable=reference.SelectMany(a=>a).SequenceEqual(boxes.SelectMany(a=>a));
            bool front=sceneFrame.Opacity==1;
            bool aligned=space!=SpaceMode.Stack||!dragged||Spread==1&&pose==(stackPan,stackYaw,stackPitch,stackScale);
            bool idle=!play.IsEnabled&&C.Cycle==cycle&&C.Retired==retired&&F.Revision==revision;
            min=Math.Min(min,Spread);
            if(!front||!aligned||!idle||!stable)issued.Add($"{segment} / {type} brightness={front} pose={aligned} idle={idle} targets={stable}");
            var p=sceneFrame.TranslatePoint(default,content);
            list.Add(JsonSerializer.Serialize(new{type,segment,qpc=Stopwatch.GetTimestamp(),ms=clock.Elapsed.TotalMilliseconds,
                area=area.ToString(),layout=quadOpen?space.ToString():"standalone",spread=Spread,alpha=sceneFrame.Opacity,
                cycle=C.Cycle,retired=C.Retired,revision=F.Revision,high=F.High,dragged,stable,front,aligned,idle,
                boxes,scene=new[]{p.X,p.Y,sceneFrame.ActualWidth,sceneFrame.ActualHeight},
                pose=new[]{stackPan.X,stackPan.Y,stackYaw,stackPitch,stackScale}}));
        }
        void PaintTick(object? s,EventArgs eventArgs){frames++;Note("render");}
        var hwnd=new WindowInteropHelper(FrameHost).Handle.ToInt64();
        using var stream=ObserverSurface.Create(content,scene);
        var machine=new{surface=stream?.Description,pid=Environment.ProcessId,hwnd,frequency=Stopwatch.Frequency,dpi=dpi.DpiScaleX,
            app=Environment.ProcessPath,testing=App.Testing,animated=SystemParameters.ClientAreaAnimation,
            viewport=new[]{content.ActualWidth,content.ActualHeight},targets=reference,tabs=deviceTabs.Keys.Select(a=>a.ToString()).ToArray()};
        File.WriteAllText(FileAt("window.json"),JsonSerializer.Serialize(machine));
        if(App.TestArgs.Contains("recorder")){
            for(int n=0;n<750&&!File.Exists(FileAt("ready"));n++)await Task.Delay(40);
            Ensure(File.Exists(FileAt("ready")),"The window-specific recorder did not attach.");
        }
        async Task Visit(string part,Area dest,int delay){
            segment=part;Note("click");commands++;
            InvokeDestination(dest);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            content.UpdateLayout();
            if(pendingEntry!=null){await entering;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);content.UpdateLayout();}
            Ensure(area==dest&&NavigationHits(),"Button target "+part);
            if(HasLayers)Ensure(quadOpen&&space==SpaceMode.Stack,"Expanded view "+part);
            Note("entered");await Task.Delay(delay);Note("settled");
        }
        CompositionTarget.Rendering+=PaintTick;
        try{
            Note("ready");await Task.Delay(350);
            await Visit("intro",Area.Cpu,700);
            Ensure(Spread==1,"Opening animation did not settle");
            MoveStack(new(19,-12),true);MoveStack(new(27,-13),false);QuadWheel(new(311,272),1);
            pose=(stackPan,stackYaw,stackPitch,stackScale);dragged=true;
            await Task.Delay(215);Note("dragged");
            foreach(var (word,delay) in new[]{("slow",490),("repeat",420),("fast",128),("rapid",145)}){
                int i=0;
                foreach(var target in new[]{Area.Cache,Area.Cpu,Area.Ram,Area.Cpu}){
                    await Visit(word+(++i),target,delay);
                    if(Spread!=1)unfolds++;
                }
            }
            await Visit("timing",Area.Time,300);
            await Visit("board-again",Area.Board,260);
            await Visit("reopen",Area.Cpu,450);
            Note("end");
        }finally{
            CompositionTarget.Rendering-=PaintTick;
            File.WriteAllLines(FileAt("navigation.jsonl"),list);
            File.WriteAllText(FileAt("result.json"),JsonSerializer.Serialize(new{machine,commands,frames,min,unfolds,issued}));
        }
        Ensure(issued.Count==0&&unfolds==0&&min<.99&&frames>4,"Navigation evidence "+string.Join(" / ",issued.Take(2))+" min "+min+" frames "+frames);
        // Stop recording the client first. Exercise the real WPF style
        // changes with a hidden HWND so this test never covers another app.
        await Task.Delay(230);
        var style=(FrameHost.WindowState,FrameHost.WindowStyle,FrameHost.ResizeMode,FrameHost.Topmost);
        var old=space;
        FrameHost.Hide();ToggleImmersion();
        bool full=immersive&&space==SpaceMode.Full&&FrameHost.WindowState==WindowState.Maximized&&FrameHost.WindowStyle==WindowStyle.None;
        ToggleImmersion();
        Ensure(!immersive&&space==old&&style==(FrameHost.WindowState,FrameHost.WindowStyle,FrameHost.ResizeMode,FrameHost.Topmost),"restore normal window");
        // The original window remains beyond the desktop and never activates.
        Ensure(FrameHost.Left<0&&FrameHost.Top<0&&!FrameHost.ShowActivated,"isolated window");
        FrameHost.Show();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        content.UpdateLayout();var endTargets=NavigationTargets();
        bool matches=reference.SelectMany(x=>x).SequenceEqual(endTargets.SelectMany(x=>x));
        bool hit=NavigationHits();
        File.WriteAllText(FileAt("immersion.json"),JsonSerializer.Serialize(new{
            full,hiddenDuringMaximize=true,matches,hit,targets=endTargets,clock=C.Cycle,F.Revision,retired=C.Retired,style=FrameHost.WindowStyle.ToString(),restored=space.ToString()}));
        Ensure(full&&hit&&matches&&C.Cycle==cycle&&F.Revision==revision,"normal navigation after F11");
        await Task.Delay(70);
    }
}

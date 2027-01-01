using System.Windows.Automation;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // One set of retained WPF targets. The path, editor, inspector and local
    // toolbar can all change their desired width without moving this rail.
    readonly Dictionary<Area,Button> deviceTabs=[];
    Button backDevice=null!;
    (SpaceMode Layout,int Focus)? returnDeck;

    StackPanel DeviceNavigation(){
        var bar=Row();
        backDevice=Btn("",Up,"back","返回上一级 · Esc",flat:true);
        backDevice.Width=31;backDevice.Height=30;backDevice.Padding=new(4);
        AutomationProperties.SetAutomationId(backDevice,"nav-Back");
        bar.Children.Add(backDevice);
        foreach(var device in new[]{Area.Board,Area.Cpu,Area.Cache,Area.Ram,Area.Time}){
            Button tab=Btn(Label(device),()=>NavigateDevice(device),tip:"查看"+Label(device)+"，保留执行位置",flat:true);
            AutomationProperties.SetAutomationId(tab,"nav-"+device);
            tab.Width=device==Area.Cache?58:46;tab.Height=32;tab.Padding=new(2,3,2,3);
            tab.BorderThickness=new(0,0,0,2);
            deviceTabs.Add(device,tab);bar.Children.Add(tab);
        }
        MarkDestination();
        return bar;
    }
    void MarkDestination(){
        if(deviceTabs.Count==0)return;
        backDevice.Visibility=area==Area.Board?Visibility.Hidden:Visibility.Visible;
        foreach(var (zone,tab) in deviceTabs){
            bool here=zone==area,locked=C.Isolated&&zone==Area.Cpu;
            tab.IsEnabled=!locked;
            tab.ToolTip=locked?"Cache 独立实验不含执行核心。请先切换机器。":
                here?Label(zone)+" · 当前设备":"查看"+Label(zone)+"，保留执行位置";
            tab.Background=here?B(NavFill):Brushes.Transparent;
            tab.BorderBrush=here?B(Nav):Brushes.Transparent;
            var name=(TextBlock)((StackPanel)tab.Content).Children[0];
            name.Foreground=B(locked?Dim:here?Nav:Sub);
            name.FontWeight=here?FontWeights.SemiBold:FontWeights.Normal;
        }
    }
    void NavigateDevice(Area destination){
        if(!RequestBoard(destination,false))NavigateReady(destination);
    }
    void NavigateReady(Area destination){
        if(destination==Area.Cpu&&C.Isolated)return;
        if(destination==area){
            if(quadOpen&&quad?.Diagram==true&&Atlas.Path.Count>1)ChartHome(Atlas);
            return;
        }
        if(quadOpen&&HasLayers)
            returnDeck=(space==SpaceMode.Full?priorSpace:space,lead);
        if(destination==Area.Board)returnDeck=null;
        bool fromBoard=area==Area.Board;
        ChangeView(destination);
        if(!HasLayers||Glass==null)return;
        if(!fromBoard&&returnDeck is {} saved)SetSpace(saved.Layout,saved.Focus);
        else SetSpace(SpaceMode.Stack,4);
    }
}

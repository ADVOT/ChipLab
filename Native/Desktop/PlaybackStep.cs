using System.Windows.Automation;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // The unit and the speed are independent. Selecting a unit never clocks the machine.
    readonly Dictionary<string,FrameworkElement> coachTargets=[];
    void BindPlaybackTargets(StackPanel row){
        string[] ids=["reset","undo","back","play","next","clock","edge","commit"];
        for(int i=0;i<ids.Length;i++){
            var target=(FrameworkElement)row.Children[i];
            coachTargets[ids[i]]=target;
            AutomationProperties.SetAutomationId(target,"transport-"+ids[i]);
        }
        coachTargets["unit"]=unitWrap;coachTargets["speed"]=speedWrap;
    }
    string playCaption="";
    string PlaybackLabel=>play.IsEnabled||lessonClock.IsEnabled?"暂停":C.End&&!(playUnit==2&&F.High)?"重播":"播放";
    void RefreshPlayButton(bool playing){
        playCaption=PlaybackLabel;
        string hint=playing?"暂停在当前画面":playCaption=="重播"?"已结束，从头播放当前程序或请求序列":"按所选步长开始播放";
        playWrap.Child=Btn(playCaption,TogglePlay,playing?"pause":"play",hint+" · 空格 / F5",accent:true);
    }
    string StepAction(int unit)=>unit switch{
        0=>"看路径",1=>"走时钟",2=>"看边沿",_=>C.Isolated?"到请求":"到提交"
    };
    string StepExplanation(int unit)=>unit switch{
        0 when C.Isolated=>"逐个看拆地址、查标签、选路、读写和更新排名，经过上升沿才进入下一次访问。",
        0 when C.Piped=>"在同一拍看各级和上升沿。各级可能是不同指令。追踪单条指令时优先跟随它。",
        0=>"在同一拍看 IF、ID、EX、MEM、WB，再看上升沿。适合沿着原图读一条指令。",
        1 when C.Isolated=>"一次处理一个请求。每次停在下一次访问的起点。",
        1 when C.Piped=>"前进一个时钟，五级一起推进。遇到气泡或停顿，可能没有指令提交。",
        1=>"一次推进一个时钟，直接到下一拍，一般回到 IF 取指。适合看整拍变化。",
        2=>"依次走上升沿、下降沿。上升沿采样，下降沿不重复提交。用 F9 单独走一沿。",
        _ when C.Isolated=>"一次完成一个请求。这里没有 CPU 指令，可对照命中与替换。",
        _ when C.Piped=>"运行到下一条有效提交，可能跨多拍。遇断点、追踪结束或单次满 64 拍会先停下。",
        _=>"跳到下一次有效提交后，通常又停在 IF 取指。PC 会变，亮起的线路可能很像。"
    };
    string StepAdvice()=>C.End?"已经结束。点重播可从头运行。":
        tracked!=0?"正在追踪同一条动态指令。按 T 可取消。":StepExplanation(playUnit);
    void SelectIncrement(int n){
        if(n<0||n>=increments.Length)return;
        playUnit=n;RefreshPlayer();stageStrip.InvalidateVisual();scene.InvalidateVisual();
        if(C.End&&play.IsEnabled&&!(playUnit==2&&F.High))Stop();
        string tip=C.End&&!(playUnit==2&&F.High)?"已结束，点重播从头看":tracked!=0?"追踪中，按 T 可取消":
            n==0?"每次移动一个观察点":n==1?"一次走一拍":n==2?"上升沿与下降沿交替":C.Isolated?"一次完成一个请求":
            C.Piped?"一次运行到下次提交":"提交后回到取指。想看中间路径，选逐步";
        if(training==null)Notify(increments[n]+"  ·  "+tip);
        scene.Focus();CheckPracticeStep();
    }
    void RefreshUnit(){
        var button=Btn(increments[playUnit],()=>SelectIncrement((playUnit+1)%increments.Length),
            tip:StepExplanation(playUnit)+"\n点击切到「"+increments[(playUnit+1)%increments.Length]+"」，点右边箭头查看全部步长。");
        button.Padding=new(9,5,8,5);button.Height=32;
        var more=Btn("",StepPicker,"down","选择步长，比较逐步、逐拍、单沿和逐条");
        more.Height=32;more.Width=27;more.Padding=new(3);more.Margin=new(-1,0,0,0);
        var details=Txt(" · "+StepAction(playUnit),11.8,Sub);
        details.Visibility=ActualWidth<1160?Visibility.Collapsed:Visibility.Visible;
        ((StackPanel)button.Content).Children.Add(details);
        if(playUnit!=0){button.BorderBrush=more.BorderBrush=B(NavLine);button.Background=B(NavFill);}
        AutomationProperties.SetAutomationId(button,"transport-unit");
        AutomationProperties.SetAutomationId(more,"transport-unit-list");
        AutomationProperties.SetName(button,increments[playUnit]+"，"+StepAction(playUnit)+"。点击切换步长");
        unitWrap.Child=Row(button,more);
        coachTargets["unitLabel"]=button;coachTargets["unitList"]=more;coachTargets["stepInfo"]=details;
    }
    void StepPicker(){
        var p=Sheet("每次前进多远？","播放、下一步和左右方向键共用这个步长。倍速只改变停留时间。打开这里会暂停，选好后按播放继续。",615);
        for(int j=0;j<increments.Length;j++){
            int n=j;
            string shortcut=n==0?"适合第一次使用":n==1?"F10":n==2?"F9":"F12";
            SheetLink(p,$"{increments[n]}    {StepAction(n)}     ·     {shortcut}",StepExplanation(n),()=>{
                CloseSheet();SelectIncrement(n);
            },n==playUnit);
        }
        if(tracked!=0)DocLine(p,"指令追踪中","追踪会跟随同一条动态指令。按 T 退出追踪后，再逐个浏览流水级。",Gold);
        if(training==null)SheetLink(p,"跟着做一次","在独立窗口里把逐条改成逐步，跟着 lw 从取指走到写回。",()=>BeginPractice(0,0));
    }
}

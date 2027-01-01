using ChipLab.Silicon;
using System.Windows.Automation;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    Button TutorEntry(){
        var b=Btn("新手教程",Help,"tutor","认识按钮、动手练习、诊断与操作速查 · F1");
        b.Background=B(NavFill);b.BorderBrush=B(NavLine);
        AutomationProperties.SetAutomationId(b,"onboarding");
        coachTargets["help"]=b;
        return b;
    }
    Grid? welcome;
    bool AskFirstTime=>training==null&&ReferenceEquals(FrameHost,Application.Current.MainWindow)&&
        FrameHost.Experiment==this&&(App.Observation==null||App.TestName=="--observe-journey"&&App.TestArgs.Contains("first-visit"))&&
        (!App.Testing||App.TestArgs.Contains("tutorial"))&&
        !Progress.Answered;
    void OfferWelcome(){
        if(!AskFirstTime||welcome!=null)return;
        Stop();
        main.IsEnabled=false;
        var shade=welcome=new Grid{Background=new SolidColorBrush(Color.FromArgb(LightMode?(byte)122:(byte)158,3,9,15))};
        AutomationProperties.SetAutomationId(shade,"first-visit");
        AutomationProperties.SetName(shade,"第一次使用 ChipLab");
        KeyboardNavigation.SetTabNavigation(shade,KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(shade,KeyboardNavigationMode.Cycle);
        content.Children.Add(shade);
        var intro=new StackPanel();
        var mark=Row(Icon("tutor",21,Mint),Txt("ChipLab    /    开始使用",13.5,Mint,true).Margin(10));
        intro.Children.Add(mark);
        intro.Children.Add(Txt("你熟悉 ChipLab 的操作吗？",25,Bright,true).Margin(0,18,0,8));
        intro.Children.Add(Para("跟着亮框，从主板点进 CPU，看看一条指令怎样把数据写进寄存器。",14,Sub));
        var choices=GridOf([-1,12,-1],[44]);
        var learn=Btn("不熟悉，带我练习",()=>AnswerWelcome(true),"right","在当前界面开始第一课",true);
        var skip=Btn("熟悉，直接使用",()=>AnswerWelcome(false),tip:"留在主板，之后也可按 F1 打开教程");
        AutomationProperties.SetAutomationId(learn,"welcome-start");
        AutomationProperties.SetAutomationId(skip,"welcome-skip");
        choices.Add(learn);choices.Add(skip,2);
        intro.Children.Add(choices.Margin(0,25,0,18));
        intro.Children.Add(Rule());
        var foot=Row(Badge("F1",Nav,NavFill),Txt("随时打开教程。按 ? 认识按钮，Esc 返回。",12.4,Sub).Margin(10));
        intro.Children.Add(foot.Margin(0,15,0,0));
        var card=Box(intro,Pane,Line2,10,new(30,26,30,21));
        card.Width=496;card.CornerRadius=new(10);card.HorizontalAlignment=HorizontalAlignment.Center;
        card.VerticalAlignment=VerticalAlignment.Center;
        shade.Children.Add(card);
        if(!App.Testing&&SystemParameters.ClientAreaAnimation)Fade(card,150);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{if(welcome==shade&&IsVisible)learn.Focus();});
    }
    void AnswerWelcome(bool practice){
        if(welcome==null)return;
        content.Children.Remove(welcome);welcome=null;main.IsEnabled=true;
        Progress.Answered=true;SaveProgress();
        if(practice)BeginPractice(0,0);
        else scene.Focus();
    }
    string TutorStatus(){
        string where=C.End?"已结束":F.High?"时钟高电平":C.Sampling?"沿前采样":C.Isolated?cachePhases[C.Scope]:
            Computer.Stages[focusStage]+" "+Computer.StagesZh[focusStage];
        string count=C.Isolated?$"已完成 {C.History.Count}/{C.Requests.Count} 次请求":$"已提交 {C.Retired} 条";
        return $"{ModeName}    /    C{C.Cycle}    /    {where}    /    {count}    /    {increments[playUnit]}";
    }
    string Headline(){
        if(C.End&&F.High&&playUnit==2)return "最后一次采样已完成。再走一个下降沿即可回到低电平。";
        if(C.End)return C.Isolated?"请求全部完成。可以重播，或编辑请求队列。":"程序已结束。重播从第一条开始，回退可看最后一次计算。";
        if(quad?.Main.Wave!=null)return "正在回放沿内事件。方括号逐组移动，返回稳态再跟随指令。";
        if(storage!=null)return "切换输入、传输门、保持和输出只换观察位置。按 F9 才走时钟。";
        if(tracked!=0)return "正在追踪 #"+tracked+"。跟随动态指令，按 T 可退出追踪。";
        if(quadOpen&&!following)return "当前目标已锁定。时钟前进时仍可能看着同一只器件。";
        if(!C.Piped&&!C.Isolated&&playUnit!=0)return "当前是"+increments[playUnit]+"。每次都可能回到 IF 取指，改为逐步可以看中间路径。";
        if(C.Piped)return "同一拍的各级可以是不同指令。用 T 追踪，F10 走一拍。";
        return C.Isolated?"逐步读一次访问，用 F12 完成一个请求。":"按 → 顺看各观察点，F10 前进一拍。";
    }
    void Help(){
        bool running=play.IsEnabled;
        PausePracticeShow();
        var p=Sheet("新手教程",width:940,desired:710);
        if(overlay==null)return;
        AutomationProperties.SetAutomationId(overlay,"tutorial-hub");
        var grid=GridOf([-1],[0,0,-1]);
        grid.Height=Math.Max(380,Math.Min(590,ActualHeight-236));
        p.Children.Add(grid);
        var nav=GridOf([0,-1,0],[0]);var tabs=Row();
        var tour=GuideButton("tutorial-buttons",Btn("认识按钮",StartButtonGuide,tip:"在当前画面逐个看按钮作用，点击不执行 · ?"));
        tour.Background=B(NavFill);tour.BorderBrush=B(NavLine);
        nav.Add(tabs);nav.Add(Row(tour.Margin(0,0,6),Btn("指哪讲哪",StartPointerHelp,"probe","回到当前界面，悬停读说明，按 Esc 退出"),
            Btn("操作手册",ReferenceHelp,"book","主板、时钟、四层读图和快捷键 · Shift+F1",flat:true).Margin(6)),2);
        grid.Add(nav);
        var bar=GridOf([-1,0],[0]);
        var status=new StackPanel();
        status.Children.Add(Txt(TutorStatus(),12.4,Nav,true));
        status.Children.Add(Txt(Headline(),12.5,Sub).Margin(0,3,0,0));
        bar.Add(status.Margin(13,8,12,9));
        var head=Hair(bar,new(0,0,0,0),Lift);head.Margin=new(0,12,0,13);grid.Add(head,0,1);
        var page=new Border();grid.Add(page,0,2);
        Button? explain=null;
        void Show(int index){
            if(explain!=null)explain.Visibility=index==1?Visibility.Collapsed:Visibility.Visible;
            tabs.Children.Clear();head.Visibility=index==2?Visibility.Collapsed:Visibility.Visible;
            string[] labels=["动手练习","为什么没动？","操作速查"];
            for(int j=0;j<labels.Length;j++){
                int tab=j;var b=Choice(labels[j],j==index,()=>Show(tab));
                AutomationProperties.SetAutomationId(b,"tutorial-tab-"+j);
                tabs.Children.Add(b.Margin(0,0,4));
            }
            page.Child=index switch{1=>TutorDiagnosis(running),2=>ActionIndex(),_=>LessonList()};
        }
        explain=Btn("检查当前画面",()=>Show(1),"right","查看步长、锁定与时钟状态");
        explain.Margin=new(0,5,10,5);bar.Add(explain,1);Show(0);
        if(!App.Testing)Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{if(tabs.IsVisible)tabs.Children[0].Focus();});
    }
    static ScrollViewer TutorScroll(UIElement view)=>new(){
        Content=view,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled
    };
    UIElement LessonList(){
        var layout=GridOf([254,-1],[-1]);
        var menu=new StackPanel();
        var list=TutorScroll(menu);
        layout.Add(Hair(list,new(0,0,1,0)));
        var detail=new Border{Margin=new(24,1,2,0)};layout.Add(detail,1);
        var choices=new List<Button>();
        void Pick(int n){
            for(int i=0;i<choices.Count;i++){
                choices[i].Background=B(i==n?NavFill:Pane);
                choices[i].BorderBrush=B(i==n?NavLine:Pane);
            }
            var lesson=Lessons[n];bool inLesson=training?.Lesson==n;
            int resume=inLesson?training!.Step:Progress.Lesson==lesson.Id?Bookmark(n):Seen(n)==lesson.Tasks.Length?0:Seen(n);
            var right=GridOf([-1],[0,-1,0]);
            var top=new StackPanel();
            top.Children.Add(Txt($"练习 {n+1:00}     /     {lesson.Tasks.Length} 个动作     ·     "+
                (lesson.Machine==Mode.Cache?"独立 Cache":lesson.Machine==Mode.Pipeline?"流水线":"单周期"),12.2,Mint,true));
            top.Children.Add(Txt(lesson.Title,21,Bright,true).Margin(0,5,0,4));
            top.Children.Add(Para(lesson.Goal,13.1,Sub));
            right.Add(top);
            var steps=new StackPanel();
            for(int j=0;j<lesson.Tasks.Length;j++){
                bool seen=j<Seen(n);
                var r=GridOf([32,-1],[0]);
                r.Add(seen?Icon("check",16,Mint):Txt((j+1).ToString("00"),12.3,Dim,true,true));
                var task=Txt(lesson.Tasks[j].Action,12.9,j==resume?Nav:Sub,j==resume);
                task.ToolTip=lesson.Tasks[j].Hint;r.Add(task,1);
                steps.Children.Add(r.Margin(0,5,0,5));
            }
            right.Add(TutorScroll(steps).Margin(0,10,0,8),0,1);
            var bottom=new StackPanel();bottom.Children.Add(Rule());
            var buttons=Row();
            var start=Btn(inLesson?"回到练习":resume>0?"从第 "+(resume+1)+" 步继续":"开始练习",
                ()=>{if(inLesson)CloseSheet();else BeginPractice(n,resume);},"play","打开练习示例",true);
            AutomationProperties.SetAutomationId(start,"practice-start");buttons.Children.Add(start);
            if(inLesson||resume>0)buttons.Children.Add(Btn("从头练习",()=>BeginPractice(n,0),flat:true).Margin(6));
            buttons.Children.Add(Txt("点亮框内的目标，完成后自动前进",12,Dim).Margin(13));
            bottom.Children.Add(buttons.Margin(0,12,0,7));
            bottom.Children.Add(Txt(training==null?"就在这里练习，退出后恢复当前实验。":"切换章节只换练习示例，退出后恢复原实验。",12.3,Sub));
            right.Add(bottom,0,2);
            detail.Child=right;
        }
        for(int i=0;i<Lessons.Length;i++){
            int index=i;
            var r=GridOf([29,-1,43],[0]);
            r.Add(Txt((i+1).ToString("00"),11.8,Dim,true,true));r.Add(Txt(Lessons[i].Title,13,Bright,true),1);
            var count=Txt($"{Seen(i)}/{Lessons[i].Tasks.Length}",11.7,Seen(i)>0?Mint:Dim,false,true);
            count.HorizontalAlignment=HorizontalAlignment.Right;r.Add(count,2);
            var b=new Button{Content=r,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new(9,8,11,8),Margin=new(0,0,8,2)};
            AutomationProperties.SetName(b,Lessons[i].Title);AutomationProperties.SetAutomationId(b,"practice-"+Lessons[i].Id);
            b.Click+=(_,_)=>Pick(index);menu.Children.Add(b);choices.Add(b);
        }
        int current=training?.Lesson??LastChapter;
        Pick(current);list.Loaded+=(_,_)=>choices[current].BringIntoView();
        return layout;
    }
    UIElement TutorDiagnosis(bool running){
        var p=new StackPanel{Margin=new(0,0,12,0)};
        void Detail(string name,string text,Action? act=null,string label=""){
            var row=GridOf([151,-1,0],[0]);
            row.Add(Txt(name,13,Nav,true));
            row.Add(Para(text,12.8,Sub).Margin(0,0,14),1);
            if(act!=null)row.Add(Btn(label,()=>{CloseSheet();act();},tip:text),2);
            p.Children.Add(row.Margin(1,11,0,11));p.Children.Add(Rule());
        }
        if(C.End){
            string explanation=C.Isolated?"队列已经处理完。可重播，或用 Ctrl+E 编辑请求。":
                $"已提交 {C.Retired} 条，当前没有待执行的有效指令。遇到分支时，提交数可以少于源代码行数。";
            if(F.High)explanation+=" 时钟还在高电平，按 F9 可补一个下降沿。";
            if(C.History.Count>0)Detail("末尾没有新指令",explanation,()=>Run(C.Undo),"退回一拍");
            else Detail("没有待执行内容",explanation);
        }else if(!C.Isolated&&stops.Contains(BreakAddress(F.Pc))){
            Detail("当前位置有取指断点",$"{Hex(F.Pc,4)} 设有断点。播放取到这里会暂停。再点地址可取消，F5 可继续。");
        }else Detail(running?"打开教程时暂停":"先看时钟",running?
            "刚才播放器在运行。打开教程会暂停，退出后可按 F5 继续。":
            "观察 CLK 和已提交数。切观察点时，CLK 可以不变。走一整拍后再检查寄存器与地址。",()=>Run(()=>Forward(true)),"走一拍");
        if(storage!=null)Detail("局部快照",storage.CompareOld?"正在回看沿前快照，主机没有回退。点「沿后」回到当前样本。":
            "四个位置共用同一时刻。点「走上升沿」或按 F9 才改变时钟，切快照只改变局部图。");
        if(tracked!=0)Detail("指令追踪",$"现在跟着 #{tracked} 移动。提交或冲刷后自动暂停。",()=>{tracked=0;Sync();},"取消追踪");
        if(playUnit!=0&&tracked==0){
            Detail("步长是「"+increments[playUnit]+"」",StepExplanation(playUnit)+" 改为逐步会保留当前位置。",()=>SelectIncrement(0),"改为逐步");
            if(C.End&&C.History.Count!=0)Detail("从头看路径","保留程序与已有断点。会复位当前运行历史，从第一步重新播放。",()=>{
                SelectIncrement(0);TogglePlay();
            },"逐步重播");
        }else Detail("当前步长",StepExplanation(playUnit),StepPicker,"比较步长");
        if(quad is {} q){
            if(q.Main.Wave!=null)Detail("沿内事件","当前在回放局部事件。用 [ 和 ] 逐组移动，或结束回放回到稳态。",()=>{q.Main.Wave=null;QuadEventRefresh();},"返回稳态");
            else if(storage==null){
                if(!following)Detail("已锁定目标","手动选中的管子可以一直留在画面里。恢复后会根据当前阶段重选目标。",QuadFollow,"恢复跟随");
                if(!allowMoves)Detail("镜头固定","跟随目标和移动相机可以分开控制。当前允许观察对象改变，但相机不会主动追过去。",ToggleMoves,"允许镜头移动");
                if(!C.Piped&&!C.Isolated&&wholeCycle)Detail("正在看整拍","整拍依赖同时画出多段路径。切回本级更容易辨认当前观察点。",SwitchWindow,"切到本级");
                if(q.Trace!=TraceView.Dependency||volume is {Plain:true})Detail("信号显示",TraceExplanation(q),()=>SetTraceMode(q,TraceView.Dependency),"看数据依赖");
            }
        }
        Detail("试一次完整路径","用练习副本查看 IF、ID、EX、MEM、WB 和上升沿。不会替换当前程序。",()=>BeginPractice(0,0),"查看示例");
        return TutorScroll(p);
    }
}

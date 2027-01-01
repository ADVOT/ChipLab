using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    void StaBudget(Micro m,TimingPaths pack,int k,TimingRoute r){
        var corner=pack.Timing.Header.Corners[k];
        double period=pack.Record.Period;
        var panel=Sheet("裕量怎么算    /    "+r.Test,
            $"{r.Name}    ·    {r.Start}  →  {r.End}    ·    {corner.Name}    ·    {corner.Rc}",960);
        var boxes=GridOf([-1,14,-1],[0]);panel.Children.Add(boxes);
        var left=new StackPanel();var right=new StackPanel();
        boxes.Add(Box(left.Margin(14,9,14,12),Bg,Line,7));
        boxes.Add(Box(right.Margin(14,9,14,12),Bg,Line,7),2);
        void Item(StackPanel parent,string label,double v,string ink=Bright,bool strong=false){
            var row=GridOf([-1,0],[0]);
            row.Add(Txt(label,12.7,ink,strong));
            row.Add(Txt(v.ToString("+0.000000;-0.000000;0.000000")+" ns",13,ink,strong,true),1);
            parent.Children.Add(row.Margin(0,6));
        }
        void Total(StackPanel parent,string label,double v,string c){
            parent.Children.Add(Hair(new Border{Height=1},new(0,1,0,0),Line2).Margin(0,9));
            Item(parent,label,v,c,true);
        }
        bool launch=r.Launch.Length!=0,cap=r.Capture.Length!=0;
        left.Children.Add(Txt("数据什么时候到？",14.3,Ice,true));
        Item(left,launch?"发射时钟至 CLK":"外部输入延迟",r.LaunchTime);
        Item(left,launch?"时钟到 Q":"端口驱动负载",r.Data[0].Delay);
        Item(left,"组合单元",r.Cells-r.Data[0].Delay,Mint);
        Item(left,"数据互连",r.Network,Ice);
        Total(left,"到达时间",r.Arrival,Ice);
        right.Children.Add(Txt("接收端的限制",14.3,Lilac,true));
        Item(right,r.Late?"下一时钟沿":"同一时钟沿",r.Edge);
        Item(right,"捕获时钟至 CLK",r.CaptureTime-r.Edge);
        Item(right,"时钟不确定度",r.Uncertainty);
        double cp=r.Sink.GetValueOrDefault("clock reconvergence pessimism");
        if(cp!=0)Item(right,"时钟公共路径修正",cp);
        Item(right,cap?"库单元"+r.Test+"项":"外部输出约束",r.Sink.Single(k=>k.Key.StartsWith("library ")||k.Key=="output external delay").Value,Gold);
        Total(right,"要求时间",r.Required,Lilac);
        var eq=r.Late?"要求 − 到达":"到达 − 要求";
        panel.Children.Add(Txt($"{r.Test}裕量  =  {eq}  =  {r.Slack:F6} ns",16.4,Mint,true,true).Margin(0,14));
        string rule=r.Category=="reset"?(r.Late?"异步复位的释放应在下一有效时钟沿之前留出恢复时间。":"异步复位的释放不能离本次时钟沿太近。"):
            r.Late?"新数据要在接收沿前稳定下来。到达时间越晚，剩下的建立裕量越少。":"旧数据在接收沿后还要维持一段时间。最早的新数据来得太快，就可能覆盖这一次应当采到的值。";
        panel.Children.Add(Para(rule+"  报告按完整精度计算，各项显示值相加会有舍入差。",13.1,Sub).Margin(0,5));
        var plot=new Sketch{Height=116};panel.Children.Add(plot.Margin(0,12));
        var row=GridOf([0,-1,0,0],[0]);panel.Children.Add(row.Margin(0,7));
        row.Add(Txt("假设周期",13.1,Sub,true).Margin(0,5));
        var slider=row.Add(new Slider{Minimum=.1,Maximum=period*1.2,Value=period,SmallChange=.1,LargeChange=2,
              TickFrequency=.1,IsMoveToPointEnabled=true,IsSnapToTickEnabled=true,VerticalAlignment=VerticalAlignment.Center}.Margin(15,2,15,0),1);
        row.Add(Btn("试短周期",()=>slider.Value=.1).Margin(0,0,7,0),2);
        row.Add(Btn("恢复原周期",()=>slider.Value=period),3);
        var line=Para("",12.8,Sub);panel.Children.Add(line.Margin(0,5));
        void Recalc(){
            double p=slider.Value;
            staTrial=r.AtPeriod(period,p)!.Value;
            double fraction=r.Late?1-(launch?0:.15)-(cap?0:.15):0;
            line.Text=r.Late?$"这条路径每减少 1 ns 周期，裕量减少 {fraction:0.##} ns。外部输入和输出的最大延迟各取周期的 15%。":
                "这里按同沿检查。外部最小延迟为固定值，单独改变时钟周期不会改变这条路径的裕量。";
            plot.InvalidateVisual();
        }
        plot.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            double p=slider.Value;
            double arrival=r.Arrival+(r.Late&&!launch?.15*(p-period):0);
            double required=r.Late?arrival+staTrial:arrival-staTrial;
            double min=Math.Min(0,Math.Min(required,arrival));
            double hi=Math.Max(period*1.2,Math.Max(required,arrival));
            double X(double v)=>19+(v-min)/(hi-min)*(i.W-38);
            double a=X(arrival),b=X(required);
            var ink=staTrial<0?Red:Mint;
            i.T($"T = {p:F2} ns",17,10,14,Bright,true,1);
            i.T($"假设裕量   {staTrial:+0.00000;-0.00000;0} ns",i.W-17,10,14,ink,true,1,0,1);
            i.L(19,67,i.W-19,67,Line2,2);
            i.L(a,67,b,67,ink,5);i.L(a,52,a,72,Ice,2);i.L(b,62,b,82,Lilac,2);
            i.Circle(a,67,4,Ice,Bg);i.Circle(b,67,4,Lilac,Bg);
            i.T($"到达 {arrival:F4} ns",Math.Clamp(a,82,i.W-82),33,12.7,Ice,true,1,0,.5);
            i.T($"要求 {required:F4} ns",Math.Clamp(b,82,i.W-82),86,12.7,Lilac,true,1,0,.5);
        };
        slider.ValueChanged+=(_,_)=>Recalc();Recalc();
        panel.Children.Add(Para("只重算当前路径的时间预算，固定门与互连延迟。没有重新布线或搜索其他路径，也不改变执行中的 CPU。无法由此认定整片最高频率。",12.2,Dim).Margin(0,6));
        var actions=new WrapPanel();panel.Children.Add(actions.Margin(0,10));
        actions.Children.Add(Btn("返回静态路径",()=>StaticExplorer(k,m,r.Category,r.Late),"back",accent:true));
        if(launch)actions.Children.Add(Btn("发射时钟树",()=>ClockExplorer(m.D.ByName[r.Start],k,true,m)).Margin(8));
        if(cap)actions.Children.Add(Btn("捕获时钟树",()=>ClockExplorer(m.D.ByName[r.End],k,true,m)).Margin(8));
    }
}

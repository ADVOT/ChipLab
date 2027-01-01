using ChipLab.Silicon;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void StimulusPanel()=>PinPanel(Math.Max(1,C.Cycle-2));
    void PinPanel(int from){
        if(!C.Extended){Profiles();return;}
        int columns=ActualWidth<1150?9:13;
        from=Math.Clamp(from,1,100001-columns);
        bool future=C.Stimulus.Any(k=>k.Key>=C.Cycle);
        var p=Sheet("外部引脚    /    "+(C.Piped?"五级流水":"单周期"),
            "点击格子切换 0 与 1。每列在对应的上升沿采样，覆盖这一拍的外部输入。已采样的列锁定，回到该拍即可重排。",876);
        var bar=GridOf([0,0,0,-1,0],[0]);
        bar.Add(Btn("‹",()=>PinPanel(from-columns),"","向前一页"));
        bar.Add(Btn("本拍",StimulusPanel,flat:true).Margin(5),1);
        bar.Add(Btn("›",()=>PinPanel(from+columns),"","向后一页"),2);
        bar.Add(Txt("第 "+C.Cycle+" 拍    /    "+(F.High?"高相已稳定":"上升沿前"),13.3,Mint,true).Margin(18),3);
        var cancel=Btn("清除本拍及以后",()=>{C.CancelPending();Sync();PinPanel(from);},tip:"保留已经进入历史的输入",flat:true);
        bar.Add(cancel,4);cancel.IsEnabled=future;
        p.Children.Add(bar.Margin(0,5,0,8));
        var grid=GridOf([88,..Enumerable.Repeat(-1d,columns)],[26,31,31,31,31,31,31,36]);
        grid.Add(Txt("CLK ↑",12,Dim,true,true));
        for(int k=0;k<7;k++){
            int line=7-k;string title=k==6?"BUSY":"IP"+line;
            string port=k==6?"bus_busy":"hw_irq["+(line-2)+"]";
            var link=Btn(title,()=>LocateInput(port),tip:"沿版图输入网追踪 "+port,flat:true);
            link.Padding=new(3,2,3,2);link.HorizontalContentAlignment=HorizontalAlignment.Left;
            grid.Add(link,0,k+1);
        }
        for(int j=0;j<columns;j++){
            int cycle=from+j;
            bool locked=cycle<C.Cycle,current=cycle==C.Cycle;
            var tag=Txt(cycle.ToString(),cycle>9999?10.3:12.2,current?Mint:locked?Dim:Sub,true,true);
            tag.HorizontalAlignment=HorizontalAlignment.Center;
            grid.Add(tag,j+1);
            var pins=C.PinsAt(cycle);
            for(int k=0;k<7;k++){
                int bit=7-k;bool busy=k==6;
                bool high=busy?pins.Busy:pins.Active(bit);
                string color=busy?Gold:Lilac;
                var other=busy?pins with {Busy=!pins.Busy}:pins with {Irq=(byte)(pins.Irq^(1<<(bit-2)))};
                var b=new Button{Background=B(high?busy?"#533F29":"#383453":current?"#102B2C":"#121F2B"),
                    BorderBrush=B(current?Mint:high?busy?"#966D41":"#696292":Line),
                    BorderThickness=new(1),Margin=new(2,2,2,k==5?5:2),Padding=new(0),
                    ToolTip=$"C{cycle}   {(busy?"bus_busy":"IP"+bit)}   ·   "+(locked?"已采样":high?"点击拉低":"点击拉高"),
                    Content=Txt(high?"1":"0",13.3,high?color:Dim,high,true)};
                b.IsEnabled=!locked;
                b.Click+=(_,_)=>{C.Schedule(cycle,other);Sync();PinPanel(from);};
                grid.Add(b,j+1,k+1);
            }
        }
        p.Children.Add(grid);
        var actions=GridOf([-1,7,-1,7,-1],[0]);
        actions.Add(Btn("IP7 脉冲",()=>{C.Schedule(C.Cycle,C.Pins with {Irq=(byte)(C.Pins.Irq|32)});Sync();PinPanel(from);},
           tip:"本拍只添加最高优先级请求，其余引脚不变",accent:true));
        actions.Add(Btn("总线忙 3 拍",()=>{
            for(int j=C.Cycle;j<Math.Min(100001,C.Cycle+3);j++)C.Schedule(j,C.PinsAt(j) with {Busy=true});
            Sync();PinPanel(from);
        },tip:"这三拍只拉高 BUSY，不改变中断"),2);
        var advance=Btn("前进一拍  →",()=>{if(!C.End)C.Tick();Sync();StimulusPanel();},tip:"推进完整时钟，观察请求、仲裁和应答");advance.IsEnabled=!C.End;actions.Add(advance,4);
        p.Children.Add(actions.Margin(0,10,0,2));
        if(C.Program.HandlerCount==0)p.Children.Add(Para("未装入 .kernel。若中断被受理，控制台会在没有处理程序的向量处暂停。",12.5,Gold).Margin(0,10));
        var tagIrq=F.Sys("interrupt")!=0?"受理 "+new ExternalPins((byte)F.Sys("winner"),false).Lines:"未受理";
        DocLine(p,"本拍中断",C.Pins.Lines+"    ·    "+tagIrq+"    /    IE "+F.Sys("ie")+"   EXL "+F.Sys("exl")+"   已挂起 "+new ExternalPins((byte)F.Sys("ip"),false).Lines,Lilac);
        DocLine(p,"数据总线","Valid "+F.Sys("bus_valid")+"    Ready "+F.Sys("bus_ready")+"    Accept "+F.Sys("bus_accept")+"    ·    "+(C.Held?"保持当前请求":"无等待"),Gold);
        p.Children.Add(Para("IP7 优先级最高。请求可以挂起，处理程序执行 eret 时应答。BUSY 只阻止总线接收，不直接修改 Cache。点击左侧引脚名可追到版图。",12.3,Sub).Margin(0,10));
        p.Children.Add(Para("各核独立保留排程。重放与复位保留输入，换程序清空。程序内的 .irq 计时器与外部请求并存。",12.2,Dim).Margin(0,6));
    }
    void LocateInput(string port){
        string id=HasChip?ChipKey:C.Piped?"pipex":"corex";
        if(!File.Exists(Optics.FileName(id))){Notify("此核的布线索引尚未生成");return;}
        OpenMacro(id);
        if(Glass is not Micro m||m.D.Key!=id)return;
        int n=Array.FindIndex(m.D.Nets,v=>v==port);
        if(n<0){Notify("找不到顶层引脚 "+port);return;}
        if(m.Ports?.Terminals.FirstOrDefault(t=>t.Net==n) is {} t)OpenTerminal(m,t);
        else{m.Mask|=Films.Metals;SelectNet(m,n,true);}
    }
}

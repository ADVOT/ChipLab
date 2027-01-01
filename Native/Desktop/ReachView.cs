using ChipLab.Silicon;
using System.Text.Json;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    ReachReview? reviewCache;
    Task reachTask=Task.CompletedTask;
    int shownReach=-1,reachDevice=-1;
    ReachReview? GetReach(GateCut? cut){
        if(cut==null||!File.Exists(Path.Combine(App.Evidence,cut.Info.Key+".reach-check.json")))return null;
        try{return reviewCache?.Data.Cut==cut?reviewCache:reviewCache=new(cut,App.Evidence);}
        catch(Exception e)when(e is InvalidDataException or IOException or JsonException or ArgumentException){
            if(App.Testing)throw;
            Notify("时序证据与版图不一致，已停用复位实验");return null;
        }
    }
    void ReachMenu(Micro m,ActivationBook book,ReachReview review,int id){
        var proof=review.Proof;var data=review.Data;
        var p=Sheet("复位实验    /    从外部引脚到栅极","每组实验先保持复位，经 im_serial 装入程序，再释放复位。这里允许错位取指和非课程编码。命中仅代表该电路可达到相应稳态。",906);
        var menu=GridOf([-1,0],[0]);
        menu.Add(Para($"{proof.Programs} 组实验   ·   {proof.Rises:N0} 次上升沿   ·   {proof.Checked:N0} 次 D / Q 核对",13.4,Mint).Margin(0,8));
        menu.Add(Btn("返回原器件",()=>LivePage(m,book,id,book.Inspect(id)),flat:true),1);p.Children.Add(menu);
        void Run(int dev)=>reachTask=ShowReach(m,book,review,dev);
        if(data.Hits.TryGetValue(id,out var hit))
            SheetLink(p,$"打开 T{id} 的时序记录",data.Meta.Trials[hit.Trial].Name+"    ·    "+TimeLabel(hit.Cycle,hit.High),()=>Run(id));
        else if(review.Blocked.Contains(id))
            SheetLink(p,$"T{id}    /    已从复位证明固定","检查时钟、复位和 D 端的归纳依据",()=>InductionSheet(m,book,review,id));
        else DocLine(p,$"T{id}","本器件没有新增记录。下列示例来自同一块版图的其他器件。");
        SectionLabel(p,$"补充两态的实验    /    {proof.Reached:N0} 只 MOS");
        foreach(var group in data.Hits.Values.GroupBy(r=>r.Trial).OrderBy(g=>g.Key)){
            var a=group.MaxBy(r=>r.Cycle);int j=a.Trial;
            SheetLink(p,data.Meta.Trials[j].Name,$"新增 {group.Count():N0} 只    ·    示例 T{a.Device}    ·    {TimeLabel(a.Cycle,a.High)}",()=>Run(a.Device));
        }
        if(proof.Excluded.Length>0)SheetLink(p,"检查复位不变量",$"另外 {proof.Excluded.Length} 只可由寄存器状态证明固定",()=>InductionSheet(m,book,review,proof.Excluded[0]));
        DocLine(p,"检查方法","桌面端按变化事件计算。第二套检查器把各时刻分列，检查复位极性、串行移位、所有触发器的上升沿采样与下降沿保持，并定位首次达到目标电平的时刻。");
    }
    static string TimeLabel(int cycle,bool high)=>cycle==0?"装载后初始低相":$"第 {cycle:N0} 拍{(high?"上升沿后":"下降沿后")}";
    void InductionSheet(Micro m,ActivationBook book,ReachReview review,int id){
        var d=book.Die;var c=d.Chips[d.LocateDevice(id)];var t=c.M.Mos[id-c.FirstDevice];
        var p=Sheet($"T{id}    /    为什么静态赋值无法从复位到达？","先检查复位把寄存器置成什么值，再检查从这个值出发，下一个时钟沿能否出现相反值。两个条件同时成立，结论就不限于已运行的程序。",845);
        var gate=1-review.Data.Cut.Outcomes[id].Gate;
        DocLine(p,"目标器件",$"{c.Name}   /   {c.M.Name}   ·   {t.Type}   ·   {t.Id}     G = {gate}     {(gate==(t.P?0:1)?"导通":"截止")}",Gold);
        foreach(var inv in review.Proof.Invariant){
            var q=d.Chips[d.ByName[inv.Cell]];
            int original=m.S.UnitOf[q.Index];
            DocLine(p,"存储位",inv.Cell+"   /   "+q.M.Name+"     "+(original<0?"":m.S.F.Owner(original).Path),Bright);
            DocLine(p,"① 初始值",$"rst = 1 时，{d.Nets[inv.ResetN]} 把 RESET_B 拉低。异步清零使 Q（{inv.QName}）为 0。",Ice);
            DocLine(p,"② 再走一拍",$"只假设该存储位 Q 为 0，允许其余存储位和输入任取。沿真实门和线网重算，D（{inv.DName}）只能得到 0。时钟 {d.Nets[inv.Clock]} 再次上升，Q 仍为 0。",Mint);
            if(q.Name is "U017632" or "U020436" or "EU017632" or "EU020436")
                DocLine(p,"课程语义","该位保存 Cause.ExcCode[4]，即 Cause[6]。本机提供的异常码最高为 12，中断写入 0，均无需置位这个高位。");
        }
        DocLine(p,"③ 推到栅极",$"从这些固定的 Q 向下游传播，T{id} 的 {m.S.Node(c,t.Gate)} 在稳定状态下只能为 {gate}。共有 {review.Blocked.Count} 只管受这条证明覆盖。",Bright);
        DocLine(p,"适用范围","上电复位正确、数字输入、理想时钟。组合传播期间的毛刺和模拟电压不在这条证明中。");
        var row=new WrapPanel();p.Children.Add(row.Margin(0,15));
        row.Children.Add(Btn("返回复位实验",()=>ReachMenu(m,book,review,id),flat:true));
        row.Children.Add(Btn("查看静态赋值",()=>GateStudy(m,book,id,review.Data.Cut),"probe").Margin(9));
        row.Children.Add(Btn("器件记录",()=>LivePage(m,book,id,book.Inspect(id)),"right",accent:true));
    }
    async Task ShowReach(Micro m,ActivationBook book,ReachReview review,int id){
        shownReach=-1;reachDevice=id;
        var data=review.Data;var hit=data.Hits[id];var trial=data.Meta.Trials[hit.Trial];
        var p=Sheet($"T{id}    /    复位后的时钟记录","",1050);
        var page=overlay;
        var wait=Para("正在核对串行装载、Q 端记录和当前采样窗口…",13.4,Sub);p.Children.Add(wait);
        try{
            var run=await Task.Run(()=>new ReachTimeline(review,id));
            if(overlay!=page)return;
            p.Children.Clear();
            DrawTimeline(m,book,run,p);
        }catch(Exception e){
            if(App.Testing)throw;
            if(overlay!=page)return;
            p.Children.Clear();p.Children.Add(Para("这份复演记录无法通过检查。"+e.Message,13.5,Red));
        }
    }
    void ReachStimulus(Micro m,ActivationBook book,ReachTimeline run){
        var trial=run.Trial;var n=run.Review.Data.Meta.Counts[run.Target.Trial];
        var p=Sheet("串行装载    /    "+trial.Name,trial.Note,863);
        var row=GridOf([-1,0],[0]);
        row.Add(Para($"{trial.Words.Length*32:N0} 次移位，最高字最高位先入。空余位置送 0。",13.3,Sub).Margin(0,8));
        row.Add(Btn("返回波形",()=>reachTask=ShowReach(m,book,run.Review,run.Target.Device),"right"),1);
        p.Children.Add(row);
        string pins=trial.Pins.Length==0?"其余外部输入均为 0。":string.Join("   ·   ",trial.Pins.Select(e=>$"第 {e.Cycle} 拍低相   {e.Signal} = 0x{e.Data:X}"));
        DocLine(p,"引脚设置",pins,Ice);
        DocLine(p,"整组记录",$"{trial.Cycles:N0} 拍，{n.Irqs} 次中断，{n.Faults} 次异常，{n.Changes:N0} 次 Q 端变化。{n.Audits} 个采样时刻用完整网表重算。");
        SectionLabel(p,"按指令存储器字序    /    助记符为解码提示");
        var lines=new StackPanel();
        foreach(var (j,op) in trial.Words.Index()){
            string region=j<32?"用户":"内核";
            uint pc=j<32?Asm.Base+(uint)j*4:Asm.Kernel+(uint)(j-32)*4;
            var cells=GridOf([90,111,135,-1],[0]);
            string text=Asm.Disassemble(op,pc,trial.Words.Length==64);
            string ink=op==0?Dim:Bright;
            cells.Add(Txt($"IM[{j:D2}]",12.4,Sub,false,true));
            cells.Add(Txt($"{region}  {j%32:X2}",12.4,j>=32?Lilac:Ice),1);
            cells.Add(Txt($"{op:X8}",12.7,ink,true,true),2);
            cells.Add(Txt(text,12.7,ink,false,true),3);
            lines.Children.Add(cells.Margin(6,4));
        }
        p.Children.Add(new ScrollViewer{Content=lines,Height=318,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        p.Children.Add(Para("内核区共用 32 个字，跳转目标按通用异常入口解释。落在地址窗口外的机器字仅展示原始编码和假定地址下的解码。",12.4,Sub).Margin(0,9));
    }
}

using ChipLab.Silicon;
using System.Text.Json;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    GateCut? staticFile;
    GateCut? ReadStatic(ActivationBook book){
        if(book.Meta.Untested==0||!File.Exists(Path.Combine(App.Evidence,book.Die.Key+".cut.json")))return null;
        try{return staticFile?.Die==book.Die?staticFile:staticFile=new GateCut(book,App.Evidence);}
        catch(Exception e)when(e is IOException or InvalidDataException or JsonException or ArgumentException){
            if(App.Testing)throw;
            Notify("静态记录与版图不符，本次只显示直接复演结果");return null;
        }
    }
    void GateStudy(Micro m,ActivationBook book,int device,GateCut cut){
        int id=device;
        var d=book.Die;var h=cut.Info;var reach=GetReach(cut);
        var p=Sheet("静态约束    /    寻找相反的栅极电平","从这块版图的真实引脚和触发器 Q 出发，重算所有组合门。这里允许设定尚未证明可从复位到达的 Q 值。分析独立进行，不会改写正在执行的芯片。",944);
        var totals=GridOf([-1,-1,-1],[0]);
        void Count(int j,string title,int n,string color){
            var b=new StackPanel();
            b.Children.Add(Txt(title,12.4,Sub));
            b.Children.Add(Txt(n.ToString("N0"),19,color,true,true).Margin(0,5));
            totals.Add(Box(b,Bg,Line,7,new(14,9,12,9)).Margin(0,0,j==2?0:10),j);
        }
        Count(0,"只观测到一种，待检查",h.Devices,Bright);
        Count(1,"稳定组合逻辑已排除",h.Fixed,Ice);
        Count(2,"存在静态赋值",h.Possible,Gold);
        p.Children.Add(totals);
        var keys=cut.Outcomes.Keys.Order().ToArray();
        if(!cut.Outcomes.ContainsKey(id))id=keys[0];
        var band=GridOf([-1,0,0,0,0],[0]);
        var caption=band.Add(Txt("",14.1,Mint,true,true).Margin(0,7));
        var body=new StackPanel();
        bool Own()=>id==device;
        void Choose(int target){
            id=target;
            var e=cut.Outcomes[id];var c=d.Chips[d.LocateDevice(id)];var t=c.M.Mos[id-c.FirstDevice];
            int ordinal=Array.BinarySearch(keys,id);
            caption.Text=$"T{id}  ·  {c.Name}  /  {c.M.Name}    ·    {t.Type}   {t.Id}     {ordinal+1} / {keys.Length}";
            body.Children.Clear();
            var seen=book.Inspect(id);
            string Name(int pin)=>m.S.Node(c,pin);
            bool enabled=e.Gate==(t.P?0:1);
            DocLine(body,Own()?"选中器件":"同版图其他器件",$"目标 G = {e.Gate}   ·   {(enabled?"导通":"截止")}    /    栅极 {Name(t.Gate)}",Gold);
            DocLine(body,"实际记录",$"{seen.Samples.Length} 组输入，均为 G = {1-e.Gate}（原样本）。查询相反电平时只使用布线关系、标准单元逻辑和异步清零条件。");
            if(e.Impossible){
                DocLine(body,"检查结果","在任意主输入和允许的已存 Q 下都不能得到这一栅极电平。该结论针对稳定数字状态，没有推断延迟传播期间的短脉冲。",Ice);
                DocLine(body,"交叉检查",$"第一轮用 {h.First} 独立求解。再把所有被排除的条件用逻辑或合并，{h.Second} 重新检查该组合仍无解。");
            }else{
                var levels=cut.Evaluate(e.Frame);int vector=cut.Vector(id,levels);
                var state=c.M.States[vector];
                DocLine(body,"静态赋值",$"第 {e.Frame+1} / {h.Frames} 组。已从引脚和存储位重算目标电平。",Gold);
                if(reach?.Data.Hits.TryGetValue(id,out var hit)==true)
                    DocLine(body,"复位后可达",$"{reach.Data.Meta.Trials[hit.Trial].Name} 在第 {hit.Cycle:N0} 拍{(hit.High?"高":"低")}相命中这一电平。实际输入组合可以与静态解不同。",Mint);
                else if(reach?.Blocked.Contains(id)==true)
                    DocLine(body,"时序排除","这个 Q 赋值不能从复位到达。可查看归纳依据。",Ice);
                else DocLine(body,"时序待确认","当前尚未获得复位后的执行样本。",Gold);
                DocLine(body,"目标单元输入",TrialVector(c.M,vector));
                var headers=GridOf([78,-1,91,125],[0,0,0,0,0]);
                foreach(var (j,w) in new[]{"电极","连接","静态赋值","已记录的值"}.Index())headers.Add(Txt(w,12.2,Sub),j);
                foreach(var (i,(symbol,pin)) in new[]{("G",t.Gate),("D",t.Drain),("S",t.Source),("B",t.Bulk)}.Index()){
                    headers.Add(Txt(symbol,12.6,symbol=="G"?Gold:Sub,true,true).Margin(0,6),0,i+1);
                    headers.Add(Txt(Name(pin),12.4,Bright,false,true).Margin(0,6),1,i+1);
                    headers.Add(Txt(VText(state[pin]),13.1,Gold,true,true).Margin(0,6),2,i+1);
                    headers.Add(Txt(string.Join(" / ",seen.Samples.Select(a=>VText(c.M.States[a.Vector][pin])).Distinct()),
                        13,Mint,true,true).Margin(0,6),3,i+1);
                }
                body.Children.Add(Box(headers,Bg,Line,6,new(11,8,11,8)).Margin(0,12));
                var interesting=cut.Sources.Where(n=>levels[n]==1).ToArray();
                DocLine(body,"复算条件",$"{interesting.Length} 个输入或 Q 取 1，其中 {interesting.Count(cut.State.Contains)} 个是存储位。未使用的输入和 Q 取 0。内部节点没有被强制赋值。");
                var row=new WrapPanel();body.Children.Add(row.Margin(0,8));
                row.Children.Add(Btn("检查输入和已存 Q",()=>StaticInputs(m,book,device,cut,id,e.Frame,levels),"search"));
                if(reach?.Data.Hits.ContainsKey(id)==true)
                    row.Children.Add(Btn("从复位回放",()=>reachTask=ShowReach(m,book,reach,id),"right",accent:true).Margin(9));
                else if(reach?.Blocked.Contains(id)==true)
                    row.Children.Add(Btn("查看归纳依据",()=>InductionSheet(m,book,reach,id),"right").Margin(9));
            }
            DocLine(body,"约束规模",$"{h.Cone:N0} 个相关组合输出，{h.Goals:N0} 个去重查询，{h.Inputs:N0} 个主输入，{h.State:N0} 个触发器。");
        }
        void Jump(int dx){
            int at=Array.BinarySearch(keys,id);Choose(keys[(at+dx+keys.Length)%keys.Length]);
        }
        band.Add(Btn("上一只",()=>Jump(-1),flat:true),1);
        band.Add(Btn("下一只",()=>Jump(1),flat:true),2);
        band.Add(Btn("排除示例",()=>Choose(keys.First(n=>cut.Outcomes[n].Impossible)),flat:true),3).IsEnabled=h.Fixed>0;
        band.Add(Btn("赋值示例",()=>Choose(keys.First(n=>!cut.Outcomes[n].Impossible)),flat:true),4).IsEnabled=h.Possible>0;
        p.Children.Add(band.Margin(0,13));p.Children.Add(body);
        var buttons=GridOf([-1,0,0],[0]);
        buttons.Add(Txt("静态赋值不会计入动态覆盖率",12.4,Sub).Margin(0,9));
        buttons.Add(Btn("返回原器件",()=>LivePage(m,book,device,book.Inspect(device)),flat:true).Margin(0,0,8),1);
        buttons.Add(Btn("查看这只管的实际记录",()=>LivePage(m,book,id,book.Inspect(id)),accent:true),2);
        p.Children.Add(buttons.Margin(0,13));Choose(id);
    }
    void StaticInputs(Micro m,ActivationBook book,int device,GateCut cut,int id,int frame,byte[] levels){
        var d=cut.Die;
        var p=Sheet($"静态赋值 {frame+1}    /    T{id}","输入来自单组静态解。只列求解所需的芯片引脚和存储位，其余外部输入和 Q 为 0。不能作为程序导入。",845,783);
        var line=GridOf([156,17,-1,10,0],[0]);
        var filter=new TextBox{Padding=new(8,5,8,5),FontSize=13,ToolTip="按网名、实例或物理序号筛选",Background=B(Bg),Foreground=B(Bright),BorderBrush=B(Line2)};
        var check=new CheckBox{Content="只列高电平",Foreground=B(Bright),VerticalAlignment=VerticalAlignment.Center};
        line.Add(check);line.Add(filter,2);
        line.Add(Btn("返回静态约束",()=>GateStudy(m,book,id,cut),"right"),4);
        p.Children.Add(line);
        var count=Txt("",12.5,Sub);p.Children.Add(count.Margin(0,8));
        // Virtualize rows. A whole SoC can contain tens of thousands of FFs.
        var list=new ListBox{Height=Math.Clamp(ActualHeight-417,260,510),Background=B(Bg),BorderBrush=B(Line2),
            Foreground=B(Bright),FontFamily=new FontFamily("Consolas"),FontSize=13,Padding=new(6)};
        VirtualizingPanel.SetIsVirtualizing(list,true);VirtualizingPanel.SetVirtualizationMode(list,VirtualizationMode.Recycling);
        p.Children.Add(list);
        var labels=cut.Sources.Select(n=>(n,label:$"{(cut.State.Contains(n)?"Q":"PIN"),-4}    {levels[n]}     #{n,-7}    {(d.Driver[n]>=0?d.Chips[d.Driver[n]].Name:"-"),-14}   {d.Nets[n]}")).ToArray();
        void Filter(){
            var names=labels.Where(a=>(check.IsChecked!=true||levels[a.n]==1)&&
                a.label.Contains(filter.Text.Trim(),StringComparison.OrdinalIgnoreCase)).Select(a=>a.label).ToArray();
            count.Text=$"{names.Length:N0} / {labels.Length:N0} 行    ·    来源     电平     网线编号      驱动实例      网线名";
            list.ItemsSource=names;
        }
        check.Checked+=(_,_)=>Filter();check.Unchecked+=(_,_)=>Filter();filter.TextChanged+=(_,_)=>Filter();
        Filter();
    }
}

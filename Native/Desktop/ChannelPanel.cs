using System.Text.Json;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    T? ReadEvidence<T>(string extension) where T:class{
        var file=Path.Combine(App.Evidence,SourceId+"."+extension+".json");
        return File.Exists(file)?JsonSerializer.Deserialize<T>(File.ReadAllBytes(file)):null;
    }
    void ChannelPanel(){
        var t=F.Inspect(mos,C.Sampling);
        var trial=Qualification.Inspect(F,mos);
        var design=t.Cell.Design;
        var sheet=Sheet("M"+t.Number+"   /   单管检验",t.Type+"   ·   "+t.Owner.Path+"    /    U"+(t.CellIndex+1)+"    /    "+GateName(design.Groups[t.Device.Group]),732,765);
        SectionLabel(sheet,"当前接线");
        var terms=new[]{("栅极 G",t.Device.Gate),("源极 S",t.Device.Source),("漏极 D",t.Device.Drain),("衬底 B",t.Device.Body)};
        var pins=GridOf([-1,-1,-1,-1],[0]);
        foreach(var (k,term) in terms.Index()){
            var p=new StackPanel();
            p.Children.Add(Txt(term.Item1,12,Sub));p.Children.Add(Txt(t.Net(term.Item2),13.3,Bright,true,true).Margin(0,4));
            p.Children.Add(Txt(t.Pin(term.Item2)+" = "+t.State.Text(term.Item2),12.5,Ice,false,true).Margin(0,4));
            pins.Add(Box(p,Lift,Line2,7,new(12,10,9,10)).Margin(0,6,k==3?0:6),k);
        }
        sheet.Children.Add(pins);
        SectionLabel(sheet,"两个支路故障实验");
        sheet.Children.Add(Para("下方只对该管所在的互补支路施加测试向量。点击可切换正常状态与指定故障，不会改写当前程序或任何寄存器。",12.7).Margin(0,6));
        var sketch=new Sketch{Height=158};bool open=true,closed=true;
        sketch.Draw=i=>{
            void Show(double y,DefectWitness w,bool enabled,bool isOpen){
                var box=new Rect(0,y,i.W,70);var c=enabled?isOpen?Gold:Red:Mint;
                i.Rect(0,y,i.W,70,i.Over(box)?Lift:"#111D2A",7,Alpha(c,.62));
                i.T(enabled?isOpen?"强制断开":"强制导通":"正常工作",15,y+12,14,c,true);
                i.T(w.Inputs,15,y+38,12.2,Sub,false,1,i.W-253);
                string value=enabled?isOpen?w.Open:w.Closed:w.Healthy;
                i.T(w.Expected+"   "+w.Healthy+"   →   "+value,i.W-19,y+11,14.2,c,true,1,0,1);
                i.T(enabled?"点击恢复":"点击注入",i.W-18,y+36,11.9,Sub,false,0,0,1);
                i.Target(box,"fault"+isOpen,()=>{if(isOpen)open=!open;else closed=!closed;sketch.InvalidateVisual();});
            }
            Show(7,trial.Open,open,true);Show(84,trial.Closed,closed,false);
        };
        sheet.Children.Add(sketch);
        SectionLabel(sheet,"独立单元输入穷举");
        int on=System.Numerics.BitOperations.PopCount(trial.OnVectors);
        DocLine(sheet,"本地向量",$"共 {trial.Conditions} 组，导通 {on} 组，截止 {trial.Conditions-on} 组。",Mint);
        if(proofs.TryGetValue(SourceId,out var seen))DocLine(sheet,"整机实际观测",seen.Summary(t)+"。保留整机约束时，部分本地输入可能无法出现。",Gold);
        int active=Fabric.InputVector(t.Cell,F.Values,C.Sampling);
        var rows=new Sketch{Height=35+trial.Conditions*27};
        rows.Draw=i=>{
            string[] header=design.Kind==Kind.FlipFlop?["D","EN","CLR","CLK","原 Q"]:design.Names.Skip(2).Take(design.InputCount).ToArray();
            string[] titles=header.Concat(["G","S","漏 D","输出","通道"]).ToArray();
            double dx=(i.W-55)/titles.Length;
            i.T("序号",5,10,12,Sub);
            for(int j=0;j<titles.Length;j++)i.T(titles[j],55+(j+.5)*dx,10,12.1,j<header.Length?Ice:Sub,true,0,0,.5);
            for(int row=0;row<trial.Conditions;row++){
                var st=design.Vectors[row];double y=35+row*27;
                i.Rect(0,y,i.W,25,row==active?Teal:row%2==0?Lift:"#121D28",4);
                i.T(row.ToString("D2"),11,y+4,12.2,row==active?Mint:Dim,false,1);
                string V(int pin)=>st.IsKnown(pin)?st.Text(pin):"Z";
                string[] data=Enumerable.Range(0,header.Length).Select(k=>(row>>k&1).ToString()).Concat([
                    V(t.Device.Gate),V(t.Device.Source),V(t.Device.Drain),V(design.Output),st.Conducts(t.Offset)?"导通":"截止"]).ToArray();
                for(int k=0;k<data.Length;k++)i.T(data[k],55+(k+.5)*dx,y+4,12.5,k==data.Length-1?st.Conducts(t.Offset)?Mint:Dim:Bright,false,1,0,.5);
            }
        };
        sheet.Children.Add(rows);
        sheet.Children.Add(Para("绿色底纹表示当前输入。Z 是未连接到电源轨的串联内部节点。表中最后一个 D 表示漏极，输入区的 D 是触发器数据端。",12.5,Sub).Margin(0,13));
    }
}

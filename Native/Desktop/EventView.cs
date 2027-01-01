using ChipLab.Silicon;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void EventProbe(Micro m,Propagation w){
        int n=m.Net;
        if(n<2&&m.Chip is Placement c&&c.M.OutPins.Length==1&&m.Mos<0)n=c.Nets[c.M.OutPins[0]];
        if(n<2)return;
        int past=w.FindDrive(n,w.Index,-1),next=w.FindDrive(n,w.Index+1,1);
        int old=past==w.Index?w.FindDrive(n,past-1,-1):past;
        if(past<0&&next<0){Pair("此网发布","本次未翻转",Dim,false);return;}
        string Time(int x)=>w.Timed?w.TimeAt(x)+" ps":"δ "+w.TimeAt(x);
        if(past==w.Index&&past>=0){
            var cause=w.Trace(n,past);
            Pair("驱动端发布",cause.Drive.Before+" → "+cause.Drive.After,Mint);
            if(cause.Launch)TextLine(cause.Cell<0?"由外部端口发起。":"由触发器 Q 发起。输入数据在上升沿统一采样。",Sub,11.9);
            else{
                var cell=m.D.Chips[cause.Cell];
                Pair("门输入到达",Time(cause.InputGroup),Gold,true,"回到输出变化被触发的时刻",()=>{
                    w.Seek(cause.InputGroup);LockGlass(m,cause.Cell,net:n,zoomIn:true);
                });
                if(w.Timed)Pair("发布延迟",(w.TimeAt(past)-w.TimeAt(cause.InputGroup))+" ps",Sub);
                foreach(var pin in cause.Inputs){
                    string name=cell.M.Pins[pin.Pin];
                    if(!pin.Changed){Pair("当时 "+name,pin.To+"   稳定",Dim,false);continue;}
                    string help=pin.Alone?(pin.Necessary?"此变化单独足以翻转输出，保持旧值会阻止翻转。":"此变化单独足以翻转输出，同批还有其他驱动因素。"):
                                pin.Necessary?"这个输入是本次翻转需要的条件。同组还有其他输入同时改变。":"同批变化，单独不足以翻转输出。";
                    Pair("当时 "+name,pin.From+" → "+pin.To+"   ↖ "+Time(pin.SourceGroup),Ice,true,
                        m.D.Nets[pin.Net]+"  ·  "+help+" 点击跳至上游发布。",()=>JumpEvent(m,w,pin.Net,pin.SourceGroup));
                }
                Op("追到发起端",()=>EventChain(m,w,n,past),"layers",true);
            }
        }
        if(old>=0||next>=0){
            if(old>=0)Pair("上次翻转",Time(old),Ice,true,"定位上次驱动翻转",()=>JumpEvent(m,w,n,old));
            if(next>=0)Pair("下次翻转",Time(next),Ice,true,"定位下次驱动翻转",()=>JumpEvent(m,w,n,next));
        }
    }
    void EventChain(Micro m,Propagation w,int net,int at){
        var p=Sheet("驱动事件回溯    /    "+m.D.Nets[net],
            "从所选翻转反查。每一级都使用实际到达时刻的引脚值。多输入同时变化时优先沿本次必需的输入回溯，其他输入可单独展开。",790,758);
        string Time(int g)=>w.Timed?w.TimeAt(g)+" ps":"δ "+w.TimeAt(g);
        int idx=0;
        while(at>=0){
            int g=at,n=net;
            var item=w.Trace(n,g);
            var cell=item.Cell<0?null:m.D.Chips[item.Cell];
            string desc=cell==null?"顶层输入":cell.Name+"   "+cell.M.Name;
            if(item.Launch){
                SectionLabel(p,"发起端");
                SheetLink(p,Time(g)+"    "+desc,m.D.Nets[n]+"    "+item.Drive.Before+" → "+item.Drive.After+
                        (cell==null?"   外部输入":"   触发器 Q"),()=>JumpEvent(m,w,n,g),true);
                break;
            }
            var sources=item.Inputs.Where(v=>v.Changed).OrderByDescending(v=>v.Necessary).ThenByDescending(v=>v.Alone)
                .ThenByDescending(v=>v.SourceGroup).ThenBy(v=>v.Pin).ToList();
            var first=sources[0];string Label(InputEvent q)=>cell!.M.Pins[q.Pin]+" "+(q.Changed?q.From+" → "+q.To:q.To.ToString());
            string pins=string.Join("     ",item.Inputs.Select(Label));
            string location=item.Drive.Before+" → "+item.Drive.After+"     "+m.D.Nets[n];
            var row=GridOf([36,-1,64],[0,0,0]);
            row.Add(Txt((++idx).ToString("00"),12.2,Dim,true,true),0);
            row.Add(Txt(Time(g)+"    "+desc+"    "+location,12.9,Mint,true,true),1);
            row.Add(Txt("门输入到达  "+Time(item.InputGroup)+"      "+pins,12.5,Bright,false,true).Margin(0,5),1,1);
            string reason=first.Necessary?first.Alone?"触发":"共同触发":first.Alone?"可单独触发":"同时变化";
            row.Add(Txt("↑  "+cell!.M.Pins[first.Pin]+"    "+reason+"   /   上游发布 "+Time(first.SourceGroup),12.1,Sub).Margin(0,4),1,2);
            row.Add(Btn("定位",()=>JumpEvent(m,w,n,g),flat:true).Margin(1,7),2,0,1,3);
            p.Children.Add(Hair(row.Margin(4,11,5,10),new(0,0,0,1),Pane));
            foreach(var other in sources.Skip(1))SheetLink(p,"另一输入    "+Label(other),
                 "从 "+m.D.Nets[other.Net]+" 的 "+Time(other.SourceGroup)+" 继续反查",()=>EventChain(m,w,other.Net,other.SourceGroup));
            at=first.SourceGroup;net=first.Net;
            if(idx==160&&at>=0){
                int followingGroup=at,followingNet=net;
                SheetLink(p,"继续回溯",Time(at),()=>EventChain(m,w,followingNet,followingGroup));break;
            }
        }
    }
}

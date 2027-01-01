using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    void DrawTimeline(Micro m,ActivationBook book,ReachTimeline run,StackPanel p){
        var target=run.Target;var c=run.Cell;var master=c.M;
        int id=target.Device,which=id-c.FirstDevice;
        var trial=run.Trial;var review=run.Review;var proof=review.Proof;
        var head=GridOf([-1,0,0],[0,0]);
        head.Add(Txt(trial.Name,16.5,Mint,true).Margin(0,4));
        head.Add(Btn("其他实验",()=>ReachMenu(m,book,review,id),flat:true),1);
        head.Add(Btn("机器码与引脚",()=>ReachStimulus(m,book,run),"right").Margin(9),2);
        head.Add(Para(trial.Note,12.9,Sub).Margin(0,6,0,9),0,1,3);
        p.Children.Add(head);
        var body=GridOf([-1.07,12,-1],[0]);p.Children.Add(body);
        var view=new Sketch{Height=185,InvalidateOnMove=true};
        body.Add(view);
        var facts=new StackPanel();body.Add(Box(facts,Bg,Line,7,new(14,12,12,10)),2);
        var when=Txt("",14.1,Gold,true,true);facts.Children.Add(when);
        var signal=Para("",12.8,Bright);facts.Children.Add(signal.Margin(0,6,0,3));
        var wires=GridOf([40,-1,38,43],[0,0,0,0]);
        facts.Children.Add(wires.Margin(0,3));
        var next=Para("",12.3,Sub);facts.Children.Add(next.Margin(0,4,0,0));
        var chart=new Sketch{Height=185,InvalidateOnMove=true};
        p.Children.Add(chart.Margin(0,10,0,0));
        var marker=new Slider{Minimum=0,Maximum=run.End,TickFrequency=1,IsSnapToTickEnabled=true,
            IsMoveToPointEnabled=true,SmallChange=1,LargeChange=16,Height=25,ToolTip="移动到任意时钟沿"};
        p.Children.Add(marker.Margin(0,6));
        var buttons=GridOf([0,0,0,-1,0,0],[0]);
        p.Children.Add(buttons);
        var addr=Para("",12.8,Bright);p.Children.Add(addr.Margin(0,10,0,0));
        p.Children.Add(Para($"端口在当前稳定相读取，流水线显示 WB 窗口。黄线为 T{id} 首次达到目标电平，蓝框为当前时刻。这里检查实际数字开关状态，不表示电流或指令依赖。",12.1,Sub).Margin(0,5));
        var bounds=c.Bounds.Expand(90);
        double scale=Math.Min(1296d/bounds.Width,570d/bounds.Height);
        var lens=new Lens(m.D,new((int)Math.Ceiling(scale*bounds.Width),(int)Math.Ceiling(scale*bounds.Height),
            bounds.Left,bounds.Top,scale),Films.Local);
        var image=Optics.Image(lens);
        ReachMoment[] samples=[];
        ReachMoment current=default;
        int edge=-1;bool busy=false;
        var cursor=buttons.Add(Txt("",12.6,Ice,true,true).Margin(12,7),3);
        void Change(int requested){
            if(busy)return;
            busy=true;
            try{
                edge=Math.Clamp(requested,0,run.End);
                if(samples.Length==0||edge<=samples[0].Edge||edge>=samples[^1].Edge)samples=run.Window(edge);
                shownReach=edge;marker.Value=edge;
                current=samples.Single(r=>r.Edge==edge);
                var mos=master.Mos[which];
                var state=master.States[current.Vector];
                int previous=Array.FindIndex(samples,r=>r.Edge==edge-1);
                int[]? prior=previous<0?null:master.States[samples[previous].Vector];
                when.Text=$"{TimeLabel(current.Cycle,current.High)}    /    T{c.FirstDevice+which}";
                signal.Text=$"{c.Name}    {master.Name}    ·    {mos.Type}     "+(mos.Conducts(state)?"导通":"截止");
                wires.Children.Clear();
                foreach(var (k,(label,n)) in new[]{("G",mos.Gate),("D",mos.Drain),("S",mos.Source),("B",mos.Bulk)}.Index()){
                    wires.Add(Txt(label,12.5,k==0?Gold:Sub,true,true),0,k);
                    wires.Add(Txt(m.S.Node(c,n),12.5,Bright,false,true),1,k);
                    wires.Add(Txt(prior==null?"—":VText(prior[n])+" →",12.5,Dim,false,true),2,k);
                    wires.Add(Txt(VText(state[n]),12.8,NodeInk(state[n]),true,true),3,k);
                }
                next.Text=TrialVector(master,current.Vector);
                cursor.Text=$"沿 {edge:N0} / {run.End:N0}    ·    Q 翻转 {current.Changes:N0}";
                string valid=run.Clock.Die.Key=="cpu"?"取指窗口":current.Valid?"WB 有效":"WB 无效";
                string op=current.Valid?Asm.Disassemble(current.Ir,current.Pc,proof.Serial==2048):"该窗口没有有效提交";
                string flag=current.Fault?"    ·    异常":current.Interrupt?"    ·    中断":"";
                addr.Text=$"{valid}    PC  {current.Pc:X8}     IR  {current.Ir:X8}      {op}{flag}";
                view.InvalidateVisual();chart.InvalidateVisual();
            }finally{busy=false;}
        }
        view.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            var state=master.States[current.Vector];
            double s=Math.Min((i.W-22)/image.Width,(i.H-45)/image.Height);
            double x=(i.W-image.Width*s)/2,y=(i.H-37-image.Height*s)/2;
            i.D.DrawImage(image,new(x,y,image.Width*s,image.Height*s));
            foreach(var (k,t) in master.Mos.Index()){
                var b=c.DeviceBox(k);
                var r=new Rect(x+lens.P.X(b.Left)*s,y+lens.P.Y(b.Top)*s,b.Width*scale*s,b.Height*scale*s);
                bool on=t.Conducts(state);string ink=on?Mint:Ice;
                i.Rect(r.X,r.Y,r.Width,r.Height,Alpha(ink,on?.55:.15),0,ink,1.05);
                if(which==k||i.Over(r))i.Rect(r.X-3,r.Y-3,r.Width+6,r.Height+6,"",1,which==k?Gold:Bright,2);
                i.Target(r,"reach-t"+k,()=>{which=k;Change(edge);},$"T{c.FirstDevice+k}    {t.Id}    {t.Type}");
            }
            i.T("GDS   /   选择同单元内的沟道",12,i.H-27,12.3,Sub);
            i.T("导通",i.W-105,i.H-27,12.2,Mint,true);
            i.T("截止",i.W-59,i.H-27,12.2,Ice,true);
        };
        chart.Draw=i=>{
            if(samples.Length==0)return;
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            var t=master.Mos[which];
            var lanes=new(string Name,string Ink,Func<ReachMoment,int> Read)[]{
                ("CLK",Sub,x=>x.High?1:0),("G",Gold,x=>master.States[x.Vector][t.Gate]),
                ("D",Ice,x=>master.States[x.Vector][t.Drain]),("S",Ice,x=>master.States[x.Vector][t.Source]),
                ("B",Sub,x=>master.States[x.Vector][t.Bulk]),("导通",Mint,x=>t.Conducts(master.States[x.Vector])?1:0)
            };
            const double x0=68;double w=(i.W-x0-16)/samples.Length;
            for(int a=0;a<samples.Length;a++){
                var sample=samples[a];double x=x0+a*w;
                var r=new Rect(x,6,w,i.H-13);
                bool active=sample.Edge==edge;
                if(active||i.Over(r))i.Rect(r.X,r.Y,r.Width,r.Height,Alpha(Ice,active?.13:.055),2,active?Ice:Line,1);
                if(sample.Edge==run.TargetEdge)i.L(x+w*.5,7,x+w*.5,i.H-8,Gold,1.5);
                if(sample.High){
                    i.L(x,23,x,i.H-11,Line,1);
                    if(sample.Cycle%2==0||w>38)i.T(sample.Cycle.ToString(),x+w*.5,7,11.8,active?Bright:Sub,false,1,0,.5);
                }
                i.Target(r,"reach-"+sample.Edge,()=>Change(sample.Edge),TimeLabel(sample.Cycle,sample.High));
            }
            foreach(var (j,lane) in lanes.Index()){
                double top=33+j*24,low=top+12;
                i.T(lane.Name,14,top-3,12.3,lane.Ink,true);
                int prior=-9;
                foreach(var (a,value) in samples.Index()){
                    int v=lane.Read(value);double x=x0+a*w;
                    if(v is 0 or 1){
                        double y=v==0?low:top;
                        if(prior is 0 or 1&&v!=prior)i.L(x,top,x,low,lane.Ink,1.5);
                        i.L(x,y,x+w,y,lane.Ink,1.8);
                    }else i.T(VText(v),x+w*.5,top-3,11.5,Dim,false,1,0,.5);
                    prior=v;
                }
            }
        };
        marker.ValueChanged+=(_,e)=>Change((int)e.NewValue);
        buttons.Add(Btn("上一沿",()=>Change(edge-1),flat:true));
        buttons.Add(Btn("下一沿",()=>Change(edge+1),flat:true),1);
        buttons.Add(Btn("首次命中",()=>{which=id-c.FirstDevice;Change(run.TargetEdge);},accent:true).Margin(7),2);
        buttons.Add(Btn("器件记录",()=>LivePage(m,book,c.FirstDevice+which,book.Inspect(c.FirstDevice+which)),flat:true),4);
        buttons.Add(Btn("静态赋值",()=>GateStudy(m,book,id,review.Data.Cut),"probe").Margin(7),5);
        Change(run.TargetEdge);
    }
}

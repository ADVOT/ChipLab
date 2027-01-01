using ChipLab.Silicon;
using System.Numerics;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    enum WalkLink { Time, Logic, Silicon, Carry }
    static string WalkBit(BusSample bus,int bit)=>bus.Label=="C1…C32"?"C"+(bit+1):
        bus.Width==1?bus.Label:bus.Label+"["+bit+"]";
    static int BestBit(BusSample bus){
        uint v=bus.Active&bus.Toggled;
        if(v==0)v=bus.Active;
        if(v==0)v=bus.Toggled;
        return v==0?0:BitOperations.TrailingZeroCount(v);
    }
    void FollowSample(InstructionWalk story,StageSample row,BusSample signal,int bit,WalkLink action){
        Stop();CloseSheet();
        tracked=0;C.Seek(row.Cycle-1);C.JumpScope(row.Stage);
        int wire=signal.Wires[bit],u=F.Drivers[wire];
        if((!C.Isolated&&C.Slots[row.Stage].Token!=story.Token)||F.Word(signal.Wires)!=signal.Value||
            Fabric.Read(signal.Wires,F.PreviousLevels)!=signal.Previous)
            throw new InvalidDataException("追踪样本与前端时钟不一致");
        if(C.Piped){
            tracked=story.Token;trackCycle=C.Cycle;
            trackName=story.Slot.Address+"  "+story.Slot.Op;
        }
        following=true;Sync();
        if(action==WalkLink.Time){
            ChangeView(C.Isolated?Area.Cache:Area.Cpu,2);return;
        }
        if(action==WalkLink.Logic){
            if(u>=0)GateMap(F.Owner(u),u);
            else Notify("此位由端口或固定电平提供");
            return;
        }
        bool onCache=C.Isolated||(u>=0&&InCache(F.Owner(u)))||u<0&&F.Cache.Parts.Any(p=>p.Name=="Pin"&&p.Port(0).Contains(wire));
        if(HasChip)OpenWhole();
        else if(u>=0&&WhichBank(u) is int b&&b>=0&&HasBank)OpenMacro("bank",b);
        else OpenMacro(onCache?"cache":SourceId);
        if(Glass is not Micro m||!RealLayer)return;
        m.Probing=false;m.Reset();m.LayerMenu=false;m.Mask=Films.Main;
        if(action==WalkLink.Carry){m.Trace=TraceView.Dependency;Sync();CarryDialog();return;}
        var result=m.S.Resolve(wire);
        if(!result.Present){
            m.AutoPick=false;m.Select(-1);following=false;Sync();
            Notify("N"+wire+" 没有独立的物理导线。它可能是常量、核外端点或已被综合消除。");
            return;
        }
        int net=result.Net;
        m.Wave=null;m.Trace=TraceView.Dependency;
        if(result.Cell<0){
            if(m.Ports?.Terminals.FirstOrDefault(p=>p.Net==net) is {} port)OpenTerminal(m,port);
            else{LockGlass(m,-1,net:net);CenterNet();}
            return;
        }
        var chip=m.D.Chips[result.Cell];
        m.Mask=Films.Local;m.DeviceMode=true;
        if(result.Device>=0){
            m.AutoPick=false;m.Select(result.Cell,result.Device,net);m.ShowBranch=true;
            LockGlass(m,result.Cell,result.Device,net,zoomIn:true);
        }else LockGlass(m,result.Cell,net:net,zoomIn:true);
        Notify($"{WalkBit(signal,bit)} = {m.V[net]}    ·    {chip.Name}    ·    "+(result.Device<0?"定位到输出门":"一条输出导通路径"));
    }

    void WalkDialog()=>WalkDialog(InstructionWalk.Choose(C,focusStage),null);
    void WalkDialog(int token,int? first){
        Stop();
        if(token==0){Notify("还没有能追踪的有效指令或请求");return;}
        var story=new InstructionWalk(C,token,first);
        var steps=story.Steps;
        int chosen=steps.FindIndex(q=>q.Cycle==story.Origin&&q.Stage==Math.Min(4,C.Scope));
        if(chosen<0)chosen=steps.FindIndex(q=>q.Cycle==story.Origin);
        if(chosen<0)chosen=steps.Count-1;
        int index=0,bit=0;
        StageSample Current()=>steps[chosen];
        BusSample Pick()=>Current().Buses[index];
        string title=story.Cache?$"请求 #{token}    /    {C.Requests[token-1]}":
            $"取指 #{token}    /    {story.Slot.Address}    {story.Slot.Label}";
        bool narrow=ActualWidth<1090;
        var panel=Sheet(title,"",1105,Math.Min(814,Math.Max(555,ActualHeight-127)));
        var summary=GridOf([0,-1,0],[0]);
        string color=story.Result=="提交"||story.Cache?Mint:Gold;
        summary.Add(Txt((story.LastCycle>=story.Origin?"预演  ·  ":"")+story.Result,14.2,color,true));
        summary.Add(Txt(story.Summary,13.5,Bright,true).Margin(16,0,9),1);
        bool preview=story.LastCycle>=story.Origin;
        string span=story.FirstCycle==story.LastCycle?"第 "+story.FirstCycle+" 拍":$"第 {story.FirstCycle} – {story.LastCycle} 拍";
        summary.Add(Txt(span+"   ·   "+(preview?"含预演":"历史"),12.5,preview?Gold:Ice,true),2);
        panel.Children.Add(Box(summary,"#10232D","#274250",7,new(14,11,14,11)));
        var tokens=Row();
        if(story.Pipeline)foreach(var s in C.Slots.Where(s=>s.Token>0)){
            var btn=Btn($"{Computer.Stages[s.Stage]}  #{s.Token}   {s.Op}",()=>WalkDialog(s.Token,null),
                tip:s.Address+"   "+s.Label,accent:s.Token==token);
            btn.Padding=new(10,4,10,4);tokens.Children.Add(btn.Margin(0,0,7));
        }
        if(story.TruncatedStart)tokens.Children.Add(Btn("前一段",()=>WalkDialog(token,Math.Max(story.Token,story.FirstCycle-48)),tip:"每段最多显示 48 拍").Margin(0,0,6));
        if(!story.Complete&&story.LastCycle<100000)tokens.Children.Add(Btn("后一段",()=>WalkDialog(token,story.LastCycle+1)));
        if(tokens.Children.Count>0)panel.Children.Add(tokens.Margin(0,12));
        double maxH=Math.Clamp(ActualHeight-(story.Pipeline?488:459),286,452);
        var shell=GridOf([narrow?176:221,17,-1],[-1]);shell.Height=maxH;
        panel.Children.Add(shell.Margin(0,13));
        var toc=new Sketch{Height=steps.Count*56+4,InvalidateOnMove=true};
        var nav=shell.Add(new ScrollViewer{Content=toc,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        var contentGrid=GridOf([-1],[0,0,0,-1]);
        shell.Add(contentGrid,2);
        var label=contentGrid.Add(Txt("",16.5,Bright,true).Margin(0,1,0,4));
        var explanation=contentGrid.Add(Para("",12.5,Sub).Margin(0,0,0,7),0,1);
        var legend=Row(Txt("●  上升",11.9,Gold,true),Txt("●  下降",11.9,Ice,true).Margin(18),
            Txt("━  数据依赖",11.9,Mint,true).Margin(18),Txt("从高位到低位",11.9,Dim).Margin(22));
        contentGrid.Add(legend.Margin(0,0,0,7),0,2);
        var matrix=new Sketch{InvalidateOnMove=true};
        var scroll=contentGrid.Add(new ScrollViewer{Content=matrix,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},0,3);
        var info=GridOf([-1,0],[0,0]);var bitHeader=info.Add(Txt("",14,Bright,true));
        var detail=info.Add(Txt("",12.4,Sub,false,false).Margin(0,6),0,1,2);
        var tag=info.Add(Txt("",12.8,Mint,true,true),1);
        panel.Children.Add(Box(info,"#0D1822",Line2,7,new(12,11,12,11)).Margin(0,12));
        var actions=new WrapPanel();panel.Children.Add(actions.Margin(0,11));
        panel.Children.Add(Para("采样值取自上升沿前。翻转比较相邻两拍的稳定值，底线标出该阶段的数据依赖。预演使用教学门级副本，只有定位操作会切换主窗口的时钟。",12,Dim).Margin(0,8));
        void SelectBus(int selected,int lane){
            index=selected;
            var t=Pick();bit=lane<0?BestBit(t):lane;
            int u=t.Unit(F,bit);var step=Current();
            bool present=u>=0;
            int now=t.At(bit),was=(int)(t.Previous>>bit&1);
            bitHeader.Text=WalkBit(t,bit)+"    "+(t.Flips(bit)?was+" → "+now:now+"   稳定")+"     ·     "+(t.Uses(bit)?"属于本级依赖":"未标为本级依赖");
            tag.Text="N"+t.Wires[bit]+(present?"   教学门 "+(u+1)+"   "+F.Units[u].Kind:u==-2?"   CONST":"   INPUT");
            detail.Text=t.Role+"   /   "+(present?F.Owner(u).Path:u==-2?"固定电平":"输入端口或指令存储位");
            detail.ToolTip=detail.Text;
            actions.Children.Clear();
            void Link(string name,WalkLink dest,string icon,bool primary=false){
                var b=Btn(name,()=>FollowSample(story,step,t,bit,dest),icon,accent:primary);b.Padding=new(12,6,12,6);
                actions.Children.Add(b.Margin(0,0,8,4));
            }
            Link("停在这一拍",WalkLink.Time,"time");
            if(present)Link("查看逻辑门",WalkLink.Logic,"CPU");
            if(step.Buses.Any(q=>q.Label=="C1…C32"))Link("进位波形",WalkLink.Carry,"time");
            if(u!=-2)Link("定位版图与导通管",WalkLink.Silicon,"probe",true);
            matrix.InvalidateVisual();
        }
        void RowAt(int j){
            chosen=j;var snap=Current();
            label.Text=(story.Cache?cachePhases[snap.Stage]:Computer.Stages[snap.Stage]+"   "+Computer.StagesZh[snap.Stage])
                +"    /    "+snap.Caption+"      ·      "+(snap.Recorded?"历史":snap.Cycle==story.Origin?"当前":"预演");
            explanation.Text=snap.Detail;
            matrix.Height=38*snap.Buses.Length+3;
            scroll.ScrollToTop();
            int preferred=Array.FindIndex(snap.Buses,b=>b.Label=="C1…C32");
            if(preferred<0)preferred=Array.FindIndex(snap.Buses,b=>b.Label is "Instr" or "RegData" or "wb_data" or "RD1" or "MemAddr" or "OutData" or "M_Value");
            if(preferred<0)preferred=Array.FindIndex(snap.Buses,b=>b.Active!=0);
            SelectBus(Math.Max(0,preferred),preferred>=0&&snap.Buses[preferred].Label=="C1…C32"?15:-1);
            if(preferred>=0)scroll.ScrollToVerticalOffset(Math.Max(0,preferred*38-maxH*.47));
            toc.InvalidateVisual();
        }
        toc.Draw=i=>{
            foreach(var (j,r) in steps.Index()){
                double y=2+56*j;bool selected=j==chosen;
                string ink=story.Cache?Gold:StageColors[r.Stage];var box=new Rect(0,y,i.W-5,51);
                if(j>0)i.L(11,y-28,11,y+18,Line2,1.3);
                i.Circle(11,y+17,5.5,selected?ink:Bg,ink,1.4);
                i.Rect(24,y,box.Width-24,51,selected?Alpha(ink,.14):i.Over(box)?Lift:"#101B25",6,selected?Alpha(ink,.61):Line);
                string stage=story.Cache?(r.Stage+1).ToString():Computer.Stages[r.Stage];
                i.T($"{stage}   ·   {r.Cycle:D3}",35,y+5,12.9,selected?ink:Sub,true,1,box.Width-39);
                i.T(r.Outcome!=""?r.Outcome+"   "+(r.Squashed?"":r.Caption):r.Caption,35,y+25,12.1,r.Squashed?Gold:selected?Bright:Sub,false,0,box.Width-39);
                if(r.Cycle==story.Origin)i.Circle(box.Right-11,y+14,3.1,Mint);
                i.Target(box,"walk-stage-"+j,()=>RowAt(j),r.Detail);
            }
        };
        matrix.Draw=i=>{
            var row=Current();
            double x0=i.W>660?139:101,last=i.W-102;
            double dx=Math.Max(1,(last-x0)/32);
            foreach(var (j,t) in row.Buses.Index()){
                double y=j*38+1;var rect=new Rect(0,y,i.W-3,35);bool on=index==j;
                if(on||i.Over(rect))i.Rect(0,y,rect.Width,35,on?"#172D3A":Lift,5,on?"#33566C":Line2);
                else if((j&1)==0)i.Rect(0,y,rect.Width,35,"#101A24",4);
                i.T(t.Label,9,y+8.5,12.2,on?Bright:Sub,true,1,x0-13);
                i.T(t.Format(t.Value),i.W-12,y+8.4,12.7,on?Bright:Sub,true,1,96,1);
                i.Target(rect,"walk-bus-"+j,()=>SelectBus(j,-1),t.Role+"   /   "+t.Format(t.Previous)+" → "+t.Format(t.Value));
                if(t.Width<32)i.L(x0+3,y+17,last-t.Width*dx-5,y+17,Line2,.8);
                for(int k=0;k<t.Width;k++){
                    int lane=k;bool selected=on&&k==bit;
                    double px=last-(k+1)*dx,space=dx>=9&&(k+1)%4==0?2.6:.7;
                    int v=t.At(k);
                    string ink=t.Flips(k)?v==1?Gold:Ice:v==1?"#CDE4E8":"#55717D";
                    var cell=new Rect(px,y+4,dx,28);
                    i.Rect(px+space,y+6,Math.Max(.5,dx-space-.5),21,selected?ink:t.Flips(k)?Alpha(ink,.18):v==1?"#2B434F":"#142332",1.8,
                        selected||i.Over(cell)?Bright:null);
                    if(dx>=8.35)i.T(v.ToString(),px+(dx+space)*.5,y+8.3,Math.Min(12.8,dx-1),selected?Bg:ink,true,1,0,.5);
                    if(t.Uses(k))i.L(px+space,y+29,px+dx-.45,y+29,Mint,2.1);
                    i.Target(cell,$"walk-{j}-{lane}",()=>SelectBus(j,lane),
                        WalkBit(t,k)+"   N"+t.Wires[k]+"    "+(t.Flips(k)?(1-v)+" → "+v:v+"   稳定")+"\n"+t.Role+
                        (t.Uses(k)?"   ·   本级依赖":"")+"\n双击查看实际物理节点",
                        ()=>FollowSample(story,row,t,lane,WalkLink.Silicon));
                }
            }
        };
        RowAt(chosen);nav.ScrollToVerticalOffset(Math.Max(0,chosen*56-maxH/2+30));
    }
}

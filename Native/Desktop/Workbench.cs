namespace ChipLab.Desktop;
public sealed partial class Shell
{
    bool forcedCode,showTimeline;
    bool AutoHideCode=>!forcedCode&&ActualWidth<1190&&quadOpen;
    void SizeWorkbench(){
        bool tight=ActualHeight<775;
        main.RowDefinitions[0].Height=new(immersive?0:tight?44:49);
        main.RowDefinitions[2].Height=new(immersive?0:C.Piped?(showTimeline?(tight?191:224):59):39);
        main.RowDefinitions[3].Height=new(immersive?0:tight?46:52);
        stage.RowDefinitions[0].Height=new(immersive||quadOpen?0:41);
        stage.RowDefinitions[3].Height=new(immersive?0:35);
        if(toolrow.Parent is Border panel)panel.Visibility=immersive||quadOpen?Visibility.Collapsed:Visibility.Visible;
        double codeWidth=immersive||!sidebar||AutoHideCode?0:Math.Clamp(ActualWidth*.182,237,295);
        body.ColumnDefinitions[0].Width=new(codeWidth);
        if(body.Children.Count!=0)body.Children[0].Visibility=codeWidth==0?Visibility.Collapsed:Visibility.Visible;
    }
    void DrawCrumb(Ink i){
        if(!laid)return;
        double x=4,y=(i.H-28)/2;
        void Cell(string text,string name,Action visit,string hint,bool active=false,double max=98){
            double width=Math.Min(i.W-x-1,Math.Min(max,Math.Max(40,text.Sum(c=>c<128?7.5:13)+19)));
            if(width<29)return;
            var rect=new Rect(x,y,width,28);
            if(i.Over(rect))i.Rect(x,y,width,28,Lift,2);
            if(active)i.L(x+7,i.H-1.5,x+width-7,i.H-1.5,Nav,2);
            i.T(text,x+width/2,y+4.3,12.8,active?Nav:Sub,active,0,width-5,.5);
            i.Target(rect,"command-"+name,visit,hint,caption:text);x+=width;
        }
        if(!quadOpen)return;
        if(i.W-x<65||quad is not {} q)return;
        i.L(x+8,y+5,x+8,y+23,Line2);x+=15;
        var view=Atlas;
        if(q.Diagram&&view is {ModuleOpen:true,Browser:{} browser}){
            var frame=browser.Current;
            string where=ModuleTitle(frame.Name);
            if(frame.Nodes.Length>1&&frame.Pick!=null)where+="  /  "+frame.Pick.Tag+"["+frame.Lane+"]";
            i.T(where,x+6,y+5,12.7,Bright,false,0,i.W-x-6);
        }else if(q.Diagram&&view.Path.Count>1){
            int start=Math.Max(1,view.Path.Count-(int)((i.W-x)/104)-1);
            for(int n=start;n<view.Path.Count&&i.W-x>38;n++){
                var part=view.Path[n];int depth=n;
                if(n>1){i.T("›",x,y+2,14,Dim);x+=12;}
                Cell(part.Name,"depth-"+n,()=>{ChartGo(view,depth);if(space==SpaceMode.Lead)SetSpace(space,3);},
                    "返回 "+part.Name+"，不改变当前时钟",false,146);
            }
        }else{
            var selected=ChartSelection(view.Here);
            string target=view.Here.ExtensionGate>=0?"扩展图  /  "+F.Owner(view.Here.ExtensionGate).Name:
                view.Elsewhere?.Name??(selected!=null?IsSystemPart(selected)?selected.Name:Book[selected.Parent].Title(selected):view.NoSymbol?"仅版图":BlockTitle(view.Root));
            string? label=q.Choice?.Label;
            string location=label==null||label==target?target:label.StartsWith(target+" ·",StringComparison.Ordinal)?label:target+"  /  "+label;
            i.T(location,x+6,y+5,12.7,Bright,false,0,i.W-x-6);
        }
    }
    void ClockRail(Ink i){
        if(C.Piped){PipeRail(i);return;}
        double x=13,center=i.H*.5;
        string title=C.End?"已结束   ·   点重播或回退一拍":C.Isolated?"请求  "+C.Memory:(F.High?$"C{C.Cycle} 组合   ":"")+C.Slots[0].Address+"   "+C.Slots[0].Label;
        double width=Math.Clamp(i.W*.31,270,470);
        var jump=new Rect(x,2,width-16,i.H-4);
        if(i.Over(jump))i.Rect(x,2,jump.Width,jump.Height,NavFill,2);
        i.T(title,x+6,center-10,13.1,Bright,true,1,width-54);
        i.T("J ↗",x+width-21,center-8.5,11.7,Nav,false,1,33,1);
        i.Target(jump,"walk",WalkDialog,"本指令实际信号和提交位置 · J");
        x+=width;i.L(x-6,6,x-6,i.H-6,Line);
        if(playUnit!=0&&tracked==0){
            var path=new Rect(x,4,86,i.H-8);
            i.Rect(path.Left,path.Top,path.Width,path.Height,i.Over(path)?NavFill:Teal,3);
            i.T("逐步看路径",x+43,center-9,12.2,Mint,true,0,81,.5);
            i.Target(path,"step-path",()=>SelectIncrement(0),"切到「逐步」，时钟和程序不变。下次按 → 时，"+(C.Isolated?"沿着这次访问查看各个环节。":"按顺序查看本拍的各个阶段。"));x+=94;
        }else{i.T("观察点",x+6,center-9,12.3,Dim,false,0,57);x+=63;}
        double dx=(i.W-x-13)/6;
        for(int k=0;k<6;k++){
            int n=k;var pos=new Rect(x+k*dx,2,dx-6,i.H-4);bool here=C.End?F.High&&k==5:C.Scope==k;
            var text=k==5?F.High?$"C{F.ClockCount} 已采样":"上升沿":C.Isolated?cachePhases[k]:Computer.Stages[k]+"  "+Computer.StagesZh[k];
            if(here||i.Over(pos))i.Rect(pos.Left,pos.Top,pos.Width,pos.Height,here?NavFill:Lift,2);
            if(here)i.L(pos.Left+4,i.H-1.5,pos.Right-4,i.H-1.5,Nav,2);
            i.T(text,pos.Left+pos.Width*.5,center-9.6,12.9,here?Nav:Sub,here,0,pos.Width-5,.5);
            if(k<5)i.T("›",pos.Right+2,center-11,15,Dim,false,0,8,.5);
            i.Target(pos,"stage"+n,()=>FocusStage(n),C.End?"程序已结束。切换观察点不会重新执行，点重播或回退可查看先前指令。":
                k==5?"沿前采样，同一条指令":"在同一拍切换观察位置");
        }
    }
    void PipeRail(Ink i){
        var decision=C.Decision;
        double w=146,dx=(i.W-w-103)/5;
        var chart=new Rect(9,3,127,25);var walk=new Rect(9,30,51,23);var trace=new Rect(63,30,73,23);
        void Link(Rect r,string label,string key,Action visit,string tip){
            if(i.Over(r))i.Rect(r.Left,r.Top,r.Width,r.Height,NavFill,2);
            i.T(label,ChartCenter(r).X,r.Top+3,12.3,Nav,false,0,r.Width-2,.5);i.Target(r,key,visit,tip,caption:label);
        }
        Link(chart,showTimeline?"收起时空图  ▴":"逐拍时空图  ▾","timeline",()=>{showTimeline=!showTimeline;SizeWorkbench();stageStrip.InvalidateVisual();},"横轴时钟，纵轴为动态指令。只读已执行的拍及当前拍。");
        Link(walk,"J ↗","walk",WalkDialog,"追踪信号");
        Link(trace,tracked>0?"#"+tracked+" ×":"追踪 T","track",()=>{if(tracked!=0){tracked=0;Sync();}else Track(focusStage);},"跟随动态取指编号");
        var pair=SelectedForward;
        for(int k=0;k<6;k++){
            int n=k;bool edge=k==5;var r=new Rect(w+k*dx,4,edge?95:dx-2,49);
            bool active=C.End?F.High&&edge:k==C.Scope;
            i.L(r.X-1,8,r.X-1,49,Line);
            if(active||i.Over(r))i.Rect(r.X,r.Y,r.Width,r.Height,active?NavFill:Lift);
            if(active)i.L(r.Left+1,54,r.Right-1,54,Nav,2);
            var stage=edge?default:C.Slots[k];bool valid=stage.Valid&&stage.InProgram;
            bool hold=!edge&&decision.Holds(k);
            string id=edge?"↑  上升沿":(F.High&&k==0?$"C{C.Cycle} · ":"")+Computer.Stages[k]+"  "+Computer.StagesZh[k]+(valid?"   #"+stage.Token:"");
            string line=edge?(F.High?$"C{F.ClockCount} 已采样":C.Sampling?"待锁存":"沿前"):
                (hold?"保持  ":decision.Squashes(k)&&valid?"冲刷  ":"")+(valid?stage.Address+"  "+stage.Op:stage.Valid?"—":"气泡");
            if(valid&&stage.Token==tracked)i.L(r.X+6,4,r.Right-5,4,MapPick,2);
            else if(valid&&pair is {} route&&(k==2||k==route.Stage))i.L(r.X+6,4,r.Right-5,4,StageColor(k),2);
            i.T(id,r.X+10,8,12.3,active?Nav:valid?StageColor(k):Dim,true,0,r.Width-16);
            i.T(line,r.X+10,28,12.5,hold?MapControl:valid?Bright:Sub,false,1,r.Width-16);
            i.Target(r,"stage"+k,()=>FocusStage(n),edge?"查看沿前采样":stage.Label+" · "+decision.Cause+" · 双击跟随取指编号",edge?null:()=>Track(n));
        }
        if(showTimeline)DrawTimeline(i,58);
    }
    static string TimelineAction(PipeDecision d,bool exValid,bool now)=>d.BusHold?
        (d.Interlock?"等总线 + 相关":"全级保持"):d.Flush?(now?"将冲刷":"冲刷"):
        d.Bubble?(now?"将插气泡":"插入气泡"):!exValid?"EX 空":"";
    static string DecisionHint(PipeDecision d)=>d.BusHold?
        "总线未就绪，PC 与全部流水级保持。"+(d.Interlock?"数据相关仍在，等待解除后再判断是否插入气泡。":"本沿不插入气泡。"):
        d.Redirect?d.Cause+"，冲刷更年轻的流水级。WB 另查提交资格。":
        d.Bubble?d.Cause+"，保持 PC 和 IF/ID，向 ID/EX 插入气泡。后级继续前进。":
        d.Flush?"分支确认，冲刷取指级。":"各有效级按使能推进。";
    void DrawTimeline(Ink i,double y){
        i.Rect(0,y,i.W,i.H-y,Paint.Canvas);i.L(0,y,i.W,y,Line);
        int recent=Math.Min(C.History.Count,Math.Clamp((int)((i.W-216)/82)-1,4,11));
        var rows=C.History.TakeLast(recent).Select(e=>(e.Cycle,e.Slots,e.Decision)).Append((C.Cycle,C.Slots,C.Decision)).ToArray();
        var columns=Math.Max(8,rows.Length);double x0=187,step=(i.W-x0-9)/columns;
        int limit=i.H<200?5:6;double rowHeight=Math.Min(20.3,(i.H-y-42)/limit);
        var visible=rows.SelectMany(row=>row.Item2).Where(s=>s.Valid&&s.InProgram).DistinctBy(s=>s.Token).OrderBy(s=>s.Token).TakeLast(limit).ToArray();
        i.T("动态指令   /   时钟 →",17,y+4,12.2,Dim,true);
        for(int k=0;k<visible.Length;k++){
            var v=visible[k];double baseline=y+24+rowHeight*k;
            i.T("#"+v.Token,17,baseline,11.9,Nav,true,1,48);
            i.T(v.Address+"  "+v.Op,66,baseline,11.9,Bright,false,1,116);
        }
        for(int j=0;j<rows.Length;j++){
            var (clock,slots,d)=rows[j];double x=x0+j*step;
            bool now=j+1==rows.Length;if(now)i.Rect(x,y+1,step,i.H-y-1,Alpha(Nav,.09));
            i.T("C"+clock+(now?"  当前":""),x+step/2,y+4,11.8,now?Nav:Dim,true,1,step-3,.5);
            for(int k=0;k<visible.Length;k++){
                var slot=slots.FirstOrDefault(s=>s.Valid&&s.Token==visible[k].Token);
                if(!slot.Valid)continue;
                bool hold=d.Holds(slot.Stage),killed=d.Squashes(slot.Stage);
                string tag=killed?slot.Stage==3?"取消":"冲刷":Computer.Stages[slot.Stage]+(hold?" ‖":"");
                double yy=y+24+rowHeight*k;
                i.T(tag,x+step/2,yy,12,killed?Red:hold?MapControl:StageColor(slot.Stage),true,1,step-4,.5);
                if(now){
                    int at=slot.Stage;
                    i.Target(new(x+2,yy,step-4,rowHeight),"time-track-"+slot.Token,()=>Track(at),
                        $"跟随 #{slot.Token}    {slot.Label}    {d.Cause}");
                }
            }
            string action=TimelineAction(d,slots[2].Valid,now);
            if(action!="")i.T(action,x+step/2,i.H-18,11.2,d.BusHold?MapControl:d.Bubble?Nav:Sub,true,0,step-4,.5);
            if(d.BusHold||d.Bubble||d.Flush){
                var info=new Rect(x+1,i.H-21,step-2,20);
                i.Target(info,"time-action-"+clock,()=>{if(now)ExplainEdge();else Run(()=>C.Seek(clock-1));},
                    DecisionHint(d)+(now?" · 查看本拍依据":" · 回到这一拍沿前"));
            }
        }
    }
}

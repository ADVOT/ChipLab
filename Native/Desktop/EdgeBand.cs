namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // The readout stays at screen scale while the actual circuit can rotate
    // and zoom. Its time base is explicit: the previous ↑ and the current D.
    double EdgeBand(Ink i,Rect box,CycleFacts x){
        double w=box.Width;
        bool tiny=w<366||box.Height<185,compact=!tiny&&(w<684||box.Height<355);
        double height=tiny?25:compact?60:98;
        if(box.Height<106)return 0;
        double y=box.Bottom-height;
        i.Rect(box.Left,y,w,height,Pane);
        i.L(box.Left,y,box.Right,y,Line2);
        string why=WbReason(x),what=MemoryReason(x);
        var last=C.History.LastOrDefault();
        string summary=x.Stopped?"已停止":x.Flow.BusHold?"等总线   ‖   无写入":
            x.Flow.Exception?(x.RegisterWrite?"异常   ·   "+why:x.RawStore?what:"异常取消"):
            x.RegisterWrite?(x.Store||x.Load?why+"   /   "+what:why+"   "+Hex(x.Data)):x.Store||x.Load?what:why;
        if(tiny){
            bool receiptOnly=last!=null&&(F.High||x.Stopped);
            string tag=receiptOnly?EdgeReceipt(last!):"C"+x.Cycle+"   "+summary;
            i.T(tag,box.Left+8,y+3,12.2,!receiptOnly&&(x.Flow.BusHold||x.Flow.Exception)?MapControl:Bright,true,0,w-12);
            return height;
        }
        double left=box.Left+9;
        void Zone(Rect r,string id,string label,string ink,double size,string tip,Action hit,bool mono=false){
            if(i.Over(r))i.Rect(r.Left,r.Top,r.Width,r.Height,NavFill,1);
            i.T(label,r.Left+4,r.Top+(r.Height-size*1.45)*.5,size,ink,true,mono?1:0,r.Width-8);
            i.Target(r,"edge-"+id,hit,tip,caption:label);
        }
        string trace=x.Flow.BusHold?"保持":x.Flow.Bubble?"插气泡":x.Flow.Redirect?"重定向":x.Flow.Flush?"冲刷":"采样";
        string pc="PC "+Hex(x.Pc,4)+" → "+Hex(x.PreviewPc,4);
        string title="C"+x.Cycle+(F.High?" 下次↑   ":" 沿前   ");
        if(compact){
            string header=(x.Stopped?"":title)+summary+(w>469&&!x.Stopped&&!summary.Contains(what)?"    /    "+(x.Flow.Exception||x.Flow.BusHold?pc:what):"");
            Zone(new(left,y+2,w-20,27),"compact",header,Nav,12.4,pc+"    "+what+"    "+why,()=>ExplainEdge());
        }else{
            double[] pos=[left,left+w*.326,left+w*.664,box.Right-7];
            string regId=x.Wb.Valid&&x.Wb.InProgram?IdOf(x.Wb,C.Piped):"无有效写回级";
            string memId=x.Issue.Valid&&x.Issue.InProgram?IdOf(x.Issue,C.Piped):"无有效访存级";
            string valid="wb_we="+Bits01(x.WritePin)+(w>925&&x.RegisterWrite?"   rd="+x.Destination:"");
            string dest=x.RegisterWrite?"待写 "+Asm.R(x.Destination)+"  "+Hex(x.Data):why;
            string wbHint=$"wb_valid={F.Sys("wb_valid")}    {valid}    wb_rd={x.Destination}    wb_data={Hex(x.Data)}";
            string memHint=$"MemWrite={Bits01(x.RawStore)}    valid={Bits01(x.RequestValid)}    ready={Bits01(x.Ready)}    bus_accept={Bits01(x.Accepted)}";
            string pcHint="原 NPC "+Hex(x.RawNpc,4)+"   /   next_pc "+Hex(x.PcInput,4)+"   /   预计采样 "+Hex(x.PreviewPc,4);
            for(int k=1;k<3;k++)i.L(pos[k]-5,y+10,pos[k]-5,y+61,Line);
            Rect Row(int k,double dy)=>new(pos[k],y+dy,pos[k+1]-pos[k]-10,27);
            Zone(Row(0,3),"wb_we",regId+"   ·   "+valid,Sub,12.2,wbHint,()=>EdgePin("wb_we"));
            Zone(Row(0,31),"wb_data",dest,x.RegisterWrite?MapWrite:Bright,w<800?13.2:14,wbHint,()=>EdgePin("wb_data"));
            Zone(Row(1,3),"bus_accept",memId+"   ·   accept="+Bits01(x.Accepted),Sub,12.2,memHint,()=>EdgePin("bus_accept"));
            string destMem=what+(x.Store&&w>=800?" ← "+Hex(x.Memory.Data):"");
            Zone(Row(1,31),"transaction",destMem,x.Store||x.Load?Mint:x.RawStore||x.Flow.BusHold?MapControl:Bright,13.4,memHint,()=>
                EdgePin(x.Store?"Cache.WE":x.Load?"Cache.RE":x.Flow.BusHold?"bus_hold":x.Flow.Exception?"exception":"bus_valid"));
            Zone(Row(2,3),"next_pc",x.Stopped?"执行结束":title+" · "+trace,Sub,12.2,pcHint,()=>EdgePin("next_pc"));
            Zone(Row(2,31),"pc",x.Stopped?"PC "+Hex(x.Pc,4):pc,Ice,w<850?12.7:13.5,pcHint,()=>ExplainEdge());
        }
        double foot=box.Bottom-31;
        i.L(left,foot,box.Right-9,foot,Line);
        string receipt=last==null?"尚未采样 · 当前是首个上升沿之前":EdgeReceipt(last);
        Zone(new(left,foot+2,w-122,27),"receipt",receipt,Sub,11.9,receipt,()=>ExplainEdge());
        Zone(new(box.Right-101,foot+2,94,27),"why","本拍依据  ↗",Nav,12.8,"从原始信号追到实际写入和 PC",()=>ExplainEdge());
        return height;
    }
}

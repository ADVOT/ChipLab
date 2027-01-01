namespace ChipLab.Desktop;
public sealed partial class Shell
{
    int RamCount=>C.Linked?1024:32;
    int RamSelection=>Math.Clamp(ramLine,0,RamCount-1);
    int[] RamNets(int index)=>C.Linked?F.MainRam[index&3].Rows[index]:F.Dm!.Rows[index];
    void NavigateRam(int words){
        ramFollow=false;ramLine=Math.Clamp(RamSelection+words,0,RamCount-1);
        SetToolbar();Sync();
    }
    void DrawRam(Ink i){
        int n=RamSelection;
        uint address=(uint)(n<<2);
        i.T(C.Linked?"主存阵列":"底版数据 RAM",18,16,19.6,Bright,true);
        i.T(C.Linked?"4 KiB  ·  字节寻址":"128 B  ·  字节寻址",i.W-19,21,13,Sub,false,0,0,1);
        var mem=C.Memory;
        uint mask=C.Linked?4095u:127u;
        bool active=mem.Active&&!C.End;
        var bus=mem.Address&mask;
        string hint=active?mem+"   /   "+(C.Linked?C.Hit?mem.Writing?"命中，直写主存":"命中，从缓存取数":"缺失，装入整块":"原始 DM 端口"):"按字节地址查看每个字，滚轮移动到相邻块";
        i.T(hint,19,51,12.6,active?Gold:Dim,false,0,i.W-38);
        double y=89;
        double cw=(i.W-116)/4;
        int rows=Math.Clamp((int)((i.H-y-100)/33),3,RamCount/4);
        double pitch=Math.Clamp((i.H-y-90)/rows,23,45);
        int start=Math.Clamp(n/4-rows/2,0,RamCount/4-rows);
        i.T("块首地址",19,y,12.1,Dim);
        for(int j=0;j<4;j++)i.T("+"+(4*j).ToString("X2"),98+cw*(j+.5),y,13,Sub,true,1,0,.5);
        y+=26;
        for(int k=0;k<rows;k++){
            int row=start+k;
            bool selected=n/4==row;
            i.Rect(11,y,i.W-22,pitch-3,selected?"#162935":k%2==0?"#141F2B":"#101A25",5);
            i.T(Hex((uint)row*16,3),20,y+pitch*.5-10,12.6,selected?Mint:Dim,true,1);
            for(int j=0;j<4;j++){
                int index=row*4+j;
                uint word=F.RamWord((uint)index*4);
                var r=new Rect(98+j*cw,y,cw-3,pitch-3);
                bool on=index==n,live=active&&index==bus/4&&(!C.Linked||mem.Writing||!C.Hit);
                if(on||live||i.Over(r))i.Rect(r.X,r.Y,r.Width,r.Height,on?Teal:live?Alpha(Gold,.09):Lift,5,live?Gold:on?Mint:Line2);
                i.T(word.ToString("X8"),r.X+r.Width*.5,y+pitch*.5-10,Math.Min(14.3,cw/6.2),live?Gold:on?Mint:word==0?Dim:Bright,on||live,1,0,.5);
                i.Target(r,"ram"+index,()=>{ramLine=index;ramFollow=false;inspectorScroll.ScrollToHome();SetToolbar();Sync();},$"{Hex((uint)index*4,3)}    {Hex(word)}\n{word}   /   {unchecked((int)word)}",()=>ShowCell(F.Drivers[RamNets(index)[ramBit]]));
            }
            y+=pitch;
        }
        y=i.H-55;double dx=(i.W-34)/32;
        var bits=RamNets(n);
        for(int index=0;index<32;index++){
            int bit=31-index,id=bits[bit];
            var b=new Rect(17+dx*index,y,dx-(bit%4==0?4:1),29);
            string ink=F.Values[id]!=0?Mint:Ice;
            i.Rect(b.X,b.Y,b.Width,b.Height,F.Values[id]!=0?Teal:Lift,3,bit==ramBit?Bright:i.Over(b)?Sub:Line);
            i.T(F.Values[id].ToString(),b.X+b.Width/2,b.Y+5,12.7,ink,true,1,0,.5);
            if(bit%4==0||bit==31)i.T(bit.ToString(),b.X+b.Width*.5,b.Bottom+2,10.5,Dim,false,1,0,.5);
            i.Target(b,"ram-bit-"+bit,()=>{ramBit=bit;Sync();},$"bit {bit}  ·  N{id}  ·  双击进入触发器",()=>ShowCell(F.Drivers[id]));
        }
    }
    void RamInspector(){
        int n=RamSelection;uint addr=(uint)n*4;var bits=RamNets(n);uint word=F.Word(bits);int src=F.Drivers[bits[ramBit]];
        Small("主存   /   沿前数据",Mint);Head(Hex(addr,3));
        if(C.Linked){Pair("所在存储体","Bank "+(n&3));Pair("物理行",(n>>2).ToString());Pair("底版行",n.ToString(),Sub);}
        Pair("十六进制",Hex(word),Mint);Pair("无符号字",word.ToString());Pair("有符号字",unchecked((int)word).ToString());
        Pair("下一状态",Hex(Fabric.Read(bits,F.Preview)),Gold);
        Dual("‹  前一字","后一字  ›",()=>NavigateRam(-1),()=>NavigateRam(1));
        Section("数据位 "+ramBit);
        Pair("信号","N"+bits[ramBit]);Pair("Q",F.Values[bits[ramBit]].ToString(),Mint);
        Pair("驱动","U"+(src+1));
        Op(C.Linked&&HasBank?"定位存储体版图中的触发器":"查看存储触发器",()=>ShowCell(src),"CPU",true);
        Op("进入 RAM 电路",()=>Enter(F.Owner(src).Parent,F.Owner(src)),"layers");
        if(C.Linked){
            Section("地址映射");
            Pair("Tag [11:6]",Asm.Bits(addr>>6,6),Gold);
            Pair("组号 [5:4]",((addr>>4)&3).ToString(),Mint);
            Pair("块内字 [3:2]",((addr>>2)&3).ToString(),Ice);
            var ways=C.Ways(n>>2&3);
            var hit=ways.FirstOrDefault(q=>q.Valid&&q.Tag==addr>>6);
            Pair("当前缓存",hit==null?"未驻留":"Way "+hit.Index,hit!=null?Mint:Dim,false);
            Op("定位到第 "+(n>>2&3)+" 组",()=>{ChangeView(Area.Cache,2);inspectSet=n>>2&3;inspectWay=hit?.Index??-1;SelectPart(hit?.Block.Owner??C.Groups[inspectSet].Owner!);},"Cache");
            TextLine("每个块 16 字节。底版四个物理存储体按块内字选择，逻辑地址空间为 4 KiB。");
        }else TextLine("DM 取字地址的低 5 位，32 个字共 128 字节。");
    }
    double historyDrag,historyRowDrag;
    void ScrollTime(double delta){historyDrag+=delta*135;scene.InvalidateVisual();}
    void DrawTime(Ink i){
        bool isolated=C.Isolated;
        int total=C.History.Count;
        int steps=total+(C.End?0:1);
        if(steps==0){i.T("没有请求。编辑请求队列后可逐拍查看。",22,18,15);return;}
        double x0=107;
        int visible=Math.Clamp((int)((i.W-x0-14)/110),3,14);
        double column=(i.W-x0-14)/visible;
        int maxSkip=Math.Max(0,steps-visible);historyDrag=Math.Clamp(historyDrag,0,column*maxSkip);
        int start=maxSkip-(int)Math.Round(historyDrag/column);
        int end=Math.Min(steps,start+visible);
        double[] dy=isolated?[0,1,2,3]:[0,1,2,3,4];
        i.T(isolated?"访问记录":C.Piped?"流水线时序":"单周期时序",20,15,19,Bright,true);
        int stalls=C.History.Count(q=>q.Decision.BusHold),bubbles=C.History.Count(q=>q.Decision.Bubble),flushes=C.History.Count(q=>q.Flushed);
        string metric=isolated?$"访问 {total:N0}   ·   命中 {C.History.Count(q=>q.Hit):N0}":$"已提交 {C.Retired}   ·   等总线 {stalls}   ·   插气泡 {bubbles}   ·   冲刷 {flushes}   ·   CPI "+(C.Retired>0?((double)total/C.Retired).ToString("0.00"):"—");
        i.T(metric,i.W-17,19,13.3,Sub,false,0,i.W-222,1);
        i.T("拖动或滚轮查看历史  ·  点击时钟回到该拍沿前",20,47,12.5,Dim);
        double y0=126;
        double pitch=Math.Clamp((i.H-284)/dy.Length,36,66);
        double y1=y0+pitch*dy.Length;
        double channel=Math.Clamp((i.H-y1-23)/(isolated?4:6),21,39);
        string[] names=isolated?["请求","组 / 路","结果","数据"]:Computer.Stages;
        for(int k=0;k<dy.Length;k++)i.T(names[k],20,y0+k*pitch+pitch/2-11,14,StageColor(k),true,1);
        string[] trace=isolated?["Read","Write","Hit","Put"]:C.Extended?["Stall","Flush","Commit","Accept","IRQ","Exc"]:["Stall","Flush","RegWrite","MemRead","MemWrite","Hit"];
        for(int k=0;k<trace.Length;k++)i.T(trace[k],20,y1+13+channel*(k+.5)-9,12.1,Dim,false,1);
        i.T("CLK",19,y0-32,13,Dim,true,1);
        bool[] last=new bool[trace.Length];
        for(int n=start;n<end;n++){
            int clk=n;
            bool now=n==total;
            var t=now?null:C.History[n];
            bool stall=t?.Stalled??C.Stall,flush=t?.Flushed??C.Flush;
            var mem=t?.Mem??C.Memory;var slots=t?.Slots??C.Slots;
            bool hit=t?.Hit??C.Hit;
            double x=x0+(n-start)*column;
            var r=new Rect(x,y0-43,column-3,Math.Max(24,i.H-y0+33));
            if(now||i.Over(r))i.Rect(x,r.Y,r.Width,r.Height,now?Alpha(Mint,.075):Lift,6,now?Alpha(Mint,.65):Line2);
            i.T((n+1).ToString("000"),x+column*.5,y0-33,14.1,now?Mint:Bright,true,1,0,.5);
            for(int k=0;k<dy.Length;k++){
                int stageId=k;double y=y0+k*pitch;
                bool value=isolated?mem.Active:slots[k].Valid&&slots[k].InProgram;
                bool global=t!=null?t.SystemEvent?.Redirect==true:C.Extended&&F.Sys("redirect")==1;
                bool held=t!=null?t.SystemEvent?.Held==true:C.Held;
                bool fault=t!=null?t.SystemEvent is { Interrupt:true } or { Exception:true }:C.Extended&&F.Sys("trap")==1;
                bool killed=!isolated&&flush&&(global?C.Piped?k<3||k==3&&fault: t!=null?t.SystemEvent?.Exception==true:F.Sys("exception")==1:k==0);
                string tint=killed?Red:stall&&!isolated&&(held||k<2)?Gold:StageColor(k);
                bool on=value&&!killed;
                i.Rect(x+3,y+2,column-8,pitch-6,on?Alpha(tint,.105):Alpha(Dim,.048),5,killed?Alpha(Red,.51):Line);
                string upper,lower;
                if(isolated){
                    int way=t?.Way??C.Way;
                    upper=k switch{0=>mem.Op+" "+Hex(mem.Address,3),1=>(mem.Address>>4&3)+" / "+way,2=>hit?"命中":"缺失",_=>Hex(mem.Writing?mem.Data:t?.Value??C.OutData)};
                    lower="";
                }else{
                    upper=value?slots[k].Op:slots[k].Valid?"—":"气泡";
                    lower=value?killed?"冲刷":stall&&(held||k<2)?"保持":slots[k].Address:"";
                }
                bool split=lower!=""&&pitch>46;
                i.T(upper,x+column*.5,y+pitch*.5-(split?21:11),12.8,value?tint:Dim,true,1,column-13,.5);
                if(split)i.T(lower,x+column*.5,y+pitch*.5,11.8,Sub,false,1,column-13,.5);
            }
            bool[] levels=isolated?[mem.Reading,mem.Writing,mem.Active&&hit,mem.Writing||mem.Reading&&!hit]:C.Extended?
                [stall,flush,t?.Committed??C.Committing,mem.Active,t?.SystemEvent?.Interrupt??(F.Sys("interrupt")==1),t?.SystemEvent?.Exception??(F.Sys("exception")==1)]:
                [stall,flush,(t?.WriteReg??C.WriteReg)>=0,mem.Reading,mem.Writing,C.Linked&&mem.Active&&hit];
            for(int k=0;k<levels.Length;k++){
                bool high=levels[k];double y=y1+13+k*channel;
                double lowY=y+channel*.81,highY=y+channel*.21;
                string color=k<2&&!isolated?Gold:k==levels.Length-1?Ice:Mint;
                i.L(x,lowY,x+column,lowY,Line);
                if(high)i.Rect(x,highY,column,lowY-highY,Alpha(color,.09));
                i.L(x,high?highY:lowY,x+column,high?highY:lowY,high?color:Line2,1.8);
                if(n>start&&last[k]!=high)i.L(x,lowY,x,highY,color,1.8);
                last[k]=high;
            }
            i.Target(r,"tick"+n,()=>{Run(()=>C.Seek(clk));historyDrag=0;scene.InvalidateVisual();},"回到第 "+(clk+1)+" 拍沿前，后续可重新执行");
        }
        if(start>0)i.T("‹",86,85,19,Dim);
    }
}

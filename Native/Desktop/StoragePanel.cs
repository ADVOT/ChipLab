using ChipLab.Silicon;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    string StorageMessage(StorageStudy s){
        var n=s.Net;
        string L(int node)=>ChannelLevel(s.Value(node));
        var f=s.Bit.Loop;
        int enable=s.Mux[f.SelPin];
        string choice=enable switch{0=>"S=0，选 A0 反馈",1=>"S=1，选 A1 新数据",_=>"选择未知"};
        bool open=s.On(n.Transfer.N)==true&&s.On(n.Transfer.P)==true;
        bool blocked=s.On(n.Transfer.N)==false&&s.On(n.Transfer.P)==false;
        if(s.Value(n.Reset)!=1)return s.Value(n.Reset)==0?"RESET_B 为 0，复位优先。请按当前支路查看。":"复位状态未知，保留实际读数。";
        if(s.Mux[f.OutPin]!=s.Value(n.D))return "选择器 X 与 D 当前不同，请核对中间缓冲与采样。";
        return s.Page switch{
            0=>choice+"，D = "+L(n.D)+(s.Value(n.Clock)==0?"。输入级接收数据。":"。前级此刻保持。"),
            1 when blocked&&s.Value(n.Front)!=s.Value(n.Rear)=>L(n.Front)+" 等在前级。传输门断开，后级保持 "+L(n.Rear)+"。",
            1 when blocked=>"传输门断开。前后级同为 "+L(n.Front)+"，不能据此判断接通。",
            1 when open=>"级间两管接通。前级 "+L(n.Front)+" 与后级 "+L(n.Rear)+" 相连。",
            1=>"级间开关状态不完整，请分别核对两只管的栅值。",
            2 when !s.Routes[n.Rear].Confirmed=>"后级"+s.Routes[n.Rear].Reason+"，未确认完整保持支路。",
            2 when blocked&&s.Routes[n.Rear].Paths.Any(p=>p.Contains(n.Keeper.N)||p.Contains(n.Keeper.P))=>
                "后级反馈"+s.Routes[n.Rear].Reason+"，保持 "+L(n.Rear)+"。共栅为 "+L(n.Common)+"。",
            2 when s.On(n.KeeperEnable.N)!=false||s.On(n.KeeperEnable.P)!=false=>"保持支路状态不完整，请分别核对每只开关。",
            2=>"保持开关已断开，后级为 "+L(n.Rear)+"。共栅为 "+L(n.Common)+"。",
            _ when !s.Route.Confirmed=>"Q   "+s.Route.Reason+"，无法确认完整支路。",
            _ when s.HasEdge&&!s.CompareOld&&s.HasLast&&s.Last[n.Q]==s.Value(n.Q)&&
                BeforeSelect(s)==1=>"沿前写入有效。新旧位都是 "+L(n.Q)+"，Q 没有翻转。",
            _=>"共栅为 "+L(n.Common)+"，"+(s.Route.End==SupplyEnd.High?"P 管拉高":"N 管拉低")+"。Q "+s.Route.Reason+"，值为 "+L(n.Q)+"。"
        };
        int BeforeSelect(StorageStudy visit){
            var m=quad!.Inside;
            return m.Local(m.D.Chips[visit.Bit.Loop.Mux],true)[f.SelPin];
        }
    }
    string StorageLegend(StorageStudy s,TraceView trace){
        var n=s.Net;
        return trace switch{
            TraceView.Toggle=>!s.HasLast?"缺少比较样本，保留原值":Samples(quad!.Inside)+"   ·   绿 0→1    珊瑚 1→0    灰 未变",
            TraceView.Dependency=>"青色标出当前问题所需的输入与控制，信号保持不变也可能参与。",
            _=>n.Name(s.Target)+"  "+s.Route.Reason+(s.Route.Confirmed?
                (s.Route.End==SupplyEnd.High?"   ·   绿 电源":"   ·   蓝 地")+"    紫 单管导通":"   ·   仅显示已知开关状态")
        };
    }
    // Tick.Retired is captured before a possible commit. The saved words
    // belong to its one destination, never to an unrelated selected register.
    readonly record struct RegisterSample(int? Retired,uint? Value,string Status,string Instruction)
    {
        public string Caption(int reg)=>$"已提交 {Retired?.ToString()??"—"} 条    {Asm.R(reg)}={Value?.ToString()??"—"}"+
            (Status==""?"":"    "+Status);
    }
    RegisterSample ReadRegisterSample(StorageStudy s){
        int reg=s.Bit.Word;
        if(!F.High){
            var pins=C.Observe();
            return new(C.Retired,F.Gpr(reg),pins.RegisterWrite&&pins.Destination==reg?$"待写 {pins.Data}":"",pins.Wb.Label);
        }
        if(C.History.LastOrDefault() is not {} tick||tick.Cycle!=C.Cycle-1)
            return s.CompareOld?new(null,null,"",""):new(C.Retired,F.Gpr(reg),"","");
        bool prior=s.CompareOld;
        int retired=tick.Retired+(!prior&&tick.Committed?1:0);
        string label=tick.Slots[4].Label;
        if(!tick.RegisterWrite||tick.WriteReg!=reg){
            uint held=prior?Fabric.Read(F.Cpu.Child("GRF-32").Bus("R"+reg.ToString("00")),F.PreviousLevels):F.Gpr(reg);
            return new(retired,held,"",label);
        }
        if(prior)return new(retired,tick.PriorRegister,$"待写 {tick.WriteData}",label);
        string result=tick.SampledRegister==null?"采样未知":tick.SampledRegister==tick.WriteData?"已写入":"采样与写口不同";
        return new(retired,tick.SampledRegister,result,label);
    }
    void DrawStorage(Ink i,QuadSet q,StorageStudy s){
        if(s.PositionStamp>=0&&s.PositionStamp!=F.Revision){StopTravel(true);s.PositionStamp=-1;}
        var m=q.Inside;s.Read(m,F.High);var n=s.Net;
        var c=m.D.Chips[s.Here];var f=s.Bit.Loop;
        Array.Clear(q.Frames);
        i.Rect(0,0,i.W,i.H,Chrome);
        if(i.W<730||i.H<320){
            if(s.Moving!=null)StopTravel();
            i.T("增大窗口或按 F11 查看采样，Esc 返回来源。",18,16,14,Sub,true,0,i.W-35);
            i.Target(new(8,6,Math.Max(1,i.W-16),39),"storage-close",LeaveStorage,"返回来源");return;
        }
        bool small=i.H<520||i.W<1000;
        double top=small?37:43,strip=small?35:42,rail=small?40:48;
        double left=Math.Clamp(i.W*.445,368,680),right=left+6;
        double y=top+strip+rail,foot=small?56:65;
        var diagram=new Rect(0,y,left,i.H-y-foot);
        var real=new Rect(right,y,i.W-right,i.H-y-foot);
        q.Frames[3]=diagram;q.Frames[4]=real;
        void Control(double x,double t,double w,string label,string key,Action go,string help,bool on=false,bool strong=false,int h=26){
            var b=new Rect(x,t,w,h);
            bool hover=i.Over(b);
            i.Rect(x,t,w,h,on?NavFill:strong?ActionFill:hover?Lift:Pane,3,on?NavLine:hover?Sub:Line);
            i.T(label,x+w/2,t+(h-18)/2,12.3,strong?ActionText:on?Nav:hover?Bright:Sub,true,0,w-4,.5);
            i.Target(b,"storage-"+key,go,help,caption:label);
        }
        double a=(top-26)/2;
        Control(7,a,82,recall==null?"‹ 返回来源":recall.Owner.training==null?"‹ 返回实验":"‹ 回第一课","close",LeaveStorage,
            recall is {} log?"返回 "+log.Source+"，PC "+Hex(log.Pc,4)+" · Esc":"恢复原来的布局、相机和选择，不改变时钟 · Esc",strong:recall!=null);
        double end=i.W-7;
        void End(double width,string text,string id,Action act,string help,bool on=false,bool accent=false){
            end-=width;Control(end,a,width,text,id,act,help,on,accent);end-=4;
        }
        if(recall==null)End(86,F.High?"走下降沿 ↓":"走上升沿 ↑","edge",StorageEdge,"只推进一个真实时钟边沿 · F9",false,true);
        if(s.HasEdge){
            End(55,"沿后","post",()=>StorageSample(false),"回到已采样的高相，不再走时钟",!s.CompareOld);
            End(55,"沿前","pre",()=>StorageSample(true),"回看刚采样的低相快照，不回退主机",s.CompareOld);
        }
        End(71,"四端与管号","pins",StorageDetails,"查 G、D、S、B、器件编号和支路 · Ctrl+G");
        End(28,"＋","next-bit",()=>PickStorageLane((s.IntendedLane+1)%32),"同一寄存器的下一位");
        End(64,BitName(s.Bit),"lanes",StorageBitMenu,"选定具体位，重新按该版图查找");
        End(28,"−","prev-bit",()=>PickStorageLane((s.IntendedLane+31)%32),"同一寄存器的上一位");
        var sample=ReadRegisterSample(s);
        string caption=sample.Caption(s.Bit.Word);
        var load=StorageWord(s,m);UpdateReceiptLane(s,load);
        // Give the selected instant priority over optional instruction and bus
        // details. In the history view the full MEM → WB path is already above.
        string phase=StoragePhase(s);
        double size=small?12.3:13.3,room=end-107;
        string summary=phase+"    "+caption;
        string source="";
        if(load!=null){
            source=load.Key;
            if(recall!=null&&!s.Blind){
                source=s.CompareOld?$"写入有效    ·    待采样 D={load.Bit}":
                    s.HasLast&&s.Last[n.Q] is 0 or 1?"写入有效    ·    "+(s.Changed(n.Q)?
                        $"Q {s.Last[n.Q]} → {s.Value(n.Q)}":"Q 未翻转"):"写入有效";
            }
        }
        double Measure(string line,double em)=>new FormattedText(line,System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),
            FlowDirection.LeftToRight,Face(0,true),em,B(Bright),i.Dpi).Width;
        double reserve=source==""?0:Math.Ceiling(Measure(source,12.6))+27;
        if(reserve>0){
            // Keep the divider stationary when alternating between D and Q.
            double spare=room-Measure(summary,size);
            if(reserve>spare)reserve=0;
            else if(recall!=null&&!s.Blind&&spare>=190)reserve=Math.Max(reserve,190);
        }
        if(recall==null&&room-reserve>390){
            string detail=phase+"    "+sample.Instruction+"    "+caption;
            if(Measure(detail,size)<=room-reserve)summary=detail;
        }
        i.T(summary,100,a+3,size,Bright,true,0,room-reserve);
        if(reserve>0){
            double tx=end-reserve+9;
            i.L(tx-12,a+3,tx-12,a+23,Line2);
            i.T(source,tx,a+3,12.6,Mint,true,0,reserve-12);
        }
        i.L(0,top,i.W,top,Line);
        i.Rect(0,top,left,strip,Pane);i.Rect(right,top,real.Width,strip,Pane);
        var captions=Positions;
        s.Hover=-1;
        if(s.Moving==null){
            for(int k=0;k<4;k++)if(k!=s.Page&&i.Over(new(k*left/4,top,left/4,strip)))s.Hover=s.ForPage(k);
        }
        for(int j=0;j<4;j++){
            double w=left/4;int page=j;var b=new Rect(w*j,top,w,strip);
            if(i.Over(b)||j==s.Page)i.Rect(b.X,b.Y,w,strip,j==s.Page?NavFill:Lift);
            i.T((j+1)+"   "+captions[j],b.X+.5*w,b.Y+(strip-19)/2,13,j==s.Page?Nav:Sub,true,0,w-4,.5);
            if(s.AimPage==j&&j!=s.Page){
                i.Rect(b.X+5,b.Y+4,w-10,strip-8,"",3,Sub,1.2);
            }else if(s.Earlier?.Page==j&&j!=s.Page){
                i.Circle(b.X+13,b.Y+.5*strip,3.4,"",Sub,1.15);
            }
            if(j==s.Page)i.L(b.Left+7,b.Bottom-1,b.Right-7,b.Bottom-1,Nav,2);
            i.Target(b,"storage-page-"+j,()=>PickStoragePage(page),captions[j]+" · 只切换观察位置");
        }
        double row=top+(strip-26)/2;
        bool inspection=volume?.Inspecting==true;
        double slot=real.Width>=420?80:55;
        if(real.Width>407)i.T((real.Width>500?"04   ":"")+c.Name+(real.Width>620?"   /   T"+(c.FirstDevice+s.Selected):""),right+9,row+4,12.4,Sub,true,1,Math.Max(10,real.Width-253-slot));
        Control(real.Right-240-slot,row,slot,inspection?"复原":slot>60?"工艺观赏":"工艺","process",ToggleProcess,ProcessTip,inspection);
        Control(real.Right-60,row,53,"定位","frame",()=>SelectStorageFrame(StorageFrame.Pair),"回到所选晶体管和同组开关 · Home");
        foreach(var (k,mode) in new[]{TraceView.Dependency,TraceView.Toggle,TraceView.Conducting}.Index()){
            var name=new[]{"依赖","翻转","导通"}[k];
            Control(real.Right-235+k*57,row,54,name,"trace-"+k,()=>StorageMode(mode),StorageLegend(s,mode),q.Trace==mode);
        }
        double track=top+strip;
        i.Rect(0,track,i.W,rail,Bg);i.L(0,track+rail-1,i.W,track+rail-1,Line);
        var nodes=new[]{n.D,n.Front,n.Rear,n.Common,n.Q};
        string[] labels=["输入 D","前级","后级","共栅","输出 Q"];
        for(int k=0;k<nodes.Length;k++){
            int node=nodes[k],page=new[]{0,0,1,2,3}[k];double dx=i.W/5,mid=dx*(k+.5);
            string level=ChannelLevel(s.Value(node));
            bool compare=s.HasLast&&(s.HasEdge||q.Trace==TraceView.Toggle);
            if(compare)level=ChannelLevel(s.Last[node])+" → "+level;
            string ink=compare&&s.Changed(node)?s.Value(node)==1?Mint:Red:node==s.Target?Nav:Bright;
            bool common=node==s.Shared;
            bool endpoint=k==s.Page||k==s.Page+1;
            if(common||endpoint){
                double width=Math.Min(dx-8,142),side=dx*k+(dx-width)/2;
                i.Rect(side,track+5,width,rail-10,common?NavFill:Pane,4,common?Nav:Line2,common?1.55:1);
                if(common)i.Circle(side+9,track+rail*.5,2.6,Nav);
            }
            i.T(labels[k],mid-11,track+rail*.5-9,12.4,common?Nav:Sub,common,0,58,1);
            i.T(level,mid,track+rail*.5-11,15,ink,true,1,77);
            if(k>0)i.L(dx*k,track+10,dx*k,track+rail-10,Line2);
            i.Target(new(k*dx,track,dx,rail),"storage-node-"+k,()=>PickStoragePage(page),n.Tech.Nodes[node]+"   ·   "+n.Name(node));
        }
        // The centre mark is an electrical channel symbol, kept in place
        // even when inspecting the feedback or output page. Never join two
        // endpoints simply because their bit values happen to agree.
        double middle=i.W*.4,axis=track+rail*.5;
        var passN=s.On(n.Transfer.N);var passP=s.On(n.Transfer.P);
        if(i.W>=878){
            i.Rect(middle-17,axis-13,34,26,Bg);
            string color=passN==true||passP==true?Bright:Sub;
            if(passN==true||passP==true)i.L(middle-10,axis,middle+10,axis,color,2);
            else if(passN==false&&passP==false)i.L(middle-10,axis,middle+7,axis-8,color,1.8);
            else i.T("?",middle,axis-11,12,Sub,true,0,16,.5);
            foreach(int offset in new[]{-10,10})i.Circle(middle+offset,axis,2.8,Bg,color,1.6);
        }
        // Draw the physical projection first so the switch ordering in the
        // logic pane is based on this frame, including the very first one.
        i.Clip(real);i.Rect(real.X,real.Y,real.Width,real.Height,"#11171D");
        DrawVolume(i,q,real);i.Pop();
        i.Clip(diagram);DrawSwitches(i,s,c,diagram,q.Trace);i.Pop();
        if(s.Moving is {Presented:false} t0&&i.Surface==scene){
            t0.Presented=true;travelClock=System.Diagnostics.Stopwatch.GetTimestamp();
        }
        double bottom=real.Bottom;
        i.L(0,bottom,i.W,bottom,Line2);
        int k0=s.Selected;var t=n.Tech.Mos[k0];
        var output=s.Page==3&&!s.Blind?ReadOutput(m,s):null;
        if(output!=null){
            double span=i.T("金框  T"+(c.FirstDevice+k0)+(t.P?"  P ":"  N ")+s.Status(k0),13,bottom+6,13.1,Gold,true,0,left*.5);
            i.T(output.Meaning,span+32,bottom+6,13.1,output.POn?Mint:Ice,true,0,left-span-39);
        }
        else if(!s.Blind)i.T(n.Role(k0)+"   T"+(c.FirstDevice+k0)+"   "+(t.P?"P":"N")+" 管   ·   "+s.Status(k0)+"     G = "+ChannelLevel(s.Value(t.Gate)),
            13,bottom+6,13.1,Gold,true,0,left-25);
        if(s.Blind)i.T("金框  选中     白角  预览     淡框  上处",13,bottom+6,12.5,Gold,true,0,left-25);
        i.T("虚线  栅控制     实线  接通     缺口  截止     金框  选中",13,bottom+foot-26,12.2,Sub,false,0,left-24);
        string nameLine=recall!=null?"← 沿前     → 沿后     ·     切换快照不走时钟":
            s.CompareOld?$"{(training?.Detour!=null?"第一课":"原实验")} C{C.Cycle}   ·   已提交 {C.Retired} 条   ·   时钟保持高电平":
            s.HasEdge?"C"+(C.Cycle-1)+" 上升沿   /   C"+C.Cycle+" 已在组合求值":
            s.Page==3&&c.PinNet(n.Q)>=0?"Q   →   "+m.D.Nets[c.PinNet(n.Q)]+"   →   "+m.D.Chips[f.Mux].Name+".A0    ·    RESET_B "+ChannelLevel(s.Value(n.Reset)):
            s.Page==0&&c.PinNet(n.D)>=0?m.D.Chips[f.Mux].Name+".X    →    "+m.D.Nets[c.PinNet(n.D)]+"    →    "+c.Name+".D":
            "同一位的真实栅区   ·   点选管子，比对左右两图";
        if(load!=null&&reserve==0&&recall==null)nameLine=load.Key+"    /    "+(F.High?"沿前 D":"D")+"="+load.Bit;
        if(s.Blind&&(reserve!=0||load==null))nameLine="CLK "+ChannelLevel(s.Value(n.Clock))+"     "+c.Name+"   /   T"+(c.FirstDevice+s.Selected)+"     "+caption;
        i.T(nameLine,real.Left+11,bottom+6,12.9,Bright,true,0,real.Width-21);
        string legend=s.Blind&&q.Trace==TraceView.Conducting?"绿  电源支路     蓝  地支路     紫  单管导通":StorageLegend(s,q.Trace);
        if(output!=null&&q.Trace==TraceView.Conducting)
            legend=(s.CompareOld?"沿前快照   ":"")+output.Reading(real.Width<414);
        i.T(volume is {Inspecting:true,Plain:true}?"信号着色关闭   /   左图保持当前样本":legend,real.Left+11,bottom+foot-26,12.2,Sub,false,0,real.Width-21);
    }
    void StorageBitMenu(){
        if(storage is not {} s||quad is not {} q)return;
        var p=Sheet("R"+s.Bit.Word+"  /  选择观察位","选择另一位只改变观察目标。列出的位均从当前版图重新查找。",628,438);
        for(int r=0;r<4;r++){
            var row=Row();
            for(int k=0;k<8;k++){
                int bit=r*8+k;var pick=VerifiedBit(q,RegisterGate(s.Bit.Word,bit));
                var b=Choice("["+bit+"]",bit==s.Bit.Lane,()=>PickStorageLane(bit));
                b.Width=61;b.IsEnabled=StorageBit(q,pick,out _,out _);row.Children.Add(b.Margin(4,5,0,5));
            }
            p.Children.Add(row);
        }
        DocLine(p,"试一试","对照第 0 位和第 1 位。写口有效时，哪一位真正翻转了？",Nav);
    }
}
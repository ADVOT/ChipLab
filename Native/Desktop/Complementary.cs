using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Require a *direct* pull-up and pull-down, the same electrical gate,
    // the same other terminal, and actual rail connections. Device order,
    // current level and proximity never establish this relationship.
    readonly record struct OutputPair(int Cell,int N,int P,int Gate,int Node){
        public bool Includes(int id)=>id==N||id==P;
    }
    static OutputPair[] DirectPairs(Die d,Placement c,int selected){
        var all=c.M.Mos;
        if((uint)selected>=all.Length)return [];
        int Signal(Device t){
            int supply=t.P?1:0;
            if(d.Nets.Length<2||d.Nets[supply]!=(t.P?"VPWR":"VGND")||c.PinNet(t.Bulk)!=supply)return -1;
            int other=c.PinNet(t.Drain)==supply?t.Source:c.PinNet(t.Source)==supply?t.Drain:-1;
            if(other<0||other==t.Gate||c.PinNet(other) is 0 or 1)return -1;
            return other;
        }
        var pick=all[selected];int output=Signal(pick);
        if(output<0)return [];
        List<OutputPair> matches=[];
        for(int k=0;k<all.Length;k++){
            var t=all[k];if(t.P==pick.P||t.Gate!=pick.Gate||Signal(t)!=output)continue;
            matches.Add(new(c.Index,t.P?selected:k,t.P?k:selected,pick.Gate,output));
        }
        return matches.ToArray();
    }
    // Only call a driver a Q inverter after validating the local DFF, both
    // rail terminals, an unambiguous common gate and the observed rail path.
    // Which device has the gold pick is deliberately not used to infer drive.
    sealed record OutputSample(int Gate,int Q,int N,int P,bool NOn,bool POn){
        public int Driver=>NOn?N:P;
        public string Reading(bool compact=false)=>"当前共栅 "+Gate+(compact?"  ":"  ·  ")+
            "N "+(NOn?"导通":"截止")+(compact?"  ":"  ·  ")+"P "+(POn?"导通":"截止")+
            (compact?"  ":"  ·  ")+"Q="+Q;
        public string Meaning=>"T"+Driver+(POn?"  P 管上拉":"  N 管下拉");
    }
    static OutputSample? ReadOutput(Micro m,StorageStudy? study=null){
        if(m.Chip is not {} c||m.Mos<0||!c.M.Sequential||
            study!=null&&(study.Here!=c.Index||study.Selected!=m.Mos||study.Epoch!=m.Snapshot))return null;
        var net=study?.Net??StorageNetwork.Try(c.M);
        if(net==null||net.Tech!=c.M||m.Mos!=net.Output.N&&m.Mos!=net.Output.P)return null;
        var candidates=DirectPairs(m.D,c,m.Mos);
        if(candidates.Length!=1)return null;
        var pair=candidates[0];
        if(pair.Gate!=net.Common||
            pair.Node!=net.Q||pair.N!=net.Output.N||pair.P!=net.Output.P)return null;
        var levels=study?.Levels??m.Local(c);
        int gate=levels[pair.Gate],value=levels[pair.Node];
        if(gate is not (0 or 1)||value is not (0 or 1))return null;
        bool n=c.M.Mos[pair.N].Conducts(levels),p=c.M.Mos[pair.P].Conducts(levels);
        var route=study?.Routes[pair.Node]??SupplyRoute.Resolve(c.M,levels,pair.Node);
        if(n==p||!route.Confirmed||p!=(value==1)||p!=(route.End==SupplyEnd.High)||
            !route.Includes(p?pair.P:pair.N)||route.Includes(p?pair.N:pair.P))return null;
        return new(gate,value,c.FirstDevice+pair.N,c.FirstDevice+pair.P,n,p);
    }
    sealed partial class VolumeScene
    {
        public OutputPair? Pair;
        public void FrameOutputs(OutputPair pair){
            if(M.Chip is not {} c||c.Index!=pair.Cell||!pair.Includes(M.Mos))return;
            ExitProcess();if(!Pair.HasValue)previous=SavePose();
            if(Ruler)ToggleRuler();
            CancelZoom();View=Specimen.Free;Section=0;Ceiling=6;Mask=VolumeStack.All;
            Chase=Panel=More=Plain=PinLabels=false;Pair=pair;AcknowledgeLocation();
            var n=c.DeviceBox(pair.N);var p=c.DeviceBox(pair.P);
            var extent=new NmRect(Math.Min(n.Left,p.Left),Math.Min(n.Bottom,p.Bottom),Math.Max(n.Right,p.Right),Math.Max(n.Top,p.Top));
            Camera.Yaw=-12;Camera.Pitch=26;Camera.Gain=1;
            Camera.Frame(extent.Expand(70),World.Profile[6].Top,1.47);
        }
    }
    void CenterPair(QuadSet q,OutputPair pair,int index){
        if(quad!=q||q.Inside.Cell!=pair.Cell||!pair.Includes(index))return;
        CloseSheet();Stop();
        QuadChoose(pair.Cell,index,chase:false,node:pair.Node);
        SetTraceMode(q,TraceView.Conducting);
        if(!inVolume(q)||space==SpaceMode.Lead&&lead!=4||space==SpaceMode.Full&&lead!=4||
          space==SpaceMode.Pair&&leftPair!=4&&rightPair!=4)VolumeOpen();
        q.PendingPair=pair;
        if(volume is {} v&&v.M==q.Inside&&q.Frames[4].Width>0){v.FrameOutputs(pair);q.PendingPair=null;}
        scene.InvalidateVisual();
    }
    void SelectPairMember(QuadSet q,OutputPair pair,int id){
        if(quad!=q||q.Inside.Cell!=pair.Cell||!pair.Includes(id))return;
        if(q.Diagram&&atlasView is {} s&&s.Here.Kind==ChartKind.Cell&&s.Here.Place==pair.Cell){
            ChartEndpoint(s,s.Here,q.Inside.Chip!,id,pair.Node);
        }else QuadChoose(pair.Cell,id,chase:false,node:pair.Node);
        scene.InvalidateVisual();
    }
    void PairHud(Ink i,QuadSet q,VolumeScene v,Rect r,OutputPair pair){
        var m=q.Inside;
        if(m.Chip is not {} c||c.Index!=pair.Cell||!pair.Includes(m.Mos)||v.Tier!=2||v.Plain||
            v.Panel||v.More||v.Section!=0||v.VisibleTop!=6||v.Ruler||v.Tour!=null||!Films.Show(v.Mask,6)||r.Width<315||r.Height<151)return;
        int[] now=m.Local(c),before=m.Local(c,true);
        bool detailed=r.Width>=548&&r.Height>=262;
        var camera=v.Camera;
        double high=v.World.Profile[6].Top;
        string Value(int node)=>HasReference(m)&&before[node]!=now[node]?ChannelLevel(before[node])+"→"+ChannelLevel(now[node]):ChannelLevel(now[node]);
        foreach(int k in new[]{pair.N,pair.P}){
            var b=c.DeviceBox(k);var device=c.M.Mos[k];
            string hue=device.P?"#E3AEFF":"#7BFFDE";
            Point Position(int x,int y)=>camera.Project(x,y,high);
            var pts=new[]{Position(b.Left,b.Top),Position(b.Right,b.Top),Position(b.Right,b.Bottom),Position(b.Left,b.Bottom)};
            var at=Position(b.X,b.Y);if(!r.Contains(at))continue;
            bool current=k==m.Mos;
            i.Poly(pts,"","#D7101D2A",3.4);i.Poly(pts,"",current?Bright:hue,current?1.9:1.1);
            string brief=(device.P?"P   ":"N   ")+ChannelState(device,now);
            string title=detailed&&showIdentifiers?"T"+(c.FirstDevice+k)+"    "+brief:brief;
            double width=detailed&&showIdentifiers?148:83;
            bool right=at.X<r.Left+r.Width*.51;
            var textAt=new Rect(Math.Clamp(at.X+(right?43:-width-43),r.Left+7,r.Right-width-7),
                Math.Clamp(at.Y-13,r.Top+42,r.Bottom-45),width,26);
            var dest=new Point(right?textAt.Left:textAt.Right,textAt.Y+13);
            i.L(at.X,at.Y,dest.X,dest.Y,"#DE12191E",3);i.L(at.X,at.Y,dest.X,dest.Y,hue,1.2);
            i.Circle(at.X,at.Y,2.5,hue);
            i.Rect(textAt.X,textAt.Y,width,26,"#F4111E29",3,current?Bright:hue);
            i.T(title,textAt.X+width*.5,textAt.Y+4,12.5,hue,true,0,width-6,.5);
            i.Target(textAt,"play-pair-"+(device.P?"p":"n"),()=>SelectPairMember(q,pair,k),
                "定位同一输出端的 "+device.Type+"  T"+(c.FirstDevice+k)+"\n细线为栅区标注，按 Ctrl+G 核对端点。");
        }
        double y=r.Bottom-(QuietStage?92:39),w=Math.Min(397,r.Width-30);
        if(r.Width<735)y-=25;
        var row=new Rect(r.X+(r.Width-w)*.5,y,w,28);
        i.Rect(row.X,row.Y,row.Width,row.Height,"#F20F1D28",4,"#67859A");
        string output=c.M.Nodes[pair.Node];
        string caption="共同栅  "+Value(pair.Gate)+"     "+output+"  "+Value(pair.Node)+"      /      同栅互补管  ↗";
        i.T(caption,row.X+w*.5,row.Y+5,12.7,"#DAF2FF",true,0,w-12,.5);
        i.Target(row,"play-pair-open",()=>PairSheet(q),"查看信号、四端连接和样本来源 · Ctrl+G");
    }
    void PairSheet(QuadSet q){
        if(q!=quad)return;
        var m=q.Inside;
        var p=Sheet("同栅互补管    /    "+m.D.Key+"    ·    "+PlaybackTime(),
            "从当前标准单元逐端核对。仅列出共同栅节点、共同输出端、分别直接接 VPWR 与 VGND 且衬底连接已确认的互补支路。",805,775);
        if(HoldAnswer){DocLine(p,"先预测","完成当前预测后再核对输出端。");return;}
        if(m.Chip is not {} c||m.Fet==null){DocLine(p,"未选中","先在第四层选一只晶体管。");return;}
        var found=DirectPairs(m.D,c,m.Mos);
        DocLine(p,"放置位置",c.Name+"    "+c.M.Name+"    T"+m.DeviceId,Gold);
        if(found.Length==0){
            DocLine(p,"未确认直接配对","这只管可能位于串联或传输网络。没有满足全部条件的另一支路，不能只凭栅值或相邻位置认定。");
            SheetLink(p,"查看当前单元的实际接线","第三层逐一核对四端。",()=>{CloseSheet();OpenOriginal();ChartInspectCell(Atlas,c.Index,m.Net);});
            return;
        }
        var now=m.Local(c);var old=m.Local(c,true);
        string Sample(int k)=>HasReference(m)?ChannelLevel(old[k])+" → "+ChannelLevel(now[k]):ChannelLevel(now[k]);
        string Text(int node)=>c.M.Nodes[node]+(c.PinNet(node)>=0?"  /  "+m.D.Nets[c.PinNet(node)]:"  ·  内部节点");
        DocLine(p,"比较对象",Samples(m)+"。仅给出数字开关稳态，线条用于示意拓扑。参与同一输出的其他串并联支路需另查。",Nav);
        if(c.M.Sequential&&c.M.D>=0)DocLine(p,"D 的两种含义","触发器的 D 是数据输入引脚（"+Text(c.M.D)+"，"+Sample(c.M.D)+"）。下方每只 MOS 的 D 指漏极，S 指源极，沿用器件网表中的端子名。");
        foreach(var pair in found){
            SectionLabel(p,"共同栅    "+Text(pair.Gate)+"    "+Sample(pair.Gate));
            var chart=new Sketch{Height=192,InvalidateOnMove=true};
            void Pick(int k){CloseSheet();SelectPairMember(q,pair,k);PairSheet(q);}
            var route=SupplyRoute.Resolve(c.M,now,pair.Node);
            chart.Draw=i=>{
                i.Rect(0,0,i.W,i.H,Bg,4);
                double mid=i.W*.48,join=96;
                var view=HasVolume&&volume?.M==m?volume:null;
                bool nTop=view==null?c.DeviceBox(pair.N).Y>c.DeviceBox(pair.P).Y:
                    StoragePoint(view,c,pair.N).Y<=StoragePoint(view,c,pair.P).Y;
                string active=route.End==SupplyEnd.Low?Ice:Mint;
                string wire=route.Confirmed?active:Sub;
                i.L(mid,join,mid+28,join,wire,2);
                i.Circle(mid,join,3.4,wire);
                i.T(c.M.Nodes[pair.Node]+"   "+Sample(pair.Node)+"   ·   "+route.Reason,mid+36,join-10,13.4,wire,true,0,i.W-mid-41);
                i.T("G  "+Sample(pair.Gate)+"    ·    虚线控制",mid-64,join-9,12.4,Nav,true,0,mid-82,1);
                double x=mid-47;
                void Dash(double start,double end,double y){
                    for(double d=start;d<end;d+=6)i.L(d,y,Math.Min(end,d+3),y,Nav,1.4);
                }
                for(double k=45;k<147;k+=6)i.L(x,k,x,k+3,Nav,1.4);
                foreach(int id in new[]{pair.N,pair.P}){
                    var t=c.M.Mos[id];bool above=nTop!=t.P;
                    double y=above?45:147,sign=above?-1:1;
                    string rail=t.P?"VPWR":"VGND",hue=t.P?Lilac:Ice;
                    bool certain=now[t.Gate] is 0 or 1;
                    bool on=certain&&t.Conducts(now);
                    string paint=route.Includes(id)?active:on?Lilac:Dim;
                    i.T(rail,mid,y+sign*34-9,12.4,paint,true,1,68,.5);
                    i.L(mid,y+sign*24,mid,y+sign*12,paint,1.9);
                    i.L(mid,y-sign*12,mid,join,wire,1.8);
                    i.Rect(mid-21,y-16,42,32,id==m.Mos?NavFill:Pane,3,id==m.Mos?Gold:hue,id==m.Mos?1.7:1);
                    Dash(x,mid-10,y);i.L(mid-10,y-8,mid-10,y+8,Nav,1.6);
                    foreach(double d in new[]{-1d,1d}){
                        i.L(mid,y+16*d,mid,y+10*d,paint,2);
                        i.Circle(mid,y+10*d,2.2,Bg,paint,1.6);
                    }
                    if(certain)i.L(mid,y-9,mid+(on?0:11),y+(on?9:6),paint,2.3);
                    else i.T("?",mid,y-9,12,Red,true,0,16,.5);
                    i.T("T"+(c.FirstDevice+id)+"    "+t.Type,mid-62,y-9,13.5,hue,true,1,mid-75,1);
                    i.T((HasReference(m)?ChannelState(t,old)+"  →  ":"")+ChannelState(t,now)+
                        (route.Includes(id)?"    ·    驱动支路":""),mid+39,y-10,13.7,paint,true,0,i.W-mid-45);
                    i.Target(new(4,y-19,i.W-8,38),"pair-pick-"+id,()=>Pick(id),"切换所选器件，时钟不变");
                }
            };
            p.Children.Add(chart.Margin(0,5,0,4));
            foreach(int k in new[]{pair.N,pair.P}){
                var t=c.M.Mos[k];var b=c.DeviceBox(k);
                DocLine(p,"T"+(c.FirstDevice+k)+"   "+t.Type,
                    string.Join("     ",PinsOf(t).Select(x=>x.Tag+"  "+c.M.Nodes[x.Node]))+$"      栅区中心 ({b.X}, {b.Y}) nm",t.P?Lilac:Mint);
            }
            DocLine(p,"共同输出",Text(pair.Node)+"    "+Sample(pair.Node)+(found.Length>1?"    有多个满足条件的支路":""));
            if(SelectedBit(q) is {} chosenBit&&chosenBit.Loop.Dff==c.Index&&
                StorageBit(q,chosenBit,out _,out var wiring)&&wiring.Output.N==pair.N&&wiring.Output.P==pair.P)
                SheetLink(p,"采样与保持   ·   "+BitName(chosenBit),"回到这位数据的输入、传输门和驱动支路。保持当前时钟。",()=>{
                    int id=m.Mos;CloseSheet();OpenStorage(q,3,chosenBit);PickStorageDevice(id,true);
                });
            ModeRow(p,("定位 NMOS",m.Mos==pair.N,()=>CenterPair(q,pair,pair.N)),
                ("定位 PMOS",m.Mos==pair.P,()=>CenterPair(q,pair,pair.P)),
                ("同看两管",false,()=>CenterPair(q,pair,m.Mos)));
        }
        SheetLink(p,"查看物理来源",ScopeTag(q)+"    /    "+InspectorPath(q),()=>IdentitySheet(q));
    }
}

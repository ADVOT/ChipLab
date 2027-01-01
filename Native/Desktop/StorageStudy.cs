using ChipLab.Silicon;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // The two panes are a temporary part of the existing bit walk. They share
    // its live machine. The only read-back lens here is the immediately preceding
    // low phase of an observed edge, never a manufactured "next" value.
    sealed partial class StorageStudy(ComparedBit bit,StorageNetwork net,BitWalk? parent)
    {
        public ComparedBit Bit=bit;
        public StorageNetwork Net=net;
        public readonly BitWalk? Parent=parent;
        public int Page,Selected;
        public bool Frame=true,CompareOld;
        public int[] Levels=[],Mux=[],Last=[];
        public bool HasLast,HasEdge;
        public long Epoch=-1;
        public int DesignCell=-1;
        public SupplyRoute[] Routes=[];
        public int Here=>Bit.Loop.Dff;
        public int Target=>Page switch{
            0=>PairHere==Net.Input?Net.InputBar:PairHere==Net.First?Net.Front:Net.FrontBar,
            1=>PairHere==Net.ClockIn?Net.PhaseL:PairHere==Net.ClockOut?Net.PhaseH:Net.Rear,
            2=>PairHere==Net.Keeper||PairHere==Net.KeeperEnable?Net.Rear:Net.Common,
            _=>Net.Q
        };
        public SupplyRoute Route=>Routes[Target];
        public int Value(int node)=>Levels[node];
        public bool Changed(int node)=>HasLast&&Levels[node] is 0 or 1&&Last[node] is 0 or 1&&Last[node]!=Levels[node];
        public bool? On(int id){
            int g=Value(Net.Tech.Mos[id].Gate);
            return g is 0 or 1?Net.Tech.Mos[id].Conducts(Levels):null;
        }
        public int[] Featured=>Net.Groups[Page];
        public void Read(Micro m,bool high){
            var ff=m.D.Chips[Here];var mux=m.D.Chips[Bit.Loop.Mux];
            var now=m.Local(ff);
            HasEdge=high&&HasReference(m)&&now[Net.Clock]==1&&m.Local(ff,true)[Net.Clock]==0;
            if(!HasEdge||Epoch!=m.Snapshot&&Epoch>=0)CompareOld=false;
            int[] visible=m.Local(ff,CompareOld);
            int[] data=m.Local(mux,CompareOld);
            bool hasLast=!CompareOld&&HasReference(m);
            var prev=hasLast?m.Local(ff,true):Array.Empty<int>();
            if(DesignCell==Here&&Epoch==m.Snapshot&&Levels==visible&&Mux==data&&prev==Last&&HasLast==hasLast)return;
            Levels=visible;Mux=data;Last=prev;HasLast=hasLast;
            Epoch=m.Snapshot;DesignCell=Here;
            Routes=Enumerable.Range(0,Net.Tech.Nodes.Length).Select(j=>SupplyRoute.Resolve(Net.Tech,Levels,j)).ToArray();
        }
        // A closed transmission channel can be only a dangling stub. Do not
        // mark an entire chain unless the relevant endpoint has a proved rail.
        public bool Drives(int id)=>Route.Includes(id);
        public string Status(int id)=>On(id) switch{true=>"导通",false=>"截止",_=>"栅值未知"};
        public string Connection(int node)=>Net.Name(node)+" "+ChannelLevel(Value(node));
        public string TintKey(TraceView trace)=>$"{Here}/{Selected}/{Page}/{CompareOld}/{Epoch}/{trace}";
    }
    StorageStudy? storage;
    ComparedBit? LessonStorageBit(QuadSet q){
        if(HoldAnswer||C.Isolated||area!=Area.Cpu||q.Inside.Wave!=null||q.Inside.Bench!=null)return null;
        if(bitWalk is {} trip)return trip.Bit;
        if(Tour is {} t&&OnLessonStep(t)&&t.Steps(C.Piped)[t.Index] is LoadPoint.Loop or LoadPoint.Before or LoadPoint.After){
            var a=C.Piped?t.Pipe:t.Single;
            return VerifiedBit(q,RegisterGate(a.Register,t.Lane));
        }
        return SelectedBit(q);
    }
    bool StorageBit(QuadSet q,ComparedBit? requested,out ComparedBit bit,out StorageNetwork net){
        bit=default;net=null!;
        if(requested is not {} pick||VerifiedBit(q,pick.Unit) is not {} b||
           b.Word!=pick.Word||b.Lane!=pick.Lane||b.Loop.Dff!=pick.Loop.Dff)return false;
        var ff=q.Inside.D.Chips[b.Loop.Dff];
        if(StorageNetwork.Try(ff.M) is not {} n||n.D!=b.Loop.DPin||n.Q!=b.Loop.QPin||
           !DirectPairs(q.Inside.D,ff,n.Output.N).Any(x=>x.P==n.Output.P&&x.Node==n.Q))return false;
        bit=b;net=n;return true;
    }
    void OpenStorage(QuadSet q,int page=1,ComparedBit? requested=null){
        if(storage!=null||quad!=q)return;
        if(!StorageBit(q,requested??LessonStorageBit(q),out var b,out var n)){
            Notify("未核实这位的完整触发器接线。请先选中可追踪的寄存器位。");return;
        }
        CancelEndpoint();var parent=bitWalk;
        var orientation=volume is {Ready:true,Tier:2,Inspecting:false} local&&local.M==q.Inside&&inVolume(q)&&q.Frames[4].Width>0?
            (local.Camera.Yaw,local.Camera.Pitch,local.Camera.Gain):((double,double,double)?)null;
        bool fixedLens=parent?.CameraLocked??pinnedView.Contains(audience);
        bitWalk=null;
        StartBitWalk(q,b,5);
        if(bitWalk==null||quad==q||quad is not {} study){bitWalk=parent;return;}
        storage=new(b,n,parent){InitialOrientation=orientation,Motion=fixedLens?StorageMotion.Fixed:
            reduceMotion?StorageMotion.Static:StorageMotion.Smooth};
        showLensTools=false;sidebar=false;forcedCode=false;
        study.Spatial=true;study.ShowLocal=true;study.Chase=false;
        study.Diagram=false;study.Trace=TraceView.Conducting;
        leftPair=3;rightPair=4;SetSpace(SpaceMode.Pair,4);
        ResizeSurface();PickStoragePage(page);scene.Focus();
    }
    void LeaveStorage(){
        if(recall!=null){ExitRecall();return;}
        if(storage==null)return;
        if(immersive)SetImmersion(false);
        EndBitWalk();scene.Focus();
    }
    void PickStorageLane(int lane){
        if(storage is not {} s||quad is not {} q||lane<0||lane>31)return;
        if(!StorageBit(q,VerifiedBit(q,RegisterGate(s.Bit.Word,lane)),out var bit,out var net)){
            Notify("此位未找到已核实的采样回路。保留当前位。");return;
        }
        CloseSheet();
        int relative=Array.IndexOf(s.Net.Groups[s.Page],s.Selected);
        VisitStorage(new(bit,net,net.Groups[s.Page][Math.Max(0,relative)]),true);
    }
    void PickStoragePage(int page){
        if(storage is not {} s||quad is not {} q||page<0||page>3)return;
        s.Read(q.Inside,F.High);
        PickStorageDevice(s.ForPage(page),true);
    }
    void CommitStorage(int id,bool frame){
        if(storage is not {} s||quad is not {} q||s.Net.Page(id)<0)return;
        s.Selected=id;s.Page=s.Net.Page(id);s.Frame|=frame;
        following=q.Main.AutoPick=false;
        q.Main.Select(s.Here,id,q.Inside.D.Chips[s.Here].PinNet(s.Target),s.Target);
        q.RequestPick=false;q.Choice=null;q.Anchor=s.Here;
        QuadSync();s.Read(q.Inside,F.High);RememberPin(q,true);
        quadActive=4;scene.InvalidateVisual();breadcrumb.InvalidateVisual();liveBar.InvalidateVisual();
    }
    void StorageMode(TraceView mode){
        if(quad is not {} q||storage is not {} s)return;
        if(mode==TraceView.Toggle&&s.CompareOld)StorageSample(false);
        SetTraceMode(q,mode);s.Read(q.Inside,F.High);
    }
    void StorageSample(bool prior){
        if(storage is not {} s||quad is not {} q||!s.HasEdge)return;
        // A click on the lane controls commits an intent even while the camera
        // still shows the old cell. Resolve only the last valid trip. TravelTo
        // rejects stale revisions, detached scenes and manual takeovers.
        SettleTravel();
        if(storage!=s||quad!=q||!s.HasEdge)return;
        StopTravel(true);s.CompareOld=prior;s.Read(q.Inside,F.High);
        if(prior&&q.Trace==TraceView.Toggle)SetTraceMode(q,TraceView.Conducting);
        scene.InvalidateVisual();
    }
    void StorageEdge(){
        if(recall!=null||storage is not {} s)return;
        StopTravel(true);s.CompareOld=false;
        Run(()=>OneEdge());
        if(quad is {} q)s.Read(q.Inside,F.High);
    }
    string StoragePhase(StorageStudy s){
        int n=F.High?C.Cycle-1:C.Cycle;
        return s.CompareOld?$"C{n} ↑ 沿前快照":F.High?$"C{n} ↑ 沿后":$"C{n} ↑ 沿前";
    }
    void StorageDetails(){
        if(storage is not {} s||quad is not {} q)return;
        var n=s.Net;var c=q.Inside.D.Chips[s.Here];int j=s.Selected;
        s.Read(q.Inside,F.High);
        var t=c.M.Mos[j];
        var panel=Sheet(BitName(s.Bit)+"   /   "+n.Role(j)+"    ·    T"+(c.FirstDevice+j),
            c.Name+"    "+c.M.Name+"    /    "+StoragePhase(s)+"    ·    "+t.Model,780,804);
        var loop=s.Bit.Loop;var mux=q.Inside.D.Chips[loop.Mux];
        string Signal(Placement part,int pin){
            int wire=part.PinNet(pin);return wire>=0?q.Inside.D.Nets[wire]:part.M.Nodes[pin];
        }
        string Pin(int pin)=>mux.M.Nodes[pin]+"="+ChannelLevel(s.Mux[pin]);
        DocLine(panel,"选择器",mux.Name+"    "+Pin(loop.HoldPin)+"   "+Pin(loop.DataPin)+"   "+Pin(loop.SelPin)
            +"    →    "+Pin(loop.OutPin)+"   ·   "+Signal(mux,loop.OutPin)+"   →   "+c.Name+".D = "+ChannelLevel(s.Value(n.D)),Ice);
        DocLine(panel,"反馈与复位",c.Name+".Q = "+ChannelLevel(s.Value(n.Q))+"    →    "+Signal(c,n.Q)+"    →    "+mux.Name+"."+Pin(loop.HoldPin)
            +"    ·    RESET_B = "+ChannelLevel(s.Value(n.Reset)));
        DocLine(panel,"当前开关",t.Type+"    "+s.Status(j)+"。栅极只控制沟道。MOS 的 D 是漏极，触发器 D 是数据入口。",Nav);
        foreach(var (key,node) in new[]{("G  栅极",t.Gate),("D  漏极",t.Drain),("S  源极",t.Source),("B  体端",t.Bulk)}){
            int net=c.PinNet(node);
            DocLine(panel,key,c.M.Nodes[node]+"    =    "+ChannelLevel(s.Value(node))+"    /    "+n.Name(node)+
                (net>=0?"   ·   "+q.Inside.D.Nets[net]:"   ·   单元内部"));
        }
        foreach(int target in new[]{n.Front,n.Rear,n.Common,n.Q}){
            var r=s.Routes[target];
            string links=r.Confirmed?"    "+string.Join("  /  ",r.Paths.Select(path=>string.Join(" ─ ",path.Select(id=>"T"+(c.FirstDevice+id))))):"";
            if(!r.Confirmed){
                if(r.Reachable.Length!=0)links+="    已追到 "+string.Join("、",r.Reachable.Select(k=>n.Name(k)));
                if(r.Uncertain.Length!=0)links+="    栅值未定 "+string.Join("、",r.Uncertain.Select(id=>"T"+(c.FirstDevice+id)));
                if(r.End==SupplyEnd.Conflict)links+="    停止标记完整支路";
            }
            DocLine(panel,s.Connection(target),c.M.Nodes[target]+"   "+r.Reason+links);
        }
        SectionLabel(panel,"按连接展开全部 "+n.All.Length+" 只器件");
        foreach(int id in n.All){
            var f=c.M.Mos[id];
            SheetLink(panel,"T"+(c.FirstDevice+id)+"   "+f.Type+"   "+n.Role(id)+"    ·    "+s.Status(id),
                "G   "+n.Name(f.Gate)+"   /   "+n.Name(f.Source)+"  ↔  "+n.Name(f.Drain),
                ()=>{CloseSheet();PickStorageDevice(id,true);},id==j);
        }
    }
}
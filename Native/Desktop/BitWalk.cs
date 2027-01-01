using ChipLab.Silicon;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // The drill-down owns only viewport state. It shares the machine and
    // physical samples with the parent. Returning never calls Seek or Undo.
    sealed class BitWalk(ComparedBit bit,QuadSet origin,VolumeScene? originalVolume,Action restore)
    {
        public readonly ComparedBit Bit=bit;
        public readonly QuadSet Origin=origin;
        public readonly VolumeScene? OriginalVolume=originalVolume;
        public readonly Action Restore=restore;
        public bool CameraLocked;
        public int Page=-1;
        public readonly Dictionary<int,Action> Cameras=[];
    }
    BitWalk? bitWalk;
    static readonly string[] bitStops=["载板","裸片","模块分布","数据通路","寄存器位","反馈回路","放置单元","接线","器件"];
    ComparedBit? VerifiedBit(QuadSet q,int gate){
        if(gate<0||C.Isolated||area!=Area.Cpu||q.Inside.Wave!=null||q.Inside.Bench!=null)return null;
        var p=F.Owner(gate);
        if(p.Name!="Register"||p.Parent.Owner is not {} word||word.Parent!=F.Cpu.Sub("GRF-32").Child||
            !Book[word.Parent].Word.TryGetValue(word,out int reg)||reg==0||p.Pins[0].Length!=32)return null;
        int lane=Array.IndexOf(p.Pins[0],F.Units[gate].Y);
        if(lane<0||RegisterGate(reg,lane)!=gate||ChartIndex()?.Loop(gate) is not {} loop||
            q.Inside.S.UnitOf[loop.Dff]!=gate)return null;
        return new(p,reg,lane,gate,loop);
    }
    ComparedBit? SelectedBit(QuadSet q){
        if(HoldAnswer||C.Isolated||area!=Area.Cpu||q.Inside.Cell<0)return null;
        int u=q.Inside.S.UnitOf[q.Inside.Cell];
        var bit=VerifiedBit(q,u);
        if(bit is {} b&&(q.Inside.Cell==b.Loop.Mux||q.Inside.Cell==b.Loop.Dff))return b;
        return null;
    }
    sealed partial class VolumeScene
    {
        public void RefreshGpu(){stamp=photoKey=frameKey="";}
        public Action RememberCamera(){
            var pose=SavePose();var prev=previous;var slice=beforeCut;var pair=Pair;
            return ()=>{
                previous=pose;ReturnPose();previous=prev;beforeCut=slice;Pair=pair;
            };
        }
    }
    void DiscardBitWalk(){
        StopTravel();storage?.Parent?.OriginalVolume?.Close();storage=null;
        bitWalk?.OriginalVolume?.Close();bitWalk=null;
    }
    void StartBitWalk(QuadSet source,ComparedBit bit,int start=0){
        if(quad!=source||bitWalk!=null||VerifiedBit(source,bit.Unit)!=bit||HoldAnswer)return;
        Stop();CloseSheet();StopTour();
        // Save the real layout objects, including the complete semantic zoom
        // stack. Start fresh readers, leaving those objects unmodified.
        var originalMode=space;int originLead=lead,l=leftPair,r=rightPair,active=quadActive;
        var prior=priorSpace;var audience0=audience;var panels=CurrentLayout(source);
        var presets=views.ToArray();
        var outside=source.Main;
        var live=(outside.Cell,outside.Mos,outside.Net,outside.Node,outside.MaskAt,outside.AutoPick);
        var context=(processorDrawing,cacheDrawing,atlasView,chartMemorySide);
        var before=(selected,wire,unit,mos,following);
        var old=volume;string? problem=volumeProblem;
        int cursor=C.Cycle;long stamp=F.Revision;
        if(immersive)ToggleImmersion();
        if(!Learning)ReadAs(Audience.Learn);
        var current=new QuadSet(outside){Spatial=true,Membership=true,Chase=false,ShowLocal=false,Trace=TraceView.Dependency};
        quad=current;volume=null;volumeProblem=null;
        processorDrawing=cacheDrawing=atlasView=null;chartMemorySide=false;
        bitWalk=new(bit,source,old,()=>{
            if(immersive)ToggleImmersion();
            volume?.Close();volume=old;old?.RefreshGpu();volumeProblem=problem;quad=source;
            (processorDrawing,cacheDrawing,atlasView,chartMemorySide)=context;
            (selected,wire,unit,mos,following)=before;
            outside.Select(live.Cell,live.Mos,live.Net,live.Node,live.MaskAt);outside.AutoPick=live.AutoPick;
            leftPair=l;rightPair=r;
            views.Clear();foreach(var entry in presets)views.Add(entry.Key,entry.Value);
            audience=audience0;ApplyLayout(source,panels);SetSpace(originalMode,originLead);
            priorSpace=prior;quadActive=active;
            RefreshPlayer();SetToolbar();ResizeSurface();Sync();
            if(cursor!=C.Cycle||stamp!=F.Revision)Notify("已恢复来源视图，保留手动步进后的最新样本。");
        });
        bitWalk.CameraLocked=pinnedView.Contains(audience0);
        showIdentifiers=true;showPinLabels=true;showLensTools=true;allowMoves=false;
        ShowPinList=false;dockPin=false;dockPage=0;dockScroll=0;showAllReferences=false;
        GoToBitStop(start);
    }
    void EndBitWalk(){
        if(bitWalk is not {} trip)return;
        StopTravel();var parent=storage?.Parent;storage=null;
        Stop();CloseSheet();bitWalk=null;trip.Restore();bitWalk=parent;
        scene.InvalidateVisual();
    }
    Action SaveBitView(QuadSet q){
        var a=q.Outside;
        var die=(a.X,a.Y,a.Zoom,a.Angle,a.Probing);
        var frame=volume?.RememberCamera();
        var view=bitWalk!.Page switch{0=>q.Package,2 or 3=>q.Architecture,_=>Atlas.Here.View};
        var pose=(view.Pan,view.Zoom,view.Angle);
        return ()=>{
            if(bitWalk is not {} trip||q!=quad)return;
            if(trip.Page==1)(a.X,a.Y,a.Zoom,a.Angle,a.Probing)=die;
            if(trip.Page>=6)frame?.Invoke();
            var dest=trip.Page switch{0=>q.Package,2 or 3=>q.Architecture,_=>Atlas.Here.View};
            (dest.Pan,dest.Zoom,dest.Angle)=pose;dest.Recalc();
            if(trip.Page>=4)Atlas.Here.Aim=null;
        };
    }
    void GoToBitStop(int next){
        if(bitWalk is not {} trip||quad is not {} q||next<0||next>=bitStops.Length)return;
        if(trip.Page>=0)trip.Cameras[trip.Page]=SaveBitView(q);
        var b=trip.Bit;var m=q.Inside;int j=b.Loop.Dff;
        var c=m.D.Chips[j];int node=b.Loop.QPin,net=c.PinNet(node);
        // Prefer a genuine output transistor, including an off NMOS when
        // re-examining the same flip-flop after the rising edge.
        int[] outputs=Enumerable.Range(0,c.M.Mos.Length).Where(k=>{
            var t=c.M.Mos[k];return t.Source==node||t.Drain==node;
        }).ToArray();
        int which=outputs.FirstOrDefault(k=>!c.M.Mos[k].P&&DirectPairs(m.D,c,k).Length!=0,
            outputs.FirstOrDefault(-1));
        if(immersive)ToggleImmersion();
        trip.Page=next;q.Distribution=false;q.Diagram=true;q.BackToBit=null;
        q.PendingPair=null;q.FramePair=false;
        q.Trace=next==8?TraceView.Conducting:TraceView.Dependency;
        q.ShowLocal=next>=6;q.Chase=false;
        QuadChoose(j,which,net,chase:false,node:node);
        if(next<2){
            q.CarrierOn=next==0&&m.Substrate!=null;q.Membership=next==1;
            SetSpace(SpaceMode.Lead,1);q.Package.Reset();
            q.Outside.Probing=next==0&&q.Outside.Probe!=null;q.Outside.Reset();
        }else if(next<4){
            q.Distribution=next==2;q.Architecture.Reset();SetSpace(SpaceMode.Lead,2);
        }else{
            var s=ChartDomain(false);
            if(next==4){
                SetSpace(SpaceMode.Lead,3);ChartPath(s,b.Storage.Parent,b.Storage);
                ChartReverseWord(s.Here,b.Storage,j,b.Unit,F.Units[b.Unit].Y);
                ChartExpand(s,b.Storage);ChartPickBit(s,s.Here,b.Storage,b.Lane,false);
            }else{
                ChartJumpGate(s,b.Unit);
                if(next==5){PickPair(1,2);PickPair(2,3);SetSpace(SpaceMode.Pair,3);}
                else{
                    ChartInspectCell(s,j,net);
                    if(which>=0){s.Here.Node=node;s.Here.Index=which;ChartReality(s,j,which);}
                    else ChartReality(s,j);
                    if(next>=7)SetSpace(SpaceMode.Lead,4);
                    q.FramePair=false;q.ShowLocal=true;
                    if(volume?.M==m)ConfigureBitLens(q,volume);
                }
            }
        }
        trip.Cameras.GetValueOrDefault(next)?.Invoke();
        scene.InvalidateVisual();
    }
    void ConfigureBitLens(QuadSet q,VolumeScene v){
        if(bitWalk is not {} trip||trip.Page<6)return;
        var m=q.Inside;
        if(m.Cell!=trip.Bit.Loop.Dff)return;
        v.ResetStudy();v.Mask=VolumeStack.All;v.Section=0;v.Ceiling=-1;v.Plain=false;
        v.Target(m.Cell,m.Mos);
        if(m.Mos>=0&&trip.Page==7)v.ChooseView(Specimen.Wiring);
        if(m.Mos>=0&&trip.Page==8){
            var pair=DirectPairs(m.D,m.Chip!,m.Mos).FirstOrDefault();
            if(pair.N!=pair.P)v.FrameOutputs(pair);else v.ChooseView(Specimen.Device);
        }
    }
    string BitStopDescription(BitWalk trip,QuadSet q){
        var m=q.Inside;var b=trip.Bit;var ff=m.D.Chips[b.Loop.Dff];var mux=m.D.Chips[b.Loop.Mux];
        var a=m.Local(mux);var v=m.Local(ff);
        string name=BitName(b);
        return trip.Page switch{
            0 when m.Substrate is {} pkg=>$"载板 {pkg.Side/1e6:0.##} mm  ·  核心宽 {m.D.Width/1e6:0.000} mm，占 {100.0*m.D.Width/pkg.Side:0.00}%  ·  中心进入裸片",
            0=>"此设计无载板模型，从已核实的裸片开始。",
            1=>"金色是归属实例，白色准星是 "+name+" 的真实位置。",
            2=>"按放置坐标看寄存器堆。下一站切到逻辑示意，坐标系会改变。",
            3=>"数据通路示意。查看 GRF 写使能、写地址与总线，再展开 "+name+"。",
            4=>"原图寄存器按位展开。位号来自 GRF 输出接线。",
            5=>$"{mux.Name}   S={ChannelLevel(a[b.Loop.SelPin])}   A1={ChannelLevel(a[b.Loop.DataPin])}   →   {ff.Name}.D={ChannelLevel(v[b.Loop.DPin])}   Q={ChannelLevel(v[b.Loop.QPin])}   ·   点 D 查真实布线",
            6=>ff.Name+"  ·  左侧是电路连接，右侧是同一实例的实际放置。",
            7=>"按接触孔和金属查栅极去向。D 引脚是数据输入，MOS 的 D 是漏极。",
            _=>"只标注核实过的输出管。按 Ctrl+G 核对共同栅和上下拉支路。"
        };
    }
}

using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // A buffered arc contains multiple conductors. Never draw a passive path
    // through a buffer, or choose a receiving pin just by its cell name.
    readonly record struct BitSpan(int From,int OutPin,int To,int InPin,int Net);
    sealed record LoopRoute(QuadSet Owner,ComparedBit Bit,string Port,int Index,int Count,
                            long Stamp,MaskWalk Walk,string Note);
    sealed record BitReturn(AtlasPage Page,ComparedBit Bit,int Left,int Right);
    static readonly string[] bitPins=["S","A0","A1","D","Q"];
    static List<BitSpan>? BitSpans(Die d,CircuitJoin.Feedback p,string role){
        var spans=new List<BitSpan>();
        var mux=d.Chips[p.Mux];var ff=d.Chips[p.Dff];
        bool Join(Placement src,int a,Placement dst,int b){
            int net=src.PinNet(a);
            if(net<2||net!=dst.PinNet(b)||d.Driver[net]!=src.Index||
                !src.M.OutPins.Contains(a)||!dst.M.InPins.Contains(b))return false;
            spans.Add(new(src.Index,a,dst.Index,b,net));return true;
        }
        if(role is "S" or "A1"){
            int pin=role=="S"?p.SelPin:p.DataPin;int n=mux.PinNet(pin);
            if(n<2||d.Driver[n]<0)return null;
            var driver=d.Chips[d.Driver[n]];
            int output=driver.M.OutPins.FirstOrDefault(k=>driver.PinNet(k)==n,-1);
            return output>=0&&Join(driver,output,mux,pin)?spans:null;
        }
        bool feedback=role is "Q" or "A0";
        if(!feedback&&role!="D")return null;
        var start=feedback?ff:mux;
        int source=feedback?p.QPin:p.OutPin;
        foreach(int j in (feedback?p.Return:p.ToData)){
            var buf=d.Chips[j];
            if(buf.M.InPins.Length!=1||buf.M.OutPins.Length!=1||!Join(start,source,buf,buf.M.InPins[0]))return null;
            start=buf;source=buf.M.OutPins[0];
        }
        return Join(start,source,feedback?mux:ff,feedback?p.HoldPin:p.DPin)?spans:null;
    }
    static string BitName(ComparedBit b)=>"R"+b.Word+"["+b.Lane+"]";
    static string PinUse(string role)=>role switch{
        "S"=>"选择输入。读 S 决定选择器采用旧 Q 还是新数据。",
        "A0"=>"反馈输入。沿导体回看触发器输出的旧 Q。",
        "A1"=>"新数据输入。沿导体回看这一位的实际驱动单元。",
        "D"=>"触发器数据输入。查看选择器输出到采样端的连接。",
        "Q"=>"触发器输出。沿反馈支路回看选择器 A0。",
        _=>""
    };
    void TraceBit(QuadSet q,ComparedBit b,string pin,int? segment=null){
        if(quad!=q||CompareBit(q) is not {} now||now.Unit!=b.Unit)return;
        Stop();
        var d=q.Inside.D;
        var pieces=BitSpans(d,b.Loop,pin);
        if(pieces==null||pieces.Count==0){
            Notify("未确认这一对驱动脚和接收脚，保留在反馈回路。");return;
        }
        int index=segment??(pin=="Q"?0:pieces.Count-1);
        if(index<0||index>=pieces.Count)return;
        var span=pieces[index];
        var g=new Conductor(d,span.Net);
        if(g.ComponentCount!=1||g.OpenCuts!=0){Notify("当前网有未连通的图形，未绘制路径。");return;}
        var outputs=g.Ends.Where(a=>a.Cell==span.From&&a.Node==span.OutPin).ToArray();
        var inputs=g.Ends.Where(a=>a.Cell==span.To&&a.Node==span.InPin).ToArray();
        if(outputs.Length==0||inputs.Length==0){Notify("没有可核对的电极对，保留在反馈回路。");return;}
        // A deterministic representative of the *pin*, independent of current
        // logic levels. More than one MOS may share either side.
        var a=outputs.OrderBy(e=>e.Side is 'S' or 'D'?0:1).ThenBy(e=>e.Mos).First();
        var z=inputs.OrderBy(e=>e.Side=='G'?0:1).ThenBy(e=>e.Mos).First();
        var way=g.Path(a,z);
        if(way.Length==0){Notify("两个端点之间没有已确认的连续导体。");return;}
        string note=PinUse(pin)+$"   两端各显示一个落点，驱动脚有 {outputs.Length} 处，接收脚有 {inputs.Length} 处。"+
            (pieces.Count>1?$"   经 {pieces.Count-1} 级缓冲，当前为第 {index+1} / {pieces.Count} 条网。":"");
        var route=new LoopRoute(q,b,pin,index,pieces.Count,F.Revision,new(g,a,z,way),note);
        ShowWire(q.Inside,route.Walk,route);
    }
    void VisitBitLanding(LoopRoute route,Landing end){
        if(quad!=route.Owner||F.Revision!=route.Stamp||CompareBit(quad) is not {} b||b.Unit!=route.Bit.Unit)return;
        var d=quad.Inside.D;var g=route.Walk.Graph;
        if(g.Die!=d||end.Cell<0||!g.Ends.Contains(end)||end.Mos<0||
            d.Chips[end.Cell].PinNet(end.Node)!=g.Net){
            Notify("这一处只有引脚几何，没有可单独选取的 MOS。");return;
        }
        var c=d.Chips[end.Cell];var t=c.M.Mos[end.Mos];
        if(!PinsOf(t).Any(tag=>tag.Node==end.Node)){Notify("当前端点没有独立的四端对应。");return;}
        int l=leftPair,r=rightPair;
        CloseSheet();
        var s=Atlas;
        ChartInspectCell(s,end.Cell,g.Net);
        if(s.Here.Kind!=ChartKind.Cell||s.Here.Place!=end.Cell)return;
        s.Here.Node=end.Node;s.Here.Index=end.Mos;
        ChartReality(s,end.Cell,end.Mos);
        quad.BackToBit=new(s.Here,b,l,r);
        scene.InvalidateVisual();
    }
    void ReturnToBit(QuadSet q,BitReturn saved){
        if(q!=quad||saved!=q.BackToBit||saved.Page!=Atlas.Here)return;
        q.BackToBit=null;
        ChartJumpGate(Atlas,saved.Bit.Unit);
        q.Diagram=true;q.Distribution=false;
        PickPair(1,saved.Left);PickPair(2,saved.Right);
        SetSpace(SpaceMode.Pair,3);
        scene.InvalidateVisual();
    }
}

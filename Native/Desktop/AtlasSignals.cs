using static ChipLab.Desktop.CircuitBook;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // The stage reader is shared with the single-instruction inspector.
    // Resolve against actual ordered thread IDs. Pin aliases are legal,
    // value equality or an approximate match of text is never evidence.
    sealed record MapEndpoint(Part Part,int Pin,int Score);
    MapEndpoint? ChartEndpoint(AtlasState s,int[] bits){
        if(bits.Length==0)return null;
        var candidates=new List<Block>();
        void Add(Block? block){
            if(block!=null&&!candidates.Contains(block))candidates.Add(block);
        }
        Add(s.Here.Block);Add(s.Root);
        if(!C.Isolated){
            Add(F.Cpu);Add(F.Cpu.Child("ALU"));Add(F.Cpu.Child("GRF-32"));
        }
        if(C.Linked||C.Isolated){
            Add(F.Cache);
            if(C.Memory.Active){Add(C.Group);Add(C.Group.Child("LRU"));Add(C.Ways()[C.Way].Block);}
        }
        foreach(int w in bits){
            int uid=F.Drivers[w];if(uid<0)continue;
            var part=F.Owner(uid);
            if(IsSystemPart(part)||part.Shape().Box.Length!=4)continue;
            for(Part? p=part;p!=null;p=p.Parent.Owner)
                if(p.Parent.File==F.Source.Cpu?.File||p.Parent.File==F.Source.Cache?.File)Add(p.Parent);
        }
        MapEndpoint? best=null;
        foreach(var b in candidates){
            var sheet=Book[b];
            if(!sheet.Contacts.TryGetValue(bits[0],out var ports))continue;
            foreach(var e in ports){
                if(!SameBus(e.Bits,bits)||e.Part.Name=="Text")continue;
                bool component=e.Part.Name is not ("Pin" or "Tunnel" or "Splitter" or "Probe");
                int score=(b==s.Here.Block?23:b==s.Root?14:0)+(component?16:0)+(e.Source?11:0)+
                     (e.Part.Child!=null?3:0)+(e.Part.Label.Length>0?1:0);
                if(best==null||score>best.Score)best=new(e.Part,e.Index,score);
            }
        }
        return best;
    }
    void ChartLocateSample(AtlasState s,BusSample bus){
        var wires=bus.Wires;
        if(!C.Isolated&&bus.Label=="C1…C32"&&wires.Length==32){
            var add=F.Cpu.Child("ALU").Parts.Single(t=>t.Name=="Adder");
            var sources=wires.Select(w=>F.Drivers[w]).ToArray();
            if(!sources.Where((u,lane)=>u<add.First||u>=add.End||F.Units[u].Kind!=Kind.Or||F.Units[u].Lane!=lane).Any()){
                int bit=bus.At(15)>0?15:Enumerable.Range(0,32).LastOrDefault(i=>bus.At(i)>0,0);
                ChartPoint(s,add,focus:false);s=Atlas;
                ChartExpand(s,add);ChartPickBit(s,s.Here,add,bit,true);
                ChartFollowPlacement(s,s.Here,sources[bit],ChartIndex()?.Main(sources[bit])??-1);
                s.Note="C"+(bit+1)+" 属于 bit "+bit+" 的进位门。32 个进位分别来自 32 条内部网。";
                return;
            }
        }
        if(ChartEndpoint(s,wires) is {} hit){
            ChartPoint(s,hit.Part,wires,hit.Pin);
            return;
        }
        int uid=ChartCandidate(null,wires);
        if(uid>=0){
            var p=F.Owner(uid);
            if(IsSystemPart(p)){ChartPoint(s,p,[F.Units[uid].Y]);return;}
            if(p.Shape().Box.Length==4&&(p.Parent.File==F.Source.Cpu?.File||p.Parent.File==F.Source.Cache?.File)){
                ChartPoint(s,p,wires);
                Atlas.Note="组合信号 · 定位到驱动门，原图无独立总线";return;
            }
        }
        Notify("没有可逐位核对的原图端子。可在指令追踪中检查 "+bus.Label+"。");
    }
    IEnumerable<ChartLine> ChartSamples(AtlasState s){
        if(C.End){yield return new("本段运行已结束","回到有指令或访存请求的时钟查看",Sub);yield break;}
        int stage=s.Stage<0?C.Isolated?Math.Min(4,C.Scope):focusStage:s.Stage;
        if(C.Piped&&tracked>0)stage=focusStage;
        var step=InstructionWalk.Inspect(C,Flow,stage);
        string Stage(int k)=>C.Isolated?new[]{"地址","比较","选路","数据","排名"}[k]:Computer.StagesZh[k];
        string caption=C.Isolated?step.Caption:C.Slots[stage].Valid?C.Slots[stage].Label:"气泡 · 组合线仍可能有值";
        void Page(int target){s.Stage=target;s.Scroll=0;scene.InvalidateVisual();}
        yield return new("C"+C.Cycle+"   ·   "+Stage(stage)+"   /   "+step.Caption,caption,MapPick,()=>Page(-1),
            step.Detail+"\n点击恢复跟随当前观察点。", "current-stage");
        if(C.Piped&&tracked>0){
            yield return new("已锁定动态指令","编号 "+tracked+"   ·   点击解除",MapControl,()=>Track(focusStage),Key:"unlock");
        }else{
            int next=(stage+1)%5,previous=(stage+4)%5;
            yield return new("下一组    "+Stage(next),"切换信号列表，时钟保持",MapData,()=>Page(next),Key:"stage-next");
            yield return new("上一组    "+Stage(previous),"返回上一组信号",Ice,()=>Page(previous),Key:"stage-prev");
        }
        if(MapTransient)yield return new("传播采样","未映射到物理网的位标为 —",Gold);
        int n=0;
        foreach(var bus in step.Buses){
            var value=ChartText(s,bus.Wires);
            var old=ChartText(s,bus.Wires,true);
            int changes=ChartFlips(s,bus.Wires);
            string state=bus.Active==0?"未标为依赖":"依赖 "+System.Numerics.BitOperations.PopCount(bus.Active)+" 位";
            string hint=bus.Role+"   ·   "+bus.Width+" bit\n"+old+"  →  "+value+"\n"+state+"   ·   "+changes+" 位翻转\n定位到按序逐位相同的原图端子";
            yield return new(bus.Label+"   "+value,bus.Role+"  ·  "+changes+" 位翻转",bus.Active!=0?MapData:changes!=0?Ice:Sub,
                ()=>ChartLocateSample(s,bus),hint,"sample-"+n++);
        }
        yield return new("返回数据通路","查看本次整条路径",Mint,()=>ChartMenu(s,RouteMode.Trail),Key:"back-trail");
    }
}

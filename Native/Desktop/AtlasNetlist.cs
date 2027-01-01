using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    bool ChartAtCell(AtlasPage h)=>h.Kind==ChartKind.Cell&&h.Place>=0&&Glass!=null&&h.Place<Glass.D.Chips.Length;
    void ChartInspectCell(AtlasState s,int j,int net=-1){
        var scope=quadOpen?quad?.Inside:Glass;var join=ChartIndex();
        if(scope==null||join==null||j<0||j>=scope.D.Chips.Length)return;
        var c=scope.D.Chips[j];var h=s.Here;
        int gate=join.Teacher(j),w=gate>=0?F.Units[gate].Y:join.ProgramWire(j);
        if(w<0)w=join.OriginalOf(net>=0?net:FirstOutput(c));
        var p=gate>=0?F.Owner(gate):join.ProgramWire(j)>=0?F.Rom?.Part:null;
        if(p==null&&s.Path.Count>1){
            ChartHistory(s);ChartPath(s,s.Root);h=s.Here;
        }
        var anchor=ChartMarker(s,h);
        if(anchor.IsEmpty||anchor.Width<1)anchor=h.Extent;
        var next=new AtlasPage(h.Block,c.Name,p,ChartKind.Cell){Mark=p,Gate=gate,Place=j,Portal=anchor,Bus=w>=0?[w]:null};
        if(p!=null&&w>=0)ChartReverseWord(next,p,j,gate,w);
        int mos=j==scope.Cell?scope.Mos:-1;
        if(net<0&&j==scope.Cell)net=scope.Net;
        next.Node=j==scope.Cell&&net==scope.Net?scope.Node:-1;
        ChartBind(s,j,mos,net,next.Node);next.Index=Math.Max(0,scope.Mos);s.Note="";
        ChartPush(s,next,!next.Detached);
    }
    void ChartPeer(AtlasState s,Micro m,int j,int n){
        if(j<0||m.D!=Glass?.D)return;
        var join=ChartIndex()!;
        int gate=join.Teacher(j);
        var part=gate>=0?F.Owner(gate):null;
        if(ChartIntegrated&&part!=null)s=ChartDomain(InCache(part));
        if(gate<0&&join.ProgramWire(j) is int wire&&Book.Storage(wire,out var pos)){
            if(ChartIntegrated)s=ChartDomain(false);
            if(s.Root==F.Cpu){
                var p=pos.Memory.Part;
                ChartHistory(s);ChartPath(s,p.Parent,p,true);
                ChartReverseWord(s.Here,p,j,-1,wire);ChartExpand(s,p);
                ChartBit(s,p,pos.Bit,-1,ChartBitBox(pos.Bit));
                ChartCell(s,-1,j,new Rect(335,162,151,161));ChartBind(s,j,net:n);return;
            }
        }
        if(part!=null&&InCache(part)==(s.Root==F.Source.Cache)){
            ChartJumpGate(s,gate);
            if(s.Here.Kind==ChartKind.Logic){
                ChartCell(s,gate,j,new Rect(335,162,151,161));
                ChartBind(s,j,net:n);return;
            }
        }
        if(j==s.Here.Place)return;
        // CTS buffers, diodes and I/O cells need no invented Logisim symbol.
        ChartInspectCell(s,j,n);
    }
    IEnumerable<ChartLine> ChartNetlist(AtlasState s,RouteMode mode){
        var h=s.Here;
        var scope=quadOpen?quad!.Inside:Glass!;
        var c=scope.D.Chips[h.Place];var m=c.M;
        int id=scope.Cell==h.Place&&scope.Mos>=0?scope.Mos:h.Index;
        int[] levels=scope.Local(c),before=scope.Local(c,true);
        string Named(int n)=>scope.S.Node(c,n);
        string State(int n)=>ChannelLevel(levels[n])+(levels[n]==before[n]?"":"   ↑↓");
        bool tapped=(uint)id<m.Mos.Length;
        if(mode==RouteMode.None){
            if(tapped){
                var t=m.Mos[id];
                var path=DrivePath.Find(m,levels,id);
                yield return new($"T{c.FirstDevice+id}    {t.Type}    {ChannelState(t,levels)}",
                    $"G  {ChannelLevel(before[t.Gate])} → {ChannelLevel(levels[t.Gate])}   ·   {Named(t.Gate)}",
                    MapPick,()=>ChartReality(s,c.Index,id),t.Model+"\n定位到此晶体管实际栅区","jump");
                if(path!=null)yield return new(path.ToOutput?"连到输出端":"连到内部节点",
                    string.Join(" › ",path.Nodes.Select(n=>ChannelName(m,n))),MapData,null,
                    string.Join("\n",path.Devices.Select((j,k)=>$"{Named(path.Nodes[k])}   T{c.FirstDevice+j}   {Named(path.Nodes[k+1])}"))+
                    "\n按当前栅电平检查源漏连通，不计算电流。");
                if(ChannelDrawing(m).Decap){
                    yield return new("源漏短接   ·   "+m.Nodes[t.Source],"去耦单元不驱动逻辑输出",MapClock);
                    yield return new("选择任一管查看实际栅区","电源保持固定，未模拟电压变化",Sub);
                }else{
                var watch=new DeviceWatch(c.Index,id,WatchCondition.Gate);
                yield return new((Glass!.Watches.Contains(watch)?"✓  ":"＋  ")+"栅极翻转断点","T"+watch.Id(scope.D)+"   ·   数字采样",MapWrite,()=>{ChartBind(s,c.Index,id,scope.Net,scope.Node);QuickWatch();},Key:"watch-mos");
                yield return new("单管实验","四端断点、开路或强制导通",MapControl,()=>{ChartBind(s,c.Index,id,scope.Net,scope.Node);DeviceLab();},Key:"device-lab");
                }
            }
            if(h.Gate<0){
                var join=ChartIndex()!;
                yield return new(ChannelDrawing(m).Decap?"电源去耦 · 无逻辑输出":join.Mapping(-1,h.Place),c.Name+"   ·   "+c.M.Name,Sub);
                if(join.ProgramWire(h.Place) is int word&&Book.Storage(word,out var bit)){
                    yield return new($"指令存储器   字 {bit.Row}  /  bit {bit.Bit}","原图中的装载链位置",Ice,()=>{
                        var p=bit.Memory.Part;
                        ChartPath(s,p.Parent,p,true);ChartReverseWord(s.Here,p,c.Index,-1,word);ChartExpand(s,p);
                    },Key:"im-bit");
                }
            }
            if(h.Gate>=0){
                var p=F.Owner(h.Gate);var join=ChartIndex()!;
                yield return new("来源    "+Book[p.Parent].Title(p),join.Mapping(h.Gate,h.Place),Ice,()=>ChartMenu(s,RouteMode.Lineage),p.Path,"lineage");
                int wire=F.Units[h.Gate].Y;
                bool helper=join.Main(h.Gate)!=h.Place;
                yield return new((helper?"所属教学门":"教学门输出")+"    N"+wire+" = "+ChartText(s,[wire]),
                    helper?"本实例是辅助门，输出见下方":"原图及门级输出逐位对应",Sub,()=>ChartPoint(s,p,[wire]),p.Path,"origin");
            }
        }
        if(mode==RouteMode.Sources||mode==RouteMode.Loads){
            bool upstream=mode==RouteMode.Sources;
            var pins=upstream?m.InPins:m.OutPins;
            foreach(int pin in pins.OrderByDescending(x=>x==h.Node)){
                int net=c.PinNet(pin);
                string name=m.Pins[pin];
                if(net<2){yield return new(name+"  "+State(pin),net<0?"无外部接点":"固定电平",Sub);continue;}
                int[] peers=upstream?scope.D.Driver[net] is int j&&j>=0?[j]:[]:scope.D.Loads[net].Distinct().ToArray();
                yield return new(name+" = "+State(pin)+"     "+peers.Length+" 个"+(upstream?"驱动":"接收")+"端",
                    scope.D.Nets[net],MapPick,null,"实际布线网络 "+scope.D.Nets[net]);
                foreach(int peer in peers){
                    var other=scope.D.Chips[peer];
                    var terms=(upstream?other.M.OutPins:other.M.InPins).Where(k=>other.PinNet(k)==net).ToArray();
                    if(terms.Length==0)continue;
                    string label=other.Name+"."+string.Join("/",terms.Select(t=>other.M.Pins[t]));
                    yield return new((upstream?"← ":"→ ")+label,other.M.Name+"   ·   "+name,MapData,()=>ChartPeer(s,scope,peer,net),
                        c.Name+"."+name+"   /   "+scope.D.Nets[net]+"   /   "+label,"peer-"+pin+"-"+peer);
                }
            }
            yield break;
        }
        foreach(int n in m.OutPins.Concat(m.InPins)){
            string pin=m.Pins[n];
            bool source=m.OutPins.Contains(n);
            string hint=Named(n)+"\n当前 "+ChannelLevel(levels[n])+" ，上一样本 "+ChannelLevel(before[n])+
                (source?"\n点此沿实际布线找接收端":"\n点此沿实际布线找驱动端");
            yield return new((source?"→  ":"←  ")+pin+"   "+State(n),Named(n),h.Node==n?MapPick:source?MapData:Ice,
                ()=>{if(tapped)ChartEndpoint(s,h,c,id,n);else h.Node=n;ChartMenu(s,source?RouteMode.Loads:RouteMode.Sources);},hint,"pin-"+n);
        }
        if(mode==RouteMode.Terminals){
            foreach(int n in Enumerable.Range(0,m.Nodes.Length).Except(m.OutPins).Except(m.InPins)){
                var ids=Enumerable.Range(0,m.Mos.Length).Where(k=>{
                    var t=m.Mos[k];return t.Gate==n||t.Drain==n||t.Source==n||t.Bulk==n;
                }).ToArray();
                yield return new(ChannelName(m,n)+"   =   "+State(n)+"   /   "+ids.Length+" 只 MOS",Named(n),n==h.Node?MapPick:Sub,
                    ()=>{if(tapped)ChartEndpoint(s,h,c,id,n);else h.Node=n;h.Network=true;s.Close();scene.InvalidateVisual();},
                    string.Join("   ",ids.Select(k=>"T"+(c.FirstDevice+k))),"node-"+n);
            }
        }
    }
}

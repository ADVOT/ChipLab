using ChipLab.Silicon;
using static ChipLab.Desktop.CircuitBook;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    string ChartDescribe(Part p)=>p.Name switch{
        "IM"=>"按 PC 的有效地址位读取机器码",
        "PC"=>"下个有效上升沿锁存下一地址",
        "NPC"=>"生成顺序、分支或跳转入口",
        "GRF-32"=>"两个主读口与写回选择",
        "GRF-Word"=>"单个寄存器的写入选择与保持",
        "Register"=>"上升沿采样已有数据与使能",
        "Cache Group"=>"并行比较标签并选择命中路",
        "Cache Block"=>"保存有效位、标签与四个字",
        "LRU"=>"访问后更新四路的最近使用顺序",
        "Rank"=>"记录此路的替换次序",
        "Controller"=>"从操作码和功能码生成控制位",
        "DM"=>C.Linked?"联机时写口关闭，由 Cache 应答":"课上原图的私有数据存储器",
        "ALU"=>"根据运算码选择并行运算的结果",
        "EXT"=>"将立即数扩展到数据通路位宽",
        "Adder"=>"逐位形成和与进位",
        "Multiplexer"=>"选择端决定哪一个输入送到输出",
        "Splitter"=>"按位拆分或合并总线",
        "Tunnel"=>"同一子电路内的同名网络",
        "RAM"=>"按地址读取，写使能有效时采样",
        "ROM"=>"地址选字，电路运行时只读",
        "Counter"=>"按实际时钟与使能更新计数",
        "Pin"=>"子电路的接口端子",
        "Clock"=>"同步采样信号",
        _=>p.Child!=null?"展开查看此实例的内部连线":p.Count>0?$"{p.Count:N0} 个教学基本门":"接线、常量或观察端子"
    };
    void ChartPoint(AtlasState s,Part p,int[]? bus=null,int pin=-1,bool focus=true){
        s.ModuleOpen=false;s.Offered=true;
        if(ChartIntegrated&&InCache(p)!=(s.Root==F.Cache))s=ChartDomain(InCache(p));
        if(InCache(p)!=(s.Root==F.Cache)){
            bool keep=quadOpen;var mode=space;int active=lead;
            ChangeView(InCache(p)?Area.Cache:Area.Cpu,keep?0:3);
            if(keep){QuadToggle();SetSpace(mode,active);}
            s=Atlas;
        }
        if(IsSystemPart(p)){
            int u=bus?.Length==1?SystemMap.Match(p,bus[0])??Flow.FindCell(p):Flow.FindCell(p);
            ChartSystemFocus(s,u<0?p.First:u,focus);return;
        }
        ChartHistory(s);
        if(s.Here.Block!=p.Parent||s.Here.Kind!=ChartKind.Sheet)ChartPath(s,p.Parent);
        ChartChoose(s,p,bus,pin,false);
        if(focus)s.Here.Aim=BoundsOf(p.Shape().Box);
        scene.InvalidateVisual();
    }
    IEnumerable<ChartLine> ChartRows(AtlasState s){
        var page=s.Here;var b=page.Block;var table=Book[b];
        var mark=ChartSelection(page);
        var bits=page.Bus;
        var join=ChartIndex();
        var menu=s.Menu;
        if(ChartAtCell(page)&&menu is RouteMode.None or RouteMode.Terminals or RouteMode.Sources or RouteMode.Loads){
            foreach(var item in ChartNetlist(s,menu))yield return item;yield break;
        }
        if(s.ExpandedSystem&&menu is RouteMode.None or RouteMode.Terminals or RouteMode.Sources or RouteMode.Loads){
            foreach(var row in ChartSystemRows(s,menu))yield return row;yield break;
        }
        switch(menu){
            case RouteMode.Legend:
                yield return new("数据  ·  绿色","被读取的 0 也属于数据依赖",MapData);
                yield return new("控制  ·  橙色","选通、译码、有效或写使能",MapControl);
                yield return new("同步  ·  蓝色","时钟、复位的实际连接",MapClock);
                yield return new("写入  ·  紫色","上升沿前已使能，原值可保持不变",MapWrite);
                yield return new("写到哪  ·  紫色描边","跟选通的数据端，到第一个有效 D 端",MapWrite,()=>ChartMenu(s,RouteMode.Writes));
                yield return new("选中  ·  黄色","相连的总线或局部位也会标出",MapPick);
                yield return new("空心环  ·  电平改变","当前与上个样本不同，非电流",Ice);
                yield return new((s.ShowArrows?"✓  ":"")+"箭头  ·  接线方向","唯一输出，断线后两侧分离",MapData,
                    ()=>{s.ShowArrows=!s.ShowArrows;scene.InvalidateVisual();},
                    "仅当整条总线各位同向或已选中可判向的一位时标出。箭头不表示电流或传播速度。","directions");
                yield return new("虚线  ·  隧道关系","同页同名，逐位同序，不是额外布线",Mint);
                yield return new("灰色  ·  未强调","可能有电平，未计入当前路径",Sub);
                yield return new("映射说明","查看一对多和已折叠的边界",Mint,()=>ChartMenu(s,RouteMode.Lineage));
                yield break;
            case RouteMode.Lineage:
                foreach(var (level,layer) in s.Path.Index()){
                    int step=level;
                    if(step==0&&page.Detached){
                        yield return new(PhysicalTitle(),"无原图符号  ·  返回整张电路图",Ice,()=>ChartHome(s),Key:"layer-0");continue;
                    }
                    yield return new((step+1)+" · "+layer.Name,layer.Kind switch{
                        ChartKind.Sheet=>layer.Block.Name+"   ·   原始坐标",
                        ChartKind.Extension=>"课程扩展 · 导出的完整 Logisim 页",
                        ChartKind.Bits=>"逻辑输出按实际位号排列",
                        ChartKind.Logic=>"由实际接线生成的局部图",
                        _=>"标准单元 · 物理网表"
                    },layer==page?MapPick:Bright,()=>ChartGo(s,step),layer.Block.Path,"layer-"+step);
                }
                if(join!=null){
                    var j=ChartActual(s);
                    int gate=page.Gate>=0?page.Gate:j>=0?join.Teacher(j):-1;
                    yield return new(join.Die.Report.Top,join.Die.Report.Gds[..18]+"…",Ice,null,join.Die.Report.Gds);
                    yield return new(j>=0&&ChannelDrawing(join.Die.Chips[j].M).Decap?"电源去耦 · 无逻辑输出":join.Mapping(gate,j),gate>=0?"教学门 "+(gate+1)+"   ·   N"+F.Units[gate].Y:"无独立门号",MapData);
                    var group=gate>=0?join.Matches(gate):j>=0&&join.ProgramWire(j)>=0?join.MemoryGroup(join.ProgramWire(j)):[];
                    foreach(int member in group){
                        var item=join.Die.Chips[member];
                        yield return new(item.Name+"  ·  "+item.M.Name,item.M.Mos.Length+" 只 MOS   ·   定位实体",member==j?MapPick:Sub,
                            ()=>ChartReality(s,member),item.Name+"   ·   "+item.M.Name,"member-"+member);
                    }
                    int[] probe=bits??(mark==null?[]:ChartWord(mark,null));
                    if(probe.Length>0){
                        int n=probe.Count(w=>join.Driven.Net(w)>=0);
                        yield return new($"信号位映射   {n}/{probe.Length}","只计算直接驱动或已确认别名",n==probe.Length?Mint:Gold);
                    }
                    yield return new("范围","未绑定的位不猜测物理实例",Gold);
                }else yield return new("未开启物理索引","仅显示本页的教学电路",Gold);
                yield break;
            case RouteMode.Sources:case RouteMode.Loads:case RouteMode.Terminals:
                foreach(var row in ChartContacts(s,mark,bits,menu))yield return row;
                yield break;
            case RouteMode.Writes:foreach(var row in ChartDestinations(s))yield return row;yield break;
            case RouteMode.Trail:foreach(var row in ChartTrail(s))yield return row;yield break;
            case RouteMode.Samples:foreach(var row in ChartSamples(s))yield return row;yield break;
            case RouteMode.Stops:foreach(var row in ChartStops(s))yield return row;yield break;
        }
        if(page.Kind==ChartKind.Sheet&&mark!=null&&page.Bit>=0&&page.Place>=0){
            int bank=ChartMemory(mark) is {} mem?Array.IndexOf(F.MainRam,mem):-1;
            string loc=page.Row is int r?(bank>=0?$"B{bank} · 行 {r/4} · 字 {r}":$"字 {r}"):table.Title(mark);
            yield return new($"{loc}   /   bit {page.Bit}","按版图位置展开，保留当前采样",MapPick,()=>ChartExpand(s,mark),Key:"reverse-bit");
        }
        if(s.Note!="")yield return new(s.Note,"本层保留原始逻辑接线",Gold);
        if(mark==null&&bits==null){
            if(page.Entrance!=null)yield return new(page.Name,ChartDescribe(page.Entrance),Bright);
            if(!MapTransient&&page.Block.Name=="GRF-32"&&C.WriteReg>0&&table.Word.FirstOrDefault(t=>t.Value==C.WriteReg).Key is {} dest)
                yield return new($"写回    {Asm.R(C.WriteReg)}  ←  {Hex(C.WriteData)}","查看这一个字",MapWrite,()=>ChartPoint(s,dest),Key:"write-target");
            if(!C.End)yield return new("按阶段查看信号",C.Isolated?C.Memory.ToString():"打开本拍的信号与数据来源",MapData,()=>{s.Stage=-1;ChartMenu(s,RouteMode.Samples);},Key:"signals");
        }
        if(page.Tapped&&bits is [var thread]&&F.Drivers[thread] is int u0&&u0>=0){
            var owner=F.Owner(u0);int instance=join?.Main(u0)??-1;
            bool symbol=Book[owner.Parent].Titles.ContainsKey(owner)||IsSystemPart(owner);
            yield return new("驱动此位   "+owner.Name,GateShort(F.Units[u0].Kind)+"    ·    "+(instance>=0?join!.Die.Chips[instance].Name:"教学门 "+(u0+1)),
                Mint,symbol?()=>ChartJumpGate(s,u0):null,owner.Path,"thread-gate");
        }
        if(bits is {Length:>0} word){
            var role=table.KindOf(word);
            yield return new(ChartText(s,word),$"上一样本  {ChartText(s,word,true)}",MapTone(role));
            yield return new(MapKind(role)+"   ·   "+ChartFlips(s,word)+" 位翻转",StageList(Flow.ForBus(word)) is {Length:>0} who?who:"未标为本拍数据依赖",Ice);
        }
        if(mark!=null){
            if(mark.Name=="Multiplexer"){
                int count=MuxWays(mark);
                yield return new(ChartMux(s,mark),table.Name(mark.Pins[count])+"   =   "+ChartText(s,mark.Pins[count]),MapControl);
                int sel=ChartValue(s,mark.Pins[count]) is uint choice&&choice<count?(int)choice:-1;
                if(sel>=0){
                    var input=mark.Pins[sel];
                    yield return new("D"+sel+"   ·   "+table.Name(input),ChartText(s,input)+"  →  "+ChartText(s,mark.Pins[^1]),MapData,
                        ()=>{ChartChoose(s,mark,input,sel);ChartMenu(s,RouteMode.Sources);});
                }
            }else if(mark.Name=="Register"&&!MapTransient){
                var q=mark.Pins[0];
                bool pending=q.Any(n=>MaskedWord(F.Drivers[n]));
                if(!pending&&F.High&&!C.Isolated&&C.History.LastOrDefault() is {RegisterWrite:true,WriteReg:>0,PriorRegister:uint old} e&&
                    SameBus(q,F.Cpu.Child("GRF-32").Bus("R"+e.WriteReg.ToString("00"))))
                    yield return new($"C{e.Cycle} ↑  已写 "+Asm.R(e.WriteReg),Hex(old)+"  →  "+Hex(F.Word(q)),MapClock);
                else yield return new(C.End?"已结束":pending?"请先预测":q.Any(ChartEnabled)?"下个上升沿写入":"保持原值",
                    Hex(F.Word(q))+(pending?"    预测后核对":"  →  "+CircuitBook.Format(Fabric.Read(q,F.Preview),q.Length)),MapWrite);
            }else if(!MapTransient&&table.Word.TryGetValue(mark,out var r)){
                yield return new("寄存器   "+Asm.R(r),Hex(F.Gpr(r))+(r==8&&Practice is {} pr&&MaskedWord(pr.Gate)?"   预测后核对":C.Committing&&C.WriteReg==r&&r>0?"  →  "+Hex(C.WriteData):"   保持"),MapWrite);
            }else if(!MapTransient&&mark.Name=="GRF-32"&&!C.Isolated&&C.Observe().RegisterWrite){
                int reg=C.WriteReg;
                var target=Book[mark.Child!].Word.FirstOrDefault(x=>x.Value==reg).Key;
                yield return new("写回  "+Asm.R(reg)+"    ←    "+Hex(C.WriteData),"定位到 R"+reg+" 的接线",MapWrite,
                    target==null?null:()=>ChartPoint(s,target),Key:"write-target");
            }else yield return new(table.Title(mark),ChartDescribe(mark),Bright);
            if(page.Kind==ChartKind.Sheet&&ChartStepAllowed(mark))
                yield return new(mark.Child!=null?"原地展开子电路":"按位展开",mark.Count.ToString("N0")+" 个教学门  ·  保持当前时钟",Mint,()=>ChartExpand(s,mark),Key:"expand");
        }
        if(join!=null){
            int j=ChartActual(s);
            if(j>=0){
                var c=join.Die.Chips[j];int u=join.Teacher(j);
                yield return new(c.Name+"    "+c.M.Name,join.Mapping(u,j)+"   ·   "+c.M.Mos.Length+" MOS",Ice,()=>ChartMenu(s,RouteMode.Lineage),Key:"lineage");
                if(page.Kind==ChartKind.Sheet&&c.M.Mos.Length>0)
                    yield return new("展开实际单元",c.M.Mos.Length+" 只 MOS    ·    接线与四端",Ice,()=>ChartInspectCell(s,j),Key:"real-cell");
                if(page.Kind==ChartKind.Sheet&&mark!=null&&mark.Count>1){
                    yield return new("当前定位其中一个实例","此元件并非只含一个标准单元",Sub);
                }
                yield return new("版图与原图对照",join.Die.Key+"    ·    T"+c.FirstDevice+" 起",MapData,()=>ChartReality(s,j),Key:"jump");
            }else if(mark!=null||bits!=null)yield return new("未找到直接映射","查看当前设计和映射范围",Gold,()=>ChartMenu(s,RouteMode.Lineage));
        }
        yield return new("沿信号跟踪","选择输入来源或下游接收端",MapData,()=>ChartMenu(s,RouteMode.Trail));
        if(mark!=null)foreach(var item in ChartContacts(s,mark,bits,RouteMode.Terminals).Take(8))yield return item;
    }
    IEnumerable<ChartLine> ChartContacts(AtlasState s,Part? p,int[]? wireIds,RouteMode mode){
        var page=s.Here;var b=page.Block;var sheet=Book[b];
        bool ports=mode==RouteMode.Terminals,up=mode==RouteMode.Sources;
        if(p!=null&&p.Symbol.Ports.Length!=p.Pins.Length){
            if(IsSystemPart(p))yield return new("位于系统扩展图",p.Name,Ice,()=>ChartPoint(s,p));
            else yield return new("外部连接适配器","基础原图不包含此元件",Gold);
            yield break;
        }
        if(p==null&&wireIds==null){
            yield return new("先选一根线或元件","也可以从跟线菜单选择信号",Sub,()=>ChartMenu(s,RouteMode.Trail));
            yield break;
        }
        if(ports&&p!=null&&p.Pins.Length>0){
            foreach(int k in Enumerable.Range(0,p.Pins.Length).OrderByDescending(k=>page.Pin==k?5:
                p.Name=="Multiplexer"&&k==MuxWays(p)?4:Flow.ForBus(p.Pins[k])>0?2:1)){
                int[] pins=p.Pins[k];var t=p.Symbol.Ports[k];
                if(pins.Length==0)continue;
                var port=new Port(p,k);
                string desc=(port.Source?"→ ":port.Load?"← ":"↔ ")+PinName(p,k);
                var role=sheet.KindOf(pins);
                yield return new(desc+"    "+ChartText(s,pins),pins.Length+" 位    "+sheet.Name(pins),
                    page.Pin==k?MapPick:MapTone(role),()=>{
                        ChartChoose(s,p,pins,k);ChartMenu(s,port.Source?RouteMode.Loads:RouteMode.Sources);
                    },p.Path+" / "+desc+"\n"+pins.Length+" bit   ·   "+ChartText(s,pins)+"\n点击查看对应端子","port-"+k);
            }
            yield break;
        }
        int? tap=page.Tapped&&wireIds is [var bit]?bit:null;
        bool connector=p!=null&&p.Name is "Tunnel" or "Splitter" or "Probe" or "Pin";
        var input=new List<(int[] Bus,int Index)>();
        if(wireIds!=null)input.Add((wireIds,page.Pin));
        else if(p!=null){
            foreach(int j in Enumerable.Range(0,p.Pins.Length)){
                var contact=new Port(p,j);if(!connector&&!(up?contact.Load:contact.Source))continue;
                if(p.Pins[j].Length!=0)input.Add((p.Pins[j],j));
            }
        }
        var shown=new HashSet<(int,int,int)>();var rows=new List<(int score,ChartLine row)>();
        foreach(var (bus,pin) in input){
            var local=p!=null&&pin>=0&&pin<p.Pins.Length?new Port(p,pin):(Port?)null;
            if(local is Port entry&&p!.Child is Block inner&&entry.End.Inside is {Length:2} pos&&
                (ports||up&&entry.Source||!up&&entry.Load)){
                var inside=inner.Parts.SingleOrDefault(x=>x.Name=="Pin"&&x.Shape().Pos.AsSpan().SequenceEqual(pos));
                if(inside!=null){
                    bool same=SameBus(inside.Pins[0],entry.Bits);
                    rows.Add((100,new("进入 "+sheet.Title(p)+"  /  "+entry.Caption,same?"原图端子逐位相连":"底版与存储适配器分开驱动",same?Ice:Gold,
                        ()=>ChartContactPoint(s,inside,0,same?tap:null),inside.Path,"into-"+pin)));
                }
            }
            if(p?.Name=="Pin"&&b.Owner is {} owner&&(ports||up&&p.Symbol.Ports[0].Dir=="o"||!up&&p.Symbol.Ports[0].Dir=="i")){
                int outer=Array.FindIndex(owner.Symbol.Ports,t=>t.Inside!=null&&t.Inside.AsSpan().SequenceEqual(p.Shape().Pos));
                if(outer>=0){
                    bool same=SameBus(owner.Pins[outer],p.Pins[0]);
                    rows.Add((100,new("返回 "+BlockTitle(owner.Parent)+"  /  "+PinName(owner,outer),same?"同一组连接位":"适配器选择了另一存储路径",same?Ice:Gold,
                        ()=>ChartContactPoint(s,owner,outer,same?tap:null),owner.Path,"out-"+outer)));
                }
            }
            foreach(var e in sheet.Endpoints(bus)){
                if(e.Part==p||e.Part.Name=="Text")continue;
                bool transparent=e.Part.Name is "Tunnel" or "Probe" or "Splitter";
                if(!ports&&(transparent||!(up?e.Source:e.Load)))continue;
                if(!shown.Add((e.Part.Id,e.Index,pin)))continue;
                var dst=e.Part;var term=e.Index;var pins=e.Bits;
                bool exact=SameBus(pins,bus);
                var common=pins.Where(bit=>Array.IndexOf(bus,bit)>=0).Distinct().ToArray();
                if(common.Length==0)continue;
                bool relevant=(Flow.ForBus(common)&ChartMask(s))!=0;
                string prefix=local!=null&&!connector?local.Value.Caption+"  ·  ":"";
                bool unselected=up&&p?.Name=="Multiplexer"&&pin>=0&&pin<MuxWays(p)&&
                    (ChartValue(s,p.Pins[MuxWays(p)]) is uint sel&&sel!=pin);
                if(!up&&dst.Name=="Multiplexer"&&term<MuxWays(dst)&&ChartValue(s,dst.Pins[MuxWays(dst)]) is uint picked)
                    unselected=picked!=term;
                string desc=prefix+sheet.Title(dst)+(dst.Name is "Pin" or "Tunnel"?"":" / "+e.Caption);
                string tail=tap.HasValue?"接 "+ChartSlots(pins,tap.Value):exact?pins.Length+" 位":common.Length+" 位相交";
                if(unselected)tail+=" · 未选";else if(relevant)tail+=" · 参与";
                string extra=tap.HasValue?"N"+tap.Value+"  →  "+ChartSlots(pins,tap.Value):exact?"逐位同序":string.Join("  ",common.Take(8).Select(n=>"["+Array.IndexOf(bus,n)+"]→["+Array.IndexOf(pins,n)+"]"));
                rows.Add(((unselected?-20:0)+(relevant?10:0)+(transparent?0:3)+(exact?2:0),
                    new(desc,ChartText(s,pins)+"   "+tail,unselected?Dim:relevant?MapTone(sheet.KindOf(pins)):Sub,
                        ()=>ChartContactPoint(s,dst,term,tap),desc+"\n"+extra+"\n"+dst.Path,"end-"+dst.Id+"-"+term+"-"+pin)));
            }
        }
        if(p!=null&&p.Name=="DM"&&C.Linked)yield return new("联机端口已切换至 Cache","跳转到实际提供数据的原图",Ice,
            ()=>ChartPoint(s,F.Cache.Parts.First(x=>x.Name=="Pin"&&x.Label==(C.Memory.Writing?"MemData":"OutData"))));
        if(rows.Count==0&&wireIds is {Length:>0} bus2){
            var index=ChartIndex();int u=ChartCandidate(p,bus2);
            if(up&&u>=0){
                var driver=F.Owner(u);
                yield return new("驱动   "+driver.Title,"教学门 "+(u+1)+"  ·  "+(index?.Mapping(u)??"教学电路"),Mint,()=>ChartJumpGate(s,u));
            }else yield return new(up?"没有本页驱动":"没有本页接收端","端口、绑定位或当前图纸边界",Sub);
        }
        foreach(var item in rows.OrderByDescending(t=>t.score))yield return item.row;
    }
    int ChartRegister(AtlasState s){
        var p=s.Here.Mark;
        if(p!=null&&Book[p.Parent].Word.TryGetValue(p,out int register))return register;
        foreach(var node in s.Path.AsEnumerable().Reverse())
            if(node.Entrance is {} v&&Book[v.Parent].Word.TryGetValue(v,out register))return register;
        return !C.Isolated&&C.WriteReg>0?C.WriteReg:-1;
    }
    IEnumerable<ChartLine> ChartTrail(AtlasState s){
        if(!C.End)yield return new("本拍信号   ·   逐段定位",C.Isolated?"地址、命中、选路、数据与排名":"输入、控制和输出 · 按级查看",Ice,
            ()=>{s.Stage=-1;ChartMenu(s,RouteMode.Samples);},Key:"signals");
        if(MapTransient)yield return new("指令与阶段按稳态列出","线路值按当前传播事件读取",Gold);
        if(s.History.Count>0)yield return new("‹  上一处定位","只移动镜头，不改变时钟",Ice,()=>ChartBackLink(s),Key:"back");
        if(C.Piped&&!C.End){
            var st=focusStage;var selected=C.Slots[st];
            if(selected.Token!=0)yield return new(tracked==selected.Token?"解除这条指令":"只跟踪此指令    T",
                selected.Address+"   "+selected.Label,MapPick,()=>Track(st),Key:"track");
        }
        int reg=ChartRegister(s);
        if(reg>0){
            var old=C.History.LastOrDefault(r=>r.WriteReg==reg&&r.Committed);
            if(old!=null){
                int cycle=old.Cycle;
                yield return new($"{Asm.R(reg)} 上次写回    C{cycle}",old.Slots[4].Label+"  ·  "+Hex(old.WriteData),MapWrite,
                    ()=>ChartPast(s,cycle,reg),$"明确回到 C{cycle} 采样前查看写回。当前历史可用前进键重放。","prior");
            }
        }
        if(s.Root==F.Cache){
            if(!C.Memory.Active){yield return new("当前无访存请求","可在有效的访存拍继续",Sub);yield break;}
            var cache=F.Cache;var group=C.Group;var way=C.Ways()[C.Way];
            if(ChartIntegrated)yield return new("片内总线 · 回到 CPU",Glass!.D.Key+"  ·  共用同一颗裸片",Ice,()=>ChartDomain(false,true),Key:"on-cpu");
            var address=cache.Parts.Single(t=>t.Name=="Pin"&&t.Label=="MemAddr");
            yield return new("1    地址   "+Hex(C.Memory.Address),$"Tag {C.Tag}    组 {C.Set}    字 {C.WordOffset}",MapData,()=>ChartPoint(s,address,address.Port(0),0));
            yield return new($"2    比较  ·  第 {C.Set} 组",C.Hit?"命中第 "+C.HitWay+" 路":"缺失，查看 LRU 与写入路",MapControl,
                ()=>ChartPoint(s,group.Owner!));
            yield return new($"3    选路  ·  路 {C.Way}",$"有效 {(way.Valid?1:0)}   标签 {way.Tag}   Rank {way.Rank}",Mint,
                ()=>ChartPoint(s,way.Block.Owner!));
            var ram=cache.Sub("RAM");
            if(C.Memory.Writing||!C.Hit){
                yield return new("4    主存",C.Memory.Writing?"写直达，按字更新主存":"读整块后回填",MapWrite,()=>ChartPoint(s,ram),Key:"ram");
                int bank=C.WordOffset;var array=F.MainRam[bank];int wordId=(int)(C.Memory.Address>>2)&1023;
                if(wordId%4==bank)yield return new($"B{bank}    ·    物理行 {wordId/4}",$"原图字 {wordId}  ·  {Hex(F.Word(array.Rows[wordId]))}",MapData,()=>{
                    ChartPoint(s,array.Part,focus:false);ChartExpand(s,array.Part);s.Here.Row=wordId;
                },"底版内存按 4 × 行号 + bank 号寻址，查看请求的对应字","bank-word");
            }
            var regWord=way.Block.Parts.FirstOrDefault(x=>x.Name=="Register"&&SameBus(x.Pins[0],way.Block.Pin("Out"+(C.WordOffset+1))));
            if(regWord!=null)yield return new($"块内字 {C.WordOffset}",Hex(F.Word(regWord.Pins[0])),MapData,()=>ChartPoint(s,regWord));
            yield return new("5    更新替换次序","此路原 Rank "+way.Rank,MapWrite,()=>ChartPoint(s,way.RankBlock.Owner!));
            yield break;
        }
        var cpu=F.Cpu;
        int step=0;
        foreach(string name in new[]{"PC","IM","Controller","GRF-32","EXT","ALU","DM","NPC"}){
            var part=cpu.Sub(name);
            if((Flow.Parts[part.Id]&ChartMask(s))==0)continue;
            int port=name switch{
                "GRF-32"=>Array.FindIndex(part.Symbol.Ports,k=>k.Pin=="RD1"),
                "ALU"=>Array.FindIndex(part.Symbol.Ports,k=>k.Pin=="outputA"),
                "DM"=>Array.FindIndex(part.Symbol.Ports,k=>k.Pin==(C.Memory.Writing?"WD":"Data")),
                _=>Array.FindIndex(part.Symbol.Ports,k=>k.Dir=="o")
            };
            var bits=port>=0?part.Pins[port]:null;
            string data=bits==null?string.Empty:ChartText(s,bits);
            string detail=StageList(Flow.Parts[part.Id])+"    "+data;
            yield return new((++step)+"    "+Book[cpu].Title(part),detail,name=="Controller"?MapControl:MapData,
                ()=>ChartPoint(s,part,bits,port),ChartTip(s,part),"trail-"+name);
        }
        if(C.Writing&&C.WriteReg>0&&(ChartMask(s)&16)!=0){
            var p=cpu.Sub("GRF-32");var word=Book[p.Child!].Word.FirstOrDefault(x=>x.Value==C.WriteReg).Key;
            if(word!=null){
                var storage=word.Child!.Parts.Single(x=>x.Name=="Register");
                yield return new($"写回    {Asm.R(C.WriteReg)}  ←  {Hex(C.WriteData)}","进入实际的寄存器内部",MapWrite,
                    ()=>{ChartPoint(s,storage,focus:false);ChartExpand(s,storage);},Key:"trail-write");
            }
        }
        if(C.Linked&&C.Memory.Active)yield return new("接到 Cache 原图",CacheStatus+"   ·   组 "+C.Set+" 路 "+C.Way,Ice,()=>ChartPoint(s,C.Group.Owner!),Key:"on-cache");
        if(C.Extended)yield return new("系统扩展原图","CP0、地址转换与总线握手",Gold,()=>ChartSystemOpen(s),Key:"system");
    }
    void ChartPast(AtlasState s,int cycle,int reg){
        Stop();tracked=0;C.Seek(Math.Max(0,cycle-1));C.JumpScope(4);Sync();
        var match=Book[F.Cpu.Child("GRF-32")].Word.FirstOrDefault(x=>x.Value==reg).Key;
        if(match!=null)ChartPoint(s,match);
    }
}

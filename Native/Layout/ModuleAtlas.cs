using ChipLab.Engine;
namespace ChipLab.Silicon;

// A module is a set of *placements*. A group is never approximated by a
// rectangle around the placements, even when a bus crosses the entire die.
public enum RegionId:byte {
    Pc,Program,Control,RegisterFile,Alu,Pipeline,Steering,Privileged,Cp0,Tlb,Exceptions,Interrupts,
    Commit,Bus,Handshake,Memory,CacheTags,CacheLine,Lru,MemoryControl,Bank0,Bank1,Bank2,Bank3,
    Clock,Plumbing,Auxiliary
}
public readonly record struct BoundaryPin(RegionId From,RegionId To,int Origin,int Driver,int Sink,int Net);
public readonly record struct RegionStats(int Dependent,int Edges,int On,int Representative);
public sealed record ModuleRegion(RegionId Id,string Label,int Rgb,int[] Cells,int Mos,int Registers,
    BoundaryPin[] Inputs,BoundaryPin[] Outputs);
public sealed class ModuleAtlas
{
    public readonly PhysicalState S;
    public readonly RegionId[] ByCell;
    public readonly ModuleRegion[] List;
    public readonly Dictionary<RegionId,ModuleRegion> Groups;
    public readonly BoundaryPin[] Boundaries;
    public readonly RegionStats[] Stats=new RegionStats[Enum.GetValues<RegionId>().Length];
    public readonly int[] Change;
    public readonly int[] Conducting;
    public int StageMask{get;private set;}
    public int PrimaryChanges{get;private set;}
    // The following text and colours are a legend, not evidence of placement.
    public static (string Name,int Tint) NameOf(RegionId k)=>k switch{
        RegionId.Pc=>("PC 与下一地址",0x70B3F7),RegionId.Program=>("指令存储",0x87CDF2),
        RegionId.Control=>("译码与扩展",0xCC9BEF),RegionId.RegisterFile=>("寄存器堆",0xA897ED),
        RegionId.Alu=>("ALU",0x50E2BF),RegionId.Pipeline=>("流水寄存器",0x8BDACD),
        RegionId.Steering=>("顶层运算与选择",0x72C6C4),RegionId.Privileged=>("特权译码",0xD7ABE4),
        RegionId.Cp0=>("CP0",0xE1A6E0),RegionId.Tlb=>("数据 TLB",0xC293D9),
        RegionId.Exceptions=>("异常仲裁",0xF5AB96),RegionId.Interrupts=>("中断",0xDC969C),
        RegionId.Commit=>("指令提交",0xB5E893),RegionId.Bus=>("访存总线",0xFFC574),
        RegionId.Handshake=>("存储握手",0xF5B48C),RegionId.Memory=>("DM 接口",0xF2C87A),
        RegionId.CacheTags=>("组选择与命中",0xE2A971),RegionId.CacheLine=>("Cache 行",0xF4D695),
        RegionId.Lru=>("LRU 排名",0xFA8F84),RegionId.MemoryControl=>("主存选路",0x8DC8A4),
        RegionId.Bank0=>("主存 B0",0x87BCAC),RegionId.Bank1=>("主存 B1",0x7BB393),
        RegionId.Bank2=>("主存 B2",0x8FB582),RegionId.Bank3=>("主存 B3",0xB2C383),
        RegionId.Clock=>("时钟缓冲",0xADD6FF),RegionId.Plumbing=>("布线辅助单元",0x8499B4),
        _=>("填充与工艺单元",0x586B79)
    };
    public ModuleAtlas(PhysicalState s){
        S=s;var d=s.Die;var f=s.F;
        var owners=new Dictionary<Part,RegionId>();
        RegionId Classify(Part p){
            if(owners.TryGetValue(p,out var found))return found;
            string path=p.Path;
            bool under(string name)=>path.StartsWith(name+"@",StringComparison.Ordinal)||path.StartsWith(name+"/",StringComparison.Ordinal)||path==name;
            RegionId result;
            if(under("Cache/RAM")){
                result=RegionId.MemoryControl;
                for(int i=0;i<f.MainRam.Length;i++)if(p==f.MainRam[i].Part){
                    result=(RegionId)((int)RegionId.Bank0+i);break;
                }
            }else if(path.StartsWith("Cache/",StringComparison.Ordinal)){
                result=path.Contains("/LRU@")?RegionId.Lru:path.Contains("/Cache Block@")?RegionId.CacheLine:RegionId.CacheTags;
            }else if(under("CPU/PC")||under("CPU/NPC"))result=RegionId.Pc;
            else if(under("CPU/GRF-32"))result=RegionId.RegisterFile;
            else if(under("CPU/Controller")||under("CPU/EXT"))result=RegionId.Control;
            else if(under("CPU/IM"))result=RegionId.Program;
            else if(under("CPU/ALU"))result=RegionId.Alu;
            else if(under("CPU/Register"))result=RegionId.Pipeline;
            else result=p.Name switch{
                "CP0"=>RegionId.Cp0,"DTLB"=>RegionId.Tlb,"PrivDecode"=>RegionId.Privileged,
                "DataBus"=>RegionId.Bus,"MemoryLink"=>RegionId.Handshake,"Retirement"=>RegionId.Commit,
                "Interrupts"=>RegionId.Interrupts,"Exceptions"=>RegionId.Exceptions,"DM"=>RegionId.Memory,
                _=>RegionId.Steering
            };
            return owners[p]=result;
        }
        ByCell=new RegionId[d.Chips.Length];Change=new int[ByCell.Length];Conducting=new int[ByCell.Length];
        foreach(var (j,c) in d.Chips.Index()){
            if(s.UnitOf[j]>=0)ByCell[j]=Classify(f.Owner(s.UnitOf[j]));
            else if(s.ProgramIndex[j]>=0)ByCell[j]=RegionId.Program;
            else if(c.M.Auxiliary)ByCell[j]=RegionId.Auxiliary;
            else if(c.M.OutPins.Any(p=>c.Nets[p]>=2&&s.WireOf[c.Nets[p]]==f.Source.Clk))ByCell[j]=RegionId.Clock;
            else ByCell[j]=RegionId.Plumbing;
        }
        // One row per actual receiving net and target group. Collapse only
        // verified non-inverting repeaters for the origin, retain the real
        // last driver and net for navigating the physical route.
        var pins=new List<BoundaryPin>();
        var done=new HashSet<(int,RegionId)>();
        foreach(var (j,c) in d.Chips.Index()){
            var to=ByCell[j];if(to>=RegionId.Clock)continue;
            foreach(int bit in c.M.InPins){
                int n=c.Nets[bit];if(n<2||!done.Add((n,to)))continue;
                int driver=d.Driver[n];
                if(driver<0)continue;
                int orig=s.DriverSource[n];if(orig<0)orig=driver;
                var from=ByCell[orig];if(from==to)continue;
                pins.Add(new(from,to,orig,driver,j,n));
            }
        }
        Boundaries=pins.ToArray();
        List=Enumerable.Range(0,d.Chips.Length).GroupBy(j=>ByCell[j]).OrderBy(g=>g.Key).Select(g=>{
            var (name,tint)=NameOf(g.Key);
            return new ModuleRegion(g.Key,name,tint,g.ToArray(),g.Sum(j=>d.Chips[j].M.Mos.Length),
                g.Count(j=>d.Chips[j].M.Sequential),Boundaries.Where(p=>p.To==g.Key).ToArray(),Boundaries.Where(p=>p.From==g.Key).ToArray());
        }).ToArray();
        Groups=List.ToDictionary(g=>g.Id);
    }
    public void Sample(int stage,Propagation? w=null){
        if(w!=null&&(w.Physical!=S||w.Epoch!=S.Epoch))throw new InvalidOperationException("不能套用不同拍的传播状态");
        StageMask=stage<0?31:1<<stage;
        var v=w?.Levels??S.Signals;var old=w?.Before??S.Prior;
        var d=S.Die;PrimaryChanges=0;
        foreach(int n in d.Header.Ports.Values)if(n>=2&&d.Driver[n]<0&&v[n]!=old[n])PrimaryChanges++;
        foreach(var g in List){
            int dep=0,edges=0,on=0,rep=-1,best=-1;
            foreach(int j in g.Cells){
                var c=d.Chips[j];var m=c.M;
                bool active=(StageMask&S.Stages[j])!=0;
                if(active)dep++;
                int flips=0;foreach(int p in m.OutPins){int n=c.Nets[p];if(n>=2&&v[n]!=old[n])flips++;}
                Change[j]=flips;edges+=flips;
                int count=0;if(m.Mos.Length>0){
                    var state=w?.DeviceState(c,false)??c.State(v);
                    foreach(var t in m.Mos)if(t.Conducts(state))count++;
                }
                Conducting[j]=count;on+=count;
                int score=(m.Mos.Length>0?32:0)+(active?16:0)+(flips>0?8:0)+(m.Sequential?2:0)+(count>0?1:0);
                if(score>best){rep=j;best=score;}
            }
            Stats[(int)g.Id]=new(dep,edges,on,rep);
        }
    }
    public BoundaryPin? Best(ModuleRegion g,RegionId neighbor,bool incoming,byte[] v,byte[] old){
        int best=-1;BoundaryPin? pick=null;
        foreach(var p in incoming?g.Inputs:g.Outputs){
            if((incoming?p.From:p.To)!=neighbor)continue;
            int score=((StageMask&S.Depend[p.Net])!=0?2:0)+(v[p.Net]!=old[p.Net]?1:0);
            if(score>best){best=score;pick=p;}
        }
        return pick;
    }
}
public sealed partial class Lens
{
    public void PlacementRoute(int net){
        if(net<2||net>=Die.NetRoutes.Length)return;
        foreach(int j in Die.NetRoutes[net]){
            var segment=Die.Routes[j];
            if(segment.Rect.Touches(rect))surface.Mark(segment.Rect,0xFFE188,255,8);
        }
    }
    public void RegionImage(ModuleAtlas a,RegionId? selected,TraceView? measure){
        if(a.S.Die!=Die)throw new InvalidDataException("版图归属错误");
        Base.CopyTo(Active,0);
        for(int j=0;j<Active.Length;j++)Active[j]=((Active[j]>>2)&0x3F3F3F)+0x071018;
        foreach(var g in a.List){
            if(selected!=null&&selected!=g.Id)continue;
            foreach(int j in g.Cells){
                var c=Die.Chips[j];if(!c.Bounds.Touches(rect))continue;
                bool visible=measure switch{
                    TraceView.Toggle=>a.Change[j]>0,TraceView.Dependency=>(a.S.Stages[j]&a.StageMask)!=0,
                    TraceView.Conducting=>a.Conducting[j]>0,_=>true
                };
                if(!visible)continue;
                surface.Mark(c.Bounds,g.Rgb,selected==null?175:230,selected==null?1:2);
            }
        }
    }
}

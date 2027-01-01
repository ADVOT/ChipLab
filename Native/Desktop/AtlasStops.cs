namespace ChipLab.Desktop;

public sealed partial class Shell
{
    enum MapStopKind{Change,Rise,Fall,Commit,Miss,Stall,Flush}
    sealed class MapStop(MapStopKind kind,int[] bus,int reg,string title){
        public readonly MapStopKind Kind=kind;
        public readonly int[] Bus=bus;
        public readonly int Reg=reg;
        public readonly string Title=title;
        public uint Prior;
        public int Hits;
        public string Last="";
        public uint Sample(Fabric f)=>Bus.Length==0?0:Fabric.Read(Bus,f.Values);
    }
    sealed class MapStopSet{
        public readonly List<MapStop> Items=[];
        public Tick? Last;
        public bool High;
        public void Align(Computer c){
            Last=c.History.LastOrDefault();High=c.F.High;
            foreach(var stop in Items)stop.Prior=stop.Sample(c.F);
        }
    }
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Computer,MapStopSet> mapStops=new();
    MapStopSet ChartWatch=>mapStops.GetValue(C,_=>new());
    bool ChartHasStop=>mapStops.TryGetValue(C,out var set)&&set.Items.Count>0;
    void ChartAlign(){
        // Seeking or undoing is inspection. A new baseline prevents an artificial event on resume.
        if(ChartHasStop)ChartWatch.Align(C);
    }
    bool ChartCheckStop(){
        if(!ChartHasStop)return false;
        var set=ChartWatch;var edge=C.History.LastOrDefault();
        bool rising=edge!=null&&!ReferenceEquals(edge,set.Last);
        if(!rising&&set.High==F.High)return false;
        string? first=null;int count=0;
        foreach(var stop in set.Items){
            uint now=stop.Sample(F);
            bool hit=stop.Kind switch{
                MapStopKind.Change=>stop.Prior!=now,
                MapStopKind.Rise=>stop.Prior==0&&now==1,
                MapStopKind.Fall=>stop.Prior==1&&now==0,
                MapStopKind.Commit=>rising&&edge!.Committed&&edge.WriteReg==stop.Reg,
                MapStopKind.Miss=>rising&&edge!.HasMemory&&!edge.Hit,
                MapStopKind.Stall=>rising&&edge!.Stalled,
                MapStopKind.Flush=>rising&&edge!.Flushed,
                _=>false
            };
            if(!hit)continue;
            var text=stop.Bus.Length!=0?CircuitBook.Format(stop.Prior,stop.Bus.Length)+" → "+CircuitBook.Format(now,stop.Bus.Length):
                stop.Kind==MapStopKind.Commit?Hex(edge!.WriteData):
                stop.Kind==MapStopKind.Miss?Hex(edge!.Mem.Address):"已触发";
            stop.Last="C"+F.ClockCount+"   "+text;stop.Hits++;count++;
            first??=stop.Title+"    "+stop.Last;
        }
        set.Align(C);
        if(first==null)return false;
        Stop();Notify("电路断点   "+first+(count>1?$"    共 {count} 项同时满足":""));return true;
    }
    IEnumerable<ChartLine> ChartStops(AtlasState s){
        var page=s.Here;var mark=ChartSelection(page);
        var set=ChartWatch;
        ChartLine Make(MapStopKind kind,int[] wires,int reg,string title,string explain,string key){
            var prior=set.Items.FirstOrDefault(x=>x.Kind==kind&&x.Reg==reg&&x.Bus.AsSpan().SequenceEqual(wires));
            void Toggle(){
                if(prior==null)set.Items.Add(new(kind,wires,reg,title));else set.Items.Remove(prior);
                set.Align(C);scene.InvalidateVisual();
            }
            return new((prior==null?"＋  ":"✓   ")+title,prior?.Hits>0?prior.Last:explain,prior==null?Bright:MapWrite,Toggle,
                explain+"\n只检查向前执行的数字采样。回退、定位和视图缩放不会触发。",key);
        }
        if(ChartAtCell(page)){
            var m=quadOpen?quad!.Inside:Glass!;
            if(m.Mos>=0&&m.Cell==page.Place){
                var watch=new ChipLab.Silicon.DeviceWatch(page.Place,m.Mos,ChipLab.Silicon.WatchCondition.Gate);
                yield return new((Glass!.Watches.Contains(watch)?"✓   ":"＋  ")+watch.Describe(m.D),"按实际栅极电平暂停",MapWrite,QuickWatch,Key:"watch-mos");
                yield return new("四端条件断点","选择 G、D、S 或 B，或注入故障",MapControl,()=>DeviceLab(),Key:"device-lab");
            }
        }
        int[] bits=page.Bus??(mark==null?[]:ChartWord(mark,page.Row));
        if(bits.Length is >0 and <=32){
            string label=(ChartAtCell(page)?"教学 ":"")+Book[page.Block].Name(bits);
            if(string.IsNullOrEmpty(label))label="N"+bits[0];
            string explain=bits.Length+" bit   ·   当前 "+CircuitBook.Format(F.Word(bits),bits.Length);
            yield return Make(MapStopKind.Change,bits,-1,label+"  变化",explain,"change");
            if(bits.Length==1){
                yield return Make(MapStopKind.Rise,bits,-1,label+"  0 → 1",explain,"rise");
                yield return Make(MapStopKind.Fall,bits,-1,label+"  1 → 0",explain,"fall");
            }
        }else yield return new("先选导线或输出端","可在电路图上直接点击总线",Sub);
        int r=ChartRegister(s);
        if(!C.Isolated&&r is >0 and <32)
            yield return Make(MapStopKind.Commit,[],r,Asm.R(r)+"  提交写回","写回相同值也暂停","commit");
        if(C.Isolated||C.Linked)yield return Make(MapStopKind.Miss,[],-1,"Cache 缺失","有请求且本拍未命中","miss");
        if(C.Piped){
            yield return Make(MapStopKind.Stall,[],-1,"流水暂停","检测到保持条件","stall");
            yield return Make(MapStopKind.Flush,[],-1,"流水冲刷","上升沿采样冲刷控制","flush");
        }
        yield return new("已设置   "+set.Items.Count+"   ·   仅本机型","点击下方断点可逐个移除",MapWrite);
        foreach(var item in set.Items)yield return new("−  "+item.Title,item.Hits==0?"未触发":item.Hits+" 次   "+item.Last,MapPick,
            ()=>{set.Items.Remove(item);scene.InvalidateVisual();},item.Title+"   "+item.Last+"\n点击移除","remove-"+set.Items.IndexOf(item));
        yield return new("数字采样断点","按执行步长采样，不捕捉毛刺",Sub);
    }
}

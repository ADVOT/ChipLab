using ChipLab.Silicon;
using static ChipLab.Desktop.CircuitBook;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // The human-selected endpoint and the representative physical gate are
    // deliberately separate. A port might be driven from a different block.
    sealed record DrawingPick(string Key,string Label,Part Part,int[]? Bus);
    static bool PathTerminal(string key)=>key is "rhs" or "address" or "store" or "enable" or "writeback";
    bool ActivePath(QuadSet q,string key,Part part,int[] bus,int current){
        if(q.Choice!=null)return q.Choice.Key==key;
        if(AutoTarget is {} focus){
            if(focus.Sampled)return focus.Role==TargetRole.Register&&key=="rf";
            if(focus.Memory)return key=="address"||key==(focus.Role==TargetRole.Store?"store":"return");
            if(focus.Role==TargetRole.Register)return key is "writeback" or "rf";
            if(focus.Role==TargetRole.Quiet)return false;
        }
        var page=atlasView?.Here;
        if(!following&&page is {Kind:ChartKind.Sheet,Mark:{} marked}&&!IsSystemPart(marked)&&AtLevel(marked,F.Cpu) is {} owner){
            // A specific input at its sink takes precedence over its driver.
            // A tapped lane keeps the original bundle as its port identity.
            int[]? route=marked==owner?page.Bundle??page.Bus:null;
            bool Port(int[] pins)=>route!=null&&SameBus(route,pins);
            string? symbol=owner.Name switch{
                "GRF-32"=>Port(owner.Port("WD"))?"writeback":Port(F.Cpu.Signal("RegWrite"))?"enable":"rf",
                "ALU"=>Port(owner.Port(2))?"rhs":"alu",
                "DM"=>Port(owner.Port("WD"))?"store":"address",
                "IM"=>"im","PC"=>"pc","EXT"=>"ext","Controller"=>"ctrl",
                "Tunnel"=>owner.Label switch{"E_OpB"=>"rhs","RegData"=>"writeback","RegWrite"=>"enable",_=>null},
                "Multiplexer" when SameBus(owner.Pins[^1],F.Cpu.Sub("ALU").Port(2))=>"rhs",
                "Multiplexer" when SameBus(owner.Port(2),F.Cpu.Signal(C.Piped?"M_Load":"MemtoReg"))=>"return",
                "Multiplexer" when !C.Piped&&SameBus(owner.Port(2),F.Cpu.Signal("PCtoReg"))=>"link",
                _=>null
            };
            if(symbol!=null)return key==symbol;
        }
        if(PathTerminal(key)){
            if(key=="address")return current>=part.First&&current<part.End;
            return false;
        }
        return current>=part.First&&current<part.End||!following&&page?.Mark==part&&current<0;
    }
    void UnmappedPick(QuadSet q,DrawingPick request){
        following=q.Main.AutoPick=false;q.ActivePad=0;q.Main.Select(-1);
        unit=mos=-1;selected=request.Part;wire=request.Bus;
        q.RequestPick=true;q.Choice=request;
        Sync();SetToolbar();Notify(request.Label+" · 当前设计没有可确认的对应实例");
    }
    static Part? AtLevel(Part? p,Block level){
        while(p!=null&&p.Parent!=level)p=p.Parent.Owner;
        return p;
    }
    void ClearDrawing(AtlasState s,int j,string reason){
        if(s.Here.Kind!=ChartKind.Sheet)s.Path.RemoveRange(1,s.Path.Count-1);
        s.Here.MarkPart(null);s.Here.Place=j;s.TraceWire=-1;
        s.NoSymbol=true;s.Elsewhere=null;s.Note=reason;
    }
    // Resolve before drawing. A thumbnail, an animated transition and a full
    // interactive view must all read the exact same committed selection.
    void SyncDrawing(QuadSet q){
        var m=q.Inside;int j=m.Cell;
        bool clicked=q.RequestPick,auto=following&&(!q.WasFollowing||q.LinkedCell!=j||q.LinkedNet!=m.Net||q.LinkedTarget!=AutoTarget);
        q.LinkedTarget=AutoTarget;q.LinkedNet=m.Net;
        q.WasFollowing=following;q.LinkedCell=j;q.RequestPick=false;
        if(following)q.Choice=null;
        var s=Atlas;
        if(!s.KeepCell&&(clicked||auto)&&q.Choice==null){
            if(auto&&AutoTarget is {Memory:true}&&ChartIntegrated)s=ChartDomain(false);
            else s=ChartDomainFor(s,q);
        }
        if(s.State!=m.S){s.Sources=null;s.State=m.S;}
        if(m.Wave!=null)s.Sources=q.Source??=new(m.S);
        q.Block=s.Here.Block;
        if(s.KeepCell){s.LastCell=j;return;}
        if(s.ModuleOpen&&!clicked){s.LastCell=j;return;}
        bool direct=clicked&&PrimaryPipe&&s.Root==F.Cpu&&q.Choice is {Part.Parent:var parent}&&parent==F.Cpu;
        if(direct){
            var prev=s.Here;
            if(prev.Mark!=q.Choice!.Part||prev.Lane!=-1||!(prev.Bus==q.Choice.Bus||SameBus(prev.Bus,q.Choice.Bus)))
                ChartHistory(s);
            if(s.Path.Count>1)s.Path.RemoveRange(1,s.Path.Count-1);
        }
        if(clicked){s.ModuleOpen=false;s.Offered=true;}
        if(!clicked&&!auto&&(following||j<0||j==s.LastCell))return;
        s.LastCell=j;s.Elsewhere=null;s.NoSymbol=false;
        s.Started=0;s.Departing=null;s.Hot.Clear();s.Note="";s.TraceWire=-1;
        if(clicked)s.Close();
        var index=ChartIndex();int gate=index?.Teacher(j)??-1;
        var exact=gate<0?null:F.Owner(gate);
        var target=q.Choice?.Part??exact;
        var h=s.Here;
        if(auto&&!clicked&&AutoTarget is {Role:TargetRole.Quiet} idle){
            ClearDrawing(s,j,idle.Text);
        }else if(auto&&!clicked&&AutoTarget is {Memory:true} io&&s.Root==F.Cpu&&h.Kind==ChartKind.Sheet){
            var socket=F.Cpu.Sub("DM");
            if(h.Block==F.Cpu){
                // The Logisim DM interface is an adapter in linked mode.
                // A physical data pin must not be labelled as a private RAM bit.
                int[]? bundle=followPort==InterfaceView.Address?socket.Port("Addr"):
                    followPort==InterfaceView.Enable?io.Role==TargetRole.Store?socket.Port("WE"):null:
                    socket.Port(io.Role==TargetRole.Store?"WD":"Data");
                int terminal=bundle==null?-1:Array.FindIndex(socket.Pins,b=>SameBus(b,bundle));
                h.MarkPart(socket,bundle,terminal);h.Place=j;h.Gate=-1;
                if(bundle!=null&&io.Lane<bundle.Length&&followPort!=InterfaceView.Enable){
                    ChartTapThread(h,bundle,bundle[io.Lane],io.Lane);s.TraceWire=bundle[io.Lane];
                }
            }else{h.MarkPart(null);s.Elsewhere=socket;}
            s.ByHand=false;
            s.Note=io.Text+(io.Boundary?" · 片外 Cache 接口":C.Linked?" · 同片 Cache":" · 原 DM");
        }else if(auto&&!clicked&&IsSystemPart(exact)&&h.Kind==ChartKind.Sheet&&s.Root==F.Source.Cpu){
            // Following an exception may choose a TLB/CP0 gate. Keep the user's
            // CPU viewport and offer the extension explicitly instead of diving in.
            h.MarkPart(null);h.Place=j;h.ExtensionGate=gate;s.NoSymbol=true;
            s.Note=exact!.Name+" 位于扩展图 · 点「定位」查看";
        }else if(target!=null&&!IsSystemPart(target)&&InCache(target)==(s.Root==F.Cache)&&
           Book[target.Parent].Titles.ContainsKey(target)&&
           (q.Choice!=null||h.Kind==ChartKind.Sheet&&(auto||!ChartIntegrated||ChartMemory(target)==null))){
            if(h.Kind!=ChartKind.Sheet){
                int layer=s.Path.FindLastIndex(x=>x.Kind==ChartKind.Sheet&&AtLevel(target,x.Block)!=null);
                if(layer<0)layer=0;
                s.Path.RemoveRange(layer+1,s.Path.Count-layer-1);h=s.Here;
            }
            var shown=AtLevel(target,h.Block);
            // Inside ALU show the real adder/gate when it can be proven.
            if(shown==null&&exact!=null&&gate>=target.First&&gate<target.End)shown=AtLevel(exact,h.Block);
            if(shown==null){
                h.MarkPart(null);s.Elsewhere=target;h.Place=j;
                s.Note=Book[target.Parent].Title(target)+" 在当前子图外 · 点「定位」查看";
            }else{
                int[]? endpoint=target==shown?q.Choice?.Bus:null;
                int pin=endpoint==null?-1:Array.FindIndex(shown.Pins,x=>SameBus(x,endpoint));
                h.MarkPart(shown,endpoint,pin);h.Place=j;h.Gate=gate;
                if(direct){
                    h.Pivot=null;h.Aim=null;
                    h.FrameOnce=SignalFrame(shown,endpoint);
                }
                s.ByHand=!following;
                if(q.Choice is {} choice){
                    s.Note=choice.Label+" · "+(j<0?"没有映射实例":choice.Bus!=null?
                        $"端口 {choice.Bus.Length} bit · 选取已连接的驱动或接收端 {m.Chip!.Name}":
                        $"模块范围 · 当前代表 {m.Chip!.Name} · "+index!.Mapping(gate,j));
                }else if(gate>=0&&shown==exact){
                    if(!ChartReverseWord(h,shown,j,gate,F.Units[gate].Y)&&m.Net>=2&&index!.OriginalOf(m.Net) is int n&&n>=0)h.Bus=[n];
                    s.TraceWire=h.Bus is [var bit]?bit:-1;
                    s.Note=index!.Mapping(gate,j);
                }else if(gate>=0)s.Note=Book[shown.Parent].Title(shown)+" · "+exact!.Name+" · "+index!.Mapping(gate,j);
            }
        }else if(j<0||index==null){
            ClearDrawing(s,j,"未找到可确认的原图器件");
        }else if(gate<0&&index.ProgramWire(j)<0&&!(h.Kind==ChartKind.Cell&&h.Place==j)){
            ClearDrawing(s,j,"物理辅助单元 · 无独立原图符号");
        }else ChartFromPhysical(s,q);
        s.LastCell=j;q.Block=s.Here.Block;
    }
    // Compute the target from the imported sheet, including bends and
    // fan-out. The named tunnel may be far from the actual driver.
    Rect SignalFrame(Part part,int[]? bits){
        var area=BoundsOf(part.Shape().Box);
        if(bits is {Length:>0}){
            foreach(var wire in Book[part.Parent].Wires){
                if(!SameBus(wire.Bits,bits))continue;
                var xy=wire.Segment.Ends;
                area.Union(new Point(xy[0],xy[1]));
                area.Union(new Point(xy[2],xy[3]));
            }
            foreach(var p in part.Parent.Parts)
                if((p.Child!=null||p.Name=="Register")&&p.Pins.Any(b=>SameBus(b,bits)))
                    area.Union(BoundsOf(p.Shape().Box));
        }
        return ChartPad(area,Math.Max(66,area.Width*.019),Math.Max(65,area.Height*.038));
    }
    void ChartLocate(AtlasState s){
        if(s.Elsewhere is {} dest){
            var chain=s.Path.FindLastIndex(p=>p.Kind==ChartKind.Sheet&&AtLevel(dest,p.Block)!=null);
            int here=Math.Max(0,chain);s.Path.RemoveRange(here+1,s.Path.Count-here-1);
            s.Elsewhere=null;
            if(quad is {} q){q.RequestPick=true;SyncDrawing(q);}
        }
        if(ChartSelection(s.Here) is {} part)s.Here.Pivot=ChartCenter(BoundsOf(part.Shape().Box));
        scene.InvalidateVisual();
    }
    void ChartLocator(Ink i,AtlasState s,View2D view,bool real,bool paper){
        if(s.Here.Kind!=ChartKind.Sheet)return;
        if(s.NoSymbol){
            int gate=s.Here.ExtensionGate;
            if(gate>=0&&C.Extended&&view.Area.Width>=113){
                var label=new Rect(view.Area.Left+6,view.Area.Top+6,Math.Min(167,view.Area.Width-12),24);
                var ink=MapChosen(paper);
                i.Rect(label.X,label.Y,label.Width,label.Height,paper?"#FFFEF5":Bg,3,ink);
                i.T("↗ "+F.Owner(gate).Name+" · 扩展图定位",label.X+6,label.Y+3,11.4,ink,true,0,label.Width-10);
                if(real)i.Target(label,"map-locate",()=>ChartSystemFocus(s,gate),s.Note);
            }
            return;
        }
        var p=s.Elsewhere??ChartSelection(s.Here);
        if(p==null)return;
        Rect a=view.Area;var b=Rect.Transform(BoundsOf(p.Shape().Box),view.Transform);
        if(s.Elsewhere==null&&b.IntersectsWith(a))return;
        var mid=ChartCenter(a);Vector d=ChartCenter(b)-mid;
        if(s.Elsewhere!=null)d=new(-1,0);
        if(d.Length<.1)return;
        double width=Math.Min(112,a.Width*.65);
        var pt=mid+d*Math.Min((a.Width-width-8)*.5/Math.Max(.1,Math.Abs(d.X)),(a.Height-33)*.5/Math.Max(.1,Math.Abs(d.Y)));
        var r=new Rect(pt.X-width*.5,pt.Y-12,width,24);var fg=MapChosen(paper);
        string arrow=Math.Abs(d.X)>Math.Abs(d.Y)?d.X>0?"→":"←":d.Y>0?"↓":"↑";
        i.Rect(r.X,r.Y,r.Width,r.Height,paper?"#FFFEF5":Bg,3,fg);
        i.T(arrow+" "+Book[p.Parent].Title(p)+" · 定位",pt.X,r.Top+3,11.5,fg,true,0,width-4,.5);
        if(real)i.Target(r,"map-locate",()=>ChartLocate(s),"定位选中的原图符号，保持当前倍率");
    }
}

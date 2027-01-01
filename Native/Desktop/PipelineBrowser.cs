using ChipLab.Silicon;
using System.IO;
using System.Windows.Media;
using static ChipLab.Desktop.CircuitBook;
using MapPage=ChipLab.Desktop.PipelineProjection.Page;
using MapDevice=ChipLab.Desktop.PipelineProjection.Device;
using MapWire=ChipLab.Desktop.PipelineProjection.Wire;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // The alternate drawing has its own camera stack, never its own CPU.
    // Toggling it preserves the previous bit/terminal and the user's framing.
    sealed class ModuleFrame(MapPage page)
    {
        public readonly MapPage Page=page;
        public readonly View2D View=new();
        public MapDevice? Pick,ToFrame;
        public int[] Nodes=[];
        public string Tag="",Placement="";
        public int Lane,Origin=-1;
        public string Name=>Page.Layout.Name;
        public void PickBus(int[] nodes,string tag,MapDevice? owner=null) {
            Pick=owner;Nodes=nodes;Lane=0;Origin=-1;Tag=tag;Placement="";
        }
    }
    // "明线图" returns to the previous viewing context. "定位原图" takes
    // the newly chosen lane to its original source instead. Keep a probe
    // bookmark only; the clock and all signal values stay live in both paths.
    sealed record ModuleReturn(bool Follow,int Cell,int Mos,int Net,int Node,
        DrawingPick? Choice,string Note,bool NoSymbol,Part? Elsewhere);
    sealed class ModuleBrowser(PipelineProjection project)
    {
        public readonly PipelineProjection Data=project;
        public readonly List<ModuleFrame> Path=[new(project.Root)];
        public ModuleFrame Current=>Path[^1];
        public readonly Dictionary<string,ModuleFrame> Saved=[];
        public Dictionary<int,int>? SystemGates;
        public ModuleReturn? Bookmark;
        public void Push(MapPage page) {
            if(!Saved.TryGetValue(page.Layout.Name,out var frame))Saved[page.Layout.Name]=frame=new(page);
            Path.Add(frame);
        }
    }
    static string ModuleTitle(string name)=>name switch{
        "FiveStage"=>"五级流水线","Pipeline"=>"基础核","Pipeline-SoC"=>"系统核","Program64" or "IM"=>"指令存储器",
        "Fetch"=>"取指","IF_ID"=>"IF / ID","Decode"=>"译码","RegisterFile"=>"寄存器堆",
        "Interlock"=>"暂停检测","Redirect"=>"分支判定","ID_EX"=>"ID / EX","Forward"=>"前递",
        "Execute"=>"执行","EX_MEM"=>"EX / MEM","Memory"=>"访存","MEM_WB"=>"MEM / WB",
        "Writeback"=>"写回","PrivDecode"=>"特权译码","DTLB"=>"地址转换","Exceptions"=>"同步异常",
        "DataBus"=>"数据总线","Interrupts"=>"中断裁决","CP0"=>"CP0","Retirement"=>"提交控制",
        "Cache"=>"Cache","CP0View"=>"状态与原因","Multiplexer"=>"选择器","Register"=>"寄存器",
        "Comparator"=>"比较器","Adder"=>"加法器","Splitter"=>"分线器","Pin"=>"端口","Clock"=>"时钟",
        "ROM"=>"查找表","AND Gate"=>"与门","OR Gate"=>"或门","XOR Gate"=>"异或门","NOT Gate"=>"非门",
        "GRF-32"=>"寄存器堆","DM"=>"数据存储器","Controller"=>"控制器","EXT"=>"立即数扩展",
        _=>name
    };
    static string ModuleHelp(string key)=>key switch{
        "Fetch"=>"PC 顺序加 4，暂停时保持，重定向优先。",
        "IF_ID"=>"保存取到的 PC、指令与有效位。暂停时保持。",
        "Decode"=>"拆出寄存器号、立即数和控制位，选择写回地址。",
        "RegisterFile"=>"双读单写。同拍写入时可旁路到译码级。",
        "Interlock"=>"检查源、目的寄存器与数据可用时刻，生成 Stall。",
        "Redirect"=>"比较前递后的操作数，计算跳转地址并冲刷错路。",
        "ID_EX"=>"锁存操作数与控制。暂停时向执行级插入气泡。",
        "Forward"=>"两路分别选择原值、WB 或 MEM。MEM 优先。",
        "Execute"=>"选择寄存器或立即数，计算 ALU 结果与链接地址。",
        "EX_MEM"=>"把结果、存数数据与控制传到访存级。",
        "Memory"=>"选择存数旁路，以及读回值或执行结果。",
        "MEM_WB"=>"把有效位、写回地址和数据送入写回级。",
        "Writeback"=>"只有有效且允许写入的指令才请求写回。",
        "PrivDecode"=>"识别特权操作与溢出，生成 CP0 读写选择。",
        "DTLB"=>"查询虚拟页和访问权限，产生物理页与故障信号。",
        "DataBus"=>"只有请求被接受时才访问 Cache。等待时保持流水线。",
        "Exceptions"=>"仲裁同步故障，给出异常码并阻断错误访存。",
        "Interrupts"=>"锁存请求并按屏蔽位、优先级和提交边界裁决。",
        "CP0"=>"记录 EPC、状态和异常码，支持软件读写与返回。",
        "Retirement"=>"选择下一 PC 和 WB 数据，清除被取消的有效位。",
        "Program64"=>"PC[31] 选择程序页，PC[6:2] 指定页内字地址。",
        "Cache"=>"四路组相联，LRU 替换。OutData 接回流水线。",
        "FiveStage"=>"五级基础数据通路，接受系统核的保持、清空与写许可。",
        _=>""
    };
    bool CanShowModules(AtlasState s)=>C.Piped&&s.Root==F.Source.Cpu;
    void ShowModules(AtlasState s,bool reset=false){
        if(!CanShowModules(s))return;
        s.Offered=true;s.ModuleOpen=true;s.Hot.Clear();s.Close();
        s.Started=0;s.Departing=null;
        if(reset&&s.Browser!=null)s.Browser.Path.RemoveRange(1,s.Browser.Path.Count-1);
        if(quadOpen)quadActive=3;
        if(s.Browser is {} b){
            b.Bookmark=null;
            if(b.Current.Pick!=null||b.Current.Nodes.Length>0)ModuleProbe(s,b);
        }
        scene.InvalidateVisual();
    }
    void RestoreProbe(AtlasState s,ModuleBrowser b){
        if(b.Bookmark is not {} old)return;
        b.Bookmark=null;
        if(old.Follow){
            following=true;
            if(Glass is {} m)m.AutoPick=true;
            if(quad is {} q)q.WasFollowing=false;
            SetToolbar();Sync();
            return;
        }
        if(old.Cell>=0){
            ChartBind(s,old.Cell,old.Mos,old.Net,old.Node);
            if(quad is {} q)q.Choice=old.Choice;
        }else ChartUnplaced(s,s.Here.Mark,s.Here.Gate,s.Here.Bus);
        s.Note=old.Note;s.NoSymbol=old.NoSymbol;s.Elsewhere=old.Elsewhere;
        if(!quadOpen){selected=s.Here.Mark;wire=s.Here.Bus;}
    }
    void ExitModules(AtlasState s,bool restore=true){
        s.ModuleOpen=false;s.Hot.Clear();s.Close();s.Mini=Rect.Empty;
        if(s.Browser is {} b){
            if(restore)RestoreProbe(s,b);
            b.Bookmark=null;
        }
        s.Started=0;s.Departing=null;
        scene.InvalidateVisual();
    }
    void ModuleUp(AtlasState s,int step=-1){
        if(s.Browser is not {} b){ExitModules(s);return;}
        int k=step<0?b.Path.Count-2:step;
        if(k<0){ExitModules(s);return;}
        if(k<b.Path.Count-1){
            b.Path.RemoveRange(k+1,b.Path.Count-1-k);
            if(b.Current.Pick!=null||b.Current.Nodes.Length>0)ModuleProbe(s,b);
        }
        else b.Current.View.Reset();
        s.Hot.Clear();scene.InvalidateVisual();
    }
    void ModuleFit(AtlasState s){
        if(!s.ModuleOpen){ChartHome(s);return;}
        s.Browser?.Current.View.Reset();scene.InvalidateVisual();
    }
    void ModuleWheel(AtlasState s,Point point,double delta){
        if(s.Browser is not {} b)return;
        var v=b.Current.View;
        if(!s.Field.Contains(point))point=ChartCenter(s.Field);
        if(delta<0&&b.Path.Count>1&&v.Zoom*Math.Pow(1.223,delta)<.79){ModuleUp(s);return;}
        if(delta>0){
            Point local=v.Inverse.Transform(point);
            var hit=s.Hot.Where(h=>h.Box.Contains(local)).OrderByDescending(h=>h.Rank).FirstOrDefault();
            if(hit!=null){
                var rect=Rect.Transform(hit.Box,v.Transform);
                if(v.Zoom>=1.65&&Math.Max(rect.Width/v.Area.Width,rect.Height/v.Area.Height)>.245||v.Zoom>=7){
                    hit.Enter();return;
                }
            }
        }
        v.Wheel(point,delta);ClampCamera(v);v.Recalc();scene.InvalidateVisual();
    }
    void ModuleExpand(AtlasState s,ModuleBrowser b,MapDevice part){
        string name=part.Shape.Name;
        if(b.Data.Pages.TryGetValue(name,out var page)){
            b.Push(page);s.Hot.Clear();
            if(b.Current.Pick!=null||b.Current.Nodes.Length>0)ModuleProbe(s,b);
            scene.InvalidateVisual();return;
        }
        if(part.Shape.Sub){
            var block=b.Current.Name=="Cache"?F.Cache:F.Cpu;
            var options=block.Parts.Where(x=>x.Child?.Name==name).ToArray();
            var original=options.Length==1?options[0]:options.SingleOrDefault(x=>x.Symbol.Key==part.Id);
            if(original!=null){
                ExitModules(s,false);ChartPoint(s,original,focus:false);ChartExpand(Atlas,original);return;
            }
        }
        ModuleSelect(s,b,part.Result,part.Tag,part);
        ModuleTrace(s,b);
    }
    int ModuleGate(ModuleBrowser b){
        var cur=b.Current;
        if(cur.Origin>=0&&cur.Pick is {} p&&cur.Origin<p.SourceIds.Length){
            // U numbers in the pipex export are compact; the simulator's
            // index includes RAM. Resolve through the verified extension sheet.
            b.SystemGates??=SystemMap.Gate.ToDictionary(pair=>pair.Value[4],pair=>pair.Key);
            return b.SystemGates.GetValueOrDefault(p.SourceIds[cur.Origin],-1);
        }
        return cur.Nodes.Length==0?-1:F.Drivers[cur.Nodes[cur.Lane]];
    }
    void ModuleSelect(AtlasState s,ModuleBrowser b,int[] bits,string tag,MapDevice? owner=null){
        var cur=b.Current;
        cur.PickBus(bits,tag,owner);
        if(bits.Length>0){
            int lane=Array.FindIndex(bits,n=>(Flow.ForBus([n])&ChartMask(s))!=0);
            if(lane>=0)cur.Lane=lane;
        }
        ModuleProbe(s,b);
        EnterForwardMux(s,cur);
    }
    void ModuleProbe(AtlasState s,ModuleBrowser b){
        var cur=b.Current;int gate=ModuleGate(b);
        if(b.Bookmark==null&&Glass is {} m)
            b.Bookmark=new(following,m.Cell,m.Mos,m.Net,m.Node,quad?.Choice,s.Note,s.NoSymbol,s.Elsewhere);
        cur.Placement="";
        if(gate>=0&&ChartIndex() is {} join&&join.Main(gate) is int j&&j>=0){
            following=false;
            ChartBind(s,j,net:join.Driven.Net(F.Units[gate].Y));
        }else{
            ChartUnplaced(s,gate>=0?F.Owner(gate):null,gate,cur.Nodes);
            cur.Placement=gate<0?"此端点无独立驱动门":"没有独立的版图实例";
        }
        scene.InvalidateVisual();
    }
    void ModuleTrace(AtlasState s,ModuleBrowser b){
        var cur=b.Current;
        int gate=ModuleGate(b);
        if(gate>=0&&IsSystemPart(F.Owner(gate))){
            ExitModules(s,false);ChartSystemFocus(s,gate);return;
        }
        if(cur.Nodes.Length>0){
            if(ChartEndpoint(s,cur.Nodes) is {} hit){
                ExitModules(s,false);ChartPoint(s,hit.Part,cur.Nodes,hit.Pin);
                if(cur.Nodes.Length>1)ChartLane(Atlas,cur.Lane);
                return;
            }
            if(gate>=0&&F.Owner(gate) is {} part&&part.Name!="MemoryLink"&&Book[part.Parent].Titles.ContainsKey(part)&&part.Shape().Box.Length==4){
                ExitModules(s,false);ChartPoint(s,part,[F.Units[gate].Y]);return;
            }
        }
        Notify("此处是组合或接线，没有可单独定位的源门");
    }

    readonly HashSet<Task<PipelineProjection>> waitingForModule=[];
    async Task FinishModules(Task<PipelineProjection> pending){
        try{
            await pending;
            if(!released){ClearSpreadPlanes();scene.InvalidateVisual();}
        }catch(Exception e)when(e is IOException or InvalidDataException or ArgumentException or InvalidOperationException){
            if(!released)Notify("流水线模块索引校验失败 · "+e.Message);
        }finally{waitingForModule.Remove(pending);}
    }
    string DrawModules(Ink i,AtlasState s,QuadSet? q,Rect box,bool real){
        var load=PipelineProjection.Open(F);
        if(!App.Testing&&!load.IsCompleted){
            if(waitingForModule.Add(load))_=FinishModules(load);
            i.T("正在读取流水线模块…",box.X+16,box.Y+15,13,Sub);
            return "读取模块";
        }
        if(load.IsFaulted){
            if(App.Testing)throw load.Exception!;
            s.ModuleOpen=false;s.Note=load.Exception?.GetBaseException().Message??"模块图不可用";
            scene.InvalidateVisual();return s.Note;
        }
        var b=s.Browser??=new(load.GetAwaiter().GetResult());
        var cur=b.Current;var src=cur.Page;
        bool micro=!real||box.Width<313||box.Height<165;
        bool slim=box.Width<630||box.Height<270;
        double h=micro?0:slim?28:35;
        bool rail=!micro&&box.Width>=876&&box.Height>=385;
        double side=rail?Math.Clamp(box.Width*.205,202,252):0;
        var field=new Rect(box.X,box.Y+h,box.Width-side,box.Height-2*h);
        var panel=rail?new Rect(field.Right,field.Top,side,field.Height):Rect.Empty;
        Rect strip=Rect.Empty;
        if(!micro&&PrimaryPipe&&cur.Name is "Pipeline" or "Writeback" or "Forward"){
            double height=slim?30:35;
            strip=new Rect(field.Left,field.Top,field.Width,height);
            field=new Rect(field.Left,field.Top+height,field.Width,field.Height-height);
        }
        bool paper=LightMode||!quadOpen&&originalColors;
        if(real){s.Hot.Clear();s.Field=field;s.Panel=panel;s.Mini=Rect.Empty;s.Compact=slim;}
        var room=ChartPad(field,-Math.Min(10,field.Width*.04),-Math.Min(7,field.Height*.04));
        var v=cur.View;
        if(!real){
            var old=v;v=new(){Zoom=old.Zoom,Angle=old.Angle};v.Set(src.Bounds,room);
            if(old.Area.Width>0)v.Pan=ChartCenter(room)-v.Transform.Transform(old.Inverse.Transform(ChartCenter(old.Area)));
        }else if(v.Area.Width>0&&v.Area!=room){
            var scale=Math.Sqrt(Math.Abs(v.Transform.Determinant));
            v.Set(src.Bounds,room);if(scale>0)v.Pan*=Math.Sqrt(Math.Abs(v.Transform.Determinant))/scale;
        }
        v.Set(src.Bounds,room);
        if(real&&!micro&&cur.ToFrame is {} target){
            FrameOperator(cur,target);cur.ToFrame=null;
        }
        i.Rect(box.X,box.Y,box.Width,box.Height,paper?"#F9FBFD":"#0A141E");
        bool atPort=false;
        var file=b.Data.File;
        var task=CircuitArt.Prepare(file,paper);
        if(task.IsFaulted&&!App.Testing){s.ModuleOpen=false;s.Note="模块图矢量校验失败";scene.InvalidateVisual();return s.Note;}
        if(task.IsCompletedSuccessfully||App.Testing){
            var art=task.GetAwaiter().GetResult().Pages[cur.Name];
            i.Clip(field);
            atPort=ModulePicture(i,s,b,v,art,real&&!micro,paper);
            i.Pop();
            if(rail)ModulePanel(i,s,b,panel,art,paper);
        }else{
            if(waitingForArt.Add(task))_=CompleteSheet(task);
            i.T("正在读取矢量电路…",field.X+16,field.Y+12,13,Sub);
        }
        if(!strip.IsEmpty){
            if(cur.Name=="Forward"&&!F.High)DrawForwardLinks(i,s,cur,strip);
            else DrawPipeStatus(i,strip,cur.Name=="Pipeline",atPort);
        }
        if(!micro)ModuleBars(i,s,b,box,h,slim);
        if(stackDrawing){
            var focus=cur.Pick?.Frame??src.Bounds;
            linkTo[3]=v.Transform.Transform(ChartCenter(focus));
        }
        return ModuleTitle(cur.Name)+(cur.Tag==""?"":"   /   "+cur.Tag)+(cur.Nodes.Length>0?"   "+ChartText(s,cur.Nodes):"");
    }
    static bool OpaqueTag(string tag)=>tag.Length>1&&tag[0] is 'B' or 'N'&&tag.Skip(1).All(char.IsDigit);
    static string CompactTag(MapDevice d){
        string name=d.Shape.Name;
        if(name=="Multiplexer"){
            string mux=(1<<int.Parse(d.Shape.Attr("select","1")))+":1 MUX";
            if(d.Tag.StartsWith("EN → "))return d.Tag.Split("   ·")[0];
            return d.Tag!=""&&!OpaqueTag(d.Tag)?d.Tag+"  ·  "+mux:mux;
        }
        if(name=="ROM"&&d.Tag=="Class")return "分类译码表";
        if(OpaqueTag(d.Tag))return ModuleTitle(name)+"  ·  "+d.Result.Length+" bit";
        return d.Tag!=""?d.Tag:ModuleTitle(name);
    }
    static bool IsOverview(string name)=>name is "Pipeline" or "Pipeline-SoC" or "FiveStage";
    string ModuleNet(AtlasState s,int[] nodes,string fallback=""){
        if(nodes.Length!=0&&nodes.All(n=>n==0))return "常量 0";
        if(nodes.Length!=0&&nodes.All(n=>n==1))return nodes.Length==1?"常量 1":"全 1";
        if(fallback!="")return fallback;
        if(nodes.Length==0)return "未映射";
        return Book[s.Root].Name(nodes);
    }
    string ModuleTip(AtlasState s,MapDevice part){
        string name=CompactTag(part),help=ModuleHelp(part.Shape.Name);
        if(help!="")return name+"    "+help+"    点击进入";
        var text=part.Result.Length>0?"   "+ChartText(s,part.Result):"";
        if(part.SourceIds.Length>0)text+=$"  ·  对应 {part.SourceIds.Length} 个原门";
        return name+text;
    }
    bool ModulePicture(Ink i,AtlasState s,ModuleBrowser b,View2D v,CircuitArt.Sheet art,bool hit,bool paper){
        var cur=b.Current;var src=cur.Page;var mat=v.Transform;
        var bounds=Rect.Transform(v.Area,v.Inverse);
        double z=Math.Sqrt(Math.Abs(mat.Determinant));
        bool tiny=v.Area.Width<335||v.Area.Height<161;
        bool overview=IsOverview(cur.Name);
        int mask=ChartMask(s);
        var mode=ChartMode(s);
        bool flip=MapTransient||mode==TraceView.Toggle;
        bool Live(int[] bits)=>bits.Length>0&&(flip?ChartFlips(s,bits)>0:mode==TraceView.Dependency&&(Flow.ForBus(bits)&mask)!=0);
        var local=v.Inverse.Transform(i.Pointer);
        bool hover=hit&&v.Area.Contains(i.Pointer);
        var idle=paper?"#526570":"#96B1BC";
        var selected=cur.Nodes;
        var mux=cur.Pick?.Shape.Name=="Multiplexer"?cur.Pick:null;
        var selectedInput=SelectedInput(s,mux);
        // A mux still selects an input when EX is invalid. Mark the selected
        // pin, but never promote that wire to an instruction dependency.
        bool forward=cur.Name=="Forward"&&mux!=null;
        bool used=!forward||(ExReads(mux!)&&(mask&4)!=0&&(Flow.ForBus(mux!.Result)&4)!=0);
        bool operands=forward&&PrimaryPipe&&!flip&&mode==TraceView.Dependency&&C.Scope==2&&ExReads(mux!);
        var other=operands?src.Selectors.FirstOrDefault(d=>d!=mux&&ExReads(d)):null;
        var otherInput=SelectedInput(s,other);
        bool Source(int[] x)=>used&&selectedInput!=null&&SameBus(x,selectedInput.Nodes)||
            operands&&(SameBus(x,mux!.Result)||otherInput!=null&&(SameBus(x,otherInput.Nodes)||SameBus(x,other!.Result)));
        bool mute=PrimaryPipe&&cur.Name=="Pipeline"&&!GrfEnabled&&!flip&&mode==TraceView.Dependency;
        var wb=mute?F.Cpu.Bus("RegData"):null;
        var dest=mute?F.Cpu.Bus("W_Dest"):null;
        int actual=quadOpen?quad?.Inside.Cell??-1:Glass?.Cell??-1;
        int u=actual>=0&&ChartIndex() is {} index?index.Teacher(actual):-1;
        int pin=u<0?-1:F.Units[u].Y;
        var upstream=src.Devices.Where(d=>d.Frame.IntersectsWith(bounds)).ToArray();
        var under=hover?upstream.Where(d=>d.Shape.Name!="Text"&&d.Frame.Contains(local))
                 .OrderBy(d=>d.Frame.Width*d.Frame.Height).FirstOrDefault():null;
        MapWire? near=null;
        if(hover&&under==null){
            double best=Math.Min(13,5/Math.Max(.05,z));
            foreach(var w in src.Wires){
                if(w.Nodes.Length==0)continue;
                double dist=ChartDistance(local,w.Frame);
                if(dist<best){best=dist;near=w;}
            }
        }
        i.Transform(mat);
        if(paper)i.Rect(src.Bounds.X,src.Bounds.Y,src.Bounds.Width,src.Bounds.Height,"#FFFFFF");
        i.D.PushOpacity(tiny?.47:.77);i.D.DrawDrawing(art.Lines);i.Pop();
        List<(MapWire Wire,bool Primary,bool Chosen,string Color)> tracks=[];
        foreach(var w in src.Wires){
            if(!w.Frame.IntersectsWith(bounds)||w.Nodes.Length==0)continue;
            bool chosen=w==near||selected.Length!=0&&Overlap(w.Nodes,selected);
            bool selectedPort=mode==TraceView.Dependency&&!flip&&Source(w.Nodes);
            bool quiet=mute&&(SameBus(w.Nodes,wb!)||SameBus(w.Nodes,dest!));
            bool active=selectedPort||Live(w.Nodes);
            if(quiet&&!chosen){
                // Keep the raw data visible without painting it as a register update.
                if(s.ShowValues)tracks.Add((w,false,false,paper?"#617381":"#91A4AC"));
                continue;
            }
            if(!active&&!chosen)continue;
            var role=Book[s.Root].KindOf(w.Nodes);
            if(w.Nodes.Length==1&&role==SignalKind.Data&&b.Data.SystemCore)role=SignalKind.Control;
            string color=chosen?MapChosen(paper):selectedPort?MapTone(SignalKind.Data,paper):
                  !MapTransient&&w.Nodes.Any(mapNext.Contains)?MapPending(paper):MapTone(role,paper);
            tracks.Add((w,selectedPort||(Flow.ForBus(w.Nodes)&Flow.Focus)!=0,chosen,color));
        }
        foreach(var (wire,primary,chosen,color) in tracks.OrderBy(t=>t.Chosen?2:t.Primary?1:0)){
            double stroke=Math.Max(tiny?.98:chosen?3:wire.Nodes.Length>1?2.1:1.55,(wire.Nodes.Length>1?2.6:1.42)*z);
            i.L(wire.A.X,wire.A.Y,wire.B.X,wire.B.Y,chosen||primary||flip?color:Alpha(color,.65),stroke/z);
        }
        var known=cur.Pick;
        List<Rect> avoid=[];
        foreach(var part in upstream){
            var r=part.Frame;var shape=part.Shape;
            var paperBox=Rect.Transform(r,mat);
            bool pointer=under==part,chosen=known==part||pointer;
            bool shell=shape.Sub&&overview;
            bool lit=!(mute&&shape.Name=="Writeback")&&part.Ports.Any(p=>p.Output&&Live(p.Nodes));
            bool linked=!chosen&&selected.Length>0&&part.Ports.Any(p=>p.Nodes.Length>0&&Overlap(p.Nodes,selected));
            bool point=pin>1&&part.Result.Contains(pin);
            string ink=chosen?MapChosen(paper):linked?MapTone(SignalKind.Clock,paper):MapTone(SignalKind.Data,paper);
            if(shape.Name=="Text"){
                int stage=cur.Name=="Pipeline"&&z<.52&&!tiny?
                    Array.IndexOf(Computer.Stages,shape.Attr("text").Split(' ')[0]):-1;
                if(stage>=0){
                    var step=C.Slots[stage];
                    string text=Computer.Stages[stage];
                    if(v.Area.Width>=610)text+=step.Valid&&step.InProgram?"  #"+step.Token:"  —";
                    double sz=Math.Min(12.8,Math.Max(9.5,v.Area.Width/70));
                    double w=(ChartWidth(text,sz)+12)/z,h=(sz+6)/z;
                    double x=Math.Clamp(ChartCenter(r).X-w*.5,src.Bounds.X+2/z,src.Bounds.Right-w-2/z);
                    double y=Math.Max(src.Bounds.Top,ChartCenter(r).Y-h*.5);
                    string color=paper?new[]{"#135BA3","#7838A9","#087858","#B45416","#087858"}[stage]:StageColors[stage];
                    if(stage==focusStage)i.Rect(x,y,w,h,Alpha(color,.14),3/z);
                    i.T(text,x+w*.5,y+1/z,sz/z,color,true,1,w,.5);
                    avoid.Add(Rect.Transform(new Rect(x,y,w,h),mat));
                }else if(!tiny&&(!overview||r.Height*z>=6.8))i.D.DrawDrawing(art.Parts[part.Index]);
                continue;
            }
            if(!tiny&&paperBox.Width>7)avoid.Add(paperBox);
            if(shell&&r.Width*z<142&&r.Width*z>=11){
                string label=ModuleTitle(shape.Name).Replace(" / ","/");
                if(r.Width*z<48)label=shape.Name switch{
                    "RegisterFile"=>"GRF","Interlock"=>"暂停","Redirect"=>"分支","Execute"=>"ALU",
                    "Program64" or "IM"=>"IM","IF_ID"=>"F/D","ID_EX"=>"D/E","EX_MEM"=>"E/M","MEM_WB"=>"M/W",
                    "PrivDecode"=>"译码","Retirement"=>"提交","FiveStage"=>"流水","DataBus"=>"总线",
                    "Interrupts"=>"中断","Exceptions"=>"异常","CP0View"=>"状态","DTLB"=>"TLB",_=>label};
                var edge=chosen||linked||lit||point?ink:idle;
                i.Rect(r.X,r.Y,r.Width,r.Height,paper?"#F4FBFE":"#132635",3/z,edge,(chosen||point?1.85:1.05)/z);
                if(chosen||lit||linked||point)i.Rect(r.X,r.Y,r.Width,r.Height,Alpha(edge,chosen?.18:.10),3/z);
                double fs=Math.Min(Math.Min(tiny?9.5:13.3,r.Height*z*.62),Math.Min(1.0,(r.Width*z-6)/Math.Max(6,ChartWidth(label,12)+3))*12);
                // Register labels such as MEM/WB use the fixed-width metrics
                // of ChartWidth, even when barely above the M/W abbreviation.
                if(fs>5.9)i.T(label,r.X+r.Width/2,r.Y+r.Height/2-fs*.73/z,fs/z,edge,true,
                              label.Contains('/')?1:0,r.Width-2/z,.5);
            }else{
                if(chosen||linked||point||lit&&shape.Name is not ("Pin" or "Tunnel" or "Splitter")){
                    var rr=ChartPad(r,1.4/z,1.4/z);
                    i.Rect(rr.X,rr.Y,rr.Width,rr.Height,Alpha(ink,chosen?.24:.13),2/z,
                             chosen||point||linked?ink:null,(chosen?1.6:1.1)/z);
                }
                i.D.DrawDrawing(art.Parts[part.Index]);
            }
        }
        i.Pop();
        if(!hit)return false;
        if(selectedInput!=null&&v.Area.Contains(mat.Transform(selectedInput.At))&&mux!.Frame.Height*z>22){
            var t=mat.Transform(selectedInput.At);
            i.Circle(t.X,t.Y,3.7,MapChosen(paper),paper?"#FFFFFF":Bg,1);
        }
        if(otherInput!=null&&v.Area.Contains(mat.Transform(otherInput.At))){
            var t=mat.Transform(otherInput.At);
            i.Circle(t.X,t.Y,3.1,MapTone(SignalKind.Data,paper),paper?"#FFFFFF":Bg,1);
        }
        bool atPort=!tiny&&cur.Name=="Pipeline"&&PrimaryPipe&&!F.High&&!MapTransient&&
            DrawWritePort(i,v,upstream,avoid,paper);
        if(!tiny&&s.ShowValues&&operands){
            // Label the real result contacts, including a second read of the
            // same register. Keep all values attached to the corresponding net.
            foreach(var selector in src.Selectors){
                if(selector.Tag is not ("E_FA" or "E_FB")||!ExReads(selector)||
                    selector.Ports.FirstOrDefault(p=>p.Output) is not {} port||
                    ChartValue(s,port.Nodes) is not uint value)continue;
                var p=mat.Transform(port.At);
                if(!v.Area.Contains(p))continue;
                string text=selector.Tag[^1]+"  "+BriefNumber(value);
                double w=ChartWidth(text,11.5)+15;
                var tag=ChartLabelSpace(avoid,v.Area,w,20,new(p.X+w*.5+3,p.Y-15),
                    new(p.X+w*.5+3,p.Y+15),new(p.X-w*.5-5,p.Y-17));
                if(tag.IsEmpty)continue;
                var fg=selector==mux?MapChosen(paper):MapTone(SignalKind.Data,paper);
                i.Rect(tag.X,tag.Y,w,20,ReadingFill(paper),3,Alpha(fg,.65));
                i.T(text,tag.X+w*.5,tag.Y+1,11.5,fg,true,1,w-4,.5);
            }
        }
        if(!tiny&&s.ShowValues)ModuleReadings(i,s,v,tracks,avoid,near,paper);
        // Hit regions use untransformed exact endpoints. A crossing does not
        // join two distinct nets. The closest actual segment wins.
        var list=new List<(MapWire W,double Distance)>();
        foreach(var w in src.Wires)if(w.Nodes.Length>0&&w.Frame.IntersectsWith(bounds))
            list.Add((w,ChartDistance(local,w.Frame)));
        foreach(var (w,_) in list.OrderByDescending(t=>t.Distance)){
            double r=Math.Min(8,4/z);
            string label=ModuleNet(s,w.Nodes,w.Tag);
            ChartZone(i,s,v,ChartPad(w.Frame,r,r),"module-wire-"+w.Index,
                ()=>ModuleSelect(s,b,w.Nodes,label),label+"  ·  "+w.Nodes.Length+" bit   "+ChartText(s,w.Nodes));
        }
        foreach(var d in upstream){
            if(d.Shape.Name=="Text"||d.Frame.Width*z<2||d.Frame.Height*z<2)continue;
            bool sub=d.Shape.Sub;
            Action enter=()=>ModuleExpand(s,b,d);
            Action choose=()=>ModuleSelect(s,b,d.Result,ModuleNet(s,d.Result,CompactTag(d)),d);
            ChartZone(i,s,v,d.Frame,"module-device-"+d.Index,sub?enter:choose,
                      ModuleTip(s,d),sub?enter:null,3);
            if((!sub&&d.Shape.Name is not ("Multiplexer" or "Comparator" or "Adder" or "ROM" or "Register"))||z<.83)continue;
            foreach(var (slot,p) in d.Ports.Index()){
                if(p.Nodes.Length==0)continue;
                double r=Math.Min(7,5.6/z);
                var box=new Rect(p.At.X-r,p.At.Y-r,r*2,r*2);
                var name=ModuleNet(s,p.Nodes,p.Label);
                ChartZone(i,s,v,box,"module-pin-"+d.Index+"-"+slot,()=>ModuleSelect(s,b,p.Nodes,name),
                          name+"   ·   "+p.Nodes.Length+" bit    "+ChartText(s,p.Nodes));
            }
        }
        return atPort;
    }

    void ModuleReadings(Ink i,AtlasState s,View2D v,List<(MapWire Wire,bool Primary,bool Chosen,string Color)> tracks,
                        List<Rect> avoid,MapWire? hover,bool paper){
        int budget=v.Area.Width>820?6:3;
        var shown=new HashSet<string>();
        double z=Math.Sqrt(Math.Abs(v.Transform.Determinant));
        foreach(var t in tracks.OrderByDescending(t=>t.Wire==hover?3:t.Chosen?2:t.Primary?1:0)
                    .ThenByDescending(t=>t.Wire.Frame.Width+t.Wire.Frame.Height)){
            var w=t.Wire;
            if(!t.Chosen&&(w.Frame.Width+w.Frame.Height)*z<95)continue;
            string key=ModuleNet(s,w.Nodes,w.Tag);
            if(shown.Contains(key)||!t.Chosen&&key.StartsWith("N")&&key.Skip(1).All(char.IsDigit))continue;
            string label=key+"  "+ChartText(s,w.Nodes);
            var a=v.Transform.Transform(w.A);var b=v.Transform.Transform(w.B);
            var m=ChartCenter(new Rect(a,b));
            double width=ChartWidth(label,11.5)+18;
            var tag=ChartLabelSpace(avoid,v.Area,width,19,new Point(m.X,m.Y-14),new Point(m.X,m.Y+14),
                                    new Point(m.X+width*.5+6,m.Y),new Point(m.X-width*.5-6,m.Y));
            if(tag.IsEmpty)continue;
            i.Rect(tag.X,tag.Y,tag.Width,tag.Height,paper?"#F0F8FA":"#0B1B25",3,Alpha(t.Color,.47));
            i.T(label,tag.X+6,tag.Y+1,11.4,t.Color,true,1,tag.Width-10);
            shown.Add(key);
            if(--budget==0)break;
        }
    }
    void ModuleBars(Ink i,AtlasState s,ModuleBrowser b,Rect box,double height,bool slim){
        var cur=b.Current;double bottom=box.Bottom-height;
        i.Rect(box.X,box.Y,box.Width,height,"#101E2B");i.L(box.Left,box.Top+height,box.Right,box.Top+height,Line2);
        i.Rect(box.X,bottom,box.Width,height,"#101F2B");i.L(box.X,bottom,box.Right,bottom,Line2);
        double x=box.Left+5,right=box.Right-5;
        void End(string label,double w,string key,Action act,string tip,bool active=false,string ink=Ice){
            right-=w;ChartButton(i,new(right,box.Y+3,w-3,height-6),label,"module-"+key,act,tip,active,ink,slim?11.3:12.5);
        }
        End(s.ExpandedSystem||s.Path.Count>1?"返回原图":"明线图",slim?63:72,"close",()=>ExitModules(s),"返回门级原图，保留刚才的观察位置",true,MapData);
        if(C.Extended&&box.Width>=488){
            right-=62;
            ChartButton(i,new(right,box.Y+3,59,height-6),"原门图","extension",()=>{ExitModules(s,false);ChartSystemOpen(s);},
                        "按原逻辑网表展开特权扩展的七个模块",false,MapWrite);
        }
        if(box.Width>521)End(s.ShowValues?"数值":"显示值",54,"values",()=>{s.ShowValues=!s.ShowValues;scene.InvalidateVisual();},
                              "标注已对应的总线数值",s.ShowValues);
        if(box.Width>404)End(MapTransient?"传播":ChartMode(s)==TraceView.Toggle?"翻转":ChartMode(s)==TraceView.Conducting?"导通看 04":"依赖",
                              65,"mode",()=>ChartToggleTrace(s),"切换逻辑依赖与相邻样本间的翻转",true,MapData);
        if(box.Width>712)End(tracked>0?"跟踪中":s.StageOnly?"本级":"全流水",66,"focus",()=>{
            if(tracked>0){Track(focusStage);s.StageOnly=false;}
            else if(quadOpen)SwitchWindow();else{s.StageOnly=!s.StageOnly;scene.InvalidateVisual();}
        },"切换本级和全流水的依赖路径",s.StageOnly||tracked>0);
        ChartButton(i,new(x,box.Y+2,26,height-4),"‹","module-up",()=>ModuleUp(s),
                    b.Path.Count==1?"返回明线图":"上一级模块",b.Path.Count>1,MapData,18);
        x+=28;
        for(int j=0;j<b.Path.Count;j++){
            int k=j;
            var entry=b.Path[k];string title=j==0?C.Extended?"系统模块":"五级模块":ModuleTitle(entry.Name);
            double w=Math.Min(ChartWidth(title,12)+20,right-x);
            if(w<34)break;
            ChartButton(i,new(x,box.Y+3,w,height-6),title,"module-level-"+k,()=>ModuleUp(s,k),
                        "定位到"+title,k==b.Path.Count-1,MapPick,12);
            x+=w+5;
            if(k<b.Path.Count-1&&x+16<right){i.T("›",x,box.Y+height*.5-10,14,Dim);x+=12;}
        }
        if(right-x>61)i.T($"{cur.View.Zoom*100:0}%",x+4,box.Top+height*.5-9,11.6,Dim,false,1,right-x-8);
        x=box.Left+5;
        void Command(string label,double w,string key,Action act,string tip,string color=Ice,bool on=false){
            if(x+w>box.Right-2)return;
            ChartButton(i,new(x,bottom+3,w-3,height-6),label,"module-"+key,act,tip,on,color,slim?11.2:12.2);x+=w;
        }
        Command("全图",48,"fit",()=>ModuleFit(s),"适应当前模块");
        if(cur.Nodes.Length>0||cur.Pick?.SourceIds.Length>0){
            if(cur.Nodes.Length>1){
                void Lane(int d){
                    cur.Lane=(cur.Lane+d+cur.Nodes.Length)%cur.Nodes.Length;
                    cur.Origin=-1;ModuleProbe(s,b);
                }
                Command("‹",27,"prev",()=>Lane(-1),"前一位");
                Command("bit "+cur.Lane,62,"bit",()=>Lane(1),"单击切到下一位",MapPick,cur.Origin<0);
                Command("›",27,"next",()=>Lane(1),"后一位");
            }
            var ids=cur.Pick?.SourceIds??[];
            if(ids.Length>1&&box.Width>514){
                void Choose(int step){
                    int k=cur.Origin<0?(step>0?0:ids.Length-1):(cur.Origin+step+ids.Length)%ids.Length;
                    cur.Origin=k;ModuleProbe(s,b);
                }
                Command("‹",27,"previous-origin",()=>Choose(-1),"前一来源门");
                Command(cur.Origin<0?$"源门 × {ids.Length}":"U"+ids[cur.Origin].ToString("D6"),83,"origin",
                       ()=>Choose(1),"逐个检查此合并符号所覆盖的原门",MapControl,true);
                Command("›",27,"next-origin",()=>Choose(1),"下一来源门");
            }
            Command("定位原图",slim?69:82,"trace",()=>ModuleTrace(s,b),"沿真实端口或源门回到原图",MapData,true);
            Command("取消",44,"clear",()=>{cur.PickBus([],"");RestoreProbe(s,b);scene.InvalidateVisual();},"清除模块图标记");
        }else if(b.Path.Count>1)Command("返回上层",78,"back",()=>ModuleUp(s),"返回原来观察的位置");
        void Find(MapDevice[] devices,string label,string id){
            if(devices.Length==0)return;
            int at=cur.Pick==null?-1:Array.IndexOf(devices,cur.Pick);
            string suffix=at>=0&&devices.Length>1?"  "+(at+1)+"/"+devices.Length:"";
            Command((at>=0&&devices.Length>1?"下一只":"找 "+label)+suffix,suffix==""?74:102,"find-"+id,()=>{
                var part=devices[(at+1)%devices.Length];
                ModuleSelect(s,b,part.Result,CompactTag(part),part);
                if(PrimaryPipe&&cur.Name=="Forward")cur.View.Reset();
                else FrameOperator(cur,part);
            },"在当前子图中依次定位"+label+"，保持当前拍",MapData);
        }
        Find(cur.Page.Selectors,"MUX","mux");
        Find(cur.Page.Tables,"译码表","rom");
        string note=cur.Tag!=""?cur.Tag+(cur.Nodes.Length>0?"   "+ChartText(s,cur.Nodes):"   无独立信号"):
                    b.Path.Count==1?"点击模块展开   ·   选择导线查看读数":ModuleHelp(cur.Name);
        if(box.Right-x>58)i.T(note,x+7,bottom+height*.5-9,12.1,cur.Tag!=""?MapPick:Sub,false,0,box.Right-x-14);
    }
    void ModulePanel(Ink i,AtlasState s,ModuleBrowser b,Rect panel,CircuitArt.Sheet art,bool paper){
        var cur=b.Current;var page=cur.Page;var view=cur.View;
        double x=panel.X+12,y=panel.Y+11,w=panel.Width-24;
        i.Rect(panel.X,panel.Y,panel.Width,panel.Height,"#101E2B");i.L(panel.Left,panel.Top,panel.Left,panel.Bottom,Line2);
        var room=new Rect(x,y,w,Math.Clamp(panel.Height*.215,78,147));
        var map=ChartFit(page.Bounds,room);
        i.Rect(x,y,room.Width,room.Height,paper?"#FFFFFF":"#0A141E",4,Line2);
        var camera=new View2D();camera.Set(page.Bounds,room);
        i.Clip(map);i.Transform(camera.Transform);i.D.DrawDrawing(art.Full);i.Pop();
        var area=Rect.Transform(Rect.Transform(view.Area,view.Inverse),camera.Transform);
        area.Intersect(map);
        if(!area.IsEmpty)i.Rect(area.X,area.Y,area.Width,area.Height,Alpha(MapData,.11),1,MapData,1.2);
        i.Pop();
        s.Mini=map;
        i.Target(map,"map-module-mini",()=>ModuleRecenter(s,i.Pointer),"点击定位模块图");
        y=room.Bottom+14;
        void Line(string text,string tone=Bright,bool bold=false,double size=12.4,double space=24,int font=0){
            if(y+19>panel.Bottom)return;
            i.T(text,x,y,size,tone,bold,font,w);y+=space;
        }
        void Rule(){if(y+10<panel.Bottom)i.L(x,y+1,x+w,y+1,Line2);y+=11;}
        void Row(string name,string value,int[] bits){
            if(y+22>panel.Bottom)return;
            var row=new Rect(x-3,y-2,w+6,22);
            bool picked=SameBus(cur.Nodes,bits),active=(Flow.ForBus(bits)&ChartMask(s))!=0;
            if(picked||i.Over(row))i.Rect(row.X,row.Y,row.Width,row.Height,picked?Alpha(MapPick,.12):Lift,3);
            double valueSpace=Math.Max(28,Math.Min(w*.53,value.Length*7.5+5));
            double labelSpace=w-valueSpace-6;
            double size=Math.Clamp(labelSpace/(Math.Max(1,name.Length)*.668),10.0,11.5);
            i.T(name,x,y,size,picked?MapPick:active?MapData:Sub,true,1,labelSpace);
            i.T(value,x+w,y,11.9,picked?MapPick:Bright,false,1,valueSpace,1);
            i.Target(row,"map-module-row-"+(int)y,()=>ModuleSelect(s,b,bits,name),name+"   ·   "+bits.Length+" bit   "+value);
            y+=23;
        }
        var choice=cur.Pick;
        Line(cur.Tag!=""?cur.Tag:ModuleTitle(cur.Name),cur.Tag==""?Bright:MapPick,true,14.4,26);
        if(cur.Nodes.Length>0){
            Line(ChartText(s,cur.Nodes)+"    "+cur.Nodes.Length+" bit",MapData,true,13.3,25,1);
            int node=cur.Nodes[cur.Lane];
            Line($"bit {cur.Lane}   ·   N{node}   =   "+ChartText(s,[node]),Sub,false,11.8,23,1);
        }
        if(cur.Placement!="")Line(cur.Placement,Sub,false,11.6,20);
        if(choice is {SourceIds.Length:>0}){
            Rule();
            Line(cur.Origin<0?$"对应 {choice.SourceIds.Length} 个源门":$"源门 {cur.Origin+1} / {choice.SourceIds.Length}",MapControl,true,12.4,21);
            if(cur.Origin>=0){
                int gate=ModuleGate(b);
                if(gate>=0){
                    int outNet=F.Units[gate].Y;
                    Line($"U{choice.SourceIds[cur.Origin]:D6}    {GateShort(F.Units[gate].Kind)}",Bright,true,12.5,21,1);
                    Line($"N{outNet}   =   "+ChartText(s,[outNet]),MapPick,true,12.5,21,1);
                }
            }else Line("按输出位定位，或逐个检查来源",Sub,false,11.7);
        }
        if(choice?.Shape.Name=="Multiplexer"){
            var data=choice.Ports;int ways=1<<int.Parse(choice.Shape.Attr("select","1"));
            if(data.Length>ways&&data[ways].Nodes.Length>0){
                var sel=ChartValue(s,data[ways].Nodes);
                string bits=sel is uint code?Convert.ToString(code,2).PadLeft(data[ways].Nodes.Length,'0'):"?";
                Rule();Line(sel is uint k&&k<ways?$"{ways} 选 1    S={bits} → D{k}":"选择信号未确定",MapControl,true);
                if(choice.Tag.StartsWith("EN → "))Line("使能为 0 时输出全零",Sub,false,11.7,21);
                else if(cur.Name=="Forward"){
                    var route=ForwardRoute(choice,sel);
                    if(!PrimaryPipe||F.High)Line(route,ExReads(choice)&&!MapTransient?MapData:Sub,false,11.8,21);
                    if(y+97<=panel.Bottom)Line("S=[MEM, WB]，MEM 优先",Sub,false,11.7,21);
                }
                for(int j=0;j<ways;j++){
                    if(data[j].Nodes.Length==0)continue;
                    int end=j;
                    while(end+1<ways&&SameBus(data[end+1].Nodes,data[j].Nodes))end++;
                    string index=j==end?j.ToString():j+"/"+end;
                    string source=ModuleNet(s,data[j].Nodes,data[j].Label);
                    bool active=sel>=j&&sel<=end;
                    if(active||y+22+(sel>j?22:0)<=panel.Bottom)
                        Row((active?"› ":"  ")+index+" "+source,ChartText(s,data[j].Nodes),data[j].Nodes);
                    j=end;
                }
            }
        }
        if(choice?.Shape.Name=="ROM"&&choice.Ports[1].Nodes is {Length:>0} address){
            Rule();
            Row("地址",ChartText(s,address),address);
            Line("按指令字段查表，直接输出控制位",Sub,false,11.4,23);
        }
        if(y+57>panel.Bottom)return;
        Rule();
        Line("信号",Sub,true,11.7,22);
        var order=cur.Name switch{
            "Pipeline"=>new[]{"PC","Instr","Stall","Flush","E_FA","E_FB","E_ALU","M_Value","RegData","W_Dest","RegWrite"},
            "Pipeline-SoC"=>new[]{"PC","M_PC","M_ALU","mem_addr","bus_hold","exception","interrupt","epc","redirect","next_pc","wb_we"},
            "Forward"=>new[]{"E_A","E_B","M_Result","RegData","E_FA","E_FB"},
            _=>Array.Empty<string>()
        };
        var all=page.Devices.SelectMany(d=>d.Ports).Where(p=>p.Nodes.Length>0&&p.Label!="").ToArray();
        var rows=order.Length>0?order.SelectMany(n=>all.Where(p=>p.Label==n).Take(1)):all.OrderByDescending(p=>p.Output);
        foreach(var p in rows.DistinctBy(p=>p.Label)){
            if(y+23>panel.Bottom)break;
            Row(p.Label,ChartText(s,p.Nodes),p.Nodes);
        }
    }
    string ForwardRoute(MapDevice mux,uint? code){
        if(MapTransient)return "传播中 · 仅显示端口电平";
        var ex=C.Slots[2];
        if(!ex.Valid)return "EX 气泡 · 仅显示端口电平";
        if(!ex.InProgram)return "EX 已超出程序范围";
        if(!ExReads(mux))return "EX #"+ex.Token+" 未使用这一路";
        if(code is not uint select||select>3)return "选择信号未确定";
        int reg=(int)(ex.Ir>>(mux.Tag=="E_FA"?21:16))&31;
        int stage=select==0?2:select==1?4:3;
        string from=stage==2?"ID/EX":Computer.Stages[stage];
        if(stage!=2&&C.Slots[stage] is {Valid:true,InProgram:true,Token:>0} producer)from+=" #"+producer.Token;
        return $"{from} → EX #{ex.Token}  ·  {Asm.R(reg)}";
    }
    PipelineProjection.Contact? SelectedInput(AtlasState s,MapDevice? d){
        if(d==null)return null;
        int ways=1<<int.Parse(d.Shape.Attr("select","1"));
        if(d.Ports.Length<=ways||d.Ports[ways].Nodes.Length==0)return null;
        if(ChartValue(s,d.Ports[ways].Nodes) is not uint n||n>=ways)return null;
        return d.Ports[n].Nodes.Length!=0?d.Ports[n]:null;
    }
    static void FrameOperator(ModuleFrame frame,MapDevice device){
        var v=frame.View;
        if(v.Area.Width<=0||v.Area.Height<=0)return;
        var box=device.Frame;
        double current=Math.Sqrt(Math.Abs(v.Transform.Determinant));
        double target=Math.Min(Math.Min(v.Area.Width/485,v.Area.Height/225),3.4);
        v.Zoom=Math.Clamp(v.Zoom*target/current,1,46);
        v.Pan=new();v.Recalc();
        v.Pan+=ChartCenter(v.Area)-v.Transform.Transform(ChartCenter(box));
        ClampCamera(v);v.Recalc();
    }
    void ModuleRecenter(AtlasState s,Point p){
        if(s.Browser is not {} b||s.Mini.IsEmpty)return;
        var page=b.Current;var v=page.View;
        var world=ChartRebase(p,s.Mini,page.Page.Bounds);
        v.Pan+=ChartCenter(v.Area)-v.Transform.Transform(world);
        ClampCamera(v);v.Recalc();scene.InvalidateVisual();
    }
}

using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    readonly Dictionary<(string Id,bool Paper),Task<CircuitArt>> systemInk=[];
    CircuitArt.Sheet? ChartSystemArtwork(SystemDrawing diagram,bool paper){
        var f=diagram.File;var key=(f.Id,paper);
        if(!systemInk.TryGetValue(key,out var job)){
            if(App.Testing)return CircuitArt.Load(f,paper).Pages[f.Main];
            systemInk[key]=job=Task.Run(()=>CircuitArt.Load(f,paper));
            _=job.ContinueWith(t=>{
                if(t.IsFaulted)_=t.Exception;
                if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(()=>{
                    if(t.IsFaulted)Notify("扩展矢量图无法校验，使用原图分块  ·  "+t.Exception?.GetBaseException().Message);
                    scene.InvalidateVisual();
                });
            },TaskScheduler.Default);
        }
        return job.IsCompletedSuccessfully?job.Result.Pages[f.Main]:null;
    }
    void ChartSystemOpen(AtlasState s){
        if(!C.Extended||s.Root!=F.Source.Cpu)return;
        var section=SystemFocus();
        int gate=Flow.FindCell(section);
        ChartSystemFocus(s,gate<section.First||gate>=section.End?section.First:gate,false);
        s.Here.View.Reset();s.Here.Aim=null;s.Here.Pivot=null;scene.InvalidateVisual();
    }
    void ChartSystemLocate(AtlasState s,int u,int j,bool focus){
        s.ModuleOpen=false;s.Offered=true;
        var diagram=SystemMap;
        if(!diagram.Gate.TryGetValue(u,out var info))return;
        var p=F.Owner(u);
        if(s.ExpandedSystem){
            if(s.Path.Count>2)s.Path.RemoveRange(2,s.Path.Count-2);
        }else{
            if(s.Path.Count>1)s.Path.RemoveRange(1,s.Path.Count-1);
            s.Path.Add(new(s.Root,"扩展图",p,ChartKind.Extension){Extent=diagram.Bounds,Portal=Rect.Empty});
        }
        var page=s.Here;
        s.Started=0;s.Departing=null;s.Note="";s.ByHand=true;s.Hot.Clear();s.Close();
        page.Gate=u;page.Place=j;page.MarkPart(p,[info[1]]);page.Bit=F.Units[u].Lane;
        page.Name="扩展 · "+p.Name;s.TraceWire=info[1];
        if(focus)page.Aim=SystemDrawing.RectOfGate(info);
    }
    void ChartSystemFocus(AtlasState s,int u,bool focus=true,bool remember=true){
        if(!C.Extended||!SystemMap.Gate.ContainsKey(u))return;
        if(ChartIntegrated&&s.Root!=F.Source.Cpu)s=ChartDomain(false);
        if(s.Root!=F.Source.Cpu){
            var old=space;int window=lead;bool four=quadOpen;
            ChangeView(Area.Cpu,four?0:3);
            if(four)SetSpace(old,window);
            s=Atlas;
        }
        if(remember)ChartHistory(s);
        int j=ChartIndex()?.Main(u)??-1;
        ChartSystemLocate(s,u,j,focus);
        ChartPlace(s,s.Here,u,j);
        ChartSync(s);
    }
    void ChartSystemLogic(AtlasState s,int u){
        if(!s.ExpandedSystem||s.Here.Kind!=ChartKind.Extension||s.Here.Gate!=u)ChartSystemFocus(s,u,false);
        s=Atlas;
        var p=F.Owner(u);var row=SystemMap.Gate[u];
        var h=new AtlasPage(s.Root,"U"+row[4].ToString("D6"),p,ChartKind.Logic){
            Mark=p,Gate=u,Place=ChartIndex()?.Main(u)??-1,Bus=[row[1]],Bit=F.Units[u].Lane,Portal=SystemDrawing.RectOfGate(row)
        };
        ChartPlace(s,h,u,h.Place);ChartPush(s,h);
    }
    void ChartSystemWire(AtlasState s,int n){
        var sys=SystemMap;
        if(sys.Number.TryGetValue(n,out int u)){ChartSystemFocus(s,u);return;}
        if(ChartEndpoint(s,[n]) is {} source){ChartPoint(s,source.Part,[n],source.Pin);return;}
        int uid=F.Drivers[n];
        if(uid>=0&&F.Owner(uid) is {} owner&&owner.Symbol.Ports.Length>0){
            ChartPoint(s,owner,[n]);return;
        }
        s.Here.Bus=[n];s.Here.Pin=-1;
        s.Note="边界 N"+n+"  ·  "+ChartText(s,[n])+"    未在扩展页单列驱动门";
        scene.InvalidateVisual();
    }
    static string ChartSectionTitle(Part p)=>p.Name switch{
        "PrivDecode"=>"扩展译码","CP0"=>"系统控制寄存器","Interrupts"=>"中断优先级","Exceptions"=>"异常裁决",
        "DataBus"=>"存储总线与等待","DTLB"=>"地址转换","Retirement"=>"提交与重定向",_=>p.Name
    };
    IEnumerable<ChartLine> ChartSystemRows(AtlasState s,RouteMode mode){
        var data=SystemMap;int u=s.Here.Gate;
        if(!data.Gate.TryGetValue(u,out var spot))yield break;
        var p=F.Owner(u);var gate=F.Units[u];
        string Title(int k)=>F.Owner(k).Name+"  /  "+GateShort(F.Units[k].Kind);
        string Output(int k)=>"N"+F.Units[k].Y+"  =  "+ChartText(s,[F.Units[k].Y]);
        if(mode==RouteMode.None){
            yield return new(ChartSectionTitle(p),$"{p.Name}    ·    {p.Count:N0} 个门",Ice);
            yield return new($"U{spot[4]:D6}    {GateShort(gate.Kind)}",Output(u),MapPick,()=>ChartSystemFocus(s,u),Key:"center");
            if(s.Here.Kind==ChartKind.Extension)
                yield return new("展开此门","查看实际扇入与扇出",MapData,()=>ChartSystemLogic(s,u),Key:"expand");
            int j=ChartActual(s);
            if(j>=0&&Glass is {} m){
                var cell=m.D.Chips[j];
                yield return new(cell.Name+"   "+cell.M.Name,ChartIndex()!.Mapping(u,j),Mint,
                    ()=>{if(s.Here.Kind==ChartKind.Extension)ChartSystemLogic(s,u);ChartCell(s,u,j,new(335,162,151,161));},Key:"cell");
                yield return new("版图对照",m.D.Key+"   /   T"+cell.FirstDevice+" 起",MapData,()=>ChartReality(s,j),Key:"jump");
            }else yield return new("无独立版图实例","在位置与实现中查看对应范围",Sub,()=>ChartMenu(s,RouteMode.Lineage));
            yield return new("原图中的七个模块","按本拍参与情况定位",Sub);
            foreach(var section in F.SystemBus!.Modules){
                int index=Flow.FindCell(section);
                if(index<section.First||index>=section.End)index=section.First;
                var region=data.Sections[section];
                yield return new(section.Name+"   ·   "+ChartSectionTitle(section),section.Count+" 门  ·  "+StageList(Flow.Parts[section.Id]),
                    p==section?MapPick:(Flow.Parts[section.Id]&ChartMask(s))!=0?MapData:Sub,()=>{
                        ChartSystemFocus(s,index,false);s.Here.Aim=region;scene.InvalidateVisual();
                    },Key:"module-"+section.Name);
            }
            yield break;
        }
        if(mode!=RouteMode.Loads){
            for(int k=0;k<gate.Design.InputCount;k++){
                int n=gate.Input(k);
                string label=gate.Kind==Kind.FlipFlop?new[]{"D","WE","RST","CLK"}[k]:gate.Kind==Kind.Mux?new[]{"A","B","S"}[k]:((char)('A'+k)).ToString();
                string driven=data.Number.TryGetValue(n,out int entry)?Title(entry):n<2?"固定输入":"扩展边界";
                yield return new("← "+label+"    "+ChartText(s,[n]),"N"+n+"    "+driven,Ice,()=>ChartSystemWire(s,n),Key:"source-"+k);
            }
        }
        if(mode!=RouteMode.Sources){
            int[] receivers=data.Sinks.GetValueOrDefault(gate.Y,[]);
            yield return new(Output(u),receivers.Length+" 个本页负载",MapData);
            foreach(int target in receivers)yield return new("→  "+Title(target),Output(target),MapData,()=>ChartSystemFocus(s,target),Key:"load-"+target);
            if(ChartEndpoint(s,[gate.Y]) is {} outer)
                yield return new("连接到原图",outer.Part.Path,MapControl,()=>ChartPoint(s,outer.Part,[gate.Y],outer.Pin),Key:"outside");
        }
    }

    void ChartExtension(Ink i,AtlasState s,AtlasPage page,View2D view,bool hit,bool paper){
        var ext=SystemMap;var data=ext.Data;
        var model=ext.Layout;
        var clip=Rect.Transform(view.Area,view.Inverse);clip.Intersect(ext.Bounds);
        if(clip.IsEmpty)return;
        double k=Math.Sqrt(Math.Abs(view.Transform.Determinant));
        int mask=ChartMask(s);bool changes=MapTransient||ChartMode(s)==TraceView.Toggle;
        var vector=k>.24?ChartSystemArtwork(ext,paper):null;
        int sel=page.Bus is [var wireN]?wireN:-1;
        bool Lit(int n)=>changes?ChartFlips(s,[n])>0:(Flow.Nodes[n]&mask)!=0;
        string Tone(int n)=>sel==n?MapChosen(paper):MapTone(n==F.Source.Clk||n==F.Source.Rst?CircuitBook.SignalKind.Clock:
            CircuitBook.SignalKind.Data,paper);
        i.Transform(view.Transform);
        if(vector==null){
            if(k<.26)i.D.DrawImage(SheetImage(data,"preview"),ext.Bounds);
            else for(int row=0;row<data.Rows;row++)for(int col=0;col<data.Cols;col++){
                var tile=new Rect(col*data.Width,row*data.Height,data.Width,data.Height);
                if(tile.IntersectsWith(clip))i.D.DrawImage(SheetImage(data,col+"-"+row),tile);
            }
        }else{
            if(paper)i.Rect(0,0,ext.Bounds.Width,ext.Bounds.Height,"#FFFFFF");
            foreach(int index in ext.Visible(clip,false))i.D.DrawDrawing(vector.Parts[index]);
        }
        if(k>=.14){
            foreach(int index in ext.Visible(clip,true)){
                var line=model.Wires[index];int n=ext.Wires[line.Bits[0]];var a=line.Ends;
                bool lit=sel==n||Lit(n);
                if(lit||vector!=null)i.L(a[0],a[1],a[2],a[3],lit?Tone(n):paper?"#23282E":MapCold,Math.Max(lit?2.4:1.5,(lit?1.9:1)/k));
            }
        }
        foreach(var (u,row) in ext.Gate){
            int n=row[1];var b=SystemDrawing.RectOfGate(row);if(!clip.IntersectsWith(b))continue;
            bool chosen=page.Gate==u;bool ink=chosen||Lit(n);
            string color=chosen?MapChosen(paper):mapNext.Contains(n)&&!MapTransient?MapPending(paper):Tone(n);
            if(ink){
                var r=ChartPad(b,-6,-5);
                i.Rect(r.X,r.Y,r.Width,r.Height,Alpha(color,chosen?.13:.055),7,Alpha(color,chosen?.98:.57),Math.Min(14,(chosen?2.3:1.27)/k));
            }
            if(k>.27&&s.ShowValues){
                var q=new Rect(row[2]+102,row[3]-16,36,32);
                var t=ChartText(s,[n]);
                string label=ink?color:paper?"#26435B":Sub;
                i.Rect(q.X,q.Y,q.Width,q.Height,paper?"#FFFFFF":"#132533",4,label,1.25);
                i.T(t,q.X+18,q.Y+1,21,label,true,1,32,.5);
                if(ChartFlips(s,[n])!=0)i.Circle(q.Right+7,q.Top+4,5,"",MapClock,2);
            }
            if(hit&&k>=.076)ChartZone(i,s,view,b,"system-"+u,()=>ChartSystemFocus(s,u,false),
                $"{F.Owner(u).Name}   U{row[4]:D6}   {GateShort(F.Units[u].Kind)}   ·   N{n} = {ChartText(s,[n])}\n双击对应到本门扇入和扇出",
                ()=>ChartSystemLogic(s,u),2);
        }
        if(k>=.35)foreach(int index in ext.Visible(clip,false)){
            if(!ext.Terminals.TryGetValue(index,out int n))continue;
            var r=ext.Boxes[index];
            if(sel==n)i.Rect(r.X,r.Y,r.Width,r.Height,Alpha(MapChosen(paper),.18),3,MapChosen(paper),1.7/k);
            if(hit)QuadZone(i,view,r,"map-sys-pin-"+index,()=>ChartSystemWire(s,n),"N"+n+"  =  "+ChartText(s,[n])+"   ·   追踪真实驱动端");
        }
        i.Pop();
        if(k<.23){
            foreach(var (section,bound) in ext.Sections){
                var r=Rect.Transform(bound,view.Transform);r.Intersect(view.Area);
                if(r.IsEmpty||r.Width<86||r.Height<14)continue;
                int u=Flow.FindCell(section);if(u<section.First||u>=section.End)u=section.First;
                bool current=section==page.Mark;
                var tag=new Rect(r.Left+6,r.Top+1,Math.Min(219,r.Width-8),Math.Min(24,r.Height));
                string tone=current?MapPick:(Flow.Parts[section.Id]&mask)!=0?MapData:Sub;
                i.Rect(tag.Left,tag.Top,tag.Width,tag.Height,"#F3122030",3,Alpha(tone,.62));
                i.T(section.Name+"    "+ChartSectionTitle(section),tag.Left+6,tag.Top+1,Math.Min(12.6,tag.Height*.69),tone,true,0,tag.Width-9);
                if(hit)i.Target(tag,"map-sys-section-"+section.Name,()=>{ChartSystemFocus(s,u,false);s.Here.Aim=bound;scene.InvalidateVisual();},
                    section.Count+" 个教学门    ·    点击放大这一组");
            }
        }
        if(hit&&k>.24&&vector==null)i.T("正在使用已校验的原图分块",view.Area.X+8,view.Area.Bottom-24,12.5,MapClock);
    }
}

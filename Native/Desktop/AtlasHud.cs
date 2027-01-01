using ChipLab.Silicon;
using static ChipLab.Desktop.CircuitBook;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    sealed record ChartLine(string Label,string Detail,string Ink,Action? Select=null,string Hint="",string Key="");
    void ChartMenu(AtlasState s,RouteMode mode){s.Open(mode);scene.InvalidateVisual();}
    void ChartToggleTrace(AtlasState s){
        if(MapTransient&&!quadOpen){ChartReplay(0);return;}
        if(MapTransient){Notify("传播回放时按相邻事件的实际翻转着色，结束回放后可切回依赖。");return;}
        if(quadOpen&&quad is {} q){q.Trace=ChartMode(s)==TraceView.Dependency?TraceView.Toggle:TraceView.Dependency;QuadSync();SetToolbar();}
        else s.Trace=s.Trace==TraceView.Toggle?TraceView.Dependency:TraceView.Toggle;
        scene.InvalidateVisual();
    }
    string ChartFooter(AtlasState s,QuadSet? q){
        var h=s.Here;
        if(s.Note!="")return s.Note;
        if(h.Kind==ChartKind.Extension)return $"{SystemMap.Data.Sheet}    /    {h.Mark?.Name}    ·    {SystemMap.Gate.Count:N0} 个门    ·    双击看逻辑连接";
        if(ChartEventScope?.Wave is {} current){
            string time=current.Timed?current.TimeAt(current.Index)+" ps":"δ "+(current.Index+1);
            return time+"   ·   传播 "+(current.Index+1)+" / "+current.Count+"     [ ] 切换事件   ·   未绑定的位显示 —";
        }
        if(ChartMode(s)==TraceView.Conducting)return "导通按单管显示在第 4 层。原图线路保留数据依赖。";
        if(ChartAtCell(h)){
            var scope=quadOpen?quad!.Inside:Glass!;var cell=scope.D.Chips[h.Place];
            return cell.Name+"   /   "+cell.M.Name+"    ·    "+cell.M.Mos.Length+" 只 MOS    ·    真实端子连接";
        }
        if(h.Bus is {Length:>0} bus){
            return Book[h.Block].Name(bus)+"    "+ChartText(s,bus)+"    ·    "+bus.Length+" bit    ·    "+ChartFlips(s,bus)+" 位翻转";
        }
        if(h.Kind!=ChartKind.Sheet&&h.Place>=0&&Glass is {} m){
            var c=m.D.Chips[h.Place];
            return c.Name+"   /   "+c.M.Name+"    ·    "+c.M.Mos.Length+" 只 MOS    ·    "+ChartIndex()?.Mapping(h.Gate,h.Place);
        }
        string msg=h.Block.Name switch{
            "GRF-32" when !C.End&&C.Committing&&C.WriteReg>0=>$"待写 {Asm.R(C.WriteReg)}    ←    {Hex(C.WriteData)}",
            "Cache" when C.Memory.Active=>$"组 {C.Set} · 路 {C.Way} · 字 {C.WordOffset}    /    {CacheStatus}",
            _=>h.Block.Drawn().Length+" 件    ·    "+h.Block.Sheet().Wires.Length+" 段    ·    滚轮靠近或双击展开"
        };
        return msg;
    }
    static void ChartButton(Ink i,Rect r,string title,string key,Action act,string hint,bool on=false,string color=Mint,double size=12.3){
        bool hover=i.Over(r);
        if(on||hover)i.Rect(r.X,r.Y,r.Width,r.Height,on?Alpha(color,hover?.19:.105):Lift,4,on?Alpha(color,.32):Line2);
        i.T(title,r.X+r.Width/2,r.Y+(r.Height-size*1.44)*.5,size,on?color:hover?Bright:Sub,true,0,Math.Max(5,r.Width-3),.5);
        i.Target(r,"map-"+key,act,hint,caption:title);
    }
    void ChartTop(Ink i,AtlasState s,QuadSet? q,Rect box,double h){
        bool slim=s.Compact;
        i.Rect(box.X,box.Y,box.Width,h,"#101E2B");i.L(box.X,box.Top+h,box.Right,box.Top+h,Line2);
        double x=box.X+5,right=box.Right-5,sz=slim?11.2:12.4;
        void End(string label,double w,string key,Action call,string desc,bool on=false,string color=Mint){
            right-=w;ChartButton(i,new(right,box.Y+3,w-3,h-6),label,key,call,desc,on,color,sz);
        }
        End(s.Menu==RouteMode.None&&s.Rail?"收起":"详情",slim?40:48,"info",()=>{
            if(s.Menu!=RouteMode.None||s.Rail)s.Close();else s.Rail=true;scene.InvalidateVisual();
        },"电路缩略图、选中对象和映射关系",s.Rail);
        if(CanShowModules(s))End(C.Extended?"整机图":"模块图",slim?53:66,"modules",()=>ShowModules(s),
            "从功能块进入选择器、寄存器与实际门。保留时钟、物理选择和明线位置。",true,MapData);
        if(box.Width>470)End(s.ShowValues?"数值":"显示值",slim?43:56,"values",()=>{s.ShowValues=!s.ShowValues;scene.InvalidateVisual();},
            "在实际导线旁显示信号值",s.ShowValues);
        if(box.Width>608&&C.Piped)End(tracked>0?"跟踪中":s.StageOnly?"本级":"全流水",68,"focus",()=>{
            if(tracked>0){Track(focusStage);s.StageOnly=false;}
            else if(quadOpen)SwitchWindow();else{s.StageOnly=!s.StageOnly;scene.InvalidateVisual();}
        },"切换全流水和选中级。按 T 锁定一条动态指令。",s.StageOnly||tracked>0,Ice);
        if(box.Width>410)End(MapTransient?(quadOpen?"传播":"稳态"):ChartMode(s) switch{TraceView.Toggle=>"翻转",TraceView.Conducting=>"导通",_=>"依赖"},slim?43:51,"mode",()=>ChartToggleTrace(s),
            MapTransient&&!quadOpen?"返回当前时钟的稳态。用 [ 和 ] 切换事件。":"依赖反映被读取的路径。翻转比较相邻稳定样本。",true,ChartMode(s)==TraceView.Toggle?MapClock:MapData);
        if(ChartIntegrated&&box.Width>548&&s.Here.Kind is ChartKind.Sheet or ChartKind.Extension)
            End(s.Root==F.Cache?"片内 CPU":"片内 Cache",88,"die-side",()=>ChartDomain(s.Root!=F.Cache,true),
                "在同一份 SoC 版图追踪 CPU、Cache 和主存。两侧分别保留相机位置。",s.Root==F.Cache,MapControl);
        if(C.Extended&&s.Root==F.Source.Cpu&&box.Width>704&&s.Here.Kind is ChartKind.Sheet or ChartKind.Extension)
            End(s.ExpandedSystem?"CPU 原图":"扩展图",70,"extension",()=>{if(s.ExpandedSystem)ChartHome(s);else ChartSystemOpen(s);},
                "在 CPU 顶层与七模块 Logisim 扩展电路间切换。保留同一个数字采样。",s.ExpandedSystem,MapWrite);
        if(s.Here.Kind==ChartKind.Cell&&s.Here.Place>=0&&Glass is {} die&&ChannelDrawing(die.D.Chips[s.Here.Place].M).Available)
            End(s.Here.Network?"端子表":"CMOS",63,"network",()=>{
                var page=s.Here;page.Network=!page.Network;scene.InvalidateVisual();
            },"切换提取的源漏连接图和四端电平与掩膜表",false,MapPick);
        if(box.Width>593&&s.Here.Kind==ChartKind.Sheet&&Book[s.Here.Block].Bridges.Length>0)
            End("隧道",53,"tunnels",()=>{s.ShowBridges=!s.ShowBridges;scene.InvalidateVisual();},
                "虚线只连接同页、同名、同序逐位相同的隧道。箭头须能确认唯一输出端。关闭后仅显示原线段。",s.ShowBridges,MapData);
        int depth=s.Path.Count-1;
        ChartButton(i,new(x,box.Y+2,slim?26:32,h-4),"‹","up",()=>ChartGo(s,depth-1),"收起当前层，返回进入时的原位置",depth>0,MapData,18);
        x+=slim?27:35;
        int total=s.Path.Count;
        string Name(int index)=>index==0?s.Here.Detached?PhysicalTitle():s.Root==F.Cache?ChartIntegrated?"片内 Cache":"Cache":C.Piped?"五级 CPU":"CPU":s.Path[index].Name;
        double W(int n)=>Math.Clamp(ChartWidth(Name(n),sz)+18,43,139);
        void Crumb(int at,double room){
            string text=Name(at);bool current=at==depth;
            double w=Math.Min(W(at),room);if(w<18)return;
            var bar=new Rect(x,box.Y+3,w,h-6);
            if(i.Over(bar))i.Rect(x,bar.Y,w,bar.Height,Lift,4);
            i.T(text,x+6,box.Y+(h-sz*1.43)/2,sz,current?MapPick:Bright,true,0,w-7);
            i.Target(bar,"map-level-"+at,()=>{if(at==0)ChartHome(s);else ChartGo(s,at);},at==0?"完整原图":s.Path[at].Name+"    ·    回到这一级");
            x+=w;
            if(!current&&x+13<right){i.T("›",x,box.Y+(h-22)*.5,14,Dim,true);x+=12;}
        }
        Crumb(0,right-x);
        if(depth==0&&right-x>145){
            string text=$"{s.Here.Block.Sheet().Wires.Length} 段   /   {(s.Here.View.Zoom*100):0}%";
            i.T(text,x+3,box.Y+(h-16)*.5,11.3,Dim,false,1,right-x-6);
        }
        if(depth>0){
            int start=depth;double room=right-x-W(depth);
            while(start>1&&room>=W(start-1)+14+(start>2?29:0)){room-=W(start-1)+12;start--;}
            if(start>1&&right-x>60){
                var r=new Rect(x,box.Y+2,26,h-4);
                ChartButton(i,r,"…","levels",()=>ChartMenu(s,RouteMode.Lineage),"查看完整层级");
                x+=28;
            }
            for(int k=start;k<total;k++)Crumb(k,right-x);
        }
    }
    void ChartBottom(Ink i,AtlasState s,QuadSet? q,Rect box,double h){
        var page=s.Here;double x=box.X+4,y=box.Bottom-h;
        bool dense=s.Compact;double fs=dense?11.4:12.4;
        i.Rect(box.X,y,box.Width,h,"#101F2B");i.L(box.X,y,box.Right,y,Line2);
        void Cmd(string caption,double width,string key,Action action,string note,bool on=false,string ink=Ice){
            if(x+width>box.Right)return;
            ChartButton(i,new(x,y+3,width-3,h-6),caption,key,action,note,on,ink,fs);x+=width;
        }
        Cmd("全图",dense?39:49,"home",()=>ChartHome(s),"回到原始顶层，保持当前指令和时钟");
        if(PrimaryPipe&&s.History.Count>0)Cmd("撤回定位",69,"return",()=>ChartBackLink(s),"恢复上次的线、位号和镜头，保留当前时钟");
        Cmd("上游",dense?39:49,"upstream",()=>ChartMenu(s,RouteMode.Sources),"追踪每个被读取的输入来自哪里",s.Menu==RouteMode.Sources);
        Cmd("下游",dense?39:49,"downstream",()=>ChartMenu(s,RouteMode.Loads),"追踪输出到达的接收端",s.Menu==RouteMode.Loads);
        Cmd("端子",dense?39:49,"ports",()=>ChartMenu(s,RouteMode.Terminals),"查看引脚方向、名称和位宽",s.Menu==RouteMode.Terminals);
        Cmd("跟线",dense?39:49,"trail",()=>ChartMenu(s,RouteMode.Trail),"逐步跟随当前数据，或回到上次写入来源",s.Menu==RouteMode.Trail,MapData);
        Cmd("写到哪",dense?54:65,"writes",()=>ChartMenu(s,RouteMode.Writes),"选中一位，查看此拍能接收其数据的 D 端及沿途选通的门",s.Menu==RouteMode.Writes,MapWrite);
        Cmd("断点",dense?39:49,"break",()=>ChartMenu(s,RouteMode.Stops),"在导线翻转或写使能满足时暂停",s.Menu==RouteMode.Stops||ChartHasStop,MapWrite);
        Cmd("图例",dense?39:49,"legend",()=>ChartMenu(s,RouteMode.Legend),"颜色、选通、翻转与映射边界",s.Menu==RouteMode.Legend);
        if(box.Width>405){
            Cmd("局部门",dense?48:61,"local",()=>ChartLocal(s),"切换到原有的门级连接调试");
            Cmd("对照",dense?40:52,"pair",()=>ChartReality(s,ChartActual(s)),"左右对照当前原图和实际版图");
        }
        if(!PrimaryPipe&&s.History.Count>0&&box.Right-x>70)
            Cmd("撤回定位",69,"return",()=>ChartBackLink(s),"回到上次选中的元件或线段，仿真时钟不变");
        if(box.Right-x>210){
            if(box.Right-x>323){
                foreach(var (k,c) in new[]{("数据",MapData),("控制",MapControl),("时钟",MapClock),("写入",MapWrite),("选中",MapPick)}){
                    i.Circle(x+12,y+h/2,3.4,c);i.T(k,x+21,y+h/2-8.5,11.6,Sub);x+=56;
                }
            }else i.T("滚轮深入   ·   双击展开",box.Right-13,y+h/2-9,12.1,Sub,false,0,box.Right-x-4,1);
        }
    }
    static Point ChartRebase(Point p,Rect a,Rect b)=>new(b.Left+(p.X-a.Left)*b.Width/a.Width,b.Top+(p.Y-a.Top)*b.Height/a.Height);
    static Rect ChartRebase(Rect r,Rect from,Rect to)=>new(ChartRebase(r.TopLeft,from,to),ChartRebase(r.BottomRight,from,to));
    static Rect ChartRootRegion(AtlasState s){
        var h=s.Here;var r=Rect.Transform(h.View.Area,h.View.Inverse);
        r.Intersect(h.Extent);
        int root=s.ExpandedSystem?1:0;
        if(r.IsEmpty)return s.Path[root].Extent;
        for(int level=s.Path.Count-1;level>root;level--){
            var item=s.Path[level];
            if(item.Portal.IsEmpty)return s.Path[root].Extent;
            r=ChartRebase(r,item.Extent,item.Portal);
        }
        r.Intersect(s.Path[root].Extent);
        return r.IsEmpty?s.Path[root].Extent:r;
    }
    void ChartMiniPoint(AtlasState s,Point pt){
        if(s.Mini.IsEmpty||s.Mini.Width<1)return;
        int level=s.ExpandedSystem?1:0;
        Point root=ChartRebase(pt,s.Mini,s.Path[level].Extent);
        for(int k=level+1;k<s.Path.Count;k++){
            if(!s.Path[k].Portal.Contains(root))break;
            root=ChartRebase(root,s.Path[k].Portal,s.Path[k].Extent);level=k;
        }
        if(level!=s.Path.Count-1)ChartGo(s,level,false);
        var v=s.Here.View;
        if(v.Zoom<=1.25)v.Zoom=2.6;
        s.Here.Pivot=root;s.Close();scene.InvalidateVisual();
    }
    string PhysicalTitle()=>"版图 "+Glass?.D.Key.ToUpperInvariant();
    // Unowned physical instances have no rectangle on the Logisim sheet.
    // Only draw their marker on an image bound to the loaded GDS and mask set.
    sealed record ChipPreview(ImageSource? Image);
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Die,ChipPreview> chipPreviews=new();
    static ChipPreview ReadPhysicalMini(Die die){
        try{
            string json=ArtifactFile(die.Key,"overview.json"),png=ArtifactFile(die.Key,"overview.png");
            using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(json));
            var r=doc.RootElement;var projection=Projection.All(die,512);
            if(r.GetProperty("Hash").GetString()!=die.Hash||r.GetProperty("Gds").GetString()!=die.Report.Gds||
               r.GetProperty("key").GetString()!=die.Key||r.GetProperty("mask").GetUInt32()!=Films.Main)return new(null);
            byte[] data=File.ReadAllBytes(png);
            if(r.GetProperty("Image").GetString()!=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data)))return new(null);
            using var ms=new MemoryStream(data,false);
            var bmp=new BitmapImage();bmp.BeginInit();bmp.StreamSource=ms;
            bmp.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;bmp.EndInit();bmp.Freeze();
            return bmp.PixelWidth==projection.Width&&bmp.PixelHeight==projection.Height?new(bmp):new(null);
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or KeyNotFoundException or InvalidOperationException or FormatException or NotSupportedException){return new(null);}
    }
    void ChartPhysicalMini(Ink i,AtlasPage page,AtlasState s,Micro scope,Rect r){
        var die=scope.D;var chip=die.Chips[page.Place];var mini=chipPreviews.GetValue(die,ReadPhysicalMini);
        var p=Projection.All(die,512);
        int k=scope.Cell==page.Place&&scope.Mos>=0?scope.Mos:page.Index;
        if((uint)k>=(uint)chip.M.Mos.Length)k=-1;
        var b=k<0?chip.Bounds:chip.DeviceBox(k);
        i.Rect(r.X,r.Y,r.Width,r.Height,"#F00C1620",5,"#395469");
        if(mini.Image==null){
            i.T("无匹配预览",r.X+10,r.Y+8,11.6,Sub,true,0,r.Width-16);
        }else{
            var field=ChartFit(new(0,0,p.Width,p.Height),ChartPad(r,-7,-7));
            i.D.DrawImage(mini.Image,field);
            var x=field.Left+field.Width*p.X(b.X)/p.Width;
            var y=field.Top+field.Height*p.Y(b.Y)/p.Height;
            i.Circle(x,y,5.1,"","#06121A",3.8);
            i.Circle(x,y,5.1,"",MapPick,1.65);i.Circle(x,y,1.8,MapPick);
            double tag=x<r.Left+r.Width/2?r.Right-34:r.Left+4;
            i.Rect(tag,r.Top+4,30,17,"#DB0A1420",2);
            i.T("GDS",tag+4,r.Top+5,10.7,MapPick,true,1,26);
        }
        i.Target(r,"map-physical-mini",()=>ChartReality(s,chip.Index,k),
            $"{PhysicalTitle()} · {chip.Name}  {(k<0?"":"T"+(chip.FirstDevice+k))}\n栅区或实例中心  ({b.X/1000.0:F3}, {b.Y/1000.0:F3}) μm\n点击对照版图。此实例无独立原图符号。");
    }
    void ChartMini(Ink i,AtlasState s,Rect r,bool small){
        if(s.Here.Detached&&Glass is {} m){ChartPhysicalMini(i,s.Here,s,m,r);return;}
        var root=s.Root;var ext=s.Path[s.ExpandedSystem?1:0].Extent;
        var inner=ChartPad(r,-5,-5);
        var field=ChartFit(ext,inner);
        i.Rect(r.X,r.Y,r.Width,r.Height,"#F00C1620",5,"#395469");
        i.Clip(inner);double k=field.Width/ext.Width;
        i.Transform(new(k,0,0,k,field.X-ext.X*k,field.Y-ext.Y*k));
        if(s.ExpandedSystem){
            var sys=SystemMap;i.D.DrawImage(SheetImage(sys.Data,"preview"),ext);
            if(s.Path[1].Gate>=0){
                var spot=SystemDrawing.RectOfGate(sys.Gate[s.Path[1].Gate]);
                i.Rect(spot.X,spot.Y,spot.Width,spot.Height,"",0,MapPick,1.5/k);
            }
        }else{
        if(SheetWhenReady(root,LightMode) is {} art)i.D.DrawDrawing(art.Full);
        if(s.Elsewhere is {} target&&AtLevel(target,root) is {} outer){
            var r0=ChartPad(BoundsOf(outer.Shape().Box),2/k,2/k);
            i.Rect(r0.X,r0.Y,r0.Width,r0.Height,Alpha(MapPick,.22),0,MapPick,2/k);
        }
        var src=Book[root];int mask=ChartMask(s);
        bool toggles=MapTransient||ChartMode(s)==TraceView.Toggle;
        foreach(var line in src.Wires)if(toggles?ChartFlips(s,line.Bits)>0:(Flow.ForBus(line.Bits)&mask)!=0){
            var ends=line.Segment.Ends;
            i.L(ends[0],ends[1],ends[2],ends[3],Alpha(MapTone(line.Role),.85),.82/k);
        }
        }
        i.Pop();
        var current=ChartRebase(ChartRootRegion(s),ext,field);
        var center=ChartCenter(current);
        if(current.Width<9||current.Height<7){
            i.L(center.X-10,center.Y,center.X+10,center.Y,MapPick,1.2);
            i.L(center.X,center.Y-9,center.X,center.Y+9,MapPick,1.2);
            current=new(center.X-5.5,center.Y-4.5,11,9);
        }
        i.Rect(current.X,current.Y,current.Width,current.Height,Alpha(MapPick,.115),1,MapPick,1.3);
        i.Pop();
        s.Mini=field;
        i.Target(r,"map-minimap",()=>ChartMiniPoint(s,i.Surface?.Pointer??ChartCenter(field)),
            "全局原图 · 黄色框标记观察区域。单击或拖动定位，双击返回全图。",()=>ChartHome(s));
        if(!small&&s.Path.Count>1)i.T("× "+s.Path.Count+" 层",r.Right-7,r.Bottom-19,10.8,MapPick,true,0,57,1);
    }

    string ChartItem(AtlasState s){
        var h=s.Here;
        if(h.Kind==ChartKind.Cell&&h.Place>=0&&Glass is {} m)return m.D.Chips[h.Place].Name;
        if(h.Kind==ChartKind.Logic&&h.Gate>=0&&F.Owner(h.Gate).Name=="Adder"){
            var g=F.Units[h.Gate];
            string pin=g.Kind==Kind.Or?"C"+(g.Lane+1):g.Y==h.Entrance?.Pins[2].ElementAtOrDefault(h.Bit)?"S"+h.Bit:GateShort(g.Kind);
            return pin+"   ·   N"+g.Y;
        }
        if(h.Tapped&&h.Bundle is {} wide)return Book[h.Block].Name(wide)+"  "+ChartSlots(wide,h.Bus![0]);
        if(h.Bus is {Length:>0} wires)return Book[h.Block].Name(wires)+"  ·  "+wires.Length+" bit";
        return ChartSelection(h) is {} p?Book[p.Parent].Title(p):BlockTitle(h.Block);
    }
    void ChartPanel(Ink i,AtlasState s,QuadSet? q,Rect panel){
        if(panel.Height<59||panel.Width<110)return;
        var page=s.Here;
        double x=panel.X+10,y=panel.Y+7,w=panel.Width-20;
        i.Clip(panel);
        i.Rect(panel.X,panel.Y,panel.Width,panel.Height,"#101D29");
        i.L(panel.X,panel.Top,panel.X,panel.Bottom,Line2);
        i.Target(panel,"map-panel-shield",()=>{},"");
        bool normal=s.Menu==RouteMode.None;
        bool mini=panel.Height>312;
        if(mini){
            double h=normal?Math.Clamp(panel.Height*.224,85,155):Math.Clamp(panel.Height*.16,66,110);
            ChartMini(i,s,new(x,y,w,h),false);y+=h+8;
        }
        string title=s.Menu switch{
            RouteMode.Sources=>"上游 · 谁在驱动",RouteMode.Loads=>"下游 · 谁在接收",
            RouteMode.Terminals=>"端子与位宽",RouteMode.Lineage=>"位置与实现",RouteMode.Trail=>"跟随数据",RouteMode.Samples=>"本拍信号",
            RouteMode.Writes=>"写到哪 · 本拍",RouteMode.Stops=>"条件断点",RouteMode.Legend=>"图例与精度",_=>ChartItem(s)
        };
        i.T(title,x+1,y+2,14.1,normal?MapPick:Bright,true,0,w-29);
        if(!normal||s.Rail)ChartButton(i,new(panel.Right-35,y-1,27,25),"×","close",()=>{s.Close();scene.InvalidateVisual();},"收起侧栏",false,Sub,16);
        y+=28;
        if(normal){
            string caption=C.Isolated?"C"+C.Cycle+"   "+C.Memory.ToString():C.End?"程序已结束":(F.High?$"C{C.Cycle} 组合  ":"")+C.Slots[focusStage].Label;
            i.T(caption,x+1,y,12.4,Ice,true,1,w-2);y+=24;
        }else{
            i.T(ChartItem(s),x+1,y,12.3,MapPick,false,0,w-1);y+=24;
        }
        i.L(x,y,panel.Right-10,y,Line2);
        y=ChartLaneStrip(i,s,panel,y);
        var rows=ChartRows(s).ToArray();
        double step=panel.Height>505?51:44;
        int visible=Math.Max(1,(int)Math.Floor((panel.Bottom-y-3)/step));
        bool more=visible<rows.Length;
        if(more)visible=Math.Max(1,(int)Math.Floor((panel.Bottom-y-34)/step));
        s.Scroll=Math.Clamp(s.Scroll,0,Math.Max(0,rows.Length-visible));
        for(int k=s.Scroll;k<Math.Min(rows.Length,s.Scroll+visible);k++){
            var line=rows[k];var r=new Rect(x-2,y+2,w+4,step-3);
            bool hover=i.Over(r)&&line.Select!=null;
            if(hover)i.Rect(r.X,r.Y,r.Width,r.Height,Lift,4);
            i.T(line.Label,x+3,y+3,12.6,line.Ink,true,0,w-(line.Select!=null?20:4));
            if(line.Select!=null)i.T("›",r.Right-9,y+1,14.4,hover?Bright:line.Ink,true,0,13,.5);
            i.T(line.Detail,x+3,y+step*.47,11.6,Sub,false,0,w-4);
            i.Target(r,"map-action-"+(line.Key!=""?line.Key:k),line.Select??(()=>{}),line.Hint!=""?line.Hint:line.Label+"\n"+line.Detail);
            y+=step;
        }
        if(rows.Length==0)i.T("此处没有可确认的端子",x+1,y+9,12.1,Sub,false,0,w);
        if(more){
            double foot=panel.Bottom-31;
            i.Rect(panel.Left,foot,panel.Width,31,"#101D29");
            i.T($"{s.Scroll+1}–{s.Scroll+visible} / {rows.Length}",x+2,foot+6,11.5,Sub,true,1,w-75);
            ChartButton(i,new(panel.Right-85,foot,34,28),"‹","prev",()=>{s.Scroll=Math.Max(0,s.Scroll-visible);scene.InvalidateVisual();},"上一页",false,Ice,16);
            ChartButton(i,new(panel.Right-46,foot,34,28),"›","next",()=>{s.Scroll+=visible;scene.InvalidateVisual();},"下一页",false,Ice,16);
        }
        i.Pop();
    }
}

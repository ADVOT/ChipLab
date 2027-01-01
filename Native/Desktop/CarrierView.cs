using ChipLab.Silicon;
using System.Windows.Media.Media3D;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    readonly CarrierCamera carrier=new();
    bool AtCarrier=>tier==1&&Glass?.Substrate!=null;
    static string Identity(string key)=>key switch{
        "cpu"=>"MIPS  ·  SINGLE","pipe"=>"MIPS  ·  PIPELINE","corex"=>"MIPS  ·  SYSTEM S",
        "pipex"=>"MIPS  ·  SYSTEM P","cache"=>"LRU  ·  4 WAY","bank"=>"RAM  ·  FF",
        "mx1"=>"MIPS  ·  SOC S","mx5"=>"MIPS  ·  SOC P",_=>key.ToUpperInvariant()
    };
    void CarrierSync(Micro m,Carrier model){
        if(carrier.Assembly!=model){
            if(m.Trace is not (TraceView.Toggle or TraceView.Dependency))m.Trace=TraceView.Dependency;
            carrier.Build(model,Identity(m.D.Key));
            if(m.SiteId>0)carrier.Select(m.SiteId);
        }
        board.View.Visibility=Visibility.Collapsed;
        ColourPins(m);
    }
    string? PinShade(Micro m,PadSite pad){
        if(pad.Supply)return null;
        int n=pad.Net;
        bool flipped=m.V[n]!=m.Old[n];
        return m.Trace switch{
            TraceView.Toggle=>HasReference(m)&&flipped?(m.V[n]==1?UpTint:DownTint):null,
            TraceView.Dependency=>(m.S.Depend[n]&DisplayMask)!=0?DependencyShade(m.S.Depend[n]):null,
            _=>null};
    }
    void ColourPins(Micro m){
        carrier.Signal(m.Expose(m.FieldOfView(true,true),MicroStage(m),true),pad=>PinShade(m,pad));
    }
    void Pose(CarrierPose pose){
        if(!carrier.Present)return;
        carrier.SetPose(pose);SetToolbar();RefreshInspector();scene.InvalidateVisual();
    }
    void ChooseContact(int id,bool focus=false){
        if(!AtCarrier||carrier.Assembly is not {} c||Glass is not {} m)return;
        if(id<1||id>c.Pins.Length)return;
        carrier.Select(id);var t=c.Pins[id-1].Pad;
        m.AutoPick=following=false;
        m.Select(-1,n:t.Net);m.SiteId=t.Id;
        if(focus)carrier.SetPose(CarrierPose.Bond);
        ColourPins(m);SetToolbar();RefreshInspector();scene.InvalidateVisual();
    }
    void CarrierClick(Point pt,bool twice){
        int id=carrier.Pick(pt);
        if(id>0){
            ChooseContact(id);
            if(twice)OpenPad(Glass!,carrier.Active!.Pad);
        }else if(id==-2)ToggleLid();
        else if(id==-1){
            if(twice)PackageToDie(pt);
            else Pose(CarrierPose.Plan);
        }
    }
    void PackageToDie(Point pt){
        var coordinate=carrier.DiePoint(pt);
        double pixelsPerNm=carrier.Scale/1e6;
        if(Glass is not {Probe:{} probe} m)return;
        bool core=coordinate is {} at&&new NmRect(0,0,m.D.Width,m.D.Height).Contains((int)at.X,(int)at.Y);
        Stop();ChangeView(area,4,reset:false);
        if(Glass!=m)return;
        m.Probing=true;m.Mask|=Films.Metals;m.ShowWindows=true;
        m.DeviceMode=false;m.LayerMenu=false;m.PortFocus=-1;m.SiteId=0;m.Reset();
        if(coordinate is {} p){
            m.Frame(new Rect(0,54,Math.Max(260,scene.ActualWidth),Math.Max(210,scene.ActualHeight-100)));
            int x=(int)Math.Round(p.X),y=(int)Math.Round(p.Y);
            double span=Math.Min(m.Field.Width,m.Field.Height)/Math.Max(1e-9,pixelsPerNm);
            int r=(int)Math.Clamp(span/6,440,core?Math.Max(m.D.Width,m.D.Height)/2:probe.Side/2);
            m.FrameBox(new NmRect(x-r,y-r,x+r,y+r),.87);
        }
        SetToolbar();Sync();
    }
    string? CarrierHover(Point pt){
        int id=carrier.Pick(pt);
        if(id==-2)return "点击移开顶盖，观察键合线和探针版裸片";
        if(id==-1)return "单击俯视。双击进入带焊盘的 GDS 显微镜";
        if(id<=0||Glass is not {} m)return null;
        var pad=carrier.Assembly!.Pins[id-1].Pad;
        return PadLabel(pad)+"    "+pad.Name+"    "+ProbeLevel(m,pad)+"\n选择这条连接，双击查看对应的焊盘开口";
    }
    void CarrierCaption(Ink i){
        if(carrier.Assembly is not {} c||carrier.Active is not {} t||Glass is not {} m)return;
        var pad=t.Pad;double at=i.W-13;
        bool narrow=i.W<616;
        string heading=$"LGA  {c.Pins.Length}    /    {c.Side/1e6:0.##} mm";
        i.Rect(8,8,173,54,"#E70B141D",6);
        i.T(heading,16,13,14.2,Bright,true,1);
        i.T(carrier.Underside?"底面    ·    镜像视角":carrier.Transparent?"隐藏基板    ·    可见通孔":carrier.Open?"开盖    ·    键合线与裸片":"定制封装    ·    设计值",16,36,12.3,Sub);
        void Button(string title,string id,Action pick,bool active=false){
            double w=title.Length*13+22;
            if(at-w<185)return;at-=w+5;
            var r=new Rect(at,12,w,30);
            i.Rect(r.X,r.Y,w,r.Height,active?"#163E40":i.Over(r)?Line2:Pane,5,active?"#347A73":Line);
            i.T(title,r.X+w/2,r.Y+5.5,12.6,active?Mint:Bright,true,0,w-4,.5);
            i.Target(r,"carrier-"+id,pick,title);
        }
        Button("键合特写","wire",()=>Pose(CarrierPose.Bond),carrier.Mode==CarrierPose.Bond);
        Button("透视","xray",()=>Pose(carrier.Transparent?CarrierPose.ThreeQuarter:CarrierPose.Through),carrier.Transparent);
        Button("底面","back",()=>Pose(CarrierPose.Bottom),carrier.Underside);
        Button("俯视","top",()=>Pose(CarrierPose.Plan),carrier.Mode==CarrierPose.Plan);
        Button("复位","fit",()=>Pose(CarrierPose.ThreeQuarter));
        var datum=carrier.Underside?carrier.Project(t,true):carrier.Open?carrier.Project(t,false):carrier.Project(CarrierMesh.PointAt(t.Land,0));
        string pin=$"{PadLabel(pad)}  {pad.Name}    {ProbeLevel(m,pad)}";
        if(i.W>225&&i.H>210&&datum.X>=0&&datum.X<i.W&&datum.Y>40&&datum.Y<i.H-43){
            double w=Math.Min(i.W-26,Math.Clamp(pin.Length*8.6+18,123,266)),h=27;
            double x=Math.Clamp(datum.X<i.W/2?datum.X-w-25:datum.X+25,13,i.W-w-13);
            double y=Math.Clamp(datum.Y<i.H/2?datum.Y-55:datum.Y+26,67,i.H-h-45);
            var link=new Rect(x,y,w,h);
            i.Circle(datum.X,datum.Y,6,"","#FFF0A6",1.6);
            i.Circle(datum.X,datum.Y,2.1,"#FFF0A6");
            i.L(datum.X,datum.Y,x+(datum.X<x?0:w),y+h*.5,Gold);
            i.Rect(x,y,w,h,"#F0141E29",4,Gold);i.T(pin,x+9,y+5,12.4,Gold,true,1,w-18);
            i.Target(link,"carrier-contact",()=>OpenPad(m,pad),"在真实 GDS 中放大 "+PadLabel(pad));
        }
        double y0=i.H-38;
        i.Rect(0,y0-4,i.W,42,"#E40A121B");
        i.T(narrow?pin:"拖动旋转    ·    Shift 拖动平移    ·    滚轮缩放    ·    双击触点进入 GDS",13,y0+8,12.3,Sub,true,0,Math.Max(40,i.W-147));
        double range=99/carrier.Scale;
        double pow=Math.Pow(10,Math.Floor(Math.Log10(range)));
        double mm=pow*(range/pow>=5?5:range/pow>=2?2:1);
        double length=mm*carrier.Scale;
        i.L(i.W-length-18,y0+23,i.W-18,y0+23,Ice,1.2);
        foreach(double x0 in new[]{i.W-length-18,i.W-18})i.L(x0,y0+19,x0,y0+26,Ice);
        i.T(mm>=1?$"{mm:0.#} mm":$"{mm*1e3:0.#} µm",i.W-18,y0+1,11.8,Ice,true,1,113,1);
    }

    void CarrierPanel(Micro m,Carrier c){
        if(carrier.Active is not {} branch)return;
        var pad=branch.Pad;int n=pad.Net;
        Small("L1    /    定制 LGA 载板",Ice);Head($"{PadLabel(pad)}    {pad.Name}");
        Pair(pad.Supply?"供电网络":pad.Direction=="INPUT"?"输入电平":"输出电平",ProbeLevel(m,pad),Mint);
        Pair("顶层网络","N"+n+"    ↗",Ice,true,"在物理端子图中查看",TerminalView);
        string activity=pad.Supply?"电源参考":!HasReference(m)?"首帧 · 无前一样本":m.V[n]!=m.Old[n]?"本次发生翻转":"本次未翻转";
        Pair("值的变化",activity,Gold,false);
        Pair("数据依赖",(m.S.Depend[n]&DisplayMask)!=0?ScopeName:"当前未标记",Sub,false);
        int id=pad.Id,total=c.Pins.Length;
        Dual("上一脚","下一脚",()=>ChooseContact(id==1?total:id-1),()=>ChooseContact(id%total+1));
        Op("搜索触点与信号",ContactIndex,"search");
        Op("进入 "+PadLabel(pad)+" 开口",()=>OpenPad(m,pad),"probe",true);
        Section("从底面到裸片");
        Pair("触点分布",PadSide(pad)+"侧   ·   第 "+(branch.Row+1)+" 行",Bright,false);
        Pair("触点直径",Um(c.Size.Land)+" µm");
        Pair("通孔直径",Um(c.Size.Via)+" µm");
        Pair("载板走线",Um(branch.Length)+" µm");
        Pair("金线长度",Um(c.WireLength)+" µm");
        Pair("芯片开口",Um(pad.Window.Width)+" × "+Um(pad.Window.Height)+" µm");
        Pair("片上引线",Um(pad.Length)+" µm");
        Op("查看坐标与约束",CarrierFacts,"layers");
        Section("信号与版图");
        bool flip=m.Trace==TraceView.Toggle;
        Dual(flip?"数据依赖":"✓ 数据依赖",flip?"✓ 实际翻转":"实际翻转",
            ()=>CarrierTrace(m,TraceView.Dependency),()=>CarrierTrace(m,TraceView.Toggle));
        TextLine(flip?"橙 0→1，蓝 1→0。"+Samples(m)+"。金白标示选中触点。":ScopeName+"，按阶段着色。金白标示选中触点。",Sub,12.5);
        if(area==Area.Cpu){
            Pair("取指 PC",Hex(F.Pc,4));Pair("指令字",Hex(F.Instruction));
        }else Pair("缓存状态",CacheStatus,Gold,false);
        Op("查看功能分区",()=>ChangeView(area,2),"layers");
        Op("进入四层联动",QuadToggle,"probe");
        TextLine("载板几何已核对。触点值取自核心端口，未计算外部负载和传播延迟。",Dim,12.1);
        if(c.PinLimitReview)TextLine("超过参考指南的 256 根常规数量，需专项装配评审。",Gold,12.1);
    }
    void CarrierTrace(Micro m,TraceView view){
        m.Trace=view;ColourPins(m);RefreshInspector();scene.InvalidateVisual();
    }
    void ContactIndex(){
        if(carrier.Assembly is not {} c||Glass is not {} m)return;
        var page=Sheet("封装触点    /    LGA "+c.Pins.Length,
            "按触点号、信号名或网络号筛选。选择后定位到金线及其裸片开口。",735,686);
        var box=new TextBox{FontFamily=Fixed,FontSize=14,ToolTip="P001 / clk / N123"};
        var tally=Txt("",12.4,Sub,true);
        var matches=new StackPanel();var table=new ScrollViewer{Content=matches,Height=414,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        page.Children.Add(box);page.Children.Add(tally.Margin(0,10));page.Children.Add(table.Margin(0,7));
        CarrierBranch[] results=[];
        void Pick(int id){CloseSheet();ChooseContact(id,true);}
        void Filter(){
            string text=box.Text.Trim();
            results=c.Pins.Where(x=>PadLabel(x.Pad).Contains(text,StringComparison.OrdinalIgnoreCase)||
                x.Pad.Name.Contains(text,StringComparison.OrdinalIgnoreCase)||("N"+x.Pad.Net).Equals(text,StringComparison.OrdinalIgnoreCase)).ToArray();
            matches.Children.Clear();table.ScrollToTop();tally.Text=$"{results.Length} / {c.Pins.Length}    ·    从西北角沿逆时针编号    ·    俯视";
            foreach(var pin in results){
                var t=pin.Pad;
                var row=GridOf([79,-1,92,97,79,30],[0]);
                row.Add(Txt(PadLabel(t),13.2,Gold,true,true));
                row.Add(Txt(t.Name,13.2,Bright,true,true),1);
                row.Add(Txt(t.Supply?"POWER":t.Direction,12.7,Sub,true,true),2);
                row.Add(Txt(PadSide(t)+"   /   "+(pin.Row+1),12.6,Sub),3);
                row.Add(Txt(ProbeLevel(m,t),12.8,Ice,true,true),4);
                row.Add(Txt("↗",13,Sub),5);
                var button=Btn("",()=>Pick(t.Id),tip:t.Name);
                button.Content=row;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                matches.Children.Add(button.Margin(0,0,7,4));
            }
        }
        box.TextChanged+=(_,_)=>Filter();
        box.KeyDown+=(_,e)=>{if(e.Key==Key.Enter&&results.Length==1){e.Handled=true;Pick(results[0].Id);}};
        Filter();box.Focus();
    }
    void CarrierFacts(){
        if(carrier.Active is not {} t||carrier.Assembly is not {} c)return;
        var page=Sheet(PadLabel(t.Pad)+"    /    "+t.Pad.Name,
            "顶视坐标，原点在载板中心。X 向右，Y 向上。底部视角水平镜像，编号保持不变。",795);
        string Coord(int[] p)=>$"{p[0]/1000d:N3}  ,  {p[1]/1000d:N3}   µm";
        DocLine(page,"裸片开口",Coord(t.Source));
        DocLine(page,"键合指",Coord(t.Finger));
        DocLine(page,"薄膜走线",string.Join("    →    ",t.Path.Skip(1).SkipLast(1).Select(Coord)));
        DocLine(page,"过孔与触点",Coord(t.Land));
        DocLine(page,"导线与弧高",$"金线直径 {c.Size.Wire/1000} µm，最高点距键合面 {c.Profile.Max(p=>p[1])/1000d:0.###} µm。");
        DocLine(page,"几何复核",$"从 GDS 反查 {c.Pins.Length} 条连接。顶层独立铜区间距至少 {c.MinTopGap/1000} µm，底部触点间距至少 {c.MinLandGap/1000} µm。");
        DocLine(page,"三维结构","触点经填充过孔到达顶部导线、键合指和金线，接入探针版的 76/20 开口。两份 GDS 独立存放，Z 高度按本项目设计。");
        DocLine(page,"验证边界","无 I/O 缓冲、ESD、密封环与切割道。未验证外部电气特性、热与机械可靠性、工厂装配或量产条件。",Gold);
        if(c.PinLimitReview)DocLine(page,"装配评审","超过 EUROPRACTICE 常规 256 根键合线的限制。",Gold);
        DocLine(page,"芯片版图",c.Frame.Die.Report.Gds[..28]+"…");
        DocLine(page,"裸片及焊盘",c.Frame.Hash[..28]+"…");
        DocLine(page,"载板几何",c.Hash[..28]+"…");
        SheetLink(page,"键合特写","定位当前触点的键合线和裸片开口。",()=>{CloseSheet();Pose(CarrierPose.Bond);});
    }
}

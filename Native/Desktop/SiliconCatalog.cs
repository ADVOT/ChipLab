using ChipLab.Silicon;
using System.Text.Json;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    bool CheckNetStop(){
        if(ChartCheckStop())return true;
        foreach(var (id,m) in scopes){
            if((m.Break<0&&m.Watches.Count==0)||m.S.F!=F||m.Revision==F.Revision||F.ClockCount==0)continue;
            int n=m.Break;byte before=n>=0?m.S.Signals[n]:(byte)0;
            var prior=m.Watches.Select(w=>w.Read(m.D,m.S.Signals)).ToArray();
            m.S.Compute();m.Revision=F.Revision;m.LastScope=-1;m.Wave=null;
            for(int j=0;j<m.Watches.Count;j++){
                var w=m.Watches[j];string? change=w.Changed(m.D,prior[j],w.Read(m.D,m.S.Signals));
                if(change==null)continue;
                Stop();
                if(m==Glass){
                    m.AutoPick=following=false;m.Select(w.Cell,w.Mos);
                    if(quad is {} q){q.Anchor=-1;q.ShowLocal=q.Chase=true;if(volume?.M==q.Inside)volume.Chase=true;}
                    else if(RealLayer){m.FrameBox(m.D.Chips[w.Cell].Bounds);m.DeviceMode=true;m.Mask=Films.Local;}
                    int u=UnitFor(m,w.Cell);if(u>=0)ChooseCell(u,true);
                }
                Notify($"{id}    T{w.Id(m.D)}   {change}   ·   触发器件断点");
                return true;
            }
            if(n<0||before==m.S.Signals[n])continue;
            Stop();Notify($"{m.D.Report.Top}    {m.D.Nets[n]}   {before} → {m.S.Signals[n]}   ·   触发翻转断点");
            return true;
        }
        return false;
    }
    void LayoutCatalog(string initial=""){
        var m=Glass;
        if(m==null){Notify(MissingDie);return;}
        var d=m.D;
        var p=Sheet("版图索引   /   "+d.Report.Top,"按实际实例名、模块路径、单元类型或线网名检索。T 编号按版图行及器件顺序分配，仅对这份 GDS 有效。",720,730);
        var input=new TextBox{Text=initial,FontSize=14,FontFamily=Fixed};
        p.Children.Add(input);
        var result=new StackPanel();
        p.Children.Add(result);
        string[]? owner=null;
        void Results(){
            result.Children.Clear();
            string term=input.Text.Trim();
            if(term==""){
                SectionLabel(result,$"{d.Report.Instances:N0} 个实例   ·   {d.Report.Transistors:N0} 只 MOS");
                var index=new Dictionary<string,(int Count,int Transistors,int First)>();
                foreach(var (j,c) in d.Chips.Index()){
                    int u=m.S.UnitOf[j];
                    string id=PathLabel(m,j);
                    if(u>=0){
                        var part=F.Owner(u);
                        while(part.Parent.Owner!=null)part=part.Parent.Owner;
                        id=part.Label!=""?part.Label:part.Name;
                    }else if(m.S.ProgramIndex[j]>=0)id="IM  /  串行装载与保持";
                    else if(id.StartsWith("缓冲"))id="互连缓冲";
                    var total=index.GetValueOrDefault(id,(0,0,j));
                    index[id]=(total.Item1+1,total.Item2+c.M.Mos.Length,total.Item3);
                }
                foreach(var (key,a) in index.OrderByDescending(e=>e.Value.Transistors)){
                    var chip=d.Chips[a.First];
                    SheetLink(result,key,$"{a.Count:N0} 个实例     ·     {a.Transistors:N0} MOS     ·     定位 {chip.Name}",()=>{CloseSheet();EnterMicro(a.First);});
                }
                SectionLabel(result,"标准单元库");
                foreach(var lib in d.Header.Library)
                    SheetLink(result,lib.Name,$"{lib.Mos.Length} MOS   ·   {Um(lib.Width)} × {Um(lib.Height)} μm",()=>input.Text=lib.Name);
                return;
            }
            bool Yes(string s)=>s.Contains(term,StringComparison.OrdinalIgnoreCase);
            if(term.StartsWith('T')||term.StartsWith('t')){
                if(int.TryParse(term.AsSpan(1),out var n)&&d.LocateDevice(n) is int a&&a>=0){
                    var c=d.Chips[a];var t=c.M.Mos[n-c.FirstDevice];
                    SheetLink(result,$"T{n}    {t.Type}    /    {c.Name}    {t.Id}",PathLabel(m,a),()=>{CloseSheet();PickChannel(n,true);},true);
                }
            }
            owner??=Enumerable.Range(0,d.Chips.Length).Select(k=>PathLabel(m,k)).ToArray();
            var chips=Enumerable.Range(0,d.Chips.Length).Where(j=>Yes(d.Chips[j].Name)||Yes(d.Chips[j].M.Name)||Yes(owner[j]))
                .OrderByDescending(j=>d.Chips[j].Name.Equals(term,StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(j=>m.S.Stages[j]!=0).ToArray();
            var wires=Enumerable.Range(0,d.Nets.Length).Where(n=>Yes(d.Nets[n]))
                .OrderByDescending(n=>d.Nets[n].Equals(term,StringComparison.OrdinalIgnoreCase)).ToArray();
            SectionLabel(result,$"线网   /   {wires.Length:N0}   ·   最多显示 24 条");
            foreach(int n in wires.Take(24))
                SheetLink(result,d.Nets[n]+"   =   "+SignalText(m,n),$"{d.Loads[n].Length} 个负载   ·   {d.NetRoutes[n].Length} 个布线图形",()=>{CloseSheet();SelectNet(m,n,true);});
            SectionLabel(result,$"实例   /   {chips.Length:N0}   ·   最多显示 48 项");
            foreach(int j in chips.Take(48)){
                var c=d.Chips[j];
                SheetLink(result,c.Name+"    /    "+c.M.Name,owner[j]+$"   ·   {c.M.Mos.Length} MOS   ·   {Um(c.X)}, {Um(c.Y)} μm",()=>{CloseSheet();EnterMicro(j);},m.S.Stages[j]!=0);
            }
        }
        input.TextChanged+=(_,_)=>Results();
        input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){CloseSheet();DoSearch(input.Text);e.Handled=true;}};
        Results();input.Focus();input.SelectAll();
    }
    void FanoutList(Micro m,int net){
        var d=m.D;
        var p=Sheet("下游引脚    /    "+d.Nets[net],"点击下游单元，版图保留当前线网高亮。",670,650);
        foreach(int j in d.Loads[net]){
            var c=d.Chips[j];
            string pins=string.Join(" · ",c.M.InPins.Where(k=>c.Nets[k]==net).Select(k=>c.M.Pins[k]));
            SheetLink(p,c.Name+"."+pins+"    /    "+c.M.Name,PathLabel(m,j),()=>{CloseSheet();LockGlass(m,j,net:net,zoomIn:true);});
        }
    }
    void PhysicalReport(){
        var m=Glass;if(m==null)return;
        var d=m.D;var info=d.Report;
        var p=Sheet("物理验证   /   "+info.Top,"统计只对应下列文件摘要。外观封装是结构示意。这里单独核对一个物理模块，不含板间连线、焊盘环及实际封装。检查结果不能保证可交付制造。",780,738);
        DocLine(p,"GDSII · SHA-256",info.Gds);
        DocLine(p,"DEF · SHA-256",info.Def);
        DocLine(p,"RTL · SHA-256",info.RtlSha);
        DocLine(p,"Logisim · SHA-256",info.LogisimSha);
        SectionLabel(p,"几何与电气追溯");
        DocLine(p,"实际 MOS",$"{info.Nmos:N0} NMOS  +  {info.Pmos:N0} PMOS，包括 {info.DecapMos:N0} 个去耦器件。");
        DocLine(p,"器件提取",$"{info.GateNetworkMatches:N0} 个器件与 PDK SPICE 对应，逐主单元比较栅、体、可交换源漏、类型和 W/L。",Mint);
        DocLine(p,"跨层导通图",$"{info.RoutingRectangles:N0} 个布线图形和 {info.Nets:N0} 条线网。金属与通孔连通性检查 {info.WireCheck}。",Mint);
        string path=Path.Combine(App.Evidence,d.Key+".validation.json");
        if(File.Exists(path)){
            using var file=JsonDocument.Parse(File.ReadAllBytes(path));var r=file.RootElement;
            if(r.GetProperty("gds").GetString()==info.Gds&&r.GetProperty("atlas").GetString()==d.Hash){
                SectionLabel(p,"独立检查");
                foreach(var row in r.GetProperty("items").EnumerateArray()){
                    string result=row.GetProperty("status").GetString()!;
                    DocLine(p,row.GetProperty("name").GetString()!,result+"   ·   "+row.GetProperty("detail").GetString()!,result=="PASS"?Mint:Gold);
                }
                DocLine(p,"约束",r.GetProperty("timingNote").GetString()!,Ice);
            }else DocLine(p,"报告已过期","版图摘要不一致，未使用旧结论。",Gold);
        }else DocLine(p,"验证记录","尚未载入匹配的验证报告。",Gold);
        SectionLabel(p,"运行精度");
        DocLine(p,"数字逻辑","底版端口与状态位作为输入，按实际布线求值，逐位核对门输出、D 端与输出端口。");
        DocLine(p,"传播观察","δ 模型令输入与 Q 同时启动。SDF 模型按提取的接收端、门延时和时钟树到达时间回放。均不模拟板外延时或动态电压。");
        DocLine(p,"晶体管","开关表来自 PDK 器件连接和稳定数字驱动。触发器用当前 Q 约束保持状态，局部无驱动的源漏岛标 Z。未对全部动态状态做 SPICE 瞬态验证。");
    }
}

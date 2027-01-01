using System.Text.Json;
using System.Text.RegularExpressions;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void SearchDialog(){
        var panel=Sheet("查找电路", "可按元件名、信号名、坐标、层级路径或编号查找。输入 M123、U80 或 N243 可直达对应器件、单元或网络。",732,728);
        var box=new TextBox{FontSize=14.8,FontFamily=Fixed};
        panel.Children.Add(box);
        var list=new StackPanel();panel.Children.Add(list);
        var drawn=C.Piped?F.Cpu.Drawn().ToHashSet():null;
        var labels=drawn==null?[]:F.Cpu.Parts.Where(p=>p.Name=="Tunnel").Select(p=>p.Label).Distinct().ToArray();
        var indices=F.Source.Parts.Where(p=>p.Name!="Text"&&(drawn==null||p.Parent!=F.Cpu||
            p.Name!="Tunnel"||drawn.Contains(p))).Select(p=>(p,words:p.SheetPath()+" "+p.Path+" "+p.Title+" "+Breadcrumb(p.Parent)+" "+PartName(p))).ToArray();
        void Update(){
            list.Children.Clear();string s=box.Text.Trim();
            if(Regex.IsMatch(s,@"^[mMuUnN]\d+$")){
                SheetLink(list,"直达 "+s.ToUpperInvariant(),"输入全机编号，按 Enter 打开。",()=>{CloseSheet();FindMos(s);},false,"CPU");
            }
            ModuleResults(list,s);
            if(s.Length>0)foreach(var name in labels.Where(n=>n.Contains(s,StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(n=>n.Equals(s,StringComparison.OrdinalIgnoreCase)).Take(6)){
                if(F.Cpu.SignalPin(name) is not {} src)continue;
                var bits=src.Part.Pins[src.Index];
                SheetLink(list,name+"   ·   "+bits.Length+" bit",src.Part.Title+"   /   "+BusText(bits),
                    ()=>{CloseSheet();LocateSignal(F.Cpu,name);},false,"probe");
            }
            var terms=s.Split(' ',StringSplitOptions.RemoveEmptyEntries);
            var matches=indices.Where(q=>s.Length==0?q.p.Child!=null:terms.All(key=>q.words.Contains(key,StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(q=>s!=""&&q.p.Label.Equals(s,StringComparison.OrdinalIgnoreCase)).ThenByDescending(q=>q.p.Parent==circuit)
                .ThenByDescending(q=>q.p.Child!=null).ThenByDescending(q=>Flow.Live(q.p)).ToArray();
            SectionLabel(list,$"{matches.Length} 个匹配项"+(matches.Length>50?"，先显示前 50 个":""));
            if(s==""){
                if(!C.Isolated)SheetLink(list,"CPU  /  顶层",F.Cpu.SheetFile().Original,()=>{CloseSheet();Enter(F.Cpu);});
                SheetLink(list,"Cache  /  顶层",F.Cache.File.Original,()=>{CloseSheet();Enter(F.Cache);});
            }
            foreach(var item in matches.Take(50)){
                var p=item.p;
                string text=p.Title+"     "+PartName(p);
                string suffix=Breadcrumb(p.Parent)+"    ("+p.Shape().Pos[0]+", "+p.Shape().Pos[1]+")";
                SheetLink(list,text,suffix,()=>{CloseSheet();if(p.Name=="MemoryLink")Enter(F.Cpu,F.Cpu.Sub("DM"));else if(s==""&&p.Child!=null)Enter(p.Child);else Enter(p.Parent,p);},false,"probe");
            }
        }
        box.TextChanged+=(_,_)=>Update();box.Loaded+=(_,_)=>box.Focus();
        box.KeyDown+=(_,e)=>{if(e.Key==Key.Enter&&list.Children.OfType<Button>().FirstOrDefault() is Button first){
            e.Handled=true;first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }};
        Update();
    }
    void DeviceAtlas(){
        var panel=Sheet("全机晶体管索引","编号属于当前整机，切换架构会改变编号。任意编号都可直接访问。重复存储单元共享模板，各自具有独立的端子连接。",750,742);
        var root=new StackPanel();
        var head=GridOf([-1,0],[-1]);var find=new TextBox{Text="M"+Math.Max(1,mos),FontFamily=Fixed,FontSize=15};
        void Seek(){
            string text=find.Text;CloseSheet();FindMos(text);
        }
        head.Add(find);head.Add(Btn("定位",Seek,"search",accent:true).Margin(8),1);
        find.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Seek();}};
        panel.Children.Add(head);
        panel.Children.Add(root);
        var scroll=(ScrollViewer)panel.Parent;
        void Group(Block? b,int offset=0){
            root.Children.Clear();
            void AddModule(Block q){
                string text=BlockTitle(q)+"  /  "+q.Name;
                var activity=Enumerable.Range(q.First,q.End-q.First).Count(index=>Flow.Live(Flow.Units[index]));
                string extra=$"M{F.MosOf(q.First)} – M{F.MosOf(q.End)-1}     ·     {F.CountMos(q):N0} 只     ·     {activity:N0} 个路径单元";
                SheetLink(root,text,extra,()=>Group(q));
            }
            if(b==null){
                SectionLabel(root,$"共 {F.Design.MosCount:N0} 只 MOS  /  {F.Units.Length:N0} 个标准单元");
                if(!C.Isolated)AddModule(F.Cpu);AddModule(F.Cache);
                if(F.Source.Adapter is Part bridge&&bridge.Count>0)SheetLink(root,"MemoryLink   /   访存桥接",$"M{F.MosOf(bridge.First)} – M{F.MosOf(bridge.End)-1}",()=>{CloseSheet();FromPart(bridge);});
                foreach(var d in Cells.All){
                    int k=Array.FindIndex(F.Units,u=>u.Kind==d.Kind);if(k<0)continue;
                    int count=F.Units.Count(u=>u.Kind==d.Kind);
                    SheetLink(root,d.Label+"   /   "+d.Kind,$"{count:N0} 个单元    ×    {d.Count} 只    ·    {d.Formula}",()=>{CloseSheet();ShowCell(k);},false,"CPU");
                }
            }else{
                root.Children.Add(Btn("上一级",()=>Group(b.Owner?.Parent),"back",flat:true).Margin(0,7));
                SectionLabel(root,Breadcrumb(b));
                var parts=b.Parts.Where(p=>p.Count>0).OrderBy(p=>p.First).ToArray();
                void NextPage(){
                    var g=GridOf([0,-1,0],[-1]);
                    if(offset>0)g.Add(Btn("上一页",()=>Group(b,offset-40),"back"));
                    g.Add(Txt($"{offset+1} — {Math.Min(offset+40,parts.Length)} / {parts.Length}",12,Sub).Margin(12),1);
                    if(parts.Length>offset+40)g.Add(Btn("下一页",()=>Group(b,offset+40),"right"),2);
                    root.Children.Add(g.Margin(0,8));
                }
                if(parts.Length>40)NextPage();
                foreach(var part in parts.Skip(offset).Take(40)){
                    if(part.Child!=null){AddModule(part.Child);continue;}
                    string label=part.Title+"   ("+part.Shape().Pos[0]+", "+part.Shape().Pos[1]+")";
                    string text=$"M{F.MosOf(part.First)} – M{F.MosOf(part.End)-1}     ·     {F.CountMos(part):N0} 只     ·     {Flow.Counts[part.Id]} 个路径单元";
                    SheetLink(root,label,text,()=>{CloseSheet();FromPart(part);},false,"CPU");
                }
                if(parts.Length>40)NextPage();
            }
            scroll.ScrollToTop();
        }
        Group(null);
    }
    void Fanout(int signal){
        var loads=new List<(int Index,int Pin)>();
        for(int k=0;k<F.Units.Length;k++){
            var u=F.Units[k];for(int p=0;p<u.Design.InputCount;p++)if(u.Input(p)==signal)loads.Add((k,p));
        }
        var sheet=Sheet($"N{signal}   /   输出去向",$"电平 {F.Values[signal]}   ·   共 {loads.Count:N0} 个直接负载。选择一项进入下一级标准单元。",680);
        var body=new StackPanel();sheet.Children.Add(body);
        void Page(int start){
            body.Children.Clear();
            var row=GridOf([0,-1,0],[-1]);
            if(start>0)row.Add(Btn("前 40 项",()=>Page(start-40),"back"));
            if(start+40<loads.Count)row.Add(Btn("后 40 项",()=>Page(start+40),"right"),2);
            body.Children.Add(row);
            foreach(var item in loads.Skip(start).Take(40)){
                var cell=F.Units[item.Index];var part=F.Owner(item.Index);
                SheetLink(body,"U"+(item.Index+1)+"   ·   "+cell.Design.Label+"   /   "+cell.Design.Names[2+item.Pin],part.Path,()=>{CloseSheet();ShowCell(item.Index);},false,"CPU");
            }
            if(loads.Count==0)body.Children.Add(Para("该节点可能直接到达外部输出或探针。"));
            ((ScrollViewer)sheet.Parent).ScrollToTop();
        }
        Page(0);
    }
    void ProofDialog(){
        var p=Sheet("验证   /   "+ModeName,"物理版图的 T 管号与教学开关的 M 管号属于两套实现。统计和验证范围分别列出。",757,807);
        SheetLink(p,"芯片档案    /    F7","全部核心、整片与独立模块。按缩略图查看原始 GDS、门级网表、SPICE 及九组时序裕量。",BuildsDialog,false,"CPU");
        SectionLabel(p,"工艺版图   /   SKY130A");
        void Report(Area where,string label){
            var id=where==Area.Cache?"cache":SourceId;
            SheetLink(p,label,File.Exists(Optics.FileName(id))?"查看 GDS 摘要、晶体管连接、静态时序与验证边界。":"尚未载入实测版图。",()=>{
                CloseSheet();OpenMacro(id);PhysicalReport();
            });
        }
        if(HasChip)SheetLink(p,"整片    /    "+ModeName,"CPU + Cache + 主存，含片上连线。",()=>{OpenWhole();PhysicalReport();});
        if(!C.Isolated)Report(Area.Cpu,"CPU    /    "+ModeName);
        Report(Area.Cache,"Cache    /    课上 LRU");
        SectionLabel(p,"以下为整机教学开关模型，含外部存储阵列");
        string path=Path.Combine(App.Evidence,SourceId+".audit.json");
        if(!File.Exists(path)||!proofs.TryGetValue(SourceId,out var cov)){
            p.Children.Add(Para("未找到对应的验证数据。",13,Red));return;
        }
        var report=JsonSerializer.Deserialize<AuditReport>(File.ReadAllText(path))!;
        if(report.Topology!=cov.Fingerprint||report.Switches!=F.Design.MosCount||report.Samples!=cov.Samples){
            p.Children.Add(Para("验证记录与当前网表不匹配，不能引用。",13,Red));return;
        }
        var name=C.Isolated?F.Cache.File.Original:F.Cpu.SheetFile().Original;
        var m=report;
        var check=ReadEvidence<QualificationReport>("qualification");
        var match=ReadEvidence<ReferenceReport>("reference");
        var isa=ReadEvidence<ArchitectureReport>("independent");
        var counter=new Sketch{Height=106};
        counter.Draw=i=>{
            i.Rect(0,0,i.W,105,"#14252D",8,"#295353");
            i.T("已核对教学开关的四端接线",16,14,12.9,Sub);
            i.T($"{m.BoundDevices:N0}  /  {m.Switches:N0}",16,39,22.5,Mint,true,1);
            i.T($"PMOS   {m.Pmos:N0}",i.W-17,16,12.7,Sub,false,1,0,1);
            i.T($"NMOS   {m.Nmos:N0}",i.W-17,41,12.7,Sub,false,1,0,1);
            i.Rect(16,82,i.W-32,6,"#273B4B",3);
            i.Rect(16,82,(i.W-32)*m.BoundDevices/m.Switches,6,Mint,3);
        };
        p.Children.Add(counter);
        SectionLabel(p,"01    结构与独立单元");
        DocLine(p,"源电路",name+(C.Isolated?"":"  +  "+F.Cache.File.Original)+(C.Extended?"  +  系统扩展门级电路":""));
        DocLine(p,"逐个映射",$"{m.Cells:N0} 个单元，{m.StorageBits:N0} 位时序状态。缺失 {m.MissingDevices} 只，标准单元不安全输出 {m.UnsafeOutputs} 个。");
        DocLine(p,"隔离穷举",$"{m.ValidCellTables} 种单元检查全部数字输入和触发器前态。按模板实例展开，{m.IsolatedOnAndOff:N0} 只管子各自具备导通和截止测试向量。",Mint);
        if(check!=null&&check.Topology==report.Topology){
            DocLine(p,"独立电源轨求解",$"逐实例核对 {check.DeviceConditions:N0} 个器件输入条件，覆盖 {check.BranchInstances:N0} 个互补支路。",Mint);
            DocLine(p,"局部故障注入",$"强制断开 {check.TestedStuckOpen:N0} 次，强制导通 {check.TestedStuckClosed:N0} 次。检查本支路输出的悬空或冲突，未要求故障传播到整机外部端口。");
            if(check.CpuIncludingDm!=0)DocLine(p,"处理器及接口",$"CPU 含原 DM 共 {check.CpuIncludingDm:N0} 只，访存桥 {check.MemoryBridge:N0} 只。");
            DocLine(p,"缓存及主存",$"Cache 逻辑 {check.CacheLogic:N0} 只，课上 RAM 子电路 {check.CacheRam:N0} 只。");
        }
        SectionLabel(p,"02    整机实际采样");
        DocLine(p,"两种状态都见过",$"{m.ObservedOnAndOff:N0} 只    /    {(double)m.ObservedOnAndOff/m.Switches:P1}    ·    {m.Samples:N0} 个时钟样本",Gold);
        DocLine(p,"仅见导通",$"{m.ObservedOnlyOn:N0} 只");
        DocLine(p,"仅见截止",$"{m.ObservedOnlyOff:N0} 只");
        p.Children.Add(Para("整机中有固定接线和本轮没有触发的路径。逐管接线与单元穷举通过，仍不能推断每只管在所有程序中都会翻转。",12.6,Gold).Margin(0,7));
        SectionLabel(p,"03    原版 Logisim 逐端口核对");
        if(match!=null&&match.Topology==report.Topology&&match.SourceDigest.Equals(C.Primary.File.Sha256,StringComparison.OrdinalIgnoreCase)){
            DocLine(p,"相同输入",$"{match.Clocks:N0} 拍 × {match.TerminalBuses:N0} 条端口总线，{match.KnownBits:N0} 次已知位比对，差异 {match.MismatchedPorts:N0} 项。",Mint);
            DocLine(p,"排除未知位",$"未知 X 共 {match.UnknownBits:N0} 次，错误 E 共 {match.ErrorBits:N0} 次。X 不计入匹配数。");
        }else p.Children.Add(Para(C.Extended?"Logisim 原图核对范围止于基础核。系统新增部分由独立指令参考、RTL、门级和版图电路交叉核对。":"当前网表尚未生成原版比对记录。",12.6,Gold));
        if(isa!=null&&isa.Topology==report.Topology&&isa.SampleEnd==report.Samples){
            DocLine(p,"独立参考",C.Isolated?$"检查 {isa.CacheAccesses:N0} 次访存，覆盖 {isa.DistinctAddresses:N0} 个字地址。逐拍核对命中、LRU 淘汰与计数回绕。":
                $"{isa.Programs} 个程序，共 {isa.Clocks:N0} 拍。每次提交核对 PC、指令及 32 个寄存器。末态核对所有 1,024 个内存字，完整回退 {isa.RestoredRuns} 次。");
        }
        SectionLabel(p,"模型边界");
        p.Children.Add(Para("原版 CPU 按 DM 直连对照，联机路径另以指令级参考和 Cache 访问验证。这里的开关使用理想化的静态 CMOS 模板，存储采用触发器和选择树。物理版图的标准单元、去耦、缓冲与布线另见页首的验证记录。",12.6).Margin(0,5));
        DocLine(p,"网表指纹",report.Topology);
        var verify=Btn("重新核对教学开关网表",()=>{},"audit",accent:true);
        verify.Click+=async (_,_)=>{
            var machine=F;verify.IsEnabled=false;var owner=overlay;
            verify.Content=Txt("正在逐个检查器件…",13,Coal,true);
            try{
                var result=await Task.Run(()=>(DeviceAudit.CheckAll(machine,cov),Qualification.All(machine)));
                if(overlay==owner)CloseSheet();
                Notify(result.Item1==report&&result.Item2==check?$"已核对 {report.Switches:N0} 只器件及本地故障测试，记录一致":"当前结果与已有记录不同");
            }catch(Exception e){if(overlay==owner)CloseSheet();Notify("复核失败  ·  "+e.Message);}
        };
        p.Children.Add(verify.Margin(0,16));
    }
}

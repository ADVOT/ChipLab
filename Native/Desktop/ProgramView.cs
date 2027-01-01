using ChipLab.Silicon;
using Microsoft.Win32;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    ProgramComparison? own;
    CancellationTokenSource? compareCancel;
    Task compareJob=Task.CompletedTask;
    ReplayFixture ReadTrial(int id)=>id>=0?Replays[id]:own?.View??throw new InvalidOperationException("未装入自编程序");
    bool SameTrial(int id,Computer c)=>id<0?own!.Spec.Matches(c):Replays[id].Matches(c);

    void CompareCurrent(ProgramTrial? snapshot=null){
        Stop();
        if(snapshot==null&&C.Isolated){Notify("独立 Cache 没有指令。请切到一个 CPU。");return;}
        var spec=snapshot??ProgramTrial.Snapshot(C,programName);
        var im=spec.Program;
        bool canFlat=spec.SystemCore&&new[]{"mx1","mx5"}.All(k=>File.Exists(Optics.FileName(k)));
        var page=Sheet("对照我的程序","从初始状态执行两个隔离副本，保留当前时钟、寄存器、内存和断点。",792,795);
        DocLine(page,"输入",spec.Title+"    ·    "+spec.Profile,Mint);
        DocLine(page,"机器码",$"主程序 {im.MainCount} 字    ·    处理程序 {im.HandlerCount} 字    ·    输入标识 {spec.Fingerprint[..14]}");
        if(spec.SystemCore){
            DocLine(page,"外部输入",$"每次等待 {im.WaitStates} 拍    ·    {spec.Inputs.Length} 个引脚激励时刻    ·    "+
                (im.InterruptAfter==0?"未设置提交计数中断":$"第 {im.InterruptAfter} 次提交时请求 {new ExternalPins((byte)im.IrqMask,false).Lines}"));
            if(spec.AbsoluteIRQ)page.Children.Add(Para("外部 IRQ 以当前核的绝对拍号同时送给两个核，可能打断不同指令。该实验只对比两套电路，不对绝对中断时机给出解释器验证结论。",12.8,Gold).Margin(0,8));
        }
        SectionLabel(page,"选择执行方式");
        SheetLink(page,"按课程电路执行","驱动单周期和五级电路。按提交次序核对寄存器、访存、异常和最终存储状态。",()=>RunOwn(spec,TrialMode.Teaching),true);
        SheetLink(page,"按分片网表执行","串行装入程序，核对处理器、Cache 与主存体的布线后门电路。每次有效边沿独立计算 D，核对实际 Q 和组合端口。",()=>RunOwn(spec,TrialMode.Board));
        if(canFlat)SheetLink(page,"按整片网表执行","处理器、Cache、主存与 CP0 在同一块裸片中。两颗芯片分别上电，再按真实引脚执行。",()=>RunOwn(spec,TrialMode.SoC));
        SectionLabel(page,"回放长度");
        var limits=new WrapPanel();
        foreach(int n in new[]{64,256,1024,4096})limits.Children.Add(Choice(n+" 条",n==spec.MaxCommits,
            ()=>CompareCurrent(spec with{MaxCommits=n,MaxClocks=Math.Min(25000,n*6)})).Margin(0,4,8,0));
        page.Children.Add(limits);
        page.Children.Add(Para($"每核达到 {spec.MaxCommits:N0} 条提交或 {spec.MaxClocks:N0} 拍后停止。未结束的程序只核对已提交前缀。两种网表选项检查稳态数字逻辑，时序和晶体管瞬态在 F2、F3 单独查看。",12.6,Sub).Margin(0,8));
        if(own!=null)SheetLink(page,"查看上一次结果",own.Spec.Title+"    ·    "+own.Label+"    ·    "+own.Spec.Fingerprint[..12],()=>ShowOwn(own));
        page.Children.Add(Btn("打开 300 个对照实验",()=>ReplayList(),"book",flat:true).Margin(0,7));
    }
    void RunOwn(ProgramTrial spec,TrialMode mode,int at=0){
        var panel=Sheet("正在对照程序",spec.Title+"    ·    "+spec.Profile,650);
        var view=overlay;var token=compareCancel=new CancellationTokenSource();
        var state=Para("正在准备输入…",13.7,Mint);
        panel.Children.Add(state.Margin(0,3,0,12));
        panel.Children.Add(new ProgressBar{IsIndeterminate=true,Background=B(Line),Foreground=B(Mint),Height=4,BorderThickness=new(0)});
        panel.Children.Add(Para("只运行本机副本。关闭此窗口即可取消。",12.6,Sub).Margin(0,11,0,2));
        var progress=new Progress<string>(s=>{if(overlay==view)state.Text=s;});
        compareJob=Capture();
        async Task Capture(){
            try{
                var data=await Task.Run(()=>ProgramComparison.Run(spec,App.ModelFolder,Path.Combine(App.Data,"Silicon"),
                    mode,token.Token,s=>((IProgress<string>)progress).Report(s)),token.Token);
                if(overlay!=view||token.IsCancellationRequested)return;
                compareCancel=null;
                ShowOwn(data,at);
            }catch(Exception e)when(e is IOException or ArgumentException or InvalidDataException or InvalidOperationException
                or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException){
                if(overlay!=view||token.IsCancellationRequested)return;
                if(App.Testing)throw;
                compareCancel=null;
                var note=Sheet("本次程序未完成核对",e.Message,732);
                SheetLink(note,"返回输入设置","运行中的调试器未修改。",()=>CompareCurrent(spec));
            }finally{
                if(compareCancel==token)compareCancel=null;
                token.Dispose();
            }
        }
    }
    void ShowOwn(ProgramComparison test,int at=0){
        own=test;replayPair=test.Traces;replayScored=replayId=-1;
        replayAt=Math.Clamp(at,0,Math.Max(0,test.View.Commits.Length-1));
        if(test.View.Commits.Length==0||test.Disagreement!=null||test.Results[1].Commits.Length!=test.View.Commits.Length||
            test.Results[1].Faults.Length!=test.View.Faults.Length)CompareReport();
        else ReplayPanel(-1,replayAt);
    }
    void CompareReport(){
        var test=own!;var issue=test.Disagreement;
        var spec=test.Spec;
        var p=Sheet(issue!=null?"两份执行记录出现差异":"程序核对记录",spec.Title+"    /    "+spec.Profile,840,788);
        if(issue is {} err){
            p.Children.Add(Para(err.Reason+$"    ·    第 {err.Number} 项",14.4,Gold));
            p.Children.Add(Para(err.Left+"     /     "+err.Right,15,Bright).Margin(0,7));
            var actions=new WrapPanel();p.Children.Add(actions);
            if(err.Single>0)actions.Children.Add(Btn("查看单周期 C"+err.Single,()=>ReplayJump(0,err.Single,err.Kind!="提交",false,false)).Margin(0,4,8,6));
            if(err.Pipeline>0)actions.Children.Add(Btn("查看流水线 C"+err.Pipeline,()=>ReplayJump(1,err.Pipeline,err.Kind!="提交",false,false)).Margin(0,4,8,6));
        }else if(test.Complete)DocLine(p,"结论","两种核都已停止，逐次提交和最终状态与独立解释器一致。",Mint);
        if(test.Boundary!="")p.Children.Add(Para(test.Boundary,13.1,Gold).Margin(0,6));
        DocLine(p,"方法",test.Label+(test.HasOracle?"    ·    独立指令解释器":"    ·    无完整独立指令结论"));
        DocLine(p,"输入标识",spec.Fingerprint);
        foreach(var (k,r) in test.Results.Index()){
            SectionLabel(p,k==0?"单周期":"五级流水线");
            DocLine(p,"运行",$"{r.Cycles.Timing.Length:N0} 拍    ·    {r.Commits.Length:N0} 条提交    ·    {r.Requests.Length:N0} 次访存    ·    {r.Faults.Length} 次异常或中断    ·    "+(r.Drained?"已排空":"在上限暂停"));
            if(r.Requests.Length>0&&spec.Linked)DocLine(p,"Cache",$"命中 {r.Requests.Count(v=>v[4]==1)} 次    ·    写入 {r.Requests.Count(v=>v[0]!=0)} 次");
            if(r.Physical is {} meter){
                DocLine(p,"上电与采样",$"{meter.Key}    /    串行移位 {meter.Serial:N0} 次    ·    {meter.Stored:N0} 个 Q    ·    {meter.Samples:N0} 次采样    ·    {meter.Comparisons:N0} 次核对");
                DocLine(p,"GDSII",meter.Gds);
            }
            if(r.Faults.Length>0){
                int core=k;
                for(int j=0;j<Math.Min(5,r.Faults.Length);j++){
                    var row=r.Faults[j];int tick=r.Cycles.Faults[j];
                    SheetLink(p,Asm.FaultName(row[0])+"    ·    C"+tick,"EPC "+Asm.Hex(row[2])+"    →    "+Asm.Hex(row[3]),()=>ReplayJump(core,tick,true,false,false));
                }
            }
        }
        if(test.Complete){
            var r=test.Results[0];
            DocLine(p,"核对范围",$"每次提交核对 PC、机器码和 32 个通用寄存器。另核对实际访存、{r.RAM.Length:N0} 个主存字"+(spec.SystemCore?"、CP0、TLB 与替换状态。":"。"));
        }
        p.Children.Add(Para("程序源码、机器码、输入时刻、逐核时钟、提交序列和终态可以一起导出。提交表中的地址与机器码为十六进制。",12.6,Sub).Margin(0,10));
        var rowbox=new WrapPanel();p.Children.Add(rowbox);
        if(issue==null&&test.View.Commits.Length>0&&test.Results[1].Commits.Length==test.View.Commits.Length&&test.Results[1].Faults.Length==test.View.Faults.Length)
            rowbox.Children.Add(Btn("返回逐次提交",()=>ReplayPanel(-1,replayAt),"back").Margin(0,3,6,3));
        rowbox.Children.Add(Btn("导出 ZIP",SaveTrial,accent:true).Margin(0,3,6,3));
        rowbox.Children.Add(Btn("选择执行方式",()=>CompareCurrent(spec)).Margin(0,3,6,3));
        if(!C.Isolated&&!spec.Matches(C))rowbox.Children.Add(Btn("对照当前程序",()=>CompareCurrent()).Margin(0,3,6,3));
        rowbox.Children.Add(Btn("换实验",()=>ReplayList(replayGroup,replayPage),flat:true).Margin(0,3,6,3));
    }
    void SaveTrial(){
        var run=own!;var d=new SaveFileDialog{Filter="执行记录 ZIP|*.zip",FileName="ChipLab-"+run.Spec.Fingerprint[..12]+".zip",OverwritePrompt=true};
        if(d.ShowDialog(this)!=true)return;
        try{
            using var storage=new MemoryStream();run.Export(storage);
            File.WriteAllBytes(d.FileName,storage.ToArray());Notify("已保存两核记录");
        }catch(Exception ex)when(ex is UnauthorizedAccessException or IOException){Sheet("无法保存执行记录",ex.Message);}
    }

    void JumpOwn(int core,int cycle,bool issue,bool table,bool cache,bool quadView,bool approved=false){
        var spec=own!.Spec;
        var how=core==0?Mode.Single:Mode.Pipeline;
        if(!approved&&(!spec.Matches(C)||machines.TryGetValue((how,spec.Memory,spec.SystemCore),out var parked)&&!spec.Matches(parked))){
            var p=Sheet("定位到上一次对照的输入","当前程序、存储模式或引脚计划和本次结果不同。",700);
            SheetLink(p,"载入对照输入并定位",$"{spec.Title}    /    {spec.Profile}    ·    C{cycle}。若源码不同，将重置该版本的两个核。所选核使用对照时的引脚计划。",
                ()=>JumpOwn(core,cycle,issue,table,cache,quadView,true));
            SheetLink(p,"返回对照记录","不修改调试器。",()=>ShowOwn(own!,replayAt));return;
        }
        Stop();CloseSheet();
        if(!spec.SystemCore)path=spec.Memory;
        if(C.Isolated||C.Extended!=spec.SystemCore||C.F.Source.Memory!=spec.Memory)SetProfile(spec.SystemCore);
        if(C.Mode!=how)Switch(how);
        if(!spec.SameProgram(C))LoadProgram(spec.Program,spec.Title);
        if(!spec.Matches(C)){C.Load(spec.Program);spec.Supply(C);}
        if(!spec.Matches(C))throw new InvalidDataException("定位前程序或引脚不符");
        if(cycle<1||cycle>own.Results[core].Cycles.Timing.Length)throw new ArgumentOutOfRangeException(nameof(cycle));
        C.Seek(cycle-1);C.JumpScope(issue?3:4);
        if(C.Cycle!=cycle||!C.Slots.Select(v=>v.Token).SequenceEqual(own.Results[core].Cycles.Timing[cycle-1].Tokens))
            throw new InvalidDataException("定位时指令序号不符");
        if(spec.SystemCore)ShowSystem();else ChangeView(Area.Cpu,2);
        Sync(true);
        if(table&&spec.SystemCore){
            SelectPart(F.SystemBus!.Section("DTLB"));
            if(quadView){
                int net=F.SystemBus["tlb_set"][0],u=F.Drivers[net];QuadToggle();
                if(quad is {} q&&u>=0){int cell=q.Main.S.PickOf(u);if(cell>=0)QuadChoose(cell);else{QuadClose();GateMap(F.Owner(u),u);}}
            }
        }else if(cache&&spec.Linked){
            ChangeView(Area.Cache,2);if(quadView)QuadToggle();
        }else if(quadView)QuadToggle();
        SetToolbar();Sync(true);
        Notify($"自编程序    ·    {ModeName} C{cycle:D2}    ·    F8 返回提交对照");
    }
}

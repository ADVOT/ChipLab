using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    CancellationTokenSource? faultCancel;
    FaultResult? lastFault;
    bool PickProbe(out Micro m,out int cell,out int mos){
        Stop();m=Glass!;cell=mos=-1;
        if(m==null){Notify("先进入有物理数据的 CPU 或 Cache 版图");return false;}
        var source=quadOpen&&quad?.Main==m?quad.Inside:m;
        cell=source.Cell;mos=source.Mos;
        if(cell>=0&&mos<0)mos=DemoMos(m,cell);
        if(cell<0||mos<0){Notify("先在版图上点一只管，或用 Ctrl + F 输入 T 管号");return false;}
        return true;
    }
    void QuickWatch(){
        if(!PickProbe(out var m,out var cell,out var t))return;
        var id=new DeviceWatch(cell,t,WatchCondition.Gate);
        bool add=!m.Watches.Remove(id);if(add)m.Watches.Add(id);
        Notify(id.Describe(m.D)+(add?"    ·    已设置断点":"    ·    已取消断点"));Sync();
    }
    void SelectFromLab(Micro m,int cell,int mos=-1,int net=-1){
        CloseSheet();
        if(quadOpen&&quad?.Main==m){
            QuadChoose(cell,mos,net);quad.Diagram=false;
            if(space==SpaceMode.Lead)SetSpace(SpaceMode.Lead,4);
            if(volume?.M==quad.Inside)volume.Target(cell,mos,mos>=0);
        }else{
            m.DeviceMode=true;m.Mask=Films.Local;LockGlass(m,cell,mos,net,zoomIn:true);
        }
        Sync();
    }
    void DeviceLab(ChannelTrial mode=ChannelTrial.Open,FaultExposure exposure=FaultExposure.OneEdge,int count=12){
        if(!PickProbe(out var m,out int cell,out int mos))return;
        var c=m.D.Chips[cell];var t=c.M.Mos[mos];var current=c.State(m.S.Signals);
        int number=c.FirstDevice+mos;
        string location=m.D.Key.ToUpperInvariant()+"   /   "+c.Name+"  "+c.M.Name+"   /   T"+number+"   "+t.Type;
        string basis=m.S.Plan.Monolithic?"整片物理网表":m.D.Key+" 物理网表与外围课程门电路";
        string intro=$"{location}    ·    {basis}    ·    第 {C.Cycle} 拍"+(F.High?"，下一低相开始。":"，当前低相开始。")+
            (m.Wave!=null?" 当前在查看传播事件，实验只读取稳定采样。":"");
        var p=Sheet("单管调试与故障推演",intro,1125);
        if(quadOpen&&quad is {} paired&&paired.Inside.Cell==cell&&paired.Inside.Mos==mos)
            SheetLink(p,"同栅互补管    /    Ctrl+G","根据单元网表查找互补输出支路，保留当前样本。",()=>PairSheet(paired));
        var top=new WrapPanel();p.Children.Add(top);
        var terminals=new WrapPanel();p.Children.Add(terminals.Margin(0,6));
        var options=new WrapPanel();p.Children.Add(options.Margin(0,6));
        var result=new StackPanel();p.Children.Add(result.Margin(0,6));
        void Controls(){
            top.Children.Clear();
            top.Children.Add(Txt("断点",12.6,Ice,true).Margin(0,6,17,0));
            foreach(var condition in Enum.GetValues<WatchCondition>()){
                var id=new DeviceWatch(cell,mos,condition);
                LabButton(top,DeviceWatch.Label(condition),()=>{
                    if(!m.Watches.Remove(id))m.Watches.Add(id);Controls();scene.InvalidateVisual();
                },m.Watches.Contains(id),"继续执行时检查每个采样边沿。传播回放中的窄脉冲不触发此断点。");
            }
            if(m.Watches.Count>0)LabButton(top,$"管理 {m.Watches.Count} 个",()=>WatchBook(m));
        }
        Controls();
        terminals.Children.Add(Txt("端子",12.6,Ice,true).Margin(0,6,17,0));
        foreach(var (tag,pin) in new[]{("G",t.Gate),("D",t.Drain),("S",t.Source),("B",t.Bulk)}){
            int node=pin,n=c.PinNet(node);
            string rawName=m.S.Node(c,node);
            string name=rawName.Length>17?rawName[..14]+"…":rawName;
            LabButton(terminals,$"{tag}   {name}   {SwitchSurvey.Symbol(current[node])}",()=>{
                if(n>=2){
                    int j=ActiveTerminal(m,n);if(j<0)j=cell;
                    SelectFromLab(m,j,j==cell?mos:-1,n);
                }else{
                    CloseSheet();m.AutoPick=following=false;m.Select(cell,mos,n,node);Sync();SwitchLab();
                }
            },false,n>=2?"定位引脚所在的实际网和驱动单元   ·   "+rawName:"进入单元内部查看 D/S 连通分量   ·   "+rawName);
        }
        LabButton(terminals,"单元求解",()=>{
            CloseSheet();m.AutoPick=following=false;m.Select(cell,mos);Sync();SwitchLab();
        },false,"查看完整静态开关求解表");
        LabButton(terminals,"定位器件",()=>SelectFromLab(m,cell,mos));
        void RenderChoices(){
            options.Children.Clear();options.Children.Add(Txt("激励",12.6,Ice,true).Margin(0,6,17,0));
            foreach(var trial in new[]{ChannelTrial.Open,ChannelTrial.Bridge})
                LabButton(options,trial==ChannelTrial.Open?"固定开路":"固定导通",()=>{mode=trial;Begin();},mode==trial,
                    trial==ChannelTrial.Open?"强制所选 D–S 支路断开":"强制所选 D–S 支路接通");
            foreach(var span in Enum.GetValues<FaultExposure>())
                LabButton(options,span==FaultExposure.OneEdge?"单次采样":"持续施加",()=>{exposure=span;Begin();},span==exposure);
            foreach(int n in new[]{4,12,64,256})LabButton(options,n+" 拍",()=>{count=n;Begin();},count==n);
        }
        async void Begin(){
            RenderChoices();result.Children.Clear();lastFault=null;
            faultCancel?.Cancel();
            var tokenSource=faultCancel=new CancellationTokenSource();
            var token=tokenSource.Token;
            string phase=mode==ChannelTrial.Open?"开路":"导通";
            string statement=c.M.Sequential?"存储反馈只检查原低相、采样高相与回落稳态。破坏稳定条件时，Q 保守记作 X。":
                c.M.OutPins.Length==0?"该工艺单元没有逻辑输出。可查内部连接，数字模型不预测其供电或电容效应。":
                "固定所选源漏通道后重新枚举内部栅极。多解、悬空或争用导致的未定输出以 X 传播。";
            var note=Para("正在建立独立分支，逐拍对照没有故障的全部物理信号…",13,Ice);
            result.Children.Add(note);
            var snap=C.Fork();var test=new DeviceFault(cell,mos,mode,exposure);
            int bank=m.S.Plan.Bank,horizon=count;
            try{
                var record=await Task.Run(()=>new FaultNetwork(snap,m.D,test,bank).Run(horizon,token),token);
                if(token.IsCancellationRequested||faultCancel!=tokenSource)return;
                lastFault=record;result.Children.Clear();
                if(challenge is {Fault:true,Choice:>=0} entry&&entry.T==number&&entry.Cycle==record.Start&&entry.Machine==F&&ReferenceEquals(C.Program,entry.Image)&&
                    record.Gds==LessonGds&&mode==ChannelTrial.Open&&exposure==FaultExposure.OneEdge&&record.FirstVisible is {} step)
                    result.Children.Add(Para(TrialFeedback(step,entry),13.2,Mint).Margin(0,6));
                FaultChart(result,record,m);
                string scope=record.Isolated?"当前是独立访存请求，写回列不适用。":"提交和写回按上升沿前的条件列出，Q 和通用寄存器按该行的低相读取。";
                result.Children.Add(Para($"T{number} 固定{phase}    /    "+statement+" "+scope,12.4,Sub).Margin(0,7));
                result.Children.Add(Para("X 表示数字模型无法给出唯一电平。两列假设值仅在故障输出未定时将它固定解释为 0 或 1。它们不能代表真实电压，也不穷举不同拍分别取值的组合。其余门按真值表传播，重汇合时可能高估不确定范围。",12.3,Dim).Margin(0,4));
                result.Children.Add(Para($"对照组已核对 {record.VerifiedNets:N0} 个线网采样、{record.VerifiedStates:N0} 个存储位和 {record.VerifiedWords:N0} 个命名状态字采样。展示到原程序结束或时间窗末，末行是观察点。GDS  {record.Gds[..14]}",12.1,Dim).Margin(0,4));
            }catch(OperationCanceledException)when(token.IsCancellationRequested){}
            catch(Exception e){
                if(token.IsCancellationRequested)return;
                if(App.Testing)throw;
                note.Text="本次实验无法与原状态核对，已停止推演。"+e.Message;note.Foreground=B(Gold);
            }finally{if(faultCancel==tokenSource)faultCancel=null;tokenSource.Dispose();}
        }
        Begin();
    }
    void WatchBook(Micro m){
        var p=Sheet("器件断点    /    "+m.D.Key.ToUpperInvariant(),"播放或步进时按采样值检查。要观察拍内毛刺，可另开传播回放。关闭本窗口保留断点。",698);
        var items=new StackPanel();p.Children.Add(items);
        void Redraw(){
            items.Children.Clear();
            foreach(var w in m.Watches){
                var line=GridOf([-1,0,0],[0]);items.Children.Add(line.Margin(0,4));
                var c=m.D.Chips[w.Cell];
                line.Add(Txt(w.Describe(m.D)+"    "+c.Name+"   "+c.M.Name,13,Bright,true));
                line.Add(Btn("前往",()=>SelectFromLab(m,w.Cell,w.Mos),"probe"),1);
                line.Add(Btn("取消断点",()=>{m.Watches.Remove(w);Redraw();scene.InvalidateVisual();},"close").Margin(5),2);
            }
            if(m.Watches.Count==0)items.Children.Add(Para("当前版图没有器件断点。",13,Dim));
        }
        Redraw();
        SheetLink(p,"回到单管调试","Ctrl + B 可以直接切换当前器件的栅极翻转断点。",()=>DeviceLab());
    }
}

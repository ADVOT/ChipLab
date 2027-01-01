using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    bool boardLoading;
    ClockBoard? Powered=>C.Hardware as ClockBoard;
    bool PresentOnBoard=>Powered?.Placed(DieId,ramBank)!=null;
    void HardwarePanel(){
        var board=Powered;
        int mode=board==null?0:board.OneDie?2:1;
        var p=Sheet("谁在驱动时钟","这个选择只作用于当前实验。切换时保留时钟和断点。网表模式从复位开始，按原顺序重放程序位、外部输入和每个上升沿。",804);
        DocLine(p,"当前 · "+CurrentSource,RunConditions,Nav);
        if(!C.Isolated)DocLine(p,"时延约定","基础联机下命中和缺失都用一拍。第 07 讲的性能模型单独计算缺失代价。");
        var chooser=GridOf([-1,-1,-1],[-1]);
        void Choice(int index,string label,bool enabled=true){
            var b=Btn(label,()=>_ = MountBoard(index),accent:mode==index);
            b.IsEnabled=enabled;chooser.Add(b.Margin(0,2,index==2?0:8,2),index);
        }
        Choice(0,"教学门级");Choice(1,"分片网表");Choice(2,"整片网表",HasChip&&C.Linked);
        p.Children.Add(chooser);
        if(board==null){
            DocLine(p,"教学门级","由 Logisim 导入的门计算下一状态。观察版图时，将当前输入和寄存器状态代入所选版图求值。",Mint);
            DocLine(p,"分片网表",C.Isolated?"由独立 Cache 和四个独立存储体的门与触发器响应请求。":
                "由处理器、Cache 和四个存储体的物理网表计算下一状态。每颗芯片只接收端口信号，按板级连线交换数据。",Ice);
            DocLine(p,"整片网表",HasChip?"在同一份布局布线后的网表内执行全部操作。":"仅在系统核及其整片版图可用时开放。",HasChip?Ice:Dim);
        }else{
            var stat=GridOf([-1,-1,-1],[-1]);
            void Stat(int j,string name,string value,string color){
                var box=new StackPanel();
                box.Children.Add(Txt(name,12.6,Sub));box.Children.Add(Txt(value,22,color,true,true).Margin(0,4));
                stat.Add(Box(box,Bg,Line,7,new(14,9,6,9)).Margin(0,0,j==2?0:8),j);
            }
            Stat(0,"已走上升沿",board.Ticks.ToString("N0"),Bright);
            Stat(1,"上次翻转 / 触发器",$"{board.LastSwitches:N0} / {board.OnCount:N0}",Gold);
            Stat(2,"本次上电累计核对位次",board.Comparisons.ToString("N0"),Mint);
            p.Children.Add(stat.Margin(0,13));
            SectionLabel(p,"时钟域    /    "+(F.High?"当前为高电平":"当前为低电平"));
            var grid=GridOf([-1,135,135,133,95],Enumerable.Repeat(0.0,board.Sockets.Length+1).ToArray());
            foreach(var (n,h) in new[]{"物理网表","组合输出","触发器","核对点 *","跳转"}.Index())
                grid.Add(Txt(h,12.5,Dim,true).Margin(0,4,0,4),n);
            foreach(var (j,s) in board.Sockets.Index()){
                grid.Add(Txt(s.Tag.ToUpperInvariant(),13.2,Ice,true,true),0,j+1);
                grid.Add(Txt(s.Chip.Gates.ToString("N0"),13,Bright,false,true),1,j+1);
                grid.Add(Txt(s.Chip.Storage.Length.ToString("N0"),13,Bright,false,true),2,j+1);
                grid.Add(Txt((s.Tests.Length+2*s.Chip.Storage.Length).ToString("N0"),13,Bright,false,true),3,j+1);
                var b=Btn("查看版图",()=>OpenMacro(s.Key,s.Bank),flat:true);
                b.IsEnabled=s.Key!="bank"||C.Linked;grid.Add(b,4,j+1);
            }
            p.Children.Add(grid);
            p.Children.Add(Para($"* 每次稳定后核对映射门输出、端口和全部 D / Q。另有 {board.TiedOff:N0} 位未选中存储字，逐帧检查它们保持为零。",12.4,Sub).Margin(0,5));
        if(board.DetachedReadBits>0)
            p.Children.Add(Para($"底版私有 DM 的 {board.DetachedReadBits} 位读地址仅随教学图更新。整片已断开私有 DM，地址保持位不计入物理采样。",12.4,Sub).Margin(0,4));
            if(board.Processor is ClockDie cpu){
                var b=Btn($"回放上电装载    ·    {cpu.SerialPulses:N0} 个上升沿",()=>BootPanel(cpu),accent:true);
                p.Children.Add(b.Margin(0,12));
            }
            if(tier==4&&!PresentOnBoard)p.Children.Add(Para("当前显微镜观察的是另一份独立实现。它用当前教学状态求值。点上表中的「查看版图」可直接检查驱动时钟的门。",12.5,Gold).Margin(0,7));
        }
        SectionLabel(p,"这一步计算了什么");
        DocLine(p,"时钟精度","二值、零延迟、沿触发。组合门使用从标准单元 MOS 连接求出的真值表，触发器用已核对的边沿语义。",Ice);
        DocLine(p,"传播与波形","延时回放和 ngspice 波形各有独立时间轴。它们不驱动下一个上升沿，不能用来推断时序违例后的状态。");
    }
    async Task MountBoard(int option){
        if(boardLoading)return;
        var c=C;
        if(option==2&&(!HasChip||!C.Linked))return;
        if(option==0)c.Attach(null);
        else if(Powered?.OneDie!=(option==2)){
            var known=new Dictionary<string,Die>();
            foreach(var scope in scopes.Values)known.TryAdd(scope.D.Key,scope.D);
            if(bankGeometry!=null)known.TryAdd("bank",bankGeometry);
            foreach(var b in machines.Values.Select(m=>m.Hardware).OfType<ClockBoard>())
                foreach(var die in b.Dies)known.TryAdd(die.Die.Key,die.Die);
            var p=Sheet("从复位重建时钟",$"正在读取物理网表，检查装载链并重放 {c.History.Count:N0} 个上升沿。首次读取版图可能需要几秒。",570);
            p.Children.Add(new ProgressBar{IsIndeterminate=true,Height=4,Foreground=B(Mint),Background=B(Line)});
            boardLoading=true;
            try{
                void Build(){
                    Die Resolve(string id)=>known.TryGetValue(id,out var d)?d:new Die(Optics.FileName(id));
                    c.Attach(new ClockBoard(c.F,option==2,Resolve));
                }
                if(App.Testing)Build();else await Task.Run(Build);
            }catch(Exception ex){
                boardLoading=false;
                if(App.Testing)throw;
                Sheet("未接通时钟","保留原来的驱动方式。\n"+ex.Message);return;
            }finally{boardLoading=false;}
        }
        foreach(var m in scopes.Values){m.Revision=-1;m.LastScope=-1;}
        if(C.Extended&&option!=0)preferChip=option==2;
        SetToolbar();Sync(true);HardwarePanel();
    }
    void BootPanel(ClockDie cpu){
        int length=cpu.Image.Length,word=0,pulses=length,selected=0;
        var p=Sheet("指令存储器    /    串行装载",$"{cpu.Die.Key.ToUpperInvariant()}    ·    逆序移入 {length} 位    ·    {cpu.LoadLogic:N0} 个装载逻辑输出    ·    {cpu.SerialComparisons:N0} 次 D 端比对",968);
        var head=GridOf([134,-1,109,109,114],[0]);
        var label=head.Add(Txt("",13.8,Mint,true,true));
        var slider=head.Add(new Slider{Minimum=0,Maximum=length,Value=length,TickFrequency=1,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,SmallChange=1,LargeChange=32,VerticalAlignment=VerticalAlignment.Center},1);
        void Set(int n){slider.Value=Math.Clamp(n,0,length);}
        head.Add(Btn("上一个沿",()=>Set(pulses-1)).Margin(8),2);
        head.Add(Btn("下一个沿",()=>Set(pulses+1)).Margin(8),3);
        head.Add(Btn("装载完成",()=>Set(length)).Margin(8),4);p.Children.Add(head);
        var chart=new Sketch{Height=406,InvalidateOnMove=true};
        p.Children.Add(chart.Margin(0,7));
        var info=Para("",13,Bright);
        p.Children.Add(info.Margin(0,7));
        var toolbar=GridOf([96,96,134,-1,195],[0]);
        void Locate(){
            var f=cpu.Image[selected];OpenMacro(cpu.Die.Key);
            if(Glass is {} m&&m.D.Hash==cpu.Die.Hash)LockGlass(m,f.Cell,net:f.Q,zoomIn:true);
        }
        void Update(){
            label.Text=$"CLK ↑ {pulses,4}/{length}";
            var f=cpu.Image[selected];int v=cpu.Shifted(pulses,selected);
            info.Text=$"{cpu.Die.Chips[f.Cell].Name}    ·    IM[{selected/32}] bit {selected%32}    ·    移位后 Q = {(v<0?"未装入":v)}    ·    运行中 Q = {cpu.V[f.Q]}    ·    {cpu.Die.Nets[f.Q]}";
            chart.InvalidateVisual();
        }
        void Page(int step){
            word=Math.Clamp(word+16*step,0,cpu.Program.Length-16);
            selected=word*32+(selected%512);Update();
        }
        toolbar.Add(Btn("上一页",()=>Page(-1)).Margin(0,0,7),0);
        toolbar.Add(Btn("下一页",()=>Page(1)).Margin(0,0,7),1);
        toolbar.Add(Btn("时钟驱动",HardwarePanel).Margin(4,0,6),2);
        toolbar.Add(Btn("定位运行中的触发器",Locate,accent:true),4);p.Children.Add(toolbar.Margin(0,10));
        p.Children.Add(Para("每行是一条指令字，右端是低位。灰格尚未被串行数据覆盖。点击位查看记录，双击进入该位当前的物理版图。回放不会改变正在运行的时钟。",12.4,Sub).Margin(0,8));
        slider.ValueChanged+=(_,_)=>{pulses=(int)slider.Value;Update();};
        chart.Draw=i=>{
            double x0=83,w=(i.W-185)/32;
            i.Rect(0,0,i.W,i.H,Bg,8,Line);
            string bit=pulses==0?"—":cpu.Bit(length-pulses)?"1":"0";
            i.T($"加载期间    rst = 1      im_load = 1      im_serial = {bit}",14,9,12.7,Ice,true);
            i.T("目标字",i.W-88,35,12,Dim,true);
            i.T("槽位",14,35,12,Dim,true);
            for(int col=0;col<32;col++)if(col==0||col%4==3)i.T((31-col).ToString(),x0+w*(col+.5),35,11.9,Dim,true,1,0,.5);
            for(int row=0;row<16;row++){
                int a=word+row;double y=57+row*21;
                i.T($"IM {a:00}",14,y+1,12.1,Bright,true,1);
                i.T($"{cpu.Program[a]:X8}",i.W-88,y+1,12.3,Mint,false,1);
                for(int col=0;col<32;col++){
                    int n=32*a+31-col;
                    int v=cpu.Shifted(pulses,n);
                    double x=x0+col*w;
                    var r=new Rect(x,y,w-1,19);
                    string color=v<0?Line:v==1?"#296D64":"#21374A";
                    bool pick=n==selected;
                    i.Rect(x,y,r.Width-(col%4==3?2:0),18,color,2,pick?Gold:i.Over(r)?Ice:null,pick?1.7:1);
                    if(v>=0&&w>=12)i.T(v.ToString(),x+r.Width*.5-1,y+.4,11.3,v==1?Mint:Ice,true,1,0,.5);
                    i.Target(r,"shift-"+n,()=>{selected=n;Update();},cpu.Die.Chips[cpu.Image[n].Cell].Name+"   ·   "+n,()=>{selected=n;Locate();});
                }
            }
        };
        Update();
    }
}

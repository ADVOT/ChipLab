using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    Task epcLoad=Task.CompletedTask;
    EpcExperiment? epcCurrent;
    int epcScenario,epcCommit,epcMos;
    bool epcDelta;
    int epcLayer;
    void EpcTrial(string key="",int scenario=0,int selected=3){
        Stop();
        var cached=(quadOpen?quad?.Inside:Glass)?.D;
        if(key=="")key=cached?.Key is "corex" or "pipex" or "mx1" or "mx5"?cached.Key:C.Piped?"pipex":"corex";
        var panel=Sheet("中断返回实验    /    "+key.ToUpperInvariant(),"",1140);
        var page=overlay;
        panel.Children.Add(Para("正在按 Icarus 的引脚激励独立复演四组程序，核对布线和提交拍号…",13.5,Sub));
        async Task Prepare(){
            try{
                var model=epcCurrent?.D.Key==key?epcCurrent:await Task.Run(()=>{
                    var d=cached?.Key==key?cached:new Die(Optics.FileName(key));
                    return new EpcExperiment(d,Path.Combine(App.Data,"Silicon"),App.Evidence,App.ModelFolder);
                });
                if(overlay!=page)return;
                panel.Children.Clear();epcCurrent=model;
                EpcPanel(model,panel,scenario,selected);
            }catch(Exception ex){
                if(App.Testing)throw;
                if(overlay!=page)return;
                panel.Children.Clear();panel.Children.Add(Para("实验数据暂时不能用。"+ex.Message,13.4,Red));
            }
        }
        epcLoad=Prepare();
    }
    void EnterEpc(EpcExperiment exp,bool wire){
        int slot=epcScenario;
        var e=exp.Samples[slot][epcCommit];var d=exp.D;
        CloseSheet();
        if(quadOpen)QuadToggle();
        if(!C.Extended)SetProfile(true);
        Switch(exp.Pipelined?Mode.Pipeline:Mode.Single);
        LoadProgram(EpcExperiment.Image(slot),EpcExperiment.Title+"  /  "+EpcExperiment.Choices[slot]);
        exp.Trigger(C,slot);
        C.Seek(e.Cycle-1);C.JumpScope(4);
        OpenMacro(d.Key);
        if(Glass is not {} m||m.D.Report.Gds!=d.Report.Gds||C.F.Sys("wb_pc")!=e.Pc||
            C.F.Sys("epc")!=e.Before||C.F.Sys("cause")!=e.Cause)throw new InvalidDataException("实验定位和独立记录不符");
        if(exp.Pipelined){ShowSystem();return;}
        if(wire){
            var w=exp.Paths[epcMos];
            if(m.D!=d){
                var g=new Conductor(m.D,w.Graph.Net);
                var path=g.Path(w.Start,w.Finish);
                if(!path.SequenceEqual(w.Path))throw new InvalidDataException("EPC 导体路径已改变");
                w=new(g,w.Start,w.Finish,path);
            }
            BindWire(m,w,false);
        }else PickChannel(exp.Inverter!.FirstDevice+epcMos,true);
    }
    void EpcPanel(EpcExperiment exp,StackPanel panel,int scenario,int selected){
        var d=exp.D;bool pipe=exp.Pipelined;
        var tabs=new WrapPanel();panel.Children.Add(tabs);
        var summary=new Sketch{Height=66};panel.Children.Add(summary.Margin(0,7));
        var main=GridOf([-1.08,14,-1],[0]);panel.Children.Add(main.Margin(0,9));
        var left=main.Add(new StackPanel());var right=main.Add(new StackPanel(),2);
        var map=new Sketch{Height=306,InvalidateOnMove=false};left.Children.Add(map);
        var tools=new WrapPanel();left.Children.Add(tools.Margin(0,7));
        var focus=Para("",12.5,Sub);left.Children.Add(focus.Margin(0,4));
        var list=new Sketch{Height=242};right.Children.Add(list);
        var reason=Txt("",13.6,Gold,true);right.Children.Add(reason.Margin(0,8));
        var details=Para("",12.7,Bright);right.Children.Add(details.Margin(0,5));
        var legend=Para("",12.3,Sub);right.Children.Add(legend.Margin(0,6));
        var nav=new WrapPanel();panel.Children.Add(nav.Margin(0,11));
        panel.Children.Add(Para("实验按上升沿前稳态采样，EPC 另列沿后值。载入会替换系统程序，回到所选提交前。三份记录分别来自 RTL、综合后和布线后网表。",12.2,Dim).Margin(0,5));
        epcScenario=scenario;epcCommit=selected;
        EpcRow[] Rows()=>exp.Samples[epcScenario];
        EpcRow Picked()=>Rows()[epcCommit];
        string[] titles=["准备屏蔽中断","写入 EXL = 1","准备解除保护","受理 IP7，保存返回地址","从 CP0 读出 EPC","返回被打断的程序","继续执行 0x3010"];
        Action repaint=()=>map.InvalidateVisual();
        if(!pipe)repaint=EpcGlass(map,tools,focus,exp,Picked);
        else{
            map.Draw=i=>DrawReturnPipe(i,Rows(),epcCommit,Select);
            focus.Text="Status 在 MEM 生效。到下一拍 WB 判断中断时，较早的 EXL 写入已经可见。图中每个点来自 Icarus 提交记录。";
            tools.Children.Add(Btn("看单周期的接线",()=>EpcTrial(d.Key=="mx5"?"mx1":"corex",epcScenario,epcCommit),"probe"));
        }
        string[] names=["ori     $t0, $0, 0xFC03","mtc0    $t0, Status","ori     $t0, $0, 0xFC01","mtc0    $t0, Status",
            "mfc0    $k1, EPC","eret","addiu   $s0, $0, 0x1111"];
        void Select(int j){
            epcCommit=Math.Clamp(j,0,6);
            var e=Picked();
            reason.Text=$"第 {e.Cycle} 拍   /   "+titles[epcCommit];
            string timing=epcScenario%2==0?"在第 3 次提交已到达":"在第 4 次提交到达";
            details.Text=epcCommit switch{
                0=>"0xFC03 的最低两位都为 1。IE 允许响应中断，EXL 表示正在处理异常，暂时阻止响应。",
                1=>"这条 mtc0 写入 Status。下一条指令运行期间，IP7 即使到达，也会先记入待处理位。",
                2=>"ORI 只修改通用寄存器。0xFC01 已准备好，写入 CP0 后才解除保护。",
                3=>pipe?"IP7 "+timing+"。IRQ 在较早的 WB 提交点生效，EPC 指向尚未提交的 0x3010。":
                          "IP7 "+timing+"。旧版反相器仍读取 EXL = 1，阻止保存。改接到本次 Status 写入后的 EXL = 0，允许保存。",
                4=>pipe?"处理程序在向量 0xBFC00400 读 EPC，$k1 必须是 0x3010。":
                        "定时器第 3 次提交触发时，旧版 RTL 在这里把 0 写入 $k1 并触发断言。修复后的三份网表都写入 0x3010。",
                5=>"eret 使用 EPC 恢复取指，清除 EXL，并应答当前中断源。此处没有延迟槽。",
                _=>"恢复后的第一条指令写入 $s0 = 0x1111。若返回目标错误，这个提交点就不会出现。"
            };
            legend.Text=pipe?$"WB 之前  Status = {e.Status:X8}    Cause = {e.Cause:X8}\n三种网表均于第 {Rows()[4].Cycle} 拍提交 mfc0。":
               $"MUX  A0={e.Exl}    A1={e.Operand}    S={e.Select}    X={e.Input}      INV  Y={e.Output}\n旧版例 1  $k1 = {exp.Evidence.Prior![4][6]:X8}    新版 $k1 = {Rows()[4].Data:X8}";
            list.InvalidateVisual();summary.InvalidateVisual();repaint();
        }
        void Tabs(){
            tabs.Children.Clear();
            void Tab(string text,Action click,bool active)=>tabs.Children.Add(Btn(text,click,accent:active).Margin(0,0,5,4));
            foreach(var (code,name) in new[]{("corex","单周期核"),("pipex","流水线核"),("mx1","整片 MX1"),("mx5","整片 MX5")})
                if(File.Exists(Path.Combine(App.Evidence,code+".exception.json")))
                    Tab(name,()=>EpcTrial(code,epcScenario,epcCommit),d.Key==code);
            tabs.Children.Add(new Border{Width=13});
            foreach(var (id,name) in EpcExperiment.Choices.Index())
                Tab(name,()=>{epcScenario=id;Tabs();Select(epcCommit);},id==epcScenario);
        }
        summary.Draw=i=>{
            var e=Picked();
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            string[] labels=["当前提交","EXL  ·  沿前","中断受理","EPC  ·  沿前","EPC  ·  沿后","核对范围"];
            string[] values=[$"0x{e.Pc:X8}",e.Exl.ToString(),e.Irq?"IP7":"—",$"0x{e.Before:X8}",$"0x{e.After:X8}","3 × 28"];
            double w=i.W/6;
            for(int j=0;j<6;j++){
                if(j>0)i.L(j*w,12,j*w,i.H-12,Line);
                i.T(labels[j],j*w+13,8,12,Sub);
                i.T(values[j],j*w+13,29,16,j is 2 or 4?Mint:j==3?Gold:Bright,true,1);
            }
        };
        list.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            i.T("拍号",14,8,11.8,Dim);i.T("PC",64,8,11.8,Dim);
            i.T("提交指令",162,8,11.8,Dim);i.T("写回 / 响应",i.W-14,8,11.8,Dim,false,0,0,1);
            foreach(var (j,e) in Rows().Index()){
                var r=new Rect(5,31+29*j,i.W-10,28);bool on=epcCommit==j;
                if(on||i.Over(r))i.Rect(r.X,r.Y,r.Width,r.Height,on?Teal:Lift,4);
                i.T(e.Cycle.ToString(),14,r.Y+5,12.8,Ice,true,1);
                i.T(e.Pc.ToString("X8"),64,r.Y+5,12.8,on?Mint:Sub,false,1);
                i.T(names[j],162,r.Y+5,12.4,on?Mint:Bright,on,1,Math.Max(42,i.W-277));
                i.T(e.Irq?"IP7":e.Gpr>=0?"$"+e.Gpr+"="+e.Data.ToString("X4"):"—",i.W-14,r.Y+5,12.2,e.Irq?Gold:Sub,true,1,0,1);
                i.Target(r,"epc-row-"+j,()=>Select(j),"跳到这次提交的沿前状态");
            }
        };
        void Nav(string text,Action click,string icon="",bool mainAction=false)=>nav.Children.Add(Btn(text,click,icon,accent:mainAction).Margin(0,0,6,3));
        Nav("上一提交",()=>Select(epcCommit-1),"back");Nav("下一提交",()=>Select(epcCommit+1),"right");
        Nav("中断沿",()=>Select(3));Nav("读回 EPC",()=>Select(4));
        Nav(pipe?"载入并定位系统视图":"载入并定位晶体管",()=>EnterEpc(exp,false),"probe",true);
        if(!pipe)Nav("载入并沿线追踪",()=>EnterEpc(exp,true),"search");
        if(d.Key=="mx1")Nav("量测 M3 间距",NotchDialog);
        Tabs();Select(selected);
    }
    static void DrawReturnPipe(Ink i,EpcRow[] rows,int selected,Action<int> pick){
        i.Rect(0,0,i.W,i.H,Bg,7,Line);
        double step=(i.W-145)/(rows[^1].Cycle-1);
        double X(int cycle)=>120+step*(cycle-1);
        i.T("流水线    /    提交与恢复",18,13,14,Bright,true);
        i.T("时钟拍",i.W-15,14,12,Sub,false,0,0,1);
        for(int j=1;j<=rows[^1].Cycle;j++){
            double x=X(j);i.L(x,58,x,254,Line,.75);
            if(j%2==1)i.T(j.ToString(),x,38,11.7,Dim,false,1,0,.5);
        }
        string[] titles=["mtc0 提交","IP7 受理","EPC 读出","eret 提交","用户运算"];
        string[] colors=[Ice,Gold,Lilac,Mint,Bright];int[] stages=[4,0,4,1,2,3,4];
        for(int j=0;j<5;j++){
            double y=76+41*j;i.L(109,y,i.W-19,y,Line2);i.T(titles[j],16,y-8,12.3,colors[j],true);
        }
        foreach(var (j,e) in rows.Index()){
            double x=X(e.Cycle),y=76+41*stages[j];
            if(j==selected){i.L(x,55,x,260,Mint,1.35);i.Circle(x,y,8,"",Mint,1.2);}
            i.Circle(x,y,4.5,colors[stages[j]]);
            if(e.Irq)i.Circle(x,76,3.6,Ice);
            i.Target(new(x-7,y-8,14,16),"commit-mark-"+j,()=>pick(j),"第 "+e.Cycle+" 拍，提交 PC "+e.Pc.ToString("X8"));
        }
        i.T("横轴保留每次提交之间的等待和冲刷。",18,271,12.5,Sub);
    }
}

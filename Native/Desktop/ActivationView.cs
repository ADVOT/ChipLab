using ChipLab.Silicon;
using System.Text.Json;
using System.Numerics;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    ActivationBook? liveBook;
    Task liveJob=Task.CompletedTask;
    bool liveVerified;
    ActivationBook ExposureFor(Die d)=>liveBook?.Die==d?liveBook:liveBook=new(d,App.Evidence);

    void ActivationDialog(){
        Stop();
        var m=quad?.Inside??Glass;
        if(m?.Chip is not {} cell||cell.M.Mos.Length==0){Notify("先选择一只晶体管或含 MOS 的标准单元");return;}
        try{
            int k=m.Mos<0?DemoMos(m,m.Cell):m.Mos;
            var book=ExposureFor(m.D);int id=cell.FirstDevice+k;
            LivePage(m,book,id,book.Inspect(id));
        }catch(Exception ex)when(ex is IOException or InvalidDataException or JsonException or ArgumentException){
            if(App.Testing)throw;
            Sheet("无法核对这份器件记录",ex.Message);
        }
    }
    static string TrialVector(Master master,int row){
        var names=master.Input.AsEnumerable();
        if(master.Sequential)names=names.Append("Q");
        return string.Join("  ",names.Select((n,j)=>n+"="+((row>>j)&1)));
    }
    static string LiveMoment(Die d,GateTrial trial,GateMoment at){
        if(trial.Bench<0)return at.Label;
        return d.Key is "adder" or "alu"?"端口输入 "+(at.Edge+1):
            at.Edge==0?"端口起始低相":$"端口拍 {at.Clocks}   "+(at.High?"高相":"低相");
    }
    static string ContextAt(Computer sim){
        if(sim.Isolated){
            string prior=sim.History.Count==0?"刚复位":$"上一请求  {sim.History[^1].Mem}   ·   "+(sim.History[^1].Hit?"命中":"缺失");
            return prior+"\n当前输入  "+sim.Memory;
        }
        if(!sim.Piped)return $"PC   {Asm.Hex(sim.F.Pc,4)}    ·    "+sim.Slots[0].Label;
        return string.Join("\n",sim.Slots.Select((s,n)=>new[]{"IF","ID","EX","MEM","WB"}[n]+"    "+s.Address+"    "+s.Label));
    }
    static string ReplayGates(ActivationBook book,int id,GateExample row,ReplayFixture[] deck){
        var meta=book.Meta;var trial=meta.Programs[row.At.Case];
        if(trial.Bench>=0){
            var bench=new PinStand(book.Die,trial.Bench,true);bench.Seek(row.At.Edge);
            book.VerifyLevels(bench.Levels,id,row);
            return bench.Description+"\n"+bench.Stimuli();
        }
        var image=trial.Queue==null?trial.Image(meta.Extended,deck):Asm.Compile("nop");
        var separate=Computer.Create(App.ModelFolder,meta.Mode,image,trial.Original?MemoryPath.Original:MemoryPath.Linked,meta.Extended);
        trial.Load(separate,deck);ActivationBook.Seek(separate,row.At);
        var state=new PhysicalState(book.Die,separate.F,0);
        state.Compute();book.Verify(state,id,row);
        return ContextAt(separate);
    }
    void LivePage(Micro m,ActivationBook book,int id,GateEvidence evidence){
        var meta=book.Meta;var die=book.Die;var c=die.Chips[die.LocateDevice(id)];var master=c.M;
        int k=id-c.FirstDevice;var t=master.Mos[k];
        string gate=m.S.Node(c,t.Gate);
        string Host(int unit)=>unit>=0?m.S.F.Owner(unit).Path:
            m.S.ProgramIndex[c.Index]>=0?"指令存储器  bit "+m.S.ProgramIndex[c.Index]:
            master.Name.StartsWith("decap")?"去耦单元":master.Name.StartsWith("clk")?"时钟分配":"物理实现单元";
        var runs=evidence.Samples;
        GateTrial Trial(GateExample q)=>meta.Programs[q.At.Case];
        bool Normal(GateExample e)=>Trial(e).Bench<0;
        bool paired=runs.Where(Normal).Select(e=>e.Enabled).Distinct().Count()==2;
        string conclusion=evidence.Fixed?"接线约束固定":paired?"课程激励出现两态":evidence.Both?"含端口实验出现两态":"仅见一种状态";
        string color=evidence.Fixed?Ice:evidence.Both?Mint:Gold;
        var cut=ReadStatic(book);
        var reach=GetReach(cut);
        bool extra=reach?.Data.Hits.ContainsKey(id)==true;
        if(extra){conclusion="复位实验已补足两态";color=Mint;}
        else if(reach?.Blocked.Contains(id)==true){conclusion="复位后已证明固定";color=Ice;}
        else if(cut!=null&&cut.Outcomes.TryGetValue(id,out var unknown)){
            conclusion=unknown.Impossible?"已排除相反电平":"另有静态赋值，程序可达性待证";
            color=unknown.Impossible?Ice:Gold;
        }
        var now=m.Local(c);
        bool on=t.Conducts(now);
        string sample=m.Wave==null?"当前稳态":m.Wave.Timed?"当前 SDF 事件":"当前 δ 事件";
        string level=on?"导通":"截止";
        var p=Sheet($"T{id}    /    这只晶体管什么时候导通？","",1066);
        var bar=GridOf([-1,0],[0,0]);
        bar.Add(Txt($"{die.Key.ToUpperInvariant()}     {c.Name}    /    {master.Name}    ·    {t.Type}   {t.Id}",14.6,Bright,true,true));
        bar.Add(Txt(conclusion,13.7,color,true),1);
        bar.Add(Txt(Host(m.S.UnitOf[c.Index]),12.4,Sub,false,true).Margin(0,4,8,0),0,1);
        bar.Add(Txt($"{sample}    G = {VText(now[t.Gate])}   ·   {level}",12.2,on?Mint:Sub,true).Margin(0,4,0,0),1,1);
        p.Children.Add(bar);
        var bands=GridOf([-1,-1,-1,-1],[0]);
        void Metric(int col,string title,int n,string ink){
            var stack=new StackPanel();
            stack.Children.Add(Txt(title,12,Sub));
            stack.Children.Add(Txt(n.ToString("N0"),19,ink,true,true).Margin(0,3));
            bands.Add(Box(stack,Bg,Line,6,new(11,8,8,8)).Margin(0,0,col==3?0:7),col);
        }
        Metric(0,"课程激励中出现两态",meta.InProgram,Mint);
        Metric(1,"端口及复位实验新增",meta.Both-meta.InProgram+(reach?.Proof.Reached??0),Lilac);
        Metric(2,"稳态下证明固定",meta.Constant+(cut?.Info.Fixed??0)+(reach?.Blocked.Count??0),Ice);
        Metric(3,"仅见一态，仍待确认",reach?.Proof.Unresolved.Length??cut?.Info.Possible??meta.Untested,Gold);
        p.Children.Add(bands.Margin(0,14,0,10));
        var bound=Para($"上方为整块 {die.Key.ToUpperInvariant()} 版图的 MOS 数量。下方列出原始样本。{(extra?"在「复位实验」可查看另一态。":"")}{(t.P?"PMOS 栅极为 0":"NMOS 栅极为 1")} 时按数字模型导通。",12.6,Sub);
        p.Children.Add(bound);
        var stage=GridOf([-1.54,13,-1],[0]);p.Children.Add(stage.Margin(0,12));
        var left=new StackPanel();stage.Add(left);
        int limit=BitOperations.PopCount((uint)evidence.ReachableMask);
        var name=GridOf([-1,0],[0]);
        name.Add(Txt("选择一组输入复演",13.5,Bright,true));
        name.Add(Txt($"{runs.Length} 组已见   /   {limit} 组未被接线排除",12.1,Sub),1);left.Children.Add(name);
        int selection=0,version=0;
        var bounds=c.Bounds.Expand(95);
        double scale=Math.Min(1300d/bounds.Width,570d/bounds.Height);
        var lens=new Lens(m.D,new((int)Math.Ceiling(scale*bounds.Width),(int)Math.Ceiling(scale*bounds.Height),
            bounds.Left,bounds.Top,scale),Films.Local);
        var photo=Optics.Image(lens);
        var thumb=new Sketch{Height=148,InvalidateOnMove=true};
        thumb.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            var e=runs[selection];var state=master.States[e.Vector];
            double panel=Math.Clamp(i.W*.32,140,177);
            double factor=Math.Min((i.W-panel-24)/photo.Width,(i.H-16)/photo.Height);
            double x0=(i.W-panel-factor*photo.Width)/2,y0=(i.H-factor*photo.Height)/2;
            i.D.DrawImage(photo,new(x0,y0,photo.Width*factor,photo.Height*factor));
            foreach(var (j,mos) in master.Mos.Index()){
                var b=c.DeviceBox(j);
                var r=new Rect(x0+lens.P.X(b.Left)*factor,y0+lens.P.Y(b.Top)*factor,b.Width*scale*factor,b.Height*scale*factor);
                bool enabled=mos.Conducts(state);
                var ink=enabled?Mint:Ice;
                i.Rect(r.X,r.Y,r.Width,r.Height,Alpha(ink,enabled?.55:.14),0,Bg,2.8);
                i.Rect(r.X,r.Y,r.Width,r.Height,"",0,ink,1.1);
                if(j==k||i.Over(r))i.Rect(r.X-3,r.Y-3,r.Width+6,r.Height+6,"",1,j==k?Gold:Bright,2);
                int nr=c.FirstDevice+j;
                i.Target(r,"live-t"+nr,()=>{
                    if(nr!=id)LivePage(m,book,nr,book.Inspect(nr));
                },$"T{nr}   {mos.Id}   {mos.Type}   /   "+(enabled?"导通":"截止")+"\n查看这只管的记录");
            }
            double x=i.W-panel+8;
            i.T("GDS   /   单元局部",x,14,12.1,Bright,true);
            i.T($"T{id}   ·   {t.Id}",x,39,12.5,Gold,true,1);
            int count=master.Mos.Count(f=>f.Conducts(state));
            i.T($"导通    {count}",x,63,12.5,Mint,true);
            i.T($"截止    {master.Mos.Length-count}",x,85,12.5,Ice,true);
            i.T("点沟道切换器件",x,115,11.8,Sub);
        };
        left.Children.Add(thumb.Margin(0,8));
        var list=new StackPanel();
        left.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Height=Math.Clamp(runs.Length,2,4)*63,Margin=new(0,8,0,0)});
        var right=new StackPanel();
        stage.Add(Box(right,Bg,Line,7,new(14,12,14,10)),2);
        var summary=Txt("",14.1,Mint,true);right.Children.Add(summary);
        var trialTitle=Para("",12.9,Bright);right.Children.Add(trialTitle.Margin(0,5));
        var netlist=new StackPanel();right.Children.Add(netlist.Margin(0,5,0,6));
        var status=Para("",12.6,Sub);right.Children.Add(status.Margin(0,4));
        var detail=Para("",12.4,Bright);right.Children.Add(detail.Margin(0,0,0,7));
        var controls=new WrapPanel();right.Children.Add(controls);
        var rows=new List<Button>();
        liveVerified=false;
        var page=overlay;
        async Task Check(int token,GateExample q){
            var deck=meta.Extended?Replays:[];
            try{
                var text=await Task.Run(()=>ReplayGates(book,id,q,deck));
                if(overlay!=page||version!=token)return;
                liveVerified=true;
                status.Text="✓  从输入重新计算，单元向量和开关状态吻合";status.Foreground=B(Mint);
                detail.Text=text;
                if(Normal(q))controls.Children.Add(Btn("载入并定位",()=>LiveLoad(book,id,q),"right",tip:"将明确列出本次载入会重置哪些进度"));
            }catch(Exception ex){
                if(App.Testing)throw;
                if(overlay!=page||version!=token)return;
                status.Text="复演未通过";status.Foreground=B(Red);detail.Text=ex.Message;
            }
        }
        void Select(int index){
            selection=index;version++;liveVerified=false;thumb.InvalidateVisual();
            var q=runs[index];var trial=Trial(q);var state=master.States[q.Vector];
            summary.Text=(q.Enabled?"导通":"截止")+"     ·     "+LiveMoment(die,trial,q.At);
            summary.Foreground=B(q.Enabled?Mint:Ice);
            trialTitle.Text=trial.Name;
            netlist.Children.Clear();controls.Children.Clear();
            foreach(var (label,pin) in new[]{("G",t.Gate),("D",t.Drain),("S",t.Source),("B",t.Bulk)}){
                var row=GridOf([26,-1,32],[0]);
                row.Add(Txt(label,12.4,label=="G"?Gold:Sub,true,true));
                row.Add(Txt(m.S.Node(c,pin),12.4,Bright,false,true),1);
                row.Add(Txt(VText(state[pin]),12.7,NodeInk(state[pin]),true,true),2);
                netlist.Children.Add(row.Margin(0,2));
            }
            foreach(var (i,button) in rows.Index()){
                button.Background=B(i==index?Teal:Pane);
                button.BorderBrush=B(i==index?"#428570":Line);
            }
            status.Foreground=B(Sub);status.Text="正在独立复演…";detail.Text="";
            controls.Children.Add(Btn("重新计算",()=>Preview(index),flat:true).Margin(0,0,5,0));
            if(!Normal(q))detail.Text="只在独立测试台施加端口值。";
        }
        void Preview(int n){
            Select(n);liveJob=Check(version,runs[n]);
        }
        // Keep both polarities within view, preserving clock order within each.
        var order=Enumerable.Range(0,runs.Length).ToList();
        int opposite=Array.FindIndex(runs,q=>q.Enabled!=runs[0].Enabled);
        if(opposite>1){order.Remove(opposite);order.Insert(1,opposite);}
        foreach(var (j,q) in runs.Index()){
            var trial=Trial(q);
            var label=(q.Enabled?"导通":"截止")+"   "+LiveMoment(die,trial,q.At);
            var b=Btn(label,()=>Preview(j),flat:true);
            var ui=GridOf([64,-1,0],[0,0]);
            ui.Add(Txt(q.Enabled?"导通":"截止",13.2,q.Enabled?Mint:Ice,true).Margin(0,0,5),0);
            ui.Add(Txt(TrialVector(master,q.Vector),12.5,Bright,true,true),1);
            ui.Add(Txt(Normal(q)?trial.Queue!=null?"访存请求":"指令执行":"端口实验",12.1,Normal(q)?Sub:Lilac,true),2);
            ui.Add(Txt(LiveMoment(die,trial,q.At)+"     /     "+trial.Name,12,Sub).Margin(0,5,0,0),0,1,3);
            b.Content=ui;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.HorizontalAlignment=HorizontalAlignment.Stretch;
            b.Padding=new(12,8,10,8);b.BorderThickness=new(1);b.Margin=new(0,0,5,6);
            rows.Add(b);
        }
        foreach(int i in order)list.Children.Add(rows[i]);
        var bottom=GridOf([-1,0,0,0,0],[0]);
        bottom.Add(Para($"栅极 {gate}     ·    {meta.Vectors:N0} 组单元输入，来自 {meta.StableSamples:N0} 个采样时刻",12.5,Sub));
        bottom.Add(Btn("相反状态",()=>{if(extra){reachTask=ShowReach(m,book,reach!,id);return;}int j=Array.FindIndex(runs,q=>q.Enabled!=runs[selection].Enabled);if(j>=0){Preview(j);rows[j].BringIntoView();}},flat:true).Margin(0,0,9,0),1).IsEnabled=evidence.Both||extra;
        bottom.Add(Btn("查看依据",()=>{
            var info=Sheet("器件复演的依据","这里的导通指栅极控制下的数字开关解。实际电流、电压幅度与相邻时刻的瞬态需要单独测量。",760);
            DocLine(info,"稳定采样","从装载完成到每个上升沿、下降沿后，采样门输入。每个标准单元保留每种向量的首个时刻。出现两种状态可以来自不同的程序，不能据此推断某条指令触发了翻转。");
            DocLine(info,"课程激励",meta.Board?"由布线网表从外部引脚启动并运行。独立复演由教学机重建状态，再计算全部物理门，与记录逐一比较。":"来自课程 CPU 所接入的真实端口值，套用这份独立子电路的版图，按标准单元开关表计算。");
            DocLine(info,"独立端口","在程序和访存请求之后，加入独立测试。复位、串行装载和小模块独立引脚可以激活平时看不到的输入。它们不计入程序覆盖。");
            DocLine(info,"接线约束","常量传播时令主输入与已存 Q 任意变化。相同线网的输入位必须相同。未被排除的输入向量仍可能因程序、时序或逻辑关系而不可达。");
            DocLine(info,"选择范围",meta.Key=="bank"?"主存课程激励选用 Bank 0。四个存储体共用这份 GDS，每个存储体的实时值独立。":"管号只在此版本有效。程序实例如有中断或总线阻塞，复演也使用相同的外部引脚计划。");
            DocLine(info,"版本",meta.Key+"   /   GDS SHA-256   "+meta.Gds);
            SheetLink(info,"返回器件","T"+id,()=>LivePage(m,book,id,evidence));
        }),2);
        if(cut!=null&&cut.Info.Devices>0)bottom.Add(Btn("静态约束",()=>GateStudy(m,book,id,cut),"probe").Margin(7),3);
        if(reach!=null)bottom.Add(Btn("复位实验",()=>ReachMenu(m,book,reach,id),"right",accent:extra).Margin(3,0,0),4);
        p.Children.Add(bottom);
        p.Children.Add(Para("复演不会推进当前 CPU。只记录稳定状态，不能用它判断一条指令期间的瞬态翻转、驱动电流或数据依赖。",12.3,Dim).Margin(0,6));
        Preview(0);
    }
    void LiveLoad(ActivationBook book,int id,GateExample q){
        var meta=book.Meta;var test=meta.Programs[q.At.Case];
        if(test.Bench>=0)return;
        var m=quad?.Inside??Glass;if(m==null||m.D!=book.Die)return;
        var p=Sheet("将复演位置载入调试器",test.Name+"    /    "+q.At.Label,720);
        DocLine(p,"会重置",test.Queue!=null?"独立 Cache 实验的请求队列与时钟。两个 CPU 的程序保留。":
            (meta.Extended?"系统核":"基础核")+"的单周期与流水线程序、执行历史和断点。载入前请保留需要的自编源码。"+(test.Original?"本次使用原版 DM。":"本次连接 LRU Cache。"),Gold);
        SheetLink(p,"确认载入","定位到 "+meta.Key+" 版图 T"+id+"。复演依据为稳态，延时回放将关闭。",()=>{
            CloseSheet();if(quadOpen)QuadClose();
            if(test.Queue!=null){Switch(Mode.Cache);C.SetRequests(test.Queue);}
            else{
                if(!meta.Extended)path=test.Original?MemoryPath.Original:MemoryPath.Linked;
                SetProfile(meta.Extended);Switch(meta.Mode);
                var deck=meta.Extended?Replays:[];
                LoadProgram(test.Image(meta.Extended,deck),test.Name);
                if(test.Fixture>=0){
                    replayId=test.Fixture;
                    foreach(int n in new[]{0,1})deck[test.Fixture].Supply(ReplayMachine(n));
                }
            }
            ActivationBook.Seek(C,q.At);C.JumpScope(C.Isolated?1:3);
            OpenMacro(meta.Key);Sync(true);
            var current=Glass;
            if(current==null||current.D.Hash!=meta.Atlas){Notify("版图已经变化，无法恢复");return;}
            current.Wave=null;PickChannel(id,true);Sync();
            var anchor=current.D.Chips[current.D.LocateDevice(id)];
            if(anchor.Vector(current.S.Signals)!=q.Vector){Notify("当前单元与记录不一致");if(App.Testing)throw new InvalidDataException("live jump");return;}
            Notify($"T{id}     ·     {q.At.Label}     ·     与记录吻合");
        },true);
        SheetLink(p,"保留当前程序","返回单元输入表。",()=>LivePage(m,book,id,book.Inspect(id)));
    }
}

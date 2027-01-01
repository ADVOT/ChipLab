namespace ChipLab.Desktop;

public sealed partial class Shell
{
    bool HoldAnswer=>Practice is {} p&&MaskedWord(p.Gate);
    string NextLook(){
        if(HoldAnswer)return "先预测 Q，再走时钟沿。";
        if(C.End&&!F.High)return "程序结束。回退到上一次采样可重新观察。";
        if(F.High)return "下降沿只释放时钟，不会再次提交。";
        if(C.Isolated)return "查看命中的路、数据和替换次序。";
        var x=C.Observe();
        if(x.Flow.BusHold)return "总线还没接受请求。观察保持和下一拍的 ready。";
        if(C.Sampling)return "推进上升沿，核对写入记录和保持位。";
        if(C.Piped)return focusStage switch{
            2 when x.Flow.LoadUse=>"观察 ID 保持，以及下一拍进入 EX 的气泡。",
            2 when PrimaryPipe=>ExLesson()??"对照各级编号。T 跟踪这条动态指令。",
            2 when (F.Bus("FW_A")|F.Bus("FW_B")|F.Bus("FM_A")|F.Bus("FM_B"))!=0=>"对照前递的两个操作数与 ALU 的结果。",
            3 when x.Load=>"下一拍跟踪同一编号到 WB，检查读回数据。",
            _=>"对照各级编号。T 跟踪这条动态指令。"
        };
        return focusStage switch{
            0=>"下一步看译码，找出寄存器与立即数。",
            1=>"下一步看执行级的输入和输出。",
            2=>x.Store||x.Load?"下一步核对地址、方向和数据。":"下一步确认这条指令是否访问存储器。",
            3=>x.RegisterWrite?"下一步看 "+Asm.R(x.Destination)+" 的待写总线。":"下一步确认写回使能。",
            _=>x.RegisterWrite?"先看 D，再过上升沿检查 Q。":"检查提交记录，不要把保持看成写入。"
        };
    }
    void LearningCard(Ink i,QuadSet q,Rect r){
        if(r.IsEmpty||r.Height<26||r.Width<66)return;
        i.Rect(r.X,r.Y,r.Width,r.Height,Bg);i.Clip(r);
        var t=new DockInk(i,r,dockScroll);
        t.Label(PlaybackTime(),Nav);
        if(HoldAnswer&&Practice is {} lab){
            t.Line(lab.Question,Bright,true);
            t.Link("打开预测卡","prediction",()=>ShowDock(1));
        }else{
            if(!C.Isolated){
                var slot=AutoTarget?.Slot??(F.High&&C.History.LastOrDefault() is {} e?e.Slots[e.RegisterWrite?4:3]:C.Slots[focusStage]);
                if(slot.Valid&&slot.InProgram)t.Line((F.High?"沿前   ":"")+slot.Label,Bright,true,true,14.1);
            }
            if(VisibleLoad() is {} load){
                t.Line(load.Key,Mint,true);
                t.Line(load.WriteCycle==0?(C.Linked?C.Hit?"Cache 命中":"Cache 未命中":"原 DM")+"    "+Hex(load.Address,4)+"    读回 "+Hex(load.Word):
                    $"C{load.ReadCycle} MEM    /    C{load.WriteCycle} WB    "+(load.Sampled?"已写 ":"待写 ")+load.Destination,Nav,true);
            }else t.Line(FocusWords(q),Mint,true);
            if(F.High&&C.History.LastOrDefault() is {RegisterWrite:true} write)t.Value("已写 "+Asm.R(write.WriteReg),Hex(write.SampledRegister!.Value),Lilac);
            if(!C.Isolated&&!F.High&&focusStage==4&&C.Observe() is {RegisterWrite:true} x){
                t.Value("当前 "+Asm.R(x.Destination),Hex(F.Gpr(x.Destination)));
                t.Value("待写",Hex(x.Data),Lilac);
            }
            t.Line(NextLook(),Sub);
            if(!C.End||F.High)t.Link(F.High?"走下降沿":C.Sampling?"走上升沿":"下一观察点","observe",
                ()=>Run(()=>{if(F.High||C.Sampling)OneEdge();else C.Step();}),"只在越过上升沿时改变存储状态",true);
            if(bitWalk==null&&SelectedBit(q) is {} aim)t.Link("追一位    "+BitName(aim),"drill",()=>StartBitWalk(q,aim));
            if(Tour is {} tour)t.Link(tour.ShowAll?"只看主路径":"展开其他依赖","all-deps",()=>{tour.ShowAll=!tour.ShowAll;scene.InvalidateVisual();});
            t.Link("当前操作与来源","facts",()=>OperationSheet(q));
            if(C.History.LastOrDefault() is {} prev){
                t.Heading("最近一次采样");t.Line(EdgeReceipt(prev));
            }
        }
        dockTravel=Math.Max(0,t.Height-r.Height);
        if(dockScroll>dockTravel){dockScroll=dockTravel;scene.InvalidateVisual();}
        if(dockTravel>1){
            double bar=Math.Max(18,r.Height*r.Height/t.Height);
            i.Rect(r.Right-4,r.Top+(r.Height-bar)*dockScroll/dockTravel,3,bar,Line2,1.5);
        }
        i.Pop();
    }
    void SetTargetPreference(InterfaceView view,int lane){
        followPort=view;followLane=lane;
        if(following)Sync();
        else Notify("自动选点规则已保存。手动锁定仍保留，恢复跟随后应用。");
    }
    void LinkCache(FollowTarget a){
        if(!a.Memory||a.Sampled||!C.Linked||C.Isolated)return;
        string name=followPort switch{InterfaceView.Address=>"MemAddr",InterfaceView.Enable=>a.Role==TargetRole.Store?"MemWrite":"MemRead",
            _=>a.Role==TargetRole.Store?"MemData":"OutData"};
        var part=F.Cache.Parts.Single(p=>p.Name=="Pin"&&p.Label==name);
        var pin=F.Cache.Pin(name);
        CloseSheet();
        var mode=audience;
        OpenOriginal();ChartPoint(Atlas,part,[pin[a.Lane]],0);
        if(quadOpen&&audience!=mode)ReadAs(mode);
        Notify((a.Boundary?"分片接口对应 · 已切至 Cache 图":"片内访问 · Cache 原图")+"   "+name+"["+a.Lane+"]");
    }
    void OperationSheet(QuadSet q){
        if(q!=quad)return;
        Stop();
        var m=q.Inside;
        var p=Sheet(PlaybackTime()+"    /    "+CurrentSource,
            C.Isolated?"独立 Cache 记录请求和替换。不含 CPU 写回。":C.Piped?"五级同时工作。动态编号区分各级指令，访存和写回可能来自不同指令。":
            "IF、ID、EX、MEM、WB 是同一拍的五个观察点。切换它们不提交指令。上升沿才采样，下降沿不再提交。",780,792);
        if(HoldAnswer&&Practice is {} study){
            DocLine(p,"待预测",study.Question);
            SheetLink(p,"填写预测","预测后可沿着这一个位核对反馈回路。",()=>{CloseSheet();ShowDock(1);});return;
        }
        DocLine(p,following?"自动跟随":"手动锁定",FocusWords(q),Gold);
        if(VisibleLoad() is {} word){
            DocLine(p,"读回 #"+word.Token,$"C{word.ReadCycle}    {Hex(word.Address,4)}    {Hex(word.Word)} = {word.Word}    {word.Contact} = {word.Bit}",Mint);
            string to=word.WriteCycle>0?$"C{word.WriteCycle}    "+(word.Sampled?"已写 ":"待写 ")+word.Destination:"指令目的 "+word.Destination+"，写入要看 WB 有效信号。";
            DocLine(p,word.Scope,to+(word.Split?"    核对接口的位号与数据，两片之间没有可展示的片内走线。":"    按动态指令与数据对应，不推断导通路径。"),Nav);
        }
        if(F.High&&C.History.LastOrDefault() is {} receipt)DocLine(p,"刚刚采样",EdgeReceipt(receipt),Mint);
        if(!C.Isolated){
            var x=C.Observe();
            var slot=AutoTarget?.Slot??(F.High&&C.History.LastOrDefault() is {} current?current.Slots[current.RegisterWrite?4:3]:C.Slots[focusStage]);
            if(slot.InProgram&&slot.Valid)DocLine(p,F.High?"采样指令":"指令",slot.Address+"    "+slot.Label);
            if(F.High)SectionLabel(p,$"C{C.Cycle}  组合输入已重新求值");
            if(C.Piped)DocLine(p,"并行指令",string.Join("    ",Enumerable.Range(0,5).Select(SlotTag)));
            if(x.Load||x.Store){
                string address=Hex(x.Memory.Address,4);
                DocLine(p,"MEM  "+IdOf(x.Issue,C.Piped),$"{(x.Store?"写":"读")} {address}   {(x.Store?"←":"→")} {Hex(x.Store?x.Memory.Data:C.CurrentData)}   ·   "+(C.Linked?CacheStatus:"原 DM"),Mint);
            }else DocLine(p,"访存",MemoryReason(x));
            if(x.RegisterWrite)DocLine(p,"WB  "+IdOf(x.Wb,C.Piped),
                $"{x.Producer}   →   {Asm.R(x.Destination)}     现值 {Hex(F.Gpr(x.Destination))}     待写 {Hex(x.Data)}"+
                (F.Gpr(x.Destination)==x.Data?"    有效同值写入，Q 保持":""),Lilac);
            else DocLine(p,"写回",WbReason(x));
            if(AutoTarget is {Memory:true} target){
                if(target.Sampled)DocLine(p,"沿后","接口已进入下一拍。历史地址与数据见上方采样记录。");
                else{
                    DocLine(p,"去向",target.Boundary?m.D.Key+"  ·  "+target.Port+"    ↔    Cache 独立版图。两图仅确认接口对应，不跨图绘线。":
                        C.Linked?"CPU 与 Cache 共用当前裸片，沿已映射端点进一步核对。":"访问教学原图的本地 DM，联机 Cache 已旁路。",Nav);
                    if(C.Linked)SheetLink(p,"追到 Cache 原图",target.Port+"  ·  按当前接口与位号定位，时钟保持。",()=>LinkCache(target));
                }
            }
            if(area==Area.Cache&&C.Linked)
                SheetLink(p,"返回 CPU 观察点","保留当前时钟，按当前观察点恢复自动选择。",()=>{
                    var mode=audience;CloseSheet();ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,3);ReadAs(mode);Sync();
                });
            if(area==Area.Cpu){
                SectionLabel(p,"自动定位规则");
                void Select(InterfaceView kind){CloseSheet();SetTargetPreference(kind,followLane);}
                ModeRow(p,("访存数据",followPort==InterfaceView.Data,()=>Select(InterfaceView.Data)),
                    ("地址",followPort==InterfaceView.Address,()=>Select(InterfaceView.Address)),
                    ("读写使能",followPort==InterfaceView.Enable,()=>Select(InterfaceView.Enable)));
                ModeRow(p,("自动选位",followLane<0,()=>{CloseSheet();SetTargetPreference(followPort,-1);}),
                    ("第 0 位",followLane==0,()=>{CloseSheet();SetTargetPreference(followPort,0);}),
                    (followLane>0?$"位号 {followLane}":"指定位号…",followLane>0,()=>Prompt("跟随位号","输入 0 到 31。控制脚固定为单比特。",Math.Max(0,followLane).ToString(),"应用",
                        text=>SetTargetPreference(followPort,(int)Asm.Number(text,0,31)))));
                DocLine(p,"自动选位","写回优先最低变化位，同值选最低有效 1 或位 0。访存默认数据位 0、地址位 2。改变规则不会解除手动锁定。");
            }
            SheetLink(p,"请求、使能与采样依据",NextLook(),()=>ExplainEdge());
        }
        SectionLabel(p,"显示范围");
        DocLine(p,"数字样本",Samples(m)+"    /    "+TraceExplanation(q),Nav);
        var pins=Contacts(q.Outside).ToArray();
        int active=pins.Count(t=>(m.S.Depend[t.Net]&DisplayMask)!=0);
        if(pins.Length>0)DocLine(p,"接口", $"{q.Outside.Ring?.Pads.Length??pins.Length} 个触点中有 {pins.Length} 个信号。{ScopeName} {active} 个，整拍依赖 {pins.Count(t=>m.S.Depend[t.Net]!=0)} 个。"+
            (HasReference(m)?$"两份样本间翻转 {pins.Count(t=>m.Old[t.Net]!=m.V[t.Net])} 个。":"无前一样本。"));
        if(PlacementFocus(q) is {} fp)DocLine(p,"模块归属",fp.Owner.Path+"  ·  "+fp.Members.Length.ToString("N0")+" 个放置实例。归属数与翻转数分别统计。",Gold);
        if(bitWalk==null&&SelectedBit(q) is {} dest)SheetLink(p,"追一位    /    "+BitName(dest),"按实际连接进入反馈回路、放置与器件。",()=>StartBitWalk(q,dest));
        if(m.Fet!=null)SheetLink(p,"同栅互补管    /    Ctrl+G","核对真实栅区、两条电源支路与输出端，区分数据引脚和漏极。",()=>PairSheet(q));
        SheetLink(p,"选中位置与映射依据",SiteTag(q)+"   /   "+ScopeTag(q),()=>IdentitySheet(q));
        SheetLink(p,"观看设置","跟随目标、固定相机、比较范围与辅助面板",()=>PlaybackOptions(q));
    }
}

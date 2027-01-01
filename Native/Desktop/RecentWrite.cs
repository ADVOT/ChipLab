using System.Windows.Automation;
using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Immutable receipts share the original Tick. Undo, reload and execution
    // after a rewind replace that object even for an identical PC and value.
    sealed record Receipt(Tick Tick,LoadWord? Read,int Lane){
        public Slot Op=>Tick.Slots[4];
        public uint Value=>Tick.WriteData;
        public string Destination=>"R"+Tick.WriteReg+"  "+Asm.R(Tick.WriteReg);
        // Tick.Retired is captured before this accepted edge. History may
        // include stalls and non-writing commits, neither can be renumbered by a filter.
        public int Ordinal=>Tick.Retired+1;
        public string Commit=>$"第 {Ordinal} 次提交 · {Asm.R(Tick.WriteReg)} ← {Value}";
        public string Fetch=>$"取指 #{Op.Token}   ·   C{Tick.Cycle} ↑";
        public string Caption=>Commit+"      "+Fetch+"      "+Op.Address+"   "+Op.Label;
        public string Origin=>Read is {} r?
            "C"+r.ReadCycle+" MEM   "+Hex(r.Address,2)+"  读回 "+r.Word+"     "+r.Contact+"="+r.Bit+"   ·   "+r.Scope:
            "写回前 "+Tick.PriorRegister+"   ·   写口 "+Value;
    }
    sealed record ReceiptIndex(Computer Owner,int Count,Tick Tail,bool Whole,int Lane,Receipt? Latest,Receipt? Load);
    ReceiptIndex? receiptIndex;
    Receipt? ReadReceipt(Tick e,int lane){
        if(e is not {RegisterWrite:true,PriorRegister:not null,SampledRegister:uint saved}||
            saved!=e.WriteData||e.Slots.Length!=5||e.WriteReg is <1 or >31||
            e.Cycle<=0||e.Cycle>C.History.Count||!ReferenceEquals(e,C.History[e.Cycle-1]))return null;
        var op=e.Slots[4];
        if(op is not {Stage:4,Valid:true,InProgram:true,Token:>0}||!C.Program.Contains(op.Pc)||
            C.Program.Lines[C.Program.Index(op.Pc)].Word!=op.Ir)return null;
        lane=LaneFor(lane,e.PriorRegister.Value,e.WriteData);
        var read=SampledLoad(e,lane);
        if(op.Ir>>26==35&&read==null)return null;
        return new(e,read,lane);
    }
    ReceiptIndex? Receipts(){
        var list=C.History;
        if(list.Count==0||C.Isolated){receiptIndex=null;return null;}
        int lane=followLane is >=0 and <32?followLane:-1;
        var prev=receiptIndex;
        if(prev!=null&&(prev.Owner!=C||prev.Lane!=lane||prev.Whole!=FullChip||prev.Count>list.Count||
            !ReferenceEquals(list[prev.Count-1],prev.Tail)))prev=null;
        if(prev?.Count==list.Count)return prev;
        Receipt? latest=null,load=null;
        int stop=prev?.Count??0;
        for(int n=list.Count-1;n>=stop;n--){
            if(ReadReceipt(list[n],lane) is not {} w)continue;
            latest??=w;
            if(w.Read!=null){load=w;break;}
        }
        return receiptIndex=new(C,list.Count,list[^1],FullChip,lane,latest??prev?.Latest,load??prev?.Load);
    }
    // The expanded stack does not have a reading bar. Its existing status strip
    // owns the same action, without moving the four planes or their hit targets.
    bool CanReview=>quadOpen&&area==Area.Cpu&&FrameHost.Experiment==this&&training==null&&
        recall==null&&!HoldAnswer&&bitWalk==null&&Tour==null&&quad?.Main.Wave==null&&
        (Learning||space==SpaceMode.Stack&&C.End&&!Viewing);
    Receipt? LatestReview(){
        if(!CanReview||Receipts() is not {} items||items.Load==null&&VisibleLoad()!=null)return null;
        return items.Load??items.Latest;
    }
    void ReviewAction(Ink ink,QuadSet q,Receipt recent,Rect r,bool stack){
        string kind=recent.Read!=null?"lw":"写回";
        string label=$"回看 {kind} · 第 {recent.Ordinal} 次提交";
        string full=label+" · "+recent.Value;
        var face=Face(0,true);
        bool icon=stack&&r.Width>=128;
        double limit=r.Width-(icon?34:10);
        double Width(string text)=>new FormattedText(text,System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,face,12.2,B(Nav),ink.Dpi).Width;
        if(Width(full)<=limit)label=full;
        else if(Width(label)>limit)label=$"回看 {kind} · 提交 {recent.Ordinal}";
        if(Width(label)>limit)label="回看 "+kind;
        bool hover=ink.Over(r);
        ink.Rect(r.Left,r.Top,r.Width,r.Height,hover?Lift:stack?NavFill:Pane,4,hover?Nav:NavLine);
        double center=r.Y+r.Height*.5;
        if(icon){
            double x=r.Left+16;
            ink.Circle(x,center,5.7,"",Nav,1.25);
            ink.L(x,center-3,x,center,Nav,1.2);ink.L(x,center,x+2.7,center+1.6,Nav,1.2);
            ink.Poly([new(x-8.6,center-4.8),new(x-4.9,center-.9),new(x-2.9,center-5.7)],Nav);
        }
        ink.T(label,r.Left+r.Width/2+(icon?10:0),center-9,12.2,Nav,true,0,limit,.5);
        var owner=C;bool whole=FullChip;
        ink.Target(r,"play-recent",()=>{
            if(quad==q&&C==owner&&FullChip==whole&&CanReview)RecallWrite(recent);
        },recent.Caption+"\n打开只读快照，用「全部写回」选更早的提交。Esc 返回当前观察点。");
    }
    double RecentButton(Ink ink,QuadSet q,double start,double end,double top,double height){
        if(end-start<258||LatestReview() is not {} recent)return end;
        double room=end-start;
        double width=room>=549?143:room>=386?110:88;
        var box=new Rect(end-width-4,top+3,width,height-6);
        ReviewAction(ink,q,recent,box,false);
        return box.Left-2;
    }
    bool StackReview(Ink ink,QuadSet q,Rect r){
        if(space!=SpaceMode.Stack||r.Width<236||LatestReview() is not {} recent)return false;
        double width=r.Width>=715&&ActualWidth>=1150?151:r.Width>=470?126:98;
        double start=r.Left+8;
        var time=PlaybackTime();
        double w=ink.T(time,start,r.Y+6,12.5,Sub,true,0,Math.Min(168,r.Width-width-28));
        double x=start+w+14;
        var button=new Rect(x,r.Y+1.5,width,r.Height-3);
        ReviewAction(ink,q,recent,button,true);
        var context=new Rect(start,r.Top,w+6,r.Height);
        ink.Target(context,"physical-context",()=>IdentitySheet(q),"查看当前指令、器件和映射依据");
        double left=button.Right+7;
        if(C.End&&r.Right-left>=98){
            var list=new Rect(left,button.Y,94,button.Height);
            bool hover=ink.Over(list);
            if(hover)ink.Rect(list.X,list.Y,list.Width,list.Height,NavFill,4,NavLine);
            ink.T("全部写回  ›",list.X+47,list.Y+list.Height/2-9,12.2,Nav,true,0,88,.5);
            ink.Target(list,"play-receipts",()=>{
                if(FrameHost.Current==this&&quad==q&&C.End&&LatestReview() is {} last&&
                    ReferenceEquals(last.Tick,recent.Tick))RecallBrowser();
            },"按提交顺序查看每次写回，可只看 lw。选一条进入只读快照。");
            left=list.Right+6;
        }
        double room=r.Right-left-5;
        if(room>126&&C.End){
            // Explain the history button, not an invented active WB at C10.
            string last=recent.Commit+"     "+recent.Fetch;
            ink.L(left,r.Top+7,left,r.Bottom-7,Line2);
            ink.T(last,left+13,r.Y+6,12.1,Sub,false,0,room-17);
        }else if(room>126){
            var target=new Rect(left,r.Top,room,r.Height);
            if(ink.Over(target))ink.Rect(target.X,target.Y,target.Width,target.Height,Lift,3);
            ink.T(StatusIdentity(q,!showIdentifiers),left+8,r.Y+6,12.2,Sub,false,0,room-12);
            ink.Target(target,"physical-context-detail",()=>IdentitySheet(q),"查看当前指令、器件和映射依据");
        }
        return true;
    }

    sealed record Recollection(Shell Owner,Receipt Shown,Receipt? Alternate,int Cycle,int Retired,uint Pc,string Source,Micro Mapping);
    Recollection? recall;
    static string ReceiptPath(Receipt r){
        string origin=r.Read is {} w?$"C{w.ReadCycle} MEM  {Hex(w.Address,2)} 读回 {w.Word}    {w.Contact}={w.Bit}":r.Origin;
        string scope=r.Read is {} word?"    ·    "+word.Scope:"";
        return origin+$"    →    C{r.Tick.Cycle} ↑ WB    该沿写入 R{r.Tick.WriteReg}[{r.Lane}]={r.Value>>r.Lane&1}"+scope;
    }
    void ReceiptFacts(Receipt item,string note){
        var p=Sheet("写回历史    /    "+item.Caption,"只读提交记录。原实验停在 C"+C.Cycle+"，已提交 "+C.Retired+" 条。",746,424);
        DocLine(p,"记录",ReceiptPath(item),Nav);
        DocLine(p,"采样",item.Destination+"    "+item.Tick.PriorRegister+"  →  "+item.Value,Mint);
        DocLine(p,"范围",note,Gold);
    }
    async void RecallWrite(Receipt item){
        if(released||FrameHost.Current!=this||Glass is not {} mapping||boardLoading||C.Isolated||
            (!CanReview&&CompletedPathWrite()!=item)||ReadReceipt(item.Tick,item.Lane)!=item)return;
        var last=Receipts();
        var alternate=item.Read!=null?last?.Latest:last?.Load;
        if(ReferenceEquals(alternate?.Tick,item.Tick))alternate=null;
        Stop();StopPointerHelp();CancelEndpoint();volume?.CancelZoom();
        if(C.Hardware!=null||mapping.Bench!=null||mapping.Wave!=null){
            ReceiptFacts(item,"此模式还涉及外部网表或局部回放。此处只显示主机采样，不推断过去的管级状态。");return;
        }
        // Fork copies values, stimuli and history. Restore deltas only on the
        // copy. No ROM reload, clock execution or synthetic inputs are needed.
        var copy=C.Fork();
        var record=new Recollection(this,item,alternate,C.Cycle,C.Retired,F.Pc,programName,mapping);
        var revision=F.Revision;var original=C;
        var prompt=Sheet("正在核对历史快照",item.Caption+"    /    "+item.Destination+" = "+item.Value,622,227);
        DocLine(prompt,"原实验","保留在 C"+C.Cycle+"，关闭此卡可取消回看。",Nav);
        var panel=overlay;
        using var request=new CancellationTokenSource();
        try{
            await Dispatcher.Yield(DispatcherPriority.Background);
            if(released||overlay!=panel)return;
            transientCancel=request;
            var cancel=request.Token;
            await Task.Run(()=>{
                while(copy.History.Count>item.Tick.Cycle){cancel.ThrowIfCancellationRequested();copy.Undo();}
                if(!ReferenceEquals(copy.History.LastOrDefault(),item.Tick))throw new InvalidDataException("提交记录已改变。");
                copy.F.RestorePrior(item.Tick.Changed,item.Tick.Mem,item.Tick.SystemEvent?.Input);
                copy.F.ClockLevel(true);copy.JumpScope(4);
                if(copy.F.Gpr(item.Tick.WriteReg)!=item.Value||copy.F.Pc!=item.Tick.SampledPc||
                    copy.Cycle!=item.Tick.Cycle+1||copy.Retired!=item.Tick.Retired+1)
                    throw new InvalidDataException("提交记录与恢复的寄存器或 PC 不匹配。");
            },cancel);
            if(cancel.IsCancellationRequested||overlay!=panel||released||FrameHost.Current!=this)return;
            CloseSheet();
            if(C!=original||F.Revision!=revision||Glass!=mapping||ReadReceipt(item.Tick,item.Lane)!=item)return;
            var page=new Shell(FrameHost,copy){
                recall=record,preferChip=preferChip,programName=programName,reduceMotion=reduceMotion
            };
            FrameHost.ShowSnapshot(this,page);
        }catch(OperationCanceledException){/* closing the status card cancels a long rewind */}
        catch(Exception ex)when(ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException){
            if(!released&&FrameHost.Current==this&&overlay==panel)ReceiptFacts(item,ex.Message+" 仅保留提交读数。");
        }finally{if(transientCancel==request)transientCancel=null;}
    }

    TextBlock? receiptPath;
    void MountRecall(){
        var info=recall!;var saved=info.Shown;
        // Mount only the microscope and its controls. The program editor,
        // navigation, clock and tutorial remain on the underlying experiment.
        main.Visibility=Visibility.Collapsed;
        stage.Children.Remove(sceneFrame);
        content.RowDefinitions.Add(new(){Height=GridLength.Auto});
        content.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});
        content.Add(sceneFrame,0,1);
        var header=GridOf([0,-1,0],[0]);
        header.Add(Badge("历史快照",Nav,NavFill).Margin(0,0,16,0));
        var title=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        var headline=Txt(saved.Caption,14.2,Bright,true);
        headline.TextWrapping=TextWrapping.Wrap;headline.TextTrimming=TextTrimming.None;
        title.Children.Add(headline);
        receiptPath=Txt(ReceiptPath(saved),13.2,Mint,true);receiptPath.TextWrapping=TextWrapping.Wrap;
        title.Children.Add(receiptPath.Margin(0,4,0,0));header.Add(title,1);
        var tools=Row();
        bool lesson=info.Owner.training!=null;
        string owner=lesson?"第一课":"原实验";
        tools.Children.Add(Txt($"{owner} C{info.Cycle}  ·  已提交 {info.Retired} 条",12.6,Sub).Margin(0,0,12,0));
        var browse=lesson?Btn("返回第一课",ExitRecall,"back","保留已经提交的 21 · Esc"):
            Btn("全部写回",RecallBrowser,tip:"按提交顺序查找更早的动态指令");
        AutomationProperties.SetAutomationId(browse,lesson?"history-return":"history-list");tools.Children.Add(browse.Margin(0,0,8,0));
        if(!lesson&&info.Alternate is {} other){
            var alt=Btn((other.Read==null?"最近写回":"最近 lw")+" · 提交 "+other.Ordinal,()=>{
                ExitRecall();info.Owner.RecallWrite(other);
            },tip:other.Caption);
            AutomationProperties.SetAutomationId(alt,"history-other");tools.Children.Add(alt.Margin(0,0,10,0));
        }
        header.Add(tools,2);
        content.Add(Hair(header.Margin(17,12,17,12),new(0,0,0,1),Chrome));
        try{
            // Rebind the very same immutable die with a new PhysicalState.
            // A private camera cannot overwrite a watch, zoom or live sample.
            var die=info.Mapping.D;
            scopes[die.Key]=new Micro(info.Mapping);
            ChangeView(Area.Cpu);QuadToggle();
            if(quad is not {} q||q.Main.D!=die||C.History.LastOrDefault()!=saved.Tick||
                ReadReceipt(saved.Tick,saved.Lane)!=saved||
                !StorageBit(q,VerifiedBit(q,RegisterGate(saved.Tick.WriteReg,saved.Lane)),out var bit,out var net))
                throw new InvalidDataException("未核实原版图的寄存器连接。");
            var proof=new StorageStudy(bit,net,null);
            proof.Read(q.Inside,true);
            var loop=bit.Loop;
            var mux=q.Inside.Local(die.Chips[loop.Mux],true);
            int data=(int)(saved.Value>>bit.Lane)&1;
            int prior=(int)(saved.Tick.PriorRegister!.Value>>bit.Lane)&1;
            if(!proof.HasEdge||proof.Last[net.Reset]!=1||proof.Last[net.Q]!=prior||proof.Last[net.D]!=data||
                proof.Levels[net.Q]!=data||mux[loop.SelPin]!=1||mux[loop.DataPin]!=data||mux[loop.OutPin]!=data||
                saved.Read!=null&&StorageWord(proof,q.Inside)!=saved.Read)
                throw new InvalidDataException("选择器、D 或 Q 与提交记录不一致。");
            OpenStorage(q,3,bit);
            if(storage is not {} s||quad==null)throw new InvalidDataException("无法核实历史采样。");
            // Preserve the device selected before the edge. Q drive is read
            // independently from both transistor states and the supply path.
            s.CompareOld=true;s.Read(quad.Inside,true);
            CommitStorage(s.ForPage(3),true);StorageSample(false);
            scene.Focus();
        }catch(Exception ex)when(ex is InvalidDataException or InvalidOperationException or ArgumentException or IOException){
            ExitRecall();info.Owner.ReceiptFacts(saved,ex.Message+" 仅保留提交读数。");
        }
    }
    void RecallBrowser(){
        var page=recall;
        if(page==null&&(!CanReview||!C.End||space!=SpaceMode.Stack||LatestReview()==null))return;
        var origin=page?.Owner??this;
        int lane=origin.followLane;
        int offset=0;bool loads=false;
        var host=Sheet("写回历史","提交按指令完成顺序计数，包含未写寄存器的指令。取指编号可能跳号。选一条查看写入沿前后。",770,636);
        var tabs=new StackPanel();host.Children.Add(tabs);
        void Render(){
            tabs.Children.Clear();
            var writes=new List<Receipt>();
            var list=origin.C.History;
            for(int n=list.Count-1;n>=0;n--){
                if(origin.ReadReceipt(list[n],lane) is not {} hit||loads&&hit.Read==null)continue;
                writes.Add(hit);
            }
            void Tab(bool only){loads=only;offset=0;Render();}
            var all=Choice("全部写回",!loads,()=>Tab(false));
            var filtered=Choice("只看 lw",loads,()=>Tab(true));
            AutomationProperties.SetAutomationId(all,"history-all");
            AutomationProperties.SetAutomationId(filtered,"history-loads");
            var row=Row(all,filtered.Margin(6,0,0,0),
                Txt("共 "+writes.Count+" 次   ·   "+(lane<0?"按写入值自动选位":"第 "+lane+" 位"),12.5,Sub).Margin(15,0,0,0));
            tabs.Children.Add(row.Margin(0,4,0,12));
            foreach(var pick in writes.Skip(offset).Take(8)){
                string desc=pick.Read is {} r?"MEM C"+r.ReadCycle+"   "+Hex(r.Address,2)+" 读回 "+r.Word+"     /     ":"";
                var button=SheetLink(tabs,pick.Caption,
                    desc+pick.Destination+"     "+pick.Tick.PriorRegister+"  →  "+pick.Value,()=>{
                        CloseSheet();
                        if(ReferenceEquals(pick.Tick,page?.Shown.Tick))return;
                        if(page!=null)ExitRecall();
                        origin.RecallWrite(pick);
                    },ReferenceEquals(pick.Tick,page?.Shown.Tick));
                AutomationProperties.SetAutomationId(button,"history-cycle-"+pick.Tick.Cycle);
            }
            if(writes.Count==0)tabs.Children.Add(Para("当前历史里没有可核实的 lw 写回。",13,Sub));
            var nav=Row();
            if(offset>0)nav.Children.Add(Btn("前一页",()=>{offset-=8;Render();}));
            if(offset+8<writes.Count)nav.Children.Add(Btn("后一页",()=>{offset+=8;Render();}));
            tabs.Children.Add(nav);
            for(DependencyObject? parent=host;parent!=null;parent=VisualTreeHelper.GetParent(parent))
                if(parent is ScrollViewer scroll){scroll.ScrollToTop();break;}
        }
        Render();
    }
    void UpdateReceiptLane(StorageStudy s,LoadWord? lane){
        if(recall is not {} page||receiptPath==null)return;
        var receipt=page.Shown;
        if(receipt.Read!=null&&lane!=(receipt.Read with{Lane=s.Bit.Lane})){
            receiptPath.Text="该位的 MEM 与触发器采样未能相互核实。保留本地 D、Q 读数。";return;
        }
        string line=ReceiptPath(receipt with{Lane=s.Bit.Lane,Read=lane});
        if(receiptPath.Text!=line)receiptPath.Text=line;
    }
    bool RecallKey(KeyEventArgs e){
        if(e.Key==Key.Escape){
            if(overlay!=null)CloseSheet();else ExitRecall();
            e.Handled=true;return true;
        }
        if(e.Key is Key.Tab or Key.LeftShift or Key.RightShift or Key.System or Key.LeftAlt or Key.RightAlt||
            (e.Key==Key.Enter||e.Key==Key.Space)&&e.OriginalSource is Button)return true;
        if(overlay==null){
            if(e.Key==Key.Left)StorageSample(true);
            else if(e.Key==Key.Right)StorageSample(false);
            else if(e.Key==Key.Home)SelectStorageFrame(StorageFrame.Pair);
            else if(e.Key==Key.G&&Keyboard.Modifiers==ModifierKeys.Control)StorageDetails();
            else if(e.Key==Key.I&&Keyboard.Modifiers==ModifierKeys.Control)ToggleProcess();
            else if(e.Key is Key.F9 or Key.F10 or Key.F12 or Key.Space)Notify("只读历史快照。用 ← 和 → 对比沿前与沿后，Esc 返回实验。");
        }
        e.Handled=true;return true;
    }
    void ExitRecall(){
        if(recall==null||released||FrameHost.Current!=this)return;
        StopTravel(true);FrameHost.CloseSnapshot(this);
    }
}

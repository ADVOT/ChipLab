using Microsoft.Win32;
using System.Text;
using System.Text.Json;
using System.Globalization;
using System.Windows.Controls.Primitives;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    Grid? overlay;
    readonly System.Text.UTF8Encoding utf=new(false);
    void CloseSheet(){
        if(boardLoading)return;
        transientCancel?.Cancel();transientCancel=null;
        compareCancel?.Cancel();compareCancel=null;
        faultCancel?.Cancel();faultCancel=null;
        courseDesk?.Leave();courseDesk=null;
        if(overlay!=null)content.Children.Remove(overlay);
        main.IsEnabled=true;overlay=null;scene.Focus();
    }
    StackPanel Sheet(string title,string intro="",double width=630,double desired=0,bool pause=true){
        CancelEntry();if(pause)Stop();if(overlay!=null)CloseSheet();
        main.IsEnabled=false;
        overlay=new Grid{Background=B("#AE03080E")};Grid.SetRowSpan(overlay,2);content.Children.Add(overlay);
        var pane=GridOf([-1],[0,-1]);
        var top=GridOf([-1,0],[-1]);
        top.Add(Txt(title,20,Bright,true));top.Add(Btn("",CloseSheet,"close","关闭 · Esc",flat:true),1);
        pane.Add(Hair(top.Margin(22,13,15,13),new(0,0,0,1),Pane));
        var body=new StackPanel{Margin=new(23,17,23,23)};
        var scroll=pane.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},0,1);
        if(intro!="")body.Children.Add(Para(intro,13.1,Sub).Margin(0,0,0,11));
        var box=Box(pane,Pane,Line2,12);
        box.HorizontalAlignment=HorizontalAlignment.Center;box.VerticalAlignment=VerticalAlignment.Center;
        box.Width=Math.Min(width,Math.Max(440,ActualWidth-80));
        box.MaxHeight=Math.Max(450,ActualHeight-122);
        if(desired>0)box.Height=Math.Min(desired,box.MaxHeight);
        overlay.Children.Add(box);
        overlay.MouseDown+=(_,e)=>{if(e.OriginalSource==overlay)CloseSheet();};
        if(!App.Testing)Fade(box,115);
        return body;
    }
    static void SectionLabel(StackPanel p,string title){
        p.Children.Add(Txt(title,14.3,Bright,true).Margin(0,13,0,3));
    }
    static void DocLine(StackPanel p,string name,string body,string color=Sub){
        var r=GridOf([144,-1],[0]);
        r.Add(Txt(name,12.7,color,true));r.Add(Para(body,12.8,Bright),1);
        p.Children.Add(r.Margin(0,7,0,1));
    }
    static Button SheetLink(StackPanel panel,string name,string body,Action act,bool active=false,string icon="right"){
        var row=GridOf([-1,31],[0,0]);
        row.Add(Txt(name,13.7,active?Mint:Bright,true));
        if(body!="")row.Add(Para(body,12.3,Sub).Margin(0,4),0,1);
        row.Add(Icon(active?"check":icon,16,active?Mint:Dim),1,0,1,2);
        var b=new Button{Content=row,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new(13,10,7,10),Margin=new(0,7,0,0),Background=B(active?"#143331":"#15202C"),BorderBrush=B(active?"#305E55":Line)};
        System.Windows.Automation.AutomationProperties.SetName(b,name);
        b.Click+=(_,_)=>act();panel.Children.Add(b);return b;
    }
    void Prompt(string title,string note,string start,string button,Action<string> act){
        var sheet=Sheet(title,note,490);
        var box=new TextBox{Text=start,FontFamily=Fixed,FontSize=15.5};
        sheet.Children.Add(box);
        var error=Para("",12.5,Red);sheet.Children.Add(error.Margin(0,7));
        void Done(){
            try{act(box.Text.Trim());CloseSheet();}
            catch(Exception e)when(e is ArgumentException or FormatException or OverflowException or InvalidOperationException){error.Text=e.Message;box.Focus();}
        }
        sheet.Children.Add(Btn(button,Done,"right",accent:true).Margin(0,10));
        box.Loaded+=(_,_)=>{box.Focus();box.SelectAll();};
        box.KeyDown+=(_,e)=>{if(e.Key==Key.Return){e.Handled=true;Done();}};
    }
    void AddressInput()=>Prompt("按地址定位","输入十进制或 0x 开头的十六进制字节地址，自动定位到包含该字节的字。",Hex((uint)RamSelection*4,3),"查看",s=>{
        uint pos=Asm.Number(s,0,RamCount*4-1);
        ramLine=(int)(pos>>2);ramFollow=false;SetToolbar();Sync();
    });
    void SeekInput()=>Prompt("跳到指定时钟","从第 1 拍开始计数。图中显示沿前状态，若程序已结束，会停在最后一次提交之后。",C.Cycle.ToString(),"回放",s=>{
        C.Seek((int)Asm.Number(s,1,10001)-1);historyDrag=0;Sync();
    });
    void ExportHistory(){
        var file=new SaveFileDialog{Title="导出已提交的逐拍记录",FileName="ChipLab-"+SourceId+"-C"+C.History.Count+".csv",Filter="CSV 表格|*.csv"};
        if(file.ShowDialog(this)!=true)return;
        try{
            using var w=new StreamWriter(file.FileName,false,new UTF8Encoding(true));
            w.WriteLine("clock,IF,ID,EX,MEM,WB,Stall,Flush,MemRead,MemWrite,Address,WriteData,ReadData,Hit,Way,RegWrite,RegAddr,RegData,ChangedBits,Commit,Wait,IRQ,Exception,ExcCode,IssuePC,VA,Accepted,NextPcInput,PCBefore,NextPC,Redirect,BusValid,BusReady,Busy,HardwareIrq,Pending,Winner");
            foreach(var t in C.History){
                var slot=Enumerable.Range(0,5).Select(index=>t.Slots.Length>index&&t.Slots[index].Valid&&t.Slots[index].InProgram?Hex(t.Slots[index].Pc,4)+" "+t.Slots[index].Op:"");
                string h=C.Linked&&t.HasMemory?(t.Hit?"1":"0"):"";
                string dest=t.WriteReg<0?"":t.WriteReg.ToString();
                w.WriteLine(string.Join(",",new[]{t.Cycle.ToString()}.Concat(slot).Concat([
                    t.Stalled?"1":"0",t.Flushed?"1":"0",t.Mem.Reading?"1":"0",t.Mem.Writing?"1":"0",
                    t.HasMemory?Hex(t.Mem.Address):"",t.Mem.Writing?Hex(t.Mem.Data):"",t.Mem.Reading?Hex(t.Value):"",h,
                    h==""?"":t.Way.ToString(),t.WriteReg>=0?"1":"0",dest,t.WriteReg>=0?Hex(t.WriteData):"",t.Changed.Changes.Length.ToString(),t.Committed?"1":"0",t.SystemEvent?.Held==true?"1":"0",
                    t.SystemEvent?.Interrupt==true?"1":"0",t.SystemEvent?.Exception==true?"1":"0",
                    t.SystemEvent?.Exception==true?t.SystemEvent.Value.Code.ToString():"",
                    t.SystemEvent is {} a?Hex(a.Pc):"",t.SystemEvent is {} b?Hex(b.Va):"",
                    t.SystemEvent?.Accepted==true?"1":"0",t.SystemEvent is {} d?Hex(d.Target):"",
                    t.SystemEvent is {} e?Hex(e.PcBefore):"",t.SystemEvent is {} f?Hex(f.NextPc):"",
                    t.SystemEvent?.Redirect==true?"1":"0",t.SystemEvent?.Valid==true?"1":"0",t.SystemEvent?.Ready==true?"1":"0",
                    t.SystemEvent?.Input.Busy==true?"1":"0",t.SystemEvent is {} g?Hex(g.Input.Irq,2):"",
                    t.SystemEvent is {} ip?Hex(ip.Pending,2):"",t.SystemEvent is {Interrupt:true} wEvent?Hex(wEvent.Winner,2):""
                ])));
            }
            Notify("已导出 "+C.History.Count+" 拍  ·  "+Path.GetFileName(file.FileName));
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){Notify(ex.Message);}
    }
    static readonly (string Name,string About,Request[] Requests)[] traces=[
        ("写入、命中与 LRU","将地址 32 写成 21。再次访问同组的块，观察每一路的有效位和排名。",Computer.ExampleTrace),
        ("五个块争四路","五个地址的组号相同。最后两次访问检测重读 0 后究竟淘汰了谁。",new uint[]{0,64,128,192,0,256,0,64}.Select(a=>new Request(true,false,a,0)).ToArray()),
        ("块内相邻字","写入同一块的四个字，从后向前读回，再试下一个块。",new uint[]{0,4,8,12}.Select((a,n)=>new Request(false,true,a,(uint)(11*(n+1)))).Concat(new uint[]{12,8,4,0,16}.Select(a=>new Request(true,false,a,0))).ToArray()),
        ("最后一个字","高端地址 0xFFC 与 0x07C 仅在原版 DM 发生地址折叠。", [new(false,true,4092,0xA5A50F0F),new(true,false,124,0),new(true,false,4092,0)]),
    ];
    void Demos(){
        var p=Sheet(C.Isolated?"Cache 实验库":"CPU 实验库",C.Isolated?"选择一组请求将复位独立 Cache。已有 CPU 状态仍会保留。":"基础核和系统核分别保存进度。同一核型的单周期和流水线共用程序，载入新实验会同时复位。",670);
        SheetLink(p,"课程实验    /    Ctrl + K","按讲义和页码定位，改参数、逐拍推演和自测。在独立电路窗口中复现选中的一拍。",()=>CourseDialog(),false,"book");
        SheetLink(p,"门电路与晶体管    /    Ctrl + F1","切换四管 NAND 的 A、B，沿开关连接看输出，再检查全加器和寄存器的实际布线。",()=>OpenLogicBench());
        if(C.Isolated){
            foreach(var ex in traces)SheetLink(p,ex.Name+"   ·   "+ex.Requests.Length+" 次",ex.About,()=>{
                C.SetRequests(ex.Requests);CloseSheet();ChangeView(Area.Cache,2);
            },C.Requests.SequenceEqual(ex.Requests));
        }else{
            SheetLink(p,"21 怎样变成 42？    /    Ctrl + J","独立窗口。从 sw 和 lw 到触发器、同栅互补管和加法，比较两种 CPU 的实际时序。",StartLoadLesson,false,"time");
            SheetLink(p,"原图追踪    /    $t0 的第 5 位","载入并复位基础核，停在第一条 addiu 写回前。沿 WD[5] 进入触发器，比较两次写入 32 时 Q 的变化。",WritebackLesson,false,"layers");
            SheetLink(p,"写两次 32，Q 翻转几次？    /    变式与反向追踪","改动第二条、换位号、从 T 管号追到存储位，或做一次开路实验。先预判，再读数。",PracticeMenu,false,"code");
            SheetLink(p,"写请求何时生效？    /    六个关键拍","从 CP0、溢出、总线等待、TLB 重试或两级同时活动的指令开始。可在独立窗口验证。",()=>EdgeExperiments(),false,"time");
            SheetLink(p,"M3 凹口    /    金属间距反例","在真实 GDS 上对照 EXL 改线的两次结果，量出同一根导线的最小间距。",NotchDialog,false,"search");
            SheetLink(p,"对照我的程序    /    Ctrl + F8","从当前源码与引脚计划开始，分别执行单周期与流水线，可选实际布线后门电路。",()=>CompareCurrent(),false,"time");
            SheetLink(p,"双核对照    /    F8","在 300 个程序中逐条对照寄存器、时钟和异常。第 58 号可以观察 tlbwr 如何选组和选路。",ReplayDialog,false,"time");
            SheetLink(p,"追踪 addu    /    从进位到真实布线","载入 0x7FFF FFFF + 1，停在执行阶段。点击进位波形，定位对应门、MOS 和上游翻转。",AdduLab,false,"time");
            if(HasTrace("basics")||HasTrace("adder"))SheetLink(p,"晶体管瞬态    /    ngspice","回放独立版图的电压波形，点选逻辑门和 MOS 查看四端的采样值。当前 CPU 状态保留。",OpenVoltages,false,"time");
            SectionLabel(p,"系统核    /    CP0、异常、地址转换与握手");
            foreach(var ex in Asm.SystemDemos)SheetLink(p,ex.Title,ex.Purpose,()=>StartSystem(ex),C.Extended&&ex.Source.Trim()==program.Source);
            SectionLabel(p,"课程通路    /    "+(C.Extended?"在系统核运行":"在基础核运行"));
            foreach(var ex in Asm.Demos)SheetLink(p,ex.Title,ex.Purpose,()=>{
                LoadProgram(CompileImage(ex.Source),ex.Title);CloseSheet();systemView=false;
                if(area==Area.Time||area==Area.Board||C.Extended)ChangeView(Area.Cpu,2);
            },ex.Source.Trim()==program.Source);
        }
        SheetLink(p,C.Isolated?"编辑自己的请求队列":"编写程序或读取 ROM 镜像",C.Isolated?"每行一个 R 或 W，地址按字对齐。":"接受 .asm 和 Logisim v2.0 raw。",EditSource,false,"edit");
    }
    static string WriteRequests(IEnumerable<Request> rows)=>string.Join("\n",rows.Select(q=>q.Reading?"R "+Hex(q.Address,3):q.Writing?"W "+Hex(q.Address,3)+" "+Hex(q.Data):"IDLE"));
    static Request[] ReadRequests(string text){
        var reqs=new List<Request>();
        foreach(var (n,line) in text.Replace("\r","").Split('\n').Index()){
            var args=line.Split('#')[0].Split([' ','\t',','],StringSplitOptions.RemoveEmptyEntries);
            if(args.Length==0)continue;
            try{
                string op=args[0].ToUpperInvariant();
                if(op=="IDLE"&&args.Length==1){reqs.Add(new(false,false,0,0));continue;}
                bool read=op=="R"||op=="读";
                if(!read&&op!="W"&&op!="写"||args.Length!=(read?2:3))throw new FormatException("格式为 R 地址 或 W 地址 值。");
                uint address=Asm.Number(args[1],0,4092);
                if(address%4!=0)throw new FormatException("请输入 4 的倍数，按字对齐。");
                reqs.Add(new(read,!read,address,read?0:Asm.Number(args[2],int.MinValue,uint.MaxValue)));
            }catch(FormatException error){throw new FormatException($"第 {n+1} 行 · "+error.Message);}
        }
        if(reqs.Count>4096||reqs.Count==0)throw new FormatException("请输入 1 到 4096 个请求。");
        return reqs.ToArray();
    }
    void EditSource(){
        bool cache=C.Isolated;
        var panel=Sheet(cache?"编辑访存队列":"编辑程序",cache?
            "输入 R 地址、W 地址 值 或 IDLE，每行一个。地址范围 0x000 至 0xFFC，按字对齐。支持 # 备注。":
            C.Extended?"主程序和 .kernel 各容纳 32 条指令。用 .wait 2 指定两拍等待，.irq 3, IP7 在第 3 次提交时触发中断。":"复位地址 0x3000。最多 32 个指令字，支持标签、寄存器别名和 # 注释。载入后同步复位两种 CPU。",812);
        var box=new TextBox{Text=cache?WriteRequests(C.Requests):program.Source,FontFamily=Fixed,FontSize=15.2,AcceptsReturn=true,AcceptsTab=true,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Height=Math.Clamp(ActualHeight-452,203,420),MaxLength=145000};
        panel.Children.Add(box);
        System.Windows.Automation.AutomationProperties.SetName(box,cache?"请求原文":"程序原文");
        var status=Para(" ",12.4,Dim);panel.Children.Add(status.Margin(0,7));
        void Result(string text,string color){status.Text=text;status.Foreground=B(color);}
        void Try(Action act){
            try{act();}catch(Exception e) when(e is FormatException or ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException){Result(e.Message,Red);}
        }
        void Validate(){
            Try(()=>{if(cache){var a=ReadRequests(box.Text);Result($"{a.Length} 次访问   /   读 {a.Count(q=>q.Reading)}   写 {a.Count(q=>q.Writing)}",Mint);}
            else{
                var image=CompileImage(box.Text);int other=image.Words.Count(x=>x!=0&&Asm.Type(x)==0);
                if(C.Extended){Result($"主程序 {image.MainCount} / 32    ·    处理程序 {image.HandlerCount} / 32    ·    等待 {image.WaitStates} 拍",Mint);return;}
                Result($"已汇编 {image.Lines.Length} / 32 字   ·   结束地址 {Hex(image.Lines[^1].Pc,4)}"+(other==0?"":"   ·   有 "+other+" 个非底版指令字"),other==0?Mint:Gold);
            }});
        }
        void Save(bool image){
            Try(()=>{
                string s=image?CompileImage(box.Text).LogisimImage:box.Text;
                var save=new SaveFileDialog{FileName=image?"program.hex":cache?"access.txt":"program.asm",Filter=image?"Logisim ROM|*.hex":cache?"请求队列|*.txt":"MIPS 汇编|*.asm"};
                if(save.ShowDialog(this)!=true)return;
                File.WriteAllText(save.FileName,s,utf);Result("已保存  "+save.FileName,Mint);
            });
        }
        void Open(){
            Try(()=>{
                var dlg=new OpenFileDialog{Filter=cache?"请求队列|*.txt;*.trace|所有文件|*.*":"汇编、ROM 镜像|*.asm;*.s;*.hex;*.txt;*.rom|所有文件|*.*"};
                if(dlg.ShowDialog(this)!=true)return;
                if(new FileInfo(dlg.FileName).Length>320000)throw new FormatException("输入文件超出槽位限制。");
                box.Text=File.ReadAllText(dlg.FileName,utf);Validate();
            });
        }
        void Submit(){
            Try(()=>{
                if(cache){C.SetRequests(ReadRequests(box.Text));CloseSheet();ChangeView(Area.Cache,2);}
                else{var image=CompileImage(box.Text);LoadProgram(image,"自编程序");CloseSheet();Notify("已装入两个 CPU  ·  "+image.Lines.Length+" 个指令字");}
            });
        }
        Validate();
        box.TextChanged+=(_,_)=>Validate();
        box.KeyDown+=(_,e)=>{if(e.Key==Key.Return&&(Keyboard.Modifiers&ModifierKeys.Control)!=0){e.Handled=true;Submit();}};
        var tools=GridOf([0,0,0,0,-1,0],[-1]);
        var open=Btn("打开",Open,"folder");var saveText=Btn("另存为",()=>Save(false),"save");
        var submit=Btn("载入并复位",Submit,"check","Ctrl+Enter",true);
        tools.Add(open);tools.Add(saveText.Margin(8),1);
        if(!cache){
            var rom=Btn("导出 ROM",()=>Save(true),"CPU");tools.Add(rom.Margin(8),2);
            // Use a separate, read-only control: previewing an assembled
            // listing must preserve comments, selection and edit history.
            var listing=new TextBox{FontFamily=Fixed,FontSize=15.2,AcceptsReturn=true,IsReadOnly=true,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                Height=box.Height,Visibility=Visibility.Collapsed};
            System.Windows.Automation.AutomationProperties.SetName(listing,"回编预览正文");
            panel.Children.Insert(1,listing);
            var switcher=new Grid();
            void Swap(bool preview){
                if(preview){
                    var parsed=CompileImage(box.Text);
                    listing.Text=Asm.Reassembly(parsed);
                    listing.Select(0,0);listing.ScrollToHome();
                    Result($"只读预览   /   {parsed.Lines.Length} 个指令字已逐字核对。分支数字为字偏移，# 后为目标说明。",Mint);
                }else Validate();
                box.Visibility=preview?Visibility.Collapsed:Visibility.Visible;
                listing.Visibility=preview?Visibility.Visible:Visibility.Collapsed;
                open.IsEnabled=saveText.IsEnabled=rom.IsEnabled=submit.IsEnabled=!preview;
                switcher.Children[0].Visibility=box.Visibility;
                switcher.Children[1].Visibility=listing.Visibility;
                (preview?listing:box).Focus();
            }
            switcher.Children.Add(Btn("回编预览",()=>Try(()=>Swap(true)),tip:"重新汇编并对照每个指令字。保留原文与当前时钟。"));
            var back=Btn("返回原文",()=>Swap(false));back.Visibility=Visibility.Collapsed;
            switcher.Children.Add(back);
            tools.Add(switcher.Margin(8),3);
            var copy=Btn("复制可回编列表",()=>Try(()=>{
                string text=Asm.Reassembly(CompileImage(box.Text));
                try{Clipboard.SetText(text);Result("已核对每条机器码并复制列表。原编辑内容和运行位置保持不变。",Mint);}
                catch(System.Runtime.InteropServices.COMException){Result("剪贴板忙，请稍后再复制。",Gold);}
            }),tip:"按当前编辑内容重新汇编并逐字核对。保留等待、中断和处理段，省略源码标签与原注释。");
            copy.HorizontalAlignment=HorizontalAlignment.Left;tools.Add(copy.Margin(8),4);
        }
        tools.Add(submit,5);
        panel.Children.Add(tools.Margin(0,12));
        if(C.Extended)panel.Children.Add(Para("系统扩展   add  addi  sub  mfc0  mtc0  eret  syscall  break  tlbp  tlbr  tlbwi  tlbwr\n导出 .asm 保留中断、等待和程序长度。raw 只保存 64 个指令字，重新加载时包含补齐的空指令。",12.2,Gold).Margin(0,10));
        if(!cache)panel.Children.Add(Para("指令   "+string.Join("  ",Asm.Opcodes.Skip(1))+"\n另支持 nop、move、单条 li、.word 以及 v2.0 raw 镜像。分支无延迟槽。beq / bne 的数字表示从 PC+4 起算的字偏移。",12.2,Dim).Margin(0,13));
        box.Loaded+=(_,_)=>box.Focus();
    }
    void Settings(){
        var p=Sheet("实验设置","运行模式分别保留时钟进度。两条存储路径共用程序，分别保存寄存器和内存状态。",630,pause:false);
        SectionLabel(p,"界面外观");
        var theme=Row();
        void UpdateTone(){
            theme.Children.Clear();
            foreach(bool white in new[]{true,false})
                theme.Children.Add(Choice(white?"浅色 · 图纸":"深色 · 石墨",LightMode==white,()=>{FlipTheme(white);UpdateTone();}).Margin(0,0,7));
            theme.Children.Add(Txt("Ctrl + Shift + T",12,Dim,false,true).Margin(10));
        }
        UpdateTone();p.Children.Add(theme.Margin(0,8,0,10));
        SheetLink(p,extendedProfile?"系统核  ·  CP0 + MMU":"基础核  ·  课程电路","切换核型，查看两者的实现范围。",Profiles);
        SectionLabel(p,"基础核的数据存储路径");
        void SelectPath(MemoryPath x){
            CloseSheet();if(extendedProfile){path=x;SetProfile(false);return;}
            if(path==x)return;path=x;
            if(!C.Isolated)Switch(C.Mode,true);else Notify("下次进入 CPU 时使用选中的存储路径");
        }
        SheetLink(p,"联机   ·   Cache + 4 KiB 主存","完整的地址线送到课上四路组相联 Cache。写直达、写分配。命中和缺失都按底版在一拍内处理。",()=>SelectPath(MemoryPath.Linked),!extendedProfile&&path==MemoryPath.Linked);
        SheetLink(p,"原电路   ·   128 B DM","使用 CPU 底版的 32 字数据存储器。Cache 保留在模型中，但不发出读写请求。",()=>SelectPath(MemoryPath.Original),!extendedProfile&&path==MemoryPath.Original);
        SectionLabel(p,"显示");
        SheetLink(p,"Logisim 原始配色","直接显示原电路白底配色，可在电路层临时切换。",()=>{originalColors=!originalColors;CloseSheet();SetToolbar();Sync();},originalColors);
        SheetLink(p,"逐拍播放","启用后每一步提交一个完整的时钟。关闭后每次更换一个观察位置。",()=>{playClock=!playClock;CloseSheet();RefreshPlayer();},playClock);
        SheetLink(p,"指令与 MIPS32 对照","底版的 13 条指令、系统核新增的 12 条指令及其语义差异。",IsaProfile);
        SectionLabel(p,"电路位置");
        p.Children.Add(Para((C.Isolated?"":F.Cpu.SheetFile().Original+"\n")+F.Cache.File.Original+"\n"+App.ModelFolder,12.5,Dim).Margin(0,7));
    }
    void ReferenceHelp(){
        var p=Sheet("操作手册","拖动主板旋转，滚轮缩放。悬停标牌看参数，点 CPU 或 Cache 展开四层。",696);
        SheetLink(p,"新手教程    F1","在当前窗口跟着亮框练习，或按操作名和快捷键查用法。",Help);
        DocLine(p,"认识按钮    ?","点亮按钮后，点一下只看用途，不会执行操作。用 ← → 逐项看，Tab 换组，Esc 退出并回到原处。",Mint);
        SectionLabel(p,"从主板读懂一拍");
        DocLine(p,"从哪里看起","左栏高亮执行位置。底部显示当前指令、观察点和已提交数。时钟来源旁显示这一步读到了什么、要写入哪里，或为什么停顿。",Mint);
        DocLine(p,"单周期","基础核正常执行时，每拍完成一条指令。点 IF、ID、EX、MEM、WB 只换观察点。试着从 IF 点到 WB，再按 F10，看 CLK 和提交数何时改变。");
        DocLine(p,"五级流水线","同一拍的不同级可以处理不同指令。启动、停顿或冲刷时不保证每拍提交。系统核还会遇到总线等待和异常。按 F12 走到下一次有效提交。");
        DocLine(p,"Cache 与主存","联机时，4 组 × 4 路，每块 16 B，按 LRU 替换。主存 4 KiB，每字 32 位。切到原图 DM 时用 128 B 数据存储器，旁路 Cache。");
        DocLine(p,"写回练习","Q 是寄存器这一位的输出。「写两次 32」会载入练习，复位两种基础核。只看当前程序用 Ctrl+L。");
        SectionLabel(p,"从一条指令开始");
        SheetLink(p,"Ctrl + K   课程实验","按知识点、讲次或页码检索。在输入框填 05-2/89 查看分支停顿，再进入对应电路。",()=>CourseDialog());
        DocLine(p,"H  时钟来源","教学门级、分片网表或整片网表。系统核连接 Cache 时可选择整片，由实际放置的逻辑计算每一拍。",Mint);
        DocLine(p,"Ctrl M  模块分布","按功能着色真实放置实例。选模块后点跨组信号，沿端口找到驱动和接收位置。",Mint);
        DocLine(p,"U  三维版图","在四窗切换平面与立体。滚轮以指针为中心缩放，拖动旋转，Shift 拖动平移。Ctrl + F 按 T 管号、P 焊盘、实例或 μm 坐标定位。",Mint);
        DocLine(p,"L / C / M","三维中选制造层、切剖面或测距。Shift + 滚轮移动剖面。测距时按 Shift 点击可吸附角点，读数使用原始物理坐标。",Mint);
        DocLine(p,"Ctrl X  单管调试","开路或固定导通后，选逐位追踪，沿实际网和采样边沿查看变化。方括号逐处切换，Esc 回表格。未知位以 X 表示。",Mint);
        DocLine(p,"Ctrl B  断点","四窗与版图中切换当前管栅极断点。单管调试还可选择源、漏、体端和开关条件。",Mint);
        SectionLabel(p,"同步观察");
        DocLine(p,"第 1 层","开盖后可拖动旋转，Shift 拖动平移。选择键合特写查看金线，翻至底面双击触点可进入 GDS 开口。Ctrl + F 可按触点或信号名查找。",Mint);
        DocLine(p,"F2  时钟采样","逐只检查触发器在本地时钟到达时读到的 D。可载入主存反例，比较改变外部输入时刻的后果。",Mint);
        DocLine(p,"Ctrl F2  时钟树","在整块裸片上选择接收端，分段查看传播延迟、两极性及每个缓冲器之间的真实导线。",Mint);
        DocLine(p,"F3  局部电压","用 F9 取得单个边沿，选择逻辑门或触发器，现场重算本单元和输出线的电压。可更换工艺条件并导出原始结果。",Mint);
        DocLine(p,"Shift F4  中断返回","对照 EXL 解除前后的 EPC，复演 IP7 的 4 种时序。单周期核可放大到改线对应的栅极和真实通孔。",Mint);
        DocLine(p,"F4  器件复演","选择一只 MOS，查看哪些程序或独立端口实验让它导通或截止。可独立复演，也可载入原程序跳到对应时钟。",Mint);
        DocLine(p,"F6  数字示波器","在四层联动或版图选择器件，观察驱动端、接收端和开关解。可跳到对应事件，另存 VCD 或逐组 CSV。",Mint);
        DocLine(p,"Shift F7  金属跳线","对照刻蚀阶段的天线效应检查。核查多负载线网中的具体引脚，从跳线处返回整片定位通孔或晶体管。",Mint);
        DocLine(p,"Ctrl F7  形式验证","选择一项性质，查看模型前提、断言和求解日志。具体实例可拆成位串，便于检查课程版的地址、写回和替换选择。",Mint);
        DocLine(p,"F7  芯片档案","按 GDS 预览查找设计。查看九组静态时序裕量和验证范围，核对原始网表或进入显微镜。",Mint);
        DocLine(p,"Ctrl + J","在独立窗口观察同址写读、写回、反馈和互补管。用双核对照比较前递与实际提交。");
        DocLine(p,"Ctrl + 6 / 7 / 8","在四层视图选观赏、教学或调试。Ctrl+9 调整辅助栏、镜头和选点。选中寄存器位后点「追一位」，Ctrl+G 查看同栅互补管。");
        DocLine(p,"F8  双核对照","Ctrl + F8 对照当前程序，不改变当前时钟。选择某条提交后，点单周期、流水线或写回时钟，调试同一条指令。再按 F8 返回。",Mint);
        DocLine(p,"单周期","同一条指令的五个观察点共用一个时钟。切换位置只移动观察焦点，下一拍才提交。",Mint);
        DocLine(p,"流水线","采用 05-2 第 95 页的 ID 比较。按 T 锁定一次取指。正确转移时只冲刷 IF，加载后立即使用的停顿取决于数据在哪一级被消费。",Ice);
        DocLine(p,"上升沿","前五个观察点取沿前稳定值。第六个位置显示触发器在上升沿的采样结果，全机 Q 在下一步同时更新。",Gold);
        DocLine(p,"路径与电平","彩色路径代表本拍的数据依赖，包括值为 0 的输入。端口蓝点为 0，绿点为 1，金点为总线。导通与逻辑 1 是两个不同概念。",Lilac);
        DocLine(p,"Cache","CPU 发出访存请求时参与联机仿真。想单独观察 LRU，切到独立 Cache 后逐拍驱动请求。");
        DocLine(p,"拓扑","L1 优先展示已核对开口和载板连通性的定制封装，键合曲线为设计值。主板与 L2 分区是教学示意。展开图虚线表示同一实例在不同层的位置。L3 取自 Logisim 和实际门级连接，L4 从 SKY130 的 GDSII 读取几何。两种 CPU 各有独立版图。");
        DocLine(p,"看清写入与等待","实验库 → 写请求何时生效？直接停在关键拍。点第二层的依据查看原始请求、有效信号和最近一次上升沿。");
        DocLine(p,"分支回编","Ctrl+E → 回编预览。beq 和 bne 的数字操作数按有符号字偏移解释，目标地址另列。");
        DocLine(p,"锁定与浏览","底栏分别标出实际器件和浏览中的指令。点开器件栏可查看选中那一拍、当前依赖和 GDS 版本。");
        DocLine(p,"原图追踪","按 Ctrl+L 直接打开第三层主视图。指向模块向上滚动或双击，逐层进入子电路、位和真实单元。按 Esc 返回，点全图只重置镜头。");
        DocLine(p,"逐位跟线","点导线，再点右侧二进制格。上游查驱动，下游查去向。点击驱动此位进入门，点对照看真实版图。黄色表示选中，紫色表示写入，空心圆表示电平改变。");
        DocLine(p,"写到哪","从实验库打开「原图追踪」或选一根线的某一位，点「写到哪」。按当拍选通的数据端找到可写入的寄存器，紫色描边表示当前选择的一条路径。");
        DocLine(p,"四窗联动","按 Q 同看焊盘、功能、逻辑和版图。CPU 数据通路自动适配窗口。点选模块后按 Ctrl+L，可在 Logisim 原图中放大查看。点「传播」后用 [ ] 逐组回放。点「时差」可找一段驱动端与接收脚电平不同的互连，点「到达」定位接收脚翻转。");
        DocLine(p,"执行精度","按 H 选择教学门级或让布线网表独立驱动时钟。后者从真实端口复位、逐位装载、按历史引脚重放，与教学模型逐拍核对。按 J 预演仍使用独立教学副本。");
        DocLine(p,"布线与负载","在 L4 按 B 沿两只管之间的掩模逐段查看。按 E 查接收端的 SPEF 电阻电容、邻线、延时一阶矩。部分接收端另有 ngspice 归一化波形。");
        DocLine(p,"逐条追踪","按 J 查看同一次取指经过的观察点，含暂停、冲刷和异常。点一位信号可查看逻辑门或同一拍的真实版图。已记录和预演分别标出。");
        DocLine(p,"探针外框","支持的版图按 K 切到带裸焊盘的 GDS。搜索 P 编号或点击开口，沿金属找到核心端子。开口图层标出 76/20。真实外框无静电保护，仿真时序只适用于核心。");
        DocLine(p,"片内瞬态","在 CPU 版图按 Y，对照实际片内加法器的 ngspice 波形和 SDF 事件。可以隔离输入短脉冲，再跳回所选晶体管。");
        DocLine(p,"提取记录","在 L4 选择晶体管后按 M，查看 Magic 实例、GDS 栅区和 SPICE 原文。可以反查同一组并联器件。");
        DocLine(p,"开关实验","在 L4 选中标准单元后按 V。点选实际 MOS 的栅、源、漏或体端，隔离测试单管开路和强制导通。");
        DocLine(p,"单网反相","单层版图中选中一条信号按 X。在稳态副本中反转电平，检查触发器、输出端子和被挡住的差异。仅重算当拍组合逻辑。");
        DocLine(p,"工艺剖面","单层版图中选中器件后按 Z，查看 GDS 裁片立体结构。左键拖动旋转，右键平移，滚轮缩放。切至 X–Z 或 Y–Z 后按住 Shift 滚动，每步移动 1 nm。");
        DocLine(p,"物理管号","T1 起按当前版图的放置顺序编号。制造层中点击多晶硅与扩散交叠处，查看器件与所属标准单元。按 Ctrl 点击可优先选中上方互连。");
        DocLine(p,"教学编号","M 是底版理想开关模型的器件。U 是从 1 开始的逻辑序号。六位补零的 U 实例名由综合导出器从 0 编号，按片内索引对应。");
        DocLine(p,"三个高亮","依赖显示计算使用的门和线路。翻转比较布线后求得的两个数字状态。导通由各自栅电平判定，不表示电流大小。");
        DocLine(p,"局部传播","在 L4 按 D，切换 δ 等门延时或 SDF 九角估算。δ 按门级计步，不可换算为纳秒。按 G 切换独立版图。");
        SheetLink(p,"课程核与 MIPS32 对照","逐项查看基础指令、系统指令、底版接线和特权扩展。",IsaProfile);
        SectionLabel(p,"快捷键");
        foreach(var (key,text) in new[]{("空格  /  F5","播放或暂停"),("←  /  →","按右下角所选步长后退或前进。逐步才会依次经过各观察点。"),("Ctrl + ←  /  →","退回上一个时钟或前进一拍"),("T  /  双击流水级","按取指拍追踪同一条动态指令，提交或冲刷后暂停"),("1   2   3   4","进入相应切片"),("Esc  /  Home","返回上一级或让图面适应窗口"),("Ctrl + E  /  F","编辑输入或查找电路与器件"),("Ctrl + Shift + B","显示或隐藏指令栏"),("Ctrl + R","复位当前模式"),("F9  /  Shift + F9","单时钟边沿前进或回退"),("F10  /  F12","前进一拍或前进到下一次有效提交"),("F11","进入或退出沉浸模式，恢复原来的窗口和相机"),("Ctrl + 1 至 5","切换总览、主视图、双层对照、沉浸或三维展开。对照模式可点标题换层。"),("R  /  L","旋转图面或打开制造层。三维中直接拖动旋转。"),("[  /  ]","后退或前进一个传播事件"),("双击","进入子电路、逻辑门、放置单元或沟道")})DocLine(p,key,text);
        SectionLabel(p,"基础核程序范围");
        p.Children.Add(Para("机器指令取自所选单周期底版。PC 从 0x3000 开始，按字对齐，未实现异常和延迟槽。外部控制器在最后一条有效指令离开时停止。时序图可以回退，回退后再次执行会重算后面的拍。",12.8,Sub).Margin(0,7));
    }
    void IsaProfile(){
        using var file=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(App.Evidence,"isa.json")));
        var root=file.RootElement;
        var panel=Sheet("课程核与 MIPS32 对照",root.GetProperty("reference").GetString()!,799,755);
        void Profile(JsonElement info,bool system){
            string name=system?"系统扩展":"原始底版";
            SectionLabel(panel,name+"   /   操作码及功能码均为十六进制");
            foreach(var item in info.GetProperty("instructions").EnumerateArray())
                DocLine(panel,item.GetProperty("name").GetString()!,item.GetProperty("code").GetString()+"     "+item.GetProperty("behavior").GetString(),Ice);
            SectionLabel(panel,name+"的输入约定");
            foreach(var note in info.GetProperty("notes").EnumerateArray())panel.Children.Add(Para(note.GetString()!,12.5,Sub).Margin(0,6));
            SectionLabel(panel,name+"与规范的差异");
            foreach(var item in info.GetProperty("differences").EnumerateArray()){
                DocLine(panel,item.GetProperty("topic").GetString()!,item.GetProperty("course").GetString()!,Mint);
                DocLine(panel,"对照",item.GetProperty("standard").GetString()!,Dim);
                panel.Children.Add(Rule().Margin(0,10));
            }
            panel.Children.Add(Para(info.GetProperty("reference").GetString()!,12,Sub).Margin(0,10,0,0));
            panel.Children.Add(Para(info.GetProperty("url").GetString()!,11.5,Dim).Margin(0,5,0,13));
        }
        var extension=root.GetProperty("system");
        panel.Children.Add(Para("基础核支持 13 条机器指令。系统核保留基础指令，并增加 12 条算术、异常与系统指令。下方先显示当前版本。",13,Bright).Margin(0,6));
        if(C.Extended)Profile(extension,true);
        Profile(root,false);
        if(!C.Extended)Profile(extension,true);
    }
    void InspectInstruction(int line){
        var listing=program.Lines[line];
        uint w=listing.Word;int kind=Asm.CorePath(w,C.Extended);
        var p=Sheet(Hex(listing.Pc,4)+"   /   "+listing.Text,OpInfo(w),618);
        var diagram=new Sketch{Height=86};
        diagram.Draw=i=>{
            var fields=C.Extended&&w>>26==16?new[]{("op",6),("rs",5),("rt",5),("rd",5),("co",11)}:kind is 10 or 11?new[]{("op",6),("target",26)}:kind is 1 or 2 or 12 or 13||w==0?new[]{("op",6),("rs",5),("rt",5),("rd",5),("sa",5),("funct",6)}:new[]{("op",6),("rs",5),("rt",5),("imm",16)};
            int pos=32;double x=0;
            for(int k=0;k<fields.Length;k++){
                var f=fields[k];var tint=StageColors[k%5];
                pos-=f.Item2;double dx=i.W*f.Item2/32;
                i.Rect(x+1,8,dx-3,65,Alpha(tint,.118),6,Alpha(tint,.58));
                i.T(f.Item1,x+dx*.5,17,12.5,tint,true,1,0,.5);
                i.T(Asm.Bits(w>>pos&((1u<<f.Item2)-1),f.Item2),x+dx*.5,41,12.8,Bright,true,1,dx-4,.5);
                x+=dx;
            }
        };
        p.Children.Add(diagram);
        DocLine(p,"指令字",Hex(w));
        if(C.Extended&&line>=program.MainCount)DocLine(p,"向量偏移","K+"+Hex((uint)((line-program.MainCount)*4),2)+"。三个异常入口共享同一段存储，断点匹配同一字。",Gold);
        if(C.Extended&&w>>26==16&&((w>>21)&31) is 0 or 4)DocLine(p,"CP0 选择",Asm.CpNames.GetValueOrDefault((int)((w>>11)&31),"未实现")+"   ↔   "+Asm.R((int)((w>>16)&31)),Mint);
        if(!string.IsNullOrWhiteSpace(listing.Comment))DocLine(p,"程序注释",listing.Comment);
        foreach(var (name,n) in new[]{("rs",(int)(w>>21&31)),("rt",(int)(w>>16&31)),("rd",(int)(w>>11&31))}){
            if(kind is 0 or 10 or 11||name=="rd"&&kind is not(1 or 2 or 13)||name=="rt"&&kind is 12 or 13||name=="rs"&&kind==5)continue;
            DocLine(p,name+"   "+Asm.R(n),Hex(F.Gpr(n))+"      "+unchecked((int)F.Gpr(n)),Ice);
        }
        if(kind is >=3 and <=9)DocLine(p,"立即数",Hex(w&65535,4)+"   ·   "+(kind is 4 or 5?"无符号 "+(w&65535):"有符号 "+(short)w));
        if(kind is 8 or 9){
            bool shared=C.Extended&&line>=program.MainCount;
            DocLine(p,"目标 · 字偏移",Asm.BranchNote(listing.Pc,w,shared),Mint);
            if(shared)foreach(var a in C.Slots.Where(t=>t.Valid&&t.InProgram&&BreakAddress(t.Pc)==listing.Pc).Select(t=>t.Pc).Distinct())
                DocLine(p,"实际入口",Asm.BranchNote(a,w),Ice);
        }
        DocLine(p,"读数时刻","当前时钟的寄存器堆原值，流水线可能从后续级转发更新的值。",Dim);
        SheetLink(p,stops.Contains(listing.Pc)?"移除取指断点":"设置取指断点","自动播放取到这条指令时暂停。",()=>{if(!stops.Add(listing.Pc))stops.Remove(listing.Pc);CloseSheet();Sync();});
        SheetLink(p,"定位 ROM 选择电路","在原图里查看取指路径。",()=>{CloseSheet();Enter(F.Cpu.Child("IM"),F.Rom!.Part);});
        var slots=InstructionOccurrences(listing.Pc);
        if(slots.Length>1)SectionLabel(p,"同一地址的多次取指   /   选择要跟随的那一次");
        foreach(var s in slots){
            int idx=s.Stage,id=s.Token;
            string title=C.Piped?$"追踪  {Computer.Stages[idx]}   #{id}    {s.Address}   {s.Op}":"查看本条数据通路";
            if(C.Piped&&id==tracked)title="取消追踪    "+title[4..];
            SheetLink(p,title,C.Piped?"按取指编号跟随。停顿时保持编号，提交或冲刷时暂停。":"打开当前指令的功能分区。",()=>{
                if(C.Slots[idx].Token!=id){Notify("时钟已变，请重新选择动态指令");return;}
                CloseSheet();
                if(!quadOpen||area!=Area.Cpu)ChangeView(Area.Cpu,2);
                if(C.Piped)Track(idx);else FocusStage(idx);
            },idx==focusStage);
        }
    }
}

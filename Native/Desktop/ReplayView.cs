using ChipLab.Silicon;
using System.Windows.Automation;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // F8 aligns by architectural retirement. Instruction tokens are deliberately
    // local to one CPU; compare across CPUs with (ordinal, PC, code, GPRs).
    ReplayFixture[]? replayDeck;
    int replayId=58,replayAt=9;
    string replayGroup="";
    int replayPage;
    ReplayFixture[] Replays=>replayDeck??=ReplayFixture.Read(App.Evidence);
    ReplayTrace[]? replayPair;
    int replayScored=-1;
    int previewFaults;
    Computer ReplayMachine(int index){
        var mode=index==0?Mode.Single:Mode.Pipeline;
        var key=(mode,MemoryPath.Linked,true);
        if(!machines.TryGetValue(key,out var c))
            machines[key]=c=Computer.Create(App.ModelFolder,mode,extendedProfile?program:alternateProgram,MemoryPath.Linked,true);
        return c;
    }
    void ReplayList(string group="",int start=0){
        var deck=Replays;
        replayGroup=group;
        var filtered=deck.Where(x=>group==""||x.Family==group).ToArray();
        int page=Math.Clamp(start,0,(filtered.Length-1)/6);replayPage=page;
        var p=Sheet("对照程序库    /    "+deck.Length+" 个实验","预览以独立副本计算。打开时钟位置时，同一份程序和输入计划会装入两个系统核。",868,800);
        var categories=new WrapPanel();
        foreach(string id in new[]{"","course","bypass","loop","thrash","link","trap","dtlb","replace","irq"}){
            string caption=id switch{""=>"全部","course"=>"基础与系统","bypass"=>"旁路","loop"=>"冲刷","thrash"=>"Cache","link"=>"调用","trap"=>"异常","dtlb"=>"页权限","replace"=>"TLB 替换",_=>"中断"};
            categories.Children.Add(Choice(caption,id==group,()=>ReplayList(id)).Margin(0,0,4,5));
        }
        p.Children.Add(categories);
        var controls=GridOf([0,-1,0,0,0],[0]);
        controls.Add(Btn("跳到编号",()=>Prompt("按编号定位实验","输入 0 至 "+(deck.Length-1)+"。第 58 号可以重放 DTLB 替换问题。",Math.Max(0,replayId).ToString(),"预览",
            v=>ReplayOpen((int)Asm.Number(v,0,deck.Length-1))),"search",flat:true));
        controls.Add(Txt($"{page*6+1}–{Math.Min(page*6+6,filtered.Length)}  /  {filtered.Length}",12.8,Sub,false,true).Margin(8,0,13),2);
        controls.Add(Btn("上一页",()=>ReplayList(group,page-1),flat:true),3).IsEnabled=page>0;
        controls.Add(Btn("下一页",()=>ReplayList(group,page+1),flat:true),4).IsEnabled=(page+1)*6<filtered.Length;
        p.Children.Add(controls.Margin(0,6,0,0));
        foreach(var r in filtered.Skip(page*6).Take(6)){
            var suffix=r.Id==58?"    ·    第二次写入第 1 组":"";
            SheetLink(p,$"{r.Id:D3}      {r.Caption}    /    {r.Commits.Length} 条提交"+suffix,
                $"单周期 {r.Clocks[0]} 拍    ·    五级 {r.Clocks[1]} 拍    ·    访存 {r.Requests.Length} 次    ·    异常及中断 {r.Faults.Length} 次    ·    等待 {r.Wait} 拍",
                ()=>ReplayOpen(r.Id),r.Id==replayId);
        }
    }
    void ReplayOpen(int id,bool force=false){
        int selected=id==58?9:Replays[id].Family=="replace"?15:0;
        ReplayPanel(id,selected,force);
    }
    void ReplayDialog(){
        var r=ReadTrial(replayId);
        if(replayId<0&&own!=null){
            if(own.Disagreement!=null||r.Commits.Length==0||r.Commits.Length!=own.Results[1].Commits.Length||r.Faults.Length!=own.Results[1].Faults.Length){CompareReport();return;}
            if(!SameTrial(replayId,C)){CompareCurrent(C.Isolated?own.Spec:null);return;}
        }
        int selected=SameTrial(replayId,C)?Math.Min(C.Retired,r.Commits.Length-1):replayAt;
        if(SameTrial(replayId,C)&&replayPair is {} pair){
            var track=pair[C.Piped?1:0];
            int n=Array.FindIndex(track.Commits,x=>x.Issue.Cycle==C.Cycle);
            if(n>=0)selected=n;
        }
        ReplayPanel(replayId,selected);
    }
    static string Presentation(CommitSpot spot){
        uint word=spot.Issue.Word;
        if(word==0x42000006||word==0x42000002)return "槽 "+spot.Issue.Target;
        if(spot.WriteReg>0)return Asm.R(spot.WriteReg)+" ← "+Asm.Hex(spot.WriteData);
        if(word>>26==43)return "写 "+Asm.Hex(spot.Issue.Address,3);
        return "—";
    }
    void ReplayPanel(int id,int selected,bool force=false){
        Stop();
        var r=ReadTrial(id);int count=r.Commits.Length;
        var trial=id<0?own:null;
        bool extended=trial?.Spec.SystemCore??true;
        bool linked=trial?.Spec.Linked??true;
        if(trial!=null&&force){RunOwn(trial.Spec,trial.ModeUsed,selected);return;}
        if(trial!=null){replayPair=trial.Traces;replayScored=-1;}
        if(force||replayScored!=id||replayPair==null){
            Mouse.OverrideCursor=Cursors.Wait;
            try{
                var next=new[]{r.Check(ReplayMachine(0)),r.Check(ReplayMachine(1))};
                replayPair=next;replayScored=id;
            }catch(InvalidDataException e){
                previewFaults++;
                if(App.Testing)throw;
                var fail=Sheet("对照未通过",e.Message,640);
                SheetLink(fail,"返回用例库","保留原来的仿真状态。",()=>ReplayList(replayGroup,replayPage));return;
            }finally{Mouse.OverrideCursor=null;}
        }
        var pair=replayPair;
        replayId=id;replayAt=selected=Math.Clamp(selected,0,count-1);
        var sample=r.Commits[selected];var issue=pair[0].Commits[selected].Issue;
        bool table=sample[1] is 0x42000002 or 0x42000006 or 0x42000008;
        bool access=sample[1]>>26 is 35 or 43;
        var p=Sheet(trial!=null?"双核对照    /    "+trial.Spec.Title:$"双核对照    /    {id:D3}    {r.Caption}","",1000,857);
        var choices=GridOf([0,0,-1,0],[0]);
        choices.Add(Btn("换实验",()=>ReplayList(replayGroup,replayPage),"book",flat:true));
        choices.Add(Btn("重新计算",()=>ReplayPanel(id,selected,true),tip:"从输入机器码重新驱动两个系统核副本",flat:true),1);
        var tools=new WrapPanel();
        if(!C.Isolated)tools.Children.Add(Btn("对照我的程序",()=>CompareCurrent(),tip:"Ctrl + F8",flat:true));
        if(trial!=null)tools.Children.Add(Btn("核对与导出",CompareReport,flat:true));
        choices.Add(tools,2);
        choices.Add(Badge(trial is {Complete:false}?"共同提交前缀":"逐次提交一致    ·    32 个寄存器",trial is {Complete:false}?Gold:Mint,Teal),3);
        p.Children.Add(choices);
        string note=trial==null?r.Note:trial.Spec.Profile+"    /    "+trial.Label+"    ·    "+(trial.Complete?"与独立解释器一致，已核对 "+r.FinalRAM.Length.ToString("N0")+" 个存储字。":trial.Boundary);
        p.Children.Add(Para(note,13,trial is {Complete:false}?Gold:Sub).Margin(0,8,0,9));
        var summary=GridOf([-1,-1,-1],[0]);
        void Metric(int j,string name,string value,string text,string color){
            var body=new StackPanel();
            body.Children.Add(Txt(name,12.2,color,true));
            body.Children.Add(Txt(value,20,Bright,true,true).Margin(0,3));
            body.Children.Add(Txt(text,12.2,Sub));
            summary.Add(Box(body,"#0D151F",Line,6,new(12,8,10,9)).Margin(j==0?0:4,0,j==2?0:4),j);
        }
        Metric(0,"单周期    /    SC",$"{r.Clocks[0]} CLK",$"总线等待 {pair[0].Held} 拍",Ice);
        Metric(1,"五级流水线    /    PIPE",$"{r.Clocks[1]} CLK",$"总线等待 {pair[1].Held} 拍    ·    其他停顿 {pair[1].Stalls} 拍",Lilac);
        Metric(2,"指令提交    /    RETIRE",$"{count} 条",$"访存 {r.Requests.Length} 次    ·    异常与中断 {r.Faults.Length} 次",Mint);
        p.Children.Add(summary);
        var diagram=new Sketch{Height=119};
        diagram.Draw=i=>ReplayTimeline(i,pair,r,selected);
        p.Children.Add(diagram.Margin(0,11,0,0));
        var pager=GridOf([-1,0,0,0],[0]);
        pager.Add(Txt($"提交 {selected+1:D2} / {count:D2}     {Hex(sample[0],4)}    {Asm.Disassemble(sample[1],sample[0],extended)}",14.1,Bright,true,true));
        pager.Add(Btn("上一条",()=>ReplayPanel(id,selected-1),flat:true),1).IsEnabled=selected>0;
        pager.Add(Btn("下一条",()=>ReplayPanel(id,selected+1),flat:true),2).IsEnabled=selected+1<count;
        pager.Add(Btn("定位",()=>Prompt("定位提交序号",$"请输入 1 至 {count}，被冲刷或引发异常的指令不计入提交。",(selected+1).ToString(),"查找",
            v=>ReplayPanel(id,(int)Asm.Number(v,1,count)-1)),flat:true),3);
        p.Children.Add(pager.Margin(0,11,0,3));
        string desc;
        if(table){
            uint target=issue.Target;
            desc=$"EntryHi {Hex(issue.EntryHi)}     VPN {Hex(issue.EntryHi>>8,2)}     第 {issue.Group} 组     "+
                (issue.Word==0x42000008?(issue.Translated?"查找命中":"查找未命中"):$"写入第 {target>>2} 路   /   槽 {target}");
        }else if(access&&!linked)desc=$"有效地址 {Hex(issue.Va)}    →    DM {Hex(issue.Address,2)}    ·    字号 {issue.Address>>2}";
        else if(access)desc=$"VA {Hex(issue.Va)}    →    PA {Hex(issue.Address,3)}      Cache {(issue.Hit?"命中":"缺失")}    ·    组 {(issue.Address>>4)&3} / 字 {(issue.Address>>2)&3}";
        else{
            var delta=Enumerable.Range(1,31).Where(j=>sample[2+j]!=(selected==0?0:r.Commits[selected-1][j+2])).ToArray();
            desc=delta.Length==0?"通用寄存器的值保持不变。":
                string.Join("   ",delta.Select(j=>$"{Asm.R(j)}    {Hex(selected==0?0:r.Commits[selected-1][j+2])}    →    {Hex(sample[j+2])}"));
        }
        p.Children.Add(Txt(desc,13,Gold,true,true).Margin(1,0,0,6));
        var targetButtons=new WrapPanel();
        for(int m=0;m<2;m++){
            int core=m;var at=pair[core].Commits[selected];
            string tag=m==0?"单周期":"流水线 MEM";
            targetButtons.Children.Add(Btn($"{tag} C{at.Issue.Cycle:D2}",()=>ReplayJump(core,at.Issue.Cycle,true,table,access),
                "time","停在本次操作被接受的沿前状态",accent:m==0).Margin(0,2,7,2));
            if(m==1)targetButtons.Children.Add(Btn($"提交 WB C{at.Cycle:D2}",()=>ReplayJump(core,at.Cycle,false,false,false),
                tip:"查看这条指令的提交沿").Margin(0,2,7,2));
        }
        if(table)targetButtons.Children.Add(Btn("四窗看组选择",()=>ReplayJump(1,pair[1].Commits[selected].Issue.Cycle,true,true,false,true),
            tip:"定位 EntryHi 和 VA 的选择器，展开到真实器件和布线").Margin(0,2,7,2));
        if(access&&linked)targetButtons.Children.Add(Btn("四窗看 Cache",()=>ReplayJump(1,pair[1].Commits[selected].Issue.Cycle,true,false,true,true)).Margin(0,2,7,2));
        p.Children.Add(targetButtons);
        if(trial!=null&&!table&&(!access||!linked))targetButtons.Children.Add(Btn("四窗看 CPU",()=>ReplayJump(1,pair[1].Commits[selected].Issue.Cycle,true,false,false,true)).Margin(0,2,7,2));
        bool ready=trial==null&&r.Matches(ReplayMachine(0))&&r.Matches(ReplayMachine(1));
        p.Children.Add(Para(trial!=null?"选择时钟查看本次执行。程序、存储模式或外部输入不同，会先提示载入。":ready?"两个核已经装载本组输入，定位仅移动所选核的时钟。":"点击时钟将为两个系统核载入程序、复位并应用外部输入。预览使用数字门级副本。",12,Dim).Margin(0,6,0,6));
        int first=Math.Clamp(selected-2,0,Math.Max(0,count-5));
        bool compact=ActualWidth<875;
        double[] widths=compact?[41,93,-1,70,68]:[51,100,-1,157,87,87];
        int sci=widths.Length-2,pi=widths.Length-1;
        var header=GridOf(widths,[0]);
        header.Add(Txt("序号",12,Dim,true));header.Add(Txt("PC",12,Dim,true),1);header.Add(Txt("指令",12,Dim,true),2);
        if(!compact)header.Add(Txt("操作 / 写回",12,Dim,true),3);
        header.Add(Txt("单周期",12,Ice,true),sci);header.Add(Txt("五级提交",12,Lilac,true),pi);
        p.Children.Add(header.Margin(10,6,10,5));
        for(int n=first;n<Math.Min(first+5,count);n++){
            int row=n;bool lit=row==selected;var rec=r.Commits[row];
            var content=GridOf(widths,[0]);
            content.Add(Txt($"{row+1:D2}",12.5,lit?Mint:Dim,true,true));
            content.Add(Txt(Hex(rec[0],4),12.5,Sub,false,true),1);
            var text=Asm.Disassemble(rec[1],rec[0],extended);
            content.Add(Txt(text,12.9,lit?Mint:Bright,lit,true),2);
            if(!compact)content.Add(Txt(Presentation(pair[0].Commits[row]),12.3,Sub,false,true),3);
            for(int ncore=0;ncore<2;ncore++)content.Add(Txt("C"+pair[ncore].Commits[row].Cycle.ToString("D2"),12.7,ncore==0?Ice:Lilac,true,true),sci+ncore);
            var pick=new Button{Content=content,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new(9,6,9,6),
                Margin=new(0,1,0,1),Background=B(lit?Teal:Bg),BorderBrush=B(lit?Mint:Line)};
            AutomationProperties.SetName(pick,$"选择第 {row+1} 条提交 {text}");
            pick.Click+=(_,_)=>ReplayPanel(id,row);
            p.Children.Add(pick);
        }
        if(r.Faults.Length>0){
            SectionLabel(p,"异常与中断    /    进入处理程序的时钟沿");
            int local=pair[0].Faults.TakeWhile(c=>c<pair[0].Commits[selected].Cycle).Count();
            int anchor=Math.Clamp(local-3,0,Math.Max(0,r.Faults.Length-8));
            if(r.Faults.Length>8)p.Children.Add(Para($"显示附近第 {anchor+1} ～ {anchor+8} 次，共 {r.Faults.Length} 次。",12,Dim));
            foreach(var (no,e) in r.Faults.Index().Skip(anchor).Take(8)){
                var line=GridOf([-1,0,0],[0]);
                line.Add(Txt($"{Asm.FaultName(e[0])}    EPC {Hex(e[2],4)}   →   {Hex(e[3])}",12.8,Gold,true));
                int sc=pair[0].Faults[no],pl=pair[1].Faults[no];
                line.Add(Btn($"SC C{sc:D2}",()=>ReplayJump(0,sc,true,false,false),flat:true),1);
                line.Add(Btn($"PIPE C{pl:D2}",()=>ReplayJump(1,pl,true,false,false),flat:true),2);
                p.Children.Add(line);
            }
        }
        if(trial!=null)p.Children.Add(Para($"输入标识 {trial.Spec.Fingerprint[..14]}    ·    选择「核对与导出」查看执行条件和两核原始数据。",12.1,Dim).Margin(0,8));
        else p.Children.Add(Para("以独立指令解释器为参照，核对逐次提交、访存、异常、最终 CP0、TLB 和全部主存字。两种实现允许拍数不同。",12.1,Dim).Margin(0,8));
    }
    void ReplayTimeline(Ink ink,ReplayTrace[] pair,ReplayFixture r,int selected){
        double left=76,right=ink.W-20;
        int size=Math.Max(24,(int)((right-left)/7.0));
        bool clipped=r.Clocks.Max()>size;
        int length=clipped?size:r.Clocks.Max();
        double dx=(right-left)/length;
        ink.Rect(0,0,ink.W,ink.H,Bg,7,Line);
        ink.T("逐拍对照",13,8,12.5,Sub,true);
        ink.T(clipped?"按提交居中，拍号独立":"点任一拍查看沿前状态",right,8,12,Dim,false,0,0,1);
        var legend=new[]{(Mint,"提交"),(Gold,"等待或停顿"),(Lilac,"重定向"),(Red,"异常或中断"),(Bright,"当前指令")};
        int j=0;
        foreach(var (col,text) in legend){
            double x=left+39+101*j++;
            ink.Rect(x,13,7,7,col==Bright?"":col,1,col==Bright?Bright:null);
            ink.T(text,x+13,8,11.8,Sub);
        }
        int interval=r.Clocks.Max() switch{<19=>2,<=45=>5,<=105=>10,<=225=>20,_=>50};
        if(!clipped)for(int t=0;t<r.Clocks.Max();t++){
            double x=left+dx*t;
            if(t==0||(t+1)%interval==0){
                ink.T((t+1).ToString(),x+dx*.5,30,10.8,Dim,false,1,0,.5);
                ink.L(x+dx*.5,45,x+dx*.5,106,Line,.8);
            }
        }
        for(int m=0;m<2;m++){
            int core=m;double y=m==0?52:83;
            ink.T(m==0?"SC":"PIPE",14,y+1,12.6,m==0?Ice:Lilac,true,1);
            var track=pair[m];var selectedToken=track.Commits[selected].Token;
            int start=clipped?Math.Clamp(track.Commits[selected].Cycle-1-length/2,0,Math.Max(0,r.Clocks[m]-length)):0;
            ink.Rect(left,y,dx*Math.Min(length,r.Clocks[m]),18,"#17232F",2);
            if(clipped){
                int step=length>78?10:5;
                for(int t=start;t<Math.Min(start+length,r.Clocks[m]);t++)if(t==start||(t+1)%step==0&&t-start>=4){
                    ink.T((t+1).ToString(),left+dx*(t-start+.5),y-14,10.4,Dim,false,1,0,.5);
                }
            }
            foreach(var tick in track.Timing.Skip(start).Take(length)){
                bool active=tick.Tokens.Contains(selectedToken);
                double x=left+dx*(tick.Cycle-1-start);
                string color=tick.Trap?Red:tick.Held||tick.Stalled?Gold:tick.Flushed?Lilac:tick.Retirement>=0?Mint:"#304154";
                var hit=new Rect(x,y-3,dx,24);
                bool hover=ink.Over(hit);
                ink.Rect(x+.45,y,Math.Max(.8,dx-.9),18,Alpha(color,hover||active?1:.67),Math.Min(1.6,dx*.19));
                if(active||hover)ink.Rect(x,y-2,dx,22,"",1,hover?Ice:Bright,1.3);
                if(tick.Retirement>=0&&color!=Mint)ink.Rect(x+.35,y+14,Math.Max(.6,dx-.7),4,Mint);
                string mark=tick.Retirement<0?"":$"  ·  提交 {tick.Retirement+1}";
                if(active&&core==1)mark+="  ·  "+Computer.Stages[Array.IndexOf(tick.Tokens,selectedToken)];
                bool paging=tick.IssueWord is 0x42000002 or 0x42000006 or 0x42000008;
                ink.Target(hit,$"beat.{core}.{tick.Cycle}",()=>ReplayJump(core,tick.Cycle,true,paging,tick.Memory),
                    $"C{tick.Cycle}   {tick.Title}{mark}    /    IF {Hex(tick.FetchPc,4)}");
            }
        }
    }
    void ReplayJump(int core,int cycle,bool issue,bool table,bool cache,bool quadView=false){
        if(replayId<0){JumpOwn(core,cycle,issue,table,cache,quadView);return;}
        var r=Replays[replayId];
        Stop();CloseSheet();
        if(!C.Extended)SetProfile(true);
        var dest=ReplayMachine(core);
        if(C!=dest)Switch(dest.Mode);
        if(!r.Matches(ReplayMachine(0))||!r.Matches(ReplayMachine(1))){
            LoadProgram(r.Program(),$"{r.Id:D3}  {r.Caption}");
            foreach(int n in new[]{0,1})r.Supply(ReplayMachine(n));
        }
        C.Seek(cycle-1);C.JumpScope(issue?3:4);
        ShowSystem();Sync(true);
        if(table){
            SelectPart(F.SystemBus!.Section("DTLB"));
            if(quadView){
                int net=F.SystemBus!["tlb_set"][0],k=F.Drivers[net];
                QuadToggle();
                if(quad is {} q&&k>=0){
                    int cell=q.Main.S.PickOf(k);
                    if(cell>=0)QuadChoose(cell);
                    else{QuadClose();GateMap(F.Owner(k),k);}
                }
            }
        }else if(cache){
            ChangeView(Area.Cache,2);
            if(quadView)QuadToggle();
        }
        SetToolbar();Sync(true);
        Notify($"实验 {r.Id:D3}   ·   {ModeName}   C{C.Cycle:D2}   ·   F8 返回提交对照");
    }
}

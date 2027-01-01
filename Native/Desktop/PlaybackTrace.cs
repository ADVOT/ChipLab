using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    const string UpTint="#FFAC58",DownTint="#72BEFF";
    bool wholeCycle,sortChanges;
    bool StageWindow=>!C.Sampling&&!C.Isolated&&(tracked>0||(!C.Piped?!wholeCycle:quad?.StageOnly==true));
    int DisplayFocus=>C.Isolated?3:StageWindow?focusStage:-1;
    int DisplayMask=>DisplayFocus<0?31:1<<DisplayFocus;
    string ScopeName=>F.High&&!C.Isolated?$"沿后组合 C{C.Cycle}":C.Isolated?"Cache 请求":DisplayFocus>=0?Computer.Stages[focusStage]+" 本级":C.Piped?"五级并行":"整拍依赖";
    static bool HasReference(Micro m)=>m.Wave is {} w?w.Index>=0:m.Bench!=null||m.S.HasPrevious;
    string Samples(Micro m){
        if(m.Wave!=null)return m.Wave.Index<0?"沿内回放 · 起点":"沿内回放 · 上一事件 → 本事件";
        if(m.Bench!=null)return "回放 · 前一样本 → 当前样本";
        if(!m.S.HasPrevious)return "首帧 · 无前一样本";
        int last=F.ClockCount;
        if(F.Falling)return $"C{last} 高相 → 低相";
        return F.High?$"C{last} 沿前 → 沿后":$"C{last} → C{C.Cycle} 稳态";
    }
    string DependencyShade(int stages){
        int mask=stages&DisplayMask;
        if(mask==0)return Dim;
        int k=System.Numerics.BitOperations.TrailingZeroCount((uint)mask);
        return ProjectedHue[k];
    }
    static readonly string[] ProjectedHue=Films.Stages.Select(rgb=>"#"+rgb.ToString("X6")).ToArray();
    void SwitchWindow(){
        if(C.Isolated||quad is not {} q)return;
        if(tracked>0){Notify("已锁定动态指令。按 T 结束指令追踪后可切到整拍。");return;}
        if(C.Piped)q.StageOnly=!q.StageOnly;else wholeCycle=!wholeCycle;
        if(atlasView!=null)atlasView.StageOnly=q.StageOnly;
        scene.InvalidateVisual();
    }
    string TraceExplanation(QuadSet q){
        var m=q.Inside;
        if(HasVolume&&volume is {Plain:true})return "材料原色 · 第四层未叠加电平。颜色用于区分材料，不能据此判断导通。";
        if(q.Trace==TraceView.Toggle)return Samples(m)+"。橙色 0→1，蓝色 1→0。比较两份数字样本，同一拍内换观察点不会产生新样本。";
        if(q.Trace==TraceView.Conducting)return "局部 NMOS 栅为 1、PMOS 栅为 0 时数字开关导通。单管导通不能推出整条通路连通，也不能直接推算电流。";
        if(HasVolume&&volume!.IsolateBit)return "只突出这一位的已核实端点。全片恢复依赖，切换到翻转才能判断哪些信号改变了电平。";
        return ScopeName+" · 依赖表示参与求值，包括未翻转的信号。多级共享时全片投影用最前一级的颜色，详查可看全部阶段。";
    }
    string ForwardedOperand(string input){
        string source=F.Bus("FM_"+input)!=0?"MEM→":F.Bus("FW_"+input)!=0?"WB→":"";
        return source+input+"="+F.Bus("E_F"+input);
    }
    string FocusWords(QuadSet q){
        if(HoldAnswer)return "先预测 Q 是否翻转，再过上升沿";
        if(!following){
            string pinned=showIdentifiers?"锁定 "+SiteTag(q):"锁定   "+ScopeTag(q);
            if(F.High&&!C.Isolated&&C.History.LastOrDefault() is {RegisterWrite:true} e)
                return $"{IdOf(e.Slots[4],C.Piped)}  已写 {Asm.R(e.WriteReg)}={e.SampledRegister}    /    "+pinned;
            if(!C.Isolated&&C.Slots[focusStage] is {InProgram:true,Valid:true} current&&!C.End)
                return current.Op+"    "+pinned;
            return pinned;
        }
        if(AutoTarget is {} a)return a.Text+(a.Boundary?"   ·   "+a.Port+" ↗":"")+(followNotice!=""?"   ·   "+followNotice:"");
        if(C.Isolated)return C.Memory.Active?C.Memory.ToString()+"   ·   "+CacheStatus:"无请求";
        var slot=C.Slots[focusStage];
        if(!slot.Valid||!slot.InProgram)return "该级无有效指令";
        return focusStage switch{
            0=>"PC "+slot.Address+"   →   取指 "+slot.Op,
            1=>"指令译码   ·   "+slot.Label,
            2 when C.Piped&&F.Bus("LoadUse")!=0=>"加载后使用   ·   下一拍插入气泡",
            2 when C.Piped&&(F.Bus("FM_A")|F.Bus("FM_B")|F.Bus("FW_A")|F.Bus("FW_B"))!=0=>
                "前递   ·   "+ForwardedOperand("A")+"   "+ForwardedOperand("B"),
            2=>"执行   ·   "+slot.Label,
            _=>slot.Label
        };
    }
    string PlaybackTime(){
        if(C.Isolated)return $"C{C.Cycle}  {StageName}";
        if(F.High&&C.History.LastOrDefault() is {} prev)return $"C{prev.Cycle} ↑ 已采样";
        if(C.End)return $"C{C.Cycle}  已结束";
        if(C.Sampling)return $"C{C.Cycle} ↑ 采样前";
        var s=C.Slots[focusStage];
        return $"C{C.Cycle}  "+(C.Piped?Computer.Stages[focusStage]+(s.Valid&&s.InProgram?" #"+s.Token:""):"同一拍  "+Computer.Stages[focusStage]+$"  {focusStage+1}/5");
    }
    void TraceLegend(Ink i,QuadSet q,Rect r){
        if(r.Width<140)return;
        var m=q.Inside;
        bool volumeOn=HasVolume&&volume!=null&&q.Frames[4].Width>0&&(space!=SpaceMode.Lead||lead==4);
        bool close=volumeOn?volume!.Tier==2:m.Scale>=.003;
        bool pure=volumeOn&&volume!.Plain;
        double x=r.X+5,y=r.Y+(r.Height-18)/2;
        void Word(string t,string col,bool bold=false,double max=500){
            if(x+9>=r.Right)return;
            x+=i.T(t,x,y,12.1,col,bold,0,Math.Min(max,r.Right-x))+8;
        }
        void Chip(string t,string col){
            if(x+18>=r.Right)return;
            using(var ink=Paint.MaterialView()){i.Rect(x,y+4,4,11,col,1);}
            x+=9;Word(t,Bright,true);
        }
        if(i.Over(r))i.Rect(r.X,r.Y,r.Width,r.Height,NavFill,3);
        if(HasVolume&&volume?.Tour!=null)Word("故障分支 · 差异网",Gold,true);
        else if(pure)Word("04   材料原色",Sub,true);
        else if(q.Trace==TraceView.Toggle){
            if(!HasReference(m))Word("首帧   无前一样本",Sub,true);
            else{
                Chip("0→1",UpTint);Chip("1→0",DownTint);
                if(r.Width>208)Word(Samples(m),Sub);
            }
        }else if(q.Trace==TraceView.Conducting){
            if(ReadOutput(m) is {} pair)Word(pair.Reading(r.Width<245),Bright,true);
            else{
                Word("导通条件",Sub);
                Chip("N 栅=1",close?"#5CFCD0":"#58FFD1");Chip("P 栅=0",close?"#D994FF":"#FFC177");
                if(m.Fet is {} t&&m.Chip is {} c&&r.Right-x>76)Word("所选 "+DeviceStatus(m,c,t),Bright);
            }
        }else{
            if(HasVolume&&volume!.HasBitScope&&Learning&&VisibleLoad()!=null){
                var v=volume;
                Chip(v.IsolateBit?"端点依赖":"全片依赖","#4EE4C4");
                if(r.Width>255)Word(v.IsolateBit?"不表示翻转":"本级",Sub);
                var pick=new Rect(r.Right-86,r.Y+(r.Height-22)*.5,82,22);
                i.Rect(pick.X,pick.Y,pick.Width,pick.Height,i.Over(pick)?Lift:Pane,3,NavLine);
                i.T(v.IsolateBit?"看全片依赖":"只看端点",pick.X+41,y,11.9,Nav,true,0,77,.5);
                i.Target(new(r.X,r.Y,r.Width-87,r.Height),"play-legend",()=>PlaybackOptions(q),TraceExplanation(q));
                i.Target(pick,"play-endpoints",()=>{
                    if(quad!=q||v!=volume||!v.HasBitScope)return;
                    v.AllDependencies=!v.AllDependencies;scene.InvalidateVisual();
                },"只切换端点或全片的依赖高亮。镜头、选择和时钟保持不变。");
                return;
            }else if(close&&volumeOn){Chip("近景依赖","#4EE4C4");Word(ScopeName,Sub,true);}
            else if(DisplayFocus>=0){
                int k=DisplayFocus;
                Chip(Computer.Stages[k]+" "+Computer.StagesZh[k],ProjectedHue[k]);
                string kind=C.Isolated?"请求依赖":F.High?"沿后组合":"本级依赖";
                Word((F.High?$"C{C.Cycle} 组合":kind)+$"  {m.S.ActivityCounts[k]:N0} 单元",Sub);
            }else{
                for(int k=0;k<5;k++)Chip(Computer.Stages[k],ProjectedHue[k]);
            }
        }
        i.Target(r,"play-legend",()=>PlaybackOptions(q),TraceExplanation(q)+"\n点击查看图例和范围");
    }
    void ReadingBar(Ink i,QuadSet q,double top,double height){
        double w=i.W;
        var m=q.Inside;
        var y=top+(height-18)/2;
        i.Rect(0,top,w,height,Pane);
        double stamp=w>=760?159:w>520?137:112;
        var time=new Rect(5,top+2,stamp-10,height-4);
        if(i.Over(time))i.Rect(time.X,time.Y,time.Width,time.Height,NavFill,3);
        i.T(PlaybackTime(),12,y,12.7,Nav,true,0,stamp-18);
        i.Target(time,"play-time",()=>PlaybackOptions(q),"单周期 IF 到 WB 是同一拍内的观察点，五级按各自动态编号读。只有经过时钟沿才采样。");
        i.L(stamp,top+7,stamp,top+height-7,Line2);
        double legend=w>=980?285:w>=655?211:0;
        double lx=w-legend-5;
        string caption=FocusWords(q);
        if(!HoldAnswer&&!C.Isolated&&AutoTarget is {Slot:{InProgram:true,Valid:true}} src)caption=src.Slot.Op+"    "+caption;
        double limit=RecentButton(i,q,stamp,lx,top,height);
        var target=new Rect(stamp+3,top+1,Math.Max(1,limit-stamp-8),height-2);
        if(i.Over(target))i.Rect(target.X,target.Y,target.Width,target.Height,NavFill,3);
        i.Target(target,"play-operation",()=>OperationSheet(q),caption+"\n查看本次操作、数据来源与实际去向");
        if(VisibleLoad() is {} load)DrawHandoff(i,q,target,y,load);
        else i.T(caption,stamp+12,y,12.8,following?Bright:Gold,true,0,target.Width-13);
        if(legend>0){i.L(lx-1,top+7,lx-1,top+height-7,Line);TraceLegend(i,q,new(lx+5,top+1,legend-5,height-2));}
        i.L(0,top+height-.5,w,top+height-.5,Line);
    }
}

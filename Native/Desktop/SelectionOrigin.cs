namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // A lock retains coordinates, never a sample. A later cycle may have a
    // different producer. Keep the historical observation separate from live data.
    sealed record PinOrigin(Image32 Program,int Cycle,int Cell,int Mos,int Net,int Node,string Producer);
    string SlotTag(int stage){
        if(C.Isolated)return C.End?"请求结束":"请求 "+C.Cycle;
        if((uint)stage>=5)return "无唯一指令";
        var s=C.Slots[stage];
        return (C.Piped?Computer.Stages[stage]+" ":"")+
            (C.End?"已结束":!s.Valid?"气泡":!s.InProgram?"程序外":(C.Piped?"#"+s.Token+" ":"")+s.Op);
    }
    string BrowseTag=>(F.High?$"组合输入 C{C.Cycle}  ":tracked!=0?"追踪 ":"浏览 ")+SlotTag(focusStage);

    // A dependency cone may span several stages. Only a known EX operator
    // (or an unambiguous live stage) justifies a single producer label.
    int ActiveProducer(QuadSet q){
        var m=q.Inside;
        if(C.End||m.Cell<0||m.Wave!=null||C.Isolated)return -1;
        int mask=m.S.Stages[m.Cell]&31;
        if(mask==0)return -1;
        if(!C.Piped)return focusStage;
        int u=m.S.UnitOf[m.Cell];
        if(area==Area.Cpu&&u>=0&&(mask&4)!=0){
            var alu=F.Cpu.Sub("ALU");
            if(u>=alu.First&&u<alu.End&&C.Slots[2] is {Valid:true,InProgram:true})return 2;
        }
        int found=-1;
        for(int k=0;k<5;k++)if((mask&(1<<k))!=0&&C.Slots[k] is {Valid:true,InProgram:true}){
            if(found!=-1)return -1;
            found=k;
        }
        return found;
    }
    string PhysicalRole(QuadSet q){
        var m=q.Inside;
        if(AutoTarget is {Role:TargetRole.Quiet} quiet)return quiet.Text;
        if(m.Cell<0)return "无已确认实例";
        if(AutoTarget is {} a&&a.Role is TargetRole.Register or TargetRole.Read or TargetRole.Store)
            return (a.Sampled?"已采样 ":"")+IdOf(a.Slot,C.Piped)+" "+(a.Role==TargetRole.Register?$"{Asm.R(a.Reg)}[{a.Lane}]":a.Port!=""?a.Port:"原 DM");
        if(m.Wave!=null)return "边沿内事件";
        if(C.End)return "停止 · 末态";
        int mask=m.S.Stages[m.Cell]&31;
        if(mask==0)return "本拍无依赖";
        if(C.Isolated)return SlotTag(3);
        int owner=ActiveProducer(q);
        if(owner>=0)return SlotTag(owner);
        var active=Enumerable.Range(0,5).Where(k=>(mask&(1<<k))!=0&&C.Slots[k] is {Valid:true,InProgram:true}).ToArray();
        return active.Length>0?"共享 "+string.Join(" / ",active.Select(k=>Computer.Stages[k]+" #"+C.Slots[k].Token)):"无有效指令";
    }
    void RememberPin(QuadSet q,bool picked){
        var m=q.Inside;
        if(following||m.Cell<0){q.Pin=null;return;}
        if(!picked&&q.Pin is {} pin&&pin.Cell==m.Cell&&pin.Mos==m.Mos&&pin.Net==m.Net&&pin.Node==m.Node&&ReferenceEquals(C.Program,pin.Program))return;
        q.Pin=new(C.Program,C.Cycle,m.Cell,m.Mos,m.Net,m.Node,PhysicalRole(q));
    }
    string SiteTag(QuadSet q){
        var m=q.Inside;
        if(m.Chip is not {} c)return q.Choice?.Label??"未定位";
        string target=m.Net>=0?m.D.Nets[m.Net]:m.Node>=0?"内部 "+c.M.Nodes[m.Node]:"";
        string carry=ContainsAdder&&m.Cell==QuadCarry(m,15)?"C16   ":"";
        return carry+(target.Length>0?target+"   ":"")+c.Name+(m.DeviceId>0?"   T"+m.DeviceId:"");
    }
    string ScopeTag(QuadSet q){
        var m=q.Inside;
        if(AutoTarget is {Role:TargetRole.Quiet} quiet)return quiet.Text;
        if(AutoTarget is {Memory:true,Boundary:true} endpoint)return endpoint.Port+" · 分片接口";
        if(AutoTarget is {Role:TargetRole.Register} reg&&m.Cell>=0)return (reg.Sampled?"已写":"待写")+"寄存器位";
        if(m.Cell<0)return atlasView?.Note is {Length:>0} reason?reason:"未确认物理对应";
        if(m.Chip!.M.Auxiliary)return "仅物理存在";
        if(q.Choice==null&&m.Chip.M.Sequential&&m.S.UnitOf[m.Cell] is int u&&u>=0&&ChartIndex()?.Loop(u) is {} bit&&bit.Dff==m.Cell)
            return ChartDestinationName(u)+" 触发器";
        if(q.Choice is {Bus:null})return "模块代表实例";
        if(q.Choice?.Bus is {Length:>1})return "总线代表端点";
        if(m.Node>=0)return m.Net<0?"单元内部节点":"单元实际端点";
        if(!following&&atlasView?.Here is {GroupSelection:true} pick&&pick.Place==m.Cell)
            return pick.Bus==null?"模块代表实例":"总线代表端点";
        if(q.Choice?.Bus is {Length:1}||atlasView?.Here is {Tapped:true,Place:>=0} h&&h.Place==m.Cell)return "所选位端点";
        if(m.S.UnitOf[m.Cell]<0)return m.S.ProgramIndex[m.Cell]>=0?"指令装载链":"辅助实例";
        var index=ChartIndex();
        return index?.Mapping(m.S.UnitOf[m.Cell],m.Cell)??"未确认对应";
    }
    string StatusIdentity(QuadSet q,bool shortForm=false){
        var m=q.Inside;
        string when=F.High&&!C.Isolated?(AutoTarget?.Sampled==true?" ↑":" 组合"):"";
        string name=(following?"跟随 ":"锁定 ")+m.D.Key+" · C"+(AutoTarget?.Cycle??C.Cycle)+when+" · "+PhysicalRole(q);
        return shortForm?name:name+"    /    "+SiteTag(q);
    }
    void IdentityStrip(Ink i,QuadSet q,Rect r,string hint){
        if(StackReview(i,q,r))return;
        var m=q.Inside;var tag=StatusIdentity(q);
        if(!showIdentifiers){
            i.T(PlaybackTime()+"    "+(following?"跟随":"锁定")+"   "+ScopeTag(q),r.Left+8,r.Y+(r.Height-18)*.5,12.5,following?Sub:Gold,true,0,r.Width-15);
            i.Target(r,"physical-context",()=>IdentitySheet(q),"点开查看完整器件、网名与位号");return;
        }
        string full=tag+"\n"+BrowseTag+"    ·    "+ScopeTag(q)+"\n"+CurrentSource+"   /   GDS "+m.D.Report.Gds[..12]+"\n"+hint;
        if(i.Over(r))i.Rect(r.X,r.Y,r.Width,r.Height,Lift,3);
        double x=r.Left+7;
        if(r.Width>645){
            var tail=BrowseTag+"    ↗";
            double w=i.T(tail,r.Right-10,r.Y+5.5,12.3,Nav,true,0,191,1);
            double free=r.Width-w-34;
            double used=i.T(tag,x,r.Y+5.5,12.5,following?Sub:Gold,true,0,free);
            if(free-used>116)i.T(ScopeTag(q),x+used+19,r.Y+5.8,12.1,Sub,false,0,free-used-21);
        }else{
            i.T(StatusIdentity(q,true),x,r.Y-.6,11.9,following?Sub:Gold,true,0,r.Width-14);
            i.T(SiteTag(q)+"   /   "+BrowseTag,x,r.Y+14.2,11.5,Bright,false,0,r.Width-14);
        }
        i.Target(r,"physical-context",()=>IdentitySheet(q),full+"\n点开查看锁定时的指令、当前依赖与映射依据");
    }
    void IdentitySheet(QuadSet q){
        if(q!=quad)return;
        Stop();
        var m=q.Inside;var index=ChartIndex();var c=m.Chip;
        var p=Sheet("器件与指令    /    "+m.D.Key+"   ·   C"+C.Cycle,
            "锁定保留器件的位置。每次时钟变化都会重新读取网表。程序栏可同时查看另一条指令。",765,738);
        DocLine(p,following?"跟随":"锁定",SiteTag(q),Gold);
        if(q.Pin is {} pin)DocLine(p,"选中时","C"+pin.Cycle+"    "+pin.Producer,Gold);
        DocLine(p,AutoTarget?.Sampled==true?"上升沿记录":F.High?"沿后组合依赖":"当前依赖","C"+(AutoTarget?.Cycle??C.Cycle)+"    "+PhysicalRole(q),Mint);
        DocLine(p,"程序栏",BrowseTag,Nav);
        if(!C.Isolated&&C.Piped&&m.Cell>=0&&m.Wave==null){
            var deps=Enumerable.Range(0,5).Where(k=>(m.S.Stages[m.Cell]&(1<<k))!=0&&C.Slots[k] is {InProgram:true,Valid:true}).ToArray();
            if(deps.Length>0)DocLine(p,"依赖标记",string.Join("    /    ",deps.Select(SlotTag))+"。同一条逻辑路径可跨越多个观察级。进位门在 EX 运算，电平翻转和导通另行查看。");
        }
        SectionLabel(p,"从原图到版图");
        DocLine(p,"选择范围",ScopeTag(q),Gold);
        if(q.Choice is {} choice){
            var foot=PlacementFocus(q);
            DocLine(p,choice.Label,choice.Bus!=null?$"端口共 {choice.Bus.Length} 位。逐位选中后再判断特定引脚。":
                foot!=null?$"{foot.Owner.Path} 有 {foot.Members.Length:N0} 个已映射实例。白色准星指向其中的代表。":"模块选择。实例分布请在裸片层查看。");
        }
        else if(!following&&atlasView?.Here is {GroupSelection:true} pick&&pick.Place==m.Cell){
            DocLine(p,"原图选择",pick.Bus is {} bundle?$"原图共 {bundle.Length} 位。这里显示一个端点，点位号可查对应位。":
                $"当前实例用于定位 {pick.Mark?.Name} 的一处逻辑，整个模块的分布请在裸片层查看。");
        }
        if(c!=null&&index!=null){
            int u=index.Teacher(m.Cell);
            DocLine(p,"网表关系",index.Mapping(u,m.Cell)+(u>=0?"    /    "+F.Owner(u).Path:""));
            if(u>=0&&index.Matches(u) is {Length:>1} peers)
                DocLine(p,"同一教学门",string.Join("、",peers.Take(6).Select(j=>m.D.Chips[j].Name))+(peers.Length>6?" 等":"")+"。这些放置实例共同对应此门。");
            DocLine(p,"端点",m.Net<0?"未选外部网络。单元内部节点不能替换成输出网。":ExternalNet(q.Outside));
        }else DocLine(p,"网表关系",(atlasView?.Note is {Length:>0} why?why:"无可确认的独立实例")+"。请沿保留的端点继续核对。");
        DocLine(p,"编号","M 是教学开关。T 是当前设计、当前 GDS 中的放置器件。");
        DocLine(p,"GDS · SHA-256",m.D.Report.Gds);
        DocLine(p,"时钟 · H",CurrentSource+"    /    "+RunConditions+"。"+(PresentOnBoard?"本设计已接入数字网表。":"本版图按当前输入和寄存器值求值。"));
        if(!C.Isolated)DocLine(p,"主存与时延","原图 DM 按 [6:2] 选字。联机 4 KiB 主存按 [11:2] 选字。基础核联机时一次命中或缺失均为一拍。缺失代价另看第 07 讲的性能模型。");
        int stage=ActiveProducer(q);
        if(C.Piped&&stage>=0)SheetLink(p,"浏览 "+SlotTag(stage),"保持物理锁定，只把程序栏移到这一级。",()=>{CloseSheet();FocusStage(stage);});
        SheetLink(p,following?"锁定当前器件":"恢复自动跟随","时钟和程序保持。",()=>{CloseSheet();QuadFollow();});
        SheetLink(p,"查看运行条件    H","选择时钟源或检查装载过程。",()=>{CloseSheet();HardwarePanel();});
    }
}

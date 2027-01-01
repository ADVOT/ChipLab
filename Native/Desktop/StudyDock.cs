using System.Globalization;
using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    int dockPage;
    bool dockPin;
    double dockWidthHint,dockScroll,dockTravel;
    string dockContext="";
    Rect dockHeader=Rect.Empty,dockText=Rect.Empty,dockGrip=Rect.Empty;
    void ScrollDock(double d){dockScroll=Math.Clamp(dockScroll+d,0,dockTravel);scene.InvalidateVisual();}
    void ShowDock(int page){
        dockPage=page;dockScroll=0;dockContext="";
        if(space!=SpaceMode.Lead)SetSpace(SpaceMode.Lead,quadActive);
        scene.InvalidateVisual();
    }
    void LayoutDock(double width,double height,double y,double gap){
        double target=dockPage==-1?30:dockWidthHint>0?dockWidthHint:width*(Learning?.25:dockPage==0?.207:.245);
        double min=Math.Min(width*.34,dockPage==0?207:255);
        double side=dockPage==-1?30:Math.Clamp(target,min,Math.Max(min,Math.Min(width*.424,520)));
        double x=gap+width-side;
        boxes[lead]=new(gap,y,width-side-gap,height);
        dockHeader=new(x,y,side,dockPage==-1?height:31);
        dockGrip=new(x-gap-1,y,gap+1,height);dockText=Rect.Empty;
        if(dockPage==-1)return;
        double top=y+35,room=height-35;
        if(room<=12)return;
        if(Learning&&dockPage==0&&!showAllReferences&&!dockPin&&room>=255){
            int peer=lead switch{1=>2,2=>3,3=>4,_=>3};
            double picture=Math.Min(room*.5,side*.84);
            boxes[peer]=new(x,top,side,picture);
            dockText=new(x,top+picture+gap,side,room-picture-gap);
            return;
        }
        if(dockPage!=0){
            double h=dockPin?room*.47:room;
            dockText=new(x,top,side,h);
            top+=h+gap;room-=h+gap;
            if(!dockPin)return;
        }
        double each=Math.Max(0,(room-2*gap)/3);
        for(int k=1,n=0;k<=4;k++)if(k!=lead)boxes[k]=new(x,top+n++*(each+gap),side,each);
    }
    void StudyDock(Ink i,QuadSet q){
        var head=dockHeader;
        if(head.Width<=0)return;
        i.Rect(head.X,head.Y,head.Width,head.Height,Pane);
        bool hover=i.Over(dockGrip);
        double gx=dockGrip.X+dockGrip.Width*.5,gy=dockGrip.Y+dockGrip.Height*.5;
        i.L(gx,gy-17,gx,gy+17,hover?Nav:Line2,hover?3:1.5);
        if(dockPage!=-1)i.Target(dockGrip,"space-grip",()=>{},"拖动调整右栏宽度 · 双击恢复",()=>{dockWidthHint=0;scene.InvalidateVisual();});
        if(dockPage==-1){
            i.T("‹",head.X+15,head.Y+2,18,Nav,true,0,23,.5);
            foreach(var (k,t) in new[]{"联","动"}.Index())i.T(t,head.X+15,head.Y+36+k*19,13,Sub,false,0,22,.5);
            i.Target(head,"space-unfold",()=>ShowDock(0),"显示实时缩略图、讲解或属性");return;
        }
        double extra=head.Width<221?23:43,ww=(head.Width-extra-26)/3;
        for(int k=0;k<5;k++){
            int n=k;bool current=k==dockPage||k==3&&dockPin;
            var r=new Rect(head.X+(k<=3?k*ww:head.Width-26),head.Y,k<3?ww:k==3?extra:26,head.Height);
            if(i.Over(r)||k==3&&current)i.Rect(r.Left,r.Top,r.Width,r.Height,NavFill,1);
            if(k<3&&current)i.L(r.Left+6,r.Bottom-1,r.Right-6,r.Bottom-1,Nav,2.2);
            string title=k switch{0=>"联动",1=>"讲解",2=>"属性",3=>extra>30?dockPin?"已钉":"固定":"钉",_=>"›"};
            i.T(title,r.X+r.Width/2,r.Top+(k==4?0:6),k==4?18:k==3?11.8:12.8,current?Nav:Sub,current,0,r.Width-3,.5);
            i.Target(r,"space-dock-"+n,()=>{
                if(n==0&&Learning&&dockPage==0){showAllReferences=!showAllReferences;scene.InvalidateVisual();}
                else if(n==3){dockPin=!dockPin;scene.InvalidateVisual();}
                else ShowDock(n==4?-1:n);
            },k switch{0=>Learning?"切换单张对照与三张联动缩略图":"显示其余三层 · 只有主窗可以操作",1=>"当前作用、数值来源与预测实验",2=>"版图、单元、端口、网络与映射范围",
                3=>"讲解或属性打开时，仍固定显示三个活动缩略窗",_=>"收起右栏"},caption:title);
        }
        if(!dockText.IsEmpty){
            if(Learning&&dockPage==0&&!showAllReferences&&!dockPin)LearningCard(i,q,dockText);
            else ReadDock(i,q,dockText);
        }
    }

    // The text below shares the same commit point as ChartDraw. Only user
    // actions may bind a new gate, reframe a view or request a clock.
    sealed class DockInk(Ink ink,Rect box,double scroll){
        readonly double inset=box.Left+13;
        readonly double width=box.Width-29;
        double y=box.Top+11-scroll;
        public double Height=>y+14-box.Top+scroll;
        public void Label(string title,string color=Dim){
            if(y+24>box.Top&&y<box.Bottom)ink.T(title,inset,y,12.1,color,false,0,width);
            y+=24;
        }
        public void Line(string text,string inkColor=Sub,bool strong=false,bool code=false,double size=13.3){
            if(text.Length==0)return;
            var t=new FormattedText(text,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,Face(code?1:0,strong),size,B(inkColor),ink.Dpi){
                MaxTextWidth=width,LineHeight=Math.Ceiling(size*1.58)};
            if(y+t.Height>box.Top&&y<box.Bottom){ink.D.DrawText(t,new(inset,y));Ink.DrawnText?.Invoke(ink,text);}
            y+=t.Height+6;
        }
        public void Heading(string title){
            if(y>box.Top&&y<box.Bottom)ink.L(inset,y+3,inset+width,y+3,Paint.Line);
            y+=14;Label(title,Nav);
        }
        public void Value(string name,string value,string color=Bright){
            if(y+23>box.Top&&y<box.Bottom){
                ink.T(name,inset,y,12.6,Sub,false,0,width*.384);
                ink.T(value,inset+width,y,13.4,color,true,1,width*.61,1);
            }
            y+=24;
        }
        public void Link(string title,string key,Action act,string reason="",bool selected=false){
            var r=new Rect(inset-5,y,width+10,30);
            if(r.Bottom>box.Top&&r.Top<box.Bottom){
                if(selected||ink.Over(r))ink.Rect(r.Left,r.Top,r.Width,r.Height,NavFill,2);
                ink.T(title,inset+1,y+4.3,13,Nav,selected,0,width-16);
                ink.T("›",r.Right-10,y,17.6,Nav,false,0,15,.5);
                r.Intersect(box);
                if(r.Height>=10)ink.Target(r,"space-inspect-"+key,act,reason.Length==0?title:reason,caption:title);
            }
            y+=32;
        }
    }

    string InspectorPath(QuadSet q){
        var s=Atlas;var m=q.Inside;var h=s.Here;
        var p=q.Choice?.Part??s.Elsewhere??h.Mark??h.Entrance;
        var c=m.Chip;
        var u=ChartIndex()?.Teacher(m.Cell)??-1;
        var pieces=new List<string>{m.D.Key.ToUpperInvariant()};
        if(p!=null)pieces.Add(p.Path);
        if(h.Pin>=0&&h.Mark is {} part&&h.Pin<part.Symbol.Ports.Length)
            pieces.Add("port "+h.Pin+" "+part.Symbol.Ports[h.Pin].Pin);
        if(h.Lane>=0||h.Bit>=0)pieces.Add("bit["+Math.Max(h.Lane,h.Bit)+"]");
        if(u>=0)pieces.Add(F.Owner(u).Path+" · gate "+(u+1));
        if(c!=null)pieces.Add(c.Name+" "+c.M.Name);
        if(m.Fet is {} sw)pieces.Add("T"+m.DeviceId+" "+sw.Type);
        if(m.Net>=2)pieces.Add(m.D.Nets[m.Net]);
        return string.Join("  /  ",pieces.Distinct());
    }
    void CopyInspector(string text){
        try{Clipboard.SetText(text);Notify("已复制完整硬件路径");}
        catch(System.Runtime.InteropServices.COMException){Notify("剪贴板忙，请稍后再复制");}
    }
    void ReadDock(Ink i,QuadSet q,Rect r){
        var s=Atlas;var m=q.Inside;var page=s.Here;
        string path=InspectorPath(q);
        string anchor=lead+"|"+dockPage+"|"+path;
        if(anchor!=dockContext){dockContext=anchor;dockScroll=0;}
        i.Rect(r.Left,r.Top,r.Width,r.Height,Bg);i.Clip(r);
        var t=new DockInk(i,r,dockScroll);
        var site=m.Chip;var index=ChartIndex();
        int u=m.Cell>=0?index?.Teacher(m.Cell)??-1:-1;
        int cycle=C.Cycle;
        t.Label("CLK "+cycle.ToString("000")+"    /    "+(m.Wave!=null?"网表事件":CurrentSource)+(F.High?"    高电平":"    沿前"));
        if(dockPage==2){
            t.Line(path,Bright,true,true,13.7);
            t.Link("复制完整路径","copy",()=>CopyInspector(path));
            if(m.Cell>=0){
                t.Heading("版图来源");
                t.Line(m.D.Report.Gds,Sub,false,true,12.6);
                t.Value("标准单元",site!.M.Name);
                t.Value("实例",site.Name);
                t.Value("单元内 MOS",site.M.Mos.Length.ToString());
                t.Value("下边界 / nm",site.Bounds.Bottom.ToString());
                t.Value("左边界 / nm",site.Bounds.Left.ToString());
                t.Line(index?.Mapping(u,m.Cell)??"当前实例缺少门级对应",Gold);
                if(q.Choice!=null)t.Line(q.Choice.Bus!=null?"所选端口关联的驱动或接收端。":"模块内的代表实例，不能代表全部物理位置。");
                if(m.Net>=2)t.Line("网络  "+m.D.Nets[m.Net]+"   /   "+QuadLevel(m,m.Net),Mint,false,true);
                DeviceStory(t,q,false);
            }else t.Line("当前选择未保留独立的版图实例。可在原图上继续追踪其端口。");
            t.Heading("运行条件");
            t.Line(RunConditions);
            t.Line("T 是本版 GDS 的放置器件编号。M 是教学开关编号。设计、版本或模型改变后要重新核对。",Dim,false,false,12.4);
            t.Heading("原图与映射");
            if(s.Note!="")t.Line(s.Note,Sub);
            if(page.Bus!=null)t.Line(ChartText(s,page.Bus)+"   /   "+page.Bus.Length+" 位",Bright,true,true);
            if(u>=0)t.Line("教学门 "+(u+1)+"   ·   "+F.Units[u].Kind+"\n"+F.Owner(u).Path);
        }else ExplainDock(t,q,u);
        t.Heading("切换观察位置");
        t.Link("Logisim 原图","original",()=>{OpenOriginal();ChartLocate(Atlas);});
        if(page.Bus!=null){
            t.Link("上游信号源","inputs",()=>{OpenOriginal();ChartMenu(Atlas,RouteMode.Sources);});
            t.Link("下游接收端","outputs",()=>{OpenOriginal();ChartMenu(Atlas,RouteMode.Loads);});
        }
        if(site!=null){
            t.Link("放置分布","places",()=>{SetSpace(SpaceMode.Lead,2);if(!q.Distribution)Modules();});
            t.Link("晶体管与接线","layout",()=>{SetSpace(SpaceMode.Lead,4);if(!HasVolume)VolumeToggle();});
        }
        i.Pop();
        dockTravel=Math.Max(0,t.Height-r.Height);
        if(dockScroll>dockTravel){dockScroll=dockTravel;Dispatcher.BeginInvoke(scene.InvalidateVisual,DispatcherPriority.Background);}
        if(dockTravel>1){
            double bar=Math.Max(12,r.Height*r.Height/t.Height);
            i.Rect(r.Right-4,r.Top+(r.Height-bar)*dockScroll/dockTravel,3,bar,Line2,1.5);
        }
    }

    // No inference from shape/colour: the cell pins and both arms of the
    // feedback loop are read from the routed index for this exact design.
    void DeviceStory(DockInk t,QuadSet q,bool explain){
        var m=q.Inside;
        if(m.Fet is not {} f||m.Chip is not {} c){
            t.Line("当前选中项没有可用的单管连接。选一个标准单元中的栅再查看四端。");return;
        }
        var state=m.Local(c);
        t.Heading("T"+m.DeviceId+"    /    "+f.Type+"   ·   "+c.M.Name);
        foreach(var (pin,n) in new[]{("G 栅",f.Gate),("D 漏",f.Drain),("S 源",f.Source),("B 体",f.Bulk)}){
            string node=m.S.Node(c,n);
            t.Value(pin,node+"  "+SwitchSurvey.Symbol(state[n]),n==f.Gate?Gold:Bright);
            if(node.Length>14)t.Line(node,Sub,false,true,12);
        }
        if(explain){
            string status=state[f.Gate] is not (0 or 1)?"本次栅电平未定，不能判断导通。":
                (f.P?"P 管在低电平时打开。":"N 管在高电平时打开。")+(f.Conducts(state)?"当前导通。":"当前截止。");
            t.Line(status+"开关状态不提供电流大小。");
            if(volume?.M==m&&volume.Trail is {} ev&&ev.Cell.Index==c.Index&&ev.Fet==f){
                t.Line("栅连接   "+string.Join(" → ",ev.Levels.Select(DeviceEvidence.Layer)),Mint,true);
                t.Line(ev.Connection);
            }
            t.Line("平面位置取自 GDS。材料颜色、栅介质厚度与沟道标记是教学近似。",Dim,false,false,12.4);
        }
    }
    int LimitGate(QuadSet q,int u){
        var s=Atlas;
        if(ChartDataPath(s) is {Selected:>=0} route)return route.Selected;
        if(u>=0&&F.Units[u].Kind==Kind.FlipFlop)return u;
        if(s.Here.Gate>=0&&F.Units[s.Here.Gate].Kind==Kind.FlipFlop)return s.Here.Gate;
        if(C.Isolated||C.End||!C.Committing||!C.Writing||C.WriteReg<=0||s.Root!=F.Cpu)return -1;
        var grf=F.Cpu.Sub("GRF-32");
        if(s.Here.Mark!=grf&&q.Choice?.Key is not ("writeback" or "enable" or "rf"))return -1;
        if(s.Here.Mark==grf&&s.Here.Lane>=0&&(s.Here.Bus is not [var w]||!grf.Port("WD").Contains(w)))return -1;
        var owner=Book[grf.Child!].Word.FirstOrDefault(x=>x.Value==C.WriteReg).Key;
        var store=owner?.Child?.Parts.FirstOrDefault(p=>p.Name=="Register");
        return store==null?-1:ChartOutputUnit(store,s.Here.Lane>=0?s.Here.Lane:5,null);
    }
    sealed record QEstimate(Fabric Machine,int Cycle,int Unit,int Before,bool Change);
    QEstimate? guess,lastBit;
    Tick? measuredAt;
    int measuredQ;
    bool MaskQ(int target)=>target>=0&&((Practice is {} lab&&lab.Gate==target&&C.Retired<2)||
        (quadOpen&&space==SpaceMode.Lead&&dockPage==1))&&
        (guess==null||guess.Machine!=F||guess.Cycle!=C.Cycle||guess.Unit!=target);
    void FlipStory(DockInk t,QuadSet q,int gate,CircuitJoin.Feedback fp){
        var m=q.Inside;var mux=m.D.Chips[fp.Mux];var ff=m.D.Chips[fp.Dff];
        var a=m.Local(mux);var b=m.Local(ff);
        int sel=a[fp.SelPin];int old=b[fp.QPin],input=a[fp.DataPin];
        var target=ChartDestinationName(gate);
        t.Line(target+"    沿后 Q 会变吗？",Bright,true,false,15.4);
        t.Value(mux.M.Pins[fp.HoldPin]+"   旧 Q",SwitchSurvey.Symbol(old));
        t.Value(mux.M.Pins[fp.DataPin]+"   新数据",SwitchSurvey.Symbol(input),Lilac);
        t.Line(mux.Name+"."+mux.M.Pins[fp.SelPin]+" = "+SwitchSurvey.Symbol(sel)+"     "+ff.Name+".D = "+SwitchSurvey.Symbol(b[fp.DPin]),MapControl,true,true,13.0);
        bool usable=old is 0 or 1&&sel is 0 or 1&&input is 0 or 1&&m.Wave==null&&!C.End&&!F.High&&
            (ff.M.Clear<0||b[ff.M.Clear]==1)&&F.Units[gate].Kind==Kind.FlipFlop;
        if(usable){
            int stamp=C.Cycle;
            void Predict(bool flip){
                if(C.Cycle!=stamp)return;
                Stop();guess=new(F,stamp,gate,old,flip);scene.InvalidateVisual();
            }
            if(MaskQ(gate)){
                t.Link("预测   Q 翻转","yes",()=>Predict(true));
                t.Link("预测   Q 不变","no",()=>Predict(false));
            }else if(guess is {} submitted){
                t.Line("已选   "+(submitted.Change?"Q 翻转":"Q 不变"),Nav,true);
                t.Link("走一拍并核对 Q","step",()=>{
                    if(submitted.Cycle!=C.Cycle||F!=submitted.Machine)return;
                    var point=Practice;
                    Run(()=>Forward(true));
                    if(C.Cycle==submitted.Cycle+1){
                        measuredQ=F.Values[F.Units[gate].Y];lastBit=submitted;measuredAt=C.History.LastOrDefault();
                        if(point!=null&&point.Gate==gate){
                            point.Record(C,submitted,sel,b[fp.DPin],measuredQ);
                            if(point.Guided&&!C.End){
                                FocusStage(4);
                                if(C.Retired==1){OpenOriginal();ChartJumpGate(Atlas,gate);}
                            }
                            dockScroll=0;
                        }
                    }
                    guess=null;scene.InvalidateVisual();
                },"将主程序实际推进一拍，保留当前触发器。",true);
            }
        }else t.Line("请停在非复位、稳态、上升沿之前，且数据与选通必须已知。",Dim);
        t.Heading("为什么    /    实际反馈回路");
        var name=mux.M.Pins;
        t.Line(name[fp.HoldPin]+" 接 Q 反馈，"+name[fp.DataPin]+" 接新数据。"+name[fp.SelPin]+" 接 "+m.S.Node(mux,fp.SelPin)+"。");
        t.Line("0 选反馈，1 选新数据。使能控制是否采样新值，是否翻转还要比较旧 Q。");
        if(!C.Isolated&&F.Owner(gate).Path.Contains("GRF"))t.Line("写地址译码与 RegWrite 共同决定目标寄存器是否写入。其他寄存器保持自己的 Q。");
        if(!C.Isolated&&F.Owner(gate).Path.Contains("GRF")){
            t.Link("对照写回总线和反馈回路","compare-wb",()=>{
                OpenOriginal();ChartJumpGate(Atlas,gate);
                q.Diagram=true;q.Distribution=false;PickPair(1,2);PickPair(2,3);SetSpace(SpaceMode.Pair,3);
            },"同拍并排查看第二、三层。点击左上方主视图回到当前层的讲解栏。");
        }
        t.Link("展开这条反馈回路","loop",()=>{OpenOriginal();ChartJumpGate(Atlas,gate);});
        t.Link("定位写入选择器","mux",()=>{OpenOriginal();ChartJumpGate(Atlas,gate);ChartInspectCell(Atlas,fp.Mux);});
    }
    string StudyKey(){
        if(area==Area.Ram)return "bank";
        if(area==Area.Cache||C.Isolated)return quad?.Choice?.Key.StartsWith("block-")==true?"setmap":"rank";
        if(area!=Area.Cpu)return C.Piped?"pipebits":"singlepath";
        if(quadOpen&&quad!=null&&lead==4&&quad.Inside.Fet!=null)return "dual";
        if(quadOpen&&quad!=null&&LimitGate(quad,quad.Inside.Cell<0?-1:ChartIndex()?.Teacher(quad.Inside.Cell)??-1)>=0)return "dff";
        if(C.Extended){
            if(C.Held)return "bus";
            if(F.Sys("tlb_lookup")!=0)return "tlb";
            if(F.Sys("exception")!=0)return "exception";
            if(F.Sys("interrupt")!=0)return "interrupt";
        }
        if(C.Piped&&C.Decision.Bubble)return C.Decision.WaitId?"branchhazard":"loaduse";
        var choice=quad?.Choice;
        Part? block=choice?.Part??atlasView?.Elsewhere??atlasView?.Here.Mark??atlasView?.Here.Entrance;
        if(choice?.Key=="rhs"||block?.Name=="Multiplexer")return "mux";
        string name=block==null?"":AtLevel(block,F.Cpu)?.Name??block.Name;
        return name switch{"ALU"=>block?.Name=="Adder"?"fulladd":"alu","GRF-32"=>"registers","DM"=>"offset",
            "PC" or "NPC"=>"branch","IM"=>"rtype","Controller"=>"control","EXT"=>"itype",_=>C.Piped?"pipebits":"singlepath"};
    }
    void TeachLink(DockInk t,string topicId){
        var lesson=lessons.Value.Topics.SingleOrDefault(e=>e.Id==topicId);if(lesson==null)return;
        t.Heading("课件与推演    /    "+lesson.Id);
        t.Line(string.Join("    ",lesson.Refs.Take(2)),Dim);
        t.Link(lesson.Title,"lesson",()=>CourseDialog(lesson.Id,true));
    }

    void ExplainDock(DockInk t,QuadSet q,int gate){
        var m=q.Inside;var s=Atlas;
        var part=q.Choice?.Part??s.Elsewhere??s.Here.Mark??s.Here.Entrance;
        var top=part==null?null:AtLevel(part,s.Root);
        var node=top?.Name??part?.Name??"";
        string label=q.Choice?.Label??(part!=null&&!IsSystemPart(part)&&Book[part.Parent].Titles.TryGetValue(part,out var title)?title:node);
        if(C.Piped&&!following&&!C.Isolated){
            t.Line("锁定    "+PhysicalRole(q),Gold,true);
            t.Line(BrowseTag+"    ·    "+ScopeTag(q),Sub);
        }
        if(lastBit is {} last&&last.Machine==F&&last.Cycle+1==C.Cycle&&ReferenceEquals(measuredAt,C.History.LastOrDefault())){
            bool flip=last.Before!=measuredQ;
            t.Line((last.Change==flip?"预测符合":"再看一次")+"    "+ChartDestinationName(last.Unit),last.Change==flip?Mint:MapControl,true);
            t.Line($"实测   C{last.Cycle} → C{C.Cycle}    Q  {last.Before} → {measuredQ}",Bright,true,true);
        }
        if(lead==3&&Practice is {} lesson&&PracticePanel(t,q,lesson,gate))return;
        if(lead==1){
            t.Line("它在整片的哪里？",Bright,true,false,16);
            if(m.Chip is {} c){
                t.Line(label+"    /    "+c.Name,Nav,true);
                t.Line($"标准单元左下角在 ({c.Bounds.Left}, {c.Bounds.Bottom}) nm。模块的实例可能分散在整片。");
                t.Line(ExternalNet(q.Outside));
                if(PlacementFocus(q) is {Plate:not null} spots)t.Line("金色分布图按 "+spots.Owner.Path+" 的 "+spots.Members.Length+" 个已映射实例绘制。白圈是当前单元，蓝框是当前视野。");
                t.Link("切换载板与裸片","carrier",()=>{if(m.Substrate!=null){q.CarrierOn=!q.CarrierOn;scene.InvalidateVisual();}});
            }else t.Line("点一个引脚，或先从数据通路选一个模块。");
            TeachLink(t,StudyKey());return;
        }
        if(lead==4&&CurrentQuestion(m,challenge)){QuestionPanel(t,q,challenge!);return;}
        if(lead==4){DeviceStory(t,q,true);TeachLink(t,StudyKey());return;}
        if(m.Wave!=null){
            t.Line("时钟沿内的传播",Bright,true,false,15);
            t.Line("数字事件回放中，当前是局部网络采样。流水级名称取自同一时钟的稳态。回到稳态后再做写回预测。");
            if(s.Here.Bus is {} sample)t.Line("端口   "+ChartText(s,sample),Mint,true,true);
            if(m.Fet!=null)DeviceStory(t,q,false);TeachLink(t,StudyKey());return;
        }
        if(lead==2&&s.Root==F.Source.Cpu&&!C.Isolated){
            if(C.Piped&&(C.Stall||C.Flush))t.Line(DecisionHint(C.Decision),MapControl,true);
            if(C.Extended){
                var x=C.Observe();
                t.Line("本拍有效结果",Bright,true,false,15.3);
                t.Line(IdOf(x.Wb,C.Piped)+"    /    "+WbReason(x),Nav,true);
                t.Value("wb_we",Bits01(x.WritePin));t.Value("wb_data",Hex(x.Data),MapWrite);
                t.Line(IdOf(x.Issue,C.Piped)+"    /    "+MemoryReason(x),Mint,true);
                t.Value("bus_accept",Bits01(x.Accepted));t.Value("采样后 PC",x.Stopped?"—":Hex(x.PreviewPc,4));
                if(x.Flow.Exception)t.Line(Asm.FaultName(x.FaultCode),Gold);
                if(F.Sys("tlb_miss")!=0)t.Line("TLB 没有匹配项。这里由处理程序填表并重试，无法据此推断页面不在主存。");
            }
            t.Link("本拍为什么这样执行？","why",()=>ExplainEdge());
            if(node=="GRF-32"||q.Choice?.Key is "enable" or "writeback")
                t.Line("GRF-32 支持 3 读 2 写。本机接入 2 读 1 写，其余端口接零。",Sub);
        }
        int u=LimitGate(q,gate);
        if(u>=0&&ChartIndex()?.Loop(u) is {} loop){
            FlipStory(t,q,u,loop);TeachLink(t,"dff");return;
        }
        if(s.Root==F.Cache||C.Isolated){
            t.Line(label!=""?label:"命中后，哪一路变新？",Bright,true,false,15.6);
            if(C.Memory.Active){
                t.Line(C.Memory.ToString(),Bright,true,true);
                t.Value("请求组",C.Set.ToString());t.Value(C.Hit?"命中路":"候选路",C.Way.ToString(),Mint);
            }else t.Line("本拍没有有效请求。标签、数据和秩反映先前保存的状态。");
            if(part!=null){
                for(int k=0;k<4;k++)foreach(var w in C.Ways(k).Index()){
                    var line=w.Item;
                    if(AtLevel(part,line.Block)?.Parent!=line.Block&&AtLevel(part,line.RankBlock)?.Parent!=line.RankBlock&&line.Block.Owner!=part&&line.RankBlock.Owner!=part)continue;
                    t.Heading("所选组 "+k+"    /    物理路 "+w.Index);
                    var group=C.Groups[k];t.Value("有效位",F.Word(group.Bus("V"+w.Index)).ToString());
                    t.Value("标签",F.Word(group.Bus("T"+w.Index)).ToString());
                    t.Value("LRU 秩",F.Word(group.Child("LRU").Bus("R"+w.Index)).ToString(),Lilac);
                }
            }
            t.Line("物理路是固定位置，秩表示近期使用顺序。命中后该路升至 3。满组替换时优先选秩 0。");
            t.Line("只把最后一次命中从地址 0 换成 64，再请求 256，哪条记录最旧？",Nav);
            TeachLink(t,"rank");return;
        }
        var cpu=F.Cpu;var grf=cpu.Sub("GRF-32");var alu=cpu.Sub("ALU");var pipe=C.Piped;
        int at=q.Choice?.Key switch{"pc" or "im"=>0,"ctrl" or "rf" or "ext"=>1,"alu" or "rhs"=>2,"address" or "store"=>3,
            "enable" or "writeback"=>4,_=>!following?ActiveProducer(q):focusStage};
        var slot=at>=0?C.Slots[at]:default;
        t.Line(label!=""?label:"本拍观察",Bright,true,false,16);
        t.Line(at>=0?(pipe?Computer.Stages[at]+"    ":"")+(slot.Valid&&slot.InProgram?slot.Label:"此级没有有效指令"):PhysicalRole(q),Nav,true,true);
        if(lead!=2&&C.Piped&&(C.Stall||C.Flush))t.Line(DecisionHint(C.Decision),MapControl);
        if(s.Here.Bus!=null)t.Line("所选信号  "+ChartText(s,s.Here.Bus)+"    /    "+s.Here.Bus.Length+" 位",Mint,false,true);
        if(s.NoSymbol){t.Line(s.Note);TeachLink(t,"gates");return;}
        if(node=="ALU"||q.Choice?.Key=="rhs"||part?.Name=="Multiplexer"&&SameBus(part.Pins.Last(),alu.Port(2))){
            var b=alu.Port(2);var select=cpu.Signal(pipe?"E_Src":"ALUsrc");
            var src0=pipe?cpu.Signal("E_FB"):grf.Port("RD2");var src1=pipe?cpu.Signal("E_Imm"):cpu.Sub("EXT").Port(2);
            t.Heading("操作数 B 从哪来");
            t.Value("0   "+(pipe?"转发后":"读口 2"),Hex(F.Word(src0)));t.Value("1   扩展值",Hex(F.Word(src1)));
            t.Value(pipe?"E_Src":"ALUsrc",F.Word(select).ToString(),MapControl);
            t.Value("ALU · B",Hex(F.Word(b)),Mint);t.Value("ALU · A",Hex(F.Word(alu.Port(1))));
            t.Value("输出",Hex(F.Word(alu.Port("outputA"))),Mint);
            t.Line(F.Word(select)==1?"本级取扩展立即数。换成寄存器加法时观察选择端。":pipe?"本级取通路 B。继续核对 EX 旁路是否覆盖 ID 的旧读数。":"本次取 RD2。改成带立即数的加法时观察选择端。");
            var mux=cpu.Parts.Single(p=>p.Name=="Multiplexer"&&SameBus(p.Pins.Last(),b));
            t.Link("定位真正的 B 端选择器","operand",()=>{OpenOriginal();ChartPoint(Atlas,mux,select,2);});
        }else if(node=="PC"||node=="IM"||node=="NPC"){
            t.Value("PC",Hex(F.Pc));t.Value("指令",Hex(F.Word(cpu.Signal("Instr"))),Mint);
            t.Value("原图 NPC",Hex(F.Word(cpu.Sub("PC").Port(0))));
            if(C.Extended)t.Value("next_pc",Hex(F.Sys("next_pc")),Ice);
            t.Value("沿后预计",C.End?"—":Hex(C.Observe().PreviewPc),Ice);
            t.Line(pipe&&C.Stall?"本拍译码端未能接收新指令，核对 PC 输入和当前地址。":"IM 用 PC 取指。比较下一地址与 PC 加 4，转移操作会改变这条通路。");
        }else if(node=="DM"){
            var mem=cpu.Sub("DM");
            t.Value("地址",Hex(F.Word(mem.Port("Addr"))));t.Value("写数据",Hex(F.Word(mem.Port("WD"))));
            t.Value("原图写请求",F.Word(mem.Port("WE")).ToString(),MapControl);
            t.Line(C.Memory.Active?C.Memory.ToString()+(C.Linked?(C.Hit?" · 命中":" · 未命中"):" · 直连"):"没有有效读写，端口仍可持有组合信号。");
        }else{
            if(C.Extended)t.Heading("原图端点    /    保留未裁决信号");
            t.Value("原 WE",F.Word(grf.Port("WE")).ToString(),MapControl);
            t.Value("写地址",Asm.R((int)F.Word(grf.Port("A3"))));
            t.Value("写数据",Hex(F.Word(grf.Port("WD"))),Lilac);
            if(C.Extended)t.Link("实际 wb_data · 查看各位驱动","effective",()=>EdgePin("wb_data"));
            if(C.Observe().RegisterWrite)t.Line(Asm.R(C.WriteReg)+" 本拍待写入 "+Hex(C.WriteData)+"。写入次数与 Q 翻转次数分开观察。");
            else t.Line("同时核对写使能和目的寄存器。零号寄存器始终读零。");
            t.Link(C.Extended?"观察原图 WD 第 5 位":"观察 WD 第 5 位","wd",()=>{
                OpenOriginal();int k=Array.FindIndex(grf.Symbol.Ports,port=>port.Pin=="WD");
                ChartPoint(Atlas,grf,grf.Pins[k],k,false);ChartLane(Atlas,5);ChartMenu(Atlas,RouteMode.Writes);
            });
        }
        if(s.Note!="")t.Line(s.Note,Dim,false,false,12.5);
        TeachLink(t,StudyKey());
    }
}

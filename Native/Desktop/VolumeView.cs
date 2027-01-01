using ChipLab.Silicon;
using System.Text.RegularExpressions;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    VolumeDevice? gpu;
    VolumeScene? volume;
    string? volumeProblem;
    bool inVolume(QuadSet q)=>q==quad&&space!=SpaceMode.Stack&&(q.Spatial??(space!=SpaceMode.Grid));
    bool HasVolume=>quadOpen&&quad is {} q&&inVolume(q)&&q.Frames[4].Width>0&&volume?.M==q.Inside&&volumeProblem==null;
    void VolumeOpen(){
        if(!quadOpen)QuadToggle();
        if(quad==null)return;
        quad.Spatial=true;
        if(space!=SpaceMode.Lead||lead!=4)SetSpace(SpaceMode.Lead,4);
        scene.InvalidateVisual();
    }
    void VolumeToggle(){
        if(quad is not {} q){VolumeOpen();return;}
        q.Spatial=!inVolume(q);volumeProblem=null;
        if(q.Spatial!=true&&volume is {} v&&v.M==q.Inside){
            v.ExitProcess();var a=v.Camera;var m=q.Inside;
            m.Probing=v.Probe!=null;m.SiteId=quad.ActivePad;
            m.X=a.X;m.Y=a.Y;m.Zoom=Math.Min(m.D.Width,m.D.Height)/a.Span;
            m.Angle=a.Yaw;if(m.Field.Width>0)m.Frame(m.Field);
            q.ShowLocal=v.Tier==2;m.Mask=q.ShowLocal?Films.Local:Films.Main;
        }
        scene.InvalidateVisual();
    }
    void FrameDevice(QuadSet q){
        if(volume?.M==q.Inside){
            var v=volume;
            v.ResetStudy();v.Ceiling=-1;v.Section=0;v.Mask=VolumeStack.All;v.Target(q.Inside.Cell,q.Inside.Mos);
        }
    }
    string DrawVolume(Ink i,QuadSet q,Rect r){
        var m=q.Inside;
        if(volumeProblem==null)try{
            if(volume==null||volume.M!=m){
                gpu??=new(Environment.GetEnvironmentVariable("CHIPLAB_WARP")=="1");
                volume?.Close();volume=new(m,gpu,r){AutoConnect=true,RequestFrame=scene.InvalidateVisual};
                if(m.Probing)volume.FitProbe(true);
                if(q.ShowLocal&&m.Cell>=0)volume.Target(m.Cell,m.Mos);else volume.Whole();
                if(storage==null){InspectPairedDevice(q);ConfigureBitLens(q,volume);}
            }
            var v=volume;
            v.PermitChase=!v.Inspecting&&(!following||allowMoves);
            if(q.PendingPair is {} want&&i.Surface!=null){v.FrameOutputs(want);q.PendingPair=null;}
            if(v.Pair is {} old&&(old.Cell!=m.Cell||!old.Includes(m.Mos)))v.Pair=null;
            v.Register=storage;
            if(storage is {} note){
                if(note.Frame)v.FrameRegister(note,m.D.Chips[note.Here],r);
            }else{FrameNotch(v);BindFaultTour(q,v);}
            PrepareLoadSites(q,v);
            var img=v.Draw(r,MicroStage(m),i.Dpi);
            i.D.DrawImage(img,r);EndpointShown(v);
            if(v.HistoryVisible&&r.Width>=193&&r.Height>125){
                double hy=r.Bottom-(QuietStage?88:46);
                i.Rect(r.Right-176,hy,168,23,"#E0121B2B",3);
                i.T("灰紫  ·  上一拍翻转痕迹",r.Right-166,hy+3,12.1,"#D2BBEF",true,0,156);
            }
            if(i.Surface!=null){
                using var film=Paint.MaterialView();
                if(v.Inspecting){
                    if(storage is {} anchored&&v.ExposesGate&&r.Height>=350)StoragePins(i,anchored,v,new(r.Left,r.Top+32,r.Width,r.Height-109));
                    v.MeasureHud(i,r);
                    if(ShowOverlays){SectionAnnotations(i,v,r);ProcessHud(i,v,r);}
                    return (v.ProcessColor?"工艺观赏":v.Plain?"原色":"教学着色")+"    /    "+v.Level;
                }
                if(storage is {} lens){
                    if(m.Chip is {} placed)StorageMarks(i,lens,v,placed,r);
                    StoragePins(i,lens,v,r);StorageCompass(i,lens,v,r);v.MeasureHud(i,r);
                    return StoragePhase(lens);
                }
                if(v.Pair is {} pair&&ShowOverlays)PairHud(i,q,v,r,pair);
                else if(showPinLabels&&v.PinLabels&&!v.Plain)TerminalCallouts(i,v,r);
                else if(showIdentifiers&&space!=SpaceMode.Full&&!v.Plain&&!v.Ruler&&v.Tour==null)GateCaption(i,v,r);
                if(ShowOverlays&&showLensTools)DeviceHud(i,q,v,r);
                v.MeasureHud(i,r);
                if(ShowOverlays)VolumeHud(i,q,v,r);
                if(ShowOverlays)ShowLoadSites(i,q,v,r);
                FaultTourHud(i,v,r);
            }
            if(v.Tour is {} guide)return $"差异叠加    /    主程序保持 C{C.Cycle}    ·    T{guide.Result.Device}    /    {(v.Plain?"材料原色":"金色为当前物理网，紫色为采样输出，青色为沿途网")}    ·    仅绘制当前芯片内的网";
            if(!showIdentifiers)return v.Plain?"材料原色  ·  "+v.Level:v.Level+"    /    "+TraceExplanation(q);
            string state=m.Fet is {} t&&m.Chip is {} c?$"T{m.DeviceId}   {t.Type}   G={SwitchSurvey.Symbol(m.Local(c)[t.Gate])}   {DeviceStatus(m,c,t)}":"";
            return $"3D   /   {(v.Plain?"材料原色    /    ":"")}{v.Level}     ·     {m.D.Key.ToUpperInvariant()}     {state}     /     {v.World.Profile.Name} 高度模型";
        }catch(Exception e)when(e is InvalidOperationException or IOException or InvalidDataException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException){
            if(App.Testing||App.TestName=="--observe-journey")throw;
            volumeProblem=e.Message;gpu?.Dispose();gpu=null;volume?.Close();volume=null;
        }
        i.T("三维视图不可用",r.X+24,r.Y+20,16,Gold,true);
        i.T(volumeProblem??"设备初始化失败",r.X+24,r.Y+51,12.5,Sub,false,0,r.Width-47);
        var btn=new Rect(r.X+24,r.Y+98,148,33);
        i.Rect(btn.X,btn.Y,btn.Width,btn.Height,Teal,6);i.T("返回 GDS 平面图",btn.X+19,btn.Y+7,13,Mint,true);
        i.Target(btn,"space-fallback",VolumeToggle,"保留当前时钟与版图选择");
        return "3D 暂停 · 可切换至平面图";
    }
    static string DeviceStatus(Micro m,Placement c,Device t){
        var bits=m.Local(c);
        return bits[t.Gate] is not (0 or 1)?"未定":t.Conducts(bits)?"导通":"截止";
    }
    void VolumeHud(Ink i,QuadSet q,VolumeScene v,Rect r){
        var a=v.Camera;var m=q.Inside;
        double x=r.X+8,y=r.Y+8;
        bool wide=r.Width>=655,full=space==SpaceMode.Full;
        // Primary commands stay close to the lens. Overflow opens on the
        // side opposite the projected gate, independently of the layer mask.
        var menu=new List<(string Name,string Key,Action Call,bool Active,string Tip)>();
        var panel=LightMode?Alpha(PaperPane,.96):"#EC1D2226";
        var edge=LightMode?PaperEdge:"#435059";
        var front=LightMode?PaperText:"#D5DBDE";
        var selected=LightMode?PaperNav:"#A7D5F9";
        if(QuietStage)y+=44;
        double available=r.Right-82;
        void Item(string label,string key,Action call,bool active,string tip,double w,bool secondary=false){
            if(secondary||x+w>available){
                menu.Add((label,key,call,active,tip));return;
            }
            Cell(label,key,call,active,tip,new Rect(x,y,w,27));x+=w+1;
        }
        void Cell(string label,string key,Action call,bool active,string tip,Rect b,bool row=false){
            bool hot=i.Over(b);
            i.Rect(b.X,b.Y,b.Width,b.Height,hot||active?(LightMode?PaperSelection:"#304453"):panel,1.5);
            if(active)i.L(b.Left+5,b.Bottom-1,b.Right-5,b.Bottom-1,selected,1.7);
            i.T(label,row?b.Left+9:b.X+b.Width/2,b.Y+(b.Height-18)/2,12.25,active?selected:front,active,0,b.Width-(row?16:3),row?0:.5);
            i.Target(b,"space-volume-"+key,()=>{
                if(key!="more")v.More=false;
                if(key!="layers")v.Panel=false;
                call();scene.InvalidateVisual();
            },tip,caption:label);
        }
        if(!showLensTools){
            if(r.Width>198&&r.Height>104){
                var slot=new Rect(x,y,76,27);
                if(r.Width>=239)Cell("工艺观赏","process",ToggleProcess,false,ProcessTip,new(slot.Right+56,slot.Y,80,27));
                Cell("工具  ›","unfold",()=>showLensTools=true,false,"展开三维工具。Ctrl+9 可管理面板。",slot);
                Cell(v.Plain?"恢复":"原色","plain",()=>v.Plain=!v.Plain,v.Plain,"切换材料与数字标记",new(slot.Right+2,slot.Y,52,27));
            }
            if(v.Panel)VolumeLayers(i,v,r);
            return;
        }
        if(full||r.Height>142){
            bool narrow=r.Width<480;
            Item("工艺观赏","process",ToggleProcess,false,ProcessTip,74);
            Item("全片","all",()=>{q.ShowLocal=false;q.Chase=false;v.AllDependencies=true;v.Whole();},v.Tier==0,"完整裸片 · Home",45,narrow);
            if(m.Probe!=null)Item(v.Probe==null?"探针版":"核心","pads",()=>{
                q.ShowLocal=q.Chase=false;v.FitProbe(v.Probe==null);
            },v.Probe!=null,"包含被动焊盘、引出线及过孔的 GDS。原点保持在核心左下角。",57,!wide);
            x+=wide?7:2;
            Item("接线","path",()=>SelectStudy(v,Specimen.Wiring),v.View==Specimen.Wiring,"沿 G 的真实接触逐层查看本单元的连线",46);
            Item("器件","gate",()=>SelectStudy(v,Specimen.Device),v.View==Specimen.Device,"单管特写与对应扩散触点",46);
            Item("剖面","cut",()=>SelectStudy(v,Specimen.Cross),v.Section!=0,"C 穿过栅心沿源漏剖切，再按复原。拖动小图或 Shift + 滚轮调切面",46);
            if(v.CanReturn)Item("返回","restore",()=>v.ReturnPose(),false,"恢复镜头、切面、最高层和图层开关",46);
            x+=wide?7:2;
            Item((v.Ceiling<0?"自动 ":"")+v.HeightLabel+" ▾","layers",()=>v.Panel=!v.Panel,v.Panel,"切换高度与制造层 · L",v.Ceiling<0?93:66);
            Item("测距","measure",v.ToggleRuler,v.Ruler,"拾取两点。Shift + 点击吸附到图形角点 · M",47);
            Item(v.Plain?"恢复":"原色","plain",()=>v.Plain=!v.Plain,v.Plain,"隐藏信号染色与端子标识，保留原始几何。",47);
            Item("Z "+a.Gain.ToString("0.##")+"×","gain",()=>a.Gain=a.Gain switch{1=>2,2=>5,5=>10,_=>1},a.Gain!=1,"只改变显示比例，测距保持原始坐标",59);
            if(m.Probe is {} probe&&probe.Sites.TryGetValue(m.Net,out var pins)){
                var pin=pins.FirstOrDefault(p=>p.Id==q.ActivePad)??pins[0];
                Item($"P{pin.Id:D3}","site",()=>FocusPad(v,pin),q.ActivePad==pin.Id,pin.Name+" · 对准这条网的焊盘",58);
            }
            Item("查找器件   Ctrl F","find",VolumeSearch,false,"晶体管编号、单元名称或物理坐标",130,true);
            Item("端子标注   G","ends",()=>TogglePinLabels(v),v.PinLabels,"按真实边界标注端子",120,true);
            Item("同栅互补管   Ctrl G","pair",()=>PairSheet(q),v.Pair!=null,"核对同一单元内直接接到两条电源轨的同栅输出支路",138,true);
            Item("垂直俯视","plan",()=>{a.Pitch=0;a.Yaw=0;},a.Pitch==0,"垂直观察，拖动倾斜",88,true);
            Item("三维图例","legend",()=>VolumeLegend(q,v),false,"区分所选器件、同网、数据依赖、翻转和导通",99,true);
            Item("收起三维工具","fold",()=>showLensTools=false,false,"按工具或 Ctrl+9 再次展开",102,true);
            Item("材料与参数","source",()=>VolumeNotes(v),false,"材料来源、近似范围和渲染设备",98,true);
            x=Math.Min(r.Right-70,x+6);
            Cell("工具  ▾","more",()=>v.More=!v.More,v.More,"三维图例、端子、俯视、器件查找和工艺说明",new(x,y,61,27));
            if(v.More){
                double hLimit=Math.Max(44,r.Height-48);int cols=Math.Min(3,Math.Max(1,(int)Math.Ceiling(menu.Count*27/hLimit)));
                int rows=(menu.Count+cols-1)/cols;
                double w=Math.Min(r.Width-16,cols*149),xx=r.Right-w-8,yy=r.Top+39;
                if(m.Mos>=0&&m.Chip is {} c){
                    var gate=c.DeviceBox(m.Mos);
                    if(a.Project(gate.X,gate.Y,v.World.Profile[6].Top).X>ChartCenter(r).X)xx=r.X+8;
                }
                double h=Math.Min(hLimit/rows,29);
                i.Rect(xx,yy,w,rows*h+6,panel,2,edge);
                for(int n=0;n<menu.Count;n++){
                    var e=menu[n];
                    Cell(e.Name,e.Key,e.Call,e.Active,e.Tip,new(xx+3+(n/rows)*(w-6)/cols,yy+3+(n%rows)*h,(w-6)/cols-1,h),true);
                }
            }
        }
        double floor=r.Bottom-(QuietStage?85:31);
        if(r.Height>115){
            double target=(r.Width<540?63:80)/a.Px,power=Math.Pow(10,Math.Floor(Math.Log10(target))),scaled=target/power;
            double nm=(scaled>=5?5:scaled>=2?2:1)*power,px=nm*a.Px;
            i.Rect(r.X+9,floor,px+101,23,panel,2);
            i.L(r.X+18,floor+12,r.X+18+px,floor+12,front,1.55);
            foreach(double h in new[]{0.0,px})i.L(r.X+18+h,floor+8,r.X+18+h,floor+16,front,1.2);
            i.T(Nm(nm),r.X+27+px,floor+3,11.8,front,true,1,78);
            string tag=v.Tier==2?$"{(v.Cutaway?"局部显层":v.Level)}  ·  Z {a.Gain:0.##}× {(a.Gain==1?"原比例":"教学缩放")} · 近似":v.Level;
            if(v.Section>0)tag=(v.Section==1?"Y ":"X ")+Um(v.Cut)+" μm  ·  "+tag;
            if(r.Width>410&&v.Pair==null){
                double len=Math.Min(v.Section>0?310:232,r.Width-px-148);
                i.Rect(r.Right-len-9,floor,len,23,panel,2);
                i.T(tag,r.Right-len/2-9,floor+3,11.8,v.Tier==2?selected:front,true,0,len-9,.5);
            }
        }
        if(v.Panel)VolumeLayers(i,v,r);
    }
    void VolumeLayers(Ink i,VolumeScene v,Rect r){
        double w=Math.Min(356,r.Width-14),x=r.Left+8,y=r.Top+42;
        double h= Math.Min(250,r.Height-49);
        if(h<105){i.T("放大窗口或按 F11 查看图层",x,y,12,Gold,true);return;}
        if(v.M.Chip is {} camCell&&v.M.Mos>=0){
            var sr=camCell.DeviceBox(v.M.Mos);
            if(v.Camera.Project(sr.X,sr.Y,v.World.Profile[6].Top).X<r.X+r.Width*.5)x=r.Right-w-8;
        }
        var frame=new Rect(x,y,w,h);i.Rect(x,y,w,h,"#FA101E2B",7,Line2);
        i.Target(frame,"space-volume-panel",()=>{v.Panel=false;scene.InvalidateVisual();},"选择制造层");
        double step=(h-9)/7;
        void Choice(int n,int row,int col,int span,string text,bool on,Action go,string tip){
            var button=new Rect(x+5+col*(w-10)/4,y+5+row*step,span*(w-10)/4-3,step-3);
            bool hot=i.Over(button);
            i.Rect(button.X,button.Y,button.Width,button.Height,on?Teal:hot?Line2:"#162738",4);
            i.T(text,button.X+button.Width/2,button.Y+button.Height/2-9,Math.Min(12.1,Math.Max(10,step*.49)),on?Mint:Sub,true,0,button.Width-3,.5);
            i.Target(button,"space-film-"+n,()=>{go();scene.InvalidateVisual();},tip,caption:text);
        }
        Choice(100,0,0,2,v.Ceiling<0?"随倍率剥层":"锁定 "+v.HeightLabel,v.Ceiling<0,()=>v.Ceiling=v.Ceiling<0?v.VisibleTop:-1,"手动显示制造层时，锁定当前高度");
        Choice(101,0,2,1,"全开",false,()=>{v.Ceiling=18;v.Mask=VolumeStack.All;},"显示所有已建模实体");
        Choice(102,0,3,1,"收起",false,()=>v.Panel=false,"收起图层面板");
        var films=new (string Label,int K)[]{("衬底",23),("N 阱",0),("扩散",4),("体接触",5),("沟道",25),("栅介质",26),("多晶硅",6),("Licon",7),
            ("LI1",8),("Mcon",9),("M1",10),("V1",11),("M2",12),("V2",13),("M3",14),("V3",15),("M4",16),("V4",17),("M5",18),("绝缘",24),("N+ 区",1),("P+ 区",2)};
        Choice(103,6,2,2,"有源区特写",false,()=>{
            if(v.M.Mos<0){Notify("先选择一只晶体管");return;}
            v.PinLabels=false;TogglePinLabels(v);
        },"按 G 显示当前器件的栅极、源漏及体端");
        foreach(var (idx,item) in films.Index()){
            int z=item.K;
            int cap=z is 26?6:z is 25 or 1 or 2?4:z>18?0:z;
            bool enabled=Films.Show(v.Mask,z)&&v.VisibleTop>=cap;
            Choice(z,idx/4+1,idx%4,1,item.Label,enabled,()=>{
                int level=v.VisibleTop;
                if(v.Ceiling<0||cap>level){
                    for(int j=level+1;j<=18;j++)v.Mask&=~(1u<<j);
                    if(level<6)v.Mask&=~(1u<<26);
                }
                v.Ceiling=Math.Max(level,cap);
                v.Mask=enabled?v.Mask&~(1u<<z):v.Mask|(1u<<z);
            },item.Label+"  ·  "+(enabled?"隐藏":"显示"));
        }
    }
    void VolumeNotes(VolumeScene v){
        var q=v.World.Profile;
        var panel=Sheet("三维工艺与标尺","横向以 GDS 数据库的 1 nm 为单位。高度参考面是有源区顶面 Z = 0。显示颜色用于区分材料和信号。",720,714);
        DocLine(panel,"渲染设备",v.Hardware+(v.ReducedLight?"  ·  轻量光照，停稳时保留完整几何与拾取":""),Mint);
        DocLine(panel,"工艺观赏","Ctrl+I 原地查看工艺。滑动标尺剥层，滚轮微调 1 nm，Shift 加滚轮微调 0.1 nm。C 通过当前栅心剖切。复原会还原先前的图层开关。",Ice);
        DocLine(panel,"光学范围","反光、介质衰减和配色用于分清几何关系，没有拟合实测折射率或指定真实金属成分。介质为表面到剥层高度的光学近似，剖切可见填充侧壁。");
        if(v.Register is {} snap)DocLine(panel,"采样图例",StorageLegend(snap,v.M.Trace??TraceView.Dependency),Gold);
        if(v.Trail is {} route){
            DocLine(panel,"栅极连接",route.GateName+"  ·  "+string.Join(" → ",route.Levels.Select(DeviceEvidence.Layer))+"。"+route.Connection+"。仅按单元内部同一节点、图形相交及接触层类型追踪，不用邻近金属代替。",Ice);
            DocLine(panel,"观察方式","接线仅保留栅网接触和相关上层。器件仅保留最近接触，G 单独露出源漏。L 锁定最高层后显示完整周边。剖面沿源漏方向穿过栅心。返回可恢复先前层和相机。");
            if(v.Register==null)DocLine(panel,"数字开关","金边圈出管子，浅蓝为相同栅网。依赖为青绿，翻转用橙色上升和蓝色下降，导通用青色 N 管与紫色 P 管。G=1 代表数字高电平，导通不提供电流读数。");
        }
        if(v.M.Probe is {} r)DocLine(panel,"被动探针版",$"{r.Pads.Length} 个焊盘，{r.Shapes.Length:N0} 块外圈金属及通孔，来自 {r.Library}。核心左下角是原点，探针版偏移为 ({r.DX}, {r.DY}) nm。外围仅有无源连接和 GDS 76/20 开口，未加入 I/O 缓冲、ESD 或封装寄生。探针版 GDS {r.Hash[..16]}。",Ice);
        if(!string.IsNullOrEmpty(v.M.ProbeRemark))DocLine(panel,"探针版",v.M.ProbeRemark,Gold);
        DocLine(panel,"可见尺度",v.Level+$"。本帧提交 {v.Count:N0} 个实例。远景合并来自同一份 GDS 的掩膜，近景按位置加载实际单元和走线。");
        DocLine(panel,"当前坐标",$"X {v.Camera.X/1000:0.###} μm，Y {v.Camera.Y/1000:0.###} μm，俯仰 {v.Camera.Pitch:0.#}°，Z 显示增益 {v.Camera.Gain:0.##}×。");
        SheetLink(panel,"高度模型  ·  "+q.Name,"切换 Magic 提取高度与 KLayout D25 教学高度。两者使用相同的 GDS 平面坐标和晶体管编号。",()=>{v.ChangeHeights();CloseSheet();scene.InvalidateVisual();});
        DocLine(panel,"技术文件",q.File+"   ·   "+q.Sha256[..16],Ice);
        foreach(var (model,p) in v.Process.Oxides)DocLine(panel,model,p.EquivalentNm.ToString("0.###")+" nm  ·  TT 栅氧等效厚度，已核对 "+p.Bins+" 个模型档。");
        DocLine(panel,"真实版图","器件栅窗、植入掩膜、阱区、接触和走线取自本版 GDS。栅氧取紧凑模型的 TOXE，等效厚度不能作为实物量测。",Mint);
        DocLine(panel,"示意与近似","仅截取近表面 1.5 μm 硅体，沟道画成 2 nm 界面标记。掺杂区按掩模和有源区着色，介质只表现隔离与层间填充。未模拟浓度、反型深度、耗尽区与晶圆实际厚度。",Gold);
        DocLine(panel,"操控","拖动旋转，Shift 拖动或中键拖动平移。滚轮围绕指针缩放。剖切后 Shift 滚轮移动切面，Ctrl 滚轮调整 Z 增益。按 M 可取两点测距，Shift + 点击吸附矩形角点。按 U 切回二维版图。");
        DocLine(panel,"标记","依赖按单元与网，翻转按信号的前后电平，导通按 MOS 栅极判定。金色为所选器件或线网。光照与材质为可视化着色，未估算发光或温度。");
    }
    void VolumeSearch(){
        if(volume is not {} v||quad==null)return;
        var m=v.M;
        var p=Sheet("定位到芯片内","输入 T 管号、P 焊盘号、实例名或以 μm 为单位的 X Y 坐标，原点在核心左下角。当前版图 "+m.D.Report.Top+"，有效管号 1 至 "+Dotted(m.D.Report.Transistors)+"。",618);
        var t=new TextBox{Text=m.DeviceId>0?"T"+m.DeviceId:"",FontSize=16,FontFamily=Fixed,Foreground=B(Bright),Background=B(Bg),
            BorderBrush=B(Line2),CaretBrush=B(Mint),Padding=new Thickness(12,8,12,8)};
        var info=Txt("GDS    "+m.D.Report.Gds[..20],12,Dim,false,true);
        void Find(){
            string s=t.Text.Trim();
            if(!VolumeFind(v,s)){info.Text="没有找到匹配的器件、实例或片内坐标。";info.Foreground=B(Gold);return;}
            CloseSheet();scene.InvalidateVisual();
        }
        p.Children.Add(t);p.Children.Add(info.Margin(0,12));
        p.Children.Add(Btn("定位",Find,"search",accent:true).Margin(0,12));
        t.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){Find();e.Handled=true;}};
        t.Loaded+=(_,_)=>{t.Focus();t.SelectAll();};
    }
    bool VolumeFind(VolumeScene v,string s){
        v.CancelZoom();var m=v.M;int cell,mos=-1;
        if(s.Length>1&&s[0] is 'p' or 'P'&&int.TryParse(s[1..],out int padId)&&m.Probe is {} probe&&padId>0&&padId<=probe.Pads.Length){
            FocusPad(v,probe.Pads[padId-1]);return true;
        }
        if(Regex.IsMatch(s,@"^[Tt]?\d+$")&&int.TryParse(s.TrimStart('T','t'),out var n)){
            cell=m.D.LocateDevice(n);if(cell<0)return false;
            mos=n-m.D.Chips[cell].FirstDevice;
        }else if(!m.D.ByName.TryGetValue(s,out cell)&&!m.D.ByName.TryGetValue(s.ToUpperInvariant(),out cell)){
            var split=Regex.Split(s,@"[\s,，]+");
            if(split.Length!=2||!double.TryParse(split[0],out var x)||!double.TryParse(split[1],out var y)||
                !double.IsFinite(x)||!double.IsFinite(y))return false;
            x*=1000;y*=1000;
            var bounds=v.Camera.Extent;
            if(x<bounds.Left||y<bounds.Bottom||x>=bounds.Right||y>=bounds.Top){
                if(m.Probe is not {} frame||x<frame.Bounds.Left||y<frame.Bounds.Bottom||
                    x>=frame.Bounds.Right||y>=frame.Bounds.Top)return false;
                v.FitProbe(true);
            }
            v.Camera.X=x;v.Camera.Y=y;v.Camera.Z=0;v.Camera.Span=5200;
            v.Ceiling=-1;v.Panel=false;
            v.Chase=false;v.Section=0;return true;
        }
        QuadChoose(cell,mos);v.ResetStudy();v.Ceiling=-1;v.Mask=VolumeStack.All;v.Section=0;
        v.Target(cell,mos,mos>=0);return true;
    }
    void FocusPad(VolumeScene v,PadSite pin){
        if(quad==null)return;
        v.Panel=false;
        quad.ShowLocal=quad.Chase=false;
        QuadChoose(-1,net:pin.Net,pad:pin.Id,chase:false);
        v.Pad(pin);scene.InvalidateVisual();
    }
    string? VolumeTip(Point point){
        if(volume is not {} v||v.Hit(point) is not {} item)return null;
        var b=item.Prism;var m=v.M;
        string tip=v.World.Label(b);
        var at=v.Position(point,item);
        if(item.Site>=0&&v.Probe is {} probe){
            string name=item.Site==0?"探针引出线":$"P{item.Site:D3}    "+probe.Pads[item.Site-1].Name;
            tip=name+"    ·    "+tip+"\n"+(item.Net<2?m.D.Nets[item.Net]+"   ·   供电":"被动焊盘版 GDS   "+probe.Hash[..12]);
        }
        bool prior=storage?.CompareOld==true;
        if(prior)tip="沿前快照    /    "+tip;
        if(item.Cell>=0){
            var c=m.D.Chips[item.Cell];var state=m.Local(c,prior);tip+="   /   "+c.Name+"   "+c.M.Name;
            if(b.Mos>=0){
                var t=c.M.Mos[b.Mos];
                string gate=state[t.Gate] is not (0 or 1)?"未定":t.Conducts(state)?"导通":"截止";
                tip+="\nT"+(c.FirstDevice+b.Mos)+"   "+t.Type+"   G="+SwitchSurvey.Symbol(state[t.Gate])+"   "+gate+"    "+t.Model+"\n"+PinData(c,t,state);
            }
            var edges=v.Connections(item);
            if(edges.Length!=0){
                int node=edges[0].Node;
                tip+="\n"+m.S.Node(c,node)+" = "+SwitchSurvey.Symbol(state[node]);
                foreach(var edge in edges)tip+="\n"+EdgeLabel(c,edge);
                if(edges.Length>1)tip+="\n共享扩散区，单击选择相邻器件。";
            }
            tip+="\n"+PathLabel(m,item.Cell);
        }
        if(item.Net>1)tip+="\n"+m.D.Nets[item.Net]+"  =  "+(prior?m.Old:m.V)[item.Net];
        tip+=$"\nX {at.X/1000:0.####} μm     Y {at.Y/1000:0.####} μm";
        if(b.Material!=MaterialTag.Projection)
            tip+=$"\n图形 {Nm(b.XY.Width)} × {Nm(b.XY.Height)}    Z {b.Bottom:0.###} … {b.Top:0.###} nm（模型）";
        if(v.Ruler)tip+="\n点击取点，Shift + 点击吸附图形角点";
        return tip;
    }
    void VolumeTap(Point point,bool twice){
        CancelEndpoint();
        if(volume is not {} v)return;
        if(storage!=null)StopTravel();
        if(v.More){v.More=false;scene.InvalidateVisual();return;}
        if(v.Hit(point) is not {} item)return;
        if(v.Ruler){v.Mark(point,item,Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));scene.InvalidateVisual();return;}
        if(storage is {} sample){
            if(item.Cell==sample.Here&&item.Prism.Mos>=0)PickStorageDevice(item.Prism.Mos,twice);
            else Notify("请点选这枚触发器的栅区，或点左侧的开关。");
            return;
        }
        if(item.Site>=0&&v.Probe is {} ring){
            var sites=ring.Sites[item.Net];
            var pad=item.Site>0?ring.Pads[item.Site-1]:sites.Length==1?sites[0]:null;
            if(twice&&pad!=null)FocusPad(v,pad);
            else{
                QuadChoose(-1,net:item.Net,pad:pad?.Id??0,chase:false);v.Chase=false;
                if(quad!=null)quad.Chase=false;
                if(pad!=null)Notify($"P{pad.Id:D3}   {pad.Name}   ·   "+(pad.Supply?"公共电源网络":"已锁定同网端点，点击「器件」进入片内"));
            }
            scene.InvalidateVisual();return;
        }
        var ends=v.Connections(item);
        if(ends.Length>0){PickDiffusion(v,item,ends,twice);return;}
        int j=item.Cell;var b=item.Prism;
        if(item.Net>=2&&j<0)j=ActiveTerminal(v.M,item.Net);
        if(j<0)return;
        if(b.Material==MaterialTag.Projection&&v.M.D.Chips[j].M.Mos.Length==0){
            var p=v.Camera.At(point);v.Camera.X=p.X;v.Camera.Y=p.Y;v.Camera.Span=Math.Min(42000,v.Camera.Span*.16);v.Chase=false;scene.InvalidateVisual();return;
        }
        int node=b.Node;
        if(node<0&&b.Mos>=0&&b.Material==MaterialTag.Gate)node=v.M.D.Chips[j].M.Mos[b.Mos].Gate;
        QuadChoose(j,b.Mos,item.Net,chase:false,node:node);v.Chase=false;
        if(twice)v.Target(j,b.Mos,b.Mos>=0);
        scene.InvalidateVisual();
    }
    void VolumeDrag(Vector delta){
        CancelEndpoint();
        if(volume is not {} v)return;
        if(storage!=null)StopTravel();
        drift=false;orbit.Stop();ClearTrail();v.Chase=false;
        v.Motion(true);v.CancelZoom();
        if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)||Mouse.MiddleButton==MouseButtonState.Pressed)v.Camera.Shift(delta);
        else v.Camera.Orbit(delta);
        scene.InvalidateVisual();
    }
    void VolumeScroll(Point pt,double d){
        CancelEndpoint();
        if(volume is not {} v)return;
        if(storage!=null)StopTravel();
        drift=false;orbit.Stop();ClearTrail();var cam=v.Camera;v.Chase=false;
        if(Keyboard.Modifiers.HasFlag(ModifierKeys.Control))cam.Gain=Math.Clamp(cam.Gain*Math.Pow(1.16,d),.5,16);
        else if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)&&v.Section!=0)
            v.Cut=Math.Clamp(v.Cut+(int)(Math.Max(1,cam.Span*.016)*d),v.Section==1?cam.Extent.Bottom:cam.Extent.Left,v.Section==1?cam.Extent.Top:cam.Extent.Right);
        else {
            var hit=v.Hit(pt);
            double z=hit is {} h?v.Position(pt,h).Z:cam.Z;
            if(reduceMotion||storage is {Motion:not StorageMotion.Smooth}){v.CancelZoom();cam.Scroll(pt,d,z);}
            else v.Zoom(pt,d,z);
        }
        scene.InvalidateVisual();
    }
}

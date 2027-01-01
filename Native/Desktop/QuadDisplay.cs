using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void QuadDraw(Ink i){
        var q=quad;
        if(q==null||Glass==null||q.Main!=Glass){
            i.T("未载入物理数据",24,24,17,Gold,true);i.T(MissingDie,24,56,13,Sub);return;
        }
        var m=q.Inside;
        if(storage is {} study){DrawStorage(i,q,study);return;}
        bool dense=i.H<500||i.W<950;
        double gap=dense?4:6,stripe=dense?31:35;
        double read=m.Wave==null&&i.H>=330&&i.W>427&&space!=SpaceMode.Stack?(dense?28:31):0;
        double guide=GuideHeight(i);
        double ribbon=stripe+(m.Wave==null?read:44)+guide;
        i.Rect(0,0,i.W,i.H,Chrome);
        Array.Clear(q.Frames);
        if(space==SpaceMode.Full){FullStudy(i,q);return;}
        if(i.W<340||i.H-ribbon<156)return;
        StudyBar(i,q,dense,stripe);
        if(space==SpaceMode.Stack){SpatialStack(i,q,ribbon);return;}
        LayoutStudy(i,ribbon+gap,gap);
        foreach(int k in Enumerable.Range(1,4).OrderBy(k=>k==lead?1:0)){
            var slot=boxes[k];if(slot.Width<32||slot.Height<45)continue;
            bool smallView=space==SpaceMode.Lead&&lead!=k;
            double w=slot.Width,h=slot.Height,x=slot.X,y=slot.Y;
            bool compact=w<420||h<210;
            double header=smallView?23:dense||compact?27:31,footer=smallView||h<148?0:dense?22:25;
            string color=Nav;
            var body=new Rect(x+1,y+header,w-2,h-header-footer);
            q.Frames[k]=body;
            bool front=space==SpaceMode.Lead?lead==k:quadActive==k;
            i.Rect(x,y,w,h,Pane,0,smallView&&i.Over(slot)?color:Line);
            if(front)i.Rect(x,y+3,2,header-6,Nav);
            i.T("0"+k,x+10,y+header/2-9,12.7,color,true,1);
            string title=k switch{1=>q.CarrierOn?"载板与裸片":m.Probe!=null?"裸片与焊盘":"裸片总览",2=>q.Distribution?"模块分布":area==Area.Cache?"组与替换":"数据通路",3=>q.Diagram?"Logisim":"门级连接",_=>"器件与版图"};
            if(space==SpaceMode.Pair)title+="  ▾";
            i.T(title,x+35,y+header/2-10,smallView?12.4:dense?13.2:14.1,Bright,true,0,Math.Max(26,w-62));
            var head=new Rect(x,y,Math.Min(w,space==SpaceMode.Pair?133:116),header);
            if(space==SpaceMode.Pair){
                int side=k==leftPair?1:2;
                i.Target(head,"space-pair-"+k,()=>{selectSide=selectSide==side?0:side;scene.InvalidateVisual();},"选择这一侧要看的层级");
            }else i.Target(head,"space-head-"+k,()=>SetSpace(SpaceMode.Lead,k),"把这一层作为主视图",()=>SetSpace(SpaceMode.Full,k));
            double right=x+w-6;
            void Button(string text,string id,string hint,Action call,bool picked=false){
                double bw=text.Length<3?41:text.Length<5?67:86;
                if(right-bw<head.Right-2)return;
                right-=bw;
                var rect=new Rect(right,y+3.5,bw-3,header-7);
                bool over=i.Over(rect);
                if(over||picked)i.Rect(rect.X,rect.Y,rect.Width,rect.Height,picked?Alpha(color,.12):Line2,4);
                i.T(text,right+(bw-3)/2,y+header/2-9,12.2,picked?color:over?Bright:Sub,true,0,bw-6,.5);
                i.Target(rect,"quad-"+k+"-"+id,()=>{quadActive=k;call();},hint,caption:text);
            }
            if(smallView){
                i.T("↗",x+w-10,y+3,13,Sub,true,0,16,1);
                // Read the committed selection only. The whole miniature stays
                // a single "promote view" target, including this caption.
                if(showIdentifiers&&w>166){
                    string tag="";
                    if(k==3&&q.Diagram){
                        var map=Atlas;var page=map.Here;
                        var part=ChartSelection(page);
                        tag=map.NoSymbol?page.ExtensionGate>=0?"扩展图":"无独立符号":
                            map.Elsewhere!=null?map.Elsewhere.Name+" ↗":
                            page.Kind is ChartKind.Logic or ChartKind.Cell?page.Name:
                            part==null?"":IsSystemPart(part)?part.Name:Book[part.Parent].Title(part);
                        if(page.Tapped&&page.Lane>=0)tag+=" ["+page.Lane+"]";
                        if(map.ModuleOpen&&map.Browser is {} b)tag=ModuleTitle(b.Current.Name);
                    }
                    if(k==4&&q.Inside.Fet!=null)tag="T"+q.Inside.DeviceId;
                    if(k==2&&q.Choice!=null)tag=q.Choice.Label;
                    if(k==1&&q.Outside.Chip is {} site)tag=site.Name;
                    if(tag.Length!=0)i.T(tag,x+w-30,y+3,11.8,Gold,true,k==4?1:0,w-127,1);
                }
            }
            else{
                Button("调试","open","打开此层的独立调试视图",()=>QuadOpenTier(k));
                if(k==2&&area==Area.Cpu&&m.Wave==null)Button("依据","why","检查本拍原图请求、最终使能和上次采样",()=>ExplainEdge());
                if(k==2)Button(q.Distribution?"通路":"分布","regions","实际模块放置、跨区线网、导通与翻转统计 · Ctrl + M",()=>Modules(),q.Distribution);
                if(k==4)Button(inVolume(q)?"2D":"3D","depth","切换实体与平面掩膜 · U",VolumeToggle,inVolume(q));
                if(k==4&&!inVolume(q))Button(q.ShowLocal?"看整片":"看单元","closeup","在实际全景和当前标准单元之间定位",()=>{
                    if(q.ShowLocal){QuadFit(4);return;}
                    if(q.Inside.Chip==null){Notify("先从版图或门级连接选中一个实例");return;}
                    q.ShowLocal=q.Chase=true;q.Inside.Mask=Films.Local;q.Inside.DeviceMode=true;QuadFocusInside(q);
                    scene.InvalidateVisual();
                },q.ShowLocal);
                if(k==3)Button(q.Diagram?"看门级":"看原图","link","在实际单元连接与对应的 Logisim 图之间切换",()=>{
                    ChartToggle();
                },q.Diagram);
                if(k==1)Button("归属","membership","按实际坐标描出模块分布，和执行活动分开",()=>{q.Membership=!q.Membership;scene.InvalidateVisual();},q.Membership);
                if(k==1&&m.Substrate!=null)Button(q.CarrierOn?"裸片":"载板","cover","切换定制 LGA 顶视投影与实际探针版裸片",()=>{
                    q.CarrierOn=!q.CarrierOn;scene.InvalidateVisual();
                },q.CarrierOn);
                if(k==2&&!q.Distribution&&area==Area.Cpu&&C.Piped)Button(q.StageOnly?"本级":"五级","scope","切换数据通路的本级依赖和全流水依赖",SwitchWindow,q.StageOnly);
                if(k==2&&ContainsAdder)Button("进位","carry","聚焦片内加法器第 15 位的实际进位输出 C16",()=>{
                    int j=QuadCarry(m,15);
                    if(j>=0){QuadChoose(j);if(q.Diagram){ChartFromPhysical(Atlas,q);q.Block=Atlas.Here.Block;}}
                });
                if(IsPathPane(q,k)){
                    if(space==SpaceMode.Lead)Button("看原图","original","在 03 Logisim 中放大查看接线 · Ctrl + L",OpenOriginal);
                    if(right-head.Right>76)i.T("自动适配",head.Right+3,y+header/2-8,11.8,Dim,false,0,67);
                }
                // Other panes grow camera commands inward on focus or pointer entry.
                else if(front||k==4||i.Over(slot)){
                    Button("适应","fit","复原本窗的视角",()=>QuadFit(k));
                    Button("旋转","turn","旋转本窗 90°。Shift + 滚轮可微调",()=>QuadRotate(k,90));
                }
            }
            i.Clip(body);
            i.Rect(body.X,body.Y,body.Width,body.Height,k is 1 or 4?"#0B1619":"#0A141E");
            string text="";
            if(smallView){
                double scale=Math.Min(1,Math.Min(body.Width/310,body.Height/156));
                i.Transform(new Matrix(scale,0,0,scale,body.X,body.Y));
                var mini=new Ink(i.D,body.Width/scale,body.Height/scale,i.Dpi);
                DrawStudyContent(mini,q,k,new Rect(0,0,mini.W,mini.H));
                i.Pop();
                i.Target(slot,"space-thumb-"+k,()=>SetSpace(SpaceMode.Lead,k),"切换主视图，保留本窗相机和当前指令");
            }else text=DrawStudyContent(i,q,k,body);
            i.Pop();
            i.L(body.Left,body.Top,body.Right,body.Top,Line);
            if(footer>0){
                i.L(body.Left,body.Bottom,body.Right,body.Bottom,Line);
                i.T(text,x+11,body.Bottom+(dense?3:5),dense?11.6:12.4,k==4?Lilac:Sub,false,0,w-20);
            }
        }
        if(space==SpaceMode.Lead)StudyDock(i,q);
        if(read>0)ReadingBar(i,q,stripe,read);
        if(guide>0)GuideStrip(i,q,ribbon-guide,guide);
        ChoosePane(i);
    }
    static void DrawField(Ink i,Micro m,Lens v,int focus){
        var pic=m.Expose(v,focus);
        var mat=new Matrix(1/v.P.PixelsPerNm,0,0,-1/v.P.PixelsPerNm,v.P.Left,v.P.Top);
        mat.Append(m.ToScreen);
        i.Transform(mat);
        i.D.DrawImage(pic,new(0,0,pic.PixelWidth,pic.PixelHeight));i.Pop();
        i.Poly(m.Corners(new(0,0,m.D.Width,m.D.Height)),"","#B8AA82",1);
    }
    static string QuadLevel(Micro m,int n){
        if(n<0)return "—";
        return !HasReference(m)||m.Old[n]==m.V[n]?m.V[n].ToString():$"{m.Old[n]}→{m.V[n]}";
    }
    string QuadNetHue(Micro m,int n){
        if(n<0)return Dim;
        if(m.Trace==TraceView.Toggle)return HasReference(m)&&m.Old[n]!=m.V[n]?m.V[n]==1?UpTint:DownTint:Dim;
        if(m.Trace==TraceView.Conducting)return Sub;
        return (m.S.Depend[n]&DisplayMask)!=0?DependencyShade(m.S.Depend[n]):"#6E879F";
    }
    string QuadOutside(Ink i,QuadSet q,Rect box){
        var m=q.Outside;var ring=m.Ring;
        bool list=ShowPinList&&box.Width>343&&box.Height>=130;
        double split=box.Right-(list?Math.Min(262,box.Width*.445):0);
        var field=new Rect(box.X+8,box.Y+7,split-box.X-16,box.Height-14);
        m.Frame(field);
        i.Clip(new(box.X,box.Y,split-box.X,box.Height));
        using(var material=MaterialView()){
        var chipMap=PlacementFocus(q);var screen=m.ToScreen;
        if(q.CarrierOn&&m.Substrate is {} model){
            DrawContactPlan(i,m,model,q.Package,field);
            var frame=model.Frame;
            double scale=800d/model.Side;
            screen=new Matrix(scale,0,0,-scale,400+scale*(frame.DX-frame.Side/2),400-scale*(frame.DY-frame.Side/2));
            screen.Append(q.Package.Transform);
        }
        else{
            DrawField(i,m,m.FieldOfView(false),MicroStage(m));
            if(ring!=null)DrawRing(i,m,ring);
        }
        PaintSites(i,q,chipMap,screen);
        if(m.Chip is {} c){
            var b=c.Bounds;
            var at=screen.Transform(new Point(b.X,b.Y));
            if(stackDrawing)linkTo[1]=at;
            i.Circle(at.X,at.Y,6,"",Bg,3.6);i.Circle(at.X,at.Y,6,"",Bright,1.4);
            i.L(at.X-10,at.Y,at.X+10,at.Y,Bright);i.L(at.X,at.Y-10,at.X,at.Y+10,Bright);
        }
        SiteKey(i,q,chipMap,field,screen);
        }
        i.Pop();
        var contacts=QuietStage&&box.Height>250?new Rect(box.X,box.Y+42,box.Width,box.Height-94):box;
        if(list)ContactTable(i,q,new(split,contacts.Y,box.Right-split,contacts.Height));
        PinTableHandle(i,contacts,list);
        if(m.Wave!=null)return QuadEventSummary(q);
        if(q.CarrierOn&&m.Substrate is {} lga)return $"LGA   {lga.Pins.Length}   /   {lga.Side/1e6:0.##} mm   ·   透视底面触点   ·   点中心进入裸片";
        if(stackDrawing){
            var format=ring==null?"核心 GDS":"探针版 GDS  ·  "+Nm(ring.Side);
            return format+"   /   "+(HasReference(m)?m.S.Toggles.ToString("N0")+" 条核心网翻转":"首帧，无前样本");
        }
        return (ring==null?"核心 GDS":"探针版 GDS  ·  "+Nm(ring.Side))+"     /     "+(HasReference(m)?m.S.Toggles.ToString("N0")+" 条核心网翻转":"首帧 · 无前样本")+"   ·   白色准星定位所选单元";
    }
    string QuadSilicon(Ink i,QuadSet q,Rect box){
        if(inVolume(q))return DrawVolume(i,q,box);
        var m=q.Inside;
        m.Frame(new(box.X+5,box.Y+4,box.Width-10,box.Height-8));
        var v=m.FieldOfView(false);
        DrawField(i,m,v,MicroStage(m));
        if(m.Chip is {} c){
            var b=c.Bounds;
            var pt=m.ToScreen.Transform(new Point(b.X,b.Y));
            if(stackDrawing){var rr=m.Mos>=0?c.DeviceBox(m.Mos):b;linkTo[4]=m.ToScreen.Transform(new Point(rr.X,rr.Y));}
            if(b.Width*m.Scale<12)i.Circle(pt.X,pt.Y,7,"",Gold,1.6);
            else i.Poly(m.Corners(b),"",Gold,1.25);
            if(m.Scale>=.023&&q.ShowLocal){
                var state=m.Local(c);
                for(int j=0;j<c.M.Mos.Length;j++){
                    var tx=c.M.Mos[j];var d=c.DeviceBox(j);bool pick=j==m.Mos;
                    var fill=pick?"#FFE59A":tx.P?"#FFC18D":"#76EBCF";
                    i.Poly(m.Corners(d),"","#C90C1622",pick?4.7:2.4);
                    i.Poly(m.Corners(d),"",fill,pick?2.55:1);
                    if(d.Width*m.Scale>=10&&d.Height*m.Scale>22){
                        var k=m.ToScreen.Transform(new Point(d.X,d.Y));
                        double width=d.Width*m.Scale>18?25:16;
                        bool on=tx.Conducts(state);
                        i.Rect(k.X-width/2,k.Y-9,width,18,pick?fill:"#DF081620",3,on?fill:Line2);
                        string label=(tx.P?"P":"N")+(width>=23?(j+1).ToString():"");
                        i.T(label,k.X,k.Y-8,11.2,pick?Bg:fill,true,1,width,.5);
                    }
                }
            }
        }
        double len=1;
        while(len*m.Scale<38)len*=10;
        if(len*m.Scale>182)len/=5;else if(len*m.Scale>87)len/=2;
        double x=box.X+12,y=box.Bottom-14;
        i.Rect(x-5,y-12,len*m.Scale+86,24,"#DE091820",4);i.L(x,y,x+len*m.Scale,y,Bright,1.5);
        foreach(var a in new[]{x,x+len*m.Scale})i.L(a,y-3,a,y+3,Bright,1.25);
        i.T(Nm(len),x+len*m.Scale+9,y-8,11.2,Sub,true,1);
        if(m.Fet is {} t&&m.Chip is {} home){
            string gating=m.S.Node(home,t.Gate);
            string state=t.Conducts(m.Local(home))?"导通":"截止";
            return $"T{m.DeviceId}  ·  {t.Type}   {t.Id}    /    G  {gating} = {(m.Channel(home,t.Gate)<0?"Z":m.Channel(home,t.Gate))}    /    {state}    ·    {t.Rect.Height} × {t.Rect.Width} nm";
        }
        return m.Chip!=null?m.Chip.M.Name+"    /    "+PathLabel(m,m.Cell):$"{m.D.Report.Transistors:N0} 只 MOS    /    {m.D.Report.Nets:N0} 条网";
    }
    string? QuadHint(Point point){
        if(quad is not {} q)return null;
        if(space==SpaceMode.Stack){int plate=StudyAt(point);return plate>0?viewTitles[plate]+"   /   单击放大":null;}
        int k=q.At(point);
        if(k==4&&HasVolume)return VolumeTip(point);
        if(k is not (1 or 4))return null;
        var m=q.Photo(k);
        if(!m.Field.Contains(point))return null;
        if(k==1&&q.CarrierOn){
            int id=PlanHit(q,point);
            if(id==0)return "点选裸片查看探针 GDS，双击放大此区域";
            if(id<0)return null;
            var pad=m.Ring!.Pads[id-1];
            return $"{PadLabel(pad)}    {pad.Name}    ·    {QuadLevel(m,pad.Net)}\n点选查看同一信号的门和器件，双击放大焊盘";
        }
        var a=InspectPoint(m,point,Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        if(a.Pad>0&&m.Ring?.Pads[a.Pad-1] is {} p)return $"{PadLabel(p)}   ·   {p.Name} = {QuadLevel(m,a.Net)}\n点选可跟踪到相连的驱动或接收单元";
        if(a.Cell>=0){
            var c=m.D.Chips[a.Cell];
            if(a.Mos>=0){
                var tx=c.M.Mos[a.Mos];
                return $"T{c.FirstDevice+a.Mos}  ·  {tx.Type}  ·  {tx.Id}   {(tx.Conducts(m.Local(c))?"导通":"截止")}\n{c.Name}   {c.M.Name}\n{PathLabel(m,a.Cell)}\n双击放大此沟道";
            }
            return c.Name+"   "+c.M.Name+"\n"+PathLabel(m,a.Cell);
        }
        return a.Net>=0?m.D.Nets[a.Net]+" = "+QuadLevel(m,a.Net):null;
    }
    void QuadTap(Point point,bool twice){
        if(quad is not {} q)return;
        int k=q.At(point);if(k==0)return;quadActive=k;
        if(storage!=null&&k!=4)return;
        if(k==4&&HasVolume){VolumeTap(point,twice);return;}
        if(k==1&&q.CarrierOn){PlanTap(q,point,twice);return;}
        if(k is 1 or 4){
            var m=q.Photo(k);
            if(!m.Field.Contains(point))return;
            bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            var a=InspectPoint(m,point,ctrl);
            bool local=m.Scale>=.01||ctrl||a.Cell<0;
            int net=local?a.Net:-1;
            if(ctrl&&net>=0)QuadChoose(-1,net:net,pad:a.Pad,chase:false);
            else QuadChoose(a.Cell,a.Mos,net,a.Pad,chase:k==1);
            if(twice){
                if(a.Pad>0&&m.Ring!=null)m.FrameBox(m.Ring.Pads[a.Pad-1].Window);
                else if(a.Cell>=0){
                    var c=m.D.Chips[a.Cell];
                    m.FrameBox(a.Mos<0?c.Bounds.Expand(100):c.DeviceBox(a.Mos).Expand(440));
                    if(k==4){q.ShowLocal=true;q.Chase=false;m.Mask=Films.Local;m.DeviceMode=true;}
                }else m.ScaleAt(point,2);
            }
        }
        scene.InvalidateVisual();
    }
}

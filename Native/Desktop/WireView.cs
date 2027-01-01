using ChipLab.Silicon;
using System.Windows.Media.Imaging;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static (int Net,int Internal) WhichLink(Micro m){
        if(m.Net>=0)return (m.Net,-1);
        if(m.Chip is Placement c){
            if(m.Node>=c.Nets.Length)return(-1,m.Node);
            if(m.Fet is Device t){
                if(t.Gate>=c.Nets.Length)return(-1,t.Gate);
                if(c.PinNet(t.Gate)>1)return(c.PinNet(t.Gate),-1);
            }
            foreach(int q in c.M.OutPins)if(c.Nets[q]>=2)return(c.Nets[q],-1);
        }
        return(-1,-1);
    }
    static bool HasLink(Micro m){
        var (net,node)=WhichLink(m);
        return net>=2||node>=0;
    }
    static string LandingText(Micro m,Conductor g,Landing a){
        if(a.IsPort)return "核心端子  "+g.Terminal!.Name;
        if(a.IsPad)return PadLabel(g.Probe!.Sites[g.Net].Single())+"    "+g.Terminal!.Name;
        return a.Title(m.D);
    }
    static string LandingLevel(Micro m,Conductor g,Landing a){
        if(a.Cell<0)return a.IsPad?"无独立延时值":SignalText(m,g.Net);
        var c=m.D.Chips[a.Cell];
        return Electrodes(m,c,a.Node);
    }
    static string LandingNote(Micro m,Conductor g,Landing a){
        if(a.IsPad)return "无源焊盘    /    仅验证物理连通";
        if(a.IsPort)return g.Terminal!.Kind+"    /    核心时序边界";
        var c=m.D.Chips[a.Cell];
        string role=c.M.InPins.Contains(a.Node)?"输入":c.M.OutPins.Contains(a.Node)?"输出":"内部";
        string type=a.Side switch {'G'=>"栅极",'S'=>"源极",'D'=>"漏极",_=>"引脚"};
        if(a.Mos>=0){
            var t=c.M.Mos[a.Mos];type=t.Type+"  "+type+"  ·  "+(t.Conducts(m.Local(c))?"导通":"截止");
        }
        return c.M.Name+"   /   "+role+"   /   "+type;
    }
    void VisitLanding(Micro m,Conductor g,Landing a){
        CloseSheet();m.Angle=0;m.Trace=null;
        if(a.IsPad){OpenPad(m,g.Probe!.Sites[g.Net].Single());return;}
        if(a.IsPort){OpenTerminal(m,g.Terminal!);return;}
        m.DeviceMode=true;m.Mask=Films.Local;
        LockGlass(m,a.Cell,a.Mos,g.Net,a.Node,zoomIn:true);
    }
    void BindWire(Micro m,MaskWalk edge,bool detail){
        var g=edge.Graph;
        var a=edge.Start;
        CloseSheet();m.Angle=0;m.Mask=Films.Main;m.Trace=null;m.LayerMenu=false;
        m.Probing=g.Probe!=null;m.DeviceMode=false;
        var pick=a.Cell>=0?a:edge.Finish;
        var box=g.Extent(edge.Path);
        if(detail&&edge.Step>=0){
            var s=g.Tiles[edge.Step];
            box=s.Box.Expand(470);
            m.DeviceMode=s.Layer<=9;
        }
        m.FrameBox(box.Expand(250),.74);
        m.AutoPick=false;following=false;m.Select(Math.Max(-1,pick.Cell),-1,g.Net,g.Node);m.Wire=edge;
        inspectorScroll.ScrollToHome();SetToolbar();Sync();
    }
    void WireInspector(Micro m,MaskWalk edge){
        var g=edge.Graph;
        Pair("物理连线",g.Name,Mint,true,"点击继续沿线追踪",WireView);
        Pair("起点",LandingText(m,g,edge.Start),Ice,true,LandingNote(m,g,edge.Start),()=>VisitLanding(m,g,edge.Start));
        Pair("终点",LandingText(m,g,edge.Finish),Ice,true,LandingNote(m,g,edge.Finish),()=>VisitLanding(m,g,edge.Finish));
        if(edge.Step>=0){
            var q=g.Tiles[edge.Step];var a=Stencil.Masks[q.Layer];
            Pair($"第 {edge.Cursor+1} / {edge.Path.Length} 段",a.Name+"   "+a.Gds,Gold);
            TextLine(a.Note);
        }
        Dual("‹   上一段","下一段   ›",
            ()=>BindWire(m,edge with{Cursor=Math.Max(edge.Cursor-1,0)},true),
            ()=>BindWire(m,edge with{Cursor=Math.Min(edge.Cursor+1,edge.Path.Length-1)},true));
        Dual("沿线追踪 · B","退出高亮",WireView,()=>{m.Wire=null;Sync();});
    }
    void WireView()=>WireView(null);
    void WireView(MaskWalk? resume){
        if(!RealLayer||Glass is not Micro m)return;
        ShowWire(m,resume,null);
    }
    void ShowWire(Micro m,MaskWalk? resume,LoopRoute? route){
        Stop();
        var d=m.D;
        var (net,node)=WhichLink(m);
        resume??=m.Wire;
        if(resume==null&&net<2&&node<0){Notify("请选择一条信号、单元内部节点或 MOS 电极。电源网不分支追踪。");return;}
        Conductor g=resume?.Graph??(node>=0?Conductor.Inside(d,m.Chip!,node):
            new Conductor(d,net,m.Ports?.Terminals.FirstOrDefault(p=>p.Net==net),m.Probe));
        if(g.ComponentCount!=1||g.OpenCuts!=0){Notify("通孔或金属连接不完整，停止追踪。");return;}
        if(g.Ends.Count<2){Notify(g.Name+" 仅有一个电极，没有另一端可追踪。");return;}
        net=g.Net;
        int src=net>=2?d.Driver[net]:-1;
        bool Current(Landing p)=>p.Cell>=0&&p.Cell==m.Cell&&p.Mos==m.Mos;
        bool Output(Landing p)=>p.Cell>=0&&p.Cell==src;
        int Rank(Landing p){
            if(p.Cell==-2&&src<0)return 0;
            if(p.Cell==-1&&src<0)return 1;
            if(Output(p)&&Current(p))return 0;
            if(Output(p))return p.Mos>=0&&d.Chips[p.Cell].M.Mos[p.Mos].Conducts(m.Local(d.Chips[p.Cell]))?1:2;
            if(net<0&&Current(p))return 0;
            return p.Side is 'S' or 'D'?3:4;
        }
        var entries=g.Ends.OrderBy(Rank).ToArray();
        Landing first=resume?.Start??entries[0];
        Landing second=resume?.Finish??entries.Where(p=>p!=first).OrderBy(p=>Current(p)?0:p.IsPad&&src>=0?1:
            p.Side=='G'&&!Output(p)?2:p.IsPort&&src>=0?3:p.Side is 'D' or 'S'&&!Output(p)?4:5).First();
        int index=resume?.Cursor??-1;
        bool enlarged=false;
        int[] path=g.Path(first,second);
        if(path.Length==0){Notify("找不到贯通两个端点的导体。");return;}
        bool compact=ActualWidth<1170;
        double height=Math.Clamp(ActualHeight-516,249,363);
        void Visit(Landing at){
            if(route!=null)VisitBitLanding(route,at);
            else VisitLanding(m,g,at);
        }
        string subject=route==null?"沿真实布线追踪":d.Key+"   /   "+BitName(route.Bit)+"   ·   "+route.Port+"    C"+C.Cycle;
        var sheet=Sheet(subject+"    /    "+g.Name,route?.Note??"",1130);
        if(route!=null){
            var selector=new WrapPanel();sheet.Children.Add(selector.Margin(0,0,0,9));
            foreach(var pin in bitPins)selector.Children.Add(Btn(pin,()=>TraceBit(route.Owner,route.Bit,pin),
                tip:PinUse(pin),accent:pin==route.Port).Margin(0,0,5,2));
            if(route.Count>1){
                var prev=Btn("上条网",()=>TraceBit(route.Owner,route.Bit,route.Port,route.Index-1));
                var next=Btn("下条网",()=>TraceBit(route.Owner,route.Bit,route.Port,route.Index+1));
                prev.IsEnabled=route.Index>0;next.IsEnabled=route.Index+1<route.Count;
                selector.Children.Add(prev.Margin(7,0,4,2));selector.Children.Add(next.Margin(0,0,4,2));
            }
            selector.Children.Add(Btn("回到写回对照",CloseSheet,tip:"保留当前位、时钟和预测").Margin(8));
        }
        var heads=GridOf([-1,12,-1],[0]);sheet.Children.Add(heads);
        var left=new StackPanel();var right=new StackPanel();
        heads.Add(Box(left,"#10242B","#2C4B53",8,new(12,8,11,8)));
        heads.Add(Box(right,"#111F30","#31485D",8,new(12,8,11,8)),2);
        var summary=GridOf([-1,0],[0]);sheet.Children.Add(summary.Margin(0,11,0,9));
        var totals=summary.Add(Txt("",12.7,Bright,true));
        var delay=summary.Add(Txt("",12.2,Ice,false,true),1);
        var body=GridOf([-1,14,compact?267:329],[height]);
        sheet.Children.Add(body);
        var pic=body.Add(new Sketch{InvalidateOnMove=true});
        var list=new Sketch{Height=path.Length*32,InvalidateOnMove=true};
        var scroll=body.Add(new ScrollViewer{Content=list,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto},2);
        var hints=GridOf([-1,0],[0]);
        sheet.Children.Add(hints.Margin(0,8));
        var legend=Row();
        foreach(var (text,hue) in new[]{("所选导体",Mint),("孔","#FFF0AC"),("当前段","#FF9960"),("同网其他分支",Ice)})
            legend.Children.Add(Txt("●  "+text,11.7,hue,true).Margin(0,0,16));
        hints.Add(legend);
        var scale=hints.Add(Txt("",11.8,Sub,false,true),1);
        var caption=Txt("",13,Bright,true);
        var summaryLine=Para("",12,Sub);
        sheet.Children.Add(caption.Margin(0,10,0,3));sheet.Children.Add(summaryLine);
        var ops=new WrapPanel();
        sheet.Children.Add(ops.Margin(0,12));
        sheet.Children.Add(Para("按几何连通选择经过图形数最少的一条路。段序不表示传播时间、电流方向或本拍发生了翻转。※ 代表 SDF 文件按 1 ps 精度记录为零。",12,Dim).Margin(0,9));
        if(g.Net>=2)GetDelays(m);
        MaskWalk Active()=>new(g,first,second,path,index);
        void PairCard(StackPanel target,bool start){
            target.Children.Clear();
            var ep=start?first:second;
            int at=Array.IndexOf(entries,ep);
            var bar=GridOf([0,-1,0,5,0],[0,0]);
            bar.Add(Txt(start?"A":"B",15,start?Mint:Ice,true,true).Margin(0,4,12));
            var label=bar.Add(Txt(LandingText(m,g,ep),13.3,Bright,true,true).Margin(0,4,4),1);
            label.ToolTip=ep.Cell<0?g.Name:PathLabel(m,ep.Cell);
            var note=bar.Add(Txt(LandingNote(m,g,ep)+"    "+LandingLevel(m,g,ep),11.9,Sub).Margin(0,2),0,1,5);
            note.ToolTip=note.Text;
            void Move(int step){
                do at=(at+step+entries.Length)%entries.Length;
                while(entries[at]==(start?second:first)||route!=null&&(entries[at].Cell!=ep.Cell||entries[at].Node!=ep.Node));
                if(start)first=entries[at];else second=entries[at];
                path=g.Path(first,second);index=-1;enlarged=false;
                scroll.ScrollToTop();Update();
            }
            // In an R8 trace, constrain alternate landings to the exact
            // selected pin. Other fanout cells must not silently change it.
            foreach(int dir in new[]{-1,1}){
                var b=bar.Add(Btn(dir<0?"‹":"›",()=>Move(dir),tip:"更换"+(start?"起点":"终点")+"    "+(at+1)+" / "+entries.Length),dir<0?2:4);
                b.Padding=new(9,2,9,3);
                b.IsEnabled=route==null?entries.Length>2:entries.Any(p=>p!=ep&&p!=(start?second:first)&&p.Cell==ep.Cell&&p.Node==ep.Node);
                if(route!=null)b.ToolTip="只在当前引脚的实际落点间切换";
            }
            target.Children.Add(bar);
        }
        Lens? lens=null;
        void MoveTo(int j,bool focus=false){
            index=j;enlarged=focus;
            if(j>=0){
                if(j*32<scroll.VerticalOffset)scroll.ScrollToVerticalOffset(j*32);
                else if((j+1)*32>height+scroll.VerticalOffset)scroll.ScrollToVerticalOffset((j+1)*32-height);
            }
            Update();
        }
        void Update(){
            PairCard(left,true);PairCard(right,false);
            var active=Active();
            if(route!=null&&overlay!=null)overlay.Tag=active;
            int holes=path.Count(j=>g.Tiles[j].Via);
            totals.Text=$"{g.Ends.Count} 个端点    ·    所选 {path.Length} / {g.Tiles.Count} 块图形    ·    {holes} 个接触孔与通孔";
            delay.Text="";
            if(g.Net>=2&&m.Timing is {} timing){
                var end=second;
                if(end.Cell<0||!d.Chips[end.Cell].M.InPins.Contains(end.Node))end=first;
                if(end.Cell>=0&&Array.IndexOf(d.Chips[end.Cell].M.InPins,end.Node) is int input&&input>=0){
                    int corner=m.Corner>=0?m.Corner:Array.FindIndex(timing.Header.Corners,v=>v.Id.StartsWith("nom_tt_"));
                    if(corner>=0){
                        var z=timing.Arc[corner][timing.First[end.Cell]+input];
                        delay.Text=$"SDF  {timing.Header.Corners[corner].Short}   至 {(end==first?"A":"B")} 输入   ↑ / ↓   {z.WireLabel} ps"+(z.WireUp==0||z.WireDown==0?"  ※":"");
                        delay.ToolTip="SDF 从核心驱动引脚到此接收引脚的互连延时。与起终点的选择次序无关，未包含探针焊盘负载。※ 表示文件记录为零，SDF 的精度是 1 ps，实际互连仍有寄生参数。";
                    }
                }
            }
            var r=(enlarged&&index>=0?g.Tiles[active.Step].Box:g.Extent(path)).Expand(enlarged?680:450);
            int width=compact?942:1280,h=676;
            double zf=Math.Min((width-86d)/r.Width,(h-78d)/r.Height);
            var view=new Projection(width,h,r.X-width*.5/zf,r.Y+h*.5/zf,zf);
            if(lens==null||lens.P!=view)lens=new Lens(d,view,Films.Main,g.Probe);
            lens.ShowWalk(active);
            var bitmap=Optics.Image(lens);
            scale.Text=$"视野  {Um(view.Bounds.Width)} × {Um(view.Bounds.Height)} μm";
            pic.Draw=i=>{
                var a=new Rect(0,0,i.W,i.H);
                i.Rect(0,0,i.W,i.H,"#07131B",5,Line);
                double f=Math.Min((i.W-2)/width,(i.H-2)/h);
                double u=(i.W-width*f)*.5,v=(i.H-h*f)*.5;
                i.D.DrawImage(bitmap,new Rect(u,v,width*f,h*f));
                for(int j=0;j<path.Length;j++){
                    int slot=j;
                    var e=g.Tiles[path[j]];
                    var q=e.Box;
                    var target=new Rect(u+f*view.X(q.Left),v+f*view.Y(q.Top),f*zf*q.Width,f*zf*q.Height);
                    var t=Rect.Intersect(a,Rect.Inflate(target,2,2));if(t.IsEmpty)continue;
                    string detail=$"{slot+1}   {Stencil.Masks[e.Layer].Name}   ·   {q.Width} × {q.Height} nm";
                    if(i.Over(t))i.Rect(t.X,t.Y,t.Width,t.Height,"",1,Gold);
                    i.Target(t,"physical-link-"+j,()=>MoveTo(slot),detail+"   /   双击放大",()=>MoveTo(slot,true));
                }
                if(active.Step>=0){
                    var b=g.Tiles[active.Step].Box;
                    double cx=u+f*view.X(b.X),cy=v+f*view.Y(b.Y);
                    i.Circle(cx,cy,8,"","#FF9960",1.3);
                }
                void Flag(Landing p,string name,string color,bool upper){
                    double x=u+f*view.X(p.X),y=v+f*view.Y(p.Y);
                    if(x<6||x>i.W-6||y<6||y>i.H-6)return;
                    double y1=Math.Clamp(y+(upper?-23:23),11,i.H-11);
                    i.Circle(x,y,4,"",color,1.4);
                    i.L(x,y+(upper?-4:4),x,y1,color,1);
                    i.Circle(x,y1,9.5,"#04121A",color,1.2);
                    i.T(name,x,y1-8,11.7,color,true,1,16,.5);
                    i.Target(new(x-10,y1-10,20,20),"wire-end-"+name,()=>Visit(p),LandingText(m,g,p)+"    放大端点");
                }
                Flag(first,"A",Mint,true);Flag(second,"B",Ice,false);
            };
            pic.InvalidateVisual();
            list.Height=32*path.Length;
            list.Draw=i=>{
                for(int j=0;j<path.Length;j++){
                    int slot=j;var e=g.Tiles[path[j]];var b=e.Box;
                    double y=j*32;
                    var t=new Rect(0,y,i.W-3,30);bool on=j==index;
                    i.Rect(0,y,t.Width,t.Height,on?"#344042":i.Over(t)?Lift:j%2==0?"#0F1A25":"#121F2C",4,on?"#836448":null);
                    string ink=on?"#FFB582":e.Via?"#FFF0AC":Mint;
                    i.T((j+1).ToString("D2"),8,y+6,12,Sub,false,1,34);
                    i.Rect(41,y+11,8,8,MaskColor(e.Layer),e.Via?4:1);
                    i.T(Stencil.Masks[e.Layer].Name,57,y+6,12.4,ink,true,1,66);
                    i.T($"{b.Width} × {b.Height} nm",t.Right-8,y+6.4,11.9,on?Bright:Sub,false,1,t.Width-123,1);
                    i.Target(t,"wire-row-"+j,()=>MoveTo(slot,enlarged),Stencil.Masks[e.Layer].Note+"   双击放大",()=>MoveTo(slot,true));
                }
            };
            list.InvalidateVisual();
            if(index>=0){
                var piece=g.Tiles[path[index]];var layer=Stencil.Masks[piece.Layer];
                var b=piece.Box;
                string where=piece.Cell>=0?d.Chips[piece.Cell].Name:piece.External?"探针布线":"核心布线";
                caption.Text=$"第 {index+1} 段    {where}    /    {layer.Title}    {layer.Gds}    ·    ({Um(b.Left)}, {Um(b.Bottom)}) – ({Um(b.Right)}, {Um(b.Top)}) μm";
                summaryLine.Text=layer.Note;
            }else{
                caption.Text="同一导体连通区    /    "+(g.Local!=null?"单元内部":g.Probe!=null?"含独立探针外框":"核心物理版图");
                summaryLine.Text="点击右侧任意一段查看工艺层与实测坐标。双击放大，点击 A 或 B 查看对应端点。";
            }
            ops.Children.Clear();
            Button Act(string title,Action click,bool primary=false){
                var b=Btn(title,click,accent:primary);b.Padding=new(compact?8:12,6,compact?8:12,6);
                ops.Children.Add(b.Margin(0,0,7,4));return b;
            }
            Act("‹   上一段",()=>MoveTo(index-1,enlarged)).IsEnabled=index>0;
            Act("下一段   ›",()=>MoveTo(index+1,enlarged)).IsEnabled=index+1<path.Length;
            Act(enlarged?"整段视野":"放大此段",()=>MoveTo(Math.Max(index,0),!enlarged));
            Act("定位 A",()=>Visit(first)).IsEnabled=route==null||first.Mos>=0;
            Act("定位 B",()=>Visit(second),route!=null).IsEnabled=route==null||second.Mos>=0;
            if(route==null){
                if(g.Net>=2&&HasRc(m))Act("寄生参数  ·  E",()=>RcView(m,active));
                Act("在版图上高亮",()=>BindWire(m,active,enlarged),true);
            }
        }
        Update();
        if(index>0)scroll.ScrollToVerticalOffset(Math.Max(0,index*32-height*.5+18));
    }
}

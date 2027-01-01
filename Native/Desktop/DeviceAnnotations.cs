using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void DeviceHud(Ink i,QuadSet q,VolumeScene v,Rect field){
        v.Plan=Rect.Empty;
        if(v.Plain||v.Ruler||v.Panel||v.Tour!=null||v.Tier!=2||field.Width<365||field.Height<210||
           v.Trail is not {} route)return;
        var m=v.M;var c=route.Cell;var t=route.Fet;var a=v.Camera;var gate=route.Gate;
        var state=m.Local(c);string level=SwitchSurvey.Symbol(state[t.Gate]);
        double x=field.X+9,y=field.Top+43;
        bool big=field.Width>540&&field.Height>=305;
        bool full=space==SpaceMode.Full;
        bool hover=field.Contains(i.Pointer)&&v.Hit(i.Pointer) is {} hit&&hit.Cell==m.Cell;
        bool cut=v.Section>0;
        var center=a.Project(gate.X,gate.Y,v.World.Profile[6].Top);
        if(!field.Contains(center)&&!cut){
            // Keep a manually explored patch stationary, even if the selected
            // gate lives far away. Recentring is a separate, explicit action.
            if(!full||field.Contains(i.Pointer)){
                var d=center-ChartCenter(field);
                string arrow=Math.Abs(d.X)>Math.Abs(d.Y)?d.X>0?"→":"←":d.Y>0?"↓":"↑";
                var r=new Rect(x,y,167,27);
                i.Rect(r.X,r.Y,r.Width,r.Height,"#F01B2024",2,"#745E4A");
                i.T(arrow+"  定位 T"+m.DeviceId,r.X+10,r.Y+4,12.3,Gold,true,0,r.Width-14);
                i.Target(r,"space-volume-locate",()=>{v.LocateCurrent();scene.InvalidateVisual();},"平移到所选栅中心，保留倍率、角度和层开关");
            }
            return;
        }
        if((!full||hover)&&(v.View!=Specimen.Free||v.PinLabels||cut)){
            double w=Math.Min(field.Width*(big?.36:.66),291);
            double h=big?73:48;
            i.Rect(x,y,w,h,"#EF1B2024",3,"#645F717D");
            i.T($"T{m.DeviceId}   {t.Type}",x+10,y+5,13.3,Bright,true,1,w-79);
            bool known=state[t.Gate] is 0 or 1;
            bool on=t.Conducts(state);
            i.T(!known?"未定":on?"导通":"截止",x+w-10,y+5,12.5,known&&on?Mint:Sub,true,0,56,1);
            string read(int n)=>SwitchSurvey.Symbol(state[n]);
            string logic=$"G {level}    D {read(t.Drain)}    S {read(t.Source)}    B {read(t.Bulk)}";
            i.T(logic,x+10,y+26,12.1,Ice,true,1,w-16);
            string why=(!known?"栅电平未定":(t.P?"低":"高")+"电平导通")+" · 数字开关，非电流读数";
            string sourceLabel=m.Node>=0?string.Join("/",PinsOf(t).Where(p=>p.Node==m.Node).Select(p=>p.Tag)):"";
            if(m.Node>=0&&sourceLabel.Length==0)sourceLabel="同网";
            if(big)i.T(m.Node<0?why:sourceLabel+"  ·  "+(m.Net>=0?m.D.Nets[m.Net]:"内部 "+ChannelName(c.M,m.Node))+" = "+read(m.Node),x+10,y+48,11.9,m.Node>=0?Gold:Sub,m.Node>=0,0,w-15);
            string source=m.S.Node(c,t.Bulk);
            i.Target(new(x,y,w,h),"space-device-note",()=>DeviceLab(),c.Name+" / "+c.M.Name+
                "\n"+PinData(c,t,state)+"\nB  "+source+" · 体端可能接在远处。"+
                (route.Shared?"\n有共用扩散区，点击源漏可辨别相邻器件。":"")+
                (t.Drain==t.Source?"\nD、S 接在同一节点。":"\nD、S 沿用 SPICE 名称，不推定电流方向。")+"\n查看器件连接与开关实验");
            if(v.View==Specimen.Wiring&&big)WiringGuide(i,v,route,new(x,y+h+6),field);
            if(!cut&&v.PinLabels&&big){
                string body=c.M.Nodes[t.Bulk];int n=c.PinNet(t.Bulk);
                if(n>=0)body+=" / "+m.D.Nets[n];
                double bottom=field.Bottom-64;
                var desc=(route.Shared?"共用扩散区 · ":"")+(t.Drain==t.Source?"D/S 同网 · ":"")+"体端 "+body+"  "+read(t.Bulk);
                double width=Math.Min(298,field.Width*.5);
                i.Rect(x,bottom,width,25,"#DF1B2024",2);
                i.T(desc,x+9,bottom+4,11.6,Sub,false,0,width-16);
            }
        }
        if(cut&&big)CutPlan(i,v,route,field);
    }
    void WiringGuide(Ink i,VolumeScene v,DeviceEvidence route,Point origin,Rect field){
        var a=v.Camera;double x=origin.X,y=origin.Y;
        var pieces=route.Flight;
        double w=Math.Min(197,field.Width*.29),line=Math.Min(27,(field.Height-222)/pieces.Length);
        if(line<18)return;
        double h=line*pieces.Length+67;
        i.Rect(x,y,w,h,"#EF1B2024",3,"#645F717D");
        i.T("G   "+route.GateName,x+10,y+7,12.2,Gold,true,1,w-18);
        int no=0;
        foreach(var piece in pieces.Reverse()){
            int layer=piece.Layer;
            var r=new Rect(x+5,y+30+line*no++,w-10,line);
            bool on=layer<=v.VisibleTop&&Films.Show(v.Mask,layer),top=on&&layer==v.VisibleTop;
            if(i.Over(r)||top)i.Rect(r.Left,r.Top,r.Width,r.Height,i.Over(r)?"#485966":"#34434D",2);
            i.Circle(r.X+10,r.Y+line/2,3,on?(layer==6?Gold:Ice):Dim);
            i.T(DeviceEvidence.Layer(layer),r.X+22,r.Y+(line-18)/2,12.3,on?Bright:Dim,top,1,w-42);
            if(w>154)i.T(layer==v.VisibleTop?"当前":on?"剥至此层":"显示",r.Right-8,r.Y+(line-17)/2,11.3,top?Ice:Sub,false,0,66,1);
            i.Target(r,"space-connection-"+layer,()=>{
                v.Ceiling=-1;v.Step=layer;v.Mask=VolumeStack.All;scene.InvalidateVisual();
            },v.World.Label(piece)+$"\nX {piece.XY.X}  Y {piece.XY.Y} nm    Z {piece.Bottom:0.##} – {piece.Top:0.##} nm\n仅显示本段栅网到这一层，保持比例与镜头");
            if((top||i.Over(r))&&on){
                var pt=a.Project(piece.XY.X,piece.XY.Y,piece.Top);
                if(v.Hit(pt) is {} hit&&hit.Prism.Layer==layer&&(hit.Cell==route.Cell.Index&&hit.Prism.Node==route.Fet.Gate||hit.Cell<0&&route.GateNet>=2&&hit.Net==route.GateNet)){
                    var start=new Point(r.Right,r.Top+r.Height/2);
                    i.L(start,pt,"#AD0A0E12",2.8);i.L(start,pt,Ice,1.1);
                    i.Circle(pt.X,pt.Y,3.4,Ice,Bg,1.1);
                }
            }
        }
        string text=route.Connection;
        if(route.Peer>0&&route.Last==8)text="内部 LI1 · 接 T"+route.Peer;
        i.T(text,x+10,y+h-26,11.5,Sub,false,0,w-14);
        i.Target(new(x,y+h-31,w,31),"space-connection-help",()=>VolumeNotes(v),route.Connection+"。只显示单元内能连续核对的路径。其他上层已隐藏。");
    }
    void CutPlan(Ink i,VolumeScene v,DeviceEvidence p,Rect field){
        var c=p.Cell;var b=p.Gate;var cam=v.Camera;
        double w=field.Width<730?138:166,x=field.Right-w-10,y=field.Top+44;
        i.Rect(x,y,w,126,"#F1191F22",3,"#835A6D74");
        i.T(v.Section==1?"沿源漏  X →":"横向  Y ↑",x+9,y+6,11.7,Bright,true,0,w-70);
        var turn=new Rect(x+w-57,y+3,51,23);
        i.T("换向",turn.X+25,y+6,11.5,Ice,true,0,50,.5);
        i.Target(turn,"space-cut-turn",()=>{v.CutAt(3-v.Section);scene.InvalidateVisual();},"穿过当前栅极，切换 X 和 Y 方向");
        int size=Math.Max(590,b.Height);
        var area=v.PlanArea=new NmRect(b.X-size,b.Y-size*2/3,b.X+size,b.Y+size*2/3);
        var box=v.Plan=ChartFit(new(0,0,area.Width,area.Height),new(x+6,y+27,w-12,73));
        double X(int q)=>box.Left+(q-area.Left)*box.Width/area.Width;
        double Y(int q)=>box.Bottom-(q-area.Bottom)*box.Height/area.Height;
        i.Clip(box);i.Rect(box.X,box.Y,box.Width,box.Height,"#49535B");
        foreach(int k in new[]{4,6,7})foreach(var piece in v.World.Templates[c.MasterId]){
            if(piece.Layer!=k)continue;
            var r=c.Transform(piece.XY);if(!area.Touches(r))continue;
            string tint=k==7?"#CBD9E1":k==6?piece.Mos==p.Mos?Gold:"#AA886A":p.Fet.P?"#CD786C":"#3DAA9E";
            i.Rect(X(r.Left),Y(r.Top),X(r.Right)-X(r.Left),Y(r.Bottom)-Y(r.Top),tint);
        }
        double f=v.Section==1?Y(v.Cut):X(v.Cut);
        Point from=v.Section==1?new(box.Left,f):new(f,box.Top),to=v.Section==1?new(box.Right,f):new(f,box.Bottom);
        i.L(from,to,Bg,3.4);i.L(from,to,Bright,1.45);i.Pop();
        bool through=v.Section==1?v.Cut>b.Bottom&&v.Cut<b.Top:v.Cut>b.Left&&v.Cut<b.Right;
        i.T(through?"穿栅  ·  拖动切线":"切面在栅区外",x+w/2,y+103,11.4,through?Sub:Gold,false,0,w-6,.5);
        i.Target(box,"space-cut-plan",()=>v.MoveCut(scene.Pointer),"俯视单元内的实际掩模，光标拖动白色切线");
        if(!through||v.Section!=1||field.Height<340)return;
        var mid=cam.Project(b.X,v.Cut,0);if(!field.Contains(mid))return;
        // A leader belongs to the annotation layer. Never inflate the
        // physical dielectric or shift either side of the measured channel.
        double width=Math.Min(341,field.Width*.61);
        double lx=field.X+(field.Width-width)/2,ly=field.Bottom-88;
        var film=v.Process.Oxides[p.Fet.Model].EquivalentNm;
        string body=p.Fet.P?"N 阱":"P 型衬底";
        i.Rect(lx,ly,width,48,"#F31B2024",3,"#647C9096");
        i.T($"等效栅介质  {film:0.###} nm    /    沟道标记  2 nm",lx+width/2,ly+5,12.1,Ice,true,0,width-10,.5);
        i.T((p.Fet.P?"P+":"N+")+" 扩散区    ·    "+body+"    ·    高度近似",lx+width/2,ly+25,11.8,Sub,false,0,width-12,.5);
        if(Films.Show(v.Mask,VolumeStack.Oxide)&&v.VisibleTop>=6&&v.Hit(mid) is {} at&&at.Cell==c.Index&&at.Prism.Mos==p.Mos){
            Point p0=new(lx+width*.5,ly);
            i.L(p0,mid,"#AB11171C",2.6);i.L(p0,mid,Ice,1);i.Circle(mid.X,mid.Y,2.6,Ice,Bg);
        }
    }
}

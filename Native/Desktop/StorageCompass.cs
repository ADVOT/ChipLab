using ChipLab.Silicon;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // The viewfinder is screen furniture. Only the projected gate rectangles
    // are used for it; never issue a metal, channel or trace drawing command.
    static void Viewfinder(Ink i,Rect r,string ink,int kind,double opacity=1){
        if(opacity<=0)return;
        double x=r.Left,y=r.Top,w=r.Width,h=r.Height;
        if(kind==0||kind==2){
            i.Rect(x,y,w,h,"",2,Alpha("#08101A",.86*opacity),kind==0?4:3);
            i.Rect(x,y,w,h,"",2,Alpha(ink,opacity),kind==0?2.1:1.2);
            return;
        }
        double n=Math.Min(11,Math.Min(h,w)*.36);
        foreach(int u in new[]{0,1})foreach(int v in new[]{0,1}){
            double a=x+u*w,b=y+v*h,tx=a+n*(1-2*u),ty=b+n*(1-2*v);
            foreach(var (color,width) in new[]{("#EA0C151E",4.4),(ink,2.1)}){
                i.L(a,b,tx,b,color,width);i.L(a,b,a,ty,color,width);
            }
        }
    }
    static Rect LensBox(VolumeScene v,Placement c,int id){
        var r=GateJourney.Box(v.Camera,c.DeviceBox(id),v.World.Profile[6].Top);
        r.Inflate(Math.Max(5,(20-r.Width)/2),Math.Max(5,(22-r.Height)/2));
        return r;
    }
    void StorageMarks(Ink i,StorageStudy s,VolumeScene v,Placement c,Rect body){
        // Do not annotate a buried gate, a cut, the ruler, or material-only
        // imagery. The plan view is available separately at all scales.
        if(v.Tier<2||v.Plain||v.Section!=0||v.Ruler||!v.ExposesGate||v.VisibleTop!=6)return;
        if(s.Previous is {} old&&(old.Cell!=s.Here||old.Device!=s.Aim)&&s.Echo>0)
            Viewfinder(i,LensBox(v,v.M.D.Chips[old.Cell],old.Device),"#F2F6FC",2,s.Echo*.84);
        var box=LensBox(v,c,s.Selected);
        Viewfinder(i,box,Gold,0);
        if(s.Preview is {} target&&(target.Cell!=s.Here||target.Device!=s.Selected)){
            var dst=LensBox(v,v.M.D.Chips[target.Cell],target.Device);
            Viewfinder(i,dst,"#FFFFFF",1);
            if(!body.Contains(dst))return;
            double x=dst.Left+dst.Width*.5,y=dst.Top-28;
            if(y<body.Top+43)y=dst.Bottom+5;
            if(y>body.Bottom-23)y=dst.Top-28;
            x=Math.Clamp(x,body.Left+28,body.Right-28);
            i.Rect(x-24,y,48,22,"#F11B232D",2,"#EEF4FF");
            i.T("预览",x,y+2,12,"#FFFFFF",true,0,45,.5);
        }
    }
    static string PositionName(StorageStudy s,int id){
        var n=s.Net;
        int page=n.Page(id);
        var pair=n.MainPair(page);
        return id==pair.N||id==pair.P?Positions[page]:n.Role(id);
    }
    static string PlaceHint(StorageStudy s){
        if(s.Next is {} next&&next.Cell!=s.Here)return "预览    "+BitName(s.Bit)+"   ›   "+BitName(next.Bit);
        if(s.Aim>=0)return "预览    "+PositionName(s,s.Selected)+"   ›   "+PositionName(s,s.Aim);
        if(s.Previous is {} p){
            if(p.Cell!=s.Here)return BitName(p.Bit)+"   ›   "+BitName(s.Bit);
            string old=PositionName(s,p.Device),here=PositionName(s,s.Selected);
            if(old==here)return old+"    "+(s.Net.Tech.Mos[p.Device].P?"P   ›   N":"N   ›   P");
            return (s.Blind?"":"同刻    ")+old+"   ›   "+here;
        }
        if(s.Blind)return "04    /    "+PositionName(s,s.Selected);
        return (s.CompareOld?"沿前快照":s.HasEdge?"已采样":"观察位置")+"    /    "+PositionName(s,s.Selected);
    }
    void StorageCompass(Ink i,StorageStudy s,VolumeScene v,Rect body){
        if(v.M.Chip is not {} c||v.Inspecting||v.Ruler||body.Height<135)return;
        bool small=body.Width<528;
        var a=v.Camera;
        int next=s.Aim;
        Point Pos(int j)=>StoragePoint(v,c,j);
        bool Away(int id)=>id>=0&&!body.Contains(Pos(id));
        var remote=(s.Next!=null||s.Echo>0)&&next<0?s.Remote:null;
        bool outOfView=Away(s.Selected)||Away(next)||s.Earlier is {} last&&Away(last.Device);
        bool macro=v.Tier<2||v.VisibleTop!=6;
        bool draw=s.Map??(macro||outOfView||remote!=null||s.Moving?.Route.Kind==JourneyKind.Overview);
        double left=body.X+9,right=body.Right-9,y=body.Y+8;
        const string bg="#F0131C26",fg="#F0F5FA",rule="#9F81909F";
        void Button(double width,string title,string key,Action go,string tip,bool current=false){
            var r=new Rect(right-width,y,width,25);right=r.X-4;
            i.Rect(r.X,r.Y,width,25,current?"#FA324B61":i.Over(r)?"#EF324252":bg,3,current?Ice:rule);
            i.T(title,r.X+width*.5,y+4,12,fg,true,0,width-5,.5);
            i.Target(r,"storage-"+key,go,tip,caption:title);
        }
        Button(small?42:67,s.Motion==StorageMotion.Fixed?"固定":CanTravel(s)?small?"连续":"连续取景":"静态","motion",StorageOptions,
            "连续、静态或固定镜头 · Ctrl+9",s.Motion==StorageMotion.Fixed);
        Button(small?42:62,small?"全景":"四处同屏","group",()=>SelectStorageFrame(StorageFrame.Group),"看四处真实栅区 · Shift+Home");
        Button(small?39:56,small?"地图":"局部图","map",()=>{s.Map=!draw;scene.InvalidateVisual();},remote!=null?"俯视两位所在的触发器，显示实际相对位置":"按 GDS 坐标俯视同一触发器，可点选 28 个沟道",draw);
        double w=Math.Min(small?194:269,right-left-4);
        if(w>48){
            i.Rect(left,y,w,25,bg,3);
            i.T(PlaceHint(s),left+9,y+3,small?11.5:12.5,fg,true,0,w-14);
        }
        // A die-scale projection identifies a coordinate only. No device is
        // claimed to be resolved at this scale.
        if(macro&&body.Contains(Pos(s.Selected))){
            var loc=Pos(s.Selected);
            Viewfinder(i,new(loc.X-10,loc.Y-10,20,20),Gold,1);
            if(loc.Y+39<body.Bottom){
                i.Rect(loc.X-39,loc.Y+13,78,22,bg,2);
                i.T("单元位置",loc.X,loc.Y+15,12,Gold,true,0,74,.5);
            }
        }
        if(!draw||body.Height<144){
            if(Away(s.Selected)||Away(next)){
                var offset=Pos(Away(next)?next:s.Selected)-a.Center;
                string arrow=Math.Abs(offset.X)>Math.Abs(offset.Y)?(offset.X>0?"右侧":"左侧"):(offset.Y>0?"下方":"上方");
                var hint=new Rect(left,body.Bottom-31,165,24);
                i.Rect(hint.X,hint.Y,hint.Width,hint.Height,bg,3);
                i.T((Away(next)?"预览":"选中")+"在"+arrow+"画外  ·  定位",left+7,hint.Y+3,12,fg,true);
                i.Target(hint,"storage-away",()=>SelectStorageFrame(StorageFrame.Pair),"手动定位到所选管对");
            }
            return;
        }
        // North-up inset; unlike the 3D view, this never rotates. Use actual
        // transformed channel XY, including the cell's placement orientation.
        var bounds=remote==null?s.Net.All.Select(c.DeviceBox).Aggregate(GateJourney.Union):
            GateJourney.Union(c.Bounds,v.M.D.Chips[remote.Cell].Bounds);
        double wid=Math.Min(242,body.Width*.51),hei=Math.Min(122,body.Height-48);
        double scale=Math.Min((wid-22)/bounds.Width,(hei-43)/bounds.Height);
        // Preserve the inset corner across frames. Switch only if it would
        // cover an outgoing or incoming channel or its preview caption.
        Rect Corner(int k)=>new(k%2==0?left:body.Right-wid-9,k<2?body.Bottom-hei-9:body.Top+39,wid,hei);
        var guard=LensBox(v,c,s.Selected);guard.Inflate(23,29);
        var other=Rect.Empty;
        if((s.Preview??s.Previous) is {} pin){
            other=LensBox(v,v.M.D.Chips[pin.Cell],pin.Device);other.Inflate(28,32);
        }
        double Cost(int k){
            var r=Corner(k);
            return (guard.IntersectsWith(r)?100:0)+(other.IntersectsWith(r)?100:0)
                +(s.InsetCorner==k?0:2)+(k>=2?.5:0)+(k%2==(Pos(s.Selected).X>body.Left+body.Width*.5?0:1)?0:.1);
        }
        int corner=s.InsetCorner<0?0:s.InsetCorner;
        for(int k=0;k<4;k++)if(Cost(k)<Cost(corner))corner=k;
        s.InsetCorner=corner;
        var frame=Corner(corner);
        var map=new Rect(frame.Left+6,frame.Top+28,wid-12,hei-33);
        Point XY(double x,double y0)=>new(map.Left+map.Width*.5+(x-bounds.X)*scale,map.Top+map.Height*.5-(y0-bounds.Y)*scale);
        i.Rect(frame.X,frame.Y,frame.Width,frame.Height,"#F2101922",4,rule);
        string title=remote==null?c.Name+"   /   XY":c.Name+"   /   "+v.M.D.Chips[remote.Cell].Name;
        i.T(title,frame.X+10,frame.Y+5,11.8,fg,true,1,wid-68);
        var die=new Rect(frame.Right-51,frame.Top+4,46,20);
        i.Rect(die.X,die.Y,die.Width,20,i.Over(die)?"#FF475561":"#FF253543",2);
        i.T("全片",die.X+23,die.Y+1,11.7,Ice,true,0,41,.5);
        i.Target(frame,"storage-inset",()=>{},"俯视图固定上北。细线表示当前镜头在栅面上的范围。");
        i.Target(die,"storage-die",()=>SelectStorageFrame(StorageFrame.Die),"回到整片，保留实际选点 · Ctrl+Home");
        i.Clip(map);
        var pts=new[]{body.TopLeft,body.TopRight,body.BottomRight,body.BottomLeft}
            .Select(p=>a.At(p,v.World.Profile[6].Top)).Select(p=>XY(p.X,p.Y)).ToArray();
        i.Poly(pts,"#205FA9D4","#9FA3B6C5",1.05);
        if(remote!=null){
            void Instance(Placement cell,int id,int style,string color){
                var box=cell.Bounds;
                var r=new Rect(XY(box.Left,box.Top),XY(box.Right,box.Bottom));
                i.Rect(r.X,r.Y,r.Width,r.Height,"#19384760",0,"#829DB2");
                var at=cell.DeviceBox(id);var marker=XY(at.X,at.Y);
                Viewfinder(i,new Rect(marker.X-5,marker.Y-6,10,12),color,style);
            }
            Instance(v.M.D.Chips[remote.Cell],remote.Device,s.Next!=null?1:2,fg);
            Instance(c,s.Selected,0,Gold);
            i.Pop();return;
        }
        Rect Gate(int j){
            var b=c.DeviceBox(j);
            return new Rect(XY(b.Left,b.Top),XY(b.Right,b.Bottom));
        }
        foreach(int j in s.Net.All){
            var r=Gate(j);
            i.Rect(r.X,r.Y,Math.Max(r.Width,1),r.Height,j==s.Selected?Gold:j==next?fg:"#8394A4");
            r.Inflate(Math.Max(1,(6-r.Width)/2),2);
            i.Target(r,"storage-map-"+j,()=>PickStorageDevice(j,true),s.Net.Role(j)+"   ·   T"+(c.FirstDevice+j));
        }
        void Flag(int index,int style,string color){
            var r=Gate(index);r.Inflate(2.8,3.25);
            Viewfinder(i,r,color,style);
        }
        if(s.Earlier is {} prev&&prev.Device!=next)Flag(prev.Device,2,"#BBC8D4");
        if(next>=0)Flag(next,1,fg);
        Flag(s.Selected,0,Gold);
        i.Pop();
    }
}

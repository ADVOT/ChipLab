using ChipLab.Silicon;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    void DrawSwitches(Ink i,StorageStudy s,Placement cell,Rect area0,TraceView mode){
        var n=s.Net;var pair=n.MainPair(s.Page);var loop=s.Bit.Loop;
        bool nTop=NAbove(s,volume,cell,pair);
        double w=area0.Width,h=area0.Height;
        string[] questions=["哪一位送到了 D？","前级和后级相通吗？","谁在保持后级的值？","谁在驱动输出 Q？"];
        bool slim=h<291;
        i.Rect(area0.Left,area0.Top,w,h,Pane);
        var blind=new Rect(area0.Right-87,area0.Top+7,76,24);
        i.Rect(blind.X,blind.Y,blind.Width,blind.Height,s.Blind?NavFill:i.Over(blind)?Lift:Pane,3,s.Blind?NavLine:Line2);
        i.T(s.Blind?"显示讲解":"遮住讲解",blind.X+38,blind.Y+3,12.3,s.Blind?Nav:Sub,true,0,71,.5);
        i.Target(blind,"storage-blind",()=>{s.Blind=!s.Blind;scene.InvalidateVisual();liveBar.InvalidateVisual();},
            "只保留观察点、开关、端点读数与图例，方便自己复述。");
        string plain=Positions[s.Page]+"    /    CLK "+ChannelLevel(s.Value(n.Clock));
        i.T("03   "+(s.Blind?plain:questions[s.Page]),area0.Left+13,area0.Top+8,slim?15.5:17.5,Bright,true,0,w-106);
        string line=s.Blind?"RESET_B "+ChannelLevel(s.Value(n.Reset))+"      "+s.Connection(n.Front)+"     "+s.Connection(n.Rear)+"     "+s.Connection(n.Common):
            s.Next is {} next&&next.Cell!=s.Here?"换位    "+BitName(s.Bit)+"   ›   "+BitName(next.Bit)+"    ·    保持同一时刻":
            s.Pending>=0?"只换观察位置    /    "+PositionName(s,s.Selected)+"   ›   "+PositionName(s,s.Pending):StorageMessage(s);
        i.T(line,area0.Left+13,area0.Top+(slim?31:36),12.9,Nav,true,0,w-20);
        var ids=s.Featured;
        double bw=Math.Min(52,(w-21)/ids.Length),start=area0.Left+(w-ids.Length*bw)/2;
        double by=area0.Bottom-35;
        for(int index=0;index<ids.Length;index++){
            int id=ids[index];bool p=n.Tech.Mos[id].P;
            var rect=new Rect(start+bw*index,by,bw-3,25);
            bool active=id==s.Selected;
            i.Rect(rect.X,rect.Y,rect.Width,rect.Height,active?Alpha(Gold,.12):i.Over(rect)?Lift:Bg,2,active?Gold:Line2);
            i.T((p?"P":"N")+(index/2+1),rect.X+rect.Width/2,rect.Y+4,11.6,active?Gold:p?Lilac:Ice,true,1,rect.Width-2,.5);
            i.Target(rect,"storage-choose-"+id,()=>PickStorageDevice(id,true),n.Role(id)+"  ·  T"+(cell.FirstDevice+id)+"  ·  "+s.Status(id));
        }
        const double width=416,height=205;
        double t=area0.Y+(slim?51:60);
        double z=Math.Min((w-12)/width,(by-t-6)/height);
        if(z<.51)return;
        var transform=new Matrix(z,0,0,z,area0.X+(w-width*z)/2,t+(by-6-t-height*z)/2);
        i.Transform(transform);
        void Target(Rect local,int id,string key){
            var box=new Rect(transform.Transform(local.TopLeft),transform.Transform(local.BottomRight));
            i.Target(box,"storage-"+key+"-"+id,()=>PickStorageDevice(id,true),n.Role(id)+" · T"+(cell.FirstDevice+id)+" · "+s.Status(id));
        }
        void Dash(double x,double y,double end,double dy,string color){
            double distance=Math.Sqrt((x-end)*(x-end)+(y-dy)*(y-dy));
            for(double d=0;d<distance;d+=6.4){
                double t0=d/distance,t1=Math.Min(1,(d+3.2)/distance);
                i.L(x+(end-x)*t0,y+(dy-y)*t0,x+(end-x)*t1,y+(dy-y)*t1,color,1.45);
            }
        }
        string Level(int k)=>ChannelLevel(s.Value(k));
        string Data(int k)=>mode switch{
            TraceView.Toggle=>s.Changed(k)?s.Value(k)==1?Mint:Red:Dim,
            TraceView.Dependency=>s.Depends(k)?Mint:Dim,
            _=>s.OnBranch(k)?s.Route.End==SupplyEnd.High?Mint:Ice:Sub
        };
        string SwitchColor(int j)=>mode switch{
            TraceView.Toggle=>Data(n.Tech.Mos[j].Gate),
            TraceView.Dependency=>s.Relevant(j)?Mint:Dim,
            _=>s.Drives(j)?s.Route.End==SupplyEnd.High?Mint:Ice:s.On(j)==true?Lilac:Dim
        };
        void Label(string text,double x,double y,string ink,double width=104,double size=13.2,bool mono=false)=>
            i.T(text,x,y-size*.76,size,ink,true,mono?1:0,width,.5);
        void Node(int node,double x,double y,string name){
            bool shared=s.Shared==node;
            if(shared){
                i.Rect(x-27,y-45,54,67,NavFill,4,Nav,1.3);
                i.Circle(x-20,y-31,2.2,Nav);
            }
            Label(name,x,y-31,shared?Nav:Sub,74);
            i.Rect(x-23,y-18,46,36,Bg,4,Data(node),node==s.Target?2:1);
            Label(Level(node),x,y,Data(node),36,19,true);
            if(s.HasLast&&(mode==TraceView.Toggle||s.HasEdge&&s.Changed(node)))Label(ChannelLevel(s.Last[node])+" → "+Level(node),x,y+33,Data(node),70,12);
        }
        // The gap is the source/drain opening. A dashed enable stops before
        // the channel. It is never used to join the rail to the endpoint.
        void Switch(int id,double x,double y,bool above,string label){
            var device=n.Tech.Mos[id];var on=s.On(id);
            string stroke=SwitchColor(id);
            int sense=above?-1:1;
            var box=new Rect(x-36,y-17,72,34);
            i.Rect(box.X,box.Y,box.Width,box.Height,id==s.Selected?Alpha(Gold,.08):Bg,3,id==s.Selected?Gold:Line2,id==s.Selected?1.9:1);
            i.L(x-36,y,x-14,y,stroke,2);i.L(x+14,y,x+36,y,stroke,2);
            if(on is {} closed)i.L(x-14,y,x+(closed?14:9),y+(closed?0:-10*sense),stroke,2.5);
            else Label("?",x,y,Red,18);
            foreach(int dx in new[]{-14,14})i.Circle(x+dx,y,2.9,Bg,stroke,1.6);
            double stop=y+8*sense;
            Dash(x,stop+16*sense,x,stop,Data(device.Gate));
            i.L(x-9,stop,x+9,stop,Data(device.Gate),1.4);
            string tag=(device.P?"P":"N")+" · "+label+" "+Level(device.Gate);
            Label(tag,x,y+34*sense,id==s.Selected?Gold:device.P?Lilac:Ice,131,13.0);
            Target(new(x-37,above?y-46:y-18,74,64),id,"switch");
        }
        void Invert(double x,double y,StorageNetwork.Pair set,int source,int dest){
            i.Poly([new(x-16,y-16),new(x+11,y),new(x-16,y+16)],Bg,Data(dest),1.6);
            i.Circle(x+15,y,3.9,Pane,Data(dest),1.6);
            Label(Level(dest),x+12,y+27,Data(dest),36,13.2,true);
            Label(n.Name(source),x,y-30,Dim,72,12.1);
            int active=s.On(set.N)==true?set.N:set.P;
            Target(new(x-20,y-20,40,40),active,"inv");
        }
        void Bridge(int left,int right,double x0,double x1,double cy,bool transistorInput){
            double pitch=transistorInput?42:49;
            i.L(x0,cy-pitch,x0,cy+pitch,Data(left),1.75);
            i.L(x1,cy-pitch,x1,cy+pitch,Data(right),1.75);
            foreach(int id in new[]{pair.N,pair.P}){
                bool top=nTop==(id==pair.N);
                double y=cy+(top?-pitch:pitch);
                double mid=(x0+x1)/2;
                i.L(x0,y,mid-36,y,Data(left),1.8);
                i.L(mid+36,y,x1,y,Data(right),1.8);
                Switch(id,mid,y,top,n.Name(n.Tech.Mos[id].Gate));
                if(!transistorInput)Label(s.Status(id),mid+74,y+(top?-14:15),SwitchColor(id),59,12.4);
            }
            foreach(double x in new[]{x0,x1})i.Circle(x,cy,3,Sub);
        }
        // The numbered tabs expose the other clock and feedback devices of
        // the same master. Endpoints come directly from their S and D pins.
        bool detail=s.PairHere!=pair&&!(s.Page==2&&s.PairHere==n.Keeper);
        if(detail){
            var chosen=s.PairHere;bool firstN=NAbove(s,volume,cell,chosen);
            foreach(int id in new[]{chosen.N,chosen.P}){
                bool over=firstN==(id==chosen.N);
                var terminal=n.Tech.Mos[id];double y=over?54:151;
                var pins=new[]{terminal.Source,terminal.Drain};
                for(int k=0;k<2;k++){
                    int pin=pins[k];double cx=k==0?71:345;
                    Label(n.Name(pin),cx,y-15,Sub,133,12.7);
                    Label((k==0?"S   ":"D   ")+Level(pin),cx,y+10,Data(pin),113,14,true);
                    i.L(k==0?136:244,y,k==0?172:280,y,Data(pin),1.8);
                }
                Switch(id,208,y,over,n.Name(terminal.Gate));
                if(id==s.Selected)Label(n.Role(id)+"   ·   "+s.Status(id),208,102,Gold,218);
            }
        }else if(s.Page==0){
            double y=109;
            int sel=s.Mux[loop.SelPin];
            string Port(int p)=>ChannelLevel(s.Mux[p]);
            Label("A0  "+Port(loop.HoldPin),42,16,sel==0?Mint:Dim,77);
            var source=quad is {} board?StorageWord(s,board.Inside):null;
            bool matches=source!=null&&(!F.High||s.CompareOld);
            Label(matches?$"位 {s.Bit.Lane}    A1 = "+Port(loop.DataPin):"A1  "+Port(loop.DataPin),142,16,sel==1?Mint:Dim,136,12.9);
            Label("S  "+Port(loop.SelPin),275,16,Nav,62);
            Label("X  "+Port(loop.OutPin)+"  →  D",361,16,Nav,96);
            i.L(10,31,140,31,Line2);i.L(275,31,405,31,Line2);
            Node(n.D,34,y,"D");
            i.L(57,y,81,y,Data(n.D),1.7);Invert(97,y,n.Input,n.D,n.InputBar);
            i.L(116,y,141,y,Data(n.InputBar),1.7);Bridge(n.InputBar,n.FrontBar,141,277,y,true);
            i.L(277,y,299,y,Data(n.FrontBar),1.7);Invert(315,y,n.First,n.FrontBar,n.Front);
            i.L(334,y,358,y,Data(n.Front),1.7);Node(n.Front,381,y,"前级");
            Label("输入锁存",94,190,Dim,110,12.2);
            Label("前级反馈 "+(s.On(n.RetainEnable.N)==true?"开启":"关闭"),326,190,Sub,160,12.2);
        }else if(s.Page==1){
            Node(n.Front,40,102,"前级");Node(n.Rear,376,102,"后级");
            i.L(63,102,98,102,Data(n.Front),1.9);i.L(318,102,353,102,Data(n.Rear),1.9);
            Bridge(n.Front,n.Rear,98,318,102,false);
            Label("CLK  "+Level(n.Clock),208,102,Nav,100,15,true);
        }else{
            bool hold=s.Page==2;
            int dest=hold?n.Rear:n.Q;
            double x=hold?253:232,cy=102;
            Node(dest,376,cy,hold?"后级":"输出 Q");
            double joint=323;
            i.L(joint,cy,353,cy,Data(dest),2);
            i.L(joint,55,joint,149,Data(dest),2);i.Circle(joint,cy,3,Data(dest));
            foreach(int id in new[]{pair.N,pair.P}){
                bool p=n.Tech.Mos[id].P,above=nTop!=p;
                double y=above?55:149;
                string rail=p?"电源 1":"地 0";
                var strong=s.Drives(id);var path=strong?SwitchColor(id):Dim;
                Label(rail,43,y,path,82,13.3);
                if(hold){
                    int feedback=p?n.Keeper.P:n.Keeper.N;
                    var wire=mode==TraceView.Conducting?s.Routes[n.Rear].Includes(feedback)?s.Routes[n.Rear].End==SupplyEnd.High?Mint:Ice:Dim:SwitchColor(feedback);
                    i.L(85,y,103,y,wire,1.85);Switch(feedback,139,y,above,"共栅");
                    i.L(175,y,x-36,y,wire,1.8);
                }else i.L(85,y,x-36,y,path,2);
                Switch(id,x,y,above,hold?n.Name(n.Tech.Mos[id].Gate):"共栅");
                i.L(x+36,y,joint,y,Data(dest),1.9);
                if(!hold)Label(s.Status(id),139,y+(above?-15:16),SwitchColor(id),77,12.7);
            }
            Label("后级 "+Level(n.Rear)+"   与非   RESET_B "+Level(n.Reset)+"   →",119,cy,Sub,231,12.1);
            bool shared=s.Shared==n.Common;
            i.Rect(235,cy-14,76,28,shared?NavFill:Bg,4,shared?Nav:Line2,shared?1.5:1);
            if(shared)i.Circle(243,cy,2.3,Nav);
            Label("共栅 "+Level(n.Common),275,cy,shared?Nav:Data(n.Common),63,13.6);
        }
        i.Pop();
    }
}
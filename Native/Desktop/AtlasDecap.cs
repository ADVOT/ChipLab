using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // The two typed devices in a SKY130 decap have D and S on the same rail.
    // Never turn them into a two-rail pull-up/down path by separating those pins.
    void ChartDecap(Ink i,AtlasState s,AtlasPage h,View2D v,bool hit,Micro m,Placement c,int selected,int[] values){
        var master=c.M;var plan=ChannelDrawing(master);
        i.Transform(v.Transform);
        MapHeading(i,c.Name+"    /    "+master.Name,
            "每只 MOS 的 D 和 S 接在同一电源网上，G 接另一条电源网。B 为体端。端子名来自提取网表。","电源去耦   ·   2 MOS",MapClock);
        const double high=104,low=314;
        double Y(int n)=>n==plan.Power?high:low;
        string Color(int n)=>h.Node==n?MapPick:n==plan.Power?Lilac:n==plan.Ground?MapClock:Ice;
        string Label(int n)=>master.Nodes[n]+"   "+ChannelLevel(values[n]);
        void Select(int k,int node=-1){
            ChartEndpoint(s,h,c,k,node>=0?node:master.Mos[k].Gate);
        }
        foreach(int rail in new[]{plan.Power,plan.Ground}){
            double y=Y(rail);string ink=Color(rail);
            i.T(Label(rail),19,y-10,13.7,ink,true,1,93);
            i.L(107,y,805,y,ink,h.Node==rail?3:2);
        }
        foreach(var (k,t) in master.Mos.Index()){
            double x=t.P?621:257,y=209;
            bool chosen=k==selected;string ink=chosen?MapPick:Sub;
            var r=new Rect(x-146,y-73,289,146);
            bool over=hit&&HoverQuad(i,v,r);
            i.Rect(r.X,r.Y,r.Width,r.Height,chosen?"#232727":over?Lift:Pane,8,chosen?MapPick:over?Ice:Line2,chosen?1.6:1);
            i.T("T"+(c.FirstDevice+k),r.Left+8,r.Y+7,13.3,ink,true,1,74);
            i.T(t.Type,x-36,r.Y+7,13.4,ink,true,1,86);
            double a=x-59,b=x+64;
            string dg=Color(t.Gate),sd=Color(t.Source);
            i.L(a,Y(t.Gate),a,y,dg,2.2);i.L(a,y,x-(t.P?23:13),y,dg,2.2);
            i.Circle(a,Y(t.Gate),3.7,dg);
            i.T("G",a+6,y-23,12.5,dg,true,1);
            if(t.P)i.Circle(x-18,y,5,"#0F1B26",dg,1.9);
            i.L(x-13,y-20,x-13,y+20,dg,2);
            i.L(x-4,y-24,x-4,y+24,ink,4);
            foreach(int side in new[]{-1,1}){
                double u=y+side*24;
                i.L(x-4,u,x+9,u,ink,2.5);
                i.L(x+9,u,x+9,y+side*38,sd,2.2);
                i.L(x+9,y+side*38,b,y+side*38,sd,2.2);
                i.T(side<0?"D":"S",x+16,u-9,12.5,sd,true,1);
            }
            i.L(b,Math.Min(y-38,Y(t.Source)),b,Math.Max(y+38,Y(t.Source)),sd,2.2);
            i.Circle(b,Y(t.Source),3.8,sd);
            i.T("D = S",b+6,y-22,12.1,sd,true,1);
            i.T(master.Nodes[t.Source],b+6,y+1,12.3,sd,true,1,72);
            i.T("B "+Label(t.Bulk),r.Left+8,y+30,12.5,Color(t.Bulk),true,1,75);
            if(hit)ChartZone(i,s,v,r,"channel-"+k,()=>Select(k),
                t.Model+"   /   "+t.Id+"\nG "+Label(t.Gate)+"     D = S "+Label(t.Source)+"\nB "+Label(t.Bulk)+"\n双击定位真实栅区",
                ()=>{Select(k);ChartReality(s,c.Index,k);},3);
        }
        var active=master.Mos[selected];
        foreach(var (k,(tag,n)) in new[]{("G",active.Gate),("D",active.Drain),("S",active.Source),("B",active.Bulk)}.Index()){
            var r=new Rect(18+198*k,344,187,39);
            bool on=n==h.Node;
            i.Rect(r.X,r.Y,r.Width,r.Height,on?"#3E3520":hit&&HoverQuad(i,v,r)?Lift:Pane,5,on?MapPick:Line2);
            i.T(tag+"   "+Label(n),r.X+93,r.Y+8,15,Color(n),true,1,176,.5);
            if(hit)QuadZone(i,v,r,"map-terminal-"+tag,()=>Select(selected,on?-1:n),
                master.Nodes[n]+"   ·   "+m.S.Node(c,n)+"\n高亮同一个节点上的全部端子");
        }
        i.T("数字电源固定为 0 和 1。这里没有逻辑输出，也不计算储能、漏电或供电波动。",22,402,14.1,Sub,false,0,776);
        i.Pop();
    }
}

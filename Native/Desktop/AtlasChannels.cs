using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Master,ChannelPlan> channelPlans=new();
    ChannelPlan ChannelDrawing(Master m)=>channelPlans.GetValue(m,k=>new ChannelPlan(k));
    static string ChannelLevel(int level)=>level switch{0=>"0",1=>"1",2=>"X",_=>"Z"};
    static string ChannelState(Device d,int[] levels)=>levels[d.Gate] is not (0 or 1)?"未知":d.Conducts(levels)?"导通":"截止";
    static string ChannelName(Master m,int n)=>n<m.Pins.Length?m.Nodes[n]:"N"+n;
    void ChartChannels(Ink i,AtlasState s,AtlasPage page,View2D v,bool hit,Micro scope,Placement c,int selected,int[] values,int[] old){
        var m=c.M;var drawing=ChannelDrawing(m);
        var device=m.Mos[selected];var path=DrivePath.Find(m,values,selected);
        int node=page.Node;
        bool Related(int n)=>n==node;
        string Alias(int n)=>ChannelName(m,n);
        string Display(int n)=>m.Nodes[n]+(n>=m.Pins.Length?"   /   N"+n:"");
        string Local(int n)=>Alias(n)+"="+ChannelLevel(values[n]);
        string Exact(int n)=>c.PinNet(n) is int net&&net>=0?m.Nodes[n]+"   /   "+scope.D.Nets[net]:Display(n);
        void Pin(int n)=>ChartEndpoint(s,page,c,selected,n);
        void Select(int index)=>ChartEndpoint(s,page,c,index,m.Mos[index].Gate);
        i.Transform(v.Transform);
        const string back="#0D1924";
        i.T(c.Name+"    /    "+m.Name,20,10,18.4,Bright,true,0,420);
        i.T(m.Mos.Length+" 只 MOS    ·    "+m.Mos.Count(d=>d.Conducts(values))+" 只导通",805,12,15.3,MapData,true,0,311,1);
        i.T("按实际源漏接线排布   ·   实心点为连接，同名栅极接同一节点。点器件看四端，双击定位实体。",20,38,13.7,Sub,false,0,785);
        i.L(18,63,808,63,Line2);
        const double top=98,bottom=316,left=62,right=786;
        double pitch=(right-left)/drawing.Columns;
        double X(int col)=>left+(col+.56)*pitch;
        double Y(double y)=>top+y*(bottom-top);
        bool Joined(int n)=>path?.Nodes.Contains(n)==true;
        bool Enabled(int n)=>n==device.Drain||n==device.Source||n==device.Gate;
        string RailColor(int n)=>Related(n)?MapPick:Joined(n)?MapData:Enabled(n)?Ice:n==drawing.Power?Lilac:
            n==drawing.Ground?MapClock:m.OutPins.Contains(n)?Mint:MapCold;
        foreach(var rail in drawing.Lines){
            int n=rail.Node;double y=Y(rail.Row);
            bool power=drawing.Supply(n);var color=RailColor(n);
            double margin=Math.Clamp(pitch*.19,6,21);
            double x0=power?69:X(rail.Left)-margin,x1=power?806:X(rail.Right)+margin;
            i.L(x0,y,x1,y,color,power||Joined(n)||Related(n)?2.4:1.45);
            if(power){
                i.T(m.Nodes[n],18,y-12,13.4,color,true,1,53);
                i.T(ChannelLevel(values[n]),66,y-22,13.6,color,true,1,23,.5);
            }
        }
        foreach(var edge in drawing.Edges){
            int k=edge.Device;var t=m.Mos[k];
            double x=X(edge.Column),a=Y(edge.Y0),b=Y(edge.Y1),y=(a+b)/2;
            double h=Math.Min(14.7,(b-a)*.226),w=Math.Min(24,pitch*.31);
            bool picked=k==selected;bool on=t.Conducts(values);
            bool related=node>=0&&(Related(t.Source)||Related(t.Drain)||Related(t.Gate)||Related(t.Bulk));
            bool inBranch=path?.Devices.Contains(k)==true;
            bool flip=values[t.Gate]!=old[t.Gate];
            double th=picked?2.7:related||inBranch?2.35:1.55;
            var r=new Rect(x-pitch*.48,y-Math.Min(38,(b-a)*.48),pitch*.9,Math.Min(76,(b-a)*.96));
            bool over=hit&&HoverQuad(i,v,r);
            string ink=picked?MapPick:related||over?Bright:inBranch?MapData:on?"#70C3A5":"#647D8E";
            if(picked||related||over){
                var box=new Rect(x-Math.Min(pitch*.45,61),r.Y,Math.Min(pitch*.81,97),r.Height);
                i.Rect(box.X,box.Y,box.Width,box.Height,Alpha(ink,.08),4,Alpha(ink,.44),1);
            }
            // Overpasses have a visible gap, only endpoints have junction dots.
            i.L(x,a+3,x,b-3,back,5.8);
            i.L(x,a,x,y-h,ink,th);i.L(x,y+h,x,b,ink,th);
            i.L(x,y-h,x-5,y-h,ink,th);i.L(x,y+h,x-5,y+h,ink,th);
            i.L(x-5,y-h,x-5,y+h,ink,th+1);
            double gate=x-10;
            i.L(gate,y-h*.83,gate,y+h*.83,ink,th*.83);
            var gateColor=Related(t.Gate)?MapPick:flip?MapControl:t.P?Lilac:MapClock;
            i.L(x-w-7,y,gate,y,gateColor,1.4);
            if(t.P)i.Circle(gate-3.6,y,2.85,back,gateColor,1.4);
            foreach(var (end,offset) in new[]{(edge.High,a),(edge.Low,b)}){
                i.Circle(x,offset,2.6,RailColor(end));
            }
            double fs=Math.Clamp(Math.Min(pitch*.22,(b-a)*.225),8.4,13.7);
            double ww=Math.Min(72,pitch*.49);
            double gx=x-Math.Min(w*.85+8,pitch*.26);
            string gateTag=Alias(t.Gate);
            if(gateTag.Length>4&&pitch<68)gateTag="N"+t.Gate;
            i.T(gateTag,gx,y-h*.35-fs,fs,gateColor,true,1,ww,.5);
            i.T(ChannelLevel(values[t.Gate]),gx,y+1,fs,gateColor,true,1,ww,.5);
            if(flip)i.Circle(gx+fs*.83,y+fs*.77,2.35,"",MapControl,1.2);
            if(pitch>49){
                i.T((t.P?"P·":"N·")+k,x+6,y-fs*.65,fs,ink,true,1,Math.Min(52,pitch*.4));
                if(b-a>=57&&pitch>72){
                    i.T(t.Drain==edge.High?"D":"S",x+5,y-h-10,10.5,Dim,true,1,16);
                    i.T(t.Drain==edge.Low?"D":"S",x+5,y+h-5,10.5,Dim,true,1,16);
                }
            }
            if(hit)ChartZone(i,s,v,r,"channel-"+k,()=>Select(k),
                "T"+(c.FirstDevice+k)+"   "+t.Type+"   ·   "+ChannelState(t,values)+
                "\nG   "+Exact(t.Gate)+"    "+ChannelLevel(values[t.Gate])+"\nD   "+Exact(t.Drain)+"\nS   "+Exact(t.Source)+"\nB   "+Exact(t.Bulk),
                ()=>{Select(k);ChartReality(s,c.Index,k);},3);
        }
        // Nets are individually addressable, including internal
        // nodes. The short label is only a local alias of the SPICE name.
        foreach(var rail in drawing.Lines){
            int n=rail.Node;if(drawing.Supply(n))continue;
            var x=X(rail.Left);double y=Y(rail.Row);
            string text=Alias(n);
            double size=Math.Clamp(pitch*.18,8.4,12.6),w=Math.Min(pitch*.86,Math.Max(23,size*(.64*text.Length+1)));
            var r=new Rect(x-w*.5,y-size*.75,w,size*1.53);
            var ink=RailColor(n);
            bool hover=hit&&HoverQuad(i,v,r);
            i.Rect(r.X,r.Y,r.Width,r.Height,back,3,hover?Bright:ink,.95);
            i.T(text,x,y-size*.71,size,hover?Bright:ink,true,1,w-1,.5);
            if(hit)QuadZone(i,v,r,"map-node-"+n,()=>Pin(n),Exact(n)+"   =   "+ChannelLevel(values[n])+
                "\n"+rail.Count+" 个沟道端子   ·   "+m.Mos.Count(t=>t.Gate==n)+" 个栅极");
        }
        i.L(18,342,808,342,Line2);
        string id="T"+(c.FirstDevice+selected)+"   "+device.Type;
        i.T(id+"    "+ChannelState(device,values),19,349,14.9,MapPick,true,1,227);
        int col=0;
        foreach(var (terminal,n) in new[]{("G",device.Gate),("D",device.Drain),("S",device.Source),("B",device.Bulk)}){
            var r=new Rect(245+col++*102,347,98,29);
            var tone=node==n?MapPick:terminal=="G"?MapControl:Ice;
            i.Rect(r.X,r.Y,r.Width,r.Height,hit&&HoverQuad(i,v,r)?Lift:Pane,3,node==n?tone:Line2);
            i.T(terminal+" "+Local(n),r.X+r.Width*.5,r.Top+4,13.8,tone,true,1,95,.5);
            if(hit)QuadZone(i,v,r,"map-terminal-"+terminal,()=>Pin(n),Exact(n)+"    ·    单击检查所有同节点端子");
        }
        var btn=new Rect(661,347,145,30);
        i.Rect(btn.X,btn.Y,btn.Width,btn.Height,hit&&HoverQuad(i,v,btn)?"#96EBD2":MapData,4);
        i.T("到第四层  ↗",733,351,14.3,Coal,true,0,133,.5);
        if(hit)QuadZone(i,v,btn,"map-physical",()=>ChartReality(s,c.Index,selected),"以同一管号定位真实 GDS 栅区");
        string sample=node>=0?"节点  "+Exact(node)+"    =  "+ChannelLevel(values[node])+"     ·     "+
            m.Mos.Count(t=>t.Source==node||t.Drain==node)+" 只管源漏相连    "+m.Mos.Count(t=>t.Gate==node)+" 个栅极":
            "栅极    "+Exact(device.Gate)+"    "+ChannelLevel(old[device.Gate])+" → "+ChannelLevel(values[device.Gate])+
            "     ·     源极  "+Display(device.Source)+"     漏极  "+Display(device.Drain);
        i.T(sample,20,384,13.5,Bright,false,1,782);
        string status=path!=null?
            "导通支路    "+string.Join("  —  ",path.Nodes.Select(Alias))+"     ·     "+(path.ToOutput?"到达输出":"到达内部节点")+
            (path.Alternative?"，另有通路":"")+"。仅检查数字连通，不表示电流。":
            device.Conducts(values)?"此管满足栅极导通条件，未找到经它连到输出或内部栅极的同电平路径。":
            "没有经过此管的已确认导通支路。紫色为 PMOS 栅，蓝色为 NMOS 栅，橙色为本次栅极变化。";
        i.T(status,20,412,13.5,path==null?Sub:Mint,false,0,782);
        i.Pop();
    }
}

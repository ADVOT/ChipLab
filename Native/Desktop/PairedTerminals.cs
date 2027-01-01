using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    static (string Tag,int Node)[] PinsOf(Device t)=>[("G",t.Gate),("D",t.Drain),("S",t.Source),("B",t.Bulk)];

    void ChartEndpoint(AtlasState s,AtlasPage page,Placement c,int mos,int node){
        if(page!=s.Here||page.Place!=c.Index||(uint)mos>=c.M.Mos.Length||(uint)node>=c.M.Nodes.Length)return;
        page.Index=mos;page.Node=node;
        ChartBind(s,c.Index,mos,c.PinNet(node),node);
        scene.InvalidateVisual();
    }
    void InspectPairedDevice(QuadSet q){
        if(!q.FramePair||volume is not {} v||v.M!=q.Inside)return;
        q.FramePair=false;
        if(v.M.Mos<0||v.M.Cell<0)return;
        v.ChooseView(Specimen.Device);
        v.Ceiling=6; // expose the actual poly/active windows, keep other poses available
    }
    // Narrow L3/L4 views get a screen-sized pin reader under the complete
    // schematic. It is independent of the page transform and does not change
    // the schematic camera, circuit hierarchy, or the selected net.
    double PinReaderHeight(QuadSet? q,AtlasPage page,Rect sheet){
        if(q==null||space!=SpaceMode.Pair||page.Kind!=ChartKind.Cell||page.Place!=q.Inside.Cell||
            q.Inside.Fet==null||sheet.Width<323||sheet.Height<254)return 0;
        double free=sheet.Height-sheet.Width*456.0/826;
        return free<75?72:Math.Min(Math.Min(240,sheet.Height*.46),Math.Max(106,free-9));
    }
    void PinReader(Ink i,AtlasState s,QuadSet q,AtlasPage page,Rect box,bool mini){
        var m=q.Inside;
        if(m.Chip is not {} c||m.Fet is not {} fet)return;
        var tech=c.M;var state=m.Local(c);var previous=m.Local(c,true);int mos=m.Mos;
        var pins=PinsOf(fet);int node=page.Node;
        string Net(int n)=>c.PinNet(n) is int k&&k>=0?m.D.Nets[k]:"内部 "+ChannelName(tech,n);
        string Node(int n)=>tech.Nodes[n];
        string Reading(int n)=>previous[n]==state[n]?ChannelLevel(state[n]):ChannelLevel(previous[n])+" → "+ChannelLevel(state[n]);
        double x=box.X+12,y=box.Y+6,w=box.Width-24;
        var selected=string.Join("/",pins.Where(p=>p.Node==node).Select(p=>p.Tag));
        if(node>=0&&selected.Length==0)selected=ChannelName(tech,node);
        bool tall=box.Height>=161,detail=box.Height>=197&&w>=410;
        bool map=mini&&w>=438&&box.Height>=142;
        double inset=map?Math.Clamp(w*.235,105,141):0;
        i.Clip(box);i.Rect(box.X,box.Y,box.Width,box.Height,Pane);i.L(box.X,box.Top,box.Right,box.Top,Line2);
        string part="T"+m.DeviceId+"   "+fet.Type+"   "+ChannelState(fet,state);
        double begin=x;
        if(q.BackToBit is {} back&&back.Page==page){
            string label="‹ "+BitName(back.Bit);
            var returnBox=new Rect(x,y-3,Math.Min(95,Math.Max(67,8*label.Length+6)),22);
            i.Rect(returnBox.Left,returnBox.Top,returnBox.Width,returnBox.Height,i.Over(returnBox)?Lift:Bg,2,Line2);
            i.T(label,x+5,y-.5,12.5,Nav,true,1,returnBox.Width-8);
            i.Target(returnBox,"map-bit-return",()=>ReturnToBit(q,back),"返回同一寄存器位的写回总线和反馈回路。");
            begin=returnBox.Right+7;
            if(w*.53-(begin-x)<185)part="T"+m.DeviceId;
        }
        i.T(part,begin,y,13.7,MapPick,true,1,Math.Min(239,w*.53-(begin-x)));
        i.T(node>=0?selected+"    "+c.Name+"."+Node(node)+"  /  "+Net(node)+" = "+ChannelLevel(state[node]):"选端子 · 两窗同网",box.Right-12,y+1,12.5,Ice,true,0,w*.465,1);
        y+=24;
        double gap=5,pinW=(w-3*gap)/4,h=tall?50:34;
        foreach(var (at,(tag,n)) in pins.Index()){
            var r=new Rect(x+at*(pinW+gap),y,pinW,h);
            bool lit=n==node;string tone=lit?MapPick:tag=="G"?MapControl:Ice;
            i.Rect(r.X,r.Y,r.Width,r.Height,lit?Alpha(tone,.11):i.Over(r)?Lift:Bg,3,lit?tone:Line2,lit?1.6:1);
            i.T(tag,r.Left+8,y+(tall?4:7),13.5,tone,true,1,14);
            i.T(Reading(n),r.Right-7,y+(tall?4:7),12.8,state[n]!=previous[n]?MapControl:Bright,true,1,pinW-26,1);
            if(tall)i.T(Node(n),r.Left+8,y+25,12.4,lit?MapPick:Sub,true,1,pinW-13);
            i.Target(r,"map-reader-"+tag,()=>ChartEndpoint(s,page,c,mos,n),
                tag+"   "+Node(n)+"    /    "+Net(n)+"    =    "+ChannelLevel(state[n])+"\n选择这个节点，同一实例的 GDS 与 CMOS 图同步。");
        }
        if(box.Height<90){i.Pop();return;}
        y+=h+9;
        if(map){
            double height=Math.Min(box.Bottom-y-6,inset*.655);
            var r=new Rect(box.Right-12-inset,y,inset,height);
            ChartMini(i,s,r,true);
        }
        double available=w-(map?inset+12:0);
        string Alias(int n)=>ChannelName(tech,n);
        var path=DrivePath.Find(tech,state,mos);
        string link=path==null?"未找到经此管的完整数字导通支路":
            "导通    "+string.Join(" ─ ",path.Nodes.Select(Alias))+(path.Alternative?"    另有通路":"");
        i.T(link,x,y,12.5,path==null?Sub:Mint,true,0,available);
        if(box.Bottom-y>44){
            y+=21;
            string note=path==null?"电平、导通与采样分别判断。":(path.ToOutput?"连到输出":"连到内部节点")+" · 仅表示此刻的开关连通。";
            i.T(note,x,y,12.1,Sub,false,0,available);
        }
        if(detail&&node>=0&&box.Bottom-y>=53){
            // Exact adjacency at the SPICE node. Even if the node maps to a
            // supply rail this list is intentionally limited to this master.
            var linked=tech.Mos.Index().Where(a=>a.Index!=mos&&PinsOf(a.Item).Any(p=>p.Node==node)).ToArray();
            y+=26;
            i.T("同节点 "+linked.Length,x,y+4,12.1,Sub,true,0,76);
            double p=x+80;
            foreach(var (j,d) in linked){
                var other=string.Join("/",PinsOf(d).Where(a=>a.Node==node).Select(a=>a.Tag));
                double span=other.Length>1?112:95;
                if(p+span>x+available)break;
                var r=new Rect(p,y,span-5,26);
                i.Rect(p,y,r.Width,r.Height,i.Over(r)?Lift:Bg,3,Line2);
                i.T("T"+(c.FirstDevice+j)+"."+other,p+6,y+4,12,Ice,true,1,r.Width-11);
                i.Target(r,"map-neighbor-"+j,()=>ChartEndpoint(s,page,c,j,node),
                    "同一实例内 "+Node(node)+" 接到 T"+(c.FirstDevice+j)+" 的 "+other+"。点选相邻器件，保留此网。");
                p+=span;
            }
        }
        i.Pop();
    }
}

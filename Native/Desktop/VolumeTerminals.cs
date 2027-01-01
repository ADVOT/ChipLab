using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    sealed partial class VolumeScene{
        public bool PinLabels;
        public DiffusionEdge[] Connections(VolumeHit hit){
            if(hit.Cell<0||hit.Prism.Layer!=4||hit.Prism.Material is not (MaterialTag.PPlus or MaterialTag.NPlus))return [];
            var c=M.D.Chips[hit.Cell];
            return World.Terminals[c.MasterId].At(c,hit.Prism.XY,hit.Prism.Node);
        }
    }
    void TogglePinLabels(VolumeScene v){
        var m=v.M;
        if(v.PinLabels){
            if(v.View==Specimen.Device&&v.CanReturn)v.ReturnPose();else v.PinLabels=false;
            scene.InvalidateVisual();return;
        }
        if(m.Chip==null||m.Mos<0){Notify("先选择一个栅区或输入 T 管号");return;}
        if(guided!=null)LeaveFaultTour(false);
        v.ChooseView(Specimen.Device);v.Ceiling=6; // G exposes the actual islands for direct picking.
        scene.InvalidateVisual();
    }
    static string EdgeLabel(Placement c,DiffusionEdge edge){
        var t=c.M.Mos[edge.Mos];
        return $"T{c.FirstDevice+edge.Mos}   {t.Type} · {edge.Role}"+(t.Drain==t.Source?"（D/S 同网）":"");
    }
    void PickDiffusion(VolumeScene v,VolumeHit hit,DiffusionEdge[] edges,bool zoom){
        var m=v.M;var c=m.D.Chips[hit.Cell];
        void Select(DiffusionEdge s){
            QuadChoose(c.Index,s.Mos,c.PinNet(s.Node),chase:false,node:s.Node);v.Chase=false;
            v.PinLabels=true;
            if(zoom){v.Target(c.Index,s.Mos,true);v.Camera.Span=Math.Max(v.Camera.Span,1200);}
            scene.InvalidateVisual();
        }
        if(edges.Length==1){Select(edges[0]);return;}
        var local=m.Local(c);int n=edges[0].Node;
        var p=Sheet("共享扩散区",$"{c.Name}   /   {c.M.Name}    ·    {c.M.Nodes[n]}    ·    当前读数 {SwitchSurvey.Symbol(local[n])}。同一片有源区接到以下器件。选择希望观察的一侧。",710);
        var order=edges.OrderBy(e=>c.DeviceBox(e.Mos).X);
        foreach(var edge in order){
            var t=c.M.Mos[edge.Mos];
            string where=edge.OnLeft(c)?"管子的左侧":"管子的右侧";
            string detail=$"{where}   ·   栅极 {c.M.Nodes[t.Gate]} = {PinLevel(local[t.Gate])}    ·    "+(t.Conducts(local)?"导通":"截止");
            SheetLink(p,EdgeLabel(c,edge),detail,()=>{CloseSheet();Select(edge);},edge.Mos==m.Mos);
        }
        p.Children.Add(Para("D 和 S 按匹配的标准单元 SPICE 命名。位置经过放置方向变换。源漏同网时，读数不区分电流方向。",12.5,Sub).Margin(0,12));
    }
    void TerminalCallouts(Ink i,VolumeScene v,Rect field){
        var m=v.M;var a=v.Camera;
        if(m.Chip is not {} c||m.Mos<0||v.Tier!=2||v.Panel||v.Ruler||v.Tour!=null||
            field.Width<350||field.Height<210||v.VisibleTop>10)return;
        var t=c.M.Mos[m.Mos];var gate=c.DeviceBox(m.Mos);var state=m.Local(c);var list=new List<Rect>();
        var ends=v.World.Terminals[c.MasterId].Contacts[m.Mos];
        double w=field.Width>600?119:86;
        var guard=Rect.Empty;
        foreach(double z in new[]{v.World.Profile[6].Top,0d})
            foreach(int xx in new[]{gate.Left,gate.Right})foreach(int yy in new[]{gate.Bottom,gate.Top})guard.Union(a.Project(xx,yy,z));
        guard.Inflate(5,6);
        if(v.Section>0)list.Add(new Rect(field.Right-173,field.Top+38,169,135));
        if(field.Width>510)list.Add(new Rect(field.Left+6,field.Top+40,Math.Min(294,field.Width*.35),69));
        void Label(string code,int node,Point tip,string color,string detail,int side){
            if(!field.Contains(tip))return;
            bool isGate=code=="G"||code=="B";
            var center=a.Project(gate.X,gate.Y,0);
            int dir=tip.X<center.X?-1:1;
            if(Math.Abs(tip.X-center.X)<1)dir=side;
            double delta=isGate?62:46;
            Rect box=Rect.Empty;
            foreach(int sign in (isGate?new[]{-1,1}:new[]{1,-1})){
                foreach(double dx in new[]{delta,delta*.6,delta*1.45}){
                    double x=Math.Clamp(tip.X+dir*dx-(dir<0?w:0),field.Left+8,field.Right-w-8);
                    double y=Math.Clamp(tip.Y+sign*(isGate?71:51)-20,field.Top+46,field.Bottom-82);
                    Rect maybe=new(x,y,w,40);
                    if(maybe.Contains(tip)||maybe.IntersectsWith(guard)||list.Any(o=>Rect.Inflate(o,5,5).IntersectsWith(maybe)))continue;
                    box=maybe;break;
                }
                if(!box.IsEmpty)break;
            }
            if(box.IsEmpty){
                for(int y=0;y<6&&box.IsEmpty;y++)foreach(int sign in new[]{dir,-dir}){
                    var r=new Rect(sign>0?field.Right-w-12:field.Left+12,field.Top+51+(field.Height-145)*y/5,w,40);
                    if(r.Contains(tip)||guard.IntersectsWith(r)||list.Any(x=>Rect.Inflate(x,5,4).IntersectsWith(r)))continue;
                    box=r;break;
                }
            }
            if(box.IsEmpty)return;
            list.Add(box);
            double x0=box.X,y0=box.Y;
            var end=new Point(Math.Clamp(tip.X,box.Left+2,box.Right-2),Math.Clamp(tip.Y,box.Top+5,box.Bottom-5));
            i.L(tip,end,"#EB06101D",3.3);i.L(tip,end,color,1.1);i.Circle(tip.X,tip.Y,3.7,color,Bg,1.6);
            i.Rect(x0,y0,w,40,i.Over(box)?"#F31A3341":"#EF0C1924",5,color,.9);
            if(m.Node==node)i.Rect(x0-1,y0-1,w+2,42,"",5,Gold,2);
            i.T(code,x0+9,y0+3,13.2,m.Node==node?Gold:color,true,1,20);
            i.T(SwitchSurvey.Symbol(state[node]),x0+w-9,y0+3,12.7,Gold,true,1,40,1);
            i.T(c.M.Nodes[node],x0+9,y0+20,11.4,Bright,true,1,w-15);
            int net=c.PinNet(node);
            i.Target(box,"space-junction-"+code,()=>{
                QuadChoose(c.Index,m.Mos,net,chase:false,node:node);v.Chase=false;scene.InvalidateVisual();
            },detail+"\n"+m.S.Node(c,node)+"   ·   "+c.M.Name+" / "+t.Id+"\n点击锁定同一器件。可按 Ctrl + X 查看该端子连接。");
        }
        if(Films.Show(v.Mask,6)&&v.VisibleTop>=6){
            var pt=a.Project(gate.X,gate.Y,v.World.Profile[6].Top);
            if(field.Contains(pt)&&v.Hit(pt) is {} g&&g.Cell==m.Cell&&g.Prism.Mos==m.Mos&&g.Prism.Material==MaterialTag.Gate)
                Label("G",t.Gate,pt,Gold,$"T{m.DeviceId}   {t.Type}   ·   栅长 L {Nm(gate.Width)}   栅宽 W {Nm(gate.Height)}",1);
        }
        foreach(var edge in ends.OrderByDescending(e=>e.Height).DistinctBy(e=>e.IsDrain)){
            var island=edge.Strip(c);
            // Test visibility against the same integer pick buffer used for
            // clicks. Do not point through an opaque post or neighbouring gate.
            bool placed=false;
            foreach(var (fx,fy) in new[]{(.34,.5),(.09,.5),(.12,.88),(.82,.12),(.55,.92),(.91,.81),(.7,.32)}){
                double x=edge.OnLeft(c)?island.Right-fx*island.Width:island.Left+fx*island.Width;
                double y=island.Bottom+fy*island.Height;
                var pt=a.Project(x,y,v.World.Profile[4].Top);
                if(!field.Contains(pt)||v.Hit(pt) is not {} hit||hit.Cell!=m.Cell||!v.Connections(hit).Contains(edge))continue;
                Label(edge.Role,edge.Node,pt,edge.IsDrain?Ice:Mint,EdgeLabel(c,edge)+"    ·    与当前栅区共边的真实扩散区",edge.OnLeft(c)?-1:1);
                placed=true;break;
            }
            if(!placed&&v.Trail is {} route){
                foreach(var p in route.Contacts.Where(t=>t.Node==edge.Node)){
                    var pt=a.Project(p.XY.X,p.XY.Y,p.Top);
                    if(v.Hit(pt) is not {} hit||hit.Cell!=m.Cell||hit.Prism.Node!=edge.Node||hit.Prism.Layer!=7)continue;
                    Label(edge.Role,edge.Node,pt,edge.IsDrain?Ice:Mint,EdgeLabel(c,edge)+"    ·    通过接触孔到同一扩散区",edge.OnLeft(c)?-1:1);break;
                }
            }
        }
        // The bulk is usually occluded. Do not place a marker on the oxide
        // or call a neighbouring tap the selected device's body contact.
        if(v.Section!=0){
            int dx=Math.Clamp(v.Cut,gate.Left,gate.Right),dy=Math.Clamp(v.Cut,gate.Bottom,gate.Top);
            var pt=a.Project(v.Section==2?dx:gate.X,v.Section==1?dy:gate.Y,v.World.Profile[4].Bottom*.5);
            if(field.Contains(pt)&&v.Hit(pt) is {} h&&h.Cell==m.Cell&&h.Prism.Mos==m.Mos&&h.Prism.Material==MaterialTag.GateBody)
                Label("B",t.Bulk,pt,Lilac,"栅下体区的截面。体端连接由单元和整片提取的供电网确定。",-1);
        }

    }
}

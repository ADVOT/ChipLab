using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    sealed class PlacementView
    {
        public ModuleAtlas Map;
        public Lens Projection;
        public BitmapSource? Image;
        public int Page=-1,WirePage,Anchor=-1;
        public RegionId? Filter;
        public bool ActiveOnly;
        public string Signature="";
        public BoundaryPin? Selected;
        public PlacementView(PhysicalState s){
            Map=new(s);
            Projection=Lens.Plate(s.Die,ChipLab.Silicon.Projection.All(s.Die,830),Lens.Partition,App.Evidence);
        }
    }
    static int ModulePage(RegionId n)=>n switch{
        <=RegionId.Steering=>0,<=RegionId.Memory=>1,<=RegionId.Bank3=>2,_=>3
    };
    void Modules(bool full=false){
        if(!quadOpen)QuadToggle();
        if(quad is not {} q)return;
        q.Distribution=full||!q.Distribution;q.Architecture.Reset();
        if(full||(space==SpaceMode.Lead&&lead!=2))SetSpace(SpaceMode.Lead,2);
        quadActive=2;scene.InvalidateVisual();
    }
    string ModulePicture(Ink i,QuadSet q,Rect box){
        var m=q.Inside;var v=q.Geography??=new(m.S);var map=v.Map;
        var d=m.D;var view=q.Architecture;
        int stage=MicroStage(m);
        RegionId? owner=m.Cell>=0?map.ByCell[m.Cell]:null;
        if(v.Selected is {} last&&last.Driver!=m.Cell&&last.Origin!=m.Cell&&last.Sink!=m.Cell)v.Selected=null;
        if(v.Anchor!=m.Cell){
            v.WirePage=0;v.Anchor=m.Cell;
            if(owner is {} id)v.Page=ModulePage(id);
            if(v.Filter!=null)v.Filter=owner;
        }
        int[] pages=map.List.Select(g=>ModulePage(g.Id)).Distinct().ToArray();
        if(!pages.Contains(v.Page))v.Page=pages[0];
        bool wave=m.Wave!=null;
        string mark=$"{m.S.Epoch}/{m.LastScope}/{stage}/{m.Trace}/{m.Wave?.Index}/{m.Wave?.Corner}/{m.Wave?.Timed}/{v.ActiveOnly}/{v.Filter}/{v.Selected?.Net}";
        if(v.Signature!=mark||v.Image==null){
            map.Sample(stage,m.Wave);v.Projection.RegionImage(map,v.Filter,v.ActiveOnly?m.Trace:null);
            if(v.Selected is {} wire)v.Projection.PlacementRoute(wire.Net);
            v.Image=Optics.Image(v.Projection);v.Signature=mark;
        }
        view.Set(new(0,0,802,455),new(box.X+3,box.Y+2,Math.Max(1,box.Width-6),Math.Max(1,box.Height-4)));
        i.Transform(view.Transform);
        var p=v.Projection.P;double factor=389.0/Math.Max(p.Width,p.Height);
        Rect photo=new(5+(389-p.Width*factor)*.5,5+(389-p.Height*factor)*.5,p.Width*factor,p.Height*factor);
        i.D.DrawImage(v.Image,photo);i.Rect(photo.X,photo.Y,photo.Width,photo.Height,"",1,Line2);
        Point At(NmRect b)=>new(photo.X+factor*p.X(b.X),photo.Y+factor*p.Y(b.Y));
        if(v.Selected is {} route){
            foreach(int endpoint in new[]{route.Driver,route.Sink}){
                var spot=At(d.Chips[endpoint].Bounds);
                i.Circle(spot.X,spot.Y,4,endpoint==route.Sink?Mint:Gold,Bg,1.4);
            }
        }
        if(m.Chip is {} c){
            var pt=At(c.Bounds);i.Circle(pt.X,pt.Y,6,"",Bg,4);i.Circle(pt.X,pt.Y,6,"",Gold,1.7);
            i.Circle(pt.X,pt.Y,1.65,Gold);
            if(stackDrawing)linkTo[2]=view.Transform.Transform(pt);
        }
        QuadZone(i,view,photo,"quad-region-map",()=>{
            var at=view.Inverse.Transform(scene.Pointer);
            int x=(int)(p.Left+(at.X-photo.Left)/factor/p.PixelsPerNm);
            int y=(int)(p.Top-(at.Y-photo.Top)/factor/p.PixelsPerNm);
            int id=d.FindCell(x,y);
            if(id<0){Notify("落点在单元间隙，试试邻近的位置。");return;}
            QuadChoose(id);
        },"点实际放置位置查看单元。颜色表示归属，金圈为当前实例。");
        void Key(double x,double y,double w,string text,string key,bool active,Action go,string hint){
            var r=new Rect(x,y,w,28);
            i.Rect(x,y,w,28,active?Teal:HoverQuad(i,view,r)?Line2:"#142331",4,active?"#39847A":Line);
            i.T(text,x+w/2,y+4,13.3,active?Mint:Bright,true,0,w-3,.5);
            QuadZone(i,view,r,"quad-region-"+key,go,hint);
        }
        Key(5,404,87,"全部模块","clear",v.Filter==null,()=>{v.Filter=null;scene.InvalidateVisual();},"清除单个模块的筛选");
        Key(98,404,114,QuadTraceName(),"mask",v.ActiveOnly,()=>{v.ActiveOnly=!v.ActiveOnly;scene.InvalidateVisual();},
            "切换归属底图与当前高亮方式。按单元外框着色，导通条件是单元内至少有一只开关导通。");
        if(v.Selected is {} link){
            int originNet=FirstOutput(d.Chips[link.Origin]);
            void Here(int j,int n){v.Filter=null;QuadChoose(j,net:n);}
            Key(219,404,50,"源门","origin",m.Cell==link.Origin,()=>Here(link.Origin,originNet),"上游源门 "+d.Chips[link.Origin].Name);
            Key(274,404,57,"驱动","drive",m.Cell==link.Driver,()=>Here(link.Driver,link.Net),"实际驱动 "+d.Chips[link.Driver].Name);
            Key(336,404,57,"接收","load",m.Cell==link.Sink,()=>Here(link.Sink,link.Net),"输入端 "+d.Chips[link.Sink].Name);
        }else i.T(m.Chip?.Name??d.Key.ToUpperInvariant(),389,409,14,Gold,true,1,165,1);
        i.T(v.Selected is {} cut?$"金线   {d.Nets[cut.Net]}   /   {d.Chips[cut.Driver].Name} → {d.Chips[cut.Sink].Name}":d.Key.ToUpperInvariant()+"   /   "+(wave?"事件采样":"稳态采样")+"   ·   单元位置按 GDS 坐标绘制",5,436,12.8,Sub,false,0,393);
        string[] tabs=["处理器","系统","存储","工艺"];
        for(int j=0;j<pages.Length;j++){
            int tab=pages[j];
            Key(408+j*95,4,90,tabs[tab],"page-"+tab,v.Page==tab,()=>{v.Page=tab;scene.InvalidateVisual();},"查看这个分类下的所有已布置实例");
        }
        i.T("模块",414,42,13,Dim,true);
        double[] ends=[599,661,718,792];string[] labels=["实例","依赖","翻转","导通管"];
        for(int j=0;j<4;j++)i.T(labels[j],ends[j],42,13,Dim,true,0,70,1);
        int row=0;
        foreach(var g in map.List.Where(g=>ModulePage(g.Id)==v.Page)){
            var stats=map.Stats[(int)g.Id];double y=65+row++*27;
            var rect=new Rect(408,y,389,25);
            bool selected=g.Id==owner;string tint=$"#{g.Rgb:X6}";
            i.Rect(rect.X,y,rect.Width,25,selected?"#273B44":HoverQuad(i,view,rect)?Line2:row%2==1?"#101E2A":"#0A141E",3);
            i.Rect(414,y+7,6,11,tint,1);i.T(g.Label,427,y+2.5,13.4,selected?Gold:Bright,true,0,109);
            int[] values=[g.Cells.Length,stats.Dependent,stats.Edges,stats.On];
            for(int z=0;z<4;z++)i.T(values[z].ToString(),ends[z],y+2.5,13.3,values[z]==0?Dim:z==1?Mint:z==2?Gold:Sub,true,1,z==3?73:60,1);
            void Pick(){
                v.Filter=g.Id;v.ActiveOnly=false;v.Selected=null;
                int representative=stats.Representative;
                if(g.Id==RegionId.Alu&&ContainsAdder&&QuadCarry(m,15) is var chosen&&chosen>=0)representative=chosen;
                QuadChoose(representative);
            }
            QuadZone(i,view,rect,"quad-region-pick-"+g.Id,Pick,
                $"{g.Label}    ·    {g.Cells.Length:N0} 个实例    {g.Registers:N0} 触发器    {g.Mos:N0} MOS\n依赖列统计本阶段关联的单元，翻转列统计输出变化的网，导通列统计栅控开关。点选后放大一个实际实例。");
        }
        i.L(408,288,794,288,Line2);
        if(owner is {} here){
            var group=map.Groups[here];
            var links=group.Inputs.GroupBy(n=>n.From).Select(h=>(Id:h.Key,Input:true,Count:h.Count()))
                .Concat(group.Outputs.GroupBy(n=>n.To).Select(h=>(Id:h.Key,Input:false,Count:h.Count())))
                .OrderBy(h=>h.Id>=RegionId.Clock).ThenByDescending(h=>h.Count).ToArray();
            int count=Math.Max(1,(links.Length+2)/3);
            v.WirePage=Math.Clamp(v.WirePage,0,count-1);
            i.T("穿过 "+group.Label+" 边界的线网",412,300,14,Ice,true,0,242);
            if(count>1){
                Key(671,294,29,"‹","prev",false,()=>{v.WirePage=(v.WirePage+count-1)%count;scene.InvalidateVisual();},"上一组连接");
                i.T($"{v.WirePage+1}/{count}",734,299,13,Sub,true,1,60,.5);
                Key(767,294,29,"›","next",false,()=>{v.WirePage=(v.WirePage+1)%count;scene.InvalidateVisual();},"下一组连接");
            }
            if(links.Length==0)i.T("当前类别没有可跨模块追踪的逻辑连接。",412,337,13,Sub);
            foreach(var (j,g) in links.Skip(v.WirePage*3).Take(3).Index()){
                var edge=map.Best(group,g.Id,g.Input,m.V,m.Old)!.Value;
                var remote=map.Groups[g.Id];
                double y=329+j*34;var r=new Rect(409,y,388,30);
                bool flip=m.Old[edge.Net]!=m.V[edge.Net];
                i.Rect(409,y,388,30,HoverQuad(i,view,r)?Line2:"#11212F",4);
                i.T((g.Input?"来自   ":"送往   ")+remote.Label,417,y+5,13.5,Bright,true,0,146);
                i.T(g.Count+" 网",621,y+5,13,Sub,false,0,56,1);
                i.T(d.Nets[edge.Net],635,y+5,13,Ice,true,1,99);
                i.T(flip?$"{m.Old[edge.Net]}→{m.V[edge.Net]}":m.V[edge.Net].ToString(),786,y+5,14,flip?Gold:Mint,true,1,48,1);
                QuadZone(i,view,r,"quad-region-boundary-"+j,()=>{
                    // A buffered source is shown with its own output. Do not
                    // assign an unrelated downstream net to the origin cell.
                    int target=g.Input?edge.Driver:edge.Sink;
                    v.Filter=null;v.Selected=edge;
                    QuadChoose(target,net:edge.Net);
                },$"{d.Chips[edge.Origin].Name}  →  {d.Chips[edge.Driver].Name}  →  {d.Chips[edge.Sink].Name}\n点选追踪末级物理线网 {d.Nets[edge.Net]}。每个接收模块内同一条线只计一次。");
            }
            i.T($"主输入变化 {map.PrimaryChanges} 网    /    独立于各模块的输出翻转",411,435,12.7,Sub);
        }else i.T("选一个模块，查看进入或离开它的线网。",409,315,13.5,Sub);
        i.Pop();
        return "点模块查位置，点跨模块连接查线网    /    依赖按单元，翻转按输出网，导通按 MOS。";
    }
}

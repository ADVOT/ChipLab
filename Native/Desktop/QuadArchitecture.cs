using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    static void QuadZone(Ink i,View2D view,Rect source,string key,Action go,string tip,Action? more=null){
        var box=Rect.Transform(source,view.Transform);
        box.Intersect(view.Area);
        if(box.IsEmpty||box.Width<1||box.Height<1)return;
        var inverse=view.Inverse;
        i.Surface?.Zones.Add(new(box,key,go,tip,more,pt=>source.Contains(inverse.Transform(pt))));
    }
    static bool HoverQuad(Ink i,View2D view,Rect r)=>view.Area.Contains(i.Pointer)&&r.Contains(view.Inverse.Transform(i.Pointer));
    string QuadArchitecture(Ink i,QuadSet q,Rect box){
        if(area==Area.Cpu)return PathDrawing(i,q,q.PathFrame,box);
        var source=q.Architecture;
        // A navigator is a full-context map. Its tiny bounds must never
        // replace the magnified camera or its inverse hit-test transform.
        var view=i.Surface!=null||stackDrawing?source:new View2D();
        var m=q.Inside;var b=RootBlock;
        int current=UnitFor(m,m.Cell);
        var region=new Rect(box.X+6,box.Y+3,box.Width-12,box.Height-6);
        view.Set(new(0,0,600,216),region);i.Transform(view.Transform);
        bool wave=m.Wave!=null;
        uint? Value(int[] bus)=>wave?q.Source!.Read(bus,m.V):F.Word(bus);
        string Driven(int[] bus)=>Value(bus) is uint v?FormatBus(v,bus.Length):"未映射";
        bool Flipped(int[] bus)=>q.Source!.Changed(bus,m.V,m.Old);
        bool picked(Part p)=>current>=p.First&&current<p.End;

        {
            bool active=C.Linked&&C.Memory.Active&&!C.End;
            uint? setValue=Value(F.Cache.Bus("Set")),tagValue=Value(F.Cache.Bus("Tag")),wordValue=Value(F.Cache.Bus("Off"));
            for(int way=0;way<4;way++)i.T("WAY "+way,112+way*137,3,14.5,Ice,true,1,94,.5);
            for(int set=0;set<4;set++){
                var ways=C.Ways(set);
                i.T("S"+set,8,32+set*41,15.3,setValue==set&&active?Gold:Sub,true,1);
                for(int way=0;way<4;way++){
                    var entry=ways[way];
                    double x=43+138*way,y=24+41*set;
                    var r=new Rect(x,y,130,35);
                    var group=C.Groups[set];
                    int[] rankBus=group.Child("LRU").Bus("R"+way),validBus=group.Bus("V"+way),tagBus=group.Bus("T"+way);
                    uint? rank=Value(rankBus),valid=Value(validBus),tag=Value(tagBus);
                    bool hit=wave?Flipped(rankBus)||Flipped(validBus)||Flipped(tagBus):active&&C.Set==set&&C.Way==way;
                    bool block=q.Choice!=null?q.Choice.Part==entry.Block.Owner:picked(entry.Block.Owner!);
                    bool order=q.Choice!=null?q.Choice.Part==entry.RankBlock.Owner:picked(entry.RankBlock.Owner!);
                    bool lit=hit||block||order;
                    if(stackDrawing&&(block||order))linkTo[2]=view.Transform.Transform(new Point(x+(block?37:104),y+17));
                    string ink=hit?C.Hit?Mint:MapControl:lit?Ice:Sub;
                    i.Rect(x,y,130,35,hit?Alpha(ink,.13):HoverQuad(i,view,r)?Lift:Pane,0,hit?ink:Line2,hit?1.6:.9);
                    if(block||order)i.Rect(x+(block?0:76),y,block?76:54,35,Alpha(Gold,.09),0,Gold,2.1);
                    i.T(valid==null?"—":valid==1?tag==null?"T?":$"T{tag:D2}":"空",x+9,y+7,15.1,valid==1?Bright:Dim,true,1,59);
                    i.L(x+76,y+5,x+76,y+30,Line2);
                    i.T("R"+(rank?.ToString()??"?"),x+92,y+7,15.1,ink,true,1,33);
                    QuadZone(i,view,new Rect(x,y,76,35),"quad-block-"+set+"-"+way,()=>QuadChoosePart(entry.Block.Owner!,$"block-{entry.Block.Owner!.Id}","数据块"),
                        "组 "+set+"  /  路 "+way+"  ·  "+(valid==1?string.Join("  ",Enumerable.Range(1,4).Select(t=>Driven(entry.Block.Pin("Out"+t)))):"无效行"));
                    QuadZone(i,view,new Rect(x+76,y,54,35),"quad-rank-"+set+"-"+way,()=>QuadChoosePart(entry.RankBlock.Owner!,$"rank-{entry.RankBlock.Owner!.Id}","LRU 秩"),
                        "查看排名寄存器与更新逻辑。0 最旧，3 最新。");
                }
            }
            i.T($"TAG {tagValue:D2}      SET {setValue}      WORD {wordValue}",44,191,14.2,Ice,true,1,354);
            i.T(wave?"Found   "+Driven(F.Cache.Bus("Found")):active?(C.Hit?"命中":"未命中")+"    →    W"+C.Way:"等待请求",580,190,15.4,active?C.Hit?Mint:Gold:Dim,true,0,190,1);
        }
        i.Pop();
        if(wave)return "时钟内的网表源端电平    /    阶段和指令为本拍稳态标注，回放不重新提交。";
        return C.Memory+"    /    R0 最旧，R3 最新。点标签查数据，点 R 查排名。";
    }
}

using ChipLab.Silicon;
namespace ChipLab.Desktop;

// A local proof from one placed cell to the first touching M1. Only pieces
// with identical SPICE node, valid contact type, and touching GDS geometry
// participate. Never extrapolate a local net to a nearby M1 rectangle.
sealed class DeviceEvidence
{
    public readonly Placement Cell;
    public readonly int Mos;
    public readonly Device Fet;
    public readonly NmRect Gate;
    public readonly int[] Levels;
    public readonly HashSet<Prism> Feed=[];
    public readonly HashSet<int> Routing=[];
    public readonly int GateNet;
    public readonly HashSet<Prism> Contacts=[];
    public readonly DiffusionEdge[] Edges;
    public readonly Prism[] Chain;
    public readonly int Peer;
    public readonly bool Shared;
    public readonly int Last;
    public bool Global=>Cell.PinNet(Fet.Gate)>=0;
    public bool HasContact=>Last>=7;
    public string GateName=>Cell.M.Nodes[Fet.Gate];
    public string Connection=>Last switch {
        10=>"已沿栅网接入 M1",9=>"已追到 Mcon，未确认 M1",8 when !Global=>"单元内部网 · 到 LI1 为止",
        8=>"已到 LI1，本段无 M1",7=>"已找到栅接触，继续沿网查找",_=>"这里没有直连触点，需沿网追踪"};
    public static string Layer(int layer)=>layer switch{4=>"扩散",6=>"poly",7=>"Licon",8=>"LI1",9=>"Mcon",10=>"M1",_=>"—"};
    public static bool Joined(Prism a,Prism b){
        if(a.Node<0||a.Node!=b.Node)return false;
        if(a.Layer>b.Layer)(a,b)=(b,a);
        var joint=StackPatch.Meet(a.XY,b.XY);
        if(a.Layer==b.Layer)return a.Layer is 4 or 6 or 8 or 10&&joint.Height>=0&&joint.Width>=0&&joint.Height+joint.Width>0;
        if(joint.Width<=0||joint.Height<=0||Math.Abs(a.Top-b.Bottom)>.101)return false;
        if(b.Layer==7)return a.Layer==(b.Material==MaterialTag.PolyContact?6:4);
        return a.Layer is 7 or 8 or 9&&b.Layer==a.Layer+1;
    }
    public DeviceEvidence(VolumeStack world,Placement c,int mos){
        Cell=c;Mos=mos;Fet=c.M.Mos[mos];Gate=c.DeviceBox(mos);
        GateNet=c.PinNet(Fet.Gate);
        var map=world.Terminals[c.MasterId];
        Edges=map.Contacts[mos];
        Shared=Edges.Any(e=>map.At(c,c.Transform(e.Island),e.Node).Length>1);
        var all=world.Templates[c.MasterId].Where(p=>p.Layer is 4 or 6 or 7 or 8 or 9 or 10&&p.Node>=0)
            .Select(p=>p with{XY=c.Transform(p.XY)}).ToArray();
        var seed=all.First(p=>p.Layer==6&&p.Mos==mos);
        var previous=new Dictionary<Prism,Prism>();
        var queue=new Queue<Prism>();queue.Enqueue(seed);Feed.Add(seed);
        double Distance(Prism p)=>Math.Abs((double)p.XY.X-Gate.X)+Math.Abs((double)p.XY.Y-Gate.Y);
        while(queue.TryDequeue(out var p)){
            foreach(var next in all.Where(x=>!Feed.Contains(x)&&Joined(p,x)).OrderBy(Distance)){
                previous[next]=p;Feed.Add(next);queue.Enqueue(next);
            }
        }
        // SKY130 HD pin access can be LI1 in the library with the actual
        // Mcon and M1 supplied by the routed design. Check both the final
        // global net index and the geometric overlap. Do not extend past
        // the first touching segment or assign a package net to local nodes.
        if(GateNet>=2&&!Feed.Any(p=>p.Layer==10)){
            var window=c.Bounds.Expand(720);
            var nearby=new List<int>();world.Die.Tracks.Query(window,nearby);
            var pins=nearby.Distinct().Select(j=>(j,mask:world.Die.Routes[j]))
                .Where(a=>a.mask.Net==GateNet&&a.mask.Layer is 9 or 10&&a.mask.Rect.Touches(window))
                .Select(a=>(a.j,p:new Prism(a.mask.Rect,world.Profile[a.mask.Layer].Bottom,world.Profile[a.mask.Layer].Top,
                    a.mask.Layer,Fet.Gate,-1,MaterialTag.Mask))).ToArray();
            foreach(int k in new[]{9,10}){
                foreach(var (j,piece) in pins.Where(q=>q.p.Layer==k).OrderBy(q=>Distance(q.p))){
                    var src=Feed.Where(x=>x.Layer==k-1&&Joined(x,piece)).OrderBy(Distance).FirstOrDefault();
                    if(src.Layer!=k-1)continue;
                    Routing.Add(j);
                    if(Feed.Add(piece))previous[piece]=src;
                    if(k==10)break;
                }
            }
        }
        // Keep the contiguous route back to the gate, not just the nearest
        // via on each layer. Read it in either direction; this is not timing.
        var end=Feed.OrderByDescending(x=>x.Layer).ThenBy(Distance).First();
        Last=end.Layer;
        var path=new List<Prism>{end};
        while(previous.TryGetValue(end,out var before)){path.Add(before);end=before;}
        path.Reverse();Chain=path.ToArray();
        Levels=Chain.Select(p=>p.Layer).Distinct().ToArray();
        foreach(var x in Chain.Where(x=>x.Layer==7))Contacts.Add(x);
        // The source or drain may have a common island. We annotate the
        // closest proven contact, not a stand-in contact on every terminal.
        foreach(var side in Edges.GroupBy(e=>e.Left)){
            var ds=side.Select(e=>c.Transform(e.Island)).ToHashSet();
            var pool=all.Where(p=>p.Layer==4&&ds.Contains(p.XY)).ToHashSet();
            var walk=new Queue<Prism>(pool);
            while(walk.TryDequeue(out var x))
                foreach(var n in all)if(n.Layer==4&&Joined(n,x)&&pool.Add(n))walk.Enqueue(n);
            if(all.Where(x=>x.Layer==7&&pool.Any(p=>Joined(p,x))).OrderBy(Distance).FirstOrDefault() is {Layer:7} closest)
                Contacts.Add(closest);
        }
        Peer=-1;
        foreach(var p in Feed.Where(x=>x.Layer==4).OrderBy(Distance)){
            var neighbor=map.At(c,p.XY,p.Node).FirstOrDefault(x=>x.Mos!=mos);
            if(neighbor.Height>0){Peer=c.FirstDevice+neighbor.Mos;break;}
        }
    }
    public Prism[] Flight{
        get{
            var run=new List<Prism>();
            for(int i=0;i<Chain.Length;i++)if(i==0||Chain[i].Layer!=Chain[i-1].Layer)run.Add(Chain[i]);
            return run.ToArray();
        }
    }
}

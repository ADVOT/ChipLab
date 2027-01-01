namespace ChipLab.Silicon;

// A witness contains only masks present in the layout. No edges are ever
// inferred from equal net names. The net id is just a spatial search filter.
public readonly record struct Landing(int Cell,int Node,int Mos,char Side,int Tile,int X,int Y){
    public bool IsPad=>Side=='P';
    public bool IsPort=>Side=='O';
    public string Title(Die d){
        if(Cell<0)return IsPad?"探针焊盘":"核心端子";
        var c=d.Chips[Cell];
        return c.Name+"."+c.M.Nodes[Node]+(Mos>=0?"   T"+(c.FirstDevice+Mos)+"."+Side:"");
    }
}
public readonly record struct ConductorTile(int Cell,int Index,int Layer,NmRect Box){
    public bool Via=>Layer is 7 or 9 or 11 or 13 or 15 or 17;
    public bool External=>Cell==-2;
    public bool Joins(ConductorTile other){
        var a=Box;var b=other.Box;
        int x=Math.Min(a.Right,b.Right)-Math.Max(a.Left,b.Left);
        int y=Math.Min(a.Top,b.Top)-Math.Max(a.Bottom,b.Bottom);
        if(x<0||y<0||x+y==0)return false;
        if(Layer==other.Layer)return !Via;
        if(x==0||y==0||Via==other.Via)return false;
        int cut=Via?Layer:other.Layer,metal=Via?other.Layer:Layer;
        return cut==7?metal is 4 or 5 or 6 or 8:Math.Abs(cut-metal)==1;
    }
}

public sealed record MaskWalk(Conductor Graph,Landing Start,Landing Finish,int[] Path,int Cursor=-1)
{
    public int Step=>Cursor>=0?Path[Cursor]:-1;
    public string Label=>$"{Graph.Name} · {Start.Tile} → {Finish.Tile} · {Cursor}";
}
public sealed class Conductor
{
    public readonly Die Die;
    public readonly int Net;
    public readonly Placement? Local;
    public readonly int Node;
    public readonly string Name;
    public readonly ProbeFrame? Probe;
    public readonly List<ConductorTile> Tiles=new(64);
    public readonly List<Landing> Ends=new(10);
    public readonly Terminal? Terminal;
    public int ComponentCount{get;private set;}
    public int OpenCuts{get;private set;}
    public int Edges{get;private set;}
    public string Key=>Die.Key+"/"+Name;
    readonly List<int>?[] links;
    int[] from=[],cost=[];
    int source=-1;
    public Conductor(Die d,int net,Terminal? terminal=null,ProbeFrame? probe=null,Placement? local=null,int node=-1){
        Die=d;Net=net;Terminal=terminal;Local=local;Node=node;
        if(local==null){
            if(net<2||net>=d.Nets.Length||terminal!=null&&terminal.Net!=net||
               probe!=null&&probe.Die!=d)throw new ArgumentOutOfRangeException(nameof(net));
            Name=d.Nets[net];
            foreach(int i in d.NetRoutes[net]){
                var r=d.Routes[i];
                Tiles.Add(new(-1,i,r.Layer,r.Rect));
            }
            if(d.Driver[net]>=0)AddPins(d.Chips[d.Driver[net]]);
            // Duplicated load ids are legal if one net reaches two different
            // pins on a single instance. Each electrode appears exactly once.
            int previous=-1;
            foreach(int k in d.Loads[net]){
                if(k!=previous&&k!=d.Driver[net])AddPins(d.Chips[k]);
                previous=k;
            }
            if(terminal!=null){
                var b=terminal.Box();
                int i=Tiles.FindIndex(s=>s.Cell<0&&s.Layer==terminal.Layer&&s.Box.Contains(b.X,b.Y));
                if(i<0)i=Tiles.FindIndex(s=>s.Cell<0&&s.Layer==terminal.Layer&&s.Box.Touches(b));
                if(i<0)throw new InvalidDataException(Name+" 端子无布线");
                var r=Tiles[i].Box;
                Ends.Add(new(-1,-1,-1,'O',i,(Math.Max(b.Left,r.Left)+Math.Min(b.Right,r.Right))/2,
                    (Math.Max(b.Bottom,r.Bottom)+Math.Min(b.Top,r.Top))/2));
                if(probe!=null){
                    Probe=probe;
                    var site=probe.Sites[net].Single();
                    foreach(int j in probe.Traces[net]){
                        var metal=probe.Shapes[j].Mask;
                        Tiles.Add(new(-2,j,metal.Layer,metal.Rect));
                        if(probe.Shapes[j].Site==site.Id&&metal.Layer==18)
                            Ends.Add(new(-2,-1,-1,'P',Tiles.Count-1,site.Window.X,site.Window.Y));
                    }
                    if(Ends.Count(p=>p.IsPad)!=1)throw new InvalidDataException(Name+" 探针无 M5");
                }
            }
        }else{
            if(local!=d.Chips[local.Index]||net!=-1||node<local.Nets.Length||node>=local.M.Nodes.Length)
                throw new ArgumentException("要求单元内部节点");
            Name=local.Name+"."+local.M.Nodes[node];
            AddNode(local,node);
        }
        if(Tiles.Count==0)throw new InvalidDataException(Key+" 没有导体");
        links=new List<int>?[Tiles.Count];
        Connect();
    }
    public static Conductor Inside(Die d,Placement c,int node)=>new(d,-1,local:c,node:node);
    void AddPins(Placement c){
        for(int i=0;i<c.Nets.Length;i++)if(c.Nets[i]==Net)AddNode(c,i);
    }
    void AddNode(Placement c,int pin){
        int begin=Tiles.Count,n=Ends.Count;
        for(int j=0;j<c.M.Masks.Length;j++){
            var q=c.M.Masks[j];
            if(q.Net==pin&&q.Layer is >=4 and <=18)Tiles.Add(new(c.Index,j,q.Layer,c.Transform(q.Rect)));
        }
        for(int k=0;k<c.M.Mos.Length;k++){
            var t=c.M.Mos[k];var b=t.Rect;
            if(pin==t.Gate)Electrode(k,'G',6,b.X,b.Y);
            if(pin==t.Source)Electrode(k,'S',4,t.DrainLeft?b.Right:b.Left-1,b.Y);
            if(pin==t.Drain)Electrode(k,'D',4,t.DrainLeft?b.Left-1:b.Right,b.Y);
        }
        // Constant ties and protection diodes have no MOS terminal at the pin.
        if(n==Ends.Count){
            for(int i=begin;i<Tiles.Count;i++){
                var s=Tiles[i];
                if(s.Layer!=8)continue;
                Ends.Add(new(c.Index,pin,-1,'I',i,s.Box.X,s.Box.Y));break;
            }
            if(Ends.Count==n)throw new InvalidDataException($"{Name}: {c.Name}/{c.M.Nodes[pin]} 没有可定位的电极或局部互连");
        }
        void Electrode(int k,char side,int layer,int x,int y){
            var pt=c.Transform(new(x,y,x+1,y+1));
            for(int i=begin;i<Tiles.Count;i++){
                var q=Tiles[i];
                if(q.Layer==layer&&q.Box.Contains(pt.X,pt.Y)){
                    Ends.Add(new(c.Index,pin,k,side,i,pt.X,pt.Y));return;
                }
            }
            throw new InvalidDataException($"{Name}: 缺失 {c.Name}/{k}.{side} 的物理图形");
        }
    }
    void Connect(){
        // Plane sweep over this conductor alone. Sharing a corner or two
        // parallel cuts is never enough to join two pieces of material.
        int n=Tiles.Count;
        var sorted=new int[n];var x=new int[n];
        for(int j=0;j<n;j++){sorted[j]=j;x[j]=Tiles[j].Box.Left;}
        Array.Sort(x,sorted);
        for(int a=0;a<n;a++){
            int i=sorted[a];var s=Tiles[i];
            for(int b=a+1;b<n&&x[b]<=s.Box.Right;b++){
                int j=sorted[b];
                if(!s.Joins(Tiles[j]))continue;
                (links[i]??=new(3)).Add(j);
                (links[j]??=new(3)).Add(i);
                Edges++;
            }
        }
        int[] queue=new int[n];
        bool[] seen=new bool[n];
        for(int i=0;i<n;i++){
            if(Tiles[i].Via){
                int sides=0;
                if(links[i]!=null)foreach(int j in links[i]!)sides|=Tiles[j].Layer<Tiles[i].Layer?1:2;
                if(sides!=3)OpenCuts++;
            }
            if(seen[i])continue;
            ComponentCount++;int end=1;queue[0]=i;seen[i]=true;
            for(int k=0;k<end;k++){
                var list=links[queue[k]];
                if(list!=null)foreach(int j in list)if(!seen[j]){seen[j]=true;queue[end++]=j;}
            }
        }
    }
    public int[] Path(Landing a,Landing b){
        if(!Ends.Contains(a)||!Ends.Contains(b))throw new ArgumentException("该端点不属于此线网");
        if(source!=a.Tile){
            source=a.Tile;
            int n=Tiles.Count;
            from=new int[n];cost=new int[n];Array.Fill(cost,-1);
            int[] queue=new int[n];queue[0]=source;cost[source]=0;int end=1;
            for(int k=0;k<end;k++){
                int i=queue[k];var neighbors=links[i];if(neighbors==null)continue;
                foreach(int j in neighbors)if(cost[j]<0){
                    cost[j]=cost[i]+1;from[j]=i;queue[end++]=j;
                }
            }
        }
        if(cost[b.Tile]<0)return [];
        int[] path=new int[cost[b.Tile]+1];
        for(int j=b.Tile;;j=from[j]){
            path[cost[j]]=j;
            if(j==source)return path;
        }
    }
    public NmRect Extent(IEnumerable<int> path){
        int x0=int.MaxValue,x1=int.MinValue,y0=int.MaxValue,y1=int.MinValue;
        foreach(int i in path){
            var b=Tiles[i].Box;
            x0=Math.Min(b.Left,x0);y0=Math.Min(b.Bottom,y0);x1=Math.Max(b.Right,x1);y1=Math.Max(b.Top,y1);
        }
        return new(x0,y0,x1,y1);
    }
}

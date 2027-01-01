using System.Runtime.CompilerServices;
using static ChipLab.Desktop.CircuitBook;
namespace ChipLab.Desktop;

// Prove an arrow using ONLY the topology of the source sheet. Unique output,
// ordered bit IDs, a physical segment separating that output from a load.
// Neither signal level, distance nor the order in the .circ file is a direction.
sealed class CircuitDirection
{
    static readonly ConditionalWeakTable<ChipLab.Engine.Layout,CircuitDirection> index=new();
    public static CircuitDirection Read(Block b)=>index.GetValue(b.Sheet(),_=>new(b));
    public int Proved{get;private set;}
    public int Parts{get;private set;}
    public int Checked{get;private set;}
    readonly Dictionary<Segment,sbyte[]> signed=new(ReferenceEqualityComparer.Instance);
    public sbyte[] Directions(Segment line)=>signed[line];

    // A directed cut identifies not just a direction, but exactly which
    // receiving sockets would lose this source if the span were removed.
    // Use local thread IDs and original coordinates. Different instances of a
    // child layout have different evaluated net numbers but share this proof.
    readonly Dictionary<sbyte[],(int First,int Last)[]> subtrees=[];
    readonly Dictionary<(int Bit,int X,int Y),int> order=[];
    public bool LeadsTo(Span span,int n,Port receiver){
        if(!receiver.Load)return false;
        var row=signed[span.Segment];var point=receiver.End.At;
        for(int i=0;i<row.Length;i++){
            if(span.Bits[i]!=n||row[i]==0)continue;
            int local=span.Segment.Bits[i];
            if(!receiver.End.Bits.Contains(local)||!order.TryGetValue((local,point[0],point[1]),out int visit))continue;
            var (a,b)=subtrees[row][i];
            if(visit>=a&&visit<=b)return true;
        }
        return false;
    }

    readonly record struct Link(int A,int B,sbyte[]? Output,int Slot);
    sealed class Graph{
        readonly Dictionary<(int,int),int> vertices=[];
        readonly List<List<(int Edge,int To)>> neighbors=[];
        readonly List<Link> edges=[];
        readonly HashSet<int> loads=[];
        readonly Dictionary<string,int> joins=[];
        int origin=-1,drivers;
        int Site(int x,int y){
            if(vertices.TryGetValue((x,y),out int v))return v;
            vertices[(x,y)]=v=vertices.Count;neighbors.Add([]);return v;
        }
        void Connect(int a,int b,sbyte[]? destination=null,int slot=-1){
            if(a==b)return;
            int id=edges.Count;edges.Add(new(a,b,destination,slot));neighbors[a].Add((id,b));neighbors[b].Add((id,a));
        }
        public void Segment(int[] coordinates,sbyte[] row,int slot)=>
            Connect(Site(coordinates[0],coordinates[1]),Site(coordinates[2],coordinates[3]),row,slot);
        public void Term(Port p){
            var at=p.End.At;int v=Site(at[0],at[1]);
            // This graph belongs to exactly one local wire thread. Repeated
            // positions within the same port were removed before this call.
            if(p.Part.Name is "Tunnel" or "Splitter"){
                if(p.Part.Name=="Tunnel"&&p.Part.Label.Length==0)return;
                string id=p.Part.Name=="Tunnel"?"T"+p.Part.Label:"S"+p.Part.Id;
                if(!joins.TryAdd(id,v))Connect(joins[id],v);
            }else if(p.Source){origin=v;drivers++;}
            else if(p.Load)loads.Add(v);
        }
        public void Solve(CircuitDirection proof,int bit){
            if(drivers!=1||loads.Count==0)return;
            int[] seen=new int[neighbors.Count],low=new int[neighbors.Count];int time=0;
            int Visit(int v,int parent){
                seen[v]=low[v]=++time;
                int targets=loads.Contains(v)?1:0;
                foreach(var (id,w) in neighbors[v]){
                    if(id==parent)continue;
                    if(seen[w]>0){low[v]=Math.Min(low[v],seen[w]);continue;}
                    int below=Visit(w,id);targets+=below;low[v]=Math.Min(low[v],low[w]);
                    var edge=edges[id];
                    if(edge.Output==null||below==0||low[w]<=seen[v])continue;
                    edge.Output[edge.Slot]=(sbyte)(edge.A==v?1:-1);proof.Proved++;
                    proof.subtrees[edge.Output][edge.Slot]=(seen[w],time);
                    if(!App.Testing)continue;
                    // Independent cut test. A bridge cannot be bypassed;
                    // the far island must contain at least one receiver.
                    var near=Island(origin,id);
                    var far=Island(w,id);
                    if(loads.Any(target=>far.Contains(target)!=(seen[target]>=seen[w]&&seen[target]<=time)))
                        throw new InvalidDataException("原图分支与实际断线后的接收端不一致");
                    if(!near.Contains(v)||near.Contains(w)||!far.Overlaps(loads))
                        throw new InvalidDataException("原图方向与断线测试不一致");
                    proof.Checked++;
                }
                return targets;
            }
            Visit(origin,-1);
            foreach(var (position,vertex) in vertices)
                if(loads.Contains(vertex)&&seen[vertex]>0)proof.order[(bit,position.Item1,position.Item2)]=seen[vertex];
        }
        HashSet<int> Island(int root,int omit){
            var group=new HashSet<int>{root};var pending=new Queue<int>();pending.Enqueue(root);
            while(pending.TryDequeue(out int v))foreach(var (id,w) in neighbors[v])
                if(id!=omit&&group.Add(w))pending.Enqueue(w);
            return group;
        }
    }
    CircuitDirection(Block b){
        var graphs=new Dictionary<int,Graph>();
        Graph Get(int id)=>graphs.TryGetValue(id,out var g)?g:graphs[id]=new Graph();
        foreach(var line in b.Sheet().Wires){
            var row=signed[line]=new sbyte[line.Bits.Length];
            subtrees[row]=new (int,int)[row.Length];
            foreach(var (k,n) in line.Bits.Index()){
                Parts++;Get(n).Segment(line.Ends,row,k);
            }
        }
        foreach(var part in b.Drawn())for(int pin=0;pin<part.Symbol.Ports.Length;pin++){
            var p=new Port(part,pin);
            foreach(int n in p.End.Bits.Distinct())Get(n).Term(p);
        }
        foreach(var (bit,g) in graphs)g.Solve(this,bit);
    }
    public int Sense(Span span,int selected=-1){
        var dirs=signed[span.Segment];int answer=0;
        for(int k=0;k<dirs.Length;k++){
            if(selected>=0&&span.Bits[k]!=selected)continue;
            int d=dirs[k];
            if(d==0||answer!=0&&d!=answer)return 0;
            answer=d;
        }
        return answer;
    }
}

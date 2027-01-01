namespace ChipLab.Desktop;

// Query a single teaching wire at one stable sample. Build the adjacency once.
// MUX select, enable, reset and clock are deliberately not data inputs.
// A witness ends at the first enabled D pin. Reaching it proves structural
// dependence, not sensitivity to a perturbation and not a voltage transition.
sealed class CircuitDestinations
{
    public readonly Fabric F;
    readonly int[] first,loads,previous,queue;
    public readonly record struct Stop(int Unit,int Hops);
    public readonly List<Stop> Stops=[];
    public readonly HashSet<int> Visible=[];
    public int Selected{get;private set;}=-1;
    public int Source{get;private set;}=-1;
    public int[] Path{get;private set;}=[];
    long revision=-1;
    int stageMask=-1;
    public CircuitDestinations(Fabric f){
        F=f;int n=f.Values.Length;
        first=new int[n+1];previous=new int[n];queue=new int[n];
        foreach(ref readonly var g in f.Units.AsSpan()){
            first[g.A+1]++;
            if(Second(g))first[g.B+1]++;
        }
        for(int i=1;i<first.Length;i++)first[i]+=first[i-1];
        loads=new int[first[n]];
        int[] pos=(int[])first.Clone();
        for(int u=0;u<f.Units.Length;u++){
            ref readonly var g=ref f.Units[u];
            loads[pos[g.A]++]=u;
            if(Second(g))loads[pos[g.B]++]=u;
        }
        Array.Fill(previous,-1);
    }
    static bool Second(Cell g)=>g.Kind!=Kind.FlipFlop&&g.Design.InputCount>=2&&g.B!=g.A;
    int seen;
    public void Query(Activity flow,int source,int mask){
        if(flow.F!=F||(uint)source>=(uint)F.Values.Length)throw new ArgumentOutOfRangeException(nameof(source));
        if(revision==F.Revision&&stageMask==mask&&Source==source)return;
        int keep=Source==source?Selected:-1;
        revision=F.Revision;stageMask=mask;Source=source;Stops.Clear();
        for(int i=0;i<seen;i++)previous[queue[i]]=-1;
        previous[source]=source;queue[0]=source;seen=1;
        var v=F.Values;
        int head=0,limit=1,depth=0;
        while(head<seen){
            if(head==limit){limit=seen;depth++;}
            int n=queue[head++];
            for(int i=first[n];i<first[n+1];i++){
                int u=loads[i];ref readonly var g=ref F.Units[u];
                if(g.Kind==Kind.FlipFlop){
                    if((flow.Captures[u]&mask)==0||v[g.B]!=1||v[g.C]!=0)continue;
                    if(flow.C.Linked&&F.Owner(u).Parent.Name=="DM")continue;
                    Stops.Add(new(u,depth));continue;
                }
                if(g.Kind==Kind.Mux&&n!=(v[g.C]==0?g.A:g.B))continue;
                if(previous[g.Y]>=0)continue;
                previous[g.Y]=n;queue[seen++]=g.Y;
            }
        }
        Pick(Stops.Any(x=>x.Unit==keep)?keep:Stops.Count==1?Stops[0].Unit:-1);
    }
    public sealed class Branch
    {
        public readonly HashSet<CircuitBook.Span> Spans=new(ReferenceEqualityComparer.Instance);
        public readonly HashSet<TunnelBridge> Bridges=new(ReferenceEqualityComparer.Instance);
        public readonly HashSet<Part> Receivers=[];
    }
    CircuitBook.Page? drawPage;
    Branch? drawBranch;
    public Branch OnSheet(CircuitBook.Page page){
        if(drawPage==page&&drawBranch!=null)return drawBranch;
        var branch=new Branch();
        int n=Source;
        foreach(int gate in Path){
            int input=n;n=F.Units[gate].Y;
            if(!page.Contacts.TryGetValue(input,out var ports))continue;
            Part? owner=F.Owner(gate);
            while(owner!=null&&owner.Parent!=page.Block)owner=owner.Parent.Owner;
            // Only mark a proven receiving pin. Shorted inputs, a raw bus
            // alias or a boundary without a matching socket are not evidence.
            var receivers=ports.Where(p=>p.Load&&(owner==null?p.Part.Name=="Pin":p.Part==owner)).ToArray();
            if(receivers.Length!=1)continue;
            var end=receivers[0];branch.Receivers.Add(end.Part);
            if(page.Segments.TryGetValue(input,out var lines))
                foreach(var line in lines)if(page.Direction.LeadsTo(line,input,end))branch.Spans.Add(line);
            foreach(var hop in page.Bridges)
                if(hop.Directed&&hop.Bits.Contains(input)&&hop.Receivers.Contains(end))branch.Bridges.Add(hop);
        }
        drawPage=page;return drawBranch=branch;
    }
    public void Pick(int u){
        drawPage=null;drawBranch=null;
        Visible.Clear();Selected=u;Path=[];
        if(u<0)return;
        var stop=Stops.Single(t=>t.Unit==u);
        var path=new int[stop.Hops+1];
        int n=F.Units[u].A;Visible.Add(n);
        for(int j=stop.Hops-1;j>=0;j--){
            int gate=F.Drivers[n];
            if(gate<0||F.Units[gate].Kind==Kind.FlipFlop)throw new InvalidDataException("组合路径意外跨越时序边界");
            path[j]=gate;n=previous[n];Visible.Add(n);
        }
        if(n!=Source)throw new InvalidDataException("选中线路和写入路径不一致");
        path[^1]=u;Path=path;
    }
}

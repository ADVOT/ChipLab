using ChipLab.Silicon;
namespace ChipLab.Desktop;

// Incidence comes exclusively from the master MOS table. The placement below
// has no physical units. Equal names on labeled G taps refer to the same node.
// P and N channels in series may share an x position if their ranges do not
// overlap. Different nodes in the same component always get different rows.
sealed class ChannelPlan
{
    public readonly record struct Branch(int Device,int High,int Low,int Column,double Y0,double Y1);
    public readonly record struct Rail(int Node,double Row,int Left,int Right,int Count);
    public readonly Branch[] Edges=[];
    public readonly Rail[] Lines=[];
    public readonly int Columns,Power,Ground;
    public readonly bool Valid,Decap;
    public bool Available=>Valid||Decap;
    public bool Supply(int n)=>n==Power||n==Ground;
    public ChannelPlan(Master m){
        Power=Array.IndexOf(m.Nodes,"VPWR");Ground=Array.IndexOf(m.Nodes,"VGND");
        if(Power<0||Ground<0||m.Mos.Length==0)return;
        if(m.Mos.Any(t=>t.Source==t.Drain)){
            Decap=m.Name.StartsWith("decap_",StringComparison.Ordinal)&&m.Mos.Length==2&&
                m.InPins.Length==0&&m.OutPins.Length==0&&m.Mos.Count(t=>t.P)==1&&m.Mos.All(t=>
                    t.Drain==t.Source&&t.Source==(t.P?Power:Ground)&&t.Gate==(t.P?Ground:Power)&&
                    m.Nodes[t.Bulk]==(t.P?"VPB":"VNB"));
            return;
        }
        int count=m.Nodes.Length;
        var ends=new List<int>[count];for(int n=0;n<count;n++)ends[n]=[];
        foreach(var t in m.Mos){ends[t.Source].Add(t.Drain);ends[t.Drain].Add(t.Source);}
        int[] Distance(int root){
            var seen=Enumerable.Repeat(count+1,count).ToArray();var search=new Queue<int>();
            search.Enqueue(root);seen[root]=0;
            while(search.TryDequeue(out int n)){
                if(n!=root&&Supply(n))continue;
                foreach(int v in ends[n])if(seen[v]>seen[n]+1){seen[v]=seen[n]+1;search.Enqueue(v);}
            }
            return seen;
        }
        var dp=Distance(Power);var dn=Distance(Ground);
        var cluster=Enumerable.Repeat(-1,count).ToArray();
        var groups=new List<List<int>>();
        for(int n=0;n<count;n++){
            if(Supply(n)||ends[n].Count==0||cluster[n]>=0)continue;
            int number=groups.Count;
            var nodes=new List<int>{n};groups.Add(nodes);cluster[n]=number;
            for(int i=0;i<nodes.Count;i++)foreach(int v in ends[nodes[i]])
                if(cluster[v]<0&&!Supply(v)){nodes.Add(v);cluster[v]=number;}
        }
        int Group(Device t)=>Supply(t.Source)?cluster[t.Drain]:cluster[t.Source];
        if(m.Mos.Any(t=>Group(t)<0))return;
        // Stable order from input-driven islands toward outputs. Sequential
        // feedback cycles are broken for ordering only, not electrically.
        var waiting=Enumerable.Range(0,groups.Count).ToHashSet();
        var rows=new double[count];rows[Ground]=1;
        var branches=new List<Branch>();
        while(waiting.Count>0){
            int Pending(int g)=>m.Mos.Where(t=>Group(t)==g).Select(t=>cluster[t.Gate]).Distinct().Count(n=>n!=g&&waiting.Contains(n));
            int g=waiting.OrderBy(Pending).ThenBy(t=>groups[t].Any(n=>m.OutPins.Contains(n))).ThenBy(t=>t).First();
            waiting.Remove(g);
            var order=groups[g].OrderBy(n=>(double)dp[n]/(dp[n]+dn[n])).ThenBy(n=>n).ToArray();
            for(int k=0;k<order.Length;k++)rows[order[k]]=(k+1.0)/(order.Length+1);
            var columns=new List<(int last,double y)>();
            var chunk=new List<(int slot,int top,int bottom)>();
            foreach(var (idx,t) in m.Mos.Index()){
                if(Group(t)!=g)continue;
                bool up=rows[t.Source]<rows[t.Drain];
                chunk.Add((idx,up?t.Source:t.Drain,up?t.Drain:t.Source));
            }
            foreach(var item in chunk.OrderBy(t=>rows[t.top]).ThenBy(t=>rows[t.bottom]).ThenBy(t=>m.Mos[t.slot].Gate)){
                int col=-1;
                for(int k=0;k<columns.Count;k++)if(columns[k].last==item.top){col=k;break;}
                if(col<0)col=columns.FindIndex(v=>v.y<rows[item.top]);
                if(col<0){col=columns.Count;columns.Add(default);}
                columns[col]=(item.bottom,rows[item.bottom]);
                branches.Add(new(item.slot,item.top,item.bottom,Columns+col,rows[item.top],rows[item.bottom]));
            }
            Columns+=columns.Count;
        }
        Edges=branches.OrderBy(b=>b.Device).ToArray();
        var rails=new List<Rail>();
        for(int n=0;n<count;n++){
            var here=Edges.Where(x=>x.High==n||x.Low==n).Select(x=>x.Column).ToArray();
            if(here.Length>0)rails.Add(new(n,rows[n],Supply(n)?0:here.Min(),Supply(n)?Columns-1:here.Max(),here.Length));
        }
        Lines=rails.ToArray();
        if(Edges.Length!=m.Mos.Length||Lines.Sum(l=>l.Count)!=m.Mos.Length*2)
            throw new InvalidDataException(m.Name+" 漏列沟道或端点");
        foreach(var (id,edge) in Edges.Index()){
            var t=m.Mos[id];
            if(edge.Device!=id||edge.Y1<=edge.Y0||!(t.Source==edge.High&&t.Drain==edge.Low||t.Source==edge.Low&&t.Drain==edge.High))
                throw new InvalidDataException(m.Name+" 沟道端子与提取网表不一致");
        }
        Valid=true;
    }
}

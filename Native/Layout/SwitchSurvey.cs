namespace ChipLab.Silicon;

public enum ChannelTrial { Original, Open, Bridge }

// Union only conducting source/drain endpoints. A gate or bulk contact is
// never a channel. Only a supply or an input pin imposes a constant level.
public sealed class SwitchSurvey
{
    public readonly Master Cell;
    public readonly int Selected;
    public readonly ChannelTrial Trial;
    public readonly int[] Baseline,Immediate,Island;
    public readonly bool[] Closed;
    public readonly int[][] Equilibria;
    public readonly int[] Controls;
    public readonly int[] Drives;
    public readonly int[] Changes;
    public bool Conflict=>Immediate.Contains(2);
    public static string Encode(int[] data)=>new(data.Select(n=>"Z01!"[1+n]).ToArray());
    public static string Symbol(int v)=>v switch{-1=>"Z",2=>"争用",0=>"0",1=>"1",_=>"?"};

    public SwitchSurvey(Master m,int[] state,int selected,ChannelTrial trial){
        Cell=m;Trial=trial;Selected=selected;
        if((uint)selected>=m.Mos.Length||state.Length!=m.Nodes.Length||!Enum.IsDefined(trial))
            throw new ArgumentException("invalid channel sample");
        Baseline=state;
        Closed=m.Mos.Select((t,k)=>k==selected&&trial!=ChannelTrial.Original?trial==ChannelTrial.Bridge:t.Conducts(state)).ToArray();
        Drives=Enumerable.Range(0,m.Nodes.Length).Where(j=>m.InPins.Contains(j)||
            m.Nodes[j] is "VPWR" or "VPB" or "VGND" or "VNB").ToArray();
        Controls=m.Mos.Select(t=>t.Gate).Distinct().Except(Drives).ToArray();
        if(Controls.Length>12)throw new InvalidDataException("此标准单元超过控制变量的枚举范围");
        if(Drives.Any(q=>state[q]<0)||Controls.Any(q=>state[q]<0))throw new InvalidDataException("初始栅极或驱动未定");
        var parent=new int[m.Nodes.Length];
        var reach=new int[parent.Length];
        int Root(int k){
            while(parent[k]!=k){
                parent[k]=parent[parent[k]];
                k=parent[k];
            }
            return k;
        }
        int[] Solve(int[] control){
            for(int j=0;j<parent.Length;j++)parent[j]=j;
            foreach(var (k,q) in m.Mos.Index()){
                bool on=k==selected&&trial!=ChannelTrial.Original?trial==ChannelTrial.Bridge:q.Conducts(control);
                if(on)parent[Root(q.Drain)]=Root(q.Source);
            }
            Array.Fill(reach,-1);
            foreach(int j in Drives){
                int root=Root(j);int v=state[j];
                if(reach[root]<0)reach[root]=v;
                else if(reach[root]!=v)reach[root]=2;
            }
            int[] levels=new int[parent.Length];
            for(int k=0;k<levels.Length;k++)levels[k]=reach[Root(k)];
            return levels;
        }
        Immediate=Solve(state);
        Island=Enumerable.Range(0,parent.Length).Select(Root).ToArray();
        Changes=Enumerable.Range(0,parent.Length).Where(k=>Immediate[k]!=Baseline[k]).ToArray();
        var consistent=new List<int[]>();var guess=(int[])state.Clone();
        for(int mask=0;mask<(1<<Controls.Length);mask++){
            foreach(var (j,n) in Controls.Index())guess[n]=(mask>>j)&1;
            var value=Solve(guess);
            if(value.Contains(2)||Controls.Any(k=>guess[k]!=value[k]))continue;
            consistent.Add(value);
        }
        Equilibria=consistent.ToArray();
        if(trial==ChannelTrial.Original){
            var possible=Equilibria.Where(x=>!m.Sequential||x[m.OutPins[0]]==state[m.OutPins[0]]).ToArray();
            if(Changes.Length!=0||possible.Length!=1||!possible[0].SequenceEqual(state))
                throw new InvalidDataException("开关网络与物理单元样本不符 "+m.Name);
        }
    }
    public string Result(int node){
        if(Equilibria.Length==0)return "无解";
        return string.Join(" / ",Equilibria.Select(r=>r[node]).Distinct().Order().Select(Symbol));
    }
    public int[] Connected(int node)=>Enumerable.Range(0,Island.Length).Where(k=>Island[k]==Island[node]).ToArray();
    public IEnumerable<int> Channels(int node)=>Enumerable.Range(0,Cell.Mos.Length)
        .Where(j=>Closed[j]&&Island[Cell.Mos[j].Source]==Island[node]);
}

namespace ChipLab.Silicon;

// DC reachability at the selected digital sample. A node marked Z is not a
// source. The search never crosses a gate oxide or body terminal. Parallel
// channels remain different physical devices even when their S/D nets coincide.
public sealed record DrivePath(int[] Nodes,int[] Devices,bool Alternative,bool ToOutput,int Level)
{
    public static DrivePath? Find(Master m,int[] values,int selected){
        if((uint)selected>=m.Mos.Length||m.Auxiliary||values.Length!=m.Nodes.Length)return null;
        Device wanted=m.Mos[selected];
        int level=values[wanted.Source];
        if(!wanted.Conducts(values)||level<0||level!=values[wanted.Drain]||wanted.Source==wanted.Drain)return null;
        int n=m.Nodes.Length;
        var edges=new List<(int Vertex,int Device)>[n];
        var signal=new bool[n];
        for(int i=0;i<n;i++)edges[i]=[];
        for(int j=0;j<m.Mos.Length;j++){
            var t=m.Mos[j];signal[t.Gate]=true;
            if(!t.Conducts(values)||values[t.Source]!=level||values[t.Drain]!=level||t.Drain==t.Source)continue;
            edges[t.Drain].Add((t.Source,j));edges[t.Source].Add((t.Drain,j));
        }
        // A power rail or an externally driven input terminates the search.
        // This handles transmission gates as well as ordinary static CMOS.
        var source=new bool[n];
        for(int j=0;j<n;j++)
            source[j]=values[j]==level&&(m.Nodes[j] is "VPWR" or "VGND" or "VPB" or "VNB"||m.InPins.Contains(j));
        bool[] seen=new bool[n];
        int[] via=new int[n],path=new int[n];
        int best=n+1;
        int[] chain=[],nodes=[];
        bool output=false;
        void Search(int here,int len,bool includes){
            if(len>=best)return;
            path[len]=here;
            if(source[here]){
                if(includes){best=len;chain=via[..len].Reverse().ToArray();nodes=path[..(len+1)].Reverse().ToArray();}
                return;
            }
            seen[here]=true;
            // With parallel channels there is no need to enumerate all
            // permutations of unrelated parallel devices on this same walk.
            var used=new HashSet<int>();
            foreach(var (there,k) in edges[here]){
                if(seen[there]||k!=selected&&!used.Add(there))continue;
                via[len]=k;Search(there,len+1,includes||k==selected);
            }
            seen[here]=false;
        }
        foreach(var end in m.OutPins)if(values[end]==level)Search(end,0,false);
        if(nodes.Length>0)output=true;
        else for(int j=0;j<n;j++)if(signal[j]&&!source[j]&&values[j]==level)Search(j,0,false);
        if(nodes.Length==0)return null;
        var work=new Queue<int>();
        work.Enqueue(nodes[^1]);seen[nodes[^1]]=true;
        bool alt=false;
        while(work.TryDequeue(out int node)){
            if(source[node]){alt=true;break;}
            foreach(var (next,k) in edges[node]){
                if(k==selected||seen[next])continue;
                seen[next]=true;work.Enqueue(next);
            }
        }
        return new(nodes,chain,alt,output,level);
    }
}

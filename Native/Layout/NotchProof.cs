namespace ChipLab.Silicon;

// Distances are between parallel edges of the same routed metal. Each witness
// keeps the 2-D endpoints reported by KLayout, including its partial edges.
public sealed record NotchGauge(int DistanceNm,int ErrorsAtRule,int[][] EdgePairs)
{
    public int Low=>EdgePairs.Min(p=>p[1]);
    public int High=>EdgePairs.Max(p=>p[1]);
    public int Left=>EdgePairs.Max(p=>Math.Min(p[0],p[2]));
    public int Right=>EdgePairs.Min(p=>Math.Max(p[0],p[2]));
    public double X=>(Left+Right)*.5;
    public bool Match(int[][] boxes,int rule){
        if(EdgePairs.Length!=2||EdgePairs.Any(e=>e.Length!=4||e[1]!=e[3])||
            Right<=Left||High-Low!=DistanceNm||ErrorsAtRule!=(DistanceNm<rule?1:0))return false;
        var cuts=boxes.Where(b=>b[0]<X&&X<b[2]).ToArray();
        return cuts.Any(b=>b[3]==Low)&&cuts.Any(b=>b[1]==High)&&
            cuts.All(b=>b[3]<=Low||b[1]>=High);
    }
}
public sealed record NotchProof(string Key,string Rule,string Signal,string Head,string Units,
    int[] Mask,int[][] MasksChanged,int RequiredNm,int BranchNm,int ViaCount,
    string Gds,string Previous,NotchGauge Before,NotchGauge After,
    int[][] PriorRects,int[][] CurrentRects)
{
    public static NotchProof Load(string folder){
        var p=EpcExperiment.Read<NotchProof>(Path.Combine(folder,"mx1.notch.json"));
        var r=EpcExperiment.Read<ExlRoute>(Path.Combine(folder,"mx1.eco.json"));
        if(p.Key!="mx1"||p.Key!=r.Key||p.Gds!=r.Gds||p.Previous==p.Gds||p.Gds.Length!=64||
            p.Units!="nm"||p.Rule!="met3.2"||p.RequiredNm!=300||r.Name!=p.Head||r.New!=p.Signal||
            !p.Mask.SequenceEqual(new[]{70,20})||!p.Mask.SequenceEqual(r.Layers[5])||
            p.ViaCount!=r.Vias||p.BranchNm!=r.Branch||p.Before.ErrorsAtRule!=1||p.After.ErrorsAtRule!=0||
            !p.Before.Match(p.PriorRects,p.RequiredNm)||!p.After.Match(p.CurrentRects,p.RequiredNm)||
            !p.CurrentRects.Select(b=>string.Join(",",b)).SequenceEqual(r.Changes[5].Gain.Select(b=>string.Join(",",b)))||
            !p.MasksChanged.Select(b=>string.Join("/",b)).SequenceEqual(new[]{"69/20","69/44","70/20"}))
            throw new InvalidDataException("M3 边对、掩膜与 EXL 改线证据不一致");
        return p;
    }
    public (int Cell,int Net) Bind(Die d){
        if(d.Key!=Key||d.Report.Gds!=Gds||!d.ByName.TryGetValue(Head,out int cell))
            throw new InvalidDataException("整片与本次 M3 修复的 GDS 版本不同");
        int n=Array.IndexOf(d.Nets,Signal);
        if(n<2||!d.Loads[n].Contains(cell))throw new InvalidDataException("反相器不在这条线上");
        var metal=new Conductor(d,n);
        foreach(var r in CurrentRects){
            var x=(r[0]+r[2])*.5;var y=(r[1]+r[3])*.5;
            if(!metal.Tiles.Any(t=>t.Layer==14&&t.Box.Left<=x&&x<=t.Box.Right&&t.Box.Bottom<=y&&y<=t.Box.Top))
                throw new InvalidDataException("布线索引未覆盖 M3 见证点");
        }
        return(cell,n);
    }
}

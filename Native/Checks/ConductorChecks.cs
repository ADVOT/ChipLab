using ChipLab.Silicon;
using System.Text.Json;
using System.Security.Cryptography;
static partial class SiliconChecks
{
    public static void Conductors(string[] keys){
        string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        if(keys.Length==0)keys=Directory.GetFiles("Silicon","*.die.gz").Select(f=>Path.GetFileName(f).Split('.')[0]).Order().ToArray();
        if(keys.Length==0)throw new InvalidDataException("empty index");
        // Negative controls: G/D overlap, Metal 1 / Metal 2 crossings,
        // corner-only contact, and a via touching only at the boundary.
        ConductorTile A(int z,int x=0,int y=0)=>new(0,0,z,new(x,y,x+10,y+10));
        if(A(4).Joins(A(6))||A(10).Joins(A(12))||A(6).Joins(A(6,10,10))||A(9).Joins(A(10,10))
           ||A(7).Joins(A(7))||!A(6).Joins(A(6,10))||!A(7).Joins(A(4,9))||!A(9).Joins(A(8)))
            throw new InvalidDataException("material contact controls");
        foreach(string k in keys)Test(k);
        void Test(string k){
            string pp=$"Silicon/{k}.ports.json",probe=$"Silicon/{k}.probe.json";
            var d=new Die($"Silicon/{k}.die.gz");
            var ports=PortMap.Load(d,pp);
            var labels=ports.Terminals.ToDictionary(t=>t.Net);
            ProbeFrame? ring=File.Exists(probe)?new(d,ports,probe,$"Evidence/{k}.probe.json"):null;
            int networks=0,masks=0,edges=0,pins=0,samples=0,portsSeen=0,pads=0,pathTiles=0,local=0,top=0;
            int[] visits=new int[19];var hist=new int[4];
            var met=new HashSet<(int,int)>();
            void Check(Conductor g){
                if(g.Ends.Count==0||g.ComponentCount!=1||g.OpenCuts!=0)
                    throw new InvalidDataException($"{g.Key} {g.Tiles.Count} masks {g.Ends.Count} ends {g.ComponentCount} groups, {g.OpenCuts} incomplete vias");
                foreach(var m in g.Tiles)visits[m.Layer]++;
                masks+=g.Tiles.Count;edges+=g.Edges;
                if(g.Net>=2)top+=g.Tiles.Count(t=>t.Cell==-1);
                int driver=g.Net<0?-1:d.Driver[g.Net];
                var source=g.Ends.FirstOrDefault(e=>e.IsPad&&driver<0||e.Cell==driver&&driver>=0);
                if(source.Side==0)source=g.Ends.FirstOrDefault(e=>e.IsPort);
                if(source.Side==0)source=g.Ends[0];
                foreach(var e in g.Ends){
                    var t=g.Tiles[e.Tile];
                    if(t.Cell!=e.Cell&&!(e.IsPort&&t.Cell<0)||!t.Box.Contains(e.X,e.Y))throw new InvalidDataException("terminal");
                    if(e.IsPad)pads++;
                    if(e.IsPort)portsSeen++;
                    if(e.Mos>=0){
                        var c=d.Chips[e.Cell];var device=c.M.Mos[e.Mos];
                        if((e.Side=='G'?device.Gate:e.Side=='D'?device.Drain:device.Source)!=e.Node||!c.DeviceBox(e.Mos).Expand(1).Contains(e.X,e.Y))
                            throw new InvalidDataException("MOS terminal mismatch");
                        hist[e.Side=='G'?0:e.Side=='D'?1:2]++;
                    }else hist[3]++;
                    if(e==source)continue;
                    int[] r=g.Path(source,e);
                    if(r.Length==0||r[0]!=source.Tile||r[^1]!=e.Tile)throw new InvalidDataException("disconnected endpoints");
                    for(int j=1;j<r.Length;j++){
                        var a=g.Tiles[r[j-1]];var b=g.Tiles[r[j]];
                        if(a.Layer==b.Layer){
                            if(a.Via||!a.Box.Expand(1).Touches(b.Box)||!a.Box.Touches(b.Box)&&
                               (a.Box.Top==b.Box.Bottom||b.Box.Top==a.Box.Bottom)&&(a.Box.Left==b.Box.Right||b.Box.Left==a.Box.Right))
                                throw new InvalidDataException("invalid bridge");
                        }else if(!a.Box.Touches(b.Box)||a.Via==b.Via||
                           Math.Abs(a.Layer-b.Layer)!=1&&!(Math.Max(a.Layer,b.Layer)==7&&Math.Min(a.Layer,b.Layer) is 4 or 5))
                            throw new InvalidDataException("wrong cross layer");
                    }
                    samples++;pathTiles+=r.Length;
                }
                pins+=g.Ends.Count;
            }
            for(int n=2;n<d.Nets.Length;n++){
                var port=labels.GetValueOrDefault(n);
                Check(new(d,n,port,ring));networks++;
            }
            // A single local net graph per master/orientation is sufficient
            // because integer translation preserves every incidence relation.
            foreach(var c in d.Chips)if(met.Add((c.MasterId,c.Flip))){
                for(int j=c.Nets.Length;j<c.M.Nodes.Length;j++){Check(Conductor.Inside(d,c,j));local++;}
            }
            if(portsSeen!=ports.Signals||pads!=(ring==null?0:ports.Signals)||
                top!=d.Routes.Count(r=>r.Net>=2)||pins!=hist.Sum()||visits.Sum()!=masks||hist.Take(3).Any(z=>z==0))
                throw new InvalidDataException("incomplete paths");
            var evidence=new{result="PASS",key=k,atlas=d.Hash,ports=Hash(pp),probe=ring==null?"":Hash(probe),networks,
                masks,edges,pins,samples,portsSeen,pads,pathTiles,local,top,visits,hist,
                solver=Hash("Layout/Conductor.cs"),harness=Hash("Checks/ConductorChecks.cs")};
            File.WriteAllText($"Evidence/{k}.routes.json",JsonSerializer.Serialize(evidence));
            Console.WriteLine($"PASS {k} {networks} nets {local} local {samples} paths, {masks} masks, {pins} electrodes incl {portsSeen} ports {pads} pads.");
        }
    }
}

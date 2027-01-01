namespace ChipLab.Desktop;

// A dashed tunnel annotation is a statement about Logisim connectivity.
// Geometry is only used to check for a unique local physical source island,
// never as proof of electrical identity. Crossings are not implicit joins.
sealed record TunnelBridge(string Label,int[] Bits,Part From,Part To,bool Directed,CircuitBook.Port[] Receivers)
{
    public static TunnelBridge[] Build(CircuitBook.Page page){
        var tunnels=page.Block.Drawn().Where(p=>p.Name=="Tunnel"&&p.Label.Length>0&&p.Pins.Length==1&&p.Pins[0].Length!=0);
        var output=new List<TunnelBridge>();
        static (int,int) Position(Part p){var a=p.Shape().Ports[0].At;return (a[0],a[1]);}
        foreach(var group in tunnels.GroupBy(p=>p.Label,StringComparer.Ordinal)){
            var members=group.ToArray();if(members.Length<2)continue;
            var local=members[0].Shape().Ports[0].Bits;
            var ids=members[0].Pins[0];
            bool Same(int[] original,int[] evaluated)=>local.AsSpan().SequenceEqual(original)&&ids.AsSpan().SequenceEqual(evaluated);
            if(members.Any(p=>!Same(p.Shape().Ports[0].Bits,p.Pins[0])))continue;
            var parents=new Dictionary<(int,int),(int,int)>();
            (int,int) Island((int,int) point){
                if(!parents.TryGetValue(point,out var parent))return parents[point]=point;
                while(parents[parent]!=parent)parent=parents[parent];
                return parents[point]=parent;
            }
            if(page.Segments.TryGetValue(ids[0],out var rows))foreach(var line in rows){
                if(!Same(line.Segment.Bits,line.Bits))continue;
                int[] a=line.Segment.Ends;
                var left=Island((a[0],a[1]));var right=Island((a[2],a[3]));
                if(left!=right)parents[left]=right;
            }
            var pins=members.GroupBy(p=>Island(Position(p))).Select(g=>g.First()).ToArray();
            if(pins.Length<2)continue;
            var drivers=page.Endpoints(ids).Where(port=>port.Source&&
                port.Part.Name is not ("Splitter" or "Tunnel" or "Probe")&&Same(port.End.Bits,port.Bits)).ToArray();
            Part? start=null;
            if(drivers.Length==1){
                var pos=drivers[0].End.At;var root=Island((pos[0],pos[1]));
                start=pins.FirstOrDefault(p=>Island(Position(p))==root);
            }
            // An unresolved source (e.g. a splitter) has no directional arrow.
            bool directed=start!=null;
            start??=pins[0];
            foreach(var other in pins)if(other!=start){
                var region=Island(Position(other));
                var receivers=page.Endpoints(ids).Where(e=>e.Load&&Same(e.End.Bits,e.Bits)&&
                    Island((e.End.At[0],e.End.At[1]))==region).ToArray();
                output.Add(new(group.Key,ids,start,other,directed,receivers));
            }
        }
        return output.ToArray();
    }
}

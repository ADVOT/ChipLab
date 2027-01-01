namespace ChipLab.Silicon;

// Edges are stored in unmirrored, local cell coordinates. Part of a single
// terminal can span several GDS decomposition rectangles. A rectangle can
// touch TWO channels, including different roles on the two devices.
public readonly record struct DiffusionEdge(int Mos,int Node,bool IsDrain,bool Left,NmRect Island,int Lo,int Hi){
    public int Height=>Hi-Lo;
    public string Role=>IsDrain?"D":"S";
    public bool OnLeft(Placement cell)=>Left!=((cell.Flip&1)!=0);
    public NmRect Strip(Placement cell){
        // The full active island is addressable. Use only the portion that
        // overlaps the channel edge as the annotation target.
        return cell.Transform(Island with{Bottom=Lo,Top=Hi});
    }
}
public sealed class ActiveEdges
{
    public readonly Master Cell;
    public readonly DiffusionEdge[][] Contacts;
    readonly Dictionary<NmRect,DiffusionEdge[]> byRect;
    public readonly int Shared,Tied;
    public ActiveEdges(Master m){
        Cell=m;
        Contacts=new DiffusionEdge[m.Mos.Length][];
        var edges=new List<DiffusionEdge>();
        var active=m.Masks.Where(x=>x.Layer==4&&x.Net>=0).ToArray();
        foreach(var (j,t) in m.Mos.Index()){
            var gate=t.Rect;
            if(m.Nodes[t.Bulk]!=(t.P?"VPB":"VNB"))throw new InvalidDataException("体端类型 "+m.Name);
            var wells=m.Masks.Where(mask=>mask.Layer==0&&mask.Rect.Touches(gate)).Select(q=>q.Rect).ToArray();
            if(t.P?VolumeStack.Minus(gate,wells).Any():wells.Length>0)
                throw new InvalidDataException("有源区与 N 阱边界不一致 "+m.Name);
            var sides=new List<DiffusionEdge>();
            if(t.Drain==t.Source)Tied++;
            for(int i=0;i<2;i++){
                bool left=i==0,drain=left==t.DrainLeft;
                int x=left?gate.Left:gate.Right,pin=drain?t.Drain:t.Source;
                int end=gate.Bottom;
                foreach(var a in active.Where(a=>(left?a.Right:a.Left)==x&&a.Bottom<gate.Top&&a.Top>gate.Bottom).OrderBy(q=>q.Bottom)){
                    int lo=Math.Max(gate.Bottom,a.Bottom),hi=Math.Min(gate.Top,a.Top);
                    if(a.Net!=pin||end!=lo||hi<=lo)
                        throw new InvalidDataException($"{m.Name}.{t.Id} 源漏扩散区的连线、重叠或间隙异常");
                    end=hi;sides.Add(new(j,pin,drain,left,a.Rect,lo,hi));
                }
                if(end!=gate.Top)throw new InvalidDataException($"{m.Name}.{t.Id} 源漏没有覆盖完整沟道边");
            }
            Contacts[j]=sides.ToArray();edges.AddRange(sides);
        }
        byRect=edges.GroupBy(e=>e.Island).ToDictionary(g=>g.Key,g=>g.ToArray());
        foreach(var items in byRect.Values){
            if(items.Select(e=>e.Node).Distinct().Count()!=1)throw new InvalidDataException("同一有源区反查到不同网络");
            if(items.Length>1)Shared++;
        }
    }
    public DiffusionEdge[] At(Placement c,NmRect visible,int node){
        if(c.M!=Cell)throw new ArgumentException("不属于当前母版");
        int left=(c.Flip&1)==0?visible.Left-c.X:Cell.Width-(visible.Right-c.X);
        int bottom=(c.Flip&2)==0?visible.Bottom-c.Y:Cell.Height-(visible.Top-c.Y);
        var wanted=new NmRect(left,bottom,left+visible.Width,bottom+visible.Height);
        if(byRect.TryGetValue(wanted,out var direct))return direct;
        // A section plane clips a prism without creating a new conductor.
        foreach(var (box,hits) in byRect)if(hits[0].Node==node&&box.Contains(wanted.X,wanted.Y)&&
            StackPatch.Meet(box,wanted)==wanted)return hits;
        return [];
    }
    public void Verify(Placement c){
        if(c.M!=Cell)throw new ArgumentException("母版映射有误");
        for(int j=0;j<Contacts.Length;j++){
            var gate=c.DeviceBox(j);var t=Cell.Mos[j];
            if(c.PinNet(t.Bulk)!=(t.P?1:0))throw new InvalidDataException("片上体端供电 "+c.Name);
            int left=0,right=0;
            foreach(var p in Contacts[j]){
                var b=p.Strip(c);bool l=p.OnLeft(c);
                if(p.Mos!=j||b.Top>gate.Top||b.Bottom<gate.Bottom||b.Height!=p.Height||
                    (l?b.Right!=gate.Left:b.Left!=gate.Right)||p.Node!=(p.IsDrain?t.Drain:t.Source)||
                    !At(c,c.Transform(p.Island),p.Node).AsSpan().Contains(p))
                    throw new InvalidDataException($"T{c.FirstDevice+j} 端子放置后反查不一致");
                if(l)left+=b.Height;else right+=b.Height;
            }
            if(left!=gate.Height||right!=gate.Height)throw new InvalidDataException("镜像后源漏边长");
        }
    }
}

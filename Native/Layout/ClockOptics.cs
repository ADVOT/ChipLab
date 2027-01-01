namespace ChipLab.Silicon;

// Display genuine route polygons only. A wire changes colour as a whole
// because SDF times are known at pins, not sampled along its interior.
public sealed class ClockField
{
    public readonly ClockTree Tree;
    public readonly Dictionary<int,ClockArc> Times;
    public readonly (int Wire,int First,int Last)[] Nets;
    public readonly int[] ByTime;
    public readonly ClockExtent Extent;
    public readonly int Corner;
    public readonly bool Rising;
    public ClockField(ClockTree tree,int corner,bool rising){
        Tree=tree;Corner=corner;Rising=rising;
        Times=tree.Times(corner,rising);Extent=tree.Bounds(Times);
        Nets=tree.Branches.Select(p=>(p.Key,Times[p.Value[0]].DrivePs,p.Value.Max(j=>Times[j].PinPs))).ToArray();
        ByTime=tree.Die.Storage.OrderBy(j=>Times[j].PinPs).ToArray();
    }
    public int Arrived(int ps){
        int a=0,b=ByTime.Length;
        while(a<b){
            int middle=(a+b)>>1;
            if(Times[ByTime[middle]].PinPs<=ps)a=middle+1;
            else b=middle;
        }
        return a;
    }
    public int Nearest(double x,double y){
        int nearest=-1;double delta=double.PositiveInfinity;
        foreach(int j in ByTime){
            var b=Tree.Die.Chips[j].Bounds;
            double dx=x-b.X,dy=y-b.Y,t=dx*dx+dy*dy;
            if(t<delta){delta=t;nearest=j;}
        }
        return nearest;
    }
}
public sealed partial class Lens
{
    public void ClockMap(ClockField field,int ps,MaskWalk[] path,int chosen){
        if(field.Tree.Die!=Die)throw new InvalidDataException("时钟树与裸片不符");
        for(int i=0;i<Active.Length;i++)Active[i]=((Base[i]>>2)&0x3F3F3F)+0x030A11;
        foreach(var (net,begin,last) in field.Nets){
            int color=ps<begin?0x446081:ps<last?0xBCA1ED:0x36B5B8;
            foreach(int j in Die.NetRoutes[net]){
                var r=Die.Routes[j];
                if(Films.Show(Mask,r.Layer))surface.Mark(r.Rect,color,228,12);
            }
        }
        foreach(int j in field.ByTime){
            var c=Die.Chips[j];var a=field.Times[j];
            int color=ps<a.PinPs?0x52739A:ps-a.PinPs<5?0xDAFECC:0x4EDDC6;
            surface.Mark(c.Bounds,color,180,2);
        }
        int k=0;
        foreach(var link in path){
            var a=field.Times[link.Finish.Cell];
            int color=ps<a.DrivePs?0x867A6A:ps<a.PinPs?0xF68092:0xFFC66E;
            if(k==chosen)color=0xFFF7D4;
            foreach(int n in link.Path){
                var tile=link.Graph.Tiles[n];surface.Mark(tile.Box,color,255,32);
            }
            var c=Die.Chips[a.Hop.Target];surface.Mark(c.Bounds,color,224,4);
            k++;
        }
    }
}

using System.Text.Json;

namespace ChipLab.Silicon;

public sealed record HeightBand(int Index,string Gds,string Token,double Bottom,double Height)
{
    public double Top=>Bottom+Height;
}
public sealed record HeightProfile(string Name,string File,string Sha256,double Shift,HeightBand[] Layers)
{
    readonly HeightBand?[] index=new HeightBand[23];
    public HeightBand this[int id]=>index[id]??throw new InvalidDataException("Missing height "+id);
    public static HeightProfile[] Load(string file){
        using var j=JsonDocument.Parse(System.IO.File.ReadAllBytes(file));
        var root=j.RootElement;
        if(root.GetProperty("unit").GetString()!="nm"||root.GetProperty("version").GetInt32()!=1
            ||root.GetProperty("origin").GetString()!="top of diff")throw new InvalidDataException("Stack reference");
        var a=root.GetProperty("profiles").Deserialize<HeightProfile[]>(new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        if(a.Length!=2||a[0].Name!="Magic"||a[1].Name!="KLayout D25")throw new InvalidDataException("Stack profiles");
        foreach(var p in a){
            foreach(var v in p.Layers){
                if(v.Index<0||v.Index>=23||p.index[v.Index]!=null||v.Height<=0
                    ||!double.IsFinite(v.Top)||v.Gds!=Stencil.Masks[v.Index==22?7:v.Index].Gds)
                    throw new InvalidDataException(p.Name+" "+v.Token);
                p.index[v.Index]=v;
            }
            if(!p.Layers.Select(b=>b.Index).Order().SequenceEqual(StackPatch.Bands)||p[4].Top!=0||p[6].Bottom!=0)
                throw new InvalidDataException("Stack bands "+p.Name);
            // Magic uses slightly different rounding (0.1 nm) for the top
            // of a contact and bottom of LI. Keep the PDK data unaltered.
            foreach(var (low,high) in new[]{(4,7),(5,7),(6,22),(22,8)}.Concat(Enumerable.Range(7,11).Select(n=>(n,n+1))))
                if(Math.Abs(p[low].Top-p[high].Bottom)>.101)throw new InvalidDataException("Contact height "+p.Name);
        }
        return a;
    }
}

// "Band" is a reference to the PDK's altitude table, never an inferred
// conductor. Band 22 is the over-poly variant of a licon, still GDS 66/44.
// A cell-internal node is always qualified with its instance index.
public readonly record struct SliceShape(NmRect Rect,int Band,int Cell,int Node,int Net,int Mos,int Source)
{
    public int Layer=>Band==22?7:Band;
    public bool SameSignal(SliceShape other)=>Net>=0?Net==other.Net:
        Cell>=0&&Cell==other.Cell&&Node>=0&&Node==other.Node;
    public bool SameDevice(SliceShape other)=>Cell>=0&&Cell==other.Cell&&Mos>=0&&Mos==other.Mos;
    public SliceShape? Clip(NmRect clip)=>Rect.Touches(clip)?this with{Rect=StackPatch.Meet(clip,Rect)}:null;
}
public sealed class StackPatch
{
    public static readonly int[] Bands=[0,..Enumerable.Range(4,15),22];
    public readonly NmRect Window;
    public readonly SliceShape[] Shapes;
    public readonly uint Available;
    public static NmRect Meet(NmRect a,NmRect b)=>new(Math.Max(a.Left,b.Left),Math.Max(a.Bottom,b.Bottom),
        Math.Min(a.Right,b.Right),Math.Min(a.Top,b.Top));
    public static bool Supported(int n)=>n==0||n is >=4 and <=18;
    public static SliceShape[] MasterShapes(Master m){
        var a=new List<SliceShape>();
        // Partition poly exactly at poly/diff intersections for unambiguous
        // device picking. Conserve area; neither pad nor stretch a channel.
        for(int j=0;j<m.Masks.Length;j++){
            var f=m.Masks[j];var r=f.Rect;
            if(!Supported(f.Layer))continue;
            int band=f.Layer;
            if(band==7&&m.Masks.Any(t=>t.Layer==6&&t.Rect.Contains(r.X,r.Y)))band=22;
            int device=band==4&&f.Net<0?Array.FindIndex(m.Mos,v=>v.Rect==r):-1;
            void Add(NmRect box,int transistor){
                if(box.Width>0&&box.Height>0)a.Add(new(box,band,-1,f.Net,-1,transistor,j));
            }
            void Split(NmRect box,int first){
                if(box.Width<=0||box.Height<=0)return;
                for(int k=first;k<m.Mos.Length;k++){
                    var t=m.Mos[k];
                    if(!t.Rect.Touches(box))continue;
                    if(t.Gate!=f.Net)throw new InvalidDataException("Wrong poly island "+m.Name+" "+t.Id);
                    var b=Meet(t.Rect,box);
                    Add(b,k);
                    Split(new(box.Left,box.Bottom,b.Left,box.Top),k+1);
                    Split(new(b.Right,box.Bottom,box.Right,box.Top),k+1);
                    Split(new(b.Left,box.Bottom,b.Right,b.Bottom),k+1);
                    Split(new(b.Left,b.Top,b.Right,box.Top),k+1);
                    return;
                }
                Add(box,-1);
            }
            if(band==6)Split(r,0);else Add(r,device);
        }
        return a.ToArray();
    }
    public StackPatch(Die d,NmRect window){
        Window=window;
        if(window.Width<=0||window.Height<=0||window.Width>60000||window.Height>60000)
            throw new ArgumentOutOfRangeException(nameof(window));
        var all=new List<SliceShape>();var hits=new List<int>();
        var local=new Dictionary<Master,SliceShape[]>();
        void Add(SliceShape f){if(f.Clip(window) is SliceShape q)all.Add(q);}
        d.Cells.Query(window.Expand(900),hits);
        foreach(int i in hits){
            var c=d.Chips[i];if(!c.Bounds.Expand(900).Touches(window))continue;
            if(!local.TryGetValue(c.M,out var list))local[c.M]=list=MasterShapes(c.M);
            foreach(var f in list)
                Add(f with{Rect=c.Transform(f.Rect),Cell=i,Net=c.PinNet(f.Node)});
        }
        d.Tracks.Query(window,hits);
        foreach(int i in hits){
            var r=d.Routes[i];Add(new(r.Rect,r.Layer,-1,-1,r.Net,-1,i));
        }
        Shapes=all.ToArray();
        foreach(var f in Shapes)Available|=1u<<f.Layer;
    }
    public IEnumerable<SliceShape> Section(uint mask,int? y=null,int? x=null){
        foreach(var b in Shapes){
            if(!Films.Show(mask,b.Layer))continue;
            if(!y.HasValue&&!x.HasValue){yield return b;continue;}
            // A 1 nm plane, half-open in the cut direction, matching GDS DBU.
            var clip=new NmRect(x??Window.Left,y??Window.Bottom,x+1??Window.Right,y+1??Window.Top);
            if(b.Clip(clip) is SliceShape hit)yield return hit;
        }
    }
}

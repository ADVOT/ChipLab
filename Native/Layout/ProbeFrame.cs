using System.Security.Cryptography;
using System.Text.Json;

namespace ChipLab.Silicon;

// The origin stays at the core's lower-left corner. Only the probe wrapper
// has a translated origin. Its wires and pad master share the exact nm grid.
public sealed record PadSite(int Id,string Side,string Name,int Net,string Direction,
    int[] Opening,int Orientation,int Length,string? Entry,int[]? Port)
{
    public NmRect Window{get;internal set;}
    public bool Supply=>Net<2;
}
public readonly record struct WrapperShape(MaskBox Mask,int Site);
public sealed class ProbeFrame
{
    sealed record Record(int Schema,string Result,string Top,string Key,string Gds,string Atlas,string Probe,
        int[] Offset,int Size,string Source,string Library,int Signals,PadSite[] Pads,int Pitch,
        Dictionary<string,int[][]> Routes,int[][] Masks,int[] Cut,int OuterShapes,int Bridges,int DecapWarnings);
    sealed record Certificate(string Key,string Top,string Result,string Index,string Core,string Probe,
        int Pads,int Nets,int OuterShapes,int Bridges,int Signals,int Size,int Supply,int Longest,int DecapWarnings);
    public readonly Die Die;
    public readonly string Hash,Source,Library,Top,Index;
    public readonly int Side,DX,DY,Pitch,Bridges;
    public readonly NmRect Bounds;
    public readonly PadSite[] Pads;
    public readonly WrapperShape[] Shapes;
    public readonly Dictionary<int,PadSite[]> Sites;
    public readonly Dictionary<int,int[]> Traces;
    readonly SpatialDirectory regions;
    public Projection View(int edge)=>new(edge,edge,-DX,Side-DY,edge/(double)Side);
    public void Visible(NmRect region,List<int> hits){
        regions.Query(new(region.Left+DX,region.Bottom+DY,region.Right+DX,region.Top+DY),hits);
        hits.RemoveAll(j=>!Shapes[j].Mask.Rect.Touches(region));
        hits.Sort();
    }
    public WrapperShape? Hit(int x,int y,uint mask){
        if(!Bounds.Contains(x,y))return null;
        List<int> hits=[];Visible(new(x,y,x+1,y+1),hits);
        for(int j=hits.Count-1;j>=0;j--){
            var s=Shapes[hits[j]];
            if(Films.Show(mask,s.Mask.Layer))return s;
        }
        return null;
    }
    public ProbeFrame(Die d,PortMap ports,string path,string proof){
        Die=d;
        var opts=new JsonSerializerOptions{PropertyNameCaseInsensitive=true};
        var check=JsonSerializer.Deserialize<Certificate>(File.ReadAllBytes(proof),opts)!;
        var bytes=File.ReadAllBytes(path);
        string fingerprint=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if(check==null||check.Index!=fingerprint||check.Key!=d.Key||check.Core!=d.Report.Gds||check.Nets!=d.Nets.Length||check.Result!="PASS")
            throw new InvalidDataException("焊盘视图的校验记录与核心不一致");
        var r=JsonSerializer.Deserialize<Record>(bytes,opts)!;
        if(r==null||r.Schema!=1||r.Key!=d.Key||r.Gds!=d.Report.Gds||r.Atlas!=d.Hash||r.Result!="PASS"||
           r.Top!=check.Top||r.Probe!=check.Probe||r.Probe.Length!=64||r.Library!="sky130_ef_io__bare_pad"||
           r.Signals!=ports.Signals||r.Pads.Length!=check.Pads||r.Signals!=check.Signals||
           r.Signals+check.Supply!=r.Pads.Length||r.Size!=check.Size||r.Offset.Length!=2||
           r.Cut is not [76,20]||r.Masks.Length!=175||r.OuterShapes!=check.OuterShapes||
           r.Bridges!=check.Bridges||r.DecapWarnings!=check.DecapWarnings)
            throw new InvalidDataException("焊盘层与 GDS 校验结果不符");
        Index=fingerprint;Top=r.Top;Hash=r.Probe;Source=r.Source;Library=r.Library;Pitch=r.Pitch;Bridges=r.Bridges;
        Side=r.Size;DX=r.Offset[0];DY=r.Offset[1];Pads=r.Pads;
        Bounds=new(-DX,-DY,Side-DX,Side-DY);
        if(Side<Math.Max(d.Width,d.Height)||DX<0||DY<0||DX+d.Width>Side||DY+d.Height>Side)
            throw new InvalidDataException("焊盘框尺寸");
        var terminals=ports.Terminals.ToDictionary(t=>t.Name);
        Sites=Pads.GroupBy(s=>s.Net).ToDictionary(g=>g.Key,g=>g.ToArray());
        List<WrapperShape> shapes=new(r.OuterShapes);
        void Add(int layer,int net,int id,int x0,int y0,int x1,int y1){
            if(layer<12||layer>18||x0>=x1||y0>=y1||x0<0||y0<0||x1>Side||y1>Side)
                throw new InvalidDataException("焊盘工艺层坐标");
            shapes.Add(new(new(layer,net,x0-DX,y0-DY,x1-DX,y1-DY),id));
        }
        foreach(var terminal in ports.Terminals){
            if(!Sites.TryGetValue(terminal.Net,out var group)||!terminal.Supply&&group.Length!=1||
               !r.Routes.TryGetValue(terminal.Name,out var lines)||lines.Length==0)
                throw new InvalidDataException("缺少外部引线 "+terminal.Name);
            foreach(var a in lines){
                if(a.Length!=5)throw new InvalidDataException(terminal.Name);
                Add(a[0],terminal.Net,0,a[1],a[2],a[3],a[4]);
            }
        }
        foreach(var (i,t) in Pads.Index()){
            if(t.Id!=i+1||!terminals.TryGetValue(t.Name,out var p)||t.Net!=p.Net||t.Direction!=p.Direction||
               t.Orientation!=(t.Side switch{"W" or "E"=>1,"N" or "S"=>0,_=>-1})||t.Opening.Length!=4||
               !t.Supply&&(t.Port is not [_,_]||!p.Box().Contains(t.Port[0]-DX,t.Port[1]-DY)||t.Length<=0))
                throw new InvalidDataException("探针与核心端子不匹配 "+t.Name);
            var w=t.Window=new(t.Opening[0]-DX,t.Opening[1]-DY,t.Opening[2]-DX,t.Opening[3]-DY);
            int cx=w.X+DX,cy=w.Y+DY;
            if(w.Width!=(t.Orientation==0?60000:70000)||w.Height!=(t.Orientation==0?70000:60000))
                throw new InvalidDataException("GDS 76/20 开口 "+t.Name);
            foreach(var a in r.Masks){
                if(a.Length!=5||a[0]<16)throw new InvalidDataException("焊盘母版");
                if(t.Orientation==0)Add(a[0],t.Net,t.Id,cx+a[1],cy+a[2],cx+a[3],cy+a[4]);
                else Add(a[0],t.Net,t.Id,cx-a[4],cy+a[1],cx-a[2],cy+a[3]);
            }
        }
        if(shapes.Count!=r.OuterShapes||Pads.Max(p=>p.Length)!=check.Longest)
            throw new InvalidDataException("焊盘几何数量");
        Shapes=shapes.OrderBy(s=>s.Mask.Layer).ToArray();
        Traces=Enumerable.Range(0,Shapes.Length).GroupBy(j=>Shapes[j].Mask.Net).ToDictionary(g=>g.Key,g=>g.ToArray());
        regions=new(Side,Side,Shapes.Length,j=>{
            NmRect b=Shapes[j].Mask.Rect;
            return new(b.Left+DX,b.Bottom+DY,b.Right+DX,b.Top+DY);
        });
    }
}

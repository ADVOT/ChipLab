using System.Security.Cryptography;
using System.Text.Json;
namespace ChipLab.Silicon;

// Explicit material provenance. Drawing aids are separate from the foundry
// layers so an oxide estimate cannot accidentally be read as a GDS polygon.
public sealed record OxideData(double EquivalentNm,int Bins,Dictionary<string,string> Files);
public sealed record ProcessData(int Version,string Unit,string Stack,string Reader,
    Dictionary<string,OxideData> Oxides,int SubstrateCropNm,string[] Scope)
{
    public static ProcessData Load(string root){
        var info=JsonSerializer.Deserialize<ProcessData>(File.ReadAllBytes(Path.Combine(root,"materials.json")),
            new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        string hash=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,"stack.json"))));
        if(info.Version!=1||info.Unit!="nm"||info.Stack!=hash||info.SubstrateCropNm<400
           ||info.Oxides.Values.Any(p=>p.Bins<1||p.EquivalentNm is <=0 or >20||p.Files.Count!=2))
            throw new InvalidDataException("工艺高度和栅介质模型的版本不一致");
        return info;
    }
}
public enum MaterialTag:byte {
    Mask, Substrate, PBody, Well, NPlus, PPlus, Gate, GateBody, Channel, Oxide,
    Isolation, Dielectric, Projection, PolyContact
}
public readonly record struct Prism(NmRect XY,double Bottom,double Top,int Layer,int Node,int Mos,MaterialTag Material)
{
    public double Mid=>(Top+Bottom)*.5;
}
public sealed class VolumeStack
{
    public readonly HeightProfile Profile;
    public readonly ProcessData Data;
    public readonly Die Die;
    public readonly Prism[][] Templates;
    public readonly ActiveEdges[] Terminals;
    public readonly int[] ByModel;
    public readonly double Top;
    public const int Silicon=23,Insulator=24,Channel=25,Oxide=26,Projection=27;
    public const uint All=(1u<<19)-1|(15u<<Silicon);
    public VolumeStack(Die d,HeightProfile profile,ProcessData data){
        Die=d;Data=data;Profile=profile;Top=profile[18].Top;
        Templates=d.Header.Library.Select(Template).ToArray();
        Terminals=d.Header.Library.Select(m=>new ActiveEdges(m)).ToArray();
        ByModel=d.Header.Library.Select(a=>a.Mos.Length).ToArray();
    }
    // Neither mirrored cells nor adjacent placements change template coordinates.
    // Device numbers live on placements. All faces of a gate refer to the same ID.
    public static IEnumerable<NmRect> Minus(NmRect initial,IEnumerable<NmRect> cover){
        var cuts=cover.Where(initial.Touches).ToArray();
        IEnumerable<NmRect> Partition(NmRect b,int at){
            if(b.Width<=0||b.Height<=0)yield break;
            for(int i=at;i<cuts.Length;i++){
                if(!b.Touches(cuts[i]))continue;
                var p=StackPatch.Meet(b,cuts[i]);
                NmRect[] split=[new(b.Left,b.Bottom,p.Left,b.Top),new(p.Right,b.Bottom,b.Right,b.Top),
                    new(p.Left,b.Bottom,p.Right,p.Bottom),new(p.Left,p.Top,p.Right,b.Top)];
                foreach(var q in split)foreach(var r in Partition(q,i+1))yield return r;
                yield break;
            }
            yield return b;
        }
        return Partition(initial,0);
    }
    Prism[] Template(Master m){
        var list=new List<Prism>();
        var boundary=new NmRect(0,0,m.Width,m.Height);
        var masks=StackPatch.MasterShapes(m);
        var wells=m.Masks.Where(f=>f.Layer==0).Select(f=>f.Rect).ToArray();
        var implants=m.Masks.Where(f=>f.Layer is 1 or 2).ToArray();
        double depth=Profile[4].Bottom;
        double wellBase=Profile[0].Bottom;
        foreach(var xy in Minus(boundary,wells))list.Add(new(xy,wellBase,depth,Silicon,-1,-1,MaterialTag.PBody));
        foreach(var xy in Minus(boundary,masks.Where(f=>f.Layer is 4 or 5).Select(f=>f.Rect)))
            list.Add(new(xy,depth,0,Insulator,-1,-1,MaterialTag.Isolation));
        var windows=new long[m.Mos.Length];
        foreach(var shape in masks){
            int layer=shape.Layer,mos=shape.Mos;var r=shape.Rect;var z=Profile[shape.Band];
            double a=z.Bottom,b=z.Top;
            var tag=MaterialTag.Mask;
            if(layer==0){
                // D25 overlays diff and well; partition the overlapping display
                // volume so that the surface contacts remain optically distinct.
                b=Math.Min(depth,b);tag=MaterialTag.Well;
            }
            if(layer is 4 or 5){
                if(mos>=0){
                    var t=m.Mos[mos];
                    if(r!=t.Rect)throw new InvalidDataException(m.Name+" 沟道边界不一致");
                    // A thin marker just below the interface, not a prediction of
                    // inversion depth or carrier density.
                    list.Add(new(r,a,-2,Silicon,t.Bulk,mos,MaterialTag.GateBody));
                    list.Add(new(r,-2,0,Channel,t.Gate,mos,MaterialTag.Channel));
                    continue;
                }
                int implant=0;
                foreach(var im in implants)if(im.Rect.Contains(r.X,r.Y)){
                    if(implant!=0&&implant!=im.Layer)throw new InvalidDataException("重叠的注入类型 "+m.Name);
                    implant=im.Layer;
                }
                if(implant>0){
                    if(Minus(r,implants.Where(x=>x.Layer==implant).Select(x=>x.Rect)).Any())
                        throw new InvalidDataException("注入掩模未覆盖有源区 "+m.Name);
                    tag=implant==1?MaterialTag.NPlus:MaterialTag.PPlus;
                }
            }
            if(layer==6&&mos>=0){
                var t=m.Mos[mos];
                if(!Data.Oxides.TryGetValue(t.Model,out var model))throw new InvalidDataException("缺少等效栅介质 "+t.Model);
                a=model.EquivalentNm;
                list.Add(new(r,0,a,Oxide,t.Gate,mos,MaterialTag.Oxide));
                windows[mos]+=(long)r.Width*r.Height;
                tag=MaterialTag.Gate;
            }
            if(shape.Band==22)tag=MaterialTag.PolyContact;
            if(a>=b)throw new InvalidDataException("工艺层厚度 "+layer);
            list.Add(new(r,a,b,layer,shape.Node,mos,tag));
        }
        for(int i=0;i<windows.Length;i++){
            var r=m.Mos[i].Rect;
            if(windows[i]!=(long)r.Width*r.Height||list.Count(v=>v.Mos==i&&v.Material==MaterialTag.Channel)!=1)
                throw new InvalidDataException($"缺少栅交叠 {m.Name}/{m.Mos[i].Id}");
        }
        return list.ToArray();
    }
    public string Label(Prism p)=>p.Material switch{
        MaterialTag.PBody or MaterialTag.Substrate=>"P 型硅衬底 · 截取近表面",
        MaterialTag.Well=>"N 阱  ·  64/20",
        MaterialTag.NPlus=>p.Layer==5?"N+ 阱接触":"N+ 源漏扩散区",
        MaterialTag.PPlus=>p.Layer==5?"P+ 衬底接触":"P+ 源漏扩散区",
        MaterialTag.Gate=>"多晶硅栅极  ·  66/20",
        MaterialTag.Oxide=>"栅介质  ·  TT 等效 "+p.Top.ToString("0.###")+" nm",
        MaterialTag.Channel=>"沟道界面 · 示意厚度",
        MaterialTag.GateBody=>"栅下体区 · 近似",
        MaterialTag.Isolation=>"场隔离 · 近似",
        MaterialTag.Dielectric=>"层间绝缘介质 · 近似",
        MaterialTag.Projection=>"完整 GDS 掩膜投影",
        MaterialTag.PolyContact=>"栅接触孔  ·  66/44",
        _=>Stencil.Masks[p.Layer].Title+"  ·  "+Stencil.Masks[p.Layer].Gds
    };
}

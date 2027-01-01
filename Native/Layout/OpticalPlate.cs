using System.IO.Compression;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
namespace ChipLab.Silicon;

// Reusable far-field exposure made only from the static GDS masks. The
// sample, foreground, terminal picks and all signals always belong to the
// active machine. Cached files never supply a net, a hit ID or a gate state.
public sealed partial class Lens
{
    public const int LargePlate=100000;
    public const uint Submetal=0xffff,Partition=Films.Devices|(1u<<10);
    public static Projection FullView(Die d)=>Projection.All(d,Math.Clamp(Math.Max(d.Width,d.Height)/370,940,1420));
    public bool Precomputed{get;}
    public string? PlateNote{get;private init;}
    static string? Slot(Die d,Projection p,uint mask,ProbeFrame? probe){
        if(d.Report.Transistors<LargePlate)return null;
        if(probe!=null)return p==probe.View(1416)&&mask==Films.Main?"ring":null;
        if(mask==Films.Main&&p==FullView(d))return "core";
        if(mask==Submetal&&p==Projection.All(d,1536))return "surface";
        if(mask==Partition&&p==Projection.All(d,830))return "modules";
        return null;
    }
    static string NameFor(string folder,Die d,string slot)=>Path.Combine(folder,$"{d.Key}.optical-{slot}.gz");
    static byte[] Digest(int[] pixels)=>SHA256.HashData(MemoryMarshal.AsBytes(pixels.AsSpan()));
    static readonly string palette=Convert.ToHexStringLower(Digest(Films.Colors.Concat(Films.Opacity.Select(b=>(int)b)).ToArray()));
    static string Signature(Die d,Projection p,uint mask,ProbeFrame? probe)=>FormattableString.Invariant(
        $"CLGDS-PLATE-1/{d.Key}/{d.Hash}/{d.Report.Gds}/{probe?.Index}/{p.Width}/{p.Height}/{p.Left:R}/{p.Top:R}/{p.PixelsPerNm:R}/{mask}/{palette}");
    public string WritePlate(string folder){
        var slot=Slot(Die,P,Mask,Probe)??throw new InvalidDataException("非标准的整片掩膜倍率");
        string path=NameFor(folder,Die,slot);
        using var file=File.Create(path);
        using var packed=new GZipStream(file,CompressionLevel.Optimal);
        using var header=new BinaryWriter(packed,Encoding.UTF8,true);
        header.Write(Signature(Die,P,Mask,Probe));header.Write(Digest(Base));
        // Pixel differences in each row improve compression without losing
        // a bit. The first column of every row is absolute.
        var row=new int[P.Width];
        for(int y=0;y<P.Height;y++){
            int last=0;
            for(int x=0;x<P.Width;x++){
                int rgb=Base[y*P.Width+x];
                row[x]=rgb^last;last=rgb;
            }
            packed.Write(MemoryMarshal.AsBytes(row.AsSpan()));
        }
        return path;
    }
    public static Lens Plate(Die d,Projection p,uint mask,string folder,ProbeFrame? probe=null){
        var slot=Slot(d,p,mask,probe);
        if(slot!=null){
            var path=NameFor(folder,d,slot);
            if(File.Exists(path)){
                using var file=File.OpenRead(path);
                try{return FromPlate(d,p,mask,file,probe);}
                catch(Exception ex)when(ex is IOException or InvalidDataException or FormatException){
                    return new Lens(d,p,mask,probe){PlateNote="已从原始掩膜重建。"+ex.Message};
                }
            }
        }
        return probe==null?PrepareSurface(d,p,mask)():new Lens(d,p,mask,probe);
    }
    public static Lens FromPlate(Die d,Projection p,uint mask,Stream file,ProbeFrame? probe=null){
        if(Slot(d,p,mask,probe)==null||probe!=null&&probe.Die!=d)throw new InvalidDataException("版图或制造层不匹配");
        using var packed=new GZipStream(file,CompressionMode.Decompress,true);
        using var header=new BinaryReader(packed,Encoding.UTF8,true);
        string match=Signature(d,p,mask,probe);
        if(header.Read7BitEncodedInt()!=Encoding.UTF8.GetByteCount(match)||
            Encoding.UTF8.GetString(header.ReadBytes(Encoding.UTF8.GetByteCount(match)))!=match)
            throw new InvalidDataException("静态投影与当前 GDS、掩膜或焊盘不一致。");
        var expected=header.ReadBytes(32);
        int[] pixels=new int[checked(p.Width*p.Height)];
        packed.ReadExactly(MemoryMarshal.AsBytes(pixels.AsSpan()));
        for(int y=0;y<p.Height;y++)for(int j=y*p.Width+1,k=j+p.Width-1;j<k;j++)pixels[j]^=pixels[j-1];
        if(packed.ReadByte()!=-1||!Digest(pixels).AsSpan().SequenceEqual(expected))
            throw new InvalidDataException("静态版图像素损坏。");
        return new Lens(d,p,mask,probe,pixels,true);
    }
    Lens(Die d,Projection p,uint mask,ProbeFrame? probe,int[] pixels,bool verified){
        Die=d;P=p;Mask=mask;rect=p.Bounds;Probe=probe;Base=pixels;Active=(int[])pixels.Clone();
        if(probe!=null)probe.Visible(rect,Outer);
        d.Cells.Query(rect.Expand(300),Chips);
        Chips.RemoveAll(j=>!d.Chips[j].Bounds.Expand(300).Touches(rect));
        ChannelsVisible=d.Report.Transistors;
        surface=new(p,Active,0,p.Height);Precomputed=verified;
    }
}

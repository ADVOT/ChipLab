using ChipLab.Silicon;
using System.Windows.Media.Imaging;
using System.Diagnostics;
using System.Globalization;
namespace ChipLab.Desktop;

public static class Optics
{
    public static string FileName(string id)=>Path.Combine(App.Data,"Silicon",id+".die.gz");
    public static BitmapSource Image(Lens view){
        var p=view.P;
        var bmp=BitmapSource.Create(p.Width,p.Height,96,96,PixelFormats.Bgr32,null,view.Active,p.Width*4);
        bmp.Freeze();return bmp;
    }
    public static void Save(BitmapSource pic,string file){
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(pic));
        using var stream=File.Open(file,FileMode.Create,FileAccess.Write);enc.Save(stream);
    }
    public static void Catalog(string folder,string[] keys){
        Directory.CreateDirectory(folder);
        foreach(string key in keys){
            using var stamp=File.OpenRead(FileName(key));
            var die=new Die(FileName(key));
            var photo=Path.Combine(folder,key+".overview.png");
            Save(Image(new Lens(die,Projection.All(die,512),Films.Main)),photo);
            string Hash(string path){
                using var file=File.OpenRead(path);
                return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(file));
            }
            File.WriteAllText(Path.Combine(folder,key+".overview.json"),System.Text.Json.JsonSerializer.Serialize(new{
                die.Hash,die.Report.Gds,Image=Hash(photo),key,mask=Films.Main}));
        }
    }
    // Direct microscope exports are useful both on the bench and for CI.
    public static void Export(string folder,string[] designs){
        Directory.CreateDirectory(folder);
        foreach(string id in designs){
            var stats=new List<string>();
            var sw=Stopwatch.StartNew();
            var die=new Die(FileName(id));
            stats.Add($"GDS {die.Report.Gds}  /  {die.Width} × {die.Height} nm");
            stats.Add($"{die.Chips.Length} placements, {die.Report.Transistors} channels, {die.Nets.Length} nets. Read {sw.ElapsedMilliseconds} ms.");
            int i=Array.FindIndex(die.Chips,c=>c.M.Name.StartsWith("xor2_")&&c.Name.StartsWith("U"));
            if(i<0)i=Array.FindIndex(die.Chips,c=>c.M.Mos.Length>0&&!c.M.Auxiliary);
            var chip=die.Chips[i];
            var loc=chip.Bounds;
            void Photo(string tag,Projection p,uint mask){
                sw.Restart();var v=new Lens(die,p,mask);
                stats.Add($"{tag}   {v.Chips.Count} cells   {v.Tracks.Count} wires   {v.ChannelsVisible} MOS   {sw.ElapsedMilliseconds} ms");
                Save(Image(v),Path.Combine(folder,id+"-"+tag+".png"));
            }
            void Local(string tag,double width,uint mask){
                double scale=1460/width;
                Photo(tag,new(1460,900,loc.X-730/scale,loc.Y+450/scale,scale),mask);
            }
            Photo("die",Projection.All(die,1024),Films.Main);
            Local("tracks",44500,Films.Main);
            Local("cell",loc.Width*1.33,Films.Local);
            Local("gates",loc.Width*1.33,Films.Devices);
            stats.Add($"cell {chip.Name}   {chip.M.Name}   ({loc.X}, {loc.Y}) nm   T{chip.FirstDevice}");
            File.WriteAllLines(Path.Combine(folder,id+".txt"),stats);
        }
    }
}

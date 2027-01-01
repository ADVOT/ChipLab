using ChipLab.Silicon;
using System.Diagnostics;
using System.Text.Json;
using System.Security.Cryptography;
using System.Runtime.InteropServices;

static partial class SiliconChecks
{
    public static void PlateChecks(string[] keys){
        static string Sha(ReadOnlySpan<byte> data)=>Convert.ToHexStringLower(SHA256.HashData(data));
        static string Hash(string path)=>Sha(File.ReadAllBytes(path));
        bool primary=keys.Contains("--core");
        if(keys.Length==0)keys=Directory.GetFiles("Silicon","*.die.gz").Select(p=>Path.GetFileName(p).Split('.')[0]).Order().ToArray();
        foreach(var key in keys.Where(q=>q!="--core")){
            var d=new Die($"Silicon/{key}.die.gz");
            if(d.Report.Transistors<Lens.LargePlate)continue;
            var rows=new List<object>();
            int n=d.Header.Ports.First(p=>p.Value>=2).Value;
            int origin=Array.FindIndex(d.Chips,p=>p.M.Mos.Length>0&&!p.M.Auxiliary);
            void Verify(Projection p,uint mask,ProbeFrame? ring=null){
                var t=Stopwatch.StartNew();
                var actual=new Lens(d,p,mask,ring);
                long paint=t.ElapsedMilliseconds;
                string path=actual.WritePlate("Evidence");
                t.Restart();
                var quick=Lens.Plate(d,p,mask,"Evidence",ring);
                long read=t.ElapsedMilliseconds;
                if(!quick.Precomputed||!actual.Base.AsSpan().SequenceEqual(quick.Base)||
                    !quick.Chips.SequenceEqual(actual.Chips)||!quick.Outer.SequenceEqual(actual.Outer))
                    throw new InvalidDataException($"缓存掩膜逐像素核对失败 {key} "+quick.PlateNote);
                foreach(var view in new[]{actual,quick}){
                    view.SelectedCell=origin;view.SelectedMos=0;view.SelectedNet=n;view.Expose();
                }
                if(!quick.Active.AsSpan().SequenceEqual(actual.Active))throw new InvalidDataException("动态高亮背景发生变化");
                bool rejected=false;
                using(var input=File.OpenRead(path)){
                    try{
                        bool useCore=mask==Lens.Submetal;
                        Lens.FromPlate(d,useCore?Lens.FullView(d):Projection.All(d,1536),useCore?Films.Main:Lens.Submetal,input);
                    }catch(InvalidDataException){rejected=true;}
                }
                if(!rejected)throw new InvalidDataException("接收了错误制造层或错误投影的缓存");
                int pixels=actual.Base.Length;long bytes=new FileInfo(path).Length;
                rows.Add(new{name=Path.GetFileName(path),sha=Hash(path),bytes,pixels,mask,p.Width,p.Height,rejected,
                    raster=Sha(MemoryMarshal.AsBytes(actual.Base.AsSpan())),sample=Sha(MemoryMarshal.AsBytes(actual.Active.AsSpan())),
                    probe=ring?.Index,paintMs=paint,readMs=read});
                Console.WriteLine($"{Path.GetFileName(path)}   {pixels:N0} pixels  {bytes:N0} bytes  {paint} ms → {read} ms");
            }
            Verify(Lens.FullView(d),Films.Main);
            Verify(Projection.All(d,1536),Lens.Submetal);
            Verify(Projection.All(d,830),Lens.Partition);
            if(!primary){
                var ports=PortMap.Load(d,$"Silicon/{key}.ports.json");
                var probe=new ProbeFrame(d,ports,$"Silicon/{key}.probe.json",$"Evidence/{key}.probe.json");
                Verify(probe.View(1416),Films.Main,probe);
            }
            var files=new[]{"Layout/OpticalPlate.cs","Layout/Raster.cs","Layout/Die.cs","Layout/ProbeFrame.cs","Checks/PlateChecks.cs"}.
                ToDictionary(p=>p,Hash);
            File.WriteAllText($"Evidence/{key}.optical.json",JsonSerializer.Serialize(new{key,result="PASS",gds=d.Report.Gds,
                atlas=d.Hash,source=files,rows},new JsonSerializerOptions{WriteIndented=true}));
        }
    }
}

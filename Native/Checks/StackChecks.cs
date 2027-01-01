using ChipLab.Silicon;
using System.Security.Cryptography;
using System.Text.Json;

static partial class SiliconChecks
{
    public static void Sections(string[] keys){
        var file="Silicon/stack.json";
        var models=HeightProfile.Load(file);
        foreach(string path in Directory.GetFiles("Silicon","*.die.gz").Order()){
            if(keys.Length>0&&!keys.Contains(Path.GetFileName(path).Split('.')[0]))continue;
            Inspect(new Die(path));
        }
        void Inspect(Die d){
            static long Area(NmRect r)=>r.Width*(long)r.Height;
            int mos=0,contacts=0,patches=0,shapes=0,sections=0,polys=0;
            var set=new HashSet<(int,int)>();
            foreach(var m in d.Header.Library){
                var a=StackPatch.MasterShapes(m);
                for(int j=0;j<m.Masks.Length;j++){
                    var src=m.Masks[j];var r=src.Rect;
                    if(!StackPatch.Supported(src.Layer))continue;
                    // Every source rectangle is partitioned, never padded,
                    // cropped or double counted in the unit model.
                    long area=0;
                    var pieces=a.Where(t=>t.Source==j).ToArray();
                    foreach(var b in pieces){
                        if(b.Layer!=src.Layer||b.Node!=src.Net||StackPatch.Meet(b.Rect,r)!=b.Rect)throw new InvalidDataException("shape");
                        area+=Area(b.Rect);
                        if(b.Layer==7){
                            contacts++;
                            // Check the actual node-matched lower and upper landing.
                            bool At(int z)=>m.Masks.Any(p=>p.Layer==z&&p.Net==src.Net&&p.Rect.Contains(r.X,r.Y));
                            if(!At(8)||At(6)==(At(4)||At(5))||At(6)!=(b.Band==22))throw new InvalidDataException("licon "+m.Name);
                            if(At(6))polys++;
                        }
                        foreach(var t in pieces)if(t!=b&&b.Rect.Touches(t.Rect))throw new InvalidDataException("overlap");
                    }
                    if(area!=Area(r))throw new InvalidDataException("area");
                    shapes++;
                }
                for(int j=0;j<m.Mos.Length;j++){
                    var ch=m.Mos[j];
                    var poly=a.Where(t=>t.Mos==j&&t.Layer==6).ToArray();
                    var diff=a.Single(t=>t.Mos==j&&t.Layer==4);
                    if(diff.Rect!=ch.Rect||poly.Sum(q=>Area(q.Rect))!=Area(ch.Rect)||poly.Any(q=>q.Node!=ch.Gate))
                        throw new InvalidDataException("electrode "+m.Name);
                    mos++;
                }
            }
            foreach(var c in d.Chips){
                if(!set.Add((c.MasterId,c.Flip)))continue;
                patches++;
                var patch=new StackPatch(d,c.Bounds.Expand(450));
                foreach(var r in patch.Shapes){
                    if(r.Cell<0){
                        var track=d.Routes[r.Source];
                        if(track.Layer!=r.Layer||track.Net!=r.Net||StackPatch.Meet(track.Rect,patch.Window)!=r.Rect)
                            throw new InvalidDataException("stale routing");
                    }else{
                        var owner=d.Chips[r.Cell];
                        var mask=owner.M.Masks[r.Source];
                        if(mask.Layer!=r.Layer||mask.Net!=r.Node||owner.PinNet(r.Node)!=r.Net||
                            StackPatch.Meet(owner.Transform(mask.Rect),r.Rect)!=r.Rect)throw new InvalidDataException("stale cell");
                    }
                    foreach(var model in models)if(model[r.Band].Height<=0)throw new InvalidDataException("z");
                }
                for(int n=0;n<c.M.Mos.Length;n++){
                    var box=c.DeviceBox(n);
                    foreach(bool vertical in new[]{false,true}){
                        var cut=vertical?patch.Section(Films.Main,x:box.X):patch.Section(Films.Main,y:box.Y);
                        var seen=cut.Where(b=>b.Cell==c.Index&&b.Mos==n).ToArray();
                        long width=vertical?box.Height:box.Width;
                        foreach(int z in new[]{4,6})if(seen.Where(b=>b.Layer==z).Sum(t=>Area(t.Rect))!=width)throw new InvalidDataException("cut "+c.Name);
                        sections++;
                    }
                }
            }
            if(mos==0||sections<mos*2||polys==0||contacts<=polys)throw new InvalidDataException("no sections");
            var doc=new{result="PASS",gds=d.Report.Gds,atlas=d.Hash,table=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant(),
                         profiles=models.Length,mos,contacts,polys,shapes,patches,sections};
            File.WriteAllText("Evidence/"+d.Key+".stack.json",JsonSerializer.Serialize(doc,new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine($"PASS {d.Key} · {patches} placement classes, {mos} master MOS, {polys}/{contacts} licon over poly, {sections} 1nm slices");
        }
    }
}

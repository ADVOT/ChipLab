using ChipLab.Silicon;
using System.Text.Json;

static partial class SiliconChecks
{
    public static void Probes(string[] keys){
        if(keys.Length==0)keys=Directory.GetFiles("Silicon","*.probe.json").Select(f=>Path.GetFileName(f).Split('.')[0]).Order().ToArray();
        if(keys.Length==0)throw new InvalidDataException("no probe package");
        foreach(string key in keys)Test(key);
        void Test(string k){
            var d=new Die("Silicon/"+k+".die.gz");
            var map=PortMap.Load(d,"Silicon/"+k+".ports.json");
            var probe=new ProbeFrame(d,map,$"Silicon/{k}.probe.json",$"Evidence/{k}.probe.json");
            var cells=probe.Shapes.Where(s=>s.Site>0).GroupBy(s=>s.Site).ToDictionary(g=>g.Key,g=>g.Select(s=>s.Mask).ToArray());
            var full=new Lens(d,probe.View(680),Films.Main,probe);
            if(full.Outer.Count!=probe.Shapes.Length||full.Chips.Count!=d.Chips.Length||full.Tracks.Count!=d.Routes.Length)
                throw new InvalidDataException("incomplete full view");
            int vias=0;var sampled=probe.Pads.First(t=>!t.Supply);
            foreach(var p in probe.Pads){
                var w=p.Window;
                if(probe.Hit(w.X,w.Y,Films.Main) is not WrapperShape hit||hit.Site!=p.Id||hit.Mask.Net!=p.Net||
                   probe.Hit(w.X,w.Y,Films.Local)!=null)
                    throw new InvalidDataException("pad opening pick "+p.Name);
                var masks=cells[p.Id];
                var cap=masks.Single(t=>t.Layer==18).Rect;
                if(!cap.Contains(w.Left,w.Bottom)||!cap.Contains(w.Right-1,w.Top-1)||
                   masks.Count(m=>m.Layer==16)!=4||masks.Count(m=>m.Layer==17)!=170)throw new InvalidDataException("pad count");
                foreach(var cut in masks.Where(m=>m.Layer==17)){
                    var v=cut.Rect;
                    if(!masks.Any(m=>m.Layer==16&&m.Rect.Contains(v.X,v.Y))||!cap.Contains(v.X,v.Y)||
                        probe.Hit(v.X,v.Y,1u<<17) is not WrapperShape via||via.Site!=p.Id||via.Mask!=cut)
                        throw new InvalidDataException("via4 "+p.Id);
                    vias++;
                }
                if(!p.Supply){
                    int x=p.Port![0]-probe.DX,y=p.Port[1]-probe.DY;
                    if(!probe.Traces[p.Net].Any(j=>probe.Shapes[j].Mask.Rect.Contains(x,y)))
                        throw new InvalidDataException("pin overlap "+p.Name);
                }
            }
            full.SelectedNet=sampled.Net;full.Expose();
            int index=(int)full.P.Y(sampled.Window.Y)*full.P.Width+(int)full.P.X(sampled.Window.X);
            if(full.HighlightedRoutes!=d.NetRoutes[sampled.Net].Length+probe.Traces[sampled.Net].Length||full.Active[index]==full.Base[index])
                throw new InvalidDataException("overlay");
            var assembly=Carrier.Load(probe,"Silicon","Evidence");
            var lands=new HashSet<(int,int)>();
            foreach(var pin in assembly.Pins){
                var loop=pin.Curve(assembly.Profile).ToArray();
                if(loop[0]!=(pin.Source[0],pin.Source[1],275000)||loop[^1]!=(pin.Finger[0],pin.Finger[1],0)||
                    !lands.Add((pin.Land[0],pin.Land[1]))||!probe.Sites[pin.Pad.Net].Contains(pin.Pad)||
                    probe.Hit(loop[0].X+probe.Side/2-probe.DX,loop[0].Y+probe.Side/2-probe.DY,Films.Main)?.Site!=pin.Id)
                    throw new InvalidDataException(k+" substrate route "+pin.Id);
            }
            int rejected=0;
            var m=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes($"Silicon/{k}.carrier.json"))!;
            var stamp=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes($"Evidence/{k}.carrier.json"))!;
            var pins=m["pins"]!.AsArray();var oldBond=pins[0]!["source"]!.DeepClone();
            pins[0]!["source"]=pins[1]!["source"]!.DeepClone();pins[1]!["source"]=oldBond;
            byte[] miswired=JsonSerializer.SerializeToUtf8Bytes(m);
            try{_ = new Carrier(probe,miswired,JsonSerializer.SerializeToUtf8Bytes(stamp));}
            catch(InvalidDataException){rejected++;}
            stamp["index"]=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(miswired));
            try{_ = new Carrier(probe,miswired,JsonSerializer.SerializeToUtf8Bytes(stamp));}
            catch(InvalidDataException ex)when(ex.Message.Contains("开口或引线")){rejected++;}
            if(rejected!=2)throw new InvalidDataException("crossed bond control "+k);
            string result="PASS";int pads=probe.Pads.Length,shapes=probe.Shapes.Length;
            File.WriteAllText($"Evidence/{k}.probe-ui.json",JsonSerializer.Serialize(new{result,key=k,atlas=d.Hash,probe=probe.Hash,pads,vias,shapes,signals=map.Signals,carrier=assembly.Hash,carrierIndex=assembly.Index,lands=lands.Count,rejected}));
            Console.WriteLine($"PASS probe {k} {pads} pads, {map.Signals} isolated signal sites, {vias} via4 picks, {shapes} external masks and overlay, {lands.Count} LGA branches, {rejected} negatives");
        }
    }
}

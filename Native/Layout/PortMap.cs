using System.Text.Json;

namespace ChipLab.Silicon;

// Pin boxes are purpose 16. They mark a landing on real routing (purpose
// 20), rather than adding new conductors or inferring a package pinout.
public sealed record Terminal(string Name,string NetName,int Net,string Direction,int[][] Shapes,int[][] Labels)
{
    public bool Supply=>Net<2;
    public string Bus=>Name.Split('[')[0];
    public int Bit=>int.TryParse(Name.Split('[').Last().TrimEnd(']'),out int index)?index:-1;
    public string Kind=>Supply?"供电":Direction=="INPUT"?"输入":"输出";
    public int Layer=>Shapes[0][0];
    public NmRect Box(int i=0){
        var r=Shapes[i];
        return new(r[1],r[2],r[3],r[4]);
    }
}
public sealed record PortMap(string Result,string Key,string Gds,string Def,int Signals,int PinShapes,int Texts,Terminal[] Terminals)
{
    public static PortMap Load(Die d,string path){
        var doc=JsonSerializer.Deserialize<PortMap>(File.ReadAllBytes(path),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        if(doc==null||doc.Result!="PASS"||doc.Key!=d.Key||doc.Gds!=d.Report.Gds||doc.Def!=d.Report.Def||
           doc.Signals!=d.Header.Ports.Count(p=>p.Value>1)||doc.Terminals.Length!=doc.Signals+2||
           doc.Terminals.Select(p=>p.Net).Distinct().Count()!=doc.Terminals.Length||
           doc.PinShapes!=doc.Terminals.Sum(p=>p.Shapes.Length)||doc.Texts!=doc.Terminals.Sum(p=>p.Labels.Length))
            throw new InvalidDataException("芯片端子表与版图不一致");
        var near=new List<int>();
        foreach(var t in doc.Terminals){
            if((uint)t.Net>=d.Nets.Length||d.Nets[t.Net]!=t.NetName||
               t.Net!=(t.Name switch {"VGND"=>0,"VPWR"=>1,_=>d.Header.Ports.GetValueOrDefault(t.Name,-1)})||
               t.Labels.Length==0||t.Shapes.Length==0||(!t.Supply&&t.Shapes.Length!=1)||
               t.Direction is not ("INPUT" or "OUTPUT" or "INOUT"))throw new InvalidDataException(t.Name);
            foreach(var (j,pin) in t.Shapes.Index()){
                if(pin.Length!=5||pin[0] is <8 or >18||(pin[0]&1)!=0)throw new InvalidDataException("引脚工艺层");
                var box=t.Box(j);
                if(box.Width<=0||box.Height<=0)throw new InvalidDataException(t.Name);
                // Cross-check exported pin index against the geometric routing
                // labels independently computed by the metal connectivity pass.
                near.Clear();
                if(!t.Supply)d.Tracks.Query(box,near);
                IEnumerable<int> tracks=t.Supply?d.NetRoutes[t.Net]:near;
                if(!tracks.Any(i=>d.Routes[i] is var q&&q.Net==t.Net&&q.Layer==pin[0]&&q.Rect.Touches(box)))
                    throw new InvalidDataException("未接工艺层端子 "+t.Name);
            }
            foreach(var a in t.Labels)
                if(a.Length!=3||!t.Shapes.Any(b=>b[0]==a[0]&&b[1]<=a[1]&&b[2]<=a[2]&&a[1]<b[3]&&a[2]<b[4]))
                    throw new InvalidDataException("GDS 标签坐标 "+t.Name);
        }
        return doc;
    }
}

using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace ChipLab.Engine;

// A second drawing of the *same* design. The ASIC revision, Part.Path, clock,
// node numbering and the objects used for selection remain immutable. Bind by
// ordered electrical terminals first; screen coordinates only draw the result.
internal static class WiredSheet
{
    sealed record Binding(string Reference,string Drawing,string Source,string Wired,
                          int[] Anchors,int[] Bits,Dictionary<string,int[]> Signals);
    sealed class Projection
    {
        public readonly LogicFile File;
        public readonly Layout Layout;
        public readonly Part[] Visible;
        public readonly Dictionary<Part,Symbol> Shapes=[];
        public readonly Dictionary<string,(Part Part,int Index)> Leads=[];
        public Projection(Block cpu)
        {
            static void Check(bool ok,string item){
                if(!ok)throw new InvalidDataException("流水线明线图与电气基线不一致 · "+item);
            }
            string folder=cpu.File.Folder;
            string Hash(string name){
                using var stream=System.IO.File.OpenRead(Path.Combine(folder,name));
                return Convert.ToHexStringLower(SHA256.HashData(stream));
            }
            var map=JsonSerializer.Deserialize<Binding>(System.IO.File.ReadAllBytes(
                Path.Combine(folder,"wired.binding.json")),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})
                ??throw new InvalidDataException("缺少流水线端口对应表");
            File=LogicFile.Load(folder,"wired");
            Check(cpu.File.Sha256==map.Source&&File.Sha256==map.Wired&&cpu.File.Main==File.Main&&
                  Hash("pipe.json")==map.Reference&&Hash("wired.json")==map.Drawing,"源文件与连接摘要");
            var raw=File.Definition(File.Main);
            Check(map.Anchors.Length==raw.Parts.Length&&raw.Count==cpu.Nets.Length&&
                  map.Bits.Order().SequenceEqual(Enumerable.Range(0,raw.Count)),"逐位双射");
            int[] Reindex(int[] bits)=>Array.ConvertAll(bits,n=>map.Bits[n]);
            var symbols=new Symbol[raw.Parts.Length];
            Visible=new Part[symbols.Length];
            var covered=new HashSet<int>();
            var threads=new HashSet<int>();
            for(int i=0;i<symbols.Length;i++){
                int index=map.Anchors[i];var drawing=raw.Parts[i];
                if(drawing.Name=="Text"){
                    Check(index==-1&&drawing.Ports.Length==0,"文字不可接电");
                    Visible[i]=new Part{Id=-1,Parent=cpu,Symbol=symbols[i]=drawing};
                    continue;
                }
                Check((uint)index<cpu.Parts.Length&&covered.Add(index),drawing.Key);
                var p=Visible[i]=cpu.Parts[index];var old=p.Symbol;
                Check(old.Name==drawing.Name&&old.Sub==drawing.Sub&&old.Ports.Length==drawing.Ports.Length,drawing.Key);
                if(p.Name=="Tunnel")Check(old.Label==drawing.Label,drawing.Key);
                else Check(old.Attrs.Count==drawing.Attrs.Count&&old.Attrs.All(k=>drawing.Attr(k.Key)==k.Value),drawing.Key);
                var pins=new Terminal[old.Ports.Length];
                for(int k=0;k<pins.Length;k++){
                    var before=old.Ports[k];var after=drawing.Ports[k];
                    var bits=Reindex(after.Bits);
                    Check(before.Dir==after.Dir&&before.Pin==after.Pin&&
                        (before.Inside??[]).SequenceEqual(after.Inside??[])&&before.Bits.SequenceEqual(bits)&&
                        p.Pins[k].SequenceEqual(bits.Select(n=>cpu.Nets[n])),drawing.Key+" / "+k);
                    pins[k]=after with{Bits=bits};
                    if(p.Name!="Tunnel")threads.UnionWith(bits);
                }
                Shapes.Add(p,symbols[i]=new Symbol{Name=drawing.Name,Sub=drawing.Sub,Attrs=drawing.Attrs,
                    Pos=drawing.Pos,Box=drawing.Box,Ports=pins});
            }
            Check(threads.Count==raw.Count&&cpu.Parts.Index().All(x=>
                x.Item.Name is "Tunnel" or "Text"||covered.Contains(x.Index)),"元件与端口覆盖");
            foreach(var (name,lead) in map.Signals){
                var part=cpu.Parts[lead[0]];
                Check(Shapes.ContainsKey(part)&&part.Name is not ("Tunnel" or "Text")&&
                      part.Pins[lead[1]].SequenceEqual(cpu.Bus(name)),name);
                Leads.Add(name,(part,lead[1]));
            }
            Check(cpu.Parts.Where(p=>p.Name=="Tunnel").Select(p=>p.Label).ToHashSet().SetEquals(Leads.Keys),"信号名");
            Layout=new Layout{Name=raw.Name,Box=raw.Box,Count=raw.Count,Diagram=raw.Diagram,Parts=symbols,
                Wires=Array.ConvertAll(raw.Wires,line=>line with{Bits=Reindex(line.Bits)})};
        }
    }
    static readonly ConditionalWeakTable<Block,Projection> cache=new();
    static Projection? Project(Block b)=>b.Owner==null&&b.File.Id=="pipe"&&b.Name=="Pipeline"
        ?cache.GetValue(b,static block=>new Projection(block)):null;
    public static LogicFile SheetFile(this Block b)=>Project(b)?.File??b.File;
    public static Layout Sheet(this Block b)=>Project(b)?.Layout??b.Layout;
    public static Part[] Drawn(this Block b)=>Project(b)?.Visible??b.Parts;
    public static Symbol Shape(this Part p)=>Project(p.Parent)?.Shapes.GetValueOrDefault(p)??p.Symbol;
    public static (Part Part,int Index)? SignalPin(this Block b,string name)=>
        Project(b) is {} map&&map.Leads.TryGetValue(name,out var end)?end:null;
    public static Part SignalPart(this Block b,string name)=>b.SignalPin(name)?.Part??
        b.Parts.First(p=>p.Name=="Tunnel"&&p.Label==name);
    public static string SheetPath(this Part p)=>p.Parent.Owner is {} parent
        ?parent.SheetPath()+"/"+p.Shape().Key:p.Parent.Path+"/"+p.Shape().Key;
}

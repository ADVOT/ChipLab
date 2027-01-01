using ChipLab.Engine;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // Generated extended sheets have one Logisim gate per teaching cell.
    // Bind each input as well as Y. The export gives one N-labelled
    // tunnel for each local thread, including the clock and external pins.
    sealed class SystemDrawing
    {
        public readonly LogicFile File;
        public readonly ChipLab.Engine.Layout Layout;
        public readonly SheetData Data;
        public readonly Rect Bounds;
        public readonly int[] Wires;
        public readonly Dictionary<int,int> Number=[];
        public readonly Dictionary<int,int[]> Gate=[];
        public readonly Dictionary<int,int> Symbols=[];
        public readonly Dictionary<int,int[]> Sinks=[];
        public readonly Dictionary<Part,Rect> Sections=[];
        public readonly Fabric Machine;
        public readonly Rect[] Boxes;
        public readonly Rect[] Segments;
        public readonly int[][] Grid,Traces;
        public readonly Dictionary<int,int> Terminals=[];
        public readonly int Inputs;
        public const int Step=1050;
        readonly int across;
        public static Rect RectOfGate(int[] loc)=>new(loc[2]-211,loc[3]-56,364,159);
        public SystemDrawing(Fabric f,string source,SheetData data){
            Machine=f;Data=data;
            File=LogicFile.Load(App.ModelFolder,source);Layout=File.Definition(File.Main);
            if(!File.Sha256.Equals(data.Sha,StringComparison.OrdinalIgnoreCase)||File.Original!=data.Sheet)
                throw new InvalidDataException("扩展矢量图与探针表版本不同");
            Bounds=new(0,0,data.Cols*data.Width,data.Rows*data.Height);
            Wires=Enumerable.Repeat(-1,Layout.Count).ToArray();
            var own=new Dictionary<int,int>();var positions=new Dictionary<(int,int),int>();
            Boxes=new Rect[Layout.Parts.Length];
            foreach(var (k,p) in Layout.Parts.Index()){
                Boxes[k]=CircuitBook.RectOf(p.Box);
                if(p.Name=="Text")continue;
                if(p.Name is "Tunnel" or "Pin"){
                    if(!p.Label.StartsWith('N')||!int.TryParse(p.Label.AsSpan(1),out var n)||(uint)n>=f.Values.Length||
                        p.Ports.Length!=1||p.Ports[0].Bits.Length!=1)throw new InvalidDataException("扩展图端子 "+p.Label);
                    int b=p.Ports[0].Bits[0];
                    if(Wires[b]>=0&&Wires[b]!=n||own.TryGetValue(n,out int other)&&other!=b)
                        throw new InvalidDataException("扩展端子短接或分裂 "+p.Label);
                    Wires[b]=n;own[n]=b;Terminals.Add(k,n);
                }else if(p.Name!="Constant")positions.Add((p.Pos[0],p.Pos[1]),k);
            }
            if(Wires.Any(n=>n<0)||positions.Count!=data.Gates.Length)throw new InvalidDataException("扩展页元件或信号数不符");
            string[] kinds=["Buffer","NOT Gate","AND Gate","OR Gate","XOR Gate","Multiplexer","NAND Gate","NOR Gate","Register"];
            var loads=new Dictionary<int,List<int>>();
            foreach(var row in data.Gates){
                int u=row[0];ref readonly var c=ref f.Units[u];
                int ix=positions[(row[2],row[3])];var part=Layout.Parts[ix];
                int output=c.Kind==Kind.Mux?3:0;
                int[] order=c.Kind switch{Kind.Mux=>[0,1,2],Kind.FlipFlop=>[1,4,3,2],_=>Enumerable.Range(1,c.Design.InputCount).ToArray()};
                int Pin(int i)=>Wires[part.Ports[i].Bits.Single()];
                if(part.Name!=kinds[(int)c.Kind]||output>=part.Ports.Length||Pin(output)!=c.Y||part.Ports[output].Dir!="o"||
                    c.Design.InputCount!=order.Length||f.Drivers[c.Y]!=u||row[1]!=c.Y)
                    throw new InvalidDataException($"扩展页输出与门号不符  {part.Key}  N{c.Y}");
                for(int k=0;k<order.Length;k++){
                    int n=Pin(order[k]);
                    if(n!=c.Input(k)||part.Ports[order[k]].Dir!="i")
                        throw new InvalidDataException($"{part.Name}  N{c.Y} 输入 {k} 为 N{n}，网表 N{c.Input(k)}");
                    if(!loads.TryGetValue(n,out var list))loads.Add(n,list=[]);
                    if(list.Count==0||list[^1]!=u)list.Add(u);
                    Inputs++;
                }
                var p=f.Owner(u);
                var region=Sections.GetValueOrDefault(p,Rect.Empty);region.Union(RectOfGate(row));Sections[p]=region;
                Gate.Add(u,row);Number.Add(c.Y,u);Symbols.Add(ix,u);
            }
            foreach(var (k,list) in loads)Sinks[k]=list.ToArray();
            Segments=Layout.Wires.Select(line=>{
                if(line.Bits.Length!=1)throw new InvalidDataException("扩展页应为逐位信号");
                var e=line.Ends;var r=new Rect(new Point(e[0],e[1]),new Point(e[2],e[3]));r.Inflate(1,1);return r;
            }).ToArray();
            across=(int)Math.Ceiling(Bounds.Width/Step);
            int bands=(int)Math.Ceiling(Bounds.Height/Step);
            int[][] Index(Rect[] rects){
                var parts=Enumerable.Range(0,across*bands).Select(_=>new List<int>()).ToArray();
                foreach(var (k,r) in rects.Index())foreach(int n in Bands(r))parts[n].Add(k);
                return parts.Select(t=>t.ToArray()).ToArray();
            }
            Grid=Index(Boxes);Traces=Index(Segments);
        }
        public IEnumerable<int> Bands(Rect rect){
            rect.Intersect(Bounds);if(rect.IsEmpty)yield break;
            int last=(int)Math.Ceiling(Bounds.Height/Step)-1;
            for(int j=(int)(rect.Top/Step);j<=Math.Min(last,(int)(rect.Bottom/Step));j++)
                for(int k=(int)(rect.Left/Step);k<=Math.Min(across-1,(int)(rect.Right/Step));k++)yield return j*across+k;
        }
        public IEnumerable<int> Visible(Rect rect,bool lines){
            var table=lines?Traces:Grid;var boxes=lines?Segments:Boxes;
            var seen=new HashSet<int>();
            foreach(int n in Bands(rect))foreach(int k in table[n])
                if(seen.Add(k)&&rect.IntersectsWith(boxes[k]))yield return k;
        }
        public int? Match(Part p,int signal){
            if(Number.TryGetValue(signal,out int u)&&Machine.Owner(u)==p)return u;
            if(Sinks.TryGetValue(signal,out var near))foreach(int j in near)if(Machine.Owner(j)==p)return j;
            return null;
        }
    }
    SystemDrawing? extraDiagram;
    SystemDrawing SystemMap=>extraDiagram?.Machine==F?extraDiagram:extraDiagram=new(F,SourceId,GateSheet());
}

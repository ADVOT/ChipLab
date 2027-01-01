using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace ChipLab.Desktop;

// Geometry is a sealed companion to the bit-thread export. A wrong design,
// symbol order or revision must never become a clickable but unrelated drawing.
sealed class CircuitArt
{
    internal sealed record Sheet(DrawingGroup Lines,DrawingGroup[] Parts,DrawingGroup Full);
    public readonly Dictionary<string,Sheet> Pages=new(StringComparer.Ordinal);
    public readonly int Shapes,Segments,Labels,Components,Wires;
    sealed record Cached(string Version,Task<CircuitArt> Read);
    static readonly Dictionary<(string Folder,string Id,string Sha,bool Paper),Cached> memory=[];
    static readonly object guard=new();
    internal readonly long Started=System.Diagnostics.Stopwatch.GetTimestamp(),Finished;
    readonly LogicFile source;
    readonly string version;
    static string Stamp(LogicFile file){
        static string Key(string path){
            var f=new FileInfo(path);
            return f.Exists?$"{f.Length}/{f.LastWriteTimeUtc.Ticks}":"-";
        }
        var path=Path.Combine(file.Folder,file.Id);
        return Key(path+".vectors.gz")+"/"+Key(path+".json");
    }
    internal bool MatchesCurrent()=>version==Stamp(source);
    static (string,string,string,bool) KeyOf(LogicFile file,bool paper)=>(file.Folder,file.Id,file.Sha256,paper);
    internal static Task<CircuitArt> Prepare(LogicFile file,bool paper){
        var key=KeyOf(file,paper);
        var stamp=Stamp(file);
        lock(guard){
            if(memory.TryGetValue(key,out var prior)&&prior.Version==stamp&&!prior.Read.IsFaulted)return prior.Read;
            var load=Task.Run(()=>new CircuitArt(file,paper,stamp));
            memory[key]=new(stamp,load);return load;
        }
    }
    internal static Task<CircuitArt>? Reading(LogicFile file,bool paper){
        lock(guard)return memory.GetValueOrDefault(KeyOf(file,paper))?.Read;
    }
    // Synchronous consumers are the existing exports, isolated capture tests
    // and the first open of a non-prefetched drawing. No lock spans file I/O.
    public static CircuitArt Load(LogicFile file,bool paper=false){
        var key=KeyOf(file,paper);
        Task<CircuitArt>? read;
        lock(guard)read=memory.GetValueOrDefault(key)?.Read;
        if(read!=null)return read.GetAwaiter().GetResult();
        return Prepare(file,paper).GetAwaiter().GetResult();
    }
    CircuitArt(LogicFile file,bool paper,string stamp){
        source=file;version=stamp;
        string fileName=Path.Combine(file.Folder,file.Id+".vectors.gz");
        using var input=File.OpenRead(fileName);
        using var compressed=new GZipStream(input,CompressionMode.Decompress);
        using var stream=new BinaryReader(compressed,Encoding.UTF8);
        void Check(bool ok,string what){
            if(!ok)throw new InvalidDataException(file.Id+" · Logisim 矢量索引不符 · "+what);
        }
        int Next()=>stream.ReadInt32();
        string Text(){
            int len=Next();Check(len is >=0 and <=4096,"名称长度");
            return Encoding.UTF8.GetString(stream.ReadBytes(len));
        }
        Point Vertex(){
            float a=stream.ReadSingle(),b=stream.ReadSingle();
            if(!(Math.Abs(a)<1000000&&Math.Abs(b)<1000000))throw new InvalidDataException("矢量坐标超界");
            return new(a,b);
        }
        var brushes=new Dictionary<(int,bool,bool),SolidColorBrush>();
        Brush Tone(int color,bool label,bool conductor){
            if(brushes.TryGetValue((color,label,conductor),out var ink))return ink;
            byte a=(byte)(color>>24),r=(byte)(color>>16),g=(byte)(color>>8),b=(byte)color;
            if(!paper){
                double intensity=Math.Pow(Math.Clamp(1-(.2126*r+.7152*g+.0722*b)/255,0,1),.68);
                var top=label?(232,240,246):conductor?(81,108,129):(170,193,208);
                r=(byte)(13+(top.Item1-13)*intensity);
                g=(byte)(25+(top.Item2-25)*intensity);
                b=(byte)(36+(top.Item3-36)*intensity);
            }
            ink=new(Color.FromArgb(a,r,g,b));ink.Freeze();brushes.Add((color,label,conductor),ink);
            return ink;
        }
        int shapes=0,segments=0,labels=0,parts=0,wires=0;
        DrawingGroup Layer(bool conductor){
            var group=new DrawingGroup();
            using(var dc=group.Open()){
                while(true){
                    int tag=stream.ReadByte();if(tag==0)break;
                    Check(tag is 1 or 2&&++shapes<=200000,"图形类型");
                    if(tag==2)labels++;
                    var brush=Tone(Next(),tag==2,conductor);
                    var path=new StreamGeometry{FillRule=stream.ReadByte()==0?FillRule.EvenOdd:FillRule.Nonzero};
                    using(var sink=path.Open()){
                        Point first=default;bool drawing=false;
                        while(true){
                            int verb=stream.ReadByte();if(verb==255)break;
                            Check(++segments<=12000000&&(verb==0||drawing),"路径");
                            switch(verb){
                                case 0:first=Vertex();drawing=true;sink.BeginFigure(first,true,false);break;
                                case 1:sink.LineTo(Vertex(),false,false);break;
                                case 2:sink.QuadraticBezierTo(Vertex(),Vertex(),false,false);break;
                                case 3:sink.BezierTo(Vertex(),Vertex(),Vertex(),false,false);break;
                                case 4:sink.LineTo(first,false,false);break;
                                default:throw new InvalidDataException("未识别的 Logisim 曲线");
                            }
                        }
                    }
                    path.Freeze();dc.DrawGeometry(brush,null,path);
                }
            }
            group.Freeze();return group;
        }
        Check(Encoding.ASCII.GetString(stream.ReadBytes(8))=="CLVECT02","格式");
        Check(stream.ReadBytes(32).SequenceEqual(Convert.FromHexString(file.Sha256)),".circ");
        using(var json=File.OpenRead(Path.Combine(file.Folder,file.Id+".json")))
            Check(stream.ReadBytes(32).SequenceEqual(SHA256.HashData(json)),"逐位连接表");
        Check(Next()==file.Modules.Length,"图纸数量");
        foreach(var page in file.Modules){
            Check(Text()==page.Name&&page.Box.All(x=>x==Next())&&Next()==page.Parts.Length&&Next()==page.Wires.Length,page.Name);
            var all=new DrawingGroup();
            var traces=Layer(true);all.Children.Add(traces);
            var symbols=new DrawingGroup[page.Parts.Length];
            for(int i=0;i<symbols.Length;i++){
                var p=page.Parts[i];
                Check(Text()==p.Name&&Next()==p.Pos[0]&&Next()==p.Pos[1],page.Name+"/"+p.Key);
                symbols[i]=Layer(false);
                all.Children.Add(symbols[i]);
            }
            all.Freeze();parts+=symbols.Length;wires+=page.Wires.Length;
            Pages.Add(page.Name,new(traces,symbols,all));
        }
        Check(Next()==shapes&&Next()==segments&&Next()==labels&&compressed.ReadByte()<0,"图元计数");
        Shapes=shapes;Segments=segments;Labels=labels;Components=parts;Wires=wires;
        Finished=System.Diagnostics.Stopwatch.GetTimestamp();
    }
}

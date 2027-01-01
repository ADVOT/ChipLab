using System.Text.Json;
using System.Security.Cryptography;

namespace ChipLab.Silicon;

// All dimensions are integral GDS database units (nm). Keep pin identifiers
// even when several loads share the same net. The violation is pin-specific.
public sealed record AntennaBridge(string key,string revision,string gds,string priorGds,int vias,
    string result,int[][] masks,AntennaBridge.Stamp audit,AntennaBridge.Region[] windows)
{
    public sealed record Stamp(string version,string export,string odb,Dictionary<string,string> files);
    public sealed record Peer(string pin,string master,double before,double after,double limit,double newLimit,int line,int newLine,bool bad);
    public sealed record Change(int[] added,int[] removed);
    public sealed record Region(string net,string pin,string master,int left,int right,int y,int[] box,double prior,
        double limit,double post,double newLimit,int priorLine,int postLine,Peer[] peers,Change delta,int[][] original,int[][] repaired)
    {
        public NmRect Bounds=>new(box[0],box[1],box[2],box[3]);
        public IEnumerable<MaskBox> Masks(bool after)=>
            (after?repaired:original).Select(r=>new MaskBox(r[0],-1,r[1],r[2],r[3],r[4]));
        internal void Validate(){
            var p=peers.Single(v=>v.bad);
            Check(master==p.master&&pin==p.pin&&p.before==prior&&p.after==post&&p.limit==limit&&p.newLimit==newLimit&&
                p.line==priorLine&&p.newLine==postLine&&prior>limit&&post<=newLimit&&newLimit>0&&limit>0,net+" 引脚");
            Check(peers.DistinctBy(v=>v.pin).Count()==peers.Length&&peers.All(v=>v.line>0&&v.newLine>0&&
                v.bad==(v.before>v.limit)&&v.after<=v.newLimit),net+" 负载");
            Check(right>left&&Bounds==new NmRect(left-300,y-300,right+300,y+300)&&
                original.Concat(repaired).All(r=>r.Length==5&&r[0] is >=9 and <=13&&r[1]<r[3]&&r[2]<r[4]&&
                Bounds.Contains(r[1],r[2])&&Bounds.Contains(r[3]-1,r[4]-1)),net+" 窗口");
            Check(delta.added.Length==5&&delta.removed.Length==5&&delta.added[2]==2*150*150&&
                delta.removed[1]>0&&delta.added[3]>0&&delta.added[0]+delta.removed[0]+delta.added[4]+delta.removed[4]==0,net+" 掩膜差");
        }
    }
    static void Check(bool ok,string name){
        if(!ok)throw new InvalidDataException("天线效应核对失败  "+name);
    }
    public static AntennaBridge Load(string path){
        var p=JsonSerializer.Deserialize<AntennaBridge>(File.ReadAllBytes(path))??throw new InvalidDataException(path);
        Check(p.key is "mx1" or "mx5"&&p.gds.Length==64&&p.gds!=p.priorGds&&p.priorGds.Length==64&&
            p.audit.odb.Length==64&&p.audit.export.Length==64&&p.result=="PASS"&&p.windows.Length==(p.key=="mx1"?1:3)&&
            p.vias==2*p.windows.Length&&p.windows.Select(w=>w.net).Distinct().Count()==p.windows.Length,path);
        Check(p.masks.Length==5&&p.masks.Select(a=>a[2]).SequenceEqual(new[]{9,10,11,12,13})&&
            p.masks.All(m=>Stencil.Masks[m[2]].Gds==m[0]+"/"+m[1]),"工艺层");
        foreach(var w in p.windows){
            w.Validate();p.Compare(w,null);
            Check(p.audit.files[w.net+".rpt"].Length==64,w.net);
        }
        return p;
    }
    public sealed record Part(int Layer,NmRect Box,bool Added);
    public sealed record Jump(Region Window,Conductor Graph,Placement LoadCell,int Node,Landing[] Electrodes,int[] Holes,
        Part[] Edits,MaskWalk[] Paths,int Samples);
    // Compare the union of every rectangle, including neighbours. The native
    // atlas can split a polygon differently from KLayout. On each open tile
    // of the combined coordinate grid every membership predicate is constant.
    (Part[] Edits,int Count) Compare(Region w,Die? d){
        List<Part> delta=[];int samples=0;
        List<MaskBox> atlas=[];
        if(d!=null){
            var ids=new List<int>();d.Tracks.Query(w.Bounds,ids);
            foreach(int i in ids){
                var shape=d.Routes[i];
                if(shape.Layer is >=9 and <=13&&shape.Rect.Touches(w.Bounds))atlas.Add(shape);
            }
            ids.Clear();d.Cells.Query(w.Bounds,ids);
            foreach(int i in ids){
                var cell=d.Chips[i];
                foreach(var s in cell.M.Masks){
                    if(s.Layer is <9 or >13)continue;
                    var r=cell.Transform(s.Rect);
                    if(r.Touches(w.Bounds))atlas.Add(new(s.Layer,-1,r.Left,r.Bottom,r.Right,r.Top));
                }
            }
        }
        for(int layer=9;layer<=13;layer++){
            var old=w.Masks(false).Where(a=>a.Layer==layer).ToArray();
            var current=w.Masks(true).Where(a=>a.Layer==layer).ToArray();
            var independent=atlas.Where(a=>a.Layer==layer).ToArray();
            var all=old.Concat(current).Concat(independent).ToArray();var b=w.Bounds;
            int[] xs=all.SelectMany(a=>new[]{a.Left,a.Right}).Where(x=>x>b.Left&&x<b.Right).Append(b.Left).Append(b.Right).Distinct().Order().ToArray();
            int[] ys=all.SelectMany(a=>new[]{a.Bottom,a.Top}).Where(y=>y>b.Bottom&&y<b.Top).Append(b.Bottom).Append(b.Top).Distinct().Order().ToArray();
            int gain=0,loss=0;
            for(int i=1;i<xs.Length;i++)for(int j=1;j<ys.Length;j++){
                NmRect r=new(xs[i-1],ys[j-1],xs[i],ys[j]);
                bool In(MaskBox[] pieces)=>pieces.Any(a=>a.Rect.Contains(r.Left,r.Bottom));
                bool past=In(old),present=In(current);
                samples++;
                if(d!=null)Check(present==In(independent),$"{w.net} 掩膜 {layer} / {r}");
                if(past==present)continue;
                delta.Add(new(layer,r,present));
                if(present)gain+=r.Width*r.Height;else loss+=r.Width*r.Height;
            }
            Check(gain==w.delta.added[layer-9]&&loss==w.delta.removed[layer-9],w.net+" 掩膜面积");
        }
        return (delta.ToArray(),samples);
    }
    public Part[] Changes(int ordinal)=>Compare(windows[ordinal],null).Edits;
    public Jump Bind(Die d,int ordinal){
        Check(d.Key==key&&d.Report.Gds==gds&&d.Report.Def==audit.export,"物理批次");
        var w=windows[ordinal];
        var (changes,count)=Compare(w,d);
        string[] split=w.pin.Split('/');var cell=d.Chips[d.ByName[split[0]]];
        int pin=Array.IndexOf(cell.M.Pins,split[1]);
        Check(w.master=="sky130_fd_sc_hd__"+cell.M.Name&&cell.M.InPins.Contains(pin),w.pin);
        int net=cell.Nets[pin];
        Check(net>1&&d.Nets[net]==w.net,w.net+" 网络");
        foreach(var p in w.peers){
            var parts=p.pin.Split('/');var receiver=d.Chips[d.ByName[parts[0]]];
            int input=Array.IndexOf(receiver.M.Pins,parts[1]);
            Check(input>=0&&receiver.Nets[input]==net&&p.master=="sky130_fd_sc_hd__"+receiver.M.Name,p.pin+" 同网");
        }
        var graph=new Conductor(d,net);
        Check(graph.OpenCuts==0&&graph.ComponentCount==1,w.net+" 连通");
        var gates=graph.Ends.Where(p=>p.Cell==cell.Index&&p.Node==pin&&p.Side=='G'&&p.Mos>=0).ToArray();
        Check(gates.Length>0&&gates.Length==cell.M.Mos.Count(t=>t.Gate==pin)&&
            gates.All(e=>cell.M.Mos[e.Mos].Gate==pin),w.pin+" 栅极");
        int[] holes=new[]{w.left,w.right}.Select(x=>graph.Tiles.FindIndex(t=>t.Layer==11&&
            t.Box==new NmRect(x-75,w.y-75,x+75,w.y+75))).ToArray();
        Check(holes.Distinct().Count()==2&&holes.All(i=>i>=0),w.net+" V1");
        var drivers=graph.Ends.Where(e=>e.Cell==d.Driver[net]&&e.Cell>=0&&e.Side is 'D' or 'S').ToArray();
        Check(drivers.Length>0,w.net+" 驱动端");
        MaskWalk Trace(Landing end){
            var walk=drivers.Select(a=>new MaskWalk(graph,a,end,graph.Path(a,end))).OrderBy(v=>v.Path.Length).First();
            Check(walk.Path.Length>0&&walk.Path[0]==walk.Start.Tile&&walk.Path[^1]==end.Tile&&
                walk.Path.Zip(walk.Path.Skip(1)).All(p=>graph.Tiles[p.First].Joins(graph.Tiles[p.Second])),w.net+" 导电路径");
            return walk;
        }
        return new(w,graph,cell,pin,gates,holes,changes,gates.Select(Trace).ToArray(),count);
    }
    public static string FileId(string file){
        using var input=File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(input));
    }
}

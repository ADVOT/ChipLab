using System.Security.Cryptography;
using System.Text.Json;

namespace ChipLab.Silicon;

// The carrier has a separate coordinate system. The x-y origin is at the
// centre of the probe frame. Z=0 is the top face of the bonding fingers.
public sealed record CarrierStack(int Wire,int Ball,int StitchW,int StitchL,int Trace,int FingerW,
    int FingerL,int UpperPad,int Via,int Land,int Along,int Rows,int Spacing,int Carrier,int Attach,
    int Die,int LineHeight,int Cover,int Ceiling,int Ring);
public sealed record CarrierBranch(int Id,int[] Source,int[] Finger,int[][] Path,int[] Land,int Row,int Length)
{
    public PadSite Pad{get;internal set;}=null!;
    public bool Vertical=>Source[0]==Finger[0];
    public IEnumerable<(int X,int Y,int Z)> Curve(int[][] profile){
        int dx=Math.Sign(Finger[0]-Source[0]),dy=Math.Sign(Finger[1]-Source[1]);
        foreach(var point in profile)yield return(Source[0]+dx*point[0],Source[1]+dy*point[0],point[1]);
    }
}
public sealed class Carrier
{
    sealed record Model(int Schema,string Top,string Key,int Die,int Side,int Cavity,int Cap,
        CarrierStack Size,int[][] Loop,int WireLength,string Probe,string Gds,CarrierBranch[] Pins,string Carrier,string Index);
    sealed record Cert(int Schema,string Key,string Result,string Gds,string Probe,string Source,string Carrier,
        string Index,int Side,int WireLength,int Pads,int Branches,int Signals,int Checks,int Longest,
        bool PinLimitReview,int MinTopGap,int MinLandGap);
    public readonly ProbeFrame Frame;
    public readonly int Side,Cap,Cavity,WireLength,MinTopGap,MinLandGap;
    public readonly int[][] Profile;
    public readonly CarrierStack Size;
    public readonly bool PinLimitReview;
    public readonly string Hash,Index,Name;
    public readonly CarrierBranch[] Pins;

    public static Carrier Load(ProbeFrame frame,string silicon,string evidence){
        string stem=frame.Die.Key;
        var c=File.ReadAllBytes(Path.Combine(silicon,stem+".carrier.json"));
        var data=File.ReadAllBytes(Path.Combine(evidence,stem+".carrier.json"));
        return new Carrier(frame,c,data);
    }
    public Carrier(ProbeFrame frame,byte[] model,byte[] proof){
        static void Guard(bool test,string reason){
            if(!test)throw new InvalidDataException("载板几何不一致  ·  "+reason);
        }
        var options=new JsonSerializerOptions{PropertyNameCaseInsensitive=true};
        var cert=JsonSerializer.Deserialize<Cert>(proof,options)??throw new InvalidDataException("载板验证记录");
        Index=Convert.ToHexStringLower(SHA256.HashData(model));
        Guard(cert.Index==Index&&cert.Key==frame.Die.Key&&cert.Result=="PASS"&&cert.Schema==1&&
            cert.Probe==frame.Hash&&cert.Gds==frame.Die.Report.Gds&&cert.Source==frame.Index,"核对文件");
        var p=JsonSerializer.Deserialize<Model>(model,options)??throw new InvalidDataException("载板模型");
        Frame=frame;Size=p.Size;Hash=p.Carrier;Side=p.Side;Cap=p.Cap;Cavity=p.Cavity;WireLength=p.WireLength;
        Profile=p.Loop;Pins=p.Pins;Name=p.Top;PinLimitReview=cert.PinLimitReview;
        MinTopGap=cert.MinTopGap;MinLandGap=cert.MinLandGap;
        Guard(cert.Carrier==Hash&&p.Schema==1&&p.Key==cert.Key&&p.Probe==cert.Probe&&p.Index==cert.Source&&
            p.Gds==cert.Gds&&p.Die==frame.Side&&cert.Side==Side&&Side>Cap&&Cap>Cavity&&Cavity>frame.Side&&
            cert.WireLength==WireLength&&cert.Branches==Pins.Length&&cert.Pads==Pins.Length&&cert.Signals==frame.Pads.Count(t=>!t.Supply)&&
            Pins.Length==frame.Pads.Length&&cert.PinLimitReview==(Pins.Length>256)&&cert.Checks>=Pins.Length,"裸片和连接数");
        Guard(Size is {Wire:20000,Rows:4,Trace:24000,Via:80000,Land:280000}&&
            Profile.Length==33&&Profile[0] is [0,275000]&&Profile[^1] is [770000,0]&&
            Profile.All(t=>t is [>=0,>=0]&&t[1]<Size.Ceiling)&&Profile.Zip(Profile.Skip(1)).All(z=>z.First[0]<z.Second[0]),"键合轮廓");
        static int Length(int[][] points){
            double sum=0;
            for(int j=1;j<points.Length;j++){
                double x=points[j][0]-points[j-1][0],y=points[j][1]-points[j-1][1];
                sum+=Math.Sqrt(x*x+y*y);
            }
            return (int)Math.Round(sum);
        }
        Guard(WireLength==Length(Profile),"线长");
        var seen=new HashSet<(int X,int Y)>();
        for(int n=0;n<Pins.Length;n++){
            var t=Pins[n];var pad=frame.Pads[n];t.Pad=pad;
            Guard(t.Id==n+1&&pad.Id==t.Id&&t.Source.Length==2&&t.Finger.Length==2&&t.Land.Length==2&&t.Path.Length==4&&
                t.Path.All(x=>x.Length==2)&&t.Row>=0&&t.Row<Size.Rows&&seen.Add((t.Land[0],t.Land[1])),"触点编号");
            int cx=pad.Window.X+frame.DX-frame.Side/2,cy=pad.Window.Y+frame.DY-frame.Side/2;
            var offset=pad.Side switch{"N"=>(0,1),"S"=>(0,-1),"E"=>(1,0),"W"=>(-1,0),_=>throw new InvalidDataException("焊盘边")};
            Guard(t.Source[0]==cx&&t.Source[1]==cy&&t.Finger[0]==cx+offset.Item1*770000&&t.Finger[1]==cy+offset.Item2*770000&&
                t.Path[0].SequenceEqual(t.Finger)&&t.Path[^1].SequenceEqual(t.Land)&&t.Length==Length(t.Path)&&
                t.Path.All(point=>point.All(q=>Math.Abs(q)<Side/2)),"开口或引线 P"+t.Id);
        }
        Guard(cert.Longest==Pins.Max(x=>x.Length),"载板最长线");
    }
}

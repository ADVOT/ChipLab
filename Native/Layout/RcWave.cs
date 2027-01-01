using System.IO.Compression;
using System.Text.Json;
using System.Text;
namespace ChipLab.Silicon;

public sealed record RcTrial(string Tag,string Purpose,int Net,string Rc,string Pvt,bool Rise,string Drive,string Sink,
    int Count,double Moment,double Integral,double Mid,double Ramp,string Source);
public sealed record RcSamples(string Key,string Rc,string Audit,string Script,RcTrial[] Samples);
public sealed record RcWave(RcTrial Trial,double[] Fs,double[] Input,double[] Output)
{
    public static RcWave[] Load(RcAtlas atlas,string path){
        using var raw=File.OpenRead(path);
        using var f=new GZipStream(raw,CompressionMode.Decompress);
        using var r=new BinaryReader(f,Encoding.UTF8);
        if(!r.ReadBytes(8).SequenceEqual("CLRCW001"u8.ToArray()))throw new InvalidDataException("局部 RC 实验标记");
        int len=r.ReadInt32();
        if(len<=0||len>1_000_000)throw new InvalidDataException("实验索引长度");
        var report=JsonSerializer.Deserialize<RcSamples>(r.ReadBytes(len),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        if(report.Key!=atlas.Die.Key||report.Rc!=atlas.Hash||report.Samples.Length<18||
           report.Samples.Select(t=>t.Tag).Distinct().Count()!=report.Samples.Length)
            throw new InvalidDataException("局部瞬态与 RC 参数版本不符");
        var results=new List<RcWave>();
        foreach(var item in report.Samples){
            int v=Array.FindIndex(atlas.Header.Variants,x=>x.Rc==item.Rc);
            int p=Array.FindIndex(atlas.Header.Liberty,x=>x.Id==item.Pvt);
            int count=item.Count;
            if(count is <2000 or >100000||v<0||p<0)throw new InvalidDataException("实验数据不完整");
            var tree=atlas.Read(item.Net,v);
            int k=Array.FindIndex(tree.Nodes,t=>atlas.FullName(item.Net,t.Code)==item.Sink);
            if(k<=0||tree.Label(0)!=item.Drive||Math.Abs(tree.Solve(p,item.Rise).MomentFs[k]-item.Moment)>1e-6)
                throw new InvalidDataException("RC 电极数据不匹配");
            double[] t=new double[count],x=new double[count],y=new double[count];
            double area=0;
            for(int i=0;i<count;i++){
                t[i]=r.ReadDouble();x[i]=r.ReadDouble();y[i]=r.ReadDouble();
                if(!double.IsFinite(t[i]+x[i]+y[i])||i>0&&t[i]<=t[i-1])throw new InvalidDataException("RC 时间轴");
                if(i>0)area+=(t[i]-t[i-1])*.5*(x[i]+x[i-1]-y[i]-y[i-1]);
            }
            double Crossing(double[] a){
                int j=Array.FindIndex(a,z=>item.Rise?z>=.5:z<=.5);
                if(j<=0)throw new InvalidDataException("半高点");
                return t[j-1]+(.5-a[j-1])*(t[j]-t[j-1])/(a[j]-a[j-1]);
            }
            area*=item.Rise?1:-1;
            if(Math.Abs(area-item.Integral)>1e-5||Math.Abs(area-item.Moment)>.001*item.Moment
                ||Math.Abs(Crossing(y)-Crossing(x)-item.Mid)>1e-5)
                throw new InvalidDataException("RC 积分对照失败");
            results.Add(new(item,t,x,y));
        }
        if(f.ReadByte()!=-1)throw new InvalidDataException("RC 文件长度");
        return results.ToArray();
    }
}

using System.IO.Compression;
using System.Runtime.InteropServices;

namespace ChipLab.Silicon;

public readonly record struct ReachMoment(int Edge,int Vector,uint Pc,uint Ir,bool Valid,int Changes,bool Interrupt,bool Fault){
    public bool High=>(Edge&1)!=0;
    public int Cycle=>(Edge+1)/2;
}

// Indexed clock playback. The validated Q deltas accelerate seeks. At every
// displayed rise we sample all D pins afresh and check the delta before use.
public sealed class ReachTimeline
{
    public readonly ReachReview Review;
    public readonly ReachTrial Trial;
    public readonly Reached Target;
    public readonly Placement Cell;
    public readonly ClockDie Clock;
    public int TargetEdge=>Target.Cycle*2-(Target.High?1:0);
    public int End=>Trial.Cycles*2;
    const int Block=1024;
    readonly int[] deltas,offset;
    readonly byte[][] anchors;
    readonly bool system;
    readonly Dictionary<string,uint> bootInputs=[];
    public ReachTimeline(ReachReview review,int id){
        Review=review;Target=review.Data.Hits[id];var meta=review.Data.Meta;
        Trial=meta.Trials[Target.Trial];var d=review.Data.Cut.Die;
        Clock=new ClockDie(d);Cell=d.Chips[d.LocateDevice(id)];
        system=d.Key is "corex" or "pipex" or "mx1" or "mx5";
        using var file=File.OpenRead(review.PathBase+".gz");
        using var zip=new GZipStream(file,CompressionMode.Decompress);
        using var reader=new BinaryReader(zip);
        if(!reader.ReadBytes(8).AsSpan().SequenceEqual("CLREACH1"u8)||
            reader.ReadInt32()!=Clock.Image.Length||Clock.Image.Any(f=>reader.ReadInt32()!=f.Q)||
            !BitConverter.IsLittleEndian)throw new InvalidDataException("上电移位方向错误");
        for(int k=0;k<Target.Trial;k++){
            int skip=checked((meta.Trials[k].Cycles+meta.Counts[k].Changes+2)*4);
            Span<byte> tmp=new byte[8192];
            while(skip>0){
                int n=Math.Min(skip,tmp.Length);
                zip.ReadExactly(tmp[..n]);skip-=n;
            }
        }
        if(reader.ReadInt32()!=Target.Trial||reader.ReadInt32()!=Trial.Cycles)throw new InvalidDataException("程序编号不符");
        Clock.ColdLoad(Trial.Words,Trial.Ones);
        foreach(var e in Trial.Pins)bootInputs.TryAdd(e.Signal,Clock.Read(e.Signal));
        offset=new int[Trial.Cycles+1];
        deltas=new int[meta.Counts[Target.Trial].Changes];
        anchors=new byte[Trial.Cycles/Block+1][];
        var state=Clock.V;
        var flip=new bool[state.Length];foreach(var q in Clock.Storage)flip[q.Q]=true;
        byte[] Pack(){
            var packed=new byte[(Clock.Storage.Length+7)/8];
            int b=0;foreach(var q in Clock.Storage){packed[b>>3]|=(byte)(state[q.Q]<<(b&7));b++;}
            return packed;
        }
        anchors[0]=Pack();
        for(int k=0;k<Trial.Cycles;k++){
            int len=reader.ReadInt32();
            if(len<0||len>Clock.Storage.Length)throw new InvalidDataException("变化位数错误");
            var next=deltas.AsSpan(offset[k],len);
            zip.ReadExactly(MemoryMarshal.AsBytes(next));int last=-1;
            foreach(int n in next){
                if(n<=last||!flip[n])throw new InvalidDataException("存储位变化错误");
                state[n]^=1;last=n;
            }
            offset[k+1]=offset[k]+len;
            if((k+1)%Block==0)anchors[(k+1)/Block]=Pack();
        }
        if(offset[^1]!=deltas.Length)throw new InvalidDataException("存储位数目不符");
    }
    void Jump(int low){
        int anchor=low/Block;
        var bits=anchors[anchor];int b=0;
        foreach(var q in Clock.Storage){Clock.V[q.Q]=(byte)((bits[b>>3]>>(b&7))&1);b++;}
        for(int k=offset[anchor*Block];k<offset[low];k++)Clock.V[deltas[k]]^=1;
        foreach(var (name,value) in bootInputs)Clock.Drive(name,value);
        foreach(var e in Trial.Pins)if(e.Cycle<=low)Clock.Drive(e.Signal,e.Data);
        Clock.Phase(false);
    }
    public ReachMoment[] Window(int edge,int length=25){
        if((uint)edge>End||length<1)throw new ArgumentOutOfRangeException();
        length=Math.Min(length,End+1);
        int start=Math.Clamp(edge-length/2,0,End+1-length);
        int first=Math.Max(0,(start-1)/2);
        var result=new ReachMoment[length];Jump(first);
        for(int at=2*first;at<start+length;at++){
            int t=at/2,changes=0;
            if((at&1)!=0){
                var toggles=Clock.Sample();Array.Sort(toggles);
                if(!toggles.AsSpan().SequenceEqual(deltas.AsSpan(offset[t],offset[t+1]-offset[t])))
                    throw new InvalidDataException("复演时 D 采样与下一拍 Q 不一致");
                changes=toggles.Length;Clock.Toggle(toggles);Clock.Phase(true);
            }else if(at!=2*first){
                foreach(var e in Trial.Pins)if(e.Cycle==t)Clock.Drive(e.Signal,e.Data);
                Clock.Phase(false);
            }
            var (pc,ir,valid)=ReachFile.Ports(Clock);
            var row=new ReachMoment(at,Cell.Vector(Clock.V),pc,ir,valid,changes,
                system&&Clock.Read("interrupt")!=0,system&&Clock.Read("exception")!=0);
            if(at==TargetEdge&&(row.Vector!=Target.Vector||pc!=Target.Pc||ir!=Target.Ir||valid!=Target.Valid||
                Review.Data.Cut.Vector(Target.Device,Clock.V)!=Target.Vector))
                throw new InvalidDataException("时钟位置与器件取样不匹配");
            if(at>=start)result[at-start]=row;
        }
        return result;
    }
}

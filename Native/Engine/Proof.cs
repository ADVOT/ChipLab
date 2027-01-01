using System.Numerics;
using System.Text;
using System.IO.Compression;
using System.Security.Cryptography;

namespace ChipLab.Engine;

// Coverage of a channel changing state in an integrated clock trace is recorded
// separately from structural verification, and from isolated cell verification.
public sealed record ReferenceReport(string Topology,string SourceDigest,string TraceDigest,int Programs,int Clocks,int TerminalBuses,
    long KnownBits,long UnknownBits,long ErrorBits,int MismatchedPorts,int MismatchedClocks);
public sealed record ArchitectureReport(string Topology,int Programs,int Clocks,int CommitChecks,int RegisterChecks,int WordChecks,
    int RestoredRuns,int CacheAccesses,int DistinctAddresses,int SampleStart,int SampleEnd);

public sealed record AuditReport(string Mode,string Topology,int Switches,int Pmos,int Nmos,int Cells,int StorageBits,
    int BoundDevices,int ValidCellTables,int IsolatedOnAndOff,int Samples,int ObservedOnAndOff,int ObservedOnlyOn,
    int ObservedOnlyOff,int UnsafeOutputs,int MissingDevices);
public sealed class ChannelEvidence
{
    public uint[] Seen{get;}
    public int Samples{get;private set;}
    public string Fingerprint{get;private set;}="";
    public ChannelEvidence(Fabric f){Seen=new uint[f.Units.Length];}
    public void Observe(Fabric f){
        if(f.Units.Length!=Seen.Length)throw new ArgumentException("Different fabric");
        var units=f.Units;var v=f.Values;
        for(int i=0;i<units.Length;i++){
            ref readonly var c=ref units[i];int mask=Fabric.InputVector(c,v,false);
            Seen[i]|=(c.Kind==Kind.FlipFlop?257u:1u)<<mask;
        }
        Samples++;
    }
    public (ulong On,ulong Off) Observations(int cell,CellDesign d){
        uint bits=Seen[cell];ulong on=0,off=0;
        while(bits!=0){
            int k=BitOperations.TrailingZeroCount(bits);bits&=bits-1;
            ulong active=d.Vectors[k].On;on|=active;off|=d.AllMask&~active;
        }
        return (on,off);
    }
    public string Summary(Transistor t){
        var (a,b)=Observations(t.CellIndex,t.Cell.Design);ulong m=1UL<<t.Offset;
        return (a&m,b&m) switch{(0,0)=>"未采样",(0,_)=>"只观察到截止",(_,0)=>"只观察到导通",_=>"观察到导通和截止"};
    }
    public void Save(string path,Fabric f){
        Fingerprint=DeviceAudit.Digest(f);
        using var file=File.Create(path);
        using var packed=new GZipStream(file,CompressionLevel.SmallestSize);
        using var w=new BinaryWriter(packed);
        w.Write("ChipLab.CMOS.1");w.Write(Fingerprint);w.Write(Samples);w.Write(Seen.Length);
        foreach(var v in Seen)w.Write(v);
    }
    public static ChannelEvidence Load(string path,Fabric f){
        using var r=new BinaryReader(new GZipStream(File.OpenRead(path),CompressionMode.Decompress));
        var c=new ChannelEvidence(f);
        if(r.ReadString()!="ChipLab.CMOS.1")throw new InvalidDataException("Unsupported coverage version");
        c.Fingerprint=r.ReadString();
        if(c.Fingerprint!=DeviceAudit.Digest(f))throw new InvalidDataException("Topology has changed");
        c.Samples=r.ReadInt32();
        if(r.ReadInt32()!=c.Seen.Length)throw new InvalidDataException("Cell count mismatch");
        for(int i=0;i<c.Seen.Length;i++)c.Seen[i]=r.ReadUInt32();
        return c;
    }
}
public static class DeviceAudit
{
    public static string Digest(Fabric f){
        using var sha=SHA256.Create();
        using(var stream=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write))
        using(var w=new BinaryWriter(new BufferedStream(stream,1<<16))){
            w.Write(f.Source.Cpu?.File.Sha256??"");w.Write(f.Cache.File.Sha256);
            foreach(var d in Cells.All){
                w.Write((byte)d.Kind);w.Write(d.Truth);w.Write(d.Output);w.Write(d.Count);
                foreach(var t in d.Devices){w.Write(t.P);w.Write(t.Source);w.Write(t.Drain);w.Write(t.Gate);w.Write(t.Body);w.Write(t.Group);}
            }
            foreach(var cell in f.Units){
                w.Write(cell.FirstMos);w.Write((byte)cell.Kind);w.Write(cell.Owner);w.Write(cell.Lane);
                w.Write(cell.A);w.Write(cell.B);w.Write(cell.C);w.Write(cell.Clock);w.Write(cell.Y);
            }
            foreach(var t in f.Design.Ties){w.Write(t.Bit);if(t.Bit!=f.Source.Linked)w.Write(t.Value);}
        }
        return Convert.ToHexString(sha.Hash!);
    }
    static void Check(bool ok,string label){if(!ok)throw new InvalidDataException(label);}
    static void AuditDesign(CellDesign d){
        d.Audit();
        foreach(var g in d.Groups){
            int n=g.Inputs.Length;
            Check(g.End-g.First==2*n&&n>=1&&n<=3,"Gate size");
            // Independently reconstruct a P parallel network and N serial stack
            // and check the port numbering of each interconnect.
            for(int k=0;k<n;k++){
                var p=d.Devices[g.First+k];var t=d.Devices[g.First+n+k];
                Check(p==new Fet(true,g.Inputs[k],1,g.Output,1,g.Id),"PMOS placement");
                Check(t==new Fet(false,g.Inputs[k],k==n-1?0:g.Internal[k],k==0?g.Output:g.Internal[k-1],0,g.Id),"NMOS placement");
            }
            // Every single stuck-open / stuck-conducting channel has a local
            // witness: force each NAND gate's own inputs, irrespective of the
            // reachable values of external bus pins on the full computer.
            for(int j=g.First;j<g.End;j++){
                var device=d.Devices[j];
                int offset=(j-g.First)%n;
                int highInputs=(1<<n)-1,selectedP=highInputs&~(1<<offset);
                int Rail(int inputs,bool? forced){
                    ulong connected=1UL<<g.Output;
                    for(int it=0;it<=n;it++){
                        for(int i=g.First;i<g.End;i++){
                            var t=d.Devices[i];
                            bool gate=(inputs&(1<<((i-g.First)%n)))!=0;
                            if(!(i==j&&forced.HasValue?forced.Value:gate!=t.P))continue;
                            ulong terminals=(1UL<<t.Source)|(1UL<<t.Drain);
                            if((connected&terminals)!=0)connected|=terminals;
                        }
                    }
                    return (int)(connected&3);
                }
                int on=device.P?selectedP:highInputs,off=device.P?highInputs:selectedP;
                Check(Rail(on,null)==(device.P?2:1)&&Rail(off,null)==(device.P?1:2),"Cell test rail");
                Check(Rail(on,false)==0&&Rail(off,true)==3,"Undetectable local channel defect");
            }
        }
    }
    public static AuditReport CheckAll(Fabric f,ChannelEvidence evidence){
        foreach(var d in Cells.All)AuditDesign(d);
        int number=1,pmos=0,nmos=0,bind=0,iso=0,toggle=0,onlyOn=0,onlyOff=0;
        ulong[] isolated=Cells.All.Select(d=>d.Vectors.Aggregate(0UL,(a,s)=>a|s.On)&d.Vectors.Aggregate(0UL,(a,s)=>a|(~s.On&d.AllMask))).ToArray();
        // Translate the local topology into globally unique instance terminals.
        // 0/1 are the power rails. Positive IDs are board signals; internal
        // nets use a separate, non-aliasing range per cell.
        for(int i=0;i<f.Units.Length;i++){
            var c=f.Units[i];var d=c.Design;
            if(c.FirstMos!=number||f.Drivers[c.Y]!=i||c.Y<2||c.Owner<0||c.Owner>=f.Source.Parts.Count)
                throw new InvalidDataException("Invalid cell "+i);
            var owner=f.Owner(i);
            if(i<owner.First||i>=owner.End)throw new InvalidDataException("Invalid owner for cell "+i);
            int Node(int p)=>p switch{
                0=>0,1=>1,2=>c.A,3=>c.B,4=>c.C,5=>c.Clock,
                _ when p==d.Output=>c.Y,
                _=>f.Values.Length+64*i+p
            };
            for(int k=0;k<d.InputCount;k++){
                int input=c.Input(k);
                if(input<0||input>=f.Drivers.Length||f.Drivers[input]==-3)throw new InvalidDataException("Unbound gate input");
            }
            if(c.Kind==Kind.FlipFlop&&c.Clock!=f.Source.Clk)throw new InvalidDataException("Clock fanout");
            var live=f.CellState(i);var observations=evidence.Observations(i,d);
            for(int j=0;j<d.Count;j++,number++){
                var t=d.Devices[j];
                int gate=Node(t.Gate),source=Node(t.Source),drain=Node(t.Drain),body=Node(t.Body);
                if(body!=(t.P?1:0)||source==drain||gate<0||gate==drain||drain<2||source<0||number!=c.FirstMos+j)
                    throw new InvalidDataException($"M{number} terminal binding");
                if(t.Gate is >=2 and <=5&&live.IsHigh(t.Gate)!=(f.Values[gate]!=0))
                    throw new InvalidDataException($"M{number} external gate value");
                if(live.Conducts(j)!=(live.IsHigh(t.Gate)!=t.P)||!live.IsKnown(t.Gate))throw new InvalidDataException($"M{number} conducting state");
                if(t.P)pmos++;else nmos++;
                bind++;
                ulong bit=1UL<<j;
                if((isolated[(int)c.Kind]&bit)!=0)iso++;
                bool on=(observations.On&bit)!=0,off=(observations.Off&bit)!=0;
                if(on&&off)toggle++;else if(on)onlyOn++;else if(off)onlyOff++;
            }
        }
        Check(number==f.Design.MosCount+1&&number-1==bind&&iso==bind,"Transistor coverage");
        Check(toggle+onlyOn+onlyOff==bind,"Missing circuit samples");
        return new(f.Source.Mode.ToString(),Digest(f),number-1,pmos,nmos,f.Units.Length,f.Storage.Length,
            bind,Cells.All.Length,iso,evidence.Samples,toggle,onlyOn,onlyOff,0,number-1-bind);
    }
}

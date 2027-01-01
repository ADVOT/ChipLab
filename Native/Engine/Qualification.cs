using System.Numerics;
using System.Runtime.CompilerServices;
namespace ChipLab.Engine;

public sealed record QualificationReport(string Topology,int CpuIncludingDm,int MemoryBridge,int CacheLogic,int CacheRam,
    int Mapped,int QualifiedBothStates,long DeviceConditions,int TestedStuckOpen,int TestedStuckClosed,
    int InternalNetworkChecks,int InvalidOutputs,int UnmappedTerminals,int DistinctCells,int BranchInstances);
public sealed record DefectWitness(string Inputs,string Healthy,string Open,string Closed,string Expected);
public sealed record ChannelTest(int Number,uint OnVectors,uint OffVectors,int Conditions,DefectWitness Open,DefectWitness Closed);

// A second, independent switch-level checker. Boolean functions do not power
// this solver: every channel is a bidirectional edge. One uint holds all test
// lanes, NOT the parallel bits of the user's simulated datapath.
public static class Qualification
{
    sealed class Expected
    {
        public readonly uint[] Level,Known,On;
        public readonly uint Full,Truth;
        public Expected(CellDesign d){
            Full=d.Vectors.Length==32?uint.MaxValue:(1u<<d.Vectors.Length)-1;
            Level=new uint[d.Names.Length];Known=new uint[Level.Length];On=new uint[d.Devices.Length];
            for(int test=0;test<d.Vectors.Length;test++){
                var state=d.Vectors[test];uint flag=1u<<test;
                for(int node=0;node<Level.Length;node++){
                    if(state.IsKnown(node))Known[node]|=flag;
                    if(state.IsHigh(node))Level[node]|=flag;
                }
                for(int j=0;j<On.Length;j++)if(state.Conducts(j))On[j]|=flag;
                bool A=(test&1)!=0,B=(test&2)!=0,C=(test&4)!=0,rise=(test&8)!=0,was=(test&16)!=0;
                bool target=d.Kind switch{
                    Kind.Buffer=>A,Kind.Invert=>!A,Kind.Nand=>!(A&&B),Kind.Nor=>!(A||B),
                    Kind.And=>A&&B,Kind.Or=>A||B,Kind.Xor=>A!=B,Kind.Mux=>C?B:A,
                    Kind.FlipFlop=>!C&&(rise&&B?A:was),_=>throw new InvalidDataException()
                };
                if(target)Truth|=flag;
            }
            if(d.Truth!=Truth||Level[d.Output]!=Truth)throw new InvalidDataException(d.Kind+" truth signature");
            for(int pin=0;pin<d.InputCount;pin++){
                uint expect=0;
                for(int k=0;k<d.Vectors.Length;k++)if((k&(1<<pin))!=0)expect|=1u<<k;
                if(Level[2+pin]!=expect||Known[2+pin]!=Full)throw new InvalidDataException(d.Kind+" external pin");
            }
        }
    }
    static readonly Expected[] expected=Cells.All.Select(x=>new Expected(x)).ToArray();

    // Up to three gate inputs. The first 2^n lanes represent every unforced
    // combination. Two more lanes per device perform single stuck-open and
    // single stuck-conducting tests, with explicitly forced local gate inputs.
    sealed class Stimulus
    {
        public readonly uint[] Gates,ForceOpen,ForceClosed;
        public readonly int[] OpenVector,ClosedVector;
        public readonly uint All,HighAtY,LowAtY;
        public readonly int Normal;
        public Stimulus(int n){
            Normal=1<<n;
            int lanes=Normal+n*4;
            All=(1u<<lanes)-1;
            Gates=new uint[n];ForceOpen=new uint[2*n];ForceClosed=new uint[2*n];
            OpenVector=new int[2*n];ClosedVector=new int[2*n];
            void Put(int lane,int val){
                for(int j=0;j<n;j++)if((val&(1<<j))!=0)Gates[j]|=1u<<lane;
            }
            for(int k=0;k<Normal;k++)Put(k,k);
            HighAtY=(1u<<(Normal-1))-1;
            LowAtY=1u<<(Normal-1);
            for(int j=0;j<2*n;j++){
                int a=Normal+2*j,b=a+1;
                int allHigh=Normal-1,except=allHigh&~(1<<(j%n));
                OpenVector[j]=j<n?except:allHigh;
                ClosedVector[j]=j<n?allHigh:except;
                Put(a,OpenVector[j]);Put(b,ClosedVector[j]);
                ForceOpen[j]=1u<<a;ForceClosed[j]=1u<<b;
                // Open must have no path. A short must reach BOTH rails.
                HighAtY|=1u<<b;LowAtY|=1u<<b;
            }
        }
    }
    static readonly Stimulus[] patterns=[new(1),new(2),new(3)];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Join(Span<uint> charge,int src,int dest,uint mask){
        uint a=charge[src],b=charge[dest];
        charge[src]=a|(b&mask);charge[dest]=b|(a&mask);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void Propagate(Span<uint> up,Span<uint> down,in Fet sw,uint mask){
        Join(up,sw.Source,sw.Drain,mask);Join(down,sw.Source,sw.Drain,mask);
    }
    static void Bind(in Cell c,int idx,int pins,in Fet sw,int number){
        // Validate actual global endpoint identities with disjoint coordinates
        // for internal diffusion nodes, even under repeated/hierarchical cells.
        int Resolve(int p,in Cell current)=>p switch{
            0 or 1=>p,2=>current.A,3=>current.B,4=>current.C,5=>current.Clock,
            _ when p==current.Design.Output=>current.Y,
            _=>pins+(idx<<6)+p
        };
        int g=Resolve(sw.Gate,c),s=Resolve(sw.Source,c),d=Resolve(sw.Drain,c),b=Resolve(sw.Body,c);
        if(g<0||s<0||d<2||s==d||g==d||b!=(sw.P?1:0))
            throw new InvalidDataException("M"+number+" global endpoint");
    }
    // Solve ALL channels of a concrete cell at once. The expected table offers
    // candidate gate voltages only. Rail reachability is recomputed without the
    // production gate-group solver, ignoring stored source/drain levels.
    static void VerifyInstance(Fabric f,int index,Expected exp){
        ref readonly var c=ref f.Units[index];
        var d=c.Design;var transistors=d.Devices;
        Span<uint> up=stackalloc uint[64],down=stackalloc uint[64],channels=stackalloc uint[64];
        up.Clear();down.Clear();up[1]=exp.Full;down[0]=exp.Full;
        for(int j=0;j<transistors.Length;j++){
            ref readonly var sw=ref transistors[j];int id=c.FirstMos+j;
            Bind(c,index,f.Values.Length,sw,id);
            uint on=exp.Level[sw.Gate]^(sw.P?exp.Full:0);
            if(on==0||on==exp.Full||on!=exp.On[j]||exp.Known[sw.Gate]!=exp.Full)
                throw new InvalidDataException($"M{id} isolated state coverage");
            channels[j]=on;
        }
        // Bidirectional closure. Every real diffusion path is within one
        // complementary gate and at most three devices (checked again below).
        for(int pass=0;pass<3;pass++){
            for(int j=transistors.Length-1;j>=0;j--)Propagate(up,down,transistors[j],channels[j]);
        }
        for(int node=CellDesign.Q;node<d.Names.Length;node++){
            if(node==CellDesign.Q&&d.Kind!=Kind.FlipFlop)continue;
            if((up[node]&down[node])!=0||up[node]!=exp.Level[node]||(up[node]|down[node])!=exp.Known[node])
                throw new InvalidDataException($"U{index+1} {d.Names[node]} rail solution disagrees");
        }
        if(up[d.Output]!=exp.Truth||(up[d.Output]|down[d.Output])!=exp.Full)throw new InvalidDataException("unresolved output");
        foreach(var g in d.Groups)RunFaults(d,g,c.FirstMos);
    }
    static (uint High,uint Low) RunFaults(CellDesign d,GateGroup g,int first){
        int n=g.Inputs.Length;
        if(n<1||n>3||g.End-g.First!=n*2)throw new InvalidDataException("Unsupported pull network");
        var stim=patterns[n-1];
        Span<uint> up=stackalloc uint[64],down=stackalloc uint[64],closed=stackalloc uint[6];
        up.Clear();down.Clear();up[1]=stim.All;down[0]=stim.All;
        for(int k=0;k<n*2;k++){
            var sw=d.Devices[g.First+k];
            int gate=Array.IndexOf(g.Inputs,sw.Gate);
            if(gate<0)throw new InvalidDataException("Gate not driven by branch input");
            uint conducting=stim.Gates[gate]^(sw.P?stim.All:0);
            closed[k]=(conducting&~stim.ForceOpen[k])|stim.ForceClosed[k];
        }
        for(int pass=0;pass<n;pass++){
            for(int k=0;k<n*2;k++)Propagate(up,down,d.Devices[g.First+k],closed[k]);
        }
        if(up[g.Output]!=stim.HighAtY||down[g.Output]!=stim.LowAtY)
            throw new InvalidDataException($"M{first+g.First} fault sensitization failed");
        return(up[g.Output],down[g.Output]);
    }
    public static ChannelTest Inspect(Fabric f,int number){
        int idx=f.CellFor(number);var c=f.Units[idx];var d=c.Design;
        int offset=number-c.FirstMos;
        var expectedState=expected[(int)d.Kind];VerifyInstance(f,idx,expectedState);
        var device=d.Devices[offset];var group=d.Groups[device.Group];
        var (hi,lo)=RunFaults(d,group,c.FirstMos);
        int n=group.Inputs.Length;var stim=patterns[n-1];
        int ordinal=offset-group.First;
        string Result(int lane)=>(((hi>>lane)&1),((lo>>lane)&1)) switch{
            (0,0)=>"悬空",(1,1)=>"两轨相通",(1,0)=>"1",_=>"0"
        };
        DefectWitness Info(int test){
            var text=string.Join("   ",group.Inputs.Select((input,k)=>d.Names[input]+"="+(test>>k&1)));
            int lane=stim.Normal+2*ordinal;
            return new(text,Result(test),test==stim.OpenVector[ordinal]?Result(lane):Result(test),test==stim.ClosedVector[ordinal]?Result(lane+1):Result(test),d.Names[group.Output]);
        }
        return new(number,expectedState.On[offset],expectedState.Full^expectedState.On[offset],d.Vectors.Length,Info(stim.OpenVector[ordinal]),Info(stim.ClosedVector[ordinal]));
    }
    public static QualificationReport All(Fabric f){
        int verified=0,branches=0,internalNodes=0;
        long conditions=0;
        for(int i=0;i<f.Units.Length;i++){
            ref readonly var cell=ref f.Units[i];
            var d=cell.Design;
            if(cell.FirstMos!=verified+1||f.Owner(i).Id!=cell.Owner||f.Drivers[cell.Y]!=i)
                throw new InvalidDataException("Device numbering or owner mismatch");
            VerifyInstance(f,i,expected[(int)d.Kind]);
            verified+=d.Count;branches+=d.Groups.Length;
            conditions+=(long)d.Count*d.Vectors.Length;
            internalNodes+=d.Names.Length-(d.Kind==Kind.FlipFlop?6:7);
        }
        int cpu=f.Source.Cpu!=null?f.CountMos(f.Cpu):0;
        if(f.SystemBus!=null)cpu+=f.SystemBus.Modules.Sum(p=>f.CountMos(p));
        int adapter=f.Source.Adapter!=null?f.CountMos(f.Source.Adapter):0;
        int ram=f.CountMos(f.Cache.Child("RAM")),cache=f.CountMos(f.Cache)-ram;
        if(cpu+adapter+cache+ram!=verified||verified!=f.Design.MosCount)throw new InvalidDataException("Incomplete MOS accounting");
        return new(DeviceAudit.Digest(f),cpu,adapter,cache,ram,verified,verified,conditions,verified,verified,internalNodes,0,0,f.Units.Length,branches);
    }
}

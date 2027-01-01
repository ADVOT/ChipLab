namespace ChipLab.Silicon;

// A witness is a connected chain of differences between consecutive stable
// samples. It does not assert arrival times, sensitization of a unique path,
// or an analog waveform. Parent points backwards, across a Q only at an edge.
public enum FaultLinkKind { Origin,Gate,Joint,Sample,Reset,Hold }
public readonly record struct FaultTraceStep(int Parent,int Cycle,int Cell,int Net,int EngineWire,
    byte Normal,byte Trial,FaultLinkKind Kind);

public sealed partial class FaultNetwork
{
    const int TraceBudget=262144;
    readonly List<FaultTraceStep> trace=[];
    readonly int[] nodeAt;
    readonly record struct CaptureLink(int Parent,FaultLinkKind Kind);
    readonly CaptureLink[] edgeInput;
    bool traceLimited;
    void Remember(int n,int parent,FaultLinkKind kind,byte[] a,byte[] b){
        if(a[n]==b[n]||parent<0&&kind!=FaultLinkKind.Origin)return;
        if(trace.Count>=TraceBudget){traceLimited=true;return;}
        int net=n>=offset?n-offset:-1;
        int cell=net>=0?die.Driver[net]:-1;
        if(kind==FaultLinkKind.Origin&&cell!=fault.Cell)throw new InvalidDataException("故障源和实例不一致");
        if(kind!=FaultLinkKind.Origin&&cell<0&&(net>=0||state.F.Drivers[n]<0)){
            nodeAt[n]=parent;return;
        }
        nodeAt[n]=trace.Count;
        trace.Add(new(parent,machine.Cycle,cell,net,net<0?n:state.WireOf[net],a[n],b[n],kind));
    }
    // Restore a single changed input. If no single restoration changes Y,
    // mark a joint dependency rather than claiming a decisive input. Aliases
    // that feed two pins of the gate must be restored together.
    int ChangedInput(in Gate g,byte[] a,byte[] b,byte[] table,out bool joint){
        int via=-1;int entry=SwitchTable.Code(b[g.A],b[g.B],b[g.C],b[g.D]);
        foreach(int n in (ReadOnlySpan<int>)[g.A,g.B,g.C,g.D]){
            int j=nodeAt[n];if(j<0||a[n]==b[n])continue;
            if(via<0)via=j;
            int weight=(n==g.A?1:0)+(n==g.B?3:0)+(n==g.C?9:0)+(n==g.D?27:0);
            if(table[entry+(a[n]-b[n])*weight]!=table[entry]){joint=false;return j;}
        }
        joint=true;return via;
    }
    void TraceDifferences(byte[] a,byte[] b,bool injecting){
        Array.Fill(nodeAt,-1);
        int i=0;
        foreach(ref readonly var q in flops.AsSpan()){
            var link=edgeInput[i++];
            if(a[q.Out]==b[q.Out])continue;
            if((injecting||machine.Cycle==first+1)&&q.Cell==fault.Cell&&link.Parent<0)
                Remember(q.Out,-1,FaultLinkKind.Origin,a,b);
            else Remember(q.Out,link.Parent,link.Kind,a,b);
        }
        foreach(ref readonly var g in periphery.AsSpan()){
            var link=edgeInput[i++];
            if(a[g.Out]!=b[g.Out])Remember(g.Out,link.Parent,link.Kind,a,b);
        }
        foreach(ref readonly var g in logic.AsSpan()){
            int n=g.Out;if(a[n]==b[n])continue;
            if(injecting&&g.Patch>=0&&g.Truth[SwitchTable.Code(b[g.A],b[g.B],b[g.C],b[g.D])]!=b[n]){
                Remember(n,-1,FaultLinkKind.Origin,a,b);continue;
            }
            // Top-level adapter copies do not introduce a new physical gate.
            if((n>=offset&&die.Driver[n-offset]<0||n<offset&&g.A>=offset)&&b[g.A]==b[n]&&a[g.A]==a[n]){
                nodeAt[n]=nodeAt[g.A];continue;
            }
            int parent=ChangedInput(g,a,b,g.Truth,out bool joint);
            Remember(n,parent,joint?FaultLinkKind.Joint:FaultLinkKind.Gate,a,b);
        }
        i=0;
        foreach(ref readonly var q in flops.AsSpan()){
            int r=nodeAt[q.Reset],d=nodeAt[q.Data];
            edgeInput[i++]=r>=0?new(r,FaultLinkKind.Reset):new(d,FaultLinkKind.Sample);
        }
        foreach(ref readonly var g in periphery.AsSpan()){
            int parent=ChangedInput(g,a,b,g.Truth,out _);
            edgeInput[i++]=new(parent,nodeAt[g.Out]==parent?FaultLinkKind.Hold:FaultLinkKind.Sample);
        }
    }
}

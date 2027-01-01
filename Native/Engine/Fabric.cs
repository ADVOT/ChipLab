using System.Numerics;
using System.Runtime.CompilerServices;

namespace ChipLab.Engine;

public readonly record struct Change(int Wire,byte Before,byte After);
public sealed record Edge(Change[] Changes);
public readonly record struct Transistor(int Number,int CellIndex,int Offset,Cell Cell,Part Owner,Fet Device,SwitchState State)
{
    public bool IsOn=>State.Conducts(Offset);
    public string Type=>Device.P?"PMOS":"NMOS";
    public string Pin(int node)=>Cell.Design.Names[node];
    public string Net(int node)=>node switch {
        CellDesign.Ground=>"GND",CellDesign.Vdd=>"VDD",
        CellDesign.A=>"N"+Cell.A,CellDesign.B=>"N"+Cell.B,CellDesign.C=>"N"+Cell.C,CellDesign.Clock=>"N"+Cell.Clock,
        _ when node==Cell.Design.Output=>"N"+Cell.Y,
        _=>"U"+(CellIndex+1)+"."+Cell.Design.Names[node]
    };
}
// Immutable topology + live digital signal vector. The compiled table contains
// results of channel reachability, not hand-written ALU/instruction semantics.
public sealed class Fabric
{
    public Synthesis Design {get;}
    public Netlist Source=>Design.Source;
    public SystemSignals? SystemBus=>Design.SystemBus;
    public uint Sys(string key)=>Word(SystemBus![key]);
    public Block Cpu=>Source.Cpu??throw new InvalidOperationException("No CPU on the isolated Cache bench.");
    public Block Cache=>Source.Cache!;
    public Cell[] Units {get;}
    public int[] Drivers {get;}
    public int[] EvaluationOrder {get;}
    public int[] Storage {get;}
    public byte[] Values{get;}
    public byte[] Preview {get;}
    public byte[] PreviousLevels{get;}
    public bool High=>Values[Source.Clk]!=0;
    public int ClockCount{get;private set;}
    public MemoryArray? Rom{get;}
    public MemoryArray? Dm{get;}
    public MemoryArray[] MainRam{get;}
    readonly uint[] tables=Cells.All.Select(t=>t.Truth).ToArray();
    readonly List<Change> changes=new(256);
    // An observation may run forward on its own levels and delta history.
    // The completed topology is shared, all writable electrical state is private.
    internal Fabric(Fabric other){
        Design=other.Design;Units=other.Units;Drivers=other.Drivers;Storage=other.Storage;
        EvaluationOrder=other.EvaluationOrder;Rom=other.Rom;Dm=other.Dm;MainRam=other.MainRam;
        Values=(byte[])other.Values.Clone();PreviousLevels=(byte[])other.PreviousLevels.Clone();
        Preview=(byte[])other.Preview.Clone();ClockCount=other.ClockCount;
        Falling=other.Falling;Revision=other.Revision;
    }
    public Fabric(Synthesis design)
    {
        Design=design;Units=design.Cells.ToArray();
        Values=new byte[design.LevelCount];Preview=new byte[Values.Length];PreviousLevels=new byte[Values.Length];
        Drivers=new int[Values.Length];Array.Fill(Drivers,-3);
        void Driver(int bit,int id){
            if(Drivers[bit]!=-3)throw new InvalidDataException($"N{bit} has drivers {Drivers[bit]} and {id}");
            Drivers[bit]=id;
        }
        foreach(var t in design.Ties){Driver(t.Bit,-2);Values[t.Bit]=(byte)t.Value;}
        Driver(Source.Clk,-1);Driver(Source.Rst,-1);
        if(SystemBus!=null)foreach(var input in SystemBus.Inputs.Values)foreach(int bit in input)Driver(bit,-1);
        if(Source.Cpu==null){
            foreach(var label in new[]{"MemRead","MemWrite","MemAddr","MemData"})
                foreach(var bit in Cache.Pin(label))Driver(bit,-1);
        }
        Rom=design.Arrays.SingleOrDefault(m=>m.ReadOnly);
        Dm=design.Arrays.SingleOrDefault(m=>m.Part.Parent.Name=="DM");
        MainRam=design.Arrays.Where(m=>m.Part.Parent.Name=="RAM").OrderByDescending(m=>m.Part.Symbol.Pos[1]).ToArray();
        if(Rom!=null)foreach(var word in Rom.Rows)foreach(int bit in word)Driver(bit,-1);
        var regs=new List<int>();
        for(int i=0;i<Units.Length;i++){
            var c=Units[i];Driver(c.Y,i);
            if(c.Kind==Kind.FlipFlop){
                if(c.Clock!=Source.Clk)throw new InvalidDataException("Unbound clock at "+Owner(i));
                regs.Add(i);
            }
        }
        Storage=regs.ToArray();
        var visit=new byte[Units.Length];var order=new List<int>(Units.Length-regs.Count);
        void Sort(int i){
            if(visit[i]==2)return;
            var s=Units[i];
            if(visit[i]==1)throw new InvalidDataException($"Combinational cycle at U{i+1} in {Owner(i)}");
            visit[i]=1;
            for(int j=0;j<s.Design.InputCount;j++){
                int v=s.Input(j),a=Drivers[v];
                if(a==-3)throw new InvalidDataException("Undriven input N"+v+" at "+Owner(i));
                if(s.Kind!=Kind.FlipFlop&&a>=0&&Units[a].Kind!=Kind.FlipFlop)Sort(a);
            }
            visit[i]=2;
            if(s.Kind!=Kind.FlipFlop)order.Add(i);
        }
        for(int i=0;i<Units.Length;i++)Sort(i);
        EvaluationOrder=order.ToArray();
        Reset();
    }
    public Part Owner(int i)=>Source.Parts[Units[i].Owner];
    public static uint Read(int[] bus,byte[] levels){
        uint word=0;
        for(int j=bus.Length-1;j>=0;j--)word=(word<<1)|levels[bus[j]];
        return word;
    }
    public uint Word(int[] bus)=>Read(bus,Values);
    public uint Pin(string name)=>Word(Cpu.Pin(name));
    public uint Bus(string name)=>Word(Cpu.Bus(name));
    public uint CachePin(string name)=>Word(Cache.Pin(name));
    public uint CacheBus(string name)=>Word(Cache.Bus(name));
    public uint Gpr(int i)=>Word(Cpu.Child("GRF-32").Bus("R"+i.ToString("00")));
    public uint Pc=>Bus("PC");
    // The Logisim PC wraps storage in XOR gates for the reset vector.
    // Preview[] only contains FF outputs. Re-evaluate its short output cone
    // against the pending Q levels without touching the live vector.
    internal uint PreviewPc(){
        int Level(int wire){
            int k=Drivers[wire];
            if(k<0)return Values[wire];
            ref readonly var c=ref Units[k];
            if(c.Kind==Kind.FlipFlop)return Preview[wire];
            int index=Level(c.A)|(Level(c.B)<<1)|(Level(c.C)<<2);
            return (int)(tables[(int)c.Kind]>>index)&1;
        }
        var bus=Cpu.Bus("PC");uint value=0;
        for(int j=bus.Length-1;j>=0;j--)value=(value<<1)|(uint)Level(bus[j]);
        return value;
    }
    public uint Instruction=>Pin("Instr");
    public static void Assign(int[] bus,uint word,byte[] levels){
        if(bus.Length<32&&word>=(1u<<bus.Length))throw new ArgumentOutOfRangeException(nameof(word));
        for(int j=0;j<bus.Length;j++)levels[bus[j]]=(byte)(word>>j&1u);
    }
    public void Program(ReadOnlySpan<uint> words){
        if(Rom is null||words.Length>Rom.Rows.Length)throw new ArgumentException("程序超出了指令存储器容量。");
        for(int n=0;n<Rom.Rows.Length;n++)Assign(Rom.Rows[n],n<words.Length?words[n]:0,Values);
        Reset();
    }
    public void SetCacheRequest(uint address,bool read,bool write,uint data=0){
        if(Source.Cpu!=null||read&&write)throw new InvalidOperationException("Cache test bench inputs are exclusive.");
        Assign(Cache.Pin("MemAddr"),address,Values);Assign(Cache.Pin("MemRead"),read?1u:0,Values);
        Assign(Cache.Pin("MemWrite"),write?1u:0,Values);Assign(Cache.Pin("MemData"),data,Values);
        Settle();
    }
    public void Reset(){
        if(Source.Cpu==null)foreach(string name in new[]{"MemRead","MemWrite","MemAddr","MemData"})Assign(Cache.Pin(name),0,Values);
        Falling=false;Values[Source.Clk]=0;Values[Source.Rst]=1;Settle();
        foreach(int k in Storage){var c=Units[k];Values[c.Y]=(byte)c.Design.OutputMask(InputVector(c,Values,false));}
        Values[Source.Rst]=0;Settle();ClockCount=0;Values.CopyTo(PreviousLevels,0);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int InputVector(in Cell s,byte[] v,bool high)
    {
        int mask=v[s.A]|v[s.B]<<1|v[s.C]<<2;
        if(s.Kind==Kind.FlipFlop)mask|=(high?8:0)|v[s.Y]<<4;
        return mask;
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Settle(){
        Compute(Values,Preview);Revision++;
    }
    // Explicitly recreate the preceding settled electrical vector for reverse
    // stepping. Store edge deltas in the history, never a full RAM per clock.
    public void RestorePrior(Edge? edge,Request? request,ExternalPins? stimulus=null){
        Values.CopyTo(PreviousLevels,0);PreviousLevels[Source.Clk]=0;
        if(edge!=null)foreach(var delta in edge.Changes)PreviousLevels[delta.Wire]=delta.Before;
        if(Source.Cpu==null&&request is not null){
            Assign(Cache.Pin("MemAddr"),request.Address,PreviousLevels);
            Assign(Cache.Pin("MemRead"),request.Reading?1u:0,PreviousLevels);
            Assign(Cache.Pin("MemWrite"),request.Writing?1u:0,PreviousLevels);
            Assign(Cache.Pin("MemData"),request.Data,PreviousLevels);
        }
        if(stimulus is ExternalPins pins)pins.Apply(SystemBus!,PreviousLevels);
        if(edge!=null)Compute(PreviousLevels,null);
    }
    public long Revision{get;private set;}
    // Whole ticks compare successive low phases. An explicit falling edge
    // instead compares against this cycle's high phase, including the CTS.
    public bool Falling{get;private set;}
    public void Fall(){
        if(!High)throw new InvalidOperationException("Clock is already low.");
        ClockLevel(false);Falling=true;
    }
    public void ClockLevel(bool high){
        if(Falling){Falling=false;Revision++;}
        byte v=high?(byte)1:(byte)0;
        if(Values[Source.Clk]!=v){Values[Source.Clk]=v;Revision++;}
    }
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void Compute(byte[] v,byte[]? next){
        var units=Units;var lut=tables;
        foreach(int i in EvaluationOrder){
            ref readonly var c=ref units[i];
            int sel=v[c.A]|v[c.B]<<1|v[c.C]<<2;
            v[c.Y]=(byte)(lut[(int)c.Kind]>>sel&1);
        }
        if(next is null)return;
        uint ff=lut[(int)Kind.FlipFlop];
        foreach(int index in Storage){
            ref readonly var c=ref units[index];
            next[c.Y]=(byte)(ff>>InputVector(c,v,true)&1);
        }
    }
    // No Q update is published before every D input has been sampled.
    public Edge Rising()=>Rising(null);
    internal Edge Rising(byte[]? physical){
        var sampled=physical??Preview;
        ClockLevel(false);Values.CopyTo(PreviousLevels,0);changes.Clear();
        foreach(int n in Storage){
            int y=Units[n].Y;
            if(sampled[y]==Values[y])continue;
            changes.Add(new(y,Values[y],sampled[y]));Values[y]=sampled[y];
        }
        ClockCount++;Settle();
        return new(changes.ToArray());
    }
    public void Undo(Edge edge){
        if(ClockCount==0)throw new InvalidOperationException("Already reset.");
        foreach(var delta in edge.Changes)Values[delta.Wire]=delta.Before;
        ClockLevel(false);ClockCount--;Settle();
    }
    public SwitchState CellState(int index,bool rising=false){
        ref readonly var cell=ref Units[index];
        return cell.Design.Vectors[InputVector(cell,Values,rising)];
    }
    public int CellFor(int mos){
        if(mos<1||mos>Design.MosCount)throw new ArgumentOutOfRangeException(nameof(mos));
        int lo=0,hi=Units.Length;
        while(lo+1<hi){int mid=(lo+hi)/2;if(Units[mid].FirstMos<=mos)lo=mid;else hi=mid;}
        return lo;
    }
    public Transistor Inspect(int mos,bool rising=false){
        int i=CellFor(mos);var c=Units[i];int offset=mos-c.FirstMos;
        return new(mos,i,offset,c,Owner(i),c.Design.Devices[offset],CellState(i,rising));
    }
    public int MosOf(int cell)=>cell==Units.Length?Design.MosCount+1:Units[cell].FirstMos;
    public int CountMos(Part p)=>MosOf(p.End)-MosOf(p.First);
    public int CountMos(Block b)=>MosOf(b.End)-MosOf(b.First);
    public uint RamWord(uint address){
        if(Source.Mode!=Mode.Cache&&Source.Memory==MemoryPath.Original)return Word(Dm!.Rows[(address>>2)&31]);
        int bank=(int)(address>>2&3),row=(int)(address>>2&1023);
        return Word(MainRam[bank].Rows[row]);
    }
}

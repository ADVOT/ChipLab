using System.Runtime.CompilerServices;
namespace ChipLab.Silicon;

// Ternary digital model. A floating or contending output is not a third
// digital voltage. It stands for the set {0,1} at the next gate input.
// Unrelated X inputs are treated independently, a conservative abstraction.
public readonly record struct UncertainWord(uint Bits,uint Unknown,int Width)
{
    public bool Certain=>Unknown==0;
    public bool High=>Certain&&Bits==1;
    public bool Low=>Certain&&Bits==0;
    public string Hex{
        get{
            if(Width==1)return Certain?Bits.ToString():"X";
            int size=(Width+3)/4;
            var text=Bits.ToString("X"+size).ToCharArray();
            for(int i=0;i<size;i++)if(((Unknown>>(i*4))&15)!=0)text[size-1-i]='X';
            return "0x"+new string(text);
        }
    }
    public string BitsText{
        get{
            var text=Convert.ToString(Bits,2).PadLeft(Width,'0').ToCharArray();
            for(int j=0;j<Width;j++)if((Unknown&(1u<<j))!=0)text[Width-j-1]='X';
            return new(text);
        }
    }
    public bool Conflicts(UncertainWord q)=>((q.Bits^Bits)&~(Unknown|q.Unknown))!=0;
    public override string ToString()=>Hex;
}
public static class SwitchTable
{
    public const byte X=2;
    // Base-3 table index. Inputs are the actual cell pin order, LSB first.
    public static byte[] Complete(int width,Func<int,byte> row){
        if(width is <0 or >4)throw new ArgumentException("最多四个组合输入");
        byte[] binary=Enumerable.Range(0,1<<width).Select(row).ToArray();
        var entries=new byte[81];
        for(int a=0;a<entries.Length;a++){
            int value=0,mask=0,code=a;
            for(int j=0;j<width;j++){
                int digit=code%3;code/=3;
                if(digit==X)mask|=1<<j;else value|=digit<<j;
            }
            byte outBit=binary[value];
            for(int sub=mask;sub>0&&outBit!=X;sub=(sub-1)&mask)
                if(binary[value|sub]!=outBit)outBit=X;
            entries[a]=outBit;
        }
        return entries;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Code(byte a,byte b=0,byte c=0,byte d=0)=>a+3*b+9*c+27*d;
    // A deterministic fault never uses the fallback. Even in a conditional
    // branch, downstream uncertainty from unrelated inputs is preserved.
    public static byte[] Faulty(Master cell,int device,ChannelTrial trial,int pin,byte fallback){
        if(cell.Sequential||!cell.OutPins.Contains(pin)||fallback>X)throw new ArgumentException("非组合输出");
        return Complete(cell.InPins.Length,vector=>{
            var solved=new SwitchSurvey(cell,cell.States[vector],device,trial);
            if(solved.Conflict||solved.Equilibria.Length==0)return fallback;
            int unique=solved.Equilibria[0][pin];
            if(unique is not (0 or 1)||solved.Equilibria.Any(row=>row[pin]!=unique))return fallback;
            return (byte)unique;
        });
    }
}
public enum FaultExposure{OneEdge,Continuous}
public sealed record DeviceFault(int Cell,int Mos,ChannelTrial Channel,FaultExposure Exposure=FaultExposure.OneEdge){
    public string Label=>Channel switch{ChannelTrial.Open=>"固定开路",ChannelTrial.Bridge=>"固定导通",_=>"原始连接"};
}
public sealed record WriteProbe(UncertainWord Pc,UncertainWord Instruction,UncertainWord Valid,
    UncertainWord Write,UncertainWord Destination,UncertainWord Data,UncertainWord Store,
    UncertainWord Address,UncertainWord StoreData,UncertainWord ReadData,UncertainWord Hit,
    UncertainWord Interrupt,UncertainWord Exception,UncertainWord Load){
    public bool Request=>Load.High||Store.High;
    public string Label{
        get{
            if(!Valid.Certain)return "提交有效位 X";
            if(Valid.Low)return "本拍无提交";
            if(!Write.Certain)return Pc.Hex+"  写使能 X";
            if(Write.Low||Destination.Low)return Pc.Hex+"  无寄存器写";
            return Pc.Hex+"  "+(Destination.Certain?"R"+Destination.Bits:"R?")+" ← "+Data.Hex;
        }
    }
    public IEnumerable<(string Tag,UncertainWord Here,UncertainWord There)> Compared(WriteProbe other){
        yield return ("提交有效",Valid,other.Valid);
        // A bus being driven while its result is discarded is not a
        // difference in the retired instruction. Report the strobe first.
        if(Valid.High&&other.Valid.High){
            yield return ("提交 PC",Pc,other.Pc);yield return ("机器码",Instruction,other.Instruction);
            yield return ("写使能",Write,other.Write);
            if(Write.High&&other.Write.High){
                yield return ("目标寄存器",Destination,other.Destination);
                if(Destination.Certain&&other.Destination.Certain&&!Destination.Low&&!other.Destination.Low)yield return ("写回数据",Data,other.Data);
            }
        }
        yield return ("存储写",Store,other.Store);
        if(Store.High&&other.Store.High){
            yield return ("写地址",Address,other.Address);yield return ("写数据",StoreData,other.StoreData);
        }
        yield return ("中断",Interrupt,other.Interrupt);yield return ("异常",Exception,other.Exception);
    }
}
public enum FaultDomain{Retirement,Registers,Access,Control,Cp0,Translation,Cache,Memory,Program}
public readonly record struct FaultBit(int Bit,int Link);
public readonly record struct FaultDelta(string Name,UncertainWord Clean,UncertainWord Trial,
    FaultDomain Domain=FaultDomain.Retirement,FaultBit[]? Links=null){
    public uint Changed=>(Clean.Bits^Trial.Bits)|(Clean.Unknown^Trial.Unknown);
    public bool Confirmed=>Clean.Conflicts(Trial);
}
public sealed record FaultSample(WriteProbe State,int Nets,int UnresolvedNets,int ChangedQ,
    int UnresolvedQ,int Output,FaultDelta[] Deltas,FaultDelta[] Registers,FaultDelta[] Buses,
    bool ControlRisk,string[] Regions,int[] FirstInstances,FaultDelta[] Interior)
{
    public IEnumerable<FaultDelta> Effects=>Deltas.Concat(Registers).Concat(Buses).Concat(Interior);
    public bool RetireImpact=>Deltas.Length!=0||Registers.Length!=0;
    public bool Confirmed=>Deltas.Concat(Registers).Any(change=>change.Clean.Conflicts(change.Trial));
}
public sealed record FaultCycle(int Cycle,bool Applies,FaultSample Reference,FaultSample Digital,FaultSample Low,FaultSample High);
public sealed record FaultResult(string Key,string Gds,string Atlas,int Device,DeviceFault Test,string Instance,string Master,
    string Owner,int Start,bool HighAtStart,bool Isolated,bool Monolithic,FaultCycle[] Cycles,int VerifiedNets,int VerifiedStates,
    int StateWords,int VerifiedWords,FaultTraceStep[] Trace,bool TraceLimited){
    public FaultTraceStep[] Follow(int link){
        List<FaultTraceStep> result=[];
        while(link>=0){
            var step=Trace[link];result.Add(step);
            if(step.Parent>=link)throw new InvalidDataException("故障传播树含有回路");
            link=step.Parent;
        }
        result.Reverse();return result.ToArray();
    }
    public FaultCycle? FirstEffect=>Cycles.FirstOrDefault(x=>x.Digital.Nets>0||x.Digital.ChangedQ>0);
    public FaultCycle? FirstVisible=>Cycles.FirstOrDefault(x=>x.Digital.RetireImpact);
    public FaultCycle? FirstConfirmed=>Cycles.FirstOrDefault(x=>x.Digital.Confirmed);
}

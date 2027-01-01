namespace ChipLab.Course;

public sealed partial class LabModel
{
    // A saved, unpowered source is forked for each set of input knobs. This
    // shares only read-only graph structure, never the open lesson's state.
    static readonly Dictionary<(Mode,bool),Computer> blanks=[];
    static Computer Fresh(Mode mode,bool extended=false)
    {
        lock(blanks){
            if(!blanks.TryGetValue((mode,extended),out var basis)){
                var path=Path.Combine(AppContext.BaseDirectory,"Models");
                if(!Directory.Exists(path))path=Path.GetFullPath("Models");
                var nop=extended?Asm.CompileSystem("nop"):Asm.Compile("nop");
                basis=Computer.Create(path,mode,nop,extended:extended);
                blanks[(mode,extended)]=basis;
            }
            return basis.Fork();
        }
    }
    Computer Execute(Mode mode,string source,bool extended=false,int bound=40)
    {
        var chip=Fresh(mode,extended);
        var image=extended?Asm.CompileSystem(source):Asm.Compile(source);
        chip.Load(image);
        var beats=new List<LabBeat>();
        precision=extended?"扩展 RTL 结构 · 数字逐拍":mode==Mode.Pipeline?"五级课程电路 · 数字逐拍":"单周期课程电路 · 数字逐拍";
        for(int i=0;i<bound&&!chip.End;i++){
            var tick=chip.Tick()??throw new InvalidDataException("未得到有效时钟记录");
            static string Short(Slot s)=>!s.Valid||!s.InProgram?"·":s.Label.Split(' ')[0];
            string display=chip.Piped?string.Join("   ",tick.Slots.Select(Short)):tick.Slots[0].Label;
            string result=tick.Event;
            if(tick.WriteReg>0)result=$"{Asm.R(tick.WriteReg)} ← {H(tick.WriteData)}";
            if(tick.Mem.Active)result=tick.Mem.Op+" "+H(tick.Mem.Address,4);
            if(tick.Stalled||tick.Flushed||tick.SystemEvent is {Interrupt:true} or {Exception:true} or {Held:true})
                result=tick.Event+(result==tick.Event?"":" · "+result);
            string desc=string.Join("\n",tick.Slots.Where((s,i)=>s.Valid&&s.InProgram&&(chip.Piped||i==0)).Select(s=>$"{Computer.Stages[s.Stage]}    {H(s.Pc,4)}    {s.Label}"));
            beats.Add(new(tick.Cycle,chip.Piped?tick.Slots.Select(Short).ToArray():[tick.Slots[0].Label],result,desc,tick.Stalled,tick.Flushed));
            Step("C"+tick.Cycle,display,result);
        }
        circuit=new(mode,image,Beats:[..beats]);
        Confirm(chip.End&&chip.F.Gpr(0)==0);
        return chip;
    }
}

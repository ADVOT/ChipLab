namespace ChipLab.Engine;

public static partial class Asm
{
    // The binary field is always a signed displacement in *words*. Keep the
    // byte PC out of the source operand, including across uint wrap-around.
    public static uint BranchTarget(uint pc,uint word)=>unchecked(pc+4u+(uint)((short)word*4));
    public static string InstructionText(string text){
        int i=text.IndexOf('#');
        return i>=0?text[..i].TrimEnd():text;
    }

    // A displayed .kernel row is shared by three vectors. K+ is its stable
    // location. Only a dynamic slot can identify its actual vector address.
    public static string BranchNote(uint pc,uint word,bool shared=false){
        int offset=unchecked((short)word);
        uint dest=BranchTarget(pc,word);
        return shared?$"相对当前向量 {((long)pc-Kernel+4+offset*4):+0;-0;0} 字节":
            $"{Hex(pc,4)} + 4 + 4 × ({offset}) = {Hex(dest,4)}";
    }
    public static string ListingText(uint w,uint pc,bool extended,bool shared){
        var value=Disassemble(w,pc,extended);
        if(shared&&Type(w) is 8 or 9)return InstructionText(value)+"  # "+BranchNote(pc,w,true);
        return value;
    }

    // A raw ROM can contain encodings the assembler normalizes (reserved
    // fields, an absolute jump in a shared handler, a read-only CP0 write).
    // Emit those words verbatim. Never change instruction count or directives.
    public static string Reassembly(Image32 image){
        var lines=new List<string>();
        if(image.Extended){
            if(image.WaitStates!=0)lines.Add($".wait {image.WaitStates}");
            if(image.InterruptAfter>0)lines.Add($".irq {image.InterruptAfter}, "+
                string.Join(", ",Enumerable.Range(0,6).Where(k=>(image.IrqMask&(1u<<k))!=0).Select(k=>"IP"+(k+2))));
        }
        foreach(var (i,row) in image.Lines.Index()){
            bool shared=image.Extended&&i>=image.MainCount;
            if(shared&&i==image.MainCount)lines.Add(".kernel");
            var code=ListingText(row.Word,row.Pc,image.Extended,shared);
            bool exact;
            try{
                var origin=shared?Kernel:Base;
                exact=Assemble(code,origin,0,image.Extended).Lines[0].Word==row.Word;
            }catch(FormatException){exact=false;}
            lines.Add(exact?code:".word "+Hex(row.Word)+"  # 保留原始编码");
        }
        string source=string.Join('\n',lines);
        var again=image.Extended?CompileSystem(source):Compile(source);
        if(again.MainCount!=image.MainCount||again.HandlerCount!=image.HandlerCount||
           again.WaitStates!=image.WaitStates||again.InterruptAfter!=image.InterruptAfter||
           again.IrqMask!=image.IrqMask||!again.Words.AsSpan().SequenceEqual(image.Words))
            throw new InvalidDataException("显示列表回编后与原始镜像不一致。");
        return source;
    }
}

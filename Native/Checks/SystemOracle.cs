using ChipLab.Engine;
using ChipLab.Silicon;

// The offline suite and interactive comparison use the same independent
// instruction decoder. A bounded classroom test must run to completion.
sealed class SystemOracle : InstructionReference
{
    public SystemOracle(Image32 image):base(image){
        if(!image.Extended||Limited||Unknown)
            throw new InvalidDataException("reference failed to drain "+image.Source);
    }
}

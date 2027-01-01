namespace ChipLab.Silicon;

public sealed partial class Lens
{
    // Mark only the selected physical conductor between two terminals.
    // A combinational arc is a logic dependency, never a short from A to X.
    public void StaticMap(StaticSpan[][] links,int part,int index){
        for(int i=0;i<Base.Length;i++)Active[i]=((Base[i]>>2)&0x3F3F3F)+0x050A12;
        void Mark(StaticSpan step,int tint,int opacity,int dot){
            if(Die!=step.Walk.Graph.Die)throw new InvalidDataException("时序路径与裸片版本不符");
            foreach(int j in step.Walk.Path){
                var a=step.Walk.Graph.Tiles[j];
                if(Films.Show(Mask,a.Layer))surface.Mark(a.Box,tint,opacity,dot);
            }
        }
        int[] colors=[0x6EA5E8,0x48DABA,0xC698F8];
        for(int i=0;i<3;i++)foreach(var wire in links[i])Mark(wire,colors[i],i==part?245:138,14);
        foreach(var wire in links[part])Mark(wire,colors[part],255,20);
        Mark(links[part][index],0xFFE49D,255,38);
    }
}

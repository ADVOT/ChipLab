using ChipLab.Engine;
namespace ChipLab.Silicon;

public readonly record struct Contact(int Net,int Cell,int Device)
{
    public bool Present=>Net>=2;
}
public static class Observation
{
    // Only return the corresponding driver or pin, never a nearby device.
    // A conducting branch is a DC witness, not proof it just switched.
    public static Contact Resolve(this PhysicalState view,int wire){
        var f=view.F;var die=view.Die;
        if(wire<2||wire>=f.Drivers.Length)return new(-1,-1,-1);
        int u=f.Drivers[wire];
        int chip=view.PickOf(u);
        int net=-1;
        if(chip>=0){
            var p=die.Chips[chip];net=p.Nets[p.M.OutPins.Single()];
        }
        if(net<2||view.WireOf[net]!=wire){
            net=Array.IndexOf(view.WireOf,wire);
            chip=net<2?-1:die.Driver[net];
        }
        if(net<2)return new(-1,-1,-1);
        if(view.Signals[net]!=f.Values[wire]||view.WireOf[net]!=wire||die.Driver[net]!=chip)
            throw new InvalidDataException($"线网与门级状态不一致 N{wire}");
        if(chip<0)return new(net,-1,-1);
        var c=die.Chips[chip];var state=c.State(view.Signals);
        foreach(int pin in c.M.OutPins){
            if(c.Nets[pin]!=net)continue;
            for(int j=0;j<c.M.Mos.Length;j++){
                var q=c.M.Mos[j];
                if((q.Drain==pin||q.Source==pin)&&q.Conducts(state)&&
                   DrivePath.Find(c.M,state,j) is {ToOutput:true} path&&path.Nodes[^1]==pin&&path.Level==view.Signals[net])
                    return new(net,chip,j);
            }
        }
        return new(net,chip,-1);
    }
}

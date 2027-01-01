namespace ChipLab.Engine;

// A mounted board owns its physical Q bits and computes its D inputs from
// primary pins. Implementations must check all visible state before handing
// the sampled values to Fabric. Forks are read-only logic previews.
public interface IHardwareClock
{
    void Boot(Computer computer);
    void Settle(Computer computer);
    byte[] Capture(Computer computer);
    void Rewind();
}
public sealed partial class Computer
{
    public IHardwareClock? Hardware{get;private set;}
    public void Attach(IHardwareClock? clock){
        if(clock==Hardware)return;
        clock?.Boot(this);
        Hardware=clock;
    }
}

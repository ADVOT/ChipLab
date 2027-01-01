using ChipLab.Engine;

namespace ChipLab.Silicon;

// A discrete (transport, one standard-cell per delta) trace. Changes of Q and
// primary inputs launch together. This deliberately makes no physical delay
// claim. STA and extracted interconnect timing are separate measurements.
public sealed partial class Propagation
{
    public readonly PhysicalState Physical;
    public readonly List<Transition[]> Waves=[];
    public readonly byte[] Levels;
    public readonly byte[] Flips;
    public readonly byte[] Before;
    public bool ChangedHere(int net)=>Before[net]!=Levels[net];
    void BeforeWave(){
        Levels.CopyTo(Before,0);
        if(Timed){
            codes.CopyTo(beforeCodes,0);
            if(Index>=0)foreach(var ev in pinSteps[Index])beforeCodes[ev.Index]=ev.Before;
        }
        if(Index>=0)foreach(var e in Waves[Index])Before[e.Net]=e.Before;
    }
    public readonly int[] LastChange;
    public int Index{get;private set;}=-1;
    public int Epoch{get;}
    public int Transitions{get;private set;}
    public int GlitchNets{get;private set;}
    public int Count=>Waves.Count;
    public Propagation(PhysicalState state,DelayAtlas? delays=null,int corner=0,int? inputDelayPs=null){
        Physical=state;Epoch=state.Epoch;
        var d=state.Die;var chips=d.Chips;
        Levels=(byte[])state.Prior.Clone();
        Flips=new byte[Levels.Length];LastChange=Enumerable.Repeat(-1,Levels.Length).ToArray();
        if(delays!=null){
            Timing=delays;Corner=corner;
            InputDelayPs=inputDelayPs??InterfaceMinPs;
            if(InputDelayPs<0||InputDelayPs>100_000)throw new ArgumentOutOfRangeException(nameof(inputDelayPs));
            BuildTimed(delays,corner);
            Index=Count-1;Before=new byte[Levels.Length];BeforeWave();return;
        }
        var pending=new List<Transition>();
        var visited=new int[chips.Length];
        for(int n=2;n<Levels.Length;n++){
            int src=d.Driver[n];
            if((src<0||chips[src].M.Sequential)&&Levels[n]!=state.Signals[n])
                pending.Add(new(n,Levels[n],state.Signals[n]));
        }
        while(pending.Count>0){
            int step=Waves.Count+1;
            if(step>d.Order.Length+1)throw new InvalidDataException("传播未收敛");
            var changes=pending.ToArray();
            Waves.Add(changes);pending.Clear();
            Transitions+=changes.Length;
            foreach(var change in changes){
                int net=change.Net;
                Levels[net]=change.After;
                LastChange[net]=step-1;
                if(Flips[net]<255)Flips[net]++;
                if(Flips[net]==2)GlitchNets++;
            }
            // All gates in a wave read the same input epoch. Publish their
            // output events only after every fanout of this wave has run.
            foreach(var change in changes)foreach(int i in d.Loads[change.Net]){
                if(visited[i]==step)continue;visited[i]=step;
                var c=chips[i];
                if(c.M.Sequential||c.M.OutPins.Length==0)continue;
                var sample=c.State(Levels);
                foreach(int pin in c.M.OutPins){
                    int n=c.Nets[pin];
                    if(n>=0&&Levels[n]!=sample[pin])pending.Add(new(n,Levels[n],(byte)sample[pin],step-1));
                }
            }
        }
        if(!Levels.AsSpan().SequenceEqual(state.Signals))throw new InvalidDataException("传播终值与布线后网表不符");
        Index=Count-1;Before=new byte[Levels.Length];BeforeWave();
    }
    public void Seek(int wave){
        wave=Math.Clamp(wave,-1,Count-1);
        while(Index>wave){
            foreach(var d in Waves[Index])Levels[d.Net]=d.Before;
            if(Timed)foreach(var p in pinSteps[Index])codes[p.Index]=p.Before;
            Index--;
        }
        while(Index<wave){
            Index++;
            foreach(var d in Waves[Index])Levels[d.Net]=d.After;
            if(Timed)foreach(var p in pinSteps[Index])codes[p.Index]=p.After;
        }
        BeforeWave();
    }
}

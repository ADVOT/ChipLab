namespace ChipLab.Silicon;

public sealed record InputEvent(int Pin,int Net,int From,int To,int SourceGroup,bool Alone,bool Necessary)
{
    public bool Changed=>From!=To;
}
public sealed record DriveEvent(int Group,int Cell,Transition Drive,int InputGroup,InputEvent[] Inputs)
{
    public bool Launch=>InputGroup<0;
}

// Records refer to the actual accepted inertial event, not the level currently
// seen on its input. Inputs may have changed a second time before publication.
public sealed partial class Propagation
{
    public int TimeAt(int group)=>group<0?0:Timed?Times[group]:group+1;
    public int FindDrive(int net,int start,int direction){
        if(net<2||net>=Levels.Length||direction is not (1 or -1))return -1;
        for(int i=Math.Clamp(start,-1,Count);i>=0&&i<Count;i+=direction)
            foreach(var e in Waves[i])if(e.Net==net)return i;
        return -1;
    }
    public DriveEvent Trace(int net,int group){
        if((uint)group>=Count||net<2||net>=Levels.Length)throw new ArgumentOutOfRangeException(nameof(group));
        var e=Waves[group].Single(q=>q.Net==net);
        int g=e.CauseGroup;
        int j=Physical.Die.Driver[net];
        if(g<0){
            if(j>=0&&!Physical.Die.Chips[j].M.Sequential)throw new InvalidDataException("组合门缺少输入事件");
            return new(group,j,e,-1,[]);
        }
        if(j<0||g>=group)throw new InvalidDataException("非因果传播");
        var c=Physical.Die.Chips[j];var m=c.M;
        int output=m.OutPins.Single(p=>c.Nets[p]==net);
        int old,now;
        if(Timed){
            var local=pinSteps[g].Single(p=>p.Index==j);
            old=local.Before;now=local.After;
        }else{
            int save=Index;
            try{Seek(g);old=c.Vector(Before);now=c.Vector(Levels);}finally{Seek(save);}
        }
        if(m.Sequential||m.States[now][output]!=e.After||m.States[old][output]!=e.Before)
            throw new InvalidDataException("发布值不符合源事件的开关解 "+c.Name);
        var sources=new InputEvent[m.InPins.Length];
        for(int i=0;i<m.InPins.Length;i++){
            int pin=m.InPins[i],n=c.Nets[pin];
            int a=(old>>i)&1,b=(now>>i)&1,src=-1;
            bool alone=false,needed=false;
            if(a!=b){
                if(Timed){
                    var packet=inputsByGroup[g].Last(v=>v.Instance==j&&v.Ordinal==i);
                    src=packet.DriverGroup;
                }else src=g;
                if(src<0||src>g||!Waves[src].Any(q=>q.Net==n&&q.After==b))throw new InvalidDataException("引脚缺少源事件 "+c.Name);
                // Two counterfactuals on the isolated cell truth table. They
                // do not imply the same effect on the architectural result.
                alone=m.States[old^(1<<i)][output]==e.After;
                needed=m.States[now^(1<<i)][output]!=e.After;
            }
            sources[i]=new(pin,n,a,b,src,alone,needed);
        }
        if(!sources.Any(p=>p.Changed))throw new InvalidDataException("无输入翻转的逻辑输出事件");
        return new(group,j,e,g,sources);
    }
}

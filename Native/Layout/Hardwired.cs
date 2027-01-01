namespace ChipLab.Silicon;

// Conservative ternary propagation. Primary inputs and the stored Q of every
// flip-flop are arbitrary, including unreachable states. No test stimulus,
// reset sequence or user program participates in the proof.
public sealed class Hardwired
{
    public readonly Die Die;
    public readonly int[] Fixed;
    public Hardwired(Die die){
        Die=die;
        Fixed=new int[die.Nets.Length];Array.Fill(Fixed,-1);
        Fixed[0]=0;Fixed[1]=1;
        foreach(int i in die.Order){
            var p=die.Chips[i];var m=p.M;
            if(m.Sequential)throw new InvalidDataException("组合序中出现寄存器");
            foreach(int pin in m.OutPins){
                int net=p.Nets[pin];if(net<2)continue;
                int low=0,high=0;
                for(int row=0;row<m.States.Length;row++){
                    if(!Possible(p,row))continue;
                    int v=m.States[row][pin];
                    low|=v!=1?1:0;high|=v!=0?1:0;
                    if(low+high==2)break;
                }
                if(low+high==0)throw new InvalidDataException("输入约束冲突 "+p.Name);
                if(low+high==1)Fixed[net]=high;
            }
        }
    }
    bool Possible(Placement c,int vector){
        var pins=c.M.InPins;
        for(int j=0;j<pins.Length;j++){
            int n=c.Nets[pins[j]],x=(vector>>j)&1;
            if(n<0)continue;
            if(Fixed[n]>=0&&Fixed[n]!=x)return false;
            for(int k=0;k<j;k++)if(c.Nets[pins[k]]==n&&((vector>>k)&1)!=x)return false;
        }
        return true;
    }
    public string[] Evidence(int net,int max=6){
        List<string> steps=[];
        HashSet<int> done=[];
        void Add(int n){
            if(steps.Count>=max||!done.Add(n)||Fixed[n]<0||Die.Driver[n]<0)return;
            var c=Die.Chips[Die.Driver[n]];
            string[] terms=c.M.InPins.Select(k=>c.M.Pins[k]+"="+(Fixed[c.Nets[k]]<0?"?":Fixed[c.Nets[k]].ToString())).ToArray();
            steps.Add(Die.Nets[n]+" = "+Fixed[n]+"    "+c.Name+"   "+c.M.Name+"    "+string.Join("   ",terms));
            foreach(int k in c.M.InPins)Add(c.Nets[k]);
        }
        Add(net);return steps.ToArray();
    }
}

using ChipLab.Silicon;

namespace ChipLab.Desktop;

// A topology witness for a positive-edge D register. Neither a cell-name
// match nor an internal node's spelling is evidence for its role. A reader
// gets all 28 distinct channels with the right gates, endpoints and wells,
// or no teaching diagram. Other cells retain their ordinary netlist view.
internal sealed class StorageNetwork
{
    public readonly record struct Pair(int N,int P);
    public readonly Master Tech;
    public readonly int D,Clock,Reset,Vdd,Vss,Q,PhaseL,PhaseH,InputBar,FrontBar,Front,Rear,Common;
    public readonly Pair ClockIn,ClockOut,Input,Admit,First,Transfer,Keeper,KeeperEnable,Sense,SenseReset,
        Output,Retain,RetainEnable,RetainReset;
    public readonly int[][] Groups;
    public readonly int[] All;
    sealed class NotUnique:Exception { }

    StorageNetwork(Master m){
        Tech=m;
        D=m.D;Q=m.OutPins.Single();Clock=m.Clock;Reset=m.Clear;
        Vss=Array.IndexOf(m.Pins,"VGND");Vdd=Array.IndexOf(m.Pins,"VPWR");
        int nb=Array.IndexOf(m.Pins,"VNB"),pb=Array.IndexOf(m.Pins,"VPB");
        int[] pins=[D,Q,Clock,Reset,Vss,Vdd,nb,pb];
        if(pins.Any(i=>i<0)||pins.Distinct().Count()!=pins.Length||m.Mos.Any(t=>t.Bulk!=(t.P?pb:nb)))throw new NotUnique();
        var used=new HashSet<int>();
        int Other(int j,int a)=>m.Mos[j].Source==a?m.Mos[j].Drain:m.Mos[j].Source;
        int Take(bool p,int gate,int a,int b=-1){
            int ans=-1;
            for(int j=0;j<m.Mos.Length;j++){
                var t=m.Mos[j];
                if(used.Contains(j)||p!=t.P||gate>=0&&t.Gate!=gate||t.Source==t.Drain||
                   t.Source!=a&&t.Drain!=a||b>=0&&Other(j,a)!=b)continue;
                if(ans>=0)throw new NotUnique();
                ans=j;
            }
            if(ans<0||!used.Add(ans))throw new NotUnique();
            return ans;
        }
        Pair Inverter(int g,out int y){
            int n=Take(false,g,Vss);y=Other(n,Vss);
            return new(n,Take(true,g,Vdd,y));
        }
        Pair Pass(int nGate,int pGate,int x,out int y){
            int n=Take(false,nGate,x);y=Other(n,x);
            return new(n,Take(true,pGate,x,y));
        }
        ClockIn=Inverter(Clock,out PhaseL);
        ClockOut=Inverter(PhaseL,out PhaseH);
        Input=Inverter(D,out InputBar);
        Admit=Pass(PhaseL,PhaseH,InputBar,out FrontBar);
        First=Inverter(FrontBar,out Front);
        Transfer=Pass(PhaseH,PhaseL,Front,out Rear);

        int pull=Take(false,-1,Q,Vss);
        Common=m.Mos[pull].Gate;
        Output=new(pull,Take(true,Common,Q,Vdd));
        // The back half senses the stored bit and the active-low reset.
        Sense=new(Take(false,Rear,Common),Take(true,Rear,Common,Vdd));
        int foot=Other(Sense.N,Common);
        SenseReset=new(Take(false,Reset,foot,Vss),Take(true,Reset,Common,Vdd));
        KeeperEnable=new(Take(false,PhaseL,Rear),Take(true,PhaseH,Rear));
        int lo=Other(KeeperEnable.N,Rear),hi=Other(KeeperEnable.P,Rear);
        Keeper=new(Take(false,Common,lo,Vss),Take(true,Common,hi,Vdd));

        // During the high phase this separate gated feedback holds the front
        // stage. None of these six devices belongs to the output inverter.
        RetainEnable=new(Take(false,PhaseH,FrontBar),Take(true,PhaseL,FrontBar));
        int low=Other(RetainEnable.N,FrontBar),high=Other(RetainEnable.P,FrontBar);
        Retain=new(Take(false,Front,low),Take(true,Front,high,Vdd));
        int ret=Other(Retain.N,low);
        RetainReset=new(Take(false,Reset,ret,Vss),Take(true,Reset,high,Vdd));
        int[] local=[PhaseL,PhaseH,InputBar,FrontBar,Front,Rear,Common,foot,lo,hi,low,high,ret];
        if(local.Any(k=>k<m.Pins.Length)||local.Distinct().Count()!=local.Length||used.Count!=m.Mos.Length)
            throw new NotUnique();
        static int[] Of(params Pair[] ps)=>ps.SelectMany(d=>new[]{d.N,d.P}).ToArray();
        Groups=[Of(Input,Admit,First,RetainEnable,Retain,RetainReset),Of(Transfer,ClockIn,ClockOut),
                Of(KeeperEnable,Keeper,Sense,SenseReset),Of(Output)];
        All=Groups.SelectMany(g=>g).ToArray();
        if(All.Distinct().Count()!=m.Mos.Length)throw new NotUnique();
    }
    public static StorageNetwork? Try(Master m){
        if(m.Mos.Length!=28||!m.Sequential||m.OutPins.Length!=1)return null;
        try{return new(m);}catch(NotUnique){return null;}
    }
    public int Page(int device)=>Array.FindIndex(Groups,group=>group.Contains(device));
    public string Name(int k)=>k==Front?"前级":k==Rear?"后级":k==FrontBar?"前级反相端":
        k==PhaseL?"反相时钟":k==PhaseH?"同相时钟":k==Common?"共栅":k==InputBar?"输入反相端":
        k==Vss?"地":k==Vdd?"电源":k==Reset?"RESET_B":Tech.Nodes[k];
    public Pair MainPair(int page)=>page switch{0=>Admit,1=>Transfer,2=>KeeperEnable,_=>Output};
    public string Role(int id){
        bool Has(Pair p)=>id==p.N||id==p.P;
        return Has(Input)?"输入反相":Has(Admit)?"输入传输":Has(First)?"前级反相":Has(ClockIn)?"反相时钟":
            Has(ClockOut)?"同相时钟":Has(Transfer)?"级间传输":Has(Keeper)?"后级反馈":Has(KeeperEnable)?"保持开关":
            Has(Sense)?"后级取反":Has(SenseReset)?"输出复位":Has(Output)?"驱动 Q":Has(Retain)?"前级反馈":
            Has(RetainReset)?"前级复位":"前级保持开关";
    }
}

internal enum SupplyEnd { Low, High, Input, Floating, Unknown, Conflict, Interrupted, Inconsistent }
internal sealed record SupplyRoute(SupplyEnd End,int[][] Paths,int[] Reachable,int[] Uncertain)
{
    public bool Confirmed=>End is SupplyEnd.Low or SupplyEnd.High;
    public bool Includes(int j)=>Confirmed&&Paths.Any(p=>p.Contains(j));
    public string Reason=>End switch{
        SupplyEnd.High=>"接电源",SupplyEnd.Low=>"接地",SupplyEnd.Input=>"至输入端，外部驱动未展开",
        SupplyEnd.Floating=>"浮空，未到达有效驱动",SupplyEnd.Unknown=>"相关栅值未知",
        SupplyEnd.Conflict=>"电源争用",SupplyEnd.Inconsistent=>"沿途读数与电源不一致",_=>"连接或搜索不完整"
    };
    // Topology first. Filtering by a precomputed logic level would silently
    // hide a short or contention. Gate and body are never traversed here.
    public static SupplyRoute Resolve(Master m,int[] levels,int start,int limit=2048){
        var all=new List<int[]>();var path=new List<int>();var found=new HashSet<int>();
        var unknown=new HashSet<int>();var visited=new HashSet<int>();
        int rails=0;bool pin=false,conflict=false,unresolved=false,stopped=false,inconsistent=false;
        int lo=Array.IndexOf(m.Pins,"VGND"),hi=Array.IndexOf(m.Pins,"VPWR");
        if(levels.Length!=m.Nodes.Length||lo<0||hi<0||(uint)start>=levels.Length)
            return new(SupplyEnd.Interrupted,[],[],[]);
        void Trace(int at){
            if(stopped||--limit<0){stopped=true;return;}
            if(!visited.Add(at))return;
            if(levels[at]==2)conflict=true;
            found.Add(at);
            if(at==lo||at==hi){
                int val=at==hi?1:0;rails|=1<<val;
                foreach(int v in visited){
                    if(levels[v] is not (0 or 1))unresolved=true;
                    else if(levels[v]!=val)inconsistent=true;
                }
                all.Add(path.ToArray());
            }else if(m.InPins.Contains(at)){
                pin=true;
            }else for(int j=0;j<m.Mos.Length&&!stopped;j++){
                var t=m.Mos[j];
                int to=t.Source==at?t.Drain:t.Drain==at?t.Source:-1;
                if(to<0||to==at||visited.Contains(to))continue;
                if(levels[t.Gate] is not (0 or 1)){unknown.Add(j);continue;}
                if(!t.Conducts(levels))continue;
                path.Add(j);Trace(to);path.RemoveAt(path.Count-1);
            }
            visited.Remove(at);
        }
        Trace(start);
        var end=conflict||rails==3?SupplyEnd.Conflict:stopped?SupplyEnd.Interrupted:
            unknown.Count>0?SupplyEnd.Unknown:unresolved?SupplyEnd.Interrupted:
            inconsistent?SupplyEnd.Inconsistent:pin?SupplyEnd.Input:
            rails==1?SupplyEnd.Low:rails==2?SupplyEnd.High:SupplyEnd.Floating;
        return new(end,all.ToArray(),found.Order().ToArray(),unknown.Order().ToArray());
    }
}
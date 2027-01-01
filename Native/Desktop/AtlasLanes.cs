using static ChipLab.Desktop.CircuitBook;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // A tapped thread may fan out to several slots (notably a sign extension).
    // Keep the entire ordered parent bus, not just a single reverse lookup.
    static string ChartSlots(int[] pins,int thread){
        var intervals=new List<string>();
        for(int lo=0;lo<pins.Length;lo++){
            if(pins[lo]!=thread)continue;
            int hi=lo;
            while(hi+1<pins.Length&&pins[hi+1]==thread)hi++;
            intervals.Add(lo==hi?$"{lo}":$"{hi}…{lo}");
            lo=hi;
        }
        return "["+string.Join(",",intervals)+"]";
    }
    static void ChartTapThread(AtlasPage h,int[] pins,int thread,int slot=-1){
        if(h.Kind!=ChartKind.Sheet||h.Bus is not [var n]||n!=thread||!pins.Contains(n))return;
        h.Bundle=pins;h.Lane=slot>=0&&slot<pins.Length&&pins[slot]==n?slot:
            Array.IndexOf(pins,n)==Array.LastIndexOf(pins,n)?Array.IndexOf(pins,n):-2;
    }
    void ChartLane(AtlasState s,int slot){
        var h=s.Here;
        if(h.Kind!=ChartKind.Sheet||h.Bundle is not {Length:>1} bus)return;
        if(slot>=bus.Length)return;
        var old=s.Menu;bool rail=s.Rail;
        ChartChoose(s,h.Mark,slot>=0?[bus[slot]]:bus,h.Pin);
        if(slot>=0)ChartTapThread(s.Here,bus,bus[slot],slot);
        if(old is RouteMode.Sources or RouteMode.Loads or RouteMode.Terminals or RouteMode.Stops or RouteMode.Writes)s.Menu=old;
        s.Rail=rail;
        scene.InvalidateVisual();
    }
    void ChartContactPoint(AtlasState s,Part target,int pin,int? tap){
        int[] full=target.Pins[pin];bool same=tap.HasValue&&full.Contains(tap.Value);
        ChartPoint(s,target,same?[tap!.Value]:full,pin);
        if(same)ChartTapThread(Atlas.Here,full,tap!.Value);
        scene.InvalidateVisual();
    }
    double ChartLaneStrip(Ink i,AtlasState s,Rect panel,double y){
        var h=s.Here;
        if(h.Kind!=ChartKind.Sheet||h.Bundle is not {Length:>1 and <=32} bus||
            s.Menu is RouteMode.Legend or RouteMode.Trail or RouteMode.Samples or RouteMode.Lineage)return y;
        double x=panel.Left+10,w=panel.Width-20;
        int rows=(bus.Length+7)/8;
        double step=Math.Clamp((panel.Bottom-y-113)/rows,17,25);
        if(panel.Bottom-y<rows*step+94)return y;
        bool tapped=h.Tapped;
        string whole=ChartText(s,bus);
        i.T(whole,x+2,y+4,12.2,MapData,true,1,w-64);
        ChartButton(i,new(x+w-60,y+2,60,22),"整线","lanes-all",()=>ChartLane(s,-1),"解除选位，恢复整条总线",!tapped,MapData,11.8);
        y+=28;
        double dx=(w-24)/8;
        for(int row=0;row<rows;row++){
            int hi=8*(rows-row)-1;
            i.T(Math.Min(hi,bus.Length-1).ToString(),x+1,y+(step-16)/2,10.9,Dim,true,1,22);
            for(int col=0;col<8;col++){
                int k=hi-col;
                if(k>=bus.Length)continue;
                int n=bus[k];int[] bit=[n];
                bool on=tapped&&h.Bus![0]==n;
                bool pick=on&&(h.Lane==k||h.Lane<0);
                string val=ChartText(s,bit);bool flip=ChartFlips(s,bit)>0;
                var r=new Rect(x+24+col*dx,y+1,dx-1.5,step-2);
                string color=pick?MapPick:on?Gold:val=="1"?MapData:val=="—"?Dim:Sub;
                i.Rect(r.X,r.Y,r.Width,r.Height,pick?"#3E3520":i.Over(r)?Lift:val=="1"?"#113632":"#192837",3,
                    on?MapPick:flip?MapClock:Line2,on||flip?1.35:.75);
                i.T(val,r.X+r.Width/2,r.Y+(r.Height-16)/2,12.1,color,true,1,r.Width,.5);
                if(flip)i.Circle(r.Right-2.3,r.Top+2.4,1.7,MapClock);
                string note=$"bit {k}   ·   N{n}    {ChartText(s,bit,true)} → {val}\n"+
                    "这根信号线在总线中的位号 "+ChartSlots(bus,n)+"\n单击沿这一位查端子和版图";
                i.Target(r,"map-lane-"+k,()=>ChartLane(s,k),note);
            }
            y+=step;
        }
        string title=tapped?"当前位 "+ChartSlots(bus,h.Bus![0])+"    N"+h.Bus[0]:"左高右低   ·   单击选择一位";
        i.T(title,x+1,y+3,11.4,tapped?MapPick:Sub,true,0,w);
        i.L(x,y+24,x+w,y+24,Line2);return y+27;
    }
}

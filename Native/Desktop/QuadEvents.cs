using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void QuadTimingMenu(){
        Stop();
        if(quad is not {} q)return;
        PickTiming(corner=>{
            CloseSheet();
            if(quad!=q)return;
            q.Main.Wave=null;q.Main.Corner=corner;q.Main.UserDelay=true;
            QuadEventStart(false);
        });
    }
    void QuadEventStart(bool locate=true){
        if(quad is not {} q)return;
        Stop();
        var m=q.Main;
        if(!m.S.HasPrevious){Notify("先推进一拍或一个时钟沿，再展开这段传播。");return;}
        if(!m.UserDelay&&m.Corner<0)m.Corner=0;
        if(m.Corner>=0&&!GetDelays(m))return;
        try{
            var w=new Propagation(m.S,m.Corner>=0?m.Timing:null,Math.Max(0,m.Corner));
            if(w.Count==0){Notify("这一边沿没有可回放的网表变化。");return;}
            q.Source??=new(m.S);
            int n=q.Inside.Net;
            int drive=locate&&n>=2?w.FindDrive(n,0,1):-1;
            w.Seek(drive);
            if(locate&&drive<0&&m.Cell>=0){int local=w.FindLocal(m.Cell,1);w.Seek(local<w.Count-1?local:0);}
            // A selected edge is a read-only view of the same two clock
            // samples. Do not substitute a transient vector into the CPU.
            if(m.Cell>=0&&m.Mos<0)m.Select(m.Cell,q.Inside.Mos,n);
            m.Wave=w;m.AutoPick=following=false;q.Trace=TraceView.Toggle;
            m.Trace=q.Trace;
            QuadEventRefresh();
        }catch(Exception ex)when(ex is InvalidDataException or ArgumentException or InvalidOperationException){
            if(App.Testing)throw;
            Notify("此段传播不可用  ·  "+ex.Message);
        }
    }
    void QuadEventRefresh(){
        QuadSync();SetToolbar();scene.InvalidateVisual();liveBar.InvalidateVisual();
    }
    void QuadEventStep(int direction,bool local){
        if(quad is not {} q)return;
        Stop();
        if(q.Main.Wave==null){QuadEventStart(false);return;}
        var w=q.Main.Wave;
        int to=local?w.FindLocal(q.Inside.Cell,direction):w.Index+direction;
        w.Seek(to);QuadEventRefresh();
    }
    void QuadEventRibbon(Ink i,QuadSet q,double y,bool dense){
        var m=q.Inside;var w=m.Wave;
        if(w==null)return;
        string label=w.Timed?w.Timing!.Header.Corners[w.Corner].Short:"等门延时";
        double l=7,r=i.W-7;
        i.Rect(l,y,i.W-14,39,"#111F2C",5,Line);
        void Button(string text,string id,double width,string tip,Action action,bool right=false,string color=Sub){
            double x=right?r-width:l;
            var rect=new Rect(x+2,y+4,width-4,31);
            if(i.Over(rect))i.Rect(rect.X,rect.Y,rect.Width,rect.Height,Lift,4,Line2);
            i.T(text,x+width/2,y+10,12.3,color,true,0,width-5,.5);
            i.Target(rect,"quad-event-"+id,action,tip,caption:text);
            if(right)r-=width;else l+=width;
        }
        Button(w.Timed?(dense?"SDF":label):"δ","corner",dense?51:140,"数字传播模型与九组时序角 · D",QuadTimingMenu,false,Ice);
        Button("上次","last",47,"所选门的上一次输入到达或输出变化 · Shift+[",()=>QuadEventStep(-1,true));
        Button("‹","back",33,"上一个事件组 · [",()=>QuadEventStep(-1,false));
        Button("›","step",33,"下一个事件组 · ]",()=>QuadEventStep(1,false));
        Button("下次","next",47,"所选门的下一次输入到达或输出变化 · Shift+]",()=>QuadEventStep(1,true));
        if(w.Timed)Button("时差","example",52,"找一条有明确互连延时、只翻转一次的活动数据网",()=>QuadShowGap(q),true,Ice);
        Button("稳态","close",56,"返回同一时钟的稳定值，不会再次提交",()=>{q.Main.Wave=null;QuadEventRefresh();},true,Mint);
        Button("末端","end",49,"跳至收敛时刻",()=>{w.Seek(w.Count-1);QuadEventRefresh();},true);
        Button("起点","begin",49,"回到边沿之前",()=>{w.Seek(-1);QuadEventRefresh();},true);
        int net=m.Net;
        int past=net>1?w.FindDrive(net,w.Index,-1):-1;
        if(w.Timed&&m.Chip is {} selected&&net>1&&i.W>900&&selected.M.InPins.Any(pin=>selected.PinNet(pin)==net&&m.Local(selected)[pin]!=m.V[net])){
            Button("到达","arrive",52,"定位该接收端的下一次翻转",()=>{
                int entry=w.Index;var actual=m.Local(selected);
                int target=selected.M.InPins.First(pin=>selected.PinNet(pin)==net&&actual[pin]!=m.V[net]);
                while(w.Index<w.Count-1){
                    w.Seek(w.FindLocal(selected.Index,1));
                    if(m.Local(selected)[target]!=actual[target]){QuadEventRefresh();return;}
                }
                w.Seek(entry);QuadEventRefresh();Notify("此接收脚在后续采样中没有翻转。");
            },true,Mint);
        }
        if(past>=0&&i.W>960){
            Button("回溯","cause",53,"追溯所选网络最近一次发布的输入事件",()=>EventChain(q.Main,w,net,past),true,Gold);
        }
        if(i.W>1160&&q.Inside.Chip?.M.Mos.Length>0)Button("复演","live",49,"查找这只管的导通、截止条件并复演 · F4",ActivationDialog,true,Mint);
        if(i.W>1030)Button("波形","scope",49,"比较物理线网、接收端和局部开关解 · F6",()=>ScopeDialog(),true,Ice);
        string at=w.Index<0?"沿前":Points(w);
        i.T(at,l+7,y+10,12.4,Gold,true,1,dense?76:91);
        l+=dense?86:106;
        if(!dense){i.T($"{w.Index+1:N0} / {w.Count:N0}",r-9,y+11,11.8,Dim,false,1,119,1);r-=131;}
        l+=6;r-=8;
        if(r<l+20)return;
        double X(int n)=>l+(r-l)*(n+1)/w.Count;
        i.L(l,y+20,r,y+20,Line2,3);
        i.L(l,y+20,X(w.Index),y+20,Ice,3);
        if(net>1){
            for(int k=w.FindDrive(net,0,1);k>=0;k=w.FindDrive(net,k+1,1)){
                double x=X(k);int index=k;
                i.L(x,y+11,x,y+29,Gold,1.5);
                var target=new Rect(x-4,y+4,8,31);
                i.Target(target,"quad-fire-"+index,()=>{w.Seek(index);QuadEventRefresh();},
                    m.D.Nets[net]+"   "+(w.Timed?w.TimeAt(index)+" ps":"δ "+w.TimeAt(index)));
            }
        }
        i.Circle(X(w.Index),y+20,5.2,Mint,Pane,1.5);
        int pieces=Math.Clamp((int)((r-l)/3),12,240);
        for(int j=0;j<pieces;j++){
            double x=l+j*(r-l)/pieces;
            int g=(int)Math.Round((j+.5)/pieces*w.Count)-1;
            var rect=new Rect(x,y+3,(r-l)/pieces+.1,33);
            // Keep exact output markers on top of the coarse seek bar.
            if(i.Surface!=null)i.Surface.Zones.Insert(0,new(rect,"quad-seek-"+j,()=>{w.Seek(g);QuadEventRefresh();},
                "按事件组定位到 "+(g+1)+" / "+w.Count));
        }
    }
    // Prefer a singly switching EX (or currently focused) data net so
    // launch and reception have an unambiguous one-to-one interpretation.
    readonly record struct ArrivalExample(int Net,int Group,int Instance,int Pin,int Ps);
    ArrivalExample? QuadArrival(QuadSet q){
        var m=q.Inside;
        if(m.Wave is not {Timed:true} w||w.Timing is not {} timing)return null;
        ArrivalExample? best=null;int bestScore=-1;
        for(int n=2;n<w.Flips.Length;n++){
            int producer=m.D.Driver[n];
            if(producer<0||m.S.WireOf[n]<0||w.Flips[n]!=1||m.S.Depend[n]==0||n==m.S.ClockPort)continue;
            bool rise=m.S.Signals[n]!=0;
            foreach(var load in timing.Loads[n]){
                var c=m.D.Chips[load.Instance];int pin=c.M.InPins[load.Bit];
                if(c.M.Sequential||c.M.Name.Contains("buf")||m.S.Stages[load.Instance]==0)continue;
                int ps=timing.Arc[w.Corner][load.Row].Wire(rise);
                if(ps==0)continue;
                int score=(Flow.Primary(m.S.Stages[load.Instance])?100000:0)+ps;
                if(score<=bestScore)continue;
                bestScore=score;best=new(n,w.LastChange[n],load.Instance,pin,ps);
            }
        }
        return best;
    }
    void QuadShowGap(QuadSet q){
        if(q.Main.Wave is not {Timed:true} w||QuadArrival(q) is not {} t){
            Notify("这次没有找到只翻转一次且互连延迟大于零的活动数据网。");return;
        }
        w.Seek(t.Group);QuadChoose(t.Instance,net:t.Net);q.Diagram=false;
        QuadEventRefresh();
    }
    static string QuadPinLevel(Micro m,Placement c,int pin){
        if(m.Wave is not {Timed:true}||!c.M.InPins.Contains(pin))return QuadLevel(m,c.PinNet(pin));
        int before=m.Local(c,true)[pin],after=m.Local(c)[pin];
        return before==after?after.ToString():before+"→"+after;
    }
    static string QuadEventSummary(QuadSet q){
        var m=q.Inside;
        if(m.Wave is not {} w)return "";
        string action=w.Index<0?"边沿发起前":$"{w.Waves[w.Index].Length} 网发布，{w.ChangedCells} 单元收信";
        if(w.Index>=0&&!w.Timed)action=w.Waves[w.Index].Length+" 网翻转";
        if(!w.Timed||m.Chip is not {} c||w.Index<0)return action;
        bool same=w.Index+1<w.Count&&w.Times[w.Index]==w.Times[w.Index+1]||w.Index>0&&w.Times[w.Index]==w.Times[w.Index-1];
        if(same)action+="    /    同一 ps 内按因果顺序分组";
        var pins=c.M.InPins.Where(k=>m.V[c.PinNet(k)]!=m.Local(c)[k]).ToArray();
        if(pins.Length==0)return action;
        int pin=pins.FirstOrDefault(t=>c.PinNet(t)==m.Net,pins[0]),n=c.PinNet(pin);
        int row=w.Timing!.First[c.Index]+Array.IndexOf(c.M.InPins,pin);
        int ps=w.Timing.Arc[w.Corner][row].Wire(m.V[n]==1);
        string time=ps==0?"此弧记作 0 ps，按因果顺序分组":$"互连弧 {ps} ps";
        return $"{m.D.Nets[n]} 驱动值 {m.V[n]}    /    {c.Name}.{c.M.Pins[pin]} 仍为 {m.Local(c)[pin]}    ·    {time}";
    }
}

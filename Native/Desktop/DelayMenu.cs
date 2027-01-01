using ChipLab.Silicon;
using System.Text.Json;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    readonly Dictionary<string,DelayAtlas> delayTables=[];
    bool GetDelays(Micro m){
        if(m.Timing!=null)return true;
        try{
            if(!delayTables.TryGetValue(m.D.Key,out var a)){
                string path=Path.Combine(App.Data,"Silicon",m.D.Key+".delay.gz");
                a=new DelayAtlas(m.D,path);
                delayTables.Add(m.D.Key,a);
            }
            m.Timing=a;return true;
        }catch(Exception ex)when(ex is IOException or InvalidDataException or JsonException){
            if(App.Testing)throw;
            Notify("时序索引不可用  ·  "+ex.Message);return false;
        }
    }
    static string Points(Propagation w)=>w.Timed?$"{w.TimePs:N0} ps":$"δ {w.Index+1}";
    void ChooseTime(Micro m,int corner){
        Stop();CloseSheet();
        m.Corner=corner;m.UserDelay=true;m.Wave=null;
        if(m.S.HasPrevious){
            DieStep(1);
            if(m.Wave!=null)m.Wave.Seek(-1);
        }else Notify("已选传播模型。先推进一个时钟或边沿。");
        Sync();
    }
    void TimingMenu()=>PickTiming(null);
    void PickTiming(Action<int>? onChoose){
        void Choose(Micro m,int corner){if(onChoose!=null)onChoose(corner);else ChooseTime(m,corner);}
        var m=Glass;if(m==null||!GetDelays(m))return;
        var doc=Sheet("观察信号传播","重放上一边沿的数字事件，不会再次提交指令。点选一种模型可回到传播起点。",734,750);
        if(m.D.Storage.Length>0)SheetLink(doc,"时钟采样    /    F2","逐只核对本地时钟与实际到达的 D。含主存输入早到实验。",()=>{CloseSheet();SamplingDialog();},false,"time");
        if(m.Cell>=0&&m.S.HasPrevious)SheetLink(doc,"数字示波器    /    F6","比较当前标准单元的驱动、到达、输出和局部开关解。可导出 VCD。",()=>{CloseSheet();ScopeDialog();},false,"time");
        SheetLink(doc,"δ  ·  等门延时","每一级标准单元走一步。适合逐位观察进位链和组合逻辑。δ 没有物理时间单位。",()=>Choose(m,-1),m.Corner<0);
        SectionLabel(doc,"SDF  ·  提取互连与标准单元延时");
        doc.Children.Add(Para("触发器的值按已验证结果锁定，各自根据实际时钟树和 CLK → Q 延时发起。以 CLCLK 为零，非时钟输入沿用本设计 SDC 最早到达条件 +2.50 ns。它是接口假设，未模拟板外电路。时序弧取 SDF 三元组的典型项，同一引脚对有多条弧时取对应极性较大值。",12.8,Sub).Margin(0,6));
        foreach(int i in new[]{0,8,4,1,2,3,5,6,7}){
            var c=m.Timing!.Header.Corners[i];
            SheetLink(doc,c.Name+"    ·    "+c.Rc,c.Id+$"     /     {c.IoPaths:N0} 条单元弧    ·    {c.Interconnects:N0} 条互连弧",()=>Choose(m,i),i==m.Corner);
        }
        SectionLabel(doc,"使用边界");
        DocLine(doc,"模型","组合门按惯性延时消除未发布的窄脉冲。接收端按互连弧送达，早发晚到的事件不会覆盖已到达的新值。零时间弧保留原值。");
        DocLine(doc,"局部开关","MOS 用当前到达引脚和已发布的 Q 求静态开关解。处于传播过程中时，局部解的输出和驱动网已发布的电平可以不同。未计算模拟电压曲线。");
        DocLine(doc,"稳态核验","每段都核对全部驱动端与负载端的终值。数据用来解释传播次序和时间量级。建立、保持与时钟约束另见 STA 报告。");
    }
    void TimingInspector(Micro m,Propagation w){
        Section(w.Timed?"SDF   /   "+m.Timing!.Header.Corners[m.Corner].Short:"门级传播   /   等门延时");
        Pair("当前进度",Points(w)+$"  ·  {w.Index+1}/{w.Count}",Mint);
        EventProbe(m,w);
        Pair("本步驱动翻转",w.Index<0?"输入变化前":w.Waves[w.Index].Length+" 个线网",Ice,false);
        if(w.Timed){
            Pair("本步局部变化",w.ChangedCells+" 个实例",Ice,false);
            Pair("末次事件",$"{w.LastTime:N0} ps",Sub);
            Pair("抑制 / 零弧",w.Cancelled+" / "+w.ZeroArcs,Dim,true,"被抑制的过期事件、实际用到的零延时单元弧");
            if(w.Index>=0){
                var events=w.ActiveCells().Take(17).ToArray();
                if(events.Length is >0 and <=16){
                    int live=events[0];
                    Pair("事件定位",m.D.Chips[live].Name,Mint,true,"青圈标出发生变化的实际单元，点击放大首个实例",()=>EnterMicro(live));
                }
            }
            if(m.Cell>=0)Dual("‹  本单元上次","本单元下次  ›",()=>{w.Seek(w.FindLocal(m.Cell,-1));Sync();},()=>{w.Seek(w.FindLocal(m.Cell,1));Sync();});
        }
        Pair("全程多次翻转",w.GlitchNets+" 个线网",Gold,false);
        TextLine(w.Timed?$"局部数字估计。引脚显示到达值，线路显示驱动端值。单元内按当前引脚解静态开关，非时钟输入在 {w.InputDelayPs} ps 发起。":"每过一级组合门推进一个 δ，端口和 Q 同步发起。δ 没有实际时间单位。");
        Dual("回到起点","结束回放",()=>{w.Seek(-1);Sync();},()=>{m.Wave=null;Sync();});
        Op("切换传播模型与时序角",TimingMenu,"time");
        if(w.Timed&&m.Chip is Placement c){
            var t=m.Timing!;
            if(c.M.Sequential)Pair("时钟到达",t.ClockAt[m.Corner][m.Cell]+" ps",Lilac);
            Section("到达值   /   上升、下降延时");
            foreach(var (j,pin) in c.M.InPins.Index()){
                var d=t.Arc[m.Corner][t.First[m.Cell]+j];
                string name=c.M.Pins[pin];
                Pair(name+"   "+Electrodes(m,c,pin),d.WireLabel+" ps",Ice,true,"实际接收引脚的互连延时");
                if(d.CellUp!=65535||d.CellDown!=65535)Pair(name+" → "+c.M.Output[0],d.GateLabel+" ps",Sub);
            }
        }
    }
    void EventStrip(Ink i,Micro m,Propagation w,double y){
        const double h=52;
        i.Rect(0,y,i.W,h,"#0F1B25");i.L(0,y,i.W,y,Line);
        var x=i.W<560?92:123;
        var width=Math.Max(10,i.W-x-24);
        int bins=(int)Math.Max(1,Math.Min(width/3,w.Count));
        var a=new int[bins];var b=new int[bins];
        double At(int j)=>j<0?0:w.Timed&&w.LastTime>0?(double)w.Times[j]/w.LastTime:(j+1.0)/w.Count;
        int max=1;
        for(int j=0;j<w.Count;j++){
            int k=Math.Clamp((int)(At(j)*bins),0,bins-1);
            foreach(var e in w.Waves[j])if(e.After==1)a[k]++;else b[k]++;
            max=Math.Max(max,Math.Max(a[k],b[k]));
        }
        i.T(Points(w),12,y+6,13.2,Mint,true,1,x-15);
        i.T(w.Timed?"SDF  /  估算":"等门延时",12,y+26,11.4,Dim,false,0,x-15);
        int q=m.Chip==null?-1:m.Cell;
        for(int k=0;k<bins;k++){
            double dx=width/bins,cx=x+k*dx;
            double up=Math.Sqrt((double)a[k]/max)*19,dn=Math.Sqrt((double)b[k]/max)*19;
            if(a[k]>0)i.Rect(cx,y+25-up,Math.Max(1,dx-1),up,Alpha(Gold,.86));
            if(b[k]>0)i.Rect(cx,y+27,Math.Max(1,dx-1),dn,Alpha(Ice,.86));
        }
        if(q>=0&&m.Chip is Placement c){
            foreach(int pin in c.M.OutPins){
                int net=c.Nets[pin];
                if(net>=0&&w.LastChange[net]>=0){
                    double px=x+At(w.LastChange[net])*width;
                    i.Circle(px,y+26,3.4,Lilac);
                }
            }
        }
        i.L(x,y+26,x+width,y+26,Line2);
        double line=x+width*At(w.Index);
        i.L(line,y+4,line,y+48,Mint,1.45);i.Circle(line,y+26,3.4,Mint);
        var hit=new Rect(x-6,y,width+12,h);
        i.Target(hit,"path-time",()=>{
            double u=Math.Clamp((i.Pointer.X-x)/width,0,1);
            if(w.Timed)w.SeekTime((int)Math.Round(u*w.LastTime));else w.Seek((int)Math.Round(u*w.Count)-1);
            Sync();
        },"点击跳到相应时刻。橙色为上升，蓝色为下降，按事件数的平方根绘制。紫点标出所选输出的末次翻转。");
    }
}

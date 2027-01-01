using ChipLab.Silicon;
using Microsoft.Win32;
using System.Text;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    void SamplingDialog(int corner=-1,int select=-1){
        Stop();
        var m=Glass;
        if(m==null||!RealLayer&&!quadOpen||m.D.Storage.Length==0||!m.S.HasPrevious||!m.S.F.High||m.S.F.Falling){
            var note=Sheet("时钟到达时，触发器读到了什么？",
                "选择包含触发器的版图，按 F9 走到上升沿。这里按真实时钟树分别记录每个 CLK 和 D 引脚的到达时间。",750);
            if(m!=null&&(RealLayer||quadOpen)&&m.D.Storage.Length>0&&!C.End)
                SheetLink(note,"采集下一上升沿","将当前实验向前推进至下一次上升沿。可以用 Shift + F9 回退。",()=>{
                    CloseSheet();Run(()=>{if(F.High)OneEdge();OneEdge();});
                    if(F.High)SamplingDialog();
                });
            if(m!=null&&m.D.Storage.Length>0&&m.Ports!=null&&(quadOpen||RealLayer))
                SheetLink(note,"只看时钟树","查看九组延时数据，不推进当前程序。",()=>ClockExplorer());
            if(m?.Ports!=null&&(RealLayer||quadOpen))
                SheetLink(note,"静态时序路径","逐段查看门与互连，计算建立、保持与复位裕量。",()=>StaticExplorer());
            BankExercise(note);return;
        }
        if(!GetDelays(m))return;
        try{
            int k=corner>=0?corner:m.UserDelay&&m.Corner>=0?m.Corner:0;
            var wave=new Propagation(m.S,m.Timing,k);
            var early=new Propagation(m.S,m.Timing,k,0);
            var strict=wave.SampleClocks();var outside=early.SampleClocks().ToDictionary(r=>r.Instance);
            if(strict.Length!=m.D.Storage.Length||strict.Any(q=>outside[q.Instance].ClockPs!=q.ClockPs))
                throw new InvalidDataException("两组实验没有使用同一时钟树");
            var ordered=strict.OrderBy(r=>r.Matches).ThenBy(r=>outside[r.Instance].Matches)
                .ThenBy(r=>r.NextD-r.ClockPs??int.MaxValue).ThenBy(r=>r.Instance).ToArray();
            int target=select!=-1?select:m.Cell;
            int chosen=Math.Max(0,Array.FindIndex(ordered,v=>v.Instance==target));
            int failures=strict.Count(v=>!v.Matches),other=outside.Values.Count(v=>!v.Matches);
            int shifts=outside.Values.Count(v=>v.PreviousD.HasValue);
            var d=m.D;
            var root=Sheet("时钟采样    /    "+d.Key.ToUpperInvariant()+"    ·    第 "+F.ClockCount+" 拍","",1072,855);
            var top=GridOf([-1,0],[0]);
            top.Add(Para($"{m.Timing!.Header.Corners[k].Id}    ·    参考时钟 0 ps    ·    {strict.Length:N0} 个本地时钟引脚",13.3,Ice));
            top.Add(Btn("导出所有采样",Save),1);root.Children.Add(top);
            var metrics=GridOf([-1,-1,-1],[0]);
            void Score(int j,string label,string value,string color){
                var box=new StackPanel();
                box.Children.Add(Txt(label,12.5,Sub,true));box.Children.Add(Txt(value,17.6,color,true).Margin(0,6));
                metrics.Add(Box(box,"#0D161F",Line,7,new(13,11,12,10)).Margin(j==0?0:4,0,j==2?0:4,0),j);
            }
            Score(0,"按 SDC 到达    ·    采样一致",$"{strict.Length-failures:N0} / {strict.Length:N0}",failures>0?Red:Mint);
            Score(1,"同时到达    ·    不符或同刻",$"{other:N0} 个",other>0?Gold:Mint);
            Score(2,"时钟最早至最晚",$"{strict.Min(v=>v.ClockPs):N0} ～ {strict.Max(v=>v.ClockPs):N0} ps",Ice);
            root.Children.Add(metrics.Margin(0,8,0,11));
            var strip=GridOf([0,-1,0],[0]);
            var focus=Txt("",14,Mint,true);focus.HorizontalAlignment=HorizontalAlignment.Center;
            var pathText=Para("",12.6,Sub);
            var chart=new Sketch{Height=210,InvalidateOnMove=false};
            var readout=Para("",13.2,Bright);var note=Para("",12.9,Gold);
            LeafCapture At()=>ordered[chosen];
            Placement Current()=>d.Chips[At().Instance];
            EdgeScope Scope(bool neg){
                var c=Current();
                int fet=Array.FindIndex(c.M.Mos,t=>t.Gate==c.M.D);
                return new EdgeScope(neg?early:wave,c.Index,Math.Max(fet,0));
            }
            strip.Add(Btn("上一只",()=>Pick(chosen-1),"back"));strip.Add(focus,1);strip.Add(Btn("下一只",()=>Pick(chosen+1),"right"),2);
            root.Children.Add(strip);root.Children.Add(pathText.Margin(0,5,0,8));
            root.Children.Add(chart);root.Children.Add(readout.Margin(0,8,0,6));root.Children.Add(note.Margin(0,3,0,6));
            var tools=new WrapPanel();root.Children.Add(tools.Margin(0,3,0,2));
            void Button(string title,Action tap,bool highlight=false)=>tools.Children.Add(Btn(title,tap,accent:highlight).Margin(0,3,6,1));
            Button("定位触发器",Jump,true);
            if(m.Ports!=null)Button("查看时钟树",()=>ClockExplorer(At().Instance,k,true,m));
            if(m.Ports!=null)Button("静态路径",()=>StaticExplorer(k,m));
            if(other>0)Button("跳到采样差异",()=>Pick(Array.FindIndex(ordered,x=>!outside[x.Instance].Matches)));
            if(strict.Any(t=>t.NextD!=null))Button("最近的 D 翻转",()=>Pick(Array.FindIndex(ordered,x=>x.Instance==strict.Where(t=>t.NextD!=null)
                .MinBy(t=>t.NextD!.Value-t.ClockPs).Instance)));
            Button("标准输入波形",()=>PlotCell(m,Scope(false)));
            Button("超界输入波形",()=>PlotCell(m,Scope(true)));
            if(HasRc(m)){
                Button("重算标准条件",()=>LocalMeasure(m,Scope(false)));Button("重算超界条件",()=>LocalMeasure(m,Scope(true)));
            }
            var corners=new WrapPanel();
            foreach(var (ix,v) in m.Timing.Header.Corners.Index()){
                int next=ix;
                corners.Children.Add(Btn(v.Short,()=>SamplingDialog(next,At().Instance),accent:k==next).Margin(0,3,5,1));
            }
            root.Children.Add(corners.Margin(0,2));
            root.Children.Add(Para($"第一组让片外数据在参考时钟后 {wave.InputDelayPs:N0} ps 到达芯片端口。第二组提前至 0 ps，超出了设计约束，在 {shifts:N0} 个 D 引脚上出现了早于本地时钟的变化。两组使用同一版图、状态、SDF 和时钟树。",12.6,Sub).Margin(0,8));
            root.Children.Add(Para("图中是接收端数字事件。采样值按本地 CLK 上升沿前的 D 和复位电平独立读出，与架构模型预期的 Q 比较。同皮秒变动标为不确定。这里的间隔不等于 STA 保持裕量，错误采样不写回正在运行的 CPU。",12.4,Dim).Margin(0,4));
            BankExercise(root);
            Pick(chosen);

            void Pick(int n){
                chosen=(n+ordered.Length)%ordered.Length;
                var a=At();var b=outside[a.Instance];var c=Current();
                var x=Scope(false);var y=Scope(true);
                focus.Text=$"{c.Name}    /    {c.M.Name}    ·    本地 CLK  ↑ {a.ClockPs:N0} ps    ·    {chosen+1:N0} / {ordered.Length:N0}";
                pathText.Text=PathLabel(m,c.Index)+"    ·    D = "+d.Nets[c.Nets[c.M.D]]+"    ·    Q = "+d.Nets[c.Nets[c.M.OutPins[0]]];
                static string Read(LeafCapture z)=>z.Ambiguous?"同刻，未知":z.Sampled.ToString();
                readout.Text=$"预期 Q = {a.Expected}    ·    标准条件读出 {Read(a)}    ·    超界条件读出 {Read(b)}    ·    复位 {(a.Enable==0?"生效":"未生效")}";
                static string Gap(LeafCapture v){
                    int? gap=v.PreviousD.HasValue&&v.NextD.HasValue?
                        v.ClockPs-v.PreviousD.Value<=v.NextD.Value-v.ClockPs?v.PreviousD:v.NextD:v.PreviousD??v.NextD;
                    if(gap==null)return "D 未变化";
                    int delta=gap.Value-v.ClockPs;
                    return delta==0?"D 与 CLK 同时变化":$"D 在 {gap:N0} ps 变化，比 CLK {(delta<0?"早":"晚")} {Math.Abs(delta):N0} ps";
                }
                note.Text="标准    "+Gap(a)+"    /    超界    "+Gap(b);
                chart.Draw=i=>SamplingPlot(i,x,y,a,b);
                chart.InvalidateVisual();
            }
            void Jump(){
                int id=At().Instance;int mos=Scope(false).Offset;CloseSheet();
                if(quadOpen)QuadChoose(id,mos);
                else PickChannel(d.Chips[id].FirstDevice+mos,true);
            }
            void Save(){
                var dlg=new SaveFileDialog{Filter="CSV|*.csv",FileName=$"{d.Key}-clock-{F.ClockCount}-{k}.csv",OverwritePrompt=true};
                if(dlg.ShowDialog(this)!=true)return;
                try{
                    using var stream=new StreamWriter(dlg.FileName,false,Encoding.UTF8);
                    stream.WriteLine("instance,master,input_ps,clk_ps,D,reset_B,captured,expected,coincident,prior_d_ps,next_d_ps,match");
                    foreach(var r in ordered)foreach(var (v,launch) in new[]{(r,wave.InputDelayPs),(outside[r.Instance],0)}){
                        var c=d.Chips[v.Instance];
                        stream.WriteLine($"{c.Name},{c.M.Name},{launch},{v.ClockPs},{v.D},{v.Enable},{v.Sampled},{v.Expected},{v.Ambiguous},{v.PreviousD},{v.NextD},{v.Matches}");
                    }
                }catch(Exception e)when(e is IOException or UnauthorizedAccessException){Sheet("采样表未写完",e.Message);}
            }
        }catch(Exception ex)when(ex is InvalidOperationException or ArgumentException or IOException or InvalidDataException){
            if(App.Testing)throw;
            Sheet("无法核对本地采样",ex.Message);
        }
    }

    void BankExercise(StackPanel root){
        if(!HasBank)return;
        SheetLink(root,"主存实验    /    为什么同一拍会采到另一个值？",
            "载入将重置独立 Cache 请求队列并执行首个上升沿，CPU 程序和进度保留。用 Bank 0 的 U000586 对照 0 ps 与 2,500 ps 到达。",()=>{
            CloseSheet();if(quadOpen)QuadClose();
            Switch(Mode.Cache);C.SetRequests(Computer.ExampleTrace);
            C.EdgeStep();OpenMacro("bank");Sync();
            if(Glass is {} b&&b.D.Key=="bank")SamplingDialog(0,b.D.ByName.GetValueOrDefault("U000586",-1));
        });
    }
    static void SamplingPlot(Ink i,EdgeScope a,EdgeScope b,LeafCapture good,LeafCapture risk){
        i.Rect(0,0,i.W,i.H,"#0A131C",7,Line);
        if(i.W<320)return;
        var master=a.Cell.M;
        static int Pin(EdgeScope x,int n)=>Array.FindIndex(x.Channels,z=>z.Kind=="pin"&&z.Node==n);
        int clk=Pin(a,master.Clock),d=Pin(a,master.D);
        var end=a.Samples.Concat(b.Samples).Select(s=>s.Stamp).Append(1).Max();
        double left=106,right=i.W-87;
        double X(double ps)=>left+(right-left)*ps/(end*1.08);
        int steps=Math.Max(2,(int)((right-left)/92));
        double raw=end*1.08/steps;
        double unit=Math.Pow(10,Math.Floor(Math.Log10(raw)));
        double step=unit*(raw/unit>5?10:raw/unit>2?5:raw/unit>1?2:1);
        i.T("接收端",14,12,12,Sub,true);i.T("采样",i.W-42,12,12,Sub,true,0,65,.5);
        for(double p=0;p<=end*1.08;p+=step){
            double x=X(p);
            i.L(x,32,x,179,Line,.8);
            i.T((p*.001).ToString("0.###")+" ns",x,12,11.1,Sub,false,1,77,.5);
        }
        double crossing=X(good.ClockPs);
        void Row(int n,string name,EdgeScope scope,int pin,string color,string sample){
            double mid=55+50*n;
            i.T(name,14,mid-9,13,color,true);
            i.T(sample,i.W-42,mid-10,15,color,true,1,72,.5);
            i.L(9,mid+25,i.W-11,mid+25,Line,.7);
            double x=left;
            int bit=scope.Samples[0].Levels[pin];
            double Y(int value)=>mid+12-24*value;
            double val=Y(bit);
            foreach(var ev in scope.Samples.Skip(1)){
                if(!ev.Changed.Contains(pin))continue;
                double t=X(ev.Stamp);int change=ev.Levels[pin];
                i.L(x,Y(bit),t,Y(bit),color,1.9);
                i.L(t,Y(bit),t,Y(change),color,1.9);
                if(ev.Stamp<good.ClockPs)val=Y(change);
                bit=change;x=t;
            }
            i.L(x,Y(bit),right,Y(bit),color,1.9);
            if(n>0)i.Circle(crossing,val,4.2,color,Bg,1.25);
        }
        i.L(crossing,32,crossing,182,"#CCECCA8F",1.3);
        Row(0,"本地 CLK",a,clk,Ice,"↑");
        Row(1,"D  标准",a,d,Mint,good.Ambiguous?"?":good.Sampled.ToString());
        Row(2,"D  超界",b,d,risk.Matches?Lilac:Gold,risk.Ambiguous?"?":risk.Sampled.ToString());
        i.T(good.ClockPs.ToString("N0")+" ps",crossing,185,12,Gold,true,1,91,.5);
    }
}

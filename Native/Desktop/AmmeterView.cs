using ChipLab.Silicon;
using Microsoft.Win32;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    Task terminalJob=Task.CompletedTask;
    TerminalCapture? lastMeter;
    static string Amps(double a){
        var (scale,label)=Math.Abs(a) switch{
            >=1e-3=>(1e3,"mA"),>=1e-6=>(1e6,"µA"),>=1e-9=>(1e9,"nA"),
            >=1e-12=>(1e12,"pA"),_=>(1e15,"fA")};
        return (scale*a).ToString("0.000")+" "+label;
    }
    void CurrentDialog(Micro m,LocalCapture trace,int selected){
        var page=Sheet("测量四端电流    /    "+trace.Model.Driver,
            "在每只 MOS 的四个端子串入理想零伏电流表，重新求解并比较原始电压。",660);
        page.Children.Add(new ProgressBar{IsIndeterminate=true,Height=4,BorderThickness=new(0),Background=B(Line),Foreground=B(Mint)});
        var token=transientCancel=new CancellationTokenSource();var active=overlay;
        terminalJob=Measure();
        async Task Measure(){
            try{
                var reading=await TerminalCapture.Run(trace,token.Token);
                if(token.IsCancellationRequested||active!=overlay)return;
                transientCancel=null;
                if(App.Testing)lastMeter=reading;
                CurrentWindow(m,reading,selected);
            }catch(Exception e)when(e is OperationCanceledException or IOException or InvalidOperationException or
                ArgumentException or OverflowException or InvalidDataException or System.ComponentModel.Win32Exception or UnauthorizedAccessException){
                if(token.IsCancellationRequested||active!=overlay)return;
                if(App.Testing)throw;
                transientCancel=null;
                var trouble=Sheet("未得到电流读数",e is OperationCanceledException?"本地瞬态求解超时。":e.Message,694);
                SheetLink(trouble,"返回原始电压","保留首轮求解的数据。",()=>LocalResults(m,trace,selected));
            }finally{
                if(transientCancel==token)transientCancel=null;token.Dispose();
            }
        }
    }
    void CurrentWindow(Micro m,TerminalCapture t,int device){
        var w=t.Model;var c=w.Cell;var a=t.Measured;
        var tabs=Sheet("四端电流    /    "+w.Driver,"",1152,907);
        var head=GridOf([-1,0,0],[0]);var text=Para("",13.5,Ice);
        head.Add(text);head.Add(Btn("原始电压",()=>LocalResults(m,t.Baseline,device),"back").Margin(0,0,6),1);
        head.Add(Btn("在版图定位",Jump,"probe",accent:true),2);tabs.Children.Add(head);
        var detail=GridOf([-1.3,13,-1],[0]);
        var map=new Sketch{Height=201,InvalidateOnMove=true};detail.Add(map);
        var probe=new Sketch{Height=201,InvalidateOnMove=false};detail.Add(probe,2);
        tabs.Children.Add(detail.Margin(0,9,0,8));
        var buttons=new WrapPanel();tabs.Children.Add(buttons);
        var graph=new Sketch{Height=272,InvalidateOnMove=false};
        var meter=Para("",12.9,Bright);
        var slider=new Slider{Minimum=0,Maximum=a.Count-1,TickFrequency=1,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,SmallChange=1,LargeChange=30};
        var bounds=c.Bounds.Expand(85);
        double scale=Math.Min(1630d/bounds.Width,770d/bounds.Height);
        var view=new Lens(m.D,new((int)Math.Ceiling(scale*bounds.Width),(int)Math.Ceiling(scale*bounds.Height),bounds.Left,bounds.Top,scale),Films.Local);
        var photo=Optics.Image(view);
        int cursor=t.SupplyPeak;
        string[] titles=["D  漏","G  栅","S  源","B  体","VDD"];
        string[] colors=[Gold,Ice,Mint,Lilac,"#F5877F"];
        double left=a.Time[0],right=a.End;
        TerminalGroup group=t.Groups[device];
        var peaks=new int[5];
        double Current(int k,int j)=>k==4?t.Supply[j]:group.Currents[k][j];
        void Refresh(){
            text.Text=$"{c.M.Name}    ·    {w.Corner.Id}    ·    {c.M.Mos.Length} 只 MOS    ·    {w.Tree.Edges.Length} R    ·    输入 +{w.Scope.Wave.InputDelayPs} ps";
            slider.Value=cursor;
            meter.Text=$"t = {t.Time[cursor]:0.000} ps    ·    电源 {Amps(t.Supply[cursor])}    ·    累计 {t.EnergyFj[cursor]:0.000} fJ    ·    样本 {cursor+1:N0} / {a.Count:N0}    ·    "+(group.Shared?$"并联 {group.Lines.Length} 指合计":"单只器件");
            map.InvalidateVisual();probe.InvalidateVisual();graph.InvalidateVisual();
        }
        void Span(double first,double last){
            double span=Math.Clamp(last-first,60,a.End-t.Time[0]);
            left=Math.Clamp(first,t.Time[0],a.End-span);right=left+span;
            graph.InvalidateVisual();
        }
        void Go(int n,bool focus=false){
            cursor=Math.Clamp(n,0,a.Count-1);
            double ps=t.Time[cursor];
            if(focus)Span(ps-335,ps+410);
            else if(ps<left||ps>right){double d=(right-left)*.5;Span(ps-d,ps+d);}
            Refresh();
        }
        void Select(int j,bool peak=false){
            device=(j+t.Groups.Length)%t.Groups.Length;group=t.Groups[device];
            for(int k=0;k<4;k++)peaks[k]=group.Peak(k);
            peaks[4]=t.SupplyPeak;
            if(peak)Go(peaks[0],true);else Refresh();
        }
        void Action(string title,Action fn,string note="")=>buttons.Children.Add(Btn(title,fn,tip:note).Margin(0,1,6,6));
        Action("上一只",()=>Select(device-1));
        Action("下一只",()=>Select(device+1));
        Action("漏电流峰值",()=>Go(peaks[0],true),"跳到本组漏端绝对值最大处");
        Action("电源峰值",()=>Go(peaks[4],true));
        Action("最强响应",()=>{
            var pick=t.Groups.MaxBy(u=>Math.Abs(u.DrainAt(cursor)))!;
            Select(pick.DeviceId-c.FirstDevice);
        },"选择当前时刻漏端电流绝对值最大的沟道或等价组");
        Action("全时段",()=>Span(t.Time[0],a.End));
        Action("接线与误差",Notes);
        Action("导出 ZIP",Save);
        tabs.Children.Add(graph);tabs.Children.Add(meter.Margin(0,7));tabs.Children.Add(slider.Margin(3,5,3,2));
        var warning=Para($"{(t.Stable?"测量复核通过":"测量改变了解或超出容差")}    ·    最大电压偏差 {t.MaxPerturbation*1e6:0.###} µV    ·    四端电流和残差 {t.DeviceResidual:E2} A    ·    节点残差 {t.NodeResidual:E2} A",12.6,t.Stable?Mint:Red);
        tabs.Children.Add(warning.Margin(0,5,0,3));
        if(a.Differences.Count!=0||w.Scope.Wave.InputDelayPs==0)
            tabs.Children.Add(Para($"输入边界 +{w.Scope.Wave.InputDelayPs} ps    ·    数字首尾有 {a.Differences.Count} 项不符。测量误差检查只对比插表前后。",12.5,Gold).Margin(0,3));
        tabs.Children.Add(Para("点栅区选器件。金色表示流入漏端，蓝色表示流出，亮度按电流绝对值变化。四端均按流入 MOS 为正，包含充放电电流。VDD 单独按电源送出为正。",12.3,Sub).Margin(0,5));
        tabs.Children.Add(Para("点左侧名称定位峰值，点曲线或拖动游标，滚轮缩放。每行单独定标。功耗积分仅覆盖本单元电源端和当前记录窗口。",12.2,Dim).Margin(0,2));
        slider.ValueChanged+=(_,_)=>{int p=(int)Math.Round(slider.Value);if(p!=cursor)Go(p);};

        map.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            double ratio=Math.Min((i.W-22)/photo.Width,(i.H-34)/photo.Height);
            double x0=(i.W-photo.Width*ratio)/2,y0=24+(i.H-24-photo.Height*ratio)/2;
            i.T("GDSII    /    "+c.Name,13,7,12.4,Sub,true);
            i.T("ID   ·   "+Amps(group.DrainAt(cursor)),i.W-12,7,12.5,Gold,true,1,142,1);
            i.D.DrawImage(photo,new(x0,y0,photo.Width*ratio,photo.Height*ratio));
            foreach(var (j,v) in t.Groups.Index()){
                var b=c.DeviceBox(j);int id=j;double amps=v.DrainAt(cursor);
                var r=new Rect(x0+view.P.X(b.Left)*ratio,y0+view.P.Y(b.Top)*ratio,b.Width*scale*ratio,b.Height*scale*ratio);
                var tone=amps>=0?Gold:Ice;
                double intensity=Math.Clamp(Math.Abs(amps)/Math.Max(1e-14,t.PeakAmp),0,1);
                i.Rect(r.X,r.Y,r.Width,r.Height,Alpha(tone,.07+.91*Math.Sqrt(intensity)),0,Bg,2.3);
                i.Rect(r.X,r.Y,r.Width,r.Height,"",0,tone,1.05);
                if(group.Lines.Intersect(v.Lines).Any()||i.Over(r))i.Rect(r.X-2.8,r.Y-2.8,r.Width+5.6,r.Height+5.6,"",1,j==device?Bright:Mint,2.1);
                i.Target(r,"amp-t"+v.DeviceId,()=>Select(id),$"T{v.DeviceId}    {c.M.Mos[j].Type}    ·    {(v.Shared?"并联合计":"漏端")} {Amps(amps)}");
            }
        };
        probe.Draw=i=>{
            i.Rect(0,0,i.W,i.H,"#0F1A24",7,Line);
            var mos=c.M.Mos[device];
            i.T($"T{group.DeviceId}   {mos.Type}   ·   {mos.Id}",13,8,13.3,Mint,true);
            i.T(group.Shared?"并联等价组":"独立器件",i.W-12,8,12,Sub,true,0,111,1);
            for(int k=0;k<4;k++){
                int ch=group.Tags[k];double y=43+31*k;
                i.L(12,y-11,i.W-12,y-11,Line);
                i.T(titles[k],13,y-3,13,colors[k],true);
                i.T(c.M.Nodes[ch],62,y-3,12.4,Sub,false,1,Math.Max(25,i.W-270));
                i.T(a.Value(ch,cursor).ToString("0.000")+" V",i.W-135,y-3,12.8,Bright,false,1,85,1);
                i.T(Amps(Current(k,cursor)),i.W-12,y-3,12.8,colors[k],true,1,119,1);
            }
            i.T($"VDD 窗口能量    {t.EnergyFj[^1]:0.000} fJ",13,170,12.7,Ice,true);
        };

        const double label=148,reading=129;
        double Ps(double x)=>left+(right-left)*Math.Clamp((x-label)/Math.Max(1,graph.ActualWidth-label-reading),0,1);
        graph.Pan=(point,_)=>Go(a.At(Ps(point.X)));
        graph.Tap=(point,twice)=>Go(a.At(Ps(point.X)),twice);
        graph.Wheel=(point,delta)=>{
            double p=Ps(point.X);double z=Math.Pow(.78,delta);
            Span(p-(p-left)*z,p+(right-p)*z);
        };
        graph.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            double width=i.W-label-reading;
            if(width<=12)return;
            double X(double p)=>label+(p-left)*width/(right-left);
            double tick=Math.Pow(10,Math.Floor(Math.Log10((right-left)/Math.Max(1,width/95))));
            foreach(double f in new[]{1,2,5,10})if(tick*f/(right-left)*width>=84){tick*=f;break;}
            int from=Math.Max(0,a.At(left)-1),to=Math.Min(a.Count-1,a.At(right)+1);
            i.T("端口    /    满刻度",13,8,12,Sub,true);
            i.T("当前读数",i.W-14,8,12,Sub,true,0,100,1);
            for(double p=Math.Ceiling(left/tick)*tick;p<right+1e-6;p+=tick){
                double x=X(p);
                i.L(x,28,x,i.H-10,Line);
                i.T($"{(Math.Abs(p)<1e-6?0:p):0.##} ps",x,8,11.8,Dim,false,1,88,.5);
            }
            const double step=46;
            for(int k=0;k<5;k++){
                int row=k,peak=peaks[k];
                double y=53+step*k;
                double top=Math.Abs(Current(k,peak));
                double Y(double value)=>y-(top==0?0:19*value/top);
                var zone=new Rect(8,y-20,label-13,40);
                if(i.Over(zone))i.Rect(zone.X,zone.Y,zone.Width,zone.Height,Lift,5);
                i.T(titles[k],13,y-18,13,colors[k],true);
                i.T("± "+Amps(top),13,y+1,12.2,Sub,false,1,132);
                i.Target(zone,"amp-peak-"+k,()=>Go(peaks[row],true),$"定位绝对峰值    {t.Time[peak]:0.000} ps");
                i.T(Amps(Current(k,cursor)),i.W-11,y-8,12.7,colors[k],true,1,120,1);
                i.L(label,y,i.W-reading,y,Line2);
                i.Clip(new Rect(label,y-step*.5,width,step));
                var path=new StreamGeometry();
                using(var g=path.Open()){
                    g.BeginFigure(new Point(X(t.Time[from]),Y(Current(k,from))),false,false);
                    for(int n=from+1;n<=to;n++)g.LineTo(new(X(t.Time[n]),Y(Current(k,n))),true,false);
                }
                path.Freeze();i.D.DrawGeometry(null,Stroke(colors[k],1.6),path);
                i.Pop();
            }
            if(t.Time[cursor]>=left&&t.Time[cursor]<=right){
                double x=X(t.Time[cursor]);
                i.L(x,28,x,i.H-10,Bright,1.1);
                for(int k=0;k<5;k++){
                    double magnitude=Math.Abs(Current(k,peaks[k]));
                    i.Circle(x,53+step*k-(magnitude==0?0:19*Current(k,cursor)/magnitude),3.4,colors[k],Bg,1);
                }
            }
        };
        Select(device,true);

        void Jump(){
            CloseSheet();
            if(quadOpen)QuadChoose(c.Index,device);
            else PickChannel(c.FirstDevice+device,true);
        }
        void Notes(){
            var page=Sheet($"T{group.DeviceId}    /    测量依据",w.Driver+"    ·    "+w.Corner.Id,835);
            void Explain(string title,string body){
                page.Children.Add(Txt(title,14,Mint,true).Margin(0,12,0,3));
                page.Children.Add(Para(body,13.4,Sub));
            }
            var source=t.Taps.Where(x=>group.Lines.Contains(x.Line))
                .Select(x=>$"L{x.Line}    {x.Name}    →    X{x.Slot}    "+string.Join("   ",x.Nodes.Select((n,k)=>TerminalCapture.Electrodes[k]+"="+w.M.Nodes[n])));
            Explain("Magic 反提取记录与探头",string.Join("\n",source));
            Explain("方向与并联器件",
                "原始文件依照 Magic 的 D、G、S、B 排序，每个端口串联一只 0 V 理想电压源，正端接原网络。显示和 CSV 按版图器件记录重新对齐源漏。"+
                (group.Shared?$"当前 {group.Lines.Length} 个并联器件不可唯一配对，显示整组电流。":"所选栅区对应唯一的反提取语句。"));
            Explain("电流守恒",$"最大四端和残差 {t.DeviceResidual:E4} A。内部网络、输入和 VPWR 的最大残差 {t.NodeResidual:E4} A。核查上限 {TerminalCapture.AllowedKcl:E0} A。VPB 并入 VPWR，地和连接外部 RC 的输出端不参与节点残差统计。");
            Explain("插表前后",$"两轮分别取 {t.Baseline.Count:N0} 和 {a.Count:N0} 个样本，以两组时间点交叉比较共同时间范围内全部记录节点，最大电压偏差 {t.MaxPerturbation*1e6:0.####} µV，上限 {TerminalCapture.AllowedDrop*1e6:0} µV。仅偏差计算使用线性插值。");
            Explain("电源与能量",$"从 {t.Time[0]:0.##} 到 {t.Time[^1]:0.##} ps 对 VDD × 送入电流按实际步长做梯形积分。电源电压为 {w.Vdd:0.##} V，不含外部输入源、其他单元或前置初始化能量。端口电流包含电荷变化，不能凭电流非零判定沟道导通。");
            Explain("带探头网表    /    SHA-256",t.Hash);
            SheetLink(page,"返回四端电流","沿用本次求解的原始样本。",()=>CurrentWindow(m,t,device));
        }
        void Save(){
            var save=new SaveFileDialog{Filter="电流与电压复核数据|*.zip",FileName=w.ProgramTag+"-T"+group.DeviceId+"-i.zip",AddExtension=true,OverwritePrompt=true};
            if(save.ShowDialog(this)!=true)return;
            try{
                using var stream=new MemoryStream();t.Export(stream,device);
                File.WriteAllBytes(save.FileName,stream.ToArray());Notify("已保存两轮网表、原始采样、探头对应关系和选中器件的 CSV");
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){Sheet("无法导出电流波形",e.Message);}
        }
    }
}

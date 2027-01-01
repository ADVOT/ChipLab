using ChipLab.Silicon;
using Microsoft.Win32;
using System.Text.Json;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    Task localJob=Task.CompletedTask;
    CancellationTokenSource? transientCancel;
    LocalCapture? lastTestCapture;

    void LocalDialog(){
        Stop();
        var m=Glass;var shown=quadOpen?quad?.Inside:m;
        if(m==null||shown?.Chip is not {} cell||!LocalWindow.Candidate(cell)){
            Notify("请先选一只具有输入、单一布线输出的逻辑门或触发器");return;
        }
        if(!m.S.HasPrevious){Notify("先按 F9 推进一个时钟边沿，再按 F3");return;}
        if(!GetDelays(m))return;
        try{
            int corner=m.UserDelay&&m.Corner>=0?m.Corner:0;
            var w=m.Wave is {Timed:true} existing?existing:new Propagation(m.S,m.Timing,corner);
            int j=shown.Mos<0?DemoMos(shown,shown.Cell):shown.Mos;
            LocalMeasure(m,new(w,cell.Index,Math.Max(j,0)));
        }catch(Exception e)when(e is IOException or InvalidDataException or InvalidOperationException or ArgumentException){
            if(App.Testing)throw;
            Sheet("无法构造这一拍的激励",e.Message);
        }
    }

    void LocalMeasure(Micro m,EdgeScope s,int ramp=120,int accuracy=5){
        if(!HasRc(m)){Notify("当前版图缺少 SPEF 或端子映射");return;}
        var magic=SourceMap(m);if(magic==null)return;
        var panel=Sheet("局部晶体管仿真    /    "+s.Cell.Name,
            $"{s.Die.Key.ToUpperInvariant()}    ·    {s.Cell.M.Name}    ·    {s.Corner}",630);
        var page=overlay;
        var line=Para("正在从接收引脚还原激励，读取 Magic 提取器件和整条输出线的寄生参数。",13.5,Bright);
        panel.Children.Add(line.Margin(0,3,0,13));
        panel.Children.Add(new ProgressBar{Height=4,IsIndeterminate=true,Foreground=B(Mint),Background=B(Line),BorderThickness=new(0)});
        panel.Children.Add(Para("仅在本机 ChipLab-EDA 运行 ngspice。关闭可取消，不会改变 CPU 状态。",12.5,Sub).Margin(0,12,0,0));
        var token=transientCancel=new CancellationTokenSource();
        localJob=Compute();
        async Task Compute(){
            try{
                await Dispatcher.Yield(DispatcherPriority.Background);
                token.Token.ThrowIfCancellationRequested();
                m.Extracted??=new(m.D,m.Ports!,RcFile(m));
                var model=new LocalWindow(s,magic,m.Extracted,ramp,accuracy);
                line.Text=$"正在求解 {model.M.Mos.Length} 只 MOS、{model.Tree.Edges.Length} 个电阻与 {model.Tree.Nodes.Length} 个互连节点。";
                var data=await LocalCapture.Run(model,token.Token);
                if(overlay!=page||token.IsCancellationRequested)return;
                if(App.Testing)lastTestCapture=data;
                transientCancel=null;
                LocalResults(m,data,Math.Max(s.Offset,0));
            }catch(Exception e)when(e is OperationCanceledException or IOException or InvalidOperationException or
                ArgumentException or OverflowException or InvalidDataException or System.ComponentModel.Win32Exception or JsonException or UnauthorizedAccessException){
                if(token.IsCancellationRequested||overlay!=page)return;
                if(App.Testing)throw;
                transientCancel=null;
                var notice=Sheet("局部仿真没有完成",e is OperationCanceledException?"等待本机仿真器超时。":e.Message,736);
                notice.Children.Add(Para("本次没有替代或插值结果。局部计算依赖本机 ChipLab-EDA、指定版工艺库及 ngspice。",13,Sub));
                SheetLink(notice,"查看数字波形","保留当前事件与版图选择。",()=>PlotCell(m,s));
                SheetLink(notice,"按原参数重试",s.Corner,()=>LocalMeasure(m,s,ramp,accuracy));
            }finally{
                if(transientCancel==token)transientCancel=null;
                token.Dispose();
            }
        }
    }

    void LocalResults(Micro m,LocalCapture data,int device){
        var w=data.Model;var cell=w.Cell;var master=w.M;
        int output=w.Output;
        var p=Sheet("局部晶体管仿真    /    "+w.Driver,"",1124,905);
        var top=GridOf([-1,0],[0]);
        var title=new StackPanel();
        title.Children.Add(Txt($"{w.Die.Key.ToUpperInvariant()}    /    {master.Name}     ·     {w.Corner.Name}    {w.Corner.Rc}    ·    I/O +{w.Scope.Wave.InputDelayPs} ps",13.5,Ice,true));
        title.Children.Add(Para($"{PathLabel(m,cell.Index)}    ·    {master.Mos.Length} MOS    ·    {w.Tree.Edges.Length} R    ·    线电容 {w.Tree.Total:0.###} fF    ·    负载 {w.PinLoad:0.###} fF",12.6,Sub).Margin(0,4));
        top.Add(title);top.Add(Btn("回到器件",Jump,"probe",accent:true),1);p.Children.Add(top);
        var which=GridOf([0,-1,0],[0]);
        var info=Txt("",13.5,Mint,true);info.HorizontalAlignment=HorizontalAlignment.Center;
        var plot=new VoltagePlot(data){SdfMarkers=true,Height=Math.Clamp(71+42*(master.InPins.Length+6),345,440)};
        int pointer=data.At(data.Output.Length>0?data.Output[0].Ps:w.First);
        var marker=Para("",12.8,Gold);
        var steps=GridOf([0,-1,0],[0]);
        var slider=new Slider{Minimum=0,Maximum=data.Count-1,Value=pointer,IsSnapToTickEnabled=true,TickFrequency=1,
            VerticalAlignment=VerticalAlignment.Center,IsMoveToPointEnabled=true,SmallChange=1,LargeChange=20};
        which.Add(Btn("上一只",()=>Change(-1),"back"));which.Add(info,1);which.Add(Btn("下一只",()=>Change(1),"right"),2);
        p.Children.Add(which.Margin(0,7,0,8));
        steps.Add(Btn("前一点",()=>Move(pointer-1)));steps.Add(slider.Margin(12,0),1);steps.Add(Btn("后一点",()=>Move(pointer+1)),2);
        p.Children.Add(plot);p.Children.Add(marker.Margin(1,7,1,5));p.Children.Add(steps);
        var controls=new WrapPanel();p.Children.Add(controls.Margin(0,6));
        void Act(string title,Action on,string tip="")=>controls.Children.Add(Btn(title,on,tip:tip).Margin(0,2,6,2));
        string Format(Crossing[] e)=>e.Length==0?"未越过中点":string.Join("   ",e.Take(5).Select(k=>(k.Rise?"↑":"↓")+k.Ps.ToString("0.00")))+(e.Length>5?$"    共 {e.Length} 次":"")+" ps";
        string Digital()=>w.OutputEvents.Length==0?"无输出事件":string.Join("   ",w.OutputEvents.Take(5).Select(e=>(e.Logic==1?"↑":"↓")+e.Picoseconds))+" ps";
        Act("跳至跃迁",()=>{var edges=data.Output.Select(e=>e.Ps).Concat(w.Changes.Select(e=>(double)e.Stamp)).Distinct().Order().ToArray();
            double at=edges.FirstOrDefault(x=>x>data.Time[pointer]+w.SampleStep,edges.FirstOrDefault());Move(data.At(at));FocusPoint();});
        Act("放大附近",FocusPoint);
        Act("全时段",()=>plot.Span(data.Time[0],data.End));
        Act("SDF 标记",()=>{plot.SdfMarkers=!plot.SdfMarkers;plot.InvalidateVisual();},"紫色箭头标出数字仿真的接收与输出时刻");
        Act("数字示波器",()=>PlotCell(m,Here()));
        Act("测四端电流",()=>CurrentDialog(m,data,device),"向真实反提取电路串入理想电流表，复核求解误差");
        Act("改变条件",Conditions);
        Act("导出 ZIP",Export,"包括可独立运行的全库电路、原始数据、采样表、日志与来源");
        var note=GridOf([-1,-1],[0]);
        note.Add(Para("驱动端 50%    "+Format(data.Output)+"\nSDF 数字输出    "+Digital(),12.8,Ice));
        note.Add(Para(w.Far<0?"无下游实测取样点":w.Sink+"    ·    最远负载\n接收端 50%    "+Format(data.Farthest),12.8,Mint),1);
        p.Children.Add(note.Margin(0,6));
        if(w.Scope.Wave.InputDelayPs==0)p.Children.Add(Para("正在做超出 SDC 边界的对照实验。非时钟输入与参考时钟同时到达，可能改变采样。",12.8,Gold).Margin(0,6));
        string comparison=data.Differences.Count==0?$"首尾 {data.Checked} 项在预期的 20% / 80% 电源区间内":
            $"{data.Differences.Count} 项与数字稳态有差异    "+string.Join("    ",data.Differences.Take(4));
        p.Children.Add(Para($"{comparison}。弱传输 {data.Limited} 项、浮空 {data.Floating} 项单列。",12.4,data.Differences.Count==0?Sub:Red).Margin(0,7));
        p.Children.Add(Para($"ngspice    ·    {data.Count:N0} 个采样点    ·    最大步长 {w.SampleStep} ps    ·    {data.WallSeconds:0.00} s    ·    输入斜坡 {w.MinRamp:0.##}–{w.RequestedRamp} ps    ·    "+(w.Active?"接收引脚 "+w.Changes.Length+" 次翻转":"当前引脚静止，未添加人工翻转"),12.3,Sub).Margin(0,3));
        p.Children.Add(Para("起点为本次数字激励的时间零点。紫色箭头是 SDF 事件，右列是游标处的原始电压。输出由晶体管求解，整条 RC 网计入静止邻线耦合与平均输入电容。此处仅重算所选单元，结果不回写全片。",12.2,Dim).Margin(0,4));
        p.Children.Add(Para("按住 Shift 拖动游标，滚轮缩放。点击信号名查看该节点的所有过阈时刻及连接。",12.2,Sub).Margin(0,2));
        plot.MoveTime=Move;plot.ChooseRow=Detail;
        slider.ValueChanged+=(_,_)=>Move((int)Math.Round(slider.Value));
        Change(0);
        if(w.Active||data.Output.Length>0)plot.Span(Math.Min(w.First-280,data.Time[pointer]-320),Math.Max(w.Last+530,data.Time[pointer]+540));

        EdgeScope Here()=>new(w.Scope.Wave,cell.Index,device);
        void Jump(){
            CloseSheet();
            if(quadOpen)QuadChoose(cell.Index,device);
            else PickChannel(cell.FirstDevice+device,true);
        }
        void Change(int step){
            device=(device+step+master.Mos.Length)%master.Mos.Length;
            var t=master.Mos[device];var center=cell.DeviceBox(device);
            info.Text=$"T{cell.FirstDevice+device}    {t.Type}    /    {t.Id}    ·    ({center.X*.001:0.###}, {center.Y*.001:0.###}) µm";
            var rows=new List<VoltageRow>();
            void Row(string label,int node,string color,string note){
                rows.Add(new(label,node,color,"",note+"    ·    "+w.Labels[node]));
            }
            foreach(int n in master.InPins)Row(master.Pins[n],n,Ice,"接收引脚激励");
            Row(master.Pins[output],output,Mint,"单元输出");
            if(w.Far>=0)Row("远端",master.Nodes.Length,"#86D8B5","两种极性平均一阶矩最大的接收端");
            Row("G  栅",t.Gate,Gold,"栅极");Row("D  漏",t.Drain,Lilac,"漏极");
            Row("S  源",t.Source,"#79CEDB","源极");Row("B  体",t.Bulk,"#D3ADA4","体端");
            plot.Rows=rows.ToArray();Move(pointer);
        }
        void Move(int index){
            pointer=Math.Clamp(index,0,data.Count-1);
            plot.CursorIndex=pointer;
            if(slider.Value!=pointer)slider.Value=pointer;
            var t=master.Mos[device];double V(int n)=>data.Value(n,pointer);
            marker.Text=$"t = {data.Time[pointer]:0.000} ps    ·    VGS  {V(t.Gate)-V(t.Source):+0.000;-0.000;0.000} V    ·    VDS  {V(t.Drain)-V(t.Source):+0.000;-0.000;0.000} V    ·    数字开关首尾  {(t.Conducts(w.Low)?"导通":"截止")} → {(t.Conducts(w.High)?"导通":"截止")}    ·    {pointer+1:N0} / {data.Count:N0}";
            double at=data.Time[pointer];
            if(at<plot.LeftPs||at>plot.RightPs){double a=(plot.RightPs-plot.LeftPs)*.5;plot.Span(at-a,at+a);}
            plot.InvalidateVisual();
        }
        void FocusPoint(){
            double at=data.Time[pointer],width=Math.Max(125,w.MinRamp*1.45);
            plot.Span(at-width,at+width);
        }
        void Back()=>LocalResults(m,data,device);
        void Detail(VoltageRow row){
            var view=Sheet("节点    /    "+row.Name,row.Info,850);
            view.Children.Add(Btn("返回电压波形",Back,"back"));
            int n=row.Channel;
            var q=data.Samples[n];
            DocLine(view,"电压范围",$"{q.Min():0.0000} V ～ {q.Max():0.0000} V");
            DocLine(view,"当前游标",$"{data.Time[pointer]:0.000} ps    ·    {q[pointer]:0.0000} V");
            var edges=data.Edges(n);
            DocLine(view,"跨过半电源",edges.Length==0?"全段无穿越":string.Join("    ",edges.Select(e=>(e.Rise?"↑":"↓")+e.Ps.ToString("0.000")+" ps")));
            if(n==master.Nodes.Length){
                DocLine(view,"互连端子",w.Sink+"    ·    "+w.Tree.Name);return;
            }
            DocLine(view,"本地提取名",w.Extract.Nodes[n]);
            DocLine(view,"版图连线",m.S.Node(cell,n));
            var input=w.Changes.Where(e=>e.Pin==n);
            if(input.Any())DocLine(view,"输入设定",string.Join("   ",input.Select(e=>$"{e.Stamp} ps {(e.Logic==1?"↑":"↓")}，宽 {e.Width:0.##} ps")));
            SectionLabel(view,"同一节点上的 MOS 端子");
            foreach(var (j,t) in master.Mos.Index()){
                var ports=new[]{("G",t.Gate),("D",t.Drain),("S",t.Source),("B",t.Bulk)}.Where(x=>x.Item2==n).Select(x=>x.Item1);
                if(!ports.Any())continue;
                var records=w.Magic.Device(cell,j).Names;
                string lines=string.Join("、",records.Select(x=>x.Line));
                int ix=j;
                SheetLink(view,$"T{cell.FirstDevice+j}    ·    {t.Type}    /    "+string.Join("、",ports),
                    (records.Length==1?"SPICE 行 ":"并联等价候选行 ")+lines,()=>LocalResults(m,data,ix),j==device);
            }
        }
        void Conditions(){
            var b=Sheet("改变局部仿真条件","保留同一程序和时钟边沿。切换工艺角时，会重新生成对应的 SDF 输入事件，并匹配该角的 SPEF 与 Liberty 负载。",790);
            b.Children.Add(Btn("返回电压波形",Back,"back"));
            var clock=w.Scope.Wave;
            var config=clock.Timing!;
            int corner=clock.Corner,ramp=w.RequestedRamp,accuracy=w.SampleStep,launch=clock.InputDelayPs;
            ComboBox Choice(string note,string[] items,int selected,Action<int> pick){
                var r=GridOf([165,-1],[0]);r.Add(Txt(note,13,Sub,true));
                var list=new ComboBox{ItemsSource=items,SelectedIndex=selected,Height=34,Padding=new(7,4,5,4),FontSize=13};
                list.SelectionChanged+=(_,_)=>{if(list.SelectedIndex>=0)pick(list.SelectedIndex);};
                r.Add(list,1);b.Children.Add(r.Margin(0,10,0,2));return list;
            }
            var ramps=new[]{20,50,120,240,480};var steps=new[]{1,2,5,10};
            Choice("模型与互连",config.Header.Corners.Select(g=>g.Id+"    /    "+g.Name+" · "+g.Rc).ToArray(),corner,k=>corner=k);
            Choice("外部输入到达",["SDC 最早到达    +2,500 ps","反例实验    与时钟同时到达，超出接口约束"],launch==0?1:0,k=>launch=k==0?Propagation.InterfaceMinPs:0);
            Choice("输入斜坡宽度",ramps.Select(g=>g+" ps").ToArray(),Array.IndexOf(ramps,ramp),k=>ramp=ramps[k]);
            Choice("最大积分步长",steps.Select(g=>g+" ps").ToArray(),Array.IndexOf(steps,accuracy),k=>accuracy=steps[k]);
            b.Children.Add(Btn("重新求解",()=>{
                try{
                    var wave=corner==clock.Corner&&launch==clock.InputDelayPs?clock:new Propagation(m.S,config,corner,launch);
                    LocalMeasure(m,new(wave,cell.Index,device),ramp,accuracy);
                }catch(Exception ex)when(ex is IOException or InvalidOperationException or ArgumentException or InvalidDataException){
                    if(App.Testing)throw;
                    Sheet("无法取得本次角点数据",ex.Message);
                }
            },"right",accent:true).Margin(0,15));
            DocLine(b,"输入边界","以接收端事件为线性斜坡中点。相邻事件很近时，宽度缩至间距的 90%。同一引脚在同一皮秒多次跳变时拒绝推测先后。");
            DocLine(b,"输出边界","SPEF 分布式电阻、电容与静止邻线近似。远端按上升和下降平均一阶矩选择。接收门作为 Liberty 平均电容负载。");
            DocLine(b,"器件","来自 Magic 反提取的四端连接、器件型号与几何参数。实际求解使用原始 SKY130 模型，未提取器件内部的独立寄生网。");
            if(w.Sequential)DocLine(b,"存储初值","用上一个 Q 作为预置 D 并发出一次时钟，再恢复原始输入。预置段包含在原始文件中。");
            DocLine(b,"对应关系","G、D、S、B 标号沿用物理器件索引，源漏可在等价的对称端点之间交换。导通与截止为数字两端快照，电压读数来自 ngspice。");
        }
        void Export(){
            var save=new SaveFileDialog{Filter="局部电路与波形|*.zip",FileName=w.ProgramTag+".zip",AddExtension=true,OverwritePrompt=true};
            if(save.ShowDialog(this)!=true)return;
            try{
                using var memory=new MemoryStream();data.Export(memory);
                File.WriteAllBytes(save.FileName,memory.ToArray());
                Notify("局部电路、采样和提取来源已保存");
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){Sheet("无法导出局部波形",e.Message);}
        }
    }
}

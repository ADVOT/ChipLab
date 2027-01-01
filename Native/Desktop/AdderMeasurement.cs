using ChipLab.Silicon;
using System.Text.Json;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static string PulseRecord(string key,string run)=>Path.Combine(App.Evidence,$"{key}.{run}.slice.json");
    static bool CanMeasure(string key,string run="tt")=>File.Exists(PulseRecord(key,run));
    static string PulseTag(string code)=>"抑制 "+string.Join("、",code[2..].Split('-').Select(k=>"B"+k));
    static ExtractedTrace ReadSlice(Die d,string code){
        bool changed=code.StartsWith("no");
        string corner=changed?"tt":code;
        using var proof=JsonDocument.Parse(File.ReadAllBytes(PulseRecord(d.Key,code)));
        var r=proof.RootElement;
        if(r.GetProperty("result").GetString()!="PASS"||r.GetProperty("key").GetString()!=d.Key||
           r.GetProperty("variant").GetString()!=code||r.GetProperty("corner").GetString()!=corner||
           r.GetProperty("atlas").GetString()!=d.Hash||r.GetProperty("stages").GetInt32()!=32)
            throw new InvalidDataException("加法器提取记录与当前物理设计不匹配");
        return new ExtractedTrace(d,Path.Combine(App.Data,"Silicon"),corner,r.GetProperty("trace").GetString(),changed?code:"");
    }
    void MeasureAdder(){
        if(Glass==null||!CanMeasure(Glass.D.Key)){
            Notify("在处理器的实际版图中按 Y，可查看这颗处理器的 addu 局部波形。");return;
        }
        var m=Glass;
        ShowSlice(m,"tt",15,m.Mos>=0?2:0,m.Chip?.Name??"",Math.Max(0,m.Mos));
    }
    static void LabButton(Panel row,string text,Action go,bool picked=false,string tip=""){
        var b=Btn(text,go,tip:tip);b.Padding=new(10,6,10,6);b.Margin=new(0,0,6,4);
        if(picked){b.Content=Txt(text,12.7,Mint,true);b.Background=B(Teal);b.BorderBrush=B("#397468");}
        row.Children.Add(b);
    }
    // Match the two output event sequences in order. Report a candidate
    // extra pulse only when a single opposite pair explains the count and
    // the remaining polarities agree. This pairing is not a causal proof.
    static (double Start,double End,bool Analog)? CandidatePulse(SliceSignal signal){
        var a=signal.Analog;
        var b=signal.Digital.Select(e=>new double[]{e[0],e[1]}).ToArray();
        bool analog=a.Length>b.Length;
        if(!analog)(a,b)=(b,a);
        if(a.Length!=b.Length+2)return null;
        double cost=double.PositiveInfinity;int hit=-1;
        for(int j=0;j<a.Length-1;j++){
            if(a[j][1]==a[j+1][1]||a[j][0]>=a[j+1][0])continue;
            double err=0;
            for(int k=0;k<b.Length;k++){
                var edge=a[k<j?k:k+2];
                if(edge[1]!=b[k][1]){err=double.PositiveInfinity;break;}
                err+=Math.Abs(edge[0]-b[k][0]);
            }
            if(err<cost){cost=err;hit=j;}
        }
        return hit<0?null:(a[hit][0],a[hit+1][0],analog);
    }
    void ShowSlice(Micro m,string code,int bit,int mode,string chosen,int device){
        Stop();var d=m.D;
        ExtractedTrace a;
        ExtractedTrace? reference=null;
        try{
            a=ReadSlice(d,code);
            if(code.StartsWith("no")){
                reference=ReadSlice(d,"tt");
                if(!a.Header.Labels.SequenceEqual(reference.Header.Labels)||a.End!=reference.End||
                   a.Channels.Any(z=>!reference.Channels[z.Key].SequenceEqual(z.Value)))throw new InvalidDataException("对照波形的节点不一致");
            }
            heights??=HeightProfile.Load(Path.Combine(App.Data,"Silicon","stack.json"));
        }catch(Exception ex)when(ex is IOException or JsonException or InvalidDataException or KeyNotFoundException){
            if(App.Testing)throw;
            Sheet("局部波形暂不可用",ex.Message);return;
        }
        var h=a.Header;var s=h.Slice!;
        bool pulse=reference!=null;
        var baseS=reference?.Header.Slice??s;
        bool sync=!F.Falling&&!C.Isolated&&C.Cycle==s.Clock&&C.Slots[2].Ir==s.Op&&C.Slots[2].InProgram&&
            s.Outputs.Values.All(q=>{
                var g=d.Chips[d.ByName[q.Instance]];int n=g.Nets[g.M.OutPins[0]];
                return m.S.Prior[n]==q.Initial&&m.S.Signals[n]==q.Final;
            })&&s.Inputs.All(kv=>{
                string[] parts=kv.Key.Split(':');
                var g=d.Chips[d.ByName[parts[0]]];int n=g.Nets[Array.IndexOf(g.M.Pins,parts[1])];
                return m.S.Prior[n]==kv.Value[0][1]&&m.S.Signals[n]==kv.Value[^1][1];
            });
        Placement Chip(string key)=>d.Chips[d.ByName[key]];
        Placement? Gate(int lane,string role)=>s.Find(a,lane,role);
        Placement Carry(int lane)=>Gate(lane,"OUT")??Gate(lane,"SUM")!;
        var mismatched=s.Outputs.Values.Where(v=>v.Analog.Length!=v.Digital.Length)
            .OrderBy(v=>s.CellsByBit[v.Instance]).ThenBy(v=>v.Instance,StringComparer.Ordinal).ToArray();
        if(mode==3){
            if(pulse||mismatched.Length==0)mode=1;
            else if(!mismatched.Any(v=>v.Instance==chosen)){
                chosen=mismatched[0].Instance;bit=s.CellsByBit[chosen];device=0;
            }
        }
        bool pinned=h.Chips.ContainsKey(chosen);
        var chip=pinned?Chip(chosen):Carry(bit);
        if(mode==2&&!pinned)mode=0;
        if(mode==2&&pinned)bit=Math.Clamp(s.CellsByBit[chosen],0,31);
        int mos=Math.Clamp(device,0,chip.M.Mos.Length-1);
        var p=Sheet("addu    /    片内加法器瞬态","",1170,852);
        string frame=pulse?"局部对照实验":sync?"与当前 EX 两端稳态吻合":"固定示例回放";
        var banner=GridOf([-1,0],[0]);
        banner.Add(Txt($"{d.Key.ToUpperInvariant()}   ·   EX  C{s.Clock}    →    WB  C{s.Submitted}     /     addu $t0, $t1, $t2     /     0x7FFFFFFF + 1 = 0x80000000",13.6,Bright,true,true));
        banner.Add(Txt(frame,12.7,pulse?Gold:sync?Mint:Ice,true),1);
        p.Children.Add(banner.Margin(0,0,0,9));
        var menu=GridOf([-1,0],[0]);
        var tools=new WrapPanel();menu.Add(tools);
        var presets=new WrapPanel();menu.Add(presets,1);
        p.Children.Add(menu);
        var bitBar=new Sketch{Height=59,InvalidateOnMove=true};p.Children.Add(bitBar.Margin(0,2,0,6));
        var center=GridOf([-1.96,14,-1],[-1,0]);
        center.Height=Math.Clamp(ActualHeight-517,360,437);
        p.Children.Add(center);
        var plot=center.Add(new VoltagePlot(a){Reference=reference,SdfMarkers=!pulse});
        var right=GridOf([-1],[0,-1,0,0,0,0]);
        center.Add(right,2);
        var title=right.Add(Txt("",13.7,Ice,true,true).Margin(0,0,0,6));
        var lens=new SectionCamera();
        right.Add(Box(lens,Bg,Line2,5),0,1);
        var site=right.Add(Txt("",12.9,Bright,true,true).Margin(0,6,0,5),0,2);
        var volts=right.Add(Txt("",12.1,Mint,true,true).Margin(0,0,0,8),0,3);
        var nav=Row();right.Add(nav,0,4);
        var details=right.Add(Para("",12.4,Sub).Margin(0,2),0,5);
        var legend=Txt("",12.4,Sub);center.Add(legend.Margin(0,6),0,1,3);
        var slider=GridOf([133,-1,10,0],[0]);
        var now=slider.Add(Txt("",13.1,Gold,true,true));
        var seek=slider.Add(new Slider{Minimum=0,Maximum=a.Count-1,VerticalAlignment=VerticalAlignment.Center,
            SmallChange=1,LargeChange=15,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,TickFrequency=1},1);
        var jumps=Row();slider.Add(jumps,3);p.Children.Add(slider.Margin(0,10));
        var note=Para("",13.1,Bright);p.Children.Add(note.Margin(0,4));
        var bound=Para("",12.3,Dim);p.Children.Add(bound.Margin(0,6));
        string Ns(double? t)=>t is double x?(x*.001).ToString("0.000")+" ns":"无交点";
        void Reload(string id)=>ShowSlice(m,id,bit,mode,chip.Name,mos);
        void PulseList(){
            var pane=Sheet("只改变加法器边界上的脉冲","保持初值和终值，只将选定位 B 的两个接收端保持在初值。其余边界输入、晶体管、布线、供电和采样时段相同。只提供典型工艺角的独立对照。",744);
            SheetLink(pane,"原始波形    ·    TT","按 SDF 到达时刻施加所有边界变化。",()=>Reload("tt"),code=="tt");
            var runs=Directory.GetFiles(App.Evidence,d.Key+".no*.slice.json").Select(f=>Path.GetFileName(f).Split('.')[1])
                .OrderBy(v=>v.Count(z=>z=='-')).ThenByDescending(v=>int.Parse(v[2..].Split('-')[0]));
            foreach(var variant in runs){
                var other=ReadSlice(d,variant).Header.Slice!;
                var typical=h.Corner=="tt"?baseS:ReadSlice(d,"tt").Header.Slice!;
                double dt=(other.Watch("C16").First-typical.Watch("C16").First)??0;
                int delta=other.TotalAnalog-typical.TotalAnalog;
                SheetLink(pane,PulseTag(variant),$"C16 首次越过 50% VDD 的时刻改变 {dt*.001:+0.000;-0.000;0.000} ns    ·    输出交点总数改变 {delta:+0;-0;0}",()=>Reload(variant),code==variant);
            }
            DocLine(pane,"对照范围","只切断所选短脉冲。完整 CPU 的实际输入未被改写。差异小于 1 ps 时请留意数值积分和采样误差。");
        }
        void SetTime(int j){
            j=Math.Clamp(j,0,a.Count-1);
            plot.CursorIndex=j;now.Text=Ns(a.Time[j]);if((int)seek.Value!=j)seek.Value=j;
            var tx=chip.M.Mos[mos];
            string V(int k)=>a.Value(a.PointOf(chip,k),j).ToString("0.000");
            volts.Text=$"G {V(tx.Gate)}   D {V(tx.Drain)}   S {V(tx.Source)} V";
            plot.InvalidateVisual();
        }
        void Locate(){
            if(Glass!=m||!ContainsAdder)return;
            CloseSheet();
            if(!RealLayer)ChangeView(Area.Cpu,4,reset:false,cut:macro);
            m.Wave=null;m.DeviceMode=true;m.Mask=Films.Local;
            LockGlass(m,chip.Index,mos,zoomIn:true);
            Notify("版图显示当前 CPU 稳态。按 Y 可重新进入独立的电压记录。");
        }
        int Extreme(SliceSignal signal){
            int row=signal.Row(a);
            int where=0;double best=double.NegativeInfinity;
            for(int j=0;j<a.Count;j++){
                double amplitude=a.Value(row,j)*(signal.Initial==0?1:-1);
                if(amplitude>best){best=amplitude;where=j;}
            }
            return where;
        }
        void FocusGap(){
            var q=s.Outputs[d.Nets[chip.Nets[chip.M.OutPins[0]]]];
            if(CandidatePulse(q) is {} gap){
                double w=gap.End-gap.Start,margin=Math.Max(165,w*1.65);
                double focus=(gap.Start+gap.End)*.5;
                if(q.Analog.Length==0){
                    int j=Extreme(q);focus=a.Time[j];
                }
                plot.Span(Math.Min(gap.Start,focus)-margin,Math.Max(gap.End,focus)+margin);
                SetTime(a.At(focus));return;
            }
            double t=Math.Min(q.Digital.Length==0?double.PositiveInfinity:q.Digital[0][0],q.First??double.PositiveInfinity);
            plot.Span(t-1350,t+1800);SetTime(q.Analog.Length==0?Extreme(q):a.At(t));
        }
        void Status(){
            var q=s.Outputs[d.Nets[chip.Nets[chip.M.OutPins[0]]]];
            string cr=$"{q.Tag}    ·    {q.Analog.Length} 次过半电源电压";
            string other=pulse?"基准 "+Ns(baseS.Outputs[d.Nets[chip.Nets[chip.M.OutPins[0]]]].First):
                "SDF "+(q.Digital.Length==0?"无翻转":Ns(q.Digital[0][0]));
            details.Text=cr+"\n首次   "+Ns(q.First)+"     /     "+other;
            var c16=s.Watch("C16").First;var c1=s.Watch("C1").First;
            string line=pulse?$"与原始边界相比，C16 的首个交点变化 {(c16-baseS.Watch("C16").First)*.001:+0.000;-0.000;0.000} ns。":
                c16<c1?"C16 早于 C1 越过门限。查看 B14、G14 和 C15，或点「脉冲对照」检验原因。":"点击位号检查每一级生成、传播和求和。稳定值相同的信号在过程中也可能翻转。";
            note.Text=$"C1  {Ns(c1)}     ·     C16  {Ns(c16)}     ·     S31  {Ns(s.Watch("S31").First)}     /     "+line;
            plot.Difference=null;
            if(mode==3&&!pulse){
                string name=s.Label(d.Nets[chip.Nets[chip.M.OutPins[0]]]);
                var pair=CandidatePulse(q);plot.Difference=pair;
                if(q.Analog.Length==0&&q.Digital.Length==2){
                    var j=Extreme(q);
                    string which=q.Initial==0?"峰值":"谷值";
                    note.Text=$"{name}    /    SDF 脉宽 {q.Digital[1][0]-q.Digital[0][0]} ps。局部瞬态在 {Ns(a.Time[j])} 采到{which} {a.Value(q.Row(a),j):F4} V，未越过 {h.Vdd*.5:F3} V 的判定门限。";
                }else if(q.Digital.Length==0&&q.Analog.Length==2)
                    note.Text=$"{name}    /    SDF 没有翻转。局部瞬态在 {Ns(q.First)} 和 {Ns(q.Last)} 两次越过 {h.Vdd*.5:F3} V，脉宽 {q.Last-q.First:F1} ps。";
                else if(pair is {} gap)
                    note.Text=$"{name}    /    ngspice {q.Analog.Length} 个交点，SDF {q.Digital.Length} 次翻转。按时间配对，{(gap.Analog?"ngspice":"SDF")} 多出 {Ns(gap.Start)} 至 {Ns(gap.End)} 的 {gap.End-gap.Start:F1} ps 脉冲。最终都稳定为 {q.Final}。";
                else note.Text=$"{name}    /    SDF 记录 {q.Digital.Length} 次翻转，局部瞬态越过 {h.Vdd*.5:F3} V 共 {q.Analog.Length} 次。起止逻辑电平一致。";
            }
            bound.Text=$"{s.Cells} 个门、{s.Mos:N0} 只提取 MOS、{s.Resistors} 个布线电阻和 {s.Coupled} 个片段内耦合电容。{h.Temp} °C，{h.Vdd:F2} V。边界以 SDF 接收时刻为中心施加 {s.Ramp} ps 斜坡，外部负载用库电容，邻线静止。波形来自 ngspice 预计算，未对整片做模拟瞬态。";
            legend.Text=pulse?$"彩色实线为「{s.Name}」，灰色虚线为原始波形。只调整局部激励。    ·    滚轮缩放，拖动平移，点击读数。":
                $"彩色为 ngspice，紫色箭头为 SDF 输出事件。全段 {s.TotalAnalog} 个电压交点，{s.TotalDigital} 次数字翻转。    ·    滚轮缩放，拖动平移。";
        }
        void PlotRows(){
            List<VoltageRow> rows=[];
            void Add(Placement? c,int pin,string label,string color){
                if(c==null||pin<0)return;
                var node=c.PinNet(pin);
                string n=node>=0?d.Nets[node]:c.M.Nodes[pin];
                rows.Add(new(label,a.PointOf(c,pin),color,c.Name,c.Name+"."+c.M.Nodes[pin]+"   /   "+n));
            }
            void Out(Placement? c,string label,string color){if(c!=null)Add(c,c.M.OutPins[0],label,color);}
            void In(Placement? c,string pin,string label,string color){if(c!=null)Add(c,Array.IndexOf(c.M.Pins,pin),label,color);}
            if(mode==0){
                In(Gate(14,"P"),"B","B14",Gold);Out(Gate(14,"G"),"G14",Gold);
                Out(Gate(14,"OUT"),"C15",Mint);Out(Gate(15,"P"),"P15",Ice);
                Out(Gate(15,"H"),"H15",Ice);Out(Gate(15,"OUT"),"C16",Mint);
                Out(Gate(0,"OUT"),"C1",Gold);Out(Gate(31,"SUM"),"S31",Lilac);
            }else if(mode==1){
                var prop=Gate(bit,"P");
                In(prop,"A","A"+bit,Ice);In(prop,"B","B"+bit,Gold);
                if(bit>0)Out(Gate(bit-1,"OUT"),"C"+bit,Mint);
                Out(prop,"P"+bit,Ice);Out(Gate(bit,"G"),"G"+bit,Gold);Out(Gate(bit,"H"),"H"+bit,Lilac);
                Out(Gate(bit,"OUT"),"C"+(bit+1),Mint);Out(Gate(bit,"SUM"),"S"+bit,Lilac);
            }else if(mode==2){
                var f=chip.M.Mos[mos];
                Add(chip,f.Gate,"G",Gold);Add(chip,f.Drain,"D",Ice);Add(chip,f.Source,"S",Mint);Add(chip,f.Bulk,"B",Lilac);
                foreach(int k in chip.M.InPins)Add(chip,k,"IN "+chip.M.Nodes[k],Sub);
                Out(chip,"OUT",Bright);
            }else{
                var x=chip;
                foreach(int k in x.M.InPins){
                    var pred=s.Predecessor(a,x,k);if(pred!=null)Out(pred,"DRV "+x.M.Nodes[k],Ice);
                    Add(x,k,"IN "+x.M.Nodes[k],Gold);
                }
                Out(x,s.Label(d.Nets[x.Nets[x.M.OutPins[0]]]),Mint);
            }
            plot.Rows=rows.ToArray();plot.Selected=chip.Name;plot.InvalidateVisual();
            presets.Children.Clear();
            LabButton(presets,"C16 来源",()=>{mode=0;bit=15;Choose(Carry(15),0);},mode==0);
            LabButton(presets,"单个位",()=>{mode=1;Choose(Carry(bit),0);},mode==1);
            LabButton(presets,"四端电压",()=>{mode=2;PlotRows();Status();},mode==2);
            if(!pulse&&s.Windows>0)LabButton(presets,"差异 "+s.Windows,()=>{
                var all=mismatched;
                int idx=mode==3?(Array.FindIndex(all,v=>v.Instance==chip.Name)+1)%all.Length:0;
                var v=all[idx];mode=3;bit=s.CellsByBit[v.Instance];Choose(Chip(v.Instance),0);
                FocusGap();
            },mode==3,"切换输出翻转次数有差异的节点");
            bitBar.InvalidateVisual();
        }
        void Choose(Placement c0,int k){
            chip=c0;mos=Math.Clamp(k,0,chip.M.Mos.Length-1);
            var f=chip.M.Mos[mos];int nr=chip.FirstDevice+mos;
            title.Text=c0.Name+"    /    "+c0.M.Name+"    ·    T"+nr;
            site.Text=$"{f.Type}   {f.Id}    ·    {f.Rect.Height} × {f.Rect.Width} nm";
            var patch=new StackPatch(d,chip.Bounds.Expand(145));
            lens.Note="T"+nr+"   /   "+f.Type;
            lens.Build(patch,patch.Section(Films.Devices&~(1u<<7)),heights![0],b=>b.Cell==chip.Index&&b.Mos==mos?"#FFE581":MaskColor(b.Layer));
            lens.Fit(0,true);
            PlotRows();Status();SetTime(plot.CursorIndex);
        }
        void Range(){
            double lo=baseS.First-640;
            double last=s.Outputs.Values.Concat(baseS.Outputs.Values).Max(e=>Math.Max(e.Last??0,e.Digital.LastOrDefault()?[0]??0));
            plot.Span(lo,last+650);
        }
        bitBar.Draw=i=>{
            double dx=(i.W-4)/32;
            for(int j=0;j<32;j++){
                int lane=j;double x=2+dx*j;
                var r=new Rect(x,1,dx-2,54);
                string carry="C"+(lane+1);
                double? time=s.Watches.ContainsKey(carry)?s.Watch(carry).First:null;
                bool selected=bit==j;
                i.Rect(x,2,dx-2,52,selected?Teal:i.Over(r)?Line2:Bg,4,selected?"#498575":Line);
                i.T(lane.ToString(),x+dx*.5-1,6,12.3,selected?Mint:Sub,selected,1,0,.5);
                if(time!=null){
                    double f=Math.Clamp((time.Value-s.First)/(s.Last+10000.0-s.First),0,1);
                    i.Rect(x+dx*.24,44-f*17,dx*.49,4+f*17,selected?Mint:Ice,2);
                }else i.T("·",x+dx*.5-1,29,14,Dim,false,1,0,.5);
                i.Target(r,"slice-bit-"+j,()=>{bit=lane;mode=1;Choose(Carry(lane),0);},
                   $"第 {j} 位   ·   {carry} 首次交点   "+(s.Watches.ContainsKey(carry)?Ns(time):"未保留")+"\n查看这一级的 P、G、进位与和位");
            }
        };
        void Adj(int offset){mode=2;Choose(chip,(mos+offset+chip.M.Mos.Length)%chip.M.Mos.Length);}
        LabButton(nav,"上一管",()=>Adj(-1));LabButton(nav,"下一管",()=>Adj(1));
        LabButton(nav,"定位版图",Locate,true);
        foreach(var (k,text) in new[]{("tt","TT  1.80 V"),("ff","FF  1.95 V"),("ss","SS  1.60 V")})
            if(CanMeasure(d.Key,k))LabButton(tools,text,()=>Reload(k),code==k);
        if(CanMeasure(d.Key,"no14"))LabButton(tools,pulse?s.Name:"脉冲对照",PulseList,pulse);
        LabButton(jumps,"有效区间",Range);
        LabButton(jumps,"全部",()=>plot.Span(0,a.End));
        LabButton(jumps,"交点 / 极值",()=>{
            var v=s.Outputs[d.Nets[chip.Nets[chip.M.OutPins[0]]]];
            if(v.Analog.Length==0){
                int j=Extreme(v);
                SetTime(j);plot.Span(a.Time[j]-650,a.Time[j]+760);
                return;
            }
            double t=v.Analog.FirstOrDefault(edge=>a.At(edge[0])>plot.CursorIndex)?[0]??v.Analog[0][0];
            SetTime(a.At(t));plot.Span(t-550,t+550);
        });
        LabButton(jumps,"范围说明",()=>{
            var q=Sheet("实验边界与读图方法","结果来自所选 CPU 的真实布线和 GDS 器件，记录的是固定示例在 EX 处的一个相邻状态过渡。切换波形不推进当前 CPU。",747);
            DocLine(q,"上游输入","从复位开始，用布线网表执行指令。在加法器边界注入数字延时估计给出的接收时刻，过渡用 120 ps 线性斜坡。时间从本次时钟事件起算。");
            DocLine(q,"局部 ngspice",$"共 {s.PortCount} 个输入引脚，直接使用 Magic 提取的 {s.Mos} 个 MOS。加法器内部没有强制施加的进位或和位。外部负载用 {s.Loads} 个接收端的库电容表示。");
            DocLine(q,"P、G、H","P = A ⊕ B，G = A ∧ B，H = P ∧ Cin，Cout = G ∨ H。S = P ⊕ Cin。一些常量和未使用的门会在综合时被移除。");
            DocLine(q,"亮色柱","横轴是加法器位号。柱高表示对应输出进位首次越过半电源电压的先后，越高越晚。点击位号切换到单级波形。");
            DocLine(q,"电压与事件","紫色箭头对应输出端的数字 SDF 翻转。模拟交点由相邻样本线性内插。时间与脉宽取决于本次激励，不能据此断言实际硅片行为。");
            DocLine(q,"差异窗口","仅当两组边沿数相差两次，且去掉一对相反边沿后其余极性逐一相符，才标注候选脉冲。取其余边沿对应时间差总和最小的一组。金色区域为 ngspice 多出的脉冲，紫色为 SDF。时间配对不能证明两次事件的物理成因。");
            DocLine(q,"对照","对照组只改变 B 端指定的短脉冲，始末逻辑值均保持。对照时灰色虚线始终是同一芯片 TT 原始激励的模拟波形。");
            DocLine(q,"当前范围",$"{h.Summary.FloatingExcluded} 次内部源漏处于数字悬空，{h.Summary.PassLimited} 次为弱传递。稳定逻辑门限检查未将它们强制归到电源轨。");
            SheetLink(q,"返回波形",s.Name,()=>Reload(code));
        });
        plot.ChooseRow=line=>{
            var dest=Chip(line.Instance);
            if(mode==0||mode==3)bit=Math.Clamp(s.CellsByBit[dest.Name],0,31);
            if(mode==3&&dest!=chip)mode=2;
            bool inspecting=mode==2&&dest!=chip;
            int output=dest.M.OutPins[0];
            int index=Array.FindIndex(dest.M.Mos,f=>(f.Drain==output||f.Source==output)&&f.P==(a.Value(a.PointOf(dest,output),a.Count-1)>h.Vdd*.5));
            if(mode!=2||inspecting)Choose(dest,Math.Max(0,index));
        };
        plot.MoveTime=SetTime;seek.ValueChanged+=(_,_)=>SetTime((int)seek.Value);
        Range();Choose(chip,mos);if(mode==3)FocusGap();else SetTime(a.At(s.Watch("C16").First??s.First));
    }
}

using ChipLab.Silicon;
using System.Text.Json;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    sealed class VoltageStudio
    {
        public required ExtractedTrace Trace;
        public required VoltagePlot Plot;
        public required SectionCamera Lens;
        public required Placement Chip;
        public int Mos,Mode;
        public bool Metal;
        public Action<int> SetTime=null!;
        public Action<Placement,int,int> Select=null!;
        public Action<int> Preset=null!;
    }
    static string TransientLog(string key,string corner)=>Path.Combine(App.Evidence,key+"."+corner+".transient.json");
    static bool HasTrace(string key,string corner="tt")=>File.Exists(TransientLog(key,corner))&&
        File.Exists(Path.Combine(App.Data,"Silicon",key+"."+corner+".pex.gz"));
    void OpenVoltages()=>ShowVoltage(HasTrace("adder")?"adder":"basics");
    VoltageStudio? ShowVoltage(string key,string corner="tt",string name="",int device=0,int mode=0,double? startPs=null){
        if(!HasTrace(key,corner)){Notify("当前工艺角尚未载入已核对的波形");return null;}
        Stop();bool adder=key=="adder";
        ExtractedTrace a;
        try{
            using var j=JsonDocument.Parse(File.ReadAllBytes(TransientLog(key,corner)));
            var log=j.RootElement;
            if(log.GetProperty("result").GetString()!="PASS"||log.GetProperty("key").GetString()!=key||
               log.GetProperty("corner").GetString()!=corner)throw new InvalidDataException("仿真结果不匹配");
            var die=new Die(Optics.FileName(key));
            a=new(die,Path.Combine(App.Data,"Silicon"),corner,log.GetProperty("trace").GetString());
            heights??=HeightProfile.Load(Path.Combine(App.Data,"Silicon","stack.json"));
        }catch(Exception ex)when(ex is IOException or JsonException or InvalidDataException){
            if(App.Testing)throw;
            Notify("波形载入失败  ·  "+ex.Message);return null;
        }
        var h=a.Header;var d=a.Die;var summary=h.Summary;
        var names=h.Chips.Keys.OrderBy(x=>x[0]=='U'?0:1).ThenBy(x=>x,StringComparer.Ordinal).ToArray();
        if(!h.Chips.ContainsKey(name))name=adder?h.Summary.Edges[0].Carry[15].Instance:"U000004";
        Placement Chip(string id)=>d.Chips[d.ByName[id]];
        var plot=new VoltagePlot(a);
        var lens=new SectionCamera();
        var stage=new VoltageStudio{Trace=a,Plot=plot,Lens=lens,Chip=Chip(name),Mos=device,Mode=mode};
        var panel=Sheet("晶体管瞬态    /    "+(adder?"32 位加法器":"基本门、全加器与触发器"),
            $"独立实验   ·   {d.Report.Transistors:N0} 只 MOS，取自 {d.Report.Top} 的 GDS。按信号布线的分布电阻、电容和耦合电容仿真。以下是预先计算的波形，不会改变当前 CPU 程序。",1124,831);
        var tools=new WrapPanel();
        panel.Children.Add(tools);
        var stamp=Txt("",12.4,Sub,true,true);
        panel.Children.Add(stamp.Margin(0,5,0,10));
        var grid=GridOf([-1.56,14,-1],[0,-1,0]);
        grid.Height=Math.Clamp(ActualHeight-422,383,495);
        panel.Children.Add(grid);
        var modes=Row();grid.Add(modes);
        grid.Add(plot,0,1);
        var caption=GridOf([-1,0],[0]);var idText=Txt("",13.5,Bright,true,true);caption.Add(idText);
        var viewButton=Btn("",()=>{},tip:"切换栅极和局部互连");viewButton.Padding=new(9,4,9,4);caption.Add(viewButton,1);
        grid.Add(caption.Margin(0,0,0,7),2);
        grid.Add(Box(lens,Bg,Line2,5),2,1);
        var voltageInfo=Txt("",12.7,Mint,true,true);grid.Add(voltageInfo.Margin(0,8),2,2);
        var status=Txt("",12.5,Bright,true,true);grid.Add(status.Margin(0,8),0,2);
        var nav=GridOf([0,8,-1,8,0],[0]);
        var tick=Txt("",13.1,Gold,true,true);tick.Width=132;
        var seek=new Slider{Minimum=0,Maximum=a.Count-1,VerticalAlignment=VerticalAlignment.Center,SmallChange=1,
            LargeChange=20,TickFrequency=1,IsSnapToTickEnabled=true};
        var xs=Row();
        nav.Add(tick);nav.Add(seek,2);nav.Add(xs,4);
        panel.Children.Add(nav.Margin(0,13,0,9));
        var choose=GridOf([0,15,0,10,-1,9,0],[0]);
        var prev=Row();choose.Add(prev);
        var search=new TextBox{Text=name,FontSize=12.6,FontFamily=Fixed,MinWidth=115,ToolTip="输入本版图的实例名或物理管号，再按回车"};
        choose.Add(search,2);
        var deviceText=Txt("",13.1,Bright,true,true);choose.Add(deviceText,4);
        var trans=Row();choose.Add(trans,6);
        panel.Children.Add(choose.Margin(0,1));
        var note=Para("",12.3,Sub);panel.Children.Add(note.Margin(0,9));
        var hash=Para("",11.9,Dim);panel.Children.Add(hash.Margin(0,3));
        bool busy=false;
        static void AddButton(Panel p,string text,Action action,bool selected=false,string tip=""){
            var b=Btn(text,action,tip:tip);b.Padding=new(9,5,9,5);
            b.Content=Txt(text,12.7,selected?Mint:Sub,selected);
            if(selected){b.Background=B(Teal);b.BorderBrush=B("#387965");}
            p.Children.Add(b.Margin(0,0,5,4));
        }
        int sample=0;
        string V(Placement c,int pin)=>a.Voltage(a.PointOf(c,pin),sample);
        string Arrow(int pin,Placement c)=>c.M.Nodes[pin]+"   "+V(c,pin);
        void Describe(SliceShape? hit){
            var c=stage.Chip;var t=c.M.Mos[stage.Mos];
            string message=$"G {V(c,t.Gate)}   D {V(c,t.Drain)}   S {V(c,t.Source)}";
            if(hit is {} b&&b.Cell>=0&&a.Channels.ContainsKey(b.Cell)){
                var p=d.Chips[b.Cell];
                var prefix=b.Mos>=0?"T"+(p.FirstDevice+b.Mos):Stencil.Masks[b.Layer].Name;
                message=prefix+"   "+p.Name+"   "+(b.Node>=0?Arrow(b.Node,p):"沟道");
            }
            voltageInfo.Text=message;
            voltageInfo.ToolTip=message+"\n"+string.Join("    ",new[]{t.Gate,t.Drain,t.Source,t.Bulk}.Select(pin=>Arrow(pin,c)));
        }
        void ReadTime(){
            sample=plot.CursorIndex;
            tick.Text=$"t  {a.Time[sample]*.001:0.00000} ns";
            string left=$"{plot.LeftPs*.001:0.###}–{plot.RightPs*.001:0.###} ns";
            status.Text=$"{left}    ·    第 {sample+1:N0} / {a.Count:N0} 点    ·    中线参考 {h.Vdd*.5:0.###} V";
            stamp.Text=$"ngspice   /   {corner.ToUpperInvariant()}   {h.Temp} °C    {h.Vdd:0.00} V    RC {h.Rc.ToUpperInvariant()}    /    输入斜坡 {h.Ramp} ps    输出负载 {h.Load} fF    /    采样 {a.Count:N0} 点    电压存档步长 0.1 mV";
            busy=true;seek.Value=sample;busy=false;
            plot.InvalidateVisual();Describe(null);
        }
        void SetTime(int idx){
            plot.CursorIndex=Math.Clamp(idx,0,a.Count-1);
            ReadTime();
        }
        void Step(int dir){
            SetTime(sample+dir);
            double t=a.Time[sample];
            if(t<plot.LeftPs||t>plot.RightPs)plot.Shift(t-(plot.RightPs+plot.LeftPs)/2);
        }
        void Preset(int n){
            if(n==2){plot.Span(0,a.End);return;}
            if(adder){
                var launch=summary.Edges[n];double top=launch.Carry[^1].Time;
                double start=launch.Time-800,end=top+(top-launch.Time)*.10;
                plot.Span(start,end);
                var chosen=launch.Carry.FirstOrDefault(t=>t.Instance==stage.Chip.Name)??launch.Carry[15];
                SetTime(a.At(chosen.Time));
            }else{
                double t=n==0?28000:204000;
                plot.Span(n==0?2500:193000,n==0?52000:216000);
                SetTime(a.At(t+(n==0?365:335)));
            }
        }
        void TraceRows(){
            var rows=new List<VoltageRow>();var c=stage.Chip;
            void Port(string pin,string id,string color)=>rows.Add(new(pin,a.Port(pin),color,id,"外部端子   "+pin));
            void Local(string label,int pin,string color)=>rows.Add(new(label,a.PointOf(c,pin),color,c.Name,
                c.Name+"    "+c.M.Name+"   /   "+c.M.Nodes[pin]));
            if(stage.Mode==2){
                var t=c.M.Mos[stage.Mos];
                Local("G  栅",t.Gate,Gold);Local("D  漏",t.Drain,Ice);Local("S  源",t.Source,Mint);Local("B  体",t.Bulk,Lilac);
            }else if(stage.Mode==1){
                foreach(int pin in c.M.InPins)Local(c.M.Nodes[pin],pin,Ice);
                foreach(int pin in c.M.OutPins)Local(c.M.Nodes[pin],pin,Mint);
            }else if(adder){
                Port("b[0]","U000000",Ice);
                foreach(int k in new[]{1,8,16,24,31,32}){
                    var q=summary.Edges[1].Carry[k-1];
                    rows.Add(new("C"+k,a.Pin(q.Instance,"X"),Mint,q.Instance,q.Instance+"   /   第 "+k+" 位进位驱动端"));
                }
                Port("y[31]","U000156",Gold);
            }else{
                Port("a","U000000",Ice);Port("b","U000004",Ice);Port("cin","U000008",Ice);
                Port("en","EU000011",Lilac);Port("rst","ResetDriver",Lilac);Port("clk","U000011",Lilac);
                Port("sum","U000008",Mint);Port("cout","U000010",Mint);Port("q","U000011",Gold);
            }
            plot.Selected=c.Name;plot.Rows=rows.ToArray();
            modes.Children.Clear();
            foreach(var (i,label) in new[]{"实验信号","本门端口","MOS 四端"}.Index())
                AddButton(modes,label,()=>{stage.Mode=i;TraceRows();},stage.Mode==i);
            AddButton(modes,"局部放大",()=>plot.Zoom(a.Time[sample],.25));
            AddButton(modes,"全时段",()=>Preset(2));
            plot.InvalidateVisual();
        }
        void Select(Placement c,int k,int showMode){
            if(!a.Channels.ContainsKey(c.Index)||c.M.Mos.Length==0)return;
            bool change=c!=stage.Chip;
            stage.Chip=c;stage.Mos=Math.Clamp(k,0,c.M.Mos.Length-1);
            stage.Mode=showMode;search.Text=c.Name;
            var f=c.M.Mos[stage.Mos];var rect=c.DeviceBox(stage.Mos);
            idText.Text=c.Name+"    /    "+c.M.Name;
            viewButton.Content=Txt(stage.Metal?"显示栅极":"局部互连",12.3,Sub,true);
            deviceText.Text=$"T{c.FirstDevice+stage.Mos}   {f.Type}    W / L   {rect.Height} / {rect.Width} nm";
            deviceText.ToolTip=$"{c.Name}  ·  {f.Id}   /   {f.Model}\nGDS   {Um(rect.X)} , {Um(rect.Y)} μm";
            var patch=new StackPatch(d,c.Bounds.Expand(230));
            var mask=stage.Metal?Films.Local:Films.Devices&~(1u<<7);
            lens.Note="T"+(c.FirstDevice+stage.Mos)+"   /   "+f.Type;
            lens.Build(patch,patch.Section(mask),heights![0],b=>b.Cell==c.Index&&b.Mos==stage.Mos?"#FFE581":MaskColor(b.Layer));
            if(change)lens.Fit(0,true);
            TraceRows();Describe(null);
            string intro;
            if(adder){
                var ff=summary.Edges[0];var rr=summary.Edges[1];
                var r=ff.Carry.FirstOrDefault(p=>p.Instance==c.Name)??ff.Carry[15];
                var fall=rr.Carry[r.Bit];
                intro=$"b[0] 从 0 升到 1 时，0x7FFF FFFF 加 1。以 50% 电源电压的交点计算，C{r.Bit+1} 上升延迟 {r.Delay*.001:0.000} ns。第二段先令 a[31] 为 1，再将 b[0] 拉低，C{r.Bit+1} 下降延迟 {fall.Delay*.001:0.000} ns。";
            }else intro="输入覆盖全加器 8 种组合，再比较禁止写入与上升沿采样。最后一段在时钟已高、Q 为 1 时拉高复位，观察异步清零。";
            note.Text=intro+"   点击波形左侧的信号名切换单元，点击曲线读最近采样点。拖动平移，滚轮缩放，Shift 加拖动移动游标。";
            hash.Text=$"GDS   {h.Gds[..12]}    /    仅按稳定采样点检查数字门限，{summary.PassOutsideRails:N0} 次弱传递读数未接近电源轨，{summary.FloatingExcluded:N0} 次内部源漏悬空。三维图按掩膜着色，浅黄为所选器件。电源与外部激励理想化。";
        }
        void Locate(){
            string input=search.Text.Trim();var id=names.FirstOrDefault(n=>n.Equals(input,StringComparison.OrdinalIgnoreCase));
            if(id!=null){Select(Chip(id),0,1);return;}
            if(input.StartsWith('T')||input.StartsWith('t'))input=input[1..];
            if(int.TryParse(input,out int n)){
                int j=d.LocateDevice(n);
                if(j>=0&&a.Channels.ContainsKey(j)){Select(d.Chips[j],n-d.Chips[j].FirstDevice,2);return;}
            }
            deviceText.Text="未找到逻辑器件。辅助单元不列入端口波形。";
        }
        void ChangeCell(int step){
            int i=Array.IndexOf(names,stage.Chip.Name);
            Select(Chip(names[(i+step+names.Length)%names.Length]),0,stage.Mode);
        }
        void ChangeMos(int step){
            int max=stage.Chip.M.Mos.Length;
            Select(stage.Chip,(stage.Mos+step+max)%max,2);
        }
        foreach(var (code,title) in new[]{("basics","门与触发器"),("adder","32 位加法器")})
            if(HasTrace(code))AddButton(tools,title,()=>ShowVoltage(code,HasTrace(code,corner)?corner:"tt"),code==key);
        foreach(string code in new[]{"tt","ss","ff"})if(HasTrace(key,code))
            AddButton(tools,code.ToUpperInvariant(),()=>ShowVoltage(key,code,stage.Chip.Name,stage.Mos,stage.Mode,a.Time[sample]),code==corner);
        AddButton(tools,adder?"进位上升":"加法与采样",()=>Preset(0));AddButton(tools,adder?"进位下降":"异步清零",()=>Preset(1));
        AddButton(tools,"俯视",()=>lens.Fit(0,true));AddButton(tools,"立体",()=>lens.Fit());
        if(adder&&C.Mode==Mode.Single&&!C.Extended)AddButton(tools,"在 L4 定位",()=>{
            OpenMacro("adder");
            if(Glass is not Micro m||m.D.Report.Gds!=h.Gds)return;
            var owner=m.D.Chips[m.D.ByName[stage.Chip.Name]];
            PickChannel(owner.FirstDevice+stage.Mos,true);
            Notify("已回到程序的数字状态，实验电压未叠加到当前指令");
        },false,"进入同一块加法器的实际程序状态");
        AddButton(xs,"‹ 采样",()=>Step(-1));AddButton(xs,"采样 ›",()=>Step(1));
        AddButton(prev,"‹ 单元",()=>ChangeCell(-1));AddButton(prev,"单元 ›",()=>ChangeCell(1));
        AddButton(trans,"‹ MOS",()=>ChangeMos(-1));AddButton(trans,"MOS ›",()=>ChangeMos(1));
        search.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){Locate();e.Handled=true;}};
        viewButton.Click+=(_,_)=>{stage.Metal=!stage.Metal;Select(stage.Chip,stage.Mos,stage.Mode);};
        seek.ValueChanged+=(_,e)=>{
            if(busy)return;
            SetTime((int)e.NewValue);
            if(a.Time[sample]<plot.LeftPs||a.Time[sample]>plot.RightPs)plot.Shift(a.Time[sample]-(plot.LeftPs+plot.RightPs)*.5);
        };
        lens.Hover=Describe;
        lens.Choose=b=>{
            if(b.Cell<0||!a.Channels.ContainsKey(b.Cell))return;
            var c=d.Chips[b.Cell];
            int k=b.Mos>=0?b.Mos:Array.FindIndex(c.M.Mos,f=>f.Gate==b.Node||f.Drain==b.Node||f.Source==b.Node);
            if(k>=0)Select(c,k,2);
        };
        plot.MoveTime=SetTime;plot.Changed=ReadTime;
        plot.ChooseRow=row=>{if(stage.Mode==0&&row.Instance!="")Select(Chip(row.Instance),0,0);};
        stage.SetTime=SetTime;stage.Select=Select;stage.Preset=Preset;
        Select(stage.Chip,stage.Mos,stage.Mode);
        lens.Fit(0,true);Preset(startPs>(adder?49000:180000)?1:0);
        if(startPs.HasValue){SetTime(a.At(startPs.Value));if(a.Time[sample]<plot.LeftPs||a.Time[sample]>plot.RightPs)Preset(2);}
        return stage;
    }
}

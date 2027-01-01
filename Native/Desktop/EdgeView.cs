using ChipLab.Silicon;
using Microsoft.Win32;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    EdgeScope? ScopeDialog(){
        Stop();
        var m=Glass;var display=quad?.Inside??m;
        if(m==null||display==null||display.Cell<0||display.Chip==null){
            Notify("先在四层联动或版图中选择标准单元或晶体管");return null;
        }
        if(!m.S.HasPrevious){Notify("先推进一个时钟或边沿，再查看上次采样之间的变化");return null;}
        try{
            Propagation? w=m.Wave;
            if(w==null){
                int index=m.UserDelay?m.Corner:0;
                if(index>=0&&!GetDelays(m))return null;
                w=new(m.S,index<0?null:m.Timing,Math.Max(0,index));
            }
            if(w.Count==0){Notify("本次采样之间没有变化");return null;}
            int chosen=display.Mos;
            if(chosen<0&&display.Chip.M.Mos.Length>0)chosen=DemoMos(display,display.Cell);
            var x=new EdgeScope(w,display.Cell,chosen);
            PlotCell(m,x);
            return x;
        }catch(Exception ex)when(ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException){
            if(App.Testing)throw;
            Notify("无法读取波形   "+ex.Message);return null;
        }
    }
    void PlotCell(Micro m,EdgeScope scope){
        var w=scope.Wave;var cell=scope.Cell;
        var values=scope.Samples;var lanes=scope.Channels;
        int cursor=m.Wave==w?scope.Locate(w.Index):Math.Min(1,values.Length-1);
        bool precise=w.Timed;bool events=false;
        int extent=Math.Max(1,scope.Stop);
        double from=0,to=extent;
        var selectedFet=scope.Offset>=0?cell.M.Mos[scope.Offset]:null;
        string badge=selectedFet==null?"":$"    /    T{scope.DeviceId}  {selectedFet.Type}";
        var p=Sheet("数字示波器    /    "+cell.Name+badge,"",1092,865);
        var bar=GridOf([-1,0],[0]);
        var caption=new StackPanel();
        string time=precise?w.Timing!.Header.Corners[w.Corner].Name+"   ·   "+w.Timing.Header.Corners[w.Corner].Rc+$"   ·   输入 +{w.InputDelayPs} ps":"仅按逻辑级计数";
        caption.Children.Add(Txt($"{cell.M.Name}     ·     {scope.Corner}    {time}",13,Ice,true));
        caption.Children.Add(Txt($"{scope.Die.Key.ToUpperInvariant()}   /   {PathLabel(m,cell.Index)}",12.6,Sub).Margin(0,5));
        bar.Add(caption);bar.Add(Btn("定位到版图",Jump,"CPU",accent:true),1);p.Children.Add(bar);
        var header=GridOf([0,-1,0],[0]);
        Button earlier=null!,later=null!;

        var counter=Txt("",14.2,Mint,true,true);
        counter.HorizontalAlignment=HorizontalAlignment.Center;
        
        p.Children.Add(header.Margin(0,14,0,9));
        var chart=new Sketch{Height=60+lanes.Length*29,InvalidateOnMove=true};
        p.Children.Add(Box(chart,"#0A121B",Line,8,new(5,5,5,4)));
        var feedback=Para("",12.9,Gold);p.Children.Add(feedback.Margin(1,8));
        var controls=new WrapPanel();p.Children.Add(controls.Margin(0,6));
        earlier=Btn("上一事件",()=>Move(-1),"back");
        later=Btn("下一事件",()=>Move(1),"right");
        header.Add(earlier);header.Add(counter,1);header.Add(later,2);
        void ActionBtn(string text,Action fn,string tip="")=>controls.Children.Add(Btn(text,fn,tip:tip).Margin(0,3,6,3));
        ActionBtn("放大附近",Around,"按相邻事件的间隔调整范围，保留极窄脉冲");
        ActionBtn("全时段",()=>{from=0;to=extent;events=false;Refresh();});
        ActionBtn("事件等距",()=>{events=true;Refresh();},"同一皮秒内的多个因果组按顺序分列，不代表真实时长");
        ActionBtn("表格 CSV",()=>Save(false,false));
        if(precise){
            if(LocalWindow.Candidate(cell)&&HasRc(m))ActionBtn("局部 ngspice",()=>LocalMeasure(m,scope),"以接收端事件构造模拟激励，从本机工艺库计算四端电压");
            ActionBtn("单元 VCD",()=>Save(true,false));
            ActionBtn("全片 VCD",()=>Save(true,true),"当前版图全部驱动线网及所选单元的引脚和开关");
        }
        p.Children.Add(Para("点波形选择最近一次事件，滚轮以鼠标位置缩放。驱动端显示布线的源值，接收端显示信号抵达引脚的值。逻辑预期是用已到达输入求得的稳态结果，输出线要等门延时结束才会翻转。",12.3,Sub).Margin(0,6));
        if(selectedFet!=null)p.Children.Add(Para("G、S、D、B 及导通状态是单元的数字开关解。Z 表示无确定驱动。这里没有给内部节点套用估计的模拟延时，导通也不等同于电流或数据依赖。",12.3,Dim).Margin(0,4));
        p.Children.Add(Para(precise?"回放不会提交指令。VCD 使用皮秒，CSV 按因果组分行，同一皮秒内也可以有多组。":"回放不会提交指令。δ 没有物理时间，表格按事件分行。切换到 SDF 后可以导出 VCD。",12.3,Dim).Margin(0,3));
        string Stamp(int stamp)=>precise?stamp+" ps":"δ"+stamp;
        string NameAt(int n)=>n==0?"边沿前":Stamp(values[n].Stamp);
        double Unit(int n)=>events?n:values[n].Stamp;
        double Lo()=>events?0:from;
        double Hi()=>events?Math.Max(1,values.Length-1):to;
        double Left()=>chart.ActualWidth>740?236:172;
        double W()=>Math.Max(1,chart.ActualWidth-Left()-29);
        int Nearest(double px){
            double v=Lo()+Math.Clamp((px-Left())/W(),0,1)*(Hi()-Lo());
            int k=0;double best=double.MaxValue;
            for(int j=0;j<values.Length;j++){
                double d=Math.Abs(v-Unit(j));
                if(d<=best){best=d;k=j;}
            }
            return k;
        }
        void Refresh(){
            var row=values[cursor];
            earlier.IsEnabled=cursor>0;later.IsEnabled=cursor+1<values.Length;
            counter.Text=$"{NameAt(cursor)}    /    {cursor} / {values.Length-1}"+(row.Group<0?"":"    ·    #"+row.Group);
            var gaps=new List<string>();
            for(int lane=0;lane<lanes.Length;lane++){
                var c=lanes[lane];
                if(c.Kind!="pin")continue;
                int n=cell.PinNet(c.Node);
                int driver=Array.FindIndex(lanes,x=>x.Physical==n&&x.Kind=="driver");
                if(driver<0||row.Levels[lane]==row.Levels[driver])continue;
                var next=values.Skip(cursor+1).FirstOrDefault(s=>s.Changed.Contains(lane));
                gaps.Add($"{cell.M.Nodes[c.Node]}  源端 {row.Levels[driver]}，引脚 {row.Levels[lane]}"+
                    (next!=null?"，下次到达还差 "+(precise?(next.Stamp-row.Stamp)+" ps":"δ"+(next.Stamp-row.Stamp)):""));
            }
            feedback.Text=gaps.Count>0?string.Join("    ·    ",gaps):
                cursor==0?(values.Length==1?"这个单元在本次边沿没有翻转。":"边沿前的稳定状态。点下一事件，依次追踪输入变化。"):
                "本组变化    "+string.Join("    ·    ",row.Changed.Select(j=>lanes[j].Label+"   "+VText(values[cursor-1].Levels[j])+" → "+VText(row.Levels[j])));
            chart.InvalidateVisual();
        }
        void Jump(){
            if(m!=Glass||m.S!=w.Physical||m.S.Epoch!=w.Epoch){Notify("当前边沿已变更");return;}
            CloseSheet();
            m.Wire=null;m.Select(cell.Index,scope.Offset,selectedFet!=null?cell.PinNet(selectedFet.Gate):m.Net);
            m.Wave=w;m.Corner=precise?w.Corner:-1;m.UserDelay=true;
            following=m.AutoPick=false;m.Trace=TraceView.Toggle;
            w.Seek(values[cursor].Group);
            if(quad is {} q){
                q.Diagram=false;q.Trace=TraceView.Toggle;
                q.Source??=new(m.S);QuadEventRefresh();
            }else Sync();
        }
        void Range(double center,double length,double frac=.5){
            events=false;length=Math.Clamp(length,1,extent);
            from=Math.Clamp(center-frac*length,0,extent-length);to=from+length;Refresh();
        }
        void Move(int delta){
            cursor=Math.Clamp(cursor+delta,0,values.Length-1);
            if(!events&&(Unit(cursor)<from||Unit(cursor)>to))Range(Unit(cursor),to-from);
            else Refresh();
        }
        void Around(){
            int t=values[cursor].Stamp;
            int gap=values.Select(v=>Math.Abs(v.Stamp-t)).Where(v=>v>0).DefaultIfEmpty(extent).Min();
            Range(t,Math.Min(extent,Math.Max(4,4d*gap)));
        }
        chart.Tap=(pt,twice)=>{
            if(pt.X<Left())return;
            cursor=Nearest(pt.X);if(twice)Around();else Refresh();
        };
        chart.Wheel=(pt,delta)=>{
            if(events){Around();return;}
            double frac=Math.Clamp((pt.X-Left())/W(),0,1);
            Range(from+(to-from)*frac,(to-from)*(delta>0?.6:1.7),frac);
        };
        chart.Draw=i=>{
            var row=values[cursor];double l=Left(),width=W();
            double X(int k)=>l+width*(Unit(k)-Lo())/(Hi()-Lo());
            i.T(events?"按事件排序":precise?"时间   /   ps":"逻辑级   /   δ",10,6,12,Dim,true);
            int ticks=width>480?6:3;
            for(int h=0;h<=ticks;h++){
                double t=Lo()+h*(Hi()-Lo())/ticks,px=l+h*width/ticks;
                i.L(px,29,px,i.H-15,"#233646",1);
                i.T(events?"#"+t.ToString("0.#"):t.ToString("0.##"),px,6,11,Dim,false,1,0,.5);
            }
            for(int j=0;j<lanes.Length;j++){
                var lane=lanes[j];
                double top=31+j*29;
                var tone=lane.Kind switch{"driver"=>Ice,"pin"=>Mint,"output"=>Gold,"logic"=>Lilac,"switch"=>Gold,_=>"#ADC7E6"};
                i.L(6,top+27,i.W-6,top+27,"#172634");
                if(row.Changed.Contains(j))i.Rect(5,top,l-8,26,"#18302F",4);
                i.T(lane.Label,11,top+4,12.4,tone,true,0,105);
                if(l>190)i.T(lane.Note,119,top+5,11.7,Dim,false,1,l-151);
                i.T(VText(row.Levels[j]),l-17,top+4,13.1,Bright,true,1,0,.5);
                double Y(int val)=>val switch{0=>top+21,1=>top+5,_=>top+13};
                double last=l;int old=values[0].Levels[j];
                i.Clip(new(l-1,top,width+2,26));
                foreach(var (k,v) in values.Index()){
                    if(k==0||old==v.Levels[j])continue;
                    double curr=X(k);
                    if(curr>l+width)break;
                    if(curr>=l){
                        i.L(last,Y(old),curr,Y(old),old<0?Dim:tone,1.6);
                        i.L(curr,Y(old),curr,Y(v.Levels[j]),tone,1.4);last=curr;
                    }
                    old=v.Levels[j];
                }
                i.L(last,Y(old),l+width,Y(old),old<0?Dim:tone,1.6);
                i.Pop();
            }
            for(int a=0;a<values.Length;a++)if(X(a)>=l&&X(a)<=l+width){
                i.Circle(X(a),i.H-10,a==cursor?4:2.5,a==cursor?Gold:Sub);
            }
            double at=X(cursor);
            if(at>=l&&at<=l+width)i.L(at,25,at,i.H-15,Gold,1.4);
            if(i.Pointer.X>=l&&i.Pointer.X<=l+width){
                double hover=X(Nearest(i.Pointer.X));
                if(hover>=l&&hover<=l+width)i.L(hover,26,hover,i.H-15,Alpha(Ice,.6));
            }
        };
        void Save(bool vcd,bool entire){
            string ext=vcd?"vcd":"csv";
            var dialog=new SaveFileDialog{FileName=$"{scope.Die.Key}-{cell.Name}-C{C.Cycle}-{scope.Corner}"+(entire?"-all.":".")+ext,
                Filter=vcd?"Value Change Dump|*.vcd":"逐事件读数|*.csv"};
            if(dialog.ShowDialog(this)!=true)return;
            try{
                using var file=dialog.OpenFile();
                if(vcd)scope.SaveVcd(file,entire);else scope.SaveTable(file);
                feedback.Text="已保存   "+dialog.FileName;
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or InvalidOperationException){feedback.Text=e.Message;}
        }
        Refresh();
    }
}

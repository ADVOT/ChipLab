using ChipLab.Silicon;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    Task clockScene=Task.CompletedTask;
    int treeCell=-1,treeEdge=-1,treePs=-1,treeCount=-1;
    bool treeRise;
    void ClockExplorer(int select=-1,int corner=-1,bool rise=true,Micro? source=null){
        var m=source??Glass;
        if(m==null||!RealLayer&&!quadOpen||m.D.Storage.Length==0||m.Ports==null){
            Notify("请先打开带触发器的物理版图");return;
        }
        if(!GetDelays(m))return;
        var p=Sheet("时钟树    /    "+m.D.Key.ToUpperInvariant(),"",1126);
        var page=overlay;var die=m.D;
        int k=corner>=0?corner:m.UserDelay&&m.Corner>=0?m.Corner:0;
        p.Children.Add(Para($"正在从 {die.Storage.Length:N0} 个 CLK 接收端回查实际布线…",13.2,Sub));
        async Task Create(){
            try{
                var (field,lens)=await Task.Run(()=>{
                    var tree=new ClockTree(m.Timing!,m.Ports);
                    return (new ClockField(tree,k,rise),new Lens(die,Projection.All(die,1040),Films.Main));
                });
                if(overlay!=page)return;
                p.Children.Clear();
                ClockSheet(m,field,lens,p,select>=0?select:m.Cell);
            }catch(Exception e){
                if(App.Testing)throw;
                if(overlay!=page)return;
                p.Children.Clear();p.Children.Add(Para("时钟树检查失败。"+e.Message,13.4,Red));
            }
        }
        clockScene=Create();
    }
    void ClockSheet(Micro m,ClockField field,Lens lens,StackPanel root,int target){
        var page=overlay!;
        var tree=field.Tree;var d=tree.Die;var timing=tree.Timing;int k=field.Corner;
        var dim=field.Extent;var index=timing.Header.Corners[k];
        int endpoint=tree.Receivers.TryGetValue(target,out var h)&&h.Last?target:dim.Last;
        bool rise=field.Rising;int sample=dim.LastPs;
        var view=lens.P;
        var photo=new WriteableBitmap(view.Width,view.Height,96,96,PixelFormats.Bgr32,null);
        ClockArc[] trace=[];MaskWalk[] span=[];
        int chosen=0,reference=endpoint;
        double zoom=1,cx=d.Width*.5,cy=d.Height*.5;
        double scale=1,offsetX=0,offsetY=0;
        int arrived=0;
        var focusTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(115)};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(54)};
        page.Unloaded+=(_,_)=>timer.Stop();
        var toolbar=GridOf([-1,0,0,0,0],[0]);
        var status=Para("",13.5,Ice);toolbar.Add(status.Margin(0,7));
        root.Children.Add(toolbar);
        var cols=GridOf([-1,13,-1],[0]);
        root.Children.Add(cols.Margin(0,7));
        var map=cols.Add(new Sketch{Height=392,InvalidateOnMove=false});
        var aside=new StackPanel();cols.Add(aside,2);
        var title=Txt("",14.3,Bright,true,true);aside.Children.Add(title.Margin(0,0,0,2));
        var owner=Para("",12.4,Sub);aside.Children.Add(owner);
        var links=new Sketch{Height=229,InvalidateOnMove=true};aside.Children.Add(links.Margin(0,6,0,7));
        var detail=Para("",12.5,Bright);detail.MinHeight=48;aside.Children.Add(detail);
        var buttons=new WrapPanel();aside.Children.Add(buttons.Margin(0,4));
        buttons.Children.Add(Btn("放大这段",ZoomToSegment,"search",accent:true));
        if(!quadOpen)buttons.Children.Add(Btn("沿导体追踪",()=>BindWire(m,span[chosen],false),"probe").Margin(7));
        buttons.Children.Add(Btn("定位接收管",Visit).Margin(7));
        buttons.Children.Add(Btn("对照两端",Compare).Margin(7));
        var bar=new Sketch{Height=69};root.Children.Add(bar.Margin(0,4));
        var tools=GridOf([0,0,0,0,-1],[0]);
        root.Children.Add(tools.Margin(0,9));
        var reading=Txt("",13.1,Ice,true,true);reading.HorizontalAlignment=HorizontalAlignment.Right;
        tools.Add(reading.Margin(5,6),4);
        var corners=new WrapPanel();root.Children.Add(corners.Margin(0,9));
        foreach(var (n,c) in timing.Header.Corners.Index())
            corners.Children.Add(Btn(c.Short,()=>ClockExplorer(endpoint,n,rise,m),accent:k==n,tip:c.Name+" · "+c.Rc).Margin(0,0,5,3));
        root.Children.Add(Para("单击裸片选最近的触发器，滚轮缩放，拖动平移。青色表示该网时钟接收端均已到达，紫色表示仍有接收端等待。金色为选中路径，白色为当前段。",12.4,Sub).Margin(0,6));
        root.Children.Add(Para("时钟从核心端口出发。SDF 按引脚给出整皮秒延迟，首段含外部驱动模型。图上没有推算沿线位置。首末到达差是全树范围，不等于某条数据路径的建立或保持裕量。",12.2,Dim).Margin(0,4));
        var events=field.Times.Values.SelectMany(a=>new[]{a.PinPs,a.ExitPs}).Append(0).Distinct().Order().ToArray();
        toolbar.Add(Btn("最早到达",()=>Choose(dim.First),flat:true),1);
        toolbar.Add(Btn("最晚到达",()=>Choose(dim.Last),flat:true),2);
        toolbar.Add(Btn(rise?"看下降沿":"看上升沿",()=>ClockExplorer(endpoint,k,!rise,m),"time").Margin(8),3);
        toolbar.Add(Btn("回到全景",Fit,flat:true).Margin(8),4);
        tools.Add(Btn("播放时钟沿",Play,"time",accent:true));
        tools.Add(Btn("暂停",()=>timer.Stop(),flat:true).Margin(8),1);
        tools.Add(Btn("上一事件",()=>Navigate(-1),flat:true),2);
        tools.Add(Btn("下一事件",()=>Navigate(1),flat:true),3);
        void Tick(int ps){
            sample=Math.Clamp(ps,0,dim.LastPs);treePs=sample;
            lens.ClockMap(field,sample,span,chosen);
            photo.WritePixels(new(0,0,view.Width,view.Height),lens.Active,view.Width*4,0);
            arrived=field.Arrived(sample);treeCount=arrived;treeCell=endpoint;treeEdge=chosen;treeRise=rise;
            reading.Text=$"{sample:N0} ps   ·   已到达 {arrived:N0} / {dim.Total:N0}   ·   目标 {field.Times[endpoint].PinPs:N0} ps";
            map.InvalidateVisual();links.InvalidateVisual();bar.InvalidateVisual();
        }
        void Choose(int j){
            timer.Stop();endpoint=j;
            trace=tree.Trace(j,k,rise);
            span=trace.Select(t=>tree.Walk(t.Hop)).ToArray();
            var cell=d.Chips[j];
            title.Text=cell.Name+"    /    "+cell.M.Name+"    ·    "+trace[^1].PinPs.ToString("N0")+" ps";
            owner.Text=PathLabel(m,j)+$"    ·    {trace.Length-1} 级驱动    ·    引脚间互连 {trace.Sum(e=>e.WirePs)} ps";
            status.Text=$"{index.Id}     {(rise?"↑":"↓")}    首末相差 {dim.Spread} ps    /    {dim.FirstPs:N0} – {dim.LastPs:N0} ps";
            Select(trace.Length-1);
        }
        void Select(int i){
            chosen=i;var hop=trace[i].Hop;
            var path=span[i];int cuts=path.Path.Count(n=>path.Graph.Tiles[n].Via);
            string start=hop.Source<0?"clk":d.Chips[hop.Source].Name;
            detail.Text=$"{d.Nets[hop.Net]}     {start} → {d.Chips[hop.Target].Name}.{d.Chips[hop.Target].M.Pins[hop.Pin]}\n"+
                $"{path.Path.Length} 块导电图形，{cuts} 个接触孔或通孔    ·    下游 {tree.Leaves[hop.Target]:N0} 个 CLK";
            Tick(sample);
        }
        void Visit(){
            var gate=span[chosen].Finish;CloseSheet();
            if(quadOpen)QuadChoose(gate.Cell,gate.Mos,span[chosen].Graph.Net);
            else PickChannel(d.Chips[gate.Cell].FirstDevice+gate.Mos,true);
        }
        void Compare(){
            if(reference==endpoint)reference=endpoint==dim.First?dim.Last:dim.First;
            ClockContrast(m,field,endpoint,reference);
        }
        void Fit(){
            cx=d.Width*.5;cy=d.Height*.5;zoom=1;Invalidate();
        }
        void ZoomToSegment(){
            var w=span[chosen];var box=w.Graph.Extent(w.Path);
            cx=box.X;cy=box.Y;
            zoom=Math.Clamp(.75*Math.Min((double)d.Width/(box.Width+1200),(double)d.Height/(box.Height+1200)),1,1024);
            Invalidate();
        }
        void Navigate(int direction){
            timer.Stop();int next=Array.BinarySearch(events,sample);
            next=next>=0?next+direction:~next+(direction<0?-1:0);
            Tick(events[Math.Clamp(next,0,events.Length-1)]);
        }
        void Play(){
            if(sample==dim.LastPs)Tick(0);
            timer.Start();
        }
        timer.Tick+=(_,_)=>{
            if(page!=overlay||sample>=dim.LastPs){timer.Stop();return;}
            int delta=sample<dim.FirstPs?Math.Max(1,dim.FirstPs/42):Math.Max(1,dim.Spread/34);
            Tick(Math.Min(sample+delta,sample<dim.FirstPs?dim.FirstPs:dim.LastPs));
        };
        // The initial overview is cached. After a zoom or pan, project the
        // GDS again at the new scale instead of magnifying a screenshot.
        var full=lens;var coarse=photo;
        page.Unloaded+=(_,_)=>focusTimer.Stop();
        void Invalidate(){
            cx=Math.Clamp(cx,0,d.Width);cy=Math.Clamp(cy,0,d.Height);
            focusTimer.Stop();focusTimer.Start();map.InvalidateVisual();
        }
        focusTimer.Tick+=(_,_)=>{
            focusTimer.Stop();if(page!=overlay)return;
            if(zoom==1){
                lens=full;view=lens.P;photo=coarse;
            }else{
                double px=2*zoom*Math.Min((map.ActualWidth-18)/d.Width,(map.ActualHeight-16)/d.Height);
                int w=Math.Max(128,(int)map.ActualWidth*2),h=Math.Max(128,(int)map.ActualHeight*2);
                view=new(w,h,cx-w/(2*px),cy+h/(2*px),px);
                lens=new Lens(d,view,Films.Main);
                photo=new WriteableBitmap(w,h,96,96,PixelFormats.Bgr32,null);
            }
            Tick(sample);
        };
        map.Wheel=(pt,step)=>{
            double next=Math.Clamp(zoom*Math.Pow(1.3,step),1,1024);
            if(next==1){Fit();return;}
            cx+=(pt.X-map.ActualWidth*.5)/scale*(1-zoom/next);
            cy-=(pt.Y-map.ActualHeight*.5)/scale*(1-zoom/next);
            zoom=next;Invalidate();
        };
        map.Pan=(_,delta)=>{cx-=delta.X/scale;cy+=delta.Y/scale;Invalidate();};
        map.Tap=(pt,twice)=>{
            double x=(pt.X-offsetX)/scale,y=(offsetY-pt.Y)/scale;
            if(x<0||x>d.Width||y<0||y>d.Height)return;
            reference=endpoint;Choose(field.Nearest(x,y));
            if(twice)ZoomToSegment();
        };
        map.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,8,Line);
            scale=zoom*Math.Min((i.W-18)/d.Width,(i.H-16)/d.Height);
            offsetX=i.W*.5-cx*scale;offsetY=i.H*.5+cy*scale;
            double X(double x)=>offsetX+x*scale;
            double Y(double y)=>offsetY-y*scale;
            i.Clip(new(1,1,i.W-2,i.H-2));
            i.D.DrawImage(photo,new(X(view.Left),Y(view.Top),view.Width*scale/view.PixelsPerNm,view.Height*scale/view.PixelsPerNm));
            var pad=tree.Port.Box();i.Circle(X(pad.X),Y(pad.Y),4,Ice,Bg,1.5);
            foreach(var (n,step) in span.Index()){
                var pin=step.Finish;
                double x=X(pin.X),y=Y(pin.Y);
                if(n==chosen)i.Circle(x,y,8,"",Bright,1.6);
                if(n==span.Length-1)i.Circle(x,y,11,"",Gold,1.5);
                i.Circle(x,y,2.9,sample>=trace[n].PinPs?Gold:Pane,Bg,1.1);
            }
            i.Rect(9,9,117,25,"#ED101925",4);
            i.T("GDS  ·  "+zoom.ToString("0.0")+" ×",17,14,11.6,Ice,true,1);
            i.Pop();
        };
        links.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            double rh=(i.H-33)/trace.Length;
            double left=i.W*.42,w=i.W-left-165;
            i.T("接收端",11,7,12.2,Sub,true);
            i.T("线",i.W-147,7,12,Ice,true);
            i.T("门",i.W-96,7,12,Mint,true);
            i.T("到达 ps",i.W-10,7,12.2,Sub,true,0,0,1);
            foreach(var (j,arc) in trace.Index()){
                var hop=arc.Hop;var cell=d.Chips[hop.Target];
                double y=28+j*rh;
                var area=new Rect(5,y,i.W-10,rh);
                if(i.Over(area)||j==chosen)i.Rect(5,y,i.W-10,rh,j==chosen?Teal:Pane,3);
                double center=y+rh*.5;
                string shell=(j+1).ToString("D2")+"   "+cell.Name;
                double size=Math.Clamp(rh-1.2,10.8,12.3);
                i.T(shell,11,center-size*.69,size,arc.PinPs<=sample?Bright:Sub,j==chosen,1,left-14);
                if(w>4){
                    double pos(int ps)=>left+w*ps/Math.Max(1,dim.LastPs);
                    i.L(left,center,left+w,center,Line2);
                    i.L(pos(arc.DrivePs),center,pos(arc.PinPs),center,Ice,4);
                    i.L(pos(arc.PinPs),center,pos(arc.ExitPs),center,Mint,4);
                    i.Circle(pos(arc.PinPs),center,1.9,j==chosen?Gold:Ice);
                }
                i.T(arc.WirePs.ToString(),i.W-129,center-size*.69,size,Ice,false,1,0,1);
                i.T(hop.Last?"—":arc.CellPs.ToString(),i.W-79,center-size*.69,size,Mint,false,1,0,1);
                i.T(arc.PinPs.ToString(),i.W-12,center-size*.69,size,j==chosen?Gold:Bright,true,1,0,1);
                i.Target(area,"clk-part-"+j,()=>{timer.Stop();sample=arc.PinPs;Select(j);},
                    cell.Name+"  /  "+cell.M.Name+$"\n输入 {arc.PinPs} ps"+(hop.Last?"":$"   输出 {arc.ExitPs} ps"));
            }
        };
        bar.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            double left=16,w=i.W-32;
            double X(int ps)=>left+w*ps/Math.Max(1,dim.LastPs);
            i.T("核心端口   0 ps",left,8,12.1,Sub,true);
            i.T("当前 "+sample.ToString("N0")+" ps",i.W*.5,8,12.3,Gold,true,1,0,.5);
            i.T("全部接收   "+dim.LastPs.ToString("N0")+" ps",i.W-left,8,12.2,Sub,true,0,0,1);
            i.L(left,48,left+w,48,Line2,3);
            i.L(X(dim.FirstPs),48,X(dim.LastPs),48,Lilac,5);
            i.L(left,48,X(sample),48,Mint,3);
            foreach(var q in trace){
                double x=X(q.PinPs);i.L(x,38,x,56,Ice,1.3);
            }
            i.Circle(X(sample),48,5.3,Gold,Bg,1.4);
        };
        void Seek(Point pt){
            timer.Stop();Tick((int)Math.Round((pt.X-16)*dim.LastPs/Math.Max(1,bar.ActualWidth-32)));
        }
        bar.Tap=(pt,_)=>Seek(pt);bar.Pan=(pt,_)=>Seek(pt);
        Choose(endpoint);
    }
    void ClockContrast(Micro m,ClockField field,int a,int b){
        var tree=field.Tree;var d=tree.Die;var timing=tree.Timing;
        var pane=Sheet("时钟树    /    两个接收端","从同一核心端口的同一次边沿出发，比较两个 CLK 引脚。可以先在裸片上点击两个位置，或直接比较首个与末个到达位置。",896);
        var routeA=tree.Trace(a,field.Corner,field.Rising);
        var routeB=tree.Trace(b,field.Corner,field.Rising);
        int shared=routeA.Zip(routeB).TakeWhile(t=>t.First.Hop==t.Second.Hop).Count();
        DocLine(pane,"接收端 A",d.Chips[a].Name+"     "+PathLabel(m,a),Mint);
        DocLine(pane,"接收端 B",d.Chips[b].Name+"     "+PathLabel(m,b),Ice);
        string last=shared==0?"clk":d.Chips[routeA[shared-1].Hop.Target].Name;
        DocLine(pane,"共同经过",$"{shared} 个相同接收端，最后为 {last}。两端差值按 B 减 A 计算，正数表示 B 更晚。");
        var table=GridOf([-1.8,-1,-1,-1,-1,-1,-1],Enumerable.Repeat(0d,10).ToArray());
        foreach(var (j,text) in new[]{"条件 / ps","A ↑","B ↑","差 ↑","A ↓","B ↓","差 ↓"}.Index())
            table.Add(Txt(text,12.6,j==3||j==6?Gold:Sub,true).Margin(0,3),j);
        for(int k=0;k<9;k++){
            var ad=tree.Trace(a,k,false)[^1].PinPs;var bd=tree.Trace(b,k,false)[^1].PinPs;
            int au=timing.ClockAt[k][a],bu=timing.ClockAt[k][b];
            string Sign(int x)=>x.ToString("+0;-0;0");
            foreach(var (j,text) in new[]{timing.Header.Corners[k].Short,au.ToString(),bu.ToString(),Sign(bu-au),ad.ToString(),bd.ToString(),Sign(bd-ad)}.Index())
                table.Add(Txt(text,13.2,j==3||j==6?Gold:k==field.Corner?Mint:Bright,k==field.Corner,true).Margin(0,5),j,k+1);
        }
        pane.Children.Add(Box(table,Bg,Line,8,new(15,12,15,12)).Margin(0,14));
        pane.Children.Add(Para("两端可以没有数据连接。该表只对比由布线与缓冲引起的时钟到达时间，不能单独据此判断能否正确采样。",12.7,Sub).Margin(0,11));
        var row=new WrapPanel();pane.Children.Add(row.Margin(0,10));
        row.Children.Add(Btn("查看 A 的路径",()=>ClockExplorer(a,field.Corner,field.Rising,m),"right",accent:true));
        row.Children.Add(Btn("查看 B 的路径",()=>ClockExplorer(b,field.Corner,field.Rising,m),"right").Margin(9));
        row.Children.Add(Btn("全树首末对比",()=>ClockContrast(m,field,field.Extent.First,field.Extent.Last),flat:true).Margin(12));
    }
}

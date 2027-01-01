using ChipLab.Silicon;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    Task staScene=Task.CompletedTask;
    int staIndex,staArm,staCorner;
    TimingRoute? staSelection;
    StaticSpan? staLink;
    double staTrial;
    void StaticExplorer(int corner=-1,Micro? source=null,string category="",bool late=true){
        var m=source??Glass;
        if(m==null||!RealLayer&&!quadOpen||m.Ports==null){Notify("请先打开物理版图");return;}
        if(!GetDelays(m))return;
        var d=m.D;
        var panel=Sheet("静态时序路径    /    "+d.Key.ToUpperInvariant(),"",1158);
        var page=overlay;
        panel.Children.Add(Para("正在复核引脚、时序弧和版图坐标…",13.3,Sub));
        async Task Load(){
            try{
                var (pack,lens)=await Task.Run(()=>(new TimingPaths(m.Timing!,m.Ports,Path.Combine(App.Data,"Silicon",d.Key+".sta.gz")),
                    new Lens(d,Projection.All(d,1080),Films.Main)));
                if(page!=overlay)return;
                panel.Children.Clear();
                StaPanel(m,panel,pack,lens,corner>=0?corner:m.UserDelay&&m.Corner>=0?m.Corner:0,category,late);
            }catch(Exception ex){
                if(App.Testing)throw;
                if(page!=overlay)return;
                panel.Children.Clear();panel.Children.Add(Para("静态路径加载失败。"+ex.Message,13.1,Red));
            }
        }
        staScene=Load();
    }
    void StaPanel(Micro m,StackPanel panel,TimingPaths pack,Lens lens,int k,string initial,bool late){
        var d=m.D;var archive=pack.Record;var table=pack.Timing;
        var page=overlay;
        var full=lens;
        var kind=initial!=""?initial:archive.Tap!=""?"carry":d.Storage.Length>0?"storage":"ports";
        int part=1,chosen=0,first=0;
        int rows=9;
        StaticSpan[][] arms=[];
        TimingRoute route=null!;
        string[] colors=[Ice,Mint,Lilac],labels=["发射时钟","数据","捕获时钟"];
        var filters=new WrapPanel();panel.Children.Add(filters);
        var summary=new Sketch{Height=70};panel.Children.Add(summary.Margin(0,8));
        var grid=GridOf([-.94,14,-1],[0]);
        panel.Children.Add(grid.Margin(0,9));
        var map=grid.Add(new Sketch{Height=375,InvalidateOnMove=false});
        var aside=new StackPanel();grid.Add(aside,2);
        var head=Txt("",14.4,Bright,true,true);aside.Children.Add(head);
        var groups=new WrapPanel();aside.Children.Add(groups.Margin(0,5));
        var list=new Sketch{Height=228,InvalidateOnMove=true};
        aside.Children.Add(list.Margin(0,5));
        var address=Txt("",12.9,Gold,true,true);aside.Children.Add(address.Margin(0,6));
        var desc=Para("",12.5,Sub);aside.Children.Add(desc.Margin(0,2));
        var nav=new WrapPanel();panel.Children.Add(nav.Margin(0,7));
        var corners=new WrapPanel();panel.Children.Add(corners.Margin(0,6));
        var binding=Para("",12.8,Sub);panel.Children.Add(binding.Margin(0,6));
        panel.Children.Add(Para("静态报告给出约束下的路径，无法据此认定这条指令使它翻转。每段只标出引脚之间实际相连的一条导体通路，门内的输入与输出由时序弧关联。",12.2,Dim).Margin(0,5));
        Projection vp=lens.P;
        var photo=new WriteableBitmap(vp.Width,vp.Height,96,96,PixelFormats.Bgr32,null);var coarse=photo;
        double zoom=1,cx=d.Width*.5,cy=d.Height*.5,ox=0,oy=0,scale=1;
        var redraw=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
        if(page!=null)page.Unloaded+=(_,_)=>redraw.Stop();
        StaticSpan[] Chain()=>arms[part];
        StaticSpan At()=>Chain()[chosen];
        void Refresh(){
            lens.StaticMap(arms,part,chosen);
            photo.WritePixels(new(0,0,vp.Width,vp.Height),lens.Active,vp.Width*4,0);
            map.InvalidateVisual();
        }
        void SetScale(){
            redraw.Stop();if(page!=overlay)return;
            if(zoom<=1){lens=full;vp=full.P;photo=coarse;}
            else{
                int w=Math.Max(100,(int)map.ActualWidth*2),h=Math.Max(100,(int)map.ActualHeight*2);
                double px=zoom*Math.Min((w-36d)/d.Width,(h-32d)/d.Height);
                vp=new(w,h,cx-w/(2*px),cy+h/(2*px),px);
                lens=new Lens(d,vp,Films.Main);
                photo=new(w,h,96,96,PixelFormats.Bgr32,null);
            }
            Refresh();
        }
        redraw.Tick+=(_,_)=>SetScale();
        void Fit(){
            zoom=1;cx=d.Width*.5;cy=d.Height*.5;SetScale();
        }
        void Zoom(){
            var w=At().Walk;var b=w.Graph.Extent(w.Path);
            zoom=Math.Clamp(.77*Math.Min((double)d.Width/(b.Width+800),(double)d.Height/(b.Height+800)),1,2048);
            cx=b.X;cy=b.Y;SetScale();
        }
        void Pan(){
            cx=Math.Clamp(cx,0,d.Width);cy=Math.Clamp(cy,0,d.Height);
            map.InvalidateVisual();redraw.Stop();redraw.Start();
        }
        map.Pan=(_,v)=>{cx-=v.X/scale;cy+=v.Y/scale;Pan();};
        map.Wheel=(p,step)=>{
            var z=Math.Clamp(zoom*Math.Pow(1.32,step),1,2048);
            if(z<=1){Fit();return;}
            cx+=(p.X-map.ActualWidth*.5)/scale*(1-zoom/z);cy-=(p.Y-map.ActualHeight*.5)/scale*(1-zoom/z);
            zoom=z;Pan();
        };
        map.Tap=(p,twice)=>{
            double x=(p.X-ox)/scale,y=(oy-p.Y)/scale;
            double delta=double.PositiveInfinity;int best=0;
            foreach(var (j,a) in Chain().Index())foreach(int n in a.Walk.Path){
                var b=a.Walk.Graph.Tiles[n].Box;
                double dx=x-Math.Clamp(x,b.Left,b.Right),dy=y-Math.Clamp(y,b.Bottom,b.Top);
                double dist=dx*dx+dy*dy;
                if(dist<delta){delta=dist;best=j;}
            }
            Pick(best);if(twice)Zoom();
        };
        map.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);i.Clip(new(1,1,i.W-2,i.H-2));
            scale=zoom*Math.Min((i.W-18)/d.Width,(i.H-16)/d.Height);
            ox=i.W*.5-cx*scale;oy=i.H*.5+cy*scale;
            double X(int x)=>ox+x*scale;
            double Y(int y)=>oy-y*scale;
            i.D.DrawImage(photo,new Rect(ox+vp.Left*scale,oy-vp.Top*scale,vp.Width*scale/vp.PixelsPerNm,vp.Height*scale/vp.PixelsPerNm));
            var w=At().Walk;
            foreach(var edge in Chain()){
                var t=edge.Walk.Finish;
                i.Circle(X(t.X),Y(t.Y),1.6,colors[part]);
            }
            foreach(var t in new[]{w.Start,w.Finish}){
                i.Circle(X(t.X),Y(t.Y),7,"",Gold,1.5);i.Circle(X(t.X),Y(t.Y),2.5,Bright);
            }
            i.Rect(9,9,120,24,"#ED101925",4);
            i.T("GDS    "+zoom.ToString("0.#")+" ×",18,14,11.8,Ice,true,1);
            i.Rect(9,i.H-30,Math.Min(327,i.W-18),22,"#ED101925",4);
            i.T("发射 CLK",17,i.H-27,11.8,Ice,true);
            i.T("数据",93,i.H-27,11.8,Mint,true);
            i.T("捕获 CLK",143,i.H-27,11.8,Lilac,true);
            i.T("已选导体",225,i.H-27,11.8,Gold,true);i.Pop();
        };
        void Pick(int index){
            chosen=staIndex=Math.Clamp(index,0,Chain().Length-1);staArm=part;
            var v=At();staLink=v;
            var a=v.A;var b=v.B;
            if(chosen<first||chosen>=first+rows)first=Math.Clamp(chosen-rows/2,0,Math.Max(0,Chain().Length-rows));
            address.Text=$"{chosen+1} / {Chain().Length}     {a.Node} {a.Edge}  →  {b.Node} {b.Edge}     {a.Net}";
            string firstLine=$"{(a.Port?"输入驱动":a.Master)} {a.Delay*1000:F2} ps    ·    导线 {b.Delay*1000:F2} ps    ·    接收沿 {b.Slew*1000:F2} ps";
            string second=$"负载 {a.Cap*1000:F2} fF    ·    扇出 {a.Fanout}    ·    到达 {b.Time:F6} ns";
            string src=PathLabel(m,v.Walk.Start.Cell>=0?v.Walk.Start.Cell:v.Walk.Finish.Cell);
            desc.Text=firstLine+"\n"+second+"\n"+(src.Length>57?"…"+src[^56..]:src);
            list.InvalidateVisual();
            string gate=a.Port?"首段互连含端口驱动":$"门弧 {a.Triple} ps"+(a.Alternatives>1?$"（{a.Alternatives} 条候选）":"");
            binding.Text=$"SDF 早 / 中 / 晚    ·    {gate}    ·    互连 {b.Triple} ps    ·    事件回放选用 {(v.SdfCell is int cell?cell+" + ":"")}{v.SdfNet} ps    ·    静态检查取{(late?"晚":"早")}分析值";
            Refresh();
        }
        void ChangePart(int a,int wanted=-1){
            groups.Children.Clear();
            part=arms[a].Length>0?a:1;first=0;
            foreach(var (i,arm) in arms.Index())if(arm.Length!=0)
                groups.Children.Add(Btn(labels[i]+"  "+arm.Length,()=>ChangePart(i),accent:i==part).Margin(0,0,6,0));
            int selected=wanted<0?Array.FindIndex(Chain(),s=>s.A.Node==archive.Tap):wanted;
            if(selected<0)selected=part==1?Array.IndexOf(Chain(),Chain().MaxBy(x=>x.A.Delay+x.B.Delay)):Chain().Length-1;
            Pick(selected);Fit();
        }
        void Select(int n,string f,bool check){
            k=staCorner=n;kind=f;late=check;
            var targets=pack.Groups[n].Paths;
            route=staSelection=targets.Single(t=>t.Category==kind&&t.Late==check);
            arms=Enumerable.Range(0,3).Select(u=>pack.Bind(k,route,u)).ToArray();
            var c=table.Header.Corners[n];
            head.Text=$"{route.Start}  →  {route.End}     ·     {c.Short}";
            filters.Children.Clear();
            foreach(var t in targets)
                filters.Children.Add(Btn(t.Category=="carry"?"进位 15":(t.Category switch{"ports"=>"全组","storage"=>"内部",_=>"复位"})+" · "+t.Test,
                    ()=>Select(k,t.Category,t.Late),accent:t==route,tip:t.Name+" · "+t.Test+"   "+t.Slack.ToString("F5")+" ns").Margin(0,0,5,3));
            corners.Children.Clear();
            foreach(var (j,v) in table.Header.Corners.Index())
                corners.Children.Add(Btn(v.Short,()=>Select(j,kind,late),accent:j==n,tip:v.Name+" · "+v.Rc).Margin(0,0,5,2));
            summary.InvalidateVisual();
            ChangePart(1);
        }
        void Jump(){
            var w=At().Walk;
            var pin=w.Finish.Cell<0?w.Start:w.Finish;
            CloseSheet();
            if(quadOpen)QuadChoose(pin.Cell,pin.Mos,w.Graph.Net);
            else PickChannel(d.Chips[pin.Cell].FirstDevice+pin.Mos,true);
        }
        void Move(int step){
            bool near=zoom>1;
            Pick(chosen+step);if(near)Zoom();
        }
        void Nav(string title,Action click,string icon="",bool main=false)=>nav.Children.Add(Btn(title,click,icon,accent:main).Margin(0,0,6,3));
        Nav("上一段",()=>Move(-1),"back");Nav("下一段",()=>Move(1),"right");
        Nav("放大互连",Zoom,"search",true);Nav("全景",Fit);
        if(!quadOpen)Nav("沿导体追踪",()=>BindWire(m,At().Walk,false),"probe");
        Nav("定位电极",Jump);Nav("裕量怎么算",()=>StaBudget(m,pack,k,route),"time");
        if(archive.Tap!="")Nav("进位位置",()=>{Select(k,"carry",true);Zoom();});
        summary.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            var items=new[]{(route.Name+" · "+route.Test,archive.Period.ToString("0.#")+" ns 周期",Bright),
                ("到达时间",route.Arrival.ToString("F5")+" ns",Ice),("要求时间",route.Required.ToString("F5")+" ns",Lilac),
                (late?"要求 − 到达":"到达 − 要求",route.Slack.ToString("+0.00000;-0.00000;0")+" ns",route.Slack<0?Red:Mint)};
            double w=i.W/4;
            foreach(var (j,v) in items.Index()){
                double x=j*w;
                if(j>0)i.L(x,11,x,i.H-11,Line);
                i.T(v.Item1,x+16,9,12.4,Sub,true,0,w-25);
                i.T(v.Item2,x+16,30,18,v.Item3,true,1,w-25);
            }
        };
        list.Wheel=(_,n)=>{first=Math.Clamp(first-(int)Math.Round(n)*3,0,Math.Max(0,Chain().Length-rows));list.InvalidateVisual();};
        list.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);
            var chain=Chain();
            double rh=(i.H-29)/rows,mx=chain.Max(s=>s.A.Delay+s.B.Delay);
            double l=i.W*.34,right=i.W-208;
            i.T("驱动端",11,6,12.1,Sub,true);
            i.T("门 / 驱动 ps",i.W-145,6,11.9,Mint,true,0,0,1);
            i.T("线 ps",i.W-92,6,11.9,Ice,true,0,0,1);
            i.T("到达 ns",i.W-12,6,11.9,Sub,true,0,0,1);
            for(int j=first;j<Math.Min(first+rows,chain.Length);j++){
                int id=j;
                double y=26+(id-first)*rh;
                var q=chain[id];
                var rect=new Rect(4,y,i.W-8,rh);
                if(id==chosen||i.Over(rect))i.Rect(4,y,i.W-8,rh,id==chosen?Teal:Pane,3);
                string name=$"{id+1,3}  {q.A.Node} {q.A.Edge}";
                i.T(name,8,y+3,11.8,id==chosen?Gold:Bright,id==chosen,1,Math.Max(45,l-10));
                if(right-l>6&&mx>0){
                    double s=(right-l)/mx,dy=y+rh*.5;
                    i.L(l,dy,right,dy,Line2,2);
                    i.L(l,dy,l+s*q.A.Delay,dy,Mint,4);
                    if(q.B.Delay>0)i.L(l+s*q.A.Delay,dy,l+s*(q.A.Delay+q.B.Delay),dy,Ice,4);
                }
                i.T((q.A.Delay*1000).ToString("F1"),i.W-145,y+3,12.2,Mint,false,1,0,1);
                i.T((q.B.Delay*1000).ToString("F2"),i.W-92,y+3,12.2,Ice,false,1,0,1);
                i.T(q.B.Time.ToString("F4"),i.W-12,y+3,12.2,chosen==id?Gold:Bright,true,1,0,1);
                i.Target(rect,"sta-part-"+id,()=>Pick(id),q.A.Node+" → "+q.B.Node+"   "+q.A.Net,()=>{Pick(id);Zoom();});
            }
        };
        Select(k,kind,late);
    }
}

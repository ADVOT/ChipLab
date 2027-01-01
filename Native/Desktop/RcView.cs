using ChipLab.Silicon;
using System.Text.Json;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    static string RcFile(Micro m)=>Path.Combine(App.Data,"Silicon",m.D.Key+".rc");
    static string CurveFile(Micro m)=>Path.Combine(App.Evidence,m.D.Key+".rc-wave.gz");
    static bool HasRc(Micro m)=>m.Ports!=null&&File.Exists(RcFile(m));
    static string TimeFs(double f)=>f<1000?f.ToString("0.###")+" fs":(f*.001).ToString("0.####")+" ps";
    static void WaveDiagram(Ink i,RcWave wave){
        var trial=wave.Trial;
        double start=wave.Fs[0],end=wave.Fs[^1]*.24;
        double x0=45,x1=i.W-21,top=32,bottom=i.H-25;
        i.Rect(0,0,i.W,i.H,"#0B1722",6,Line2);
        double X(double t)=>x0+(t-start)/(end-start)*(x1-x0);
        double Y(double v)=>bottom-v*(bottom-top);
        i.T($"ngspice    ·    归一化电平    /    {trial.Count:N0} 个实算样点",12,6,12,Sub,true);
        i.T("●  理想输入",i.W-179,6,12,Ice,true);
        i.T("●  接收端",i.W-85,6,12,Mint,true);
        for(int j=0;j<5;j++){
            double x=x0+(x1-x0)*j/4;
            i.L(x,top,x,bottom,Line2,.8);
            i.T(TimeFs(end*j/4),x,bottom+5,11.3,Sub,false,1,85,j==4?1:j==0?0:.5);
        }
        foreach(double v in new[]{0,.5,1}){
            double y=Y(v);i.T(v.ToString("0.0"),x0-7,y-8,11.6,Sub,true,1,32,1);
            i.L(x0,y,x1,y,Line2,.9);
        }
        i.Clip(new Rect(x0,top-2,x1-x0,bottom-top+4));
        var series=new List<Point>();var back=new List<Point>();
        for(int j=0;j<wave.Fs.Length;j++){
            double x=X(wave.Fs[j]);
            series.Add(new Point(x,Y(wave.Input[j])));
            back.Add(new Point(x,Y(wave.Output[j])));
            if(x>x1)break;
        }
        i.Poly(series.Concat(back.AsEnumerable().Reverse()).ToArray(),"#293CDEC4");
        i.Poly(series.ToArray(),"",Ice,1.7,false);
        i.Poly(back.ToArray(),"",Mint,1.9,false);
        i.Pop();
        double cursor=i.Pointer.X;
        if(cursor>x0&&cursor<x1&&i.Pointer.Y>=top&&i.Pointer.Y<=bottom){
            int j=Array.BinarySearch(wave.Fs,(cursor-x0)*end/(x1-x0));
            if(j<0)j=Math.Min(~j,wave.Fs.Length-1);
            double x=X(wave.Fs[j]);i.L(x,top,x,bottom,Sub);
            i.Circle(x,Y(wave.Input[j]),3.2,Ice);i.Circle(x,Y(wave.Output[j]),3.2,Mint);
            double l=Math.Clamp(x+(x>i.W/2?-174:8),5,i.W-170);
            i.Rect(l,top+4,163,53,"#FA101B2B",4,Line2);
            i.T(TimeFs(wave.Fs[j]),l+9,top+9,12,Bright,true,1);
            i.T($"{wave.Input[j]:0.0000}   /   {wave.Output[j]:0.0000}",l+9,top+30,12,Mint,true,1);
        }
    }
    void RcView(){
        if(!RealLayer||Glass is not Micro m)return;
        RcView(m,m.Wire);
    }
    void RcView(Micro m,MaskWalk? link,int alternate=-1,int variant=-1,int process=-1,bool rising=true,string requested=""){
        Stop();
        if(!HasRc(m)){Notify("此版图没有已核对的 SPEF。");return;}
        int net=alternate>=2?alternate:link?.Graph.Net??WhichLink(m).Net;
        if(net<2){Notify("请选择经过布线的数字信号。标准单元内部节点没有单独的 SPEF。");return;}
        m.Extracted??=new(m.D,m.Ports!,RcFile(m));
        m.Wired??=new(m.D);
        var atlas=m.Extracted;
        if(m.Experiments==null&&File.Exists(CurveFile(m)))m.Experiments=RcWave.Load(atlas,CurveFile(m));
        RcWave[] library=m.Experiments??[];
        bool narrow=ActualWidth<1170;
        if(variant<0)variant=m.Corner>=0?m.Corner/3:0;
        if(process<0)process=m.Corner>=0?m.Corner%3:0;
        int known=m.Wired.Fixed[net];
        int chosen=0;
        string title="互连寄生参数    /    "+m.D.Nets[net];
        var main=Sheet(title,"",1122);
        var options=new WrapPanel();main.Children.Add(options);
        var terminals=GridOf([-1,0,6,0],[0]);
        main.Children.Add(terminals.Margin(0,13));
        var description=terminals.Add(Txt("",14.6,Bright,true,true).Margin(1,5));
        var top=new Sketch{Height=87};main.Children.Add(top.Margin(0,8));
        var strip=new WrapPanel();main.Children.Add(strip.Margin(0,8));
        var detail=new StackPanel();main.Children.Add(detail.Margin(0,8));
        var explain=Para("",12,Sub);main.Children.Add(explain.Margin(0,8));
        var actions=new WrapPanel();main.Children.Add(actions.Margin(0,11));
        var note=Para("原始 SPEF 对应核心端子。电容按静止邻线计算，额外加入 Liberty 输入电容和核心输出的 25 fF 约束负载。理想驱动，不含门延时及外部焊盘负载。寄生节点没有独立 GDS 坐标。",11.9,Dim);
        main.Children.Add(note.Margin(0,9));
        int tab=0;bool initial=true;
        RcNetwork? previous=null;
        RcResult? solution=null;
        Button AddOption(WrapPanel bar,string s,Action onclick,bool on=false,int gap=5){
            var b=Btn(s,onclick,accent:on);
            b.Padding=new(narrow?9:12,5,narrow?9:12,5);
            bar.Children.Add(b.Margin(0,0,gap,3));return b;
        }
        void Next(int step){chosen+=step;requested="";Update();}
        Button prev=null!,next=null!;
        prev=terminals.Add(Btn("‹  上一端",()=>Next(-1)),1);
        next=terminals.Add(Btn("下一端  ›",()=>Next(1)),3);
        void Update(){
            var q=previous!=null&&previous.Variant==variant?previous:atlas.Read(net,variant);
            var sol=solution!=null&&solution.Tree==q&&solution.Pvt==process&&solution.Rise==rising?solution:q.Solve(process,rising);
            bool changed=previous!=q;previous=q;solution=sol;
            int[] receivers=Enumerable.Range(1,q.Nodes.Length-1).Where(n=>q.Nodes[n].Code>=-1).OrderBy(n=>q.Nodes[n].Code).ToArray();
            if(receivers.Length==0){CloseSheet();Notify("没有独立的接收引脚");return;}
            if(changed){
                int target=-1;
                if(requested!="")target=Array.FindIndex(receivers,j=>q.Label(j)==requested);
                if(target<0&&link?.Graph.Net==net){
                    foreach(var ep in new[]{link.Finish,link.Start}){
                        target=Array.IndexOf(receivers,q.Index(ep));if(target>=0)break;
                    }
                }
                if(target<0&&m.Cell>=0)target=Array.FindIndex(receivers,j=>q.Nodes[j].Cell==m.Cell&&q.Nodes[j].Pin==m.Node);
                chosen=target>=0?target:0;
            }
            chosen=Math.Clamp(chosen,0,receivers.Length-1);
            int selected=receivers[chosen];requested=q.Label(selected);
            var route=q.Branch(selected);
            prev.IsEnabled=chosen>0;next.IsEnabled=chosen<receivers.Length-1;
            options.Children.Clear();detail.Children.Clear();actions.Children.Clear();strip.Children.Clear();
            foreach(var (k,label) in new[]{"标称 RC","最小 RC","最大 RC"}.Index()){
                int t=k;AddOption(options,label,()=>{variant=t;Update();},variant==k,k==2?17:4);
            }
            foreach(var (k,label) in new[]{"TT  25°C","FF  −40°C","SS  100°C"}.Index()){
                int t=k;var b=AddOption(options,label,()=>{process=t;Update();},process==k,k==2?17:4);
                b.ToolTip=atlas.Header.Liberty[k].Id;
            }
            AddOption(options,"↑  上升",()=>{rising=true;Update();},rising);
            AddOption(options,"↓  下降",()=>{rising=false;Update();},!rising);
            description.Text=$"{q.Label(0)}    →    {q.Label(selected)}     ·    {chosen+1} / {receivers.Length}"+(known>=0?$"   ·   恒 {known}，仅作假设激励":"");
            description.ToolTip=description.Text;
            int end=selected;
            var wave=library.FirstOrDefault(w=>w.Trial.Net==net&&w.Trial.Sink==q.Label(end)&&
                w.Trial.Rc==atlas.Header.Variants[variant].Rc&&w.Trial.Pvt==atlas.Header.Liberty[process].Id&&w.Trial.Rise==rising);
            if(initial){tab=wave!=null?2:0;initial=false;}
            if(tab==2&&wave==null||tab==1&&q.Neighbors.Length==0)tab=0;
            top.Draw=i=>{
                double gap=7,w=(i.W-4*gap)/5;
                string[] tags=["路径电阻","对地电容","耦合电容","引脚与端口负载","响应一阶矩"];
                string[] vals=[$"{q.Ohms[end]:0.####} Ω",$"{q.Ground:0.####} fF",$"{q.Coupled:0.####} fF",$"{sol.Loads:0.####} fF",TimeFs(sol.MomentFs[end])];
                for(int j=0;j<5;j++){
                    double x=(w+gap)*j;
                    i.Rect(x,1,w,81,j==4?"#133036":"#101D28",6,j==4?"#387167":Line2);
                    i.T(tags[j],x+11,10,12,Sub,true,0,w-14);
                    i.T(vals[j],x+11,31,narrow?15.8:18.6,j==4?Mint:Bright,true,1,w-14);
                    i.T(j==0?"驱动到选定接收端":j==4?"Elmore  ·  理想源":"整条线网",x+11,58,11.7,Dim,false,0,w-14);
                }
            };top.InvalidateVisual();
            AddOption(strip,"电阻路径    "+(route.Length-1),()=>{tab=0;Update();},tab==0);
            AddOption(strip,"相邻线网    "+q.Neighbors.Select(a=>a.Net).Distinct().Count(),()=>{tab=1;Update();},tab==1).IsEnabled=q.Neighbors.Length>0;
            if(wave!=null)AddOption(strip,"ngspice 实验",()=>{tab=2;Update();},tab==2);
            if(known>=0)AddOption(strip,"固定输入来源",()=>{tab=3;Update();},tab==3);
            if(tab==0||tab==1){
                bool other=tab==1;
                var groups=other?q.Neighbors.GroupBy(a=>a.Net).OrderByDescending(l=>l.Sum(p=>p.Femtofarads)).ToArray():[];
                int count=other?groups.Length:route.Length;
                var labels=new Sketch{Height=27};
                detail.Children.Add(labels);
                double[] stops=[.014,.31,.507,.673,.83];
                var titles=other?new[]{"相邻线网","耦合支路","本侧节点数","合计 fF","占耦合总量"}:
                    new[]{"节点","上游 R · Ω","下游 C · fF","本段一阶矩","累计一阶矩"};
                labels.Draw=i=>{
                    for(int j=0;j<5;j++)i.T(titles[j],stops[j]*i.W,3,12,Sub,true,0,.25*i.W);
                };
                var rows=new Sketch{Height=32*count+1,InvalidateOnMove=true};
                detail.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=213,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
                rows.Draw=i=>{
                    for(int j=0;j<count;j++){
                        double y=32*j;
                        var box=new Rect(0,y,i.W-2,30);
                        string[] fields;string tooltip;
                        if(other){
                            var group=groups[j];int side=group.Key;
                            double cc=group.Sum(a=>a.Femtofarads);
                            fields=[m.D.Nets[side],group.Count().ToString(),group.Select(a=>a.Point).Distinct().Count().ToString(),
                                cc.ToString("0.######"),q.Coupled==0?"—":(cc/q.Coupled).ToString("P2")];
                            tooltip=string.Join("\n",group.Take(9).Select(a=>$"{q.Label(a.Point)}   ↔   {q.FarLabel(a)}    {a.Femtofarads:0.######} fF"))+
                                (group.Count()>9?"\n…":"")+"\n点击查看这条相邻线网的真实布线";
                            i.Target(box,"neighbor-"+side,()=>{CloseSheet();m.Mask=Films.Main;m.Trace=null;m.DeviceMode=false;SelectNet(m,side,true);},tooltip);
                        }else{
                            int t=route[j];
                            fields=[q.Label(t),t==0?"驱动端":q.Upstream[t].ToString("0.#####"),
                                sol.Below[t].ToString("0.#####"),t==0?"—":TimeFs(q.Upstream[t]*sol.Below[t]),TimeFs(sol.MomentFs[t])];
                            tooltip=q.Label(t)+$"     本节点电容 {sol.Shunt[t]:0.######} fF";
                            if(q.Nodes[t].Code< -1)tooltip+="    寄生节点仅按 SPEF 编号定位";
                            i.Target(box,"rc-resistor-"+j,()=>{},tooltip);
                        }
                        i.Rect(0,y,box.Width,box.Height,i.Over(box)?Lift:j%2==0?"#101F2B":"#0D1821",4);
                        for(int a=0;a<fields.Length;a++)i.T(fields[a],i.W*stops[a],y+5.5,12.6,a==4?Mint:a==0?Ice:Bright,a==0,1,
                            ((a==4?1:stops[a+1])-stops[a])*i.W-6);
                    }
                };
                explain.Text=other?"这里记录的是邻线间的耦合电容。悬停查看两侧节点，点击定位。此处未求解邻线同时切换的串扰。":
                    "从驱动到接收端，逐段累加 R × 其下游的总电容。1 Ω × 1 fF = 1 fs。该值是一阶矩，不能直接替代 50% 电平交叉或整门传播延时。";
            }else if(tab==2&&wave!=null){
                var plot=new Sketch{Height=198,InvalidateOnMove=true,Draw=i=>WaveDiagram(i,wave)};
                detail.Children.Add(plot);
                var refv=wave.Trial;
                explain.Text=$"输入斜坡 {TimeFs(refv.Ramp)}。全时域积分 {TimeFs(refv.Integral)}，半高点间隔 {TimeFs(refv.Mid)}。图中放大前 24% 时间窗，着色面积来自两条实算曲线。";
            }else{
                foreach(string line in m.Wired.Evidence(net,8))detail.Children.Add(Txt(line,12.5,Ice,true,true).Margin(0,6));
                explain.Text="所有输入和触发器前态均可变。沿组合网络逐门枚举符合固定电平和同线约束的输入，输出一致才标为常量。问号表示未证明为常量。";
            }
            void Locate(int idx){
                if(q.Nodes[idx].Code==-1){OpenTerminal(m,m.Ports!.Terminals.Single(t=>t.Net==net));return;}
                var item=q.Nodes[idx];
                CloseSheet();m.Trace=null;m.Mask=Films.Local;m.DeviceMode=true;
                LockGlass(m,item.Cell,net:net,node:item.Pin,zoomIn:true);
            }
            if(link!=null)AddOption(actions,"返回布线追踪",()=>WireView(link),true,10);
            AddOption(actions,"定位驱动端",()=>Locate(0));
            AddOption(actions,"定位接收端",()=>Locate(end));
            bool CurrentCondition(RcWave w)=>w.Trial.Rc==atlas.Header.Variants[variant].Rc&&w.Trial.Pvt==atlas.Header.Liberty[process].Id
                &&w.Trial.Rise==rising&&w.Trial.Net!=net;
            var reference=library.FirstOrDefault(w=>CurrentCondition(w)&&w.Trial.Purpose=="max-moment");
            if(reference!=null)AddOption(actions,"查看最大一阶矩样本",()=>RcView(m,link,reference.Trial.Net,variant,process,rising,reference.Trial.Sink));
            var carry=library.FirstOrDefault(w=>CurrentCondition(w)&&w.Trial.Purpose=="addu.C16");
            if(carry!=null)AddOption(actions,"C16 样本",()=>RcView(m,link,carry.Trial.Net,variant,process,rising,carry.Trial.Sink));
        }
        Update();
    }
}

using ChipLab.Silicon;
using System.Windows.Media.Imaging;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // A gate contact may be private to the cell. Never substitute its output
    // without identifying the boundary actually being forced.
    static (int Net,string Meaning) DifferenceSource(Micro m){
        if(m.Net>1)return(m.Net,"选中线网");
        if(m.Chip is Placement c){
            if(m.Fet is Device t&&c.PinNet(t.Gate)>1)return(c.PinNet(t.Gate),$"T{m.DeviceId} 栅极所在的外部线网");
            foreach(int k in c.M.OutPins)if(c.Nets[k]>1)
                return(c.Nets[k],m.Fet!=null?$"T{m.DeviceId} 栅极位于单元内部或电源轨。本次只改变 {c.Name}.{c.M.Pins[k]} 输出":c.Name+"."+c.M.Pins[k]+" 输出");
        }
        return(-1,"请先选中数字信号或带输出的标准单元。");
    }
    void ImpactView(){
        if(!RealLayer||Glass is not Micro m)return;
        Stop();
        var (source,meaning)=DifferenceSource(m);
        if(source<2){Notify(meaning);return;}
        var x=new NetImpact(m.S,source);
        var d=m.D;string net=d.Nets[source];
        string Bit(int n)=>x.Original[n]+" → "+x.Trial[n];
        var p=Sheet("单网反相实验    /    "+net+"    "+Bit(source),
            $"第 {C.Cycle} 拍的稳态副本    ·    "+meaning+"。固定外部输入和存储状态，只反转这一条网的读数，重算所有下游组合门。不会推进时钟或改写处理器。",1060);
        var flags=new[]{"触发器 D","输出端子","差异被挡住","时钟与复位"};
        int Tab(ImpactStop s)=>s.Kind switch{ImpactKind.D or ImpactKind.ClearedD=>0,ImpactKind.Output=>1,ImpactKind.Masked=>2,_=>3};
        var buckets=Enumerable.Range(0,4).Select(t=>x.Stops.Where(s=>Tab(s)==t).OrderByDescending(s=>x.Depth[s.Net]).ThenBy(s=>s.Cell).ToArray()).ToArray();
        var tabs=new WrapPanel();
        p.Children.Add(tabs);
        var grid=GridOf([316,17,-1],[0]);
        p.Children.Add(grid.Margin(0,11));
        int tab=Array.FindIndex(buckets,l=>l.Length>0);
        if(tab<0)tab=0;
        int at=0,offset=0,group=0;
        var visual=grid.Add(new Sketch{Height=316,InvalidateOnMove=true});
        var side=grid.Add(new StackPanel(),2);
        var legend=new WrapPanel();
        foreach(var (title,color) in new[]{("● 假设源","#FF9671"),("● 全部差异网",Mint),("● 所选路径",Gold),("◎ 终点",Ice)})
            legend.Children.Add(Txt(title,11.4,color,true).Margin(0,4,13));
        p.Children.Add(legend);
        var footer=new StackPanel();
        p.Children.Add(footer);
        var lens=m.FieldOfView(true);
        if(lens.Mask!=Films.Main)lens=new Lens(d,Projection.All(d,960),Films.Main);
        void Visit(int cell,int n){
            if(!x.Fresh||Glass!=m){CloseSheet();Notify("这一拍已改变");return;}
            CloseSheet();m.Wave=null;m.Trace=null;m.DeviceMode=false;m.Mask=Films.Main;
            if(cell>=0)LockGlass(m,cell,net:n,zoomIn:true);else SelectNet(m,n,true);
        }
        string Desc(ImpactStop s)=>s.Kind switch{
            ImpactKind.D=>"D",ImpactKind.ClearedD=>"D · 复位中",
            ImpactKind.Output=>"OUT",ImpactKind.Masked=>"挡在 "+d.Chips[s.Cell].M.Pins[s.Pin],
            ImpactKind.Clock=>"CLK",_=>"RESET_B"
        };
        void Show(){
            tabs.Children.Clear();side.Children.Clear();footer.Children.Clear();
            foreach(var (k,str) in flags.Index()){
                int t=k;
                int n=buckets[t].Length;
                var b=Btn(str+"    "+n.ToString("N0"),()=>{tab=t;at=group=offset=0;Show();},accent:t==tab).Margin(0,0,7);
                b.IsEnabled=n>0;tabs.Children.Add(b);
            }
            var set=buckets[tab];
            ImpactStop? selectedStop=set.Length>0?set[at]:null;
            var path=selectedStop is ImpactStop end?x.Path(end):[new ImpactLink(d.Driver[source],source,-1,-1,0)];
            var bitmap=BitmapSource.Create(lens.P.Width,lens.P.Height,96,96,PixelFormats.Bgr32,null,
                lens.Difference(x,path.Select(a=>a.Net)),lens.P.Width*4);
            bitmap.Freeze();
            visual.Draw=i=>{
                double sc=Math.Min((i.W-2)/bitmap.PixelWidth,(i.H-2)/bitmap.PixelHeight);
                double w=bitmap.PixelWidth*sc,h=bitmap.PixelHeight*sc,l=(i.W-w)*.5,v=(i.H-h)*.5;
                i.D.DrawImage(bitmap,new Rect(l,v,w,h));i.Rect(l,v,w,h,"",0,Line2);
                void Mark(int idx,int n,string key,string color,double r){
                    double a,b;
                    if(idx>=0){a=d.Chips[idx].Bounds.X;b=d.Chips[idx].Bounds.Y;}
                    else if(m.Ports?.Terminals.FirstOrDefault(z=>z.Net==n) is {} term){a=term.Box().X;b=term.Box().Y;}
                    else return;
                    double cx=l+lens.P.X(a)*sc,cy=v+lens.P.Y(b)*sc;
                    var tile=new Rect(cx-r-4,cy-r-4,2*r+8,2*r+8);
                    i.Circle(cx,cy,r+1.5,"","#57111D27",4);
                    i.Circle(cx,cy,r,"",color,i.Over(tile)?2.7:1.55);
                    i.Target(tile,key,()=>Visit(idx,n),d.Nets[n]+"   ·   在实际版图中查看");
                }
                Mark(d.Driver[source],source,"difference-start","#FF9671",6);
                if(selectedStop is ImpactStop target)Mark(target.Cell,target.Net,"difference-end",Ice,10);
            };
            visual.InvalidateVisual();
            var counts=GridOf([-1,-1,-1],[0]);
            foreach(var (k,label) in new[]{"差异网","重算单元","内部栅电平差异"}.Index()){
                var column=new StackPanel();
                column.Children.Add(Txt(label,12,Sub));
                column.Children.Add(Txt(new[]{x.Changed.Length,x.Visited,x.AffectedMosGates}[k].ToString("N0"),19.4,k==0?Mint:Bright,true,true));
                counts.Add(column,k);
            }
            side.Children.Add(counts);
            string note=tab switch{
                0=>"D 输入不同。若时钟和复位正常，差异可在上升沿进入这些存储位。",
                1=>"输出引脚的电平不同。是否产生读写还要看使能和握手信号。",
                2=>"输入出现差异，但门的输出相同。可检查控制端、逻辑遮蔽和多路输入汇合。",
                _=>"已触及触发器的控制端。实验止于这些引脚，不推断异步时序和后续状态。"
            };
            if(x.ControlAffected&&tab==0)note="同时触及复位或时钟，D 的差异无法直接推断上升沿后的状态。";
            if(set.Length==0)note="当前反相没有影响其他可观测引脚或组合门。";
            side.Children.Add(Para(note,12.5,Sub).Margin(0,7,0,7));
            if(set.Length>0){
                const int size=5;
                int first=group*size;
                var listing=new Sketch{Height=151,InvalidateOnMove=true};
                side.Children.Add(listing);
                listing.Draw=i=>{
                    int end=Math.Min(first+size,set.Length);
                    for(int j=first;j<end;j++){
                        int slot=j;var s=set[j];double y=(j-first)*30;
                        var tile=new Rect(0,y,i.W,29);
                        i.Rect(0,y,i.W,28,j==at?"#173E41":i.Over(tile)?Lift:"#0C1721",4);
                        i.T(x.Endpoint(s),10,y+5,12.8,j==at?Mint:Bright,true,1,i.W*.47);
                        i.T(Desc(s),i.W*.50,y+5,12,Sub,false,0,i.W*.25);
                        i.T(Bit(s.Net),i.W-66,y+5,12.5,Gold,true,1,62,1);
                        i.T(x.Depth[s.Net]+" 级",i.W-8,y+5,11.7,Sub,false,0,55,1);
                        i.Target(tile,"difference-"+j,()=>{at=slot;offset=0;Show();},d.Nets[s.Net]+"   ·   "+PathLabel(m,s.Cell));
                    }
                };
                var nav=GridOf([0,5,0,-1,0],[0]);
                var back=nav.Add(Btn("‹",()=>{group--;at=group*size;offset=0;Show();},tip:"上一页"));
                var next=nav.Add(Btn("›",()=>{group++;at=group*size;offset=0;Show();},tip:"下一页"),2);
                back.IsEnabled=first>0;next.IsEnabled=first+size<set.Length;
                nav.Add(Txt($"{first+1} – {Math.Min(first+size,set.Length)}    /    {set.Length:N0}",12,Sub,false,true).Margin(10,6),3);
                var t=set[at];
                nav.Add(Btn("定位终点",()=>Visit(t.Cell,t.Net),"probe"),4);
                side.Children.Add(nav.Margin(0,4));
            }
            var info=GridOf([-1,0,6,0],[0]);
            int span=7;
            string infoTitle="真实连接   /   "+(selectedStop is ImpactStop final?x.Endpoint(final):net);
            info.Add(Txt(infoTitle,14,Bright,true).Margin(0,5));
            info.Add(Btn("‹  上游",()=>{offset=Math.Max(0,offset-span);Show();}),1).IsEnabled=offset>0;
            info.Add(Btn("下游  ›",()=>{offset+=span;Show();}),3).IsEnabled=offset+span<path.Length;
            footer.Children.Add(info.Margin(0,10));
            var walk=new Sketch{Height=92,InvalidateOnMove=true};
            footer.Children.Add(walk.Margin(0,6));
            var text=Txt("点击路径上的单元可跳到实际版图。汇合处显示一条最长链，其他变化的输入会额外标出。",12.1,Sub);
            footer.Children.Add(text.Margin(0,6));
            walk.Draw=i=>{
                double step=(i.W+13)/span;
                for(int j=offset;j<Math.Min(path.Length,offset+span);j++){
                    var a=path[j];double u=(j-offset)*step;
                    string name=a.Driver<0?"端子":d.Chips[a.Driver].Name;
                    string type=a.Driver<0?d.Nets[a.Net]:d.Chips[a.Driver].M.Name;
                    var tile=new Rect(u,0,step-13,91);
                    bool over=i.Over(tile);
                    string color=a.Net==source?"#FF9671":Gold;
                    i.Rect(u,0,tile.Width,91,over?Lift:"#0D1B27",6,over?color:Line2);
                    i.T(j.ToString("D2"),u+9,6,11.2,Sub,true,1);
                    i.T(Bit(a.Net),tile.Right-9,5,12,color,true,1,0,1);
                    i.T(name,u+9,27,12.2,Bright,true,1,tile.Width-16);
                    i.T(type,u+9,46,11.6,Sub,false,1,tile.Width-16);
                    i.T(d.Nets[a.Net],u+9,66,11.4,Ice,false,1,tile.Width-14);
                    if(j+1<path.Length&&j+1<offset+span)i.T("›",tile.Right+6,31,18,Gold,true,0,0,.5);
                    string load=a.Load<0?"顶层端子":d.Chips[a.Load].Name+"."+d.Chips[a.Load].M.Pins[a.Pin];
                    string message=name+"   →   "+d.Nets[a.Net]+"   →   "+load+(a.OtherChanges>0?$"    ·    收端另有 {a.OtherChanges} 个变化的输入":"");
                    i.Target(tile,"difference-hop-"+j,()=>Visit(a.Driver,a.Net),message);
                }
            };
            walk.MouseMove+=(_,e)=>{
                var u=e.GetPosition(walk);
                if(walk.Zones.FirstOrDefault(z=>z.Area.Contains(u)) is {} hit)text.Text=hit.Tip;
            };
            footer.Children.Add(Para($"只跟踪 {d.Report.Top} 内当前稳态的逻辑差异。没有模拟单管损坏、传播时延或自然翻转。"+(m.Wave==null?"":" 本窗口采用终态，关闭后仍可查看原传播时刻。"),11.8,Dim).Margin(0,7));
        }
        Show();
    }
}

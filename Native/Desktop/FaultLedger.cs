using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static string FaultGroup(FaultDomain part)=>part switch{
        FaultDomain.Cp0=>"CP0",FaultDomain.Control=>"控制",FaultDomain.Access=>"访存",FaultDomain.Translation=>"DTLB",
        FaultDomain.Program=>"指令",FaultDomain.Memory=>"主存",FaultDomain.Cache=>"Cache",FaultDomain.Registers=>"寄存器",_=>"提交"
    };
    static string LinkTitle(FaultLinkKind kind)=>kind switch{
        FaultLinkKind.Origin=>"故障源",FaultLinkKind.Sample=>"边沿采样",FaultLinkKind.Hold=>"状态保持",
        FaultLinkKind.Reset=>"复位",FaultLinkKind.Joint=>"联合输入",_=>"组合门"
    };
    static string StepWire(FaultTraceStep e,Die d)=>e.Net>=0?d.Nets[e.Net]:"N"+e.EngineWire;
    static string StepLogic(FaultTraceStep e)=>e.Normal+"  →  "+(e.Trial==2?"X":e.Trial.ToString());
    void FaultLedger(StackPanel host,FaultResult record,Micro m,int pos){
        Stop();
        var body=(StackPanel)host.Parent;
        var back=body.Children.Cast<UIElement>().Select(q=>(q,q.Visibility)).ToArray();
        foreach(var (child,_) in back)child.Visibility=Visibility.Collapsed;
        var board=new StackPanel();body.Children.Add(board);
        var title=new WrapPanel();board.Children.Add(title);
        var plot=new Sketch{Height=555,InvalidateOnMove=true};board.Children.Add(plot.Margin(0,6));
        var nav=new WrapPanel();board.Children.Add(nav.Margin(0,6));
        var foot=Para("",12.5,Sub);board.Children.Add(foot.Margin(0,3));
        var rows=record.Cycles;
        var d=m.D;
        FaultDomain? mode=null;
        int index=0,bit=-1,hop=0;
        FaultDelta[] words=[];
        FaultTraceStep[] path=[];
        string Source(FaultTraceStep e)=>e.Cell>=0?d.Chips[e.Cell].Name:"外围门";
        string What(FaultTraceStep e){
            if(e.Cell>=0)return d.Chips[e.Cell].M.Name;
            return e.EngineWire>=0&&F.Drivers[e.EngineWire]>=0?F.Units[F.Drivers[e.EngineWire]].Kind.ToString():"连线";
        }
        void Back(){
            body.Children.Remove(board);
            foreach(var (child,visible) in back)child.Visibility=visible;
        }
        void SelectHop(int h){
            hop=Math.Clamp(h,0,Math.Max(0,path.Length-1));
            nav.Children.Clear();
            if(path.Length>0){
                var e=path[hop];
                if(e.Cell>=0){
                    if((quadOpen&&quad?.Main==m)||macro=="")
                        LabButton(nav,"在三维版图中跟踪",()=>BeginFaultTour(m,record,words[index].Name,bit,path,hop),true);
                    LabButton(nav,"定位 "+Source(e),()=>SelectFromLab(m,e.Cell,e.Kind==FaultLinkKind.Origin?record.Test.Mos:-1,e.Net));
                }
                LabButton(nav,"故障源",()=>SelectHop(0));
                LabButton(nav,"末端",()=>SelectHop(path.Length-1));
                int sample=Array.FindIndex(path,Math.Min(path.Length,hop+1),x=>x.Kind is FaultLinkKind.Sample or FaultLinkKind.Reset or FaultLinkKind.Hold);
                if(sample>=0)LabButton(nav,"下一处采样",()=>SelectHop(sample));
                foot.Text=(e.Cell>=0?Source(e)+"   /   "+PathLabel(m,e.Cell):"当前节点在外围课程门电路上，没有这块芯片的版图坐标。")+
                    "\n显示一条相连的数字差异路径。联合输入表示有多条输入同时变化，单独恢复任一条均不足以消除该级差异。横跨的时钟边沿以紫色标出。";
            }else foot.Text=words.Length==0?"本拍没有相应差异。可选其他拍，或返回查看线网统计。":
                record.TraceLimited?"路径记录已达内存上限。所有状态字仍逐拍比较。":"该差异位没有完整的数字传播见证。未定时钟、复位或派生有效位可能没有可连接的物理路径。";
            plot.InvalidateVisual();
        }
        void SelectBit(int b){
            bit=b;path=[];
            if(words.Length>0&&words[index].Links is {} links){
                foreach(var slot in links)if(slot.Bit==bit){path=record.Follow(slot.Link);break;}
            }
            SelectHop(0);
        }
        void SelectWord(int h){
            index=Math.Clamp(h,0,Math.Max(0,words.Length-1));
            int b=words.Length==0?-1:System.Numerics.BitOperations.TrailingZeroCount(words[index].Changed);
            SelectBit(b);
        }
        void LoadRow(){
            var data=rows[pos].Digital.Effects.ToArray();
            var groups=data.Select(q=>q.Domain).Distinct().ToArray();
            if(mode is {} g&&!groups.Contains(g))mode=null;
            title.Children.Clear();
            LabButton(title,"返回推演",Back);
            LabButton(title,"全部 "+data.Length,()=>{mode=null;LoadRow();},mode==null);
            foreach(var group in groups)LabButton(title,FaultGroup(group)+" "+data.Count(q=>q.Domain==group),()=>{mode=group;LoadRow();},mode==group);
            words=data.Where(q=>mode==null||q.Domain==mode).ToArray();
            SelectWord(0);
        }
        plot.Draw=i=>{
            double w=i.W;
            if(w<280)return;
            const double padding=14;
            void Cell(string s,double x,double y,double width,string shade,bool fixedWidth=false)=>
                i.T(s,x,y,12.5,shade,true,fixedWidth?1:0,Math.Max(1,width));
            void Button(string label,string name,double x,double y,double width,Action action){
                Rect hit=new(x,y,width,23);i.Rect(x,y,width,23,i.Over(hit)?Line2:Lift,4,Line);
                i.T(label,x+width/2,y+3,12.1,Bright,true,0,width-3,.5);i.Target(hit,"ledger-"+name,action,label);
            }
            var r=rows[pos];
            i.Rect(0,0,w,i.H,"#0A141E",8,Line2);
            Cell($"T{record.Device}    /    C{r.Cycle}    ·    {record.Test.Label}    /    {r.Digital.Nets:N0} 条网变化    /    {r.Digital.ChangedQ:N0} 个 Q 变化",padding,10,w-132,Ice);
            Button("上一拍","prev",w-118,7,50,()=>{pos=Math.Max(0,pos-1);LoadRow();});
            Button("下一拍","next",w-61,7,50,()=>{pos=Math.Min(rows.Length-1,pos+1);LoadRow();});
            double step=(w-28)/rows.Length;
            foreach(var (j,s) in rows.Index()){
                double xx=padding+j*step;var rect=new Rect(xx,38,step,23);
                string tint=s.Digital.RetireImpact?Gold:s.Digital.Interior.Length>0?Lilac:s.Digital.Nets>0?Ice:Dim;
                i.Rect(xx,38,Math.Max(.8,step-2),23,pos==j?Alpha(tint,.22):i.Over(rect)?Line2:Lift,3,pos==j?tint:null);
                if(step>26)i.T("C"+s.Cycle,xx+step/2,41,11.5,tint,true,1,step-3,.5);
                int p=j;i.Target(rect,"ledger-clock-"+j,()=>{pos=p;LoadRow();},$"C{s.Cycle}   {s.Digital.Effects.Count()} 项差异");
            }
            if(words.Length==0){Cell("这一拍没有选定类别的状态字差异。",padding,96,w-28,Sub);return;}
            int start=index/4*4;
            double a=w*.39,b=w*.595,c=w*.80;
            Cell($"观测字   {index+1} / {words.Length}",padding,72,a-16,Sub);
            Cell("正常",a,72,b-a,Mint);Cell("数字解",b,72,c-b,Gold);Cell("变化位数",c,72,w-c-92,Sub);
            Button("‹","words-back",w-83,68,32,()=>SelectWord(Math.Max(0,start-4)));
            Button("›","words-more",w-45,68,32,()=>SelectWord(start+4));
            for(int j=start;j<Math.Min(start+4,words.Length);j++){
                int local=j;var u=words[j];double y=96+25*(j-start);var hit=new Rect(8,y,w-16,24);
                if(j==index||i.Over(hit)||j%2==0)i.Rect(hit.X,y,hit.Width,24,j==index?Teal:i.Over(hit)?Lift:"#101E2A",3);
                Cell(u.Name,padding,y+3,a-padding-4,j==index?Mint:Bright);
                Cell(u.Clean.Hex,a,y+3,b-a-4,Bright,true);Cell(u.Trial.Hex,b,y+3,c-b-4,u.Confirmed?Gold:Ice,true);
                Cell(System.Numerics.BitOperations.PopCount(u.Changed)+" / "+u.Trial.Width,c,y+3,w-c-12,Sub,true);
                i.Target(hit,"ledger-word-"+j,()=>SelectWord(local),u.Name+"\n"+u.Clean.BitsText+"\n"+u.Trial.BitsText);
            }
            var word=words[index];
            if(words.Length-start<=2){
                string Trial(FaultSample sample){
                    var state=sample.State;
                    if(word.Name switch{
                        "提交 PC" or "机器码" or "写使能"=>!state.Valid.High,
                        "写回数据" or "目标寄存器"=>!state.Valid.High||!state.Write.High,
                        "写地址" or "写数据"=>!state.Store.High,
                        "读地址" or "读数据"=>!state.Load.High,
                        "命中"=>!state.Request,
                        _=>false})return "未使能";
                    if(word.Name=="写回数据"&&(!state.Destination.Certain||state.Destination.Low))return "无确定写入";
                    foreach(var q in sample.Effects)if(q.Name==word.Name&&q.Domain==word.Domain)return q.Trial.Hex;
                    return word.Clean.Hex;
                }
                double y=words.Length-start==1?136:159;
                Cell("输出未定时的两种条件读数",padding,y,a-16,Dim);
                Cell("若按 0 读取",a,y,b-a,Ice);Cell(Trial(r.Low),b,y,c-b,Ice,true);
                Cell("若按 1 读取",a,y+20,b-a,Lilac);Cell(Trial(r.High),b,y+20,c-b,Lilac,true);
            }
            Cell(word.Name+$"  [{bit}]    /    点变化位查看证据",padding,206,w-32,Bright);
            int bits=word.Clean.Width;double dx=Math.Min(52,(w-2*padding)/bits);
            for(int k=0;k<bits;k++){
                int j=bits-1-k;double x=padding+dx*k;bool changed=(word.Changed>>j&1)!=0;
                var hit=new Rect(x,229,dx,46);var shade=changed?word.Trial.BitsText[k]=='X'?Gold:Ice:Dim;
                i.Rect(x,229,dx-1,45,bit==j?Alpha(shade,.28):i.Over(hit)?Line2:Lift,3,bit==j?shade:null);
                if(dx>17)i.T(j.ToString(),x+dx/2,231,10.6,Sub,false,1,dx-1,.5);
                i.T(word.Trial.BitsText[k].ToString(),x+dx/2,248,13.6,shade,true,1,dx-1,.5);
                if(changed)i.Target(hit,"ledger-bit-"+j,()=>SelectBit(j),$"bit {j}    {word.Clean.BitsText[k]} → {word.Trial.BitsText[k]}");
            }
            if(path.Length==0){Cell("没有记录到该位的完整传播路径。",padding,296,w-28,Sub);return;}
            Cell($"差异路径    {hop+1} / {path.Length}     ·     {path.Count(e=>e.Cell>=0)} 个版图步骤",padding,293,w-184,Ice);
            Button("上一步","back",w-143,288,61,()=>SelectHop(hop-1));
            Button("下一步","fwd",w-75,288,61,()=>SelectHop(hop+1));
            double ustep=(w-28)/path.Length;
            for(int j=0;j<path.Length;j++){
                int at=j;var e=path[j];double x=padding+j*ustep;
                var hit=new Rect(x,318,ustep,20);
                string hue=e.Kind==FaultLinkKind.Origin?Gold:e.Kind is FaultLinkKind.Hold or FaultLinkKind.Sample or FaultLinkKind.Reset?Lilac:e.Cell>=0?Ice:Sub;
                i.Rect(x,j==hop||i.Over(hit)?318:323,Math.Max(.5,ustep-1),j==hop||i.Over(hit)?19:9,Alpha(hue,j==hop?1:.65),2);
                i.Target(hit,"ledger-hop-"+j,()=>SelectHop(at),$"C{e.Cycle}    {Source(e)}    {StepWire(e,d)}   {StepLogic(e)}");
            }
            double[] col=[padding,w*.11,w*.26,w*.455,w*.65,w*.86,w-6];
            void TextRow(string[] v,double y,bool selected,string? tint=null){
                for(int j=0;j<v.Length;j++)Cell(v[j],col[j],y+4,col[j+1]-5-col[j],tint??(j==5?Gold:selected?Mint:Bright),j!=1);
            }
            TextRow(["拍","作用","实例","母版","实际信号","差异"],340,false,Sub);
            int begin=Math.Clamp(hop-3,0,Math.Max(0,path.Length-7));
            for(int z=begin;z<Math.Min(begin+7,path.Length);z++){
                var e=path[z];int local=z;double y=365+(z-begin)*26;
                var hit=new Rect(8,y,w-16,25);
                if(z==hop||i.Over(hit)||z%2==0)i.Rect(hit.X,y,hit.Width,25,z==hop?Teal:i.Over(hit)?Lift:"#101E2A",3);
                TextRow(["C"+e.Cycle,LinkTitle(e.Kind),Source(e),What(e),StepWire(e,d),StepLogic(e)],y,z==hop);
                i.Target(hit,"ledger-step-"+z,()=>SelectHop(local),Source(e)+"   "+What(e)+"\n"+StepWire(e,d));
            }
        };
        LoadRow();
        board.Loaded+=(_,_)=>{if(body.Parent is ScrollViewer sc)sc.ScrollToTop();};
    }
}

using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void FaultChart(StackPanel host,FaultResult result,Micro m){
        var runs=result.Cycles;bool cache=result.Isolated;
        double largest=Math.Log(1+Math.Max(1,runs.Max(t=>t.Digital.Nets)));
        int pos=Array.FindIndex(runs,r=>r.Digital.RetireImpact||cache&&r.Digital.Buses.Length>0);
        if(pos<0)pos=Math.Max(0,Array.FindIndex(runs,r=>r.Digital.Nets>0));
        var draw=new Sketch{Height=338,InvalidateOnMove=true};host.Children.Add(draw);
        var description=Para("",12.8,Bright);host.Children.Add(description.Margin(0,7));
        var sites=new WrapPanel();host.Children.Add(sites.Margin(0,6));
        void Update(){
            var now=runs[pos];var effect=now.Digital;
            string head=effect.Confirmed?"已知位发生差异":effect.RetireImpact?"提交或寄存器出现未知位":effect.Buses.Length>0?"生效的读请求或响应不同":effect.Interior.Length>0?"已观测到内部状态或控制差异":
                effect.Nets==0?"此采样点未观测到线网差异":"本拍尚未影响外部结果";
            if(effect.ControlRisk)head+="   ·   时钟、复位或存储回路受影响，保守处理";
            string path=effect.Regions.Length==0?"":string.Join("、",effect.Regions.Take(7))+(effect.Regions.Length>7?" 等":"");
            string detail=string.Join("   ",effect.Effects.Take(3)
                .Select(q=>q.Name+" "+q.Clean.Hex+" → "+q.Trial.Hex));
            description.Text=head+(path==""?"":"    /    "+path)+(detail==""?"":"\n"+detail);
            sites.Children.Clear();
            LabButton(sites,$"逐位追踪  ·  {effect.Effects.Count()} 项",()=>FaultLedger(host,result,m,pos),true,"查看全部状态、实际访存和写回的逐位差异，选择一位追到版图。");
            sites.Children.Add(Txt("定位",12.1,Sub,true).Margin(5,6,10,0));
            LabButton(sites,$"T{result.Device}",()=>SelectFromLab(m,result.Test.Cell,result.Test.Mos),false);
            foreach(int j in effect.FirstInstances.Where(x=>x!=result.Test.Cell).Take(4)){
                var chip=m.D.Chips[j];int selected=j;
                LabButton(sites,chip.Name.Length>16?chip.Name[..14]+"…":chip.Name,()=>SelectFromLab(m,selected),
                    false,chip.Name+"   "+chip.M.Name+"\n"+PathLabel(m,j)+"\n返回原程序，在正常状态下查看这个位置。");
            }
            draw.InvalidateVisual();
        }
        draw.Draw=i=>{
            var active=runs[pos];double w=i.W;
            i.Rect(0,0,w,i.H,"#0A141E",7,Line2);
            string first=result.FirstEffect is {} one?"初次传播 C"+one.Cycle:"未传出单元";
            string visible=cache?"独立 Cache":result.FirstVisible is {} two?"外部差异 C"+two.Cycle:"观察窗内未见提交或寄存器差异";
            i.T($"C{active.Cycle}    {first}    /    {visible}",15,11,13.6,Ice,true,0,w*.64);
            i.T(pos==runs.Length-1?"末端观察点":active.Applies?"故障施加中":"已解除故障",w-125,11,12.5,active.Applies?Gold:Sub,true,0,w*.28,1);
            for(int j=-1;j<=1;j+=2){
                int delta=j;var rect=new Rect(w-(j<0?103:54),6,40,27);
                i.Rect(rect.X,rect.Y,rect.Width,rect.Height,i.Over(rect)?Line2:Lift,4,Line);
                i.T(j<0?"‹":"›",rect.X+20,5,18,Bright,true,0,30,.5);
                i.Target(rect,"fault-move-"+j,()=>{pos=Math.Clamp(pos+delta,0,runs.Length-1);Update();},"上一拍或下一拍");
            }
            double x=16,step=(w-32)/runs.Length;
            for(int j=0;j<runs.Length;j++){
                var row=runs[j];var diff=row.Digital;int local=j;
                double xx=x+j*step,bar=Math.Max(.5,step-Math.Min(4,step*.12));
                var rect=new Rect(xx,37,step,49);
                string shade=diff.RetireImpact?Gold:diff.ChangedQ>0?Lilac:diff.Nets>0?Ice:"#3E556A";
                if(j==pos||i.Over(rect))i.Rect(rect.X,rect.Y,rect.Width-1,rect.Height,Line2,4,j==pos?shade:null);
                double h=diff.Nets==0?2:4+20*Math.Log(1+diff.Nets)/largest;
                i.Rect(xx+(step-bar)/2,65-h,bar,h,shade,1.5);
                if(step>=35)i.T("C"+row.Cycle,xx+step/2,67,11.4,j==pos?Bright:Sub,true,1,step-1,.5);
                i.Target(rect,"fault-clock-"+j,()=>{pos=local;Update();},$"C{row.Cycle}  ·  {diff.Nets} 条线不同，{diff.UnresolvedNets} 条未知。柱高按线网数取对数。");
            }
            double cap=Math.Clamp(w*.154,87,158),col=(w-cap-18)/4;
            string[] labels=cache?["门输出","命中","读数据","地址","差异线网","改变的 Q","未定的 Q"]:
                ["门输出","提交 PC","写寄存器","写回数据","差异线网","改变的 Q","未定的 Q"];
            string[] headers=["正常对照","开关数字解","若读作 0","若读作 1"];
            string[] colors=[Mint,Gold,Ice,Lilac];
            for(int r=0;r<7;r++){
                double y=122+r*28;
                if(r%2==0)i.Rect(7,y,w-14,27,"#111F2C",2);
                i.T(labels[r],16,y+5,12.7,Sub,true,0,cap-12);
            }
            string[] Format(FaultSample s){
                var q=s.State;
                string target=q.Valid.Low?"—":!q.Valid.Certain?"有效位 X":q.Write.Low||q.Destination.Low?"不写":!q.Write.Certain?"写使能 X":q.Destination.Certain?Asm.R((int)q.Destination.Bits):"地址 X";
                return [s.Output<0?"无逻辑输出":s.Output==2?"X":s.Output.ToString(),
                    cache?!q.Request?"—":q.Hit.Hex:q.Valid.Low?"—":q.Valid.Certain?q.Pc.Hex:"X",
                    cache?!q.Load.High?"—":q.ReadData.Hex:target,cache?!q.Request?"—":q.Address.Hex:!q.Valid.High||!q.Write.High||q.Destination.Low?"—":q.Data.Hex,
                    s.Nets.ToString("N0"),s.ChangedQ.ToString("N0"),s.UnresolvedQ.ToString("N0")];
            }
            string[] original=Format(active.Reference);int z=0;
            foreach(var sample in new[]{active.Reference,active.Digital,active.Low,active.High}){
                double xx=cap+col*z+col/2;
                i.T(headers[z],xx,94,13,colors[z],true,0,col-4,.5);
                string[] values=Format(sample);
                for(int r=0;r<7;r++){
                    var area=new Rect(xx-col/2,122+r*28,col-2,27);
                    bool changed=z!=0&&original[r]!=values[r];
                    if(changed)i.Rect(area.X,area.Y,area.Width,area.Height,Alpha(colors[z],.10),3);
                    i.T(values[r],xx,area.Y+4,Math.Min(14.1,col/8.7),changed?colors[z]:r<4?Bright:Sub,true,r is 1 or 3?1:0,col-6,.5);
                    if(r==3&&values[r]!="—"){
                        string word=cache?sample.State.Address.BitsText:sample.State.Data.BitsText;
                        i.Target(area,$"fault-data-{z}",()=>{},word+"\n每个 X 仅表示该二进制位尚不确定。");
                    }
                }
                z++;
            }
            i.T("点柱形切换采样点    ·    蓝色为线网差异，紫色为状态差异，金色为提交、写存或寄存器差异。",16,317,11.9,Dim,false,0,w-28);
        };
        Update();
    }
}

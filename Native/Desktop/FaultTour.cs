using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    sealed class FaultTour(Computer baseline,Micro source,FaultResult result,string word,int bit,FaultTraceStep[] steps,Grid saved){
        public readonly Computer Baseline=baseline;
        public readonly Micro Source=source;
        public readonly FaultResult Result=result;
        public readonly int[] Physical=steps.Select((s,j)=>(s,j)).Where(x=>x.s.Cell>=0&&x.s.Net>=2).Select(x=>x.j).ToArray();
        public readonly Dictionary<int,int> Nets=steps.Where(t=>t.Net>=2).GroupBy(t=>t.Net).ToDictionary(g=>g.Key,
            g=>g.Any(t=>t.Kind==FaultLinkKind.Origin)?0xFF896A:g.Any(t=>t.Kind is FaultLinkKind.Hold or FaultLinkKind.Sample or FaultLinkKind.Reset)?0xC9A1FF:0x58E5D4);
        public int Index;
        public FaultTraceStep Here=>steps[Physical[Index]];
        public FaultTraceStep[] Steps=>steps;
        public string Target=>word+" ["+bit+"]";
        public int At=>Physical[Index];
        public bool Fit=true,Overview;
        public Grid Sheet=>saved;
    }
    FaultTour? guided;
    void BeginFaultTour(Micro m,FaultResult record,string word,int bit,FaultTraceStep[] steps,int hop){
        if(overlay is not {} save||steps[hop].Cell<0||m.D.Hash!=record.Atlas||
            C.Cycle!=record.Start||record.HighAtStart!=F.High)return;
        var path=new FaultTour(C,m,record,word,bit,steps,save);
        int marker=Array.IndexOf(path.Physical,hop);
        if(marker<0)return;
        CloseSheet();VolumeOpen();
        if(quad?.Main!=m||m.D.Hash!=record.Atlas){Notify("需要在原版图中打开这条差异路径。");return;}
        guided=path;GoToFaultStep(marker);
    }
    void GoToFaultStep(int index){
        if(guided is not {} path||quad is not {} q)return;
        path.Index=Math.Clamp(index,0,path.Physical.Length-1);
        path.Fit=true;path.Overview=false;
        var here=path.Here;q.Diagram=false;
        QuadChoose(here.Cell,here.Kind==FaultLinkKind.Origin?path.Result.Test.Mos:-1,here.Net);
        scene.InvalidateVisual();
    }
    void LeaveFaultTour(bool back){
        var current=guided;
        guided=null;
        if(volume!=null)volume.Tour=null;
        if(back&&current!=null&&overlay==null&&C==current.Baseline&&C.Cycle==current.Result.Start){
            var test=current.Result.Test;
            QuadChoose(test.Cell,test.Mos);
            if(volume?.M==quad?.Inside&&volume!=null){
                volume.Ceiling=-1;volume.Target(test.Cell,test.Mos,true);
            }
            overlay=current.Sheet;main.IsEnabled=false;content.Children.Add(overlay);
        }
        scene.InvalidateVisual();
    }
    void BindFaultTour(QuadSet q,VolumeScene v){
        var p=guided;
        if(p!=null&&(p.Source!=q.Main||p.Baseline!=C||p.Result.Start!=C.Cycle||p.Result.HighAtStart!=F.High||
            p.Here.Cell!=q.Main.Cell||q.Main.Net!=p.Here.Net||following||q.Main.Wave!=null))guided=p=null;
        v.Tour=p;
        if(p==null||!p.Fit)return;
        p.Fit=false;v.Plain=false;v.Panel=false;v.Ceiling=-1;v.Section=0;v.Mask=VolumeStack.All;
        var step=p.Here;var d=q.Main.D;
        if(p.Overview){
            v.Whole();v.Chase=false;
            var b=d.Chips[step.Cell].Bounds;
            foreach(var n in p.Nets.Keys){
                foreach(int at in d.NetRoutes[n]){
                    var r=d.Routes[at].Rect;
                    b=new(Math.Min(b.Left,r.Left),Math.Min(b.Bottom,r.Bottom),Math.Max(b.Right,r.Right),Math.Max(b.Top,r.Top));
                }
            }
            v.Camera.Pitch=15;v.Camera.Yaw=0;v.Camera.Frame(b.Expand(2200),600,1.26);
        }else{
            v.Target(step.Cell,step.Kind==FaultLinkKind.Origin?p.Result.Test.Mos:-1);
            v.Ceiling=step.Kind==FaultLinkKind.Origin?6:10;
        }
    }
    void FaultTourHud(Ink i,VolumeScene v,Rect r){
        if(v.Tour is not {} path||r.Width<300||r.Height<176||v.Panel||v.Ruler)return;
        double x=r.X+10,y=r.Y+44,w=Math.Min(r.Width-20,810);
        var h=path.Here;var d=v.M.D;
        bool stacked=w<670;double bar=stacked?76:52;
        i.Rect(x,y,w,bar,"#F0091621",6,"#8C477681");
        if(path.Overview&&!v.Plain){
            var marked=new List<Point>();
            foreach(var at in path.Physical.Append(path.At).Reverse().Distinct()){
                var node=path.Steps[at];bool hot=at==path.At;
                if(!hot&&node.Kind==FaultLinkKind.Gate&&at!=path.Physical[^1])continue;
                var box=d.Chips[node.Cell].Bounds;var pt=v.Camera.Project(box.X,box.Y,0);
                if(!r.Contains(pt)||pt.Y<y+bar+17||pt.Y>r.Bottom-40||marked.Any(p=>(p-pt).Length<26))continue;
                double radius=hot?8:5;
                string hue=hot?Gold:node.Kind==FaultLinkKind.Origin?"#FF9671":node.Kind is FaultLinkKind.Reset or FaultLinkKind.Sample?Lilac:Mint;
                i.Circle(pt.X,pt.Y,radius+1,"","#C00B1420",3.3);i.Circle(pt.X,pt.Y,radius,"",hue,1.9);
                if(hot&&pt.X+142<r.Right){
                    string name=d.Chips[node.Cell].Name;
                    i.Rect(pt.X+12,pt.Y-12,112,23,"#EA0A141D",4);
                    i.T(name,pt.X+18,pt.Y-9,12.1,hue,true,1,102);
                }
                int select=Array.IndexOf(path.Physical,at);
                i.Target(new Rect(pt.X-10,pt.Y-10,20,20),"fault-tour-where-"+at,()=>GoToFaultStep(select),
                    $"C{node.Cycle}   {d.Chips[node.Cell].Name}   {StepWire(node,d)}");
                marked.Add(pt);
            }
        }
        double pos=x+10;
        void Tab(string title,string id,double width,Action run,string tip){
            if(pos+width>x+w-3)return;
            var box=new Rect(pos,y+(stacked?44:11),width,24);
            i.Rect(box.X,box.Y,width,24,i.Over(box)?Line2:Lift,4,Line);
            i.T(title,pos+width/2,box.Y+3,12.2,Bright,true,0,width-3,.5);
            i.Target(box,"fault-tour-"+id,run,tip);pos+=width+4;
        }
        double max=stacked?w-20:w-288;
        string label=$"故障分支   C{h.Cycle}    /    {path.Target}    /    {path.At+1} / {path.Steps.Length}";
        i.T(label,x+11,y+4,12.3,Ice,true,0,max);
        i.T(d.Chips[h.Cell].Name+"    "+StepWire(h,d)+"    "+StepLogic(h)+"    "+LinkTitle(h.Kind),x+11,y+23,12.4,Gold,true,1,max);
        if(!stacked)pos=x+w-269;
        Tab("‹","prev",31,()=>GoToFaultStep(path.Index-1),"上一处有版图坐标的步骤");
        Tab("›","next",31,()=>GoToFaultStep(path.Index+1),"下一处有版图坐标的步骤");
        Tab(path.Overview?"定位":"全路径","fit",58,()=>{path.Overview=!path.Overview;path.Fit=true;scene.InvalidateVisual();},"按沿途实际布线的物理边界取景");
        Tab("回到表格","back",74,()=>LeaveFaultTour(true),"继续查看同一条分支");
        Tab("退出","close",44,()=>LeaveFaultTour(false),"恢复正常电路的着色");
        double split=(w-14)/path.Physical.Length;
        for(int k=0;k<path.Physical.Length;k++){
            double at=x+7+k*split;
            int step=k;var e=path.Steps[path.Physical[k]];
            string color=k==path.Index?Gold:e.Kind==FaultLinkKind.Origin?"#FF9373":e.Kind==FaultLinkKind.Gate?Mint:Lilac;
            double height=k==path.Index?5:2;
            i.Rect(at,y+bar-height-2,Math.Max(1,split-1.5),height,color,.7);
            i.Target(new Rect(at,y+bar-7,split,7),"fault-tour-hop-"+k,()=>GoToFaultStep(step),
                $"C{e.Cycle}   {d.Chips[e.Cell].Name}   {StepWire(e,d)}   {StepLogic(e)}");
        }
    }
}

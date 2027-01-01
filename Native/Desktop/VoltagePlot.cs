using ChipLab.Silicon;
using System.Globalization;
namespace ChipLab.Desktop;

sealed record VoltageRow(string Name,int Channel,string Color,string Instance,string Info);
// Shared coordinate system for archived macro data and live ngspice results.
// Reference samples can have their own nonuniform integration time steps.
sealed class VoltageSeries
{
    readonly ExtractedTrace? archived;
    readonly LocalCapture? live;
    public VoltageSeries(ExtractedTrace source)=>archived=source;
    public VoltageSeries(LocalCapture source)=>live=source;
    public PexHeader Header=>archived?.Header??throw new InvalidOperationException("当前为实时局部瞬态");
    public double Vdd=>live?.Model.Vdd??Header.Vdd;
    public double[] Time=>live?.Time??archived!.Time;
    public int Count=>Time.Length;
    public double Start=>Time[0];
    public double End=>Time[^1];
    public int At(double ps)=>live?.At(ps)??archived!.At(ps);
    public double Value(int row,int j)=>live?.Value(row,j)??archived!.Value(row,j);
    public string Voltage(int row,int j)=>Value(row,j).ToString("0.000")+" V";
    public IEnumerable<PinEvent> Markers(int row){
        if(live is {} sim){
            if(row==sim.Model.Output)return sim.Model.OutputEvents;
            return sim.Model.Changes.Where(e=>e.Pin==row).Select(e=>new PinEvent(e.Stamp,e.Logic));
        }
        if(Header.Slice is not {} slice||row<0)return [];
        var rec=slice.Outputs.Values.FirstOrDefault(r=>r.Node==Header.Labels[row]);
        return rec?.Digital.Select(e=>new PinEvent(e[0],e[1]))??[];
    }
}
sealed class VoltagePlot:Sketch
{
    public readonly VoltageSeries Data;
    public VoltageRow[] Rows=[];
    public string Selected="";
    public ExtractedTrace? Reference;
    public bool SdfMarkers;
    public (double Start,double End,bool Analog)? Difference;
    public bool CompareVisible=true;
    public int CursorIndex;
    public double LeftPs,RightPs;
    public Action<int>? MoveTime;
    public Action<VoltageRow>? ChooseRow;
    public Action? Changed;
    const double LeftInset=86,Readout=81,Header=31;
    double RowHeight=1;
    double Band=>Math.Max(1,ActualWidth-LeftInset-Readout);
    double X(double t)=>LeftInset+(t-LeftPs)/(RightPs-LeftPs)*Band;
    double T(double x)=>LeftPs+Math.Clamp((x-LeftInset)/Band,0,1)*(RightPs-LeftPs);
    int LineAt(Point a)=>(int)Math.Floor((a.Y-Header)/RowHeight);
    public VoltagePlot(ExtractedTrace a):this(new VoltageSeries(a)){}
    public VoltagePlot(LocalCapture a):this(new VoltageSeries(a)){}
    VoltagePlot(VoltageSeries a){
        Data=a;LeftPs=a.Start;RightPs=a.End;
        Draw=Chart;InvalidateOnMove=false;
        Tap=(p,twice)=>{
            int n=LineAt(p);
            if((uint)n>=(uint)Rows.Length)return;
            if(p.X>=LeftInset&&p.X<=ActualWidth-Readout)MoveTime?.Invoke(a.At(T(p.X)));
            if(p.X<LeftInset||twice)ChooseRow?.Invoke(Rows[n]);
            if(twice&&p.X>=LeftInset)Zoom(T(p.X),.22);
        };
        Pan=(p,delta)=>{
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))MoveTime?.Invoke(a.At(T(p.X)));
            else Shift(-delta.X/Band*(RightPs-LeftPs));
        };
        Wheel=(p,d)=>Zoom(T(p.X),Math.Pow(.73,d));
        CursorText=p=>{
            int n=LineAt(p);
            if((uint)n>=(uint)Rows.Length)return null;
            var line=Rows[n];int t=a.At(T(p.X));
            return line.Info+"\n"+(p.X<LeftInset?"点击名称定位对应单元":$"{a.Time[t]*.001:0.00000} ns    {a.Voltage(line.Channel,t)}");
        };
    }
    public void Span(double left,double right){
        double width=Math.Clamp(right-left,90,Data.End-Data.Start);
        LeftPs=Math.Clamp(left,Data.Start,Math.Max(Data.Start,Data.End-width));RightPs=LeftPs+width;
        InvalidateVisual();Changed?.Invoke();
    }
    public void Zoom(double at,double ratio){
        double w0=RightPs-LeftPs;
        double p=Math.Clamp((at-LeftPs)/w0,0,1);
        double w=Math.Clamp(w0*ratio,90,Data.End-Data.Start);
        Span(at-p*w,at+(1-p)*w);
    }
    public void Shift(double delta)=>Span(LeftPs+delta,RightPs+delta);
    void Chart(Ink i){
        i.Rect(0,0,i.W,i.H,"#0B151E",7,"#293B49");
        if(Rows.Length==0||i.H<135||i.W<245)return;
        var t=Data.Time;double vdd=Data.Vdd;
        int first=Math.Max(0,Data.At(LeftPs)-1),end=Math.Min(t.Length,Data.At(RightPs)+2);
        RowHeight=(i.H-Header-8)/Rows.Length;
        double width=i.W-LeftInset-Readout;
        double step0=(RightPs-LeftPs)/Math.Max(2,Math.Floor(width/77));
        double order=Math.Pow(10,Math.Floor(Math.Log10(step0)));
        double step=(step0/order>5?10:step0/order>2?5:step0/order>1?2:1)*order;
        i.T("信号",14,8,12,Sub,true);i.T("采样值",i.W-15,8,12,Sub,true,0,0,1);
        for(double tick=Math.Ceiling(LeftPs/step)*step;tick<=RightPs+.0001;tick+=step){
            double x=X(tick);
            i.L(x,Header-5,x,i.H-8,"#273845");
            i.T((tick*.001).ToString(step>=1000?"0.##":"0.###",CultureInfo.InvariantCulture)+" ns",x,9,11,Sub,false,1,72,.5);
        }
        if(Difference is {} pulse&&pulse.End>=LeftPs&&pulse.Start<=RightPs){
            double l=X(Math.Max(LeftPs,pulse.Start)),r=X(Math.Min(RightPs,pulse.End));
            i.Rect(l,Header,Math.Max(.8,r-l),i.H-Header-8,pulse.Analog?"#3DF6BB5A":"#45BCA5F8",0);
            foreach(double edge in new[]{pulse.Start,pulse.End})
                if(edge>=LeftPs&&edge<=RightPs)i.L(X(edge),Header-3,X(edge),i.H-8,pulse.Analog?"#AFE6BF79":"#AFBCA5F8",1);
        }
        double y=Header;
        foreach(var (k,line) in Rows.Index()){
            double y0=y+RowHeight;
            bool active=line.Instance!=""&&line.Instance==Selected;
            if(active)i.Rect(4,y+1,i.W-8,RowHeight-1,"#35296C66",3);
            i.L(8,y,i.W-8,y,Line,.7);
            double Y(double level)=>y0-9-Math.Max(12,RowHeight-18)*level/vdd;
            var point=t[CursorIndex];double value=Data.Value(line.Channel,CursorIndex);
            double mid=(y+y0)*.5;
            i.T(line.Name,12,mid-9,12.6,active?Mint:Bright,active,1,LeftInset-15);
            i.T(value.ToString("0.000")+" V",i.W-10,mid-9,12.2,line.Color,true,1,Readout-7,1);
            i.Target(new(5,y,LeftInset-9,RowHeight),"voltage-"+line.Name,()=>ChooseRow?.Invoke(line),line.Info);
            var clip=new Rect(LeftInset,y+2,width,RowHeight-3);
            i.Clip(clip);
            double v50=Y(vdd*.5);
            i.L(LeftInset,v50,LeftInset+width,v50,"#2C4050",.7);
            // Preserve time order and both extrema within each screen column.
            // The cursor always reads a raw simulator sample, not a smoothed line.
            var poly=new StreamGeometry();
            using(var ctx=poly.Open()){
                Point Q(int j)=>new(X(t[j]),Y(Data.Value(line.Channel,j)));
                ctx.BeginFigure(Q(first),false,false);
                for(int j=first+1;j<end;){
                    int m=j,a=j,b=j,pixel=(int)Math.Floor(X(t[j]));
                    while(m+1<end&&(int)Math.Floor(X(t[m+1]))==pixel){
                        m++;double v=Data.Value(line.Channel,m);
                        if(v<Data.Value(line.Channel,a))a=m;
                        if(v>Data.Value(line.Channel,b))b=m;
                    }
                    ctx.LineTo(Q(j),true,false);
                    if(Math.Min(a,b)!=j)ctx.LineTo(Q(Math.Min(a,b)),true,false);
                    if(a!=b)ctx.LineTo(Q(Math.Max(a,b)),true,false);
                    if(m!=Math.Max(a,b))ctx.LineTo(Q(m),true,false);
                    j=m+1;
                }
            }
            if(Reference is {} reference&&CompareVisible){
                var overlay=new StreamGeometry();
                using(var path=overlay.Open()){
                    Point R(int pos)=>new(X(reference.Time[pos]),Y(reference.Value(line.Channel,pos)));
                    int lo=Math.Max(0,reference.At(LeftPs)-1),hi=Math.Min(reference.Count,reference.At(RightPs)+2);
                    path.BeginFigure(R(lo),false,false);
                    for(int z=lo+1;z<hi;z++)path.LineTo(R(z),true,false);
                }
                overlay.Freeze();
                var pen=new Pen(B("#B3BFCF").CloneCurrentValue(),1.6){DashStyle=new DashStyle([3,2],0)};
                pen.Freeze();i.D.DrawGeometry(null,pen,overlay);
            }
            poly.Freeze();i.D.DrawGeometry(null,Stroke(line.Color,1.5),poly);
            if(SdfMarkers&&line.Channel>=0){
                foreach(var edge in Data.Markers(line.Channel)){
                    double x=X(edge.Picoseconds);
                    if(x<LeftInset||x>LeftInset+width)continue;
                    double low=edge.Logic==1?-1:1;
                    i.L(x,y+6,x,y0-6,"#85BCA5F8",.95);
                    i.Poly([new(x-3.6,v50-low*3),new(x+3.6,v50-low*3),new(x,v50+low*4)],Lilac);
                }
            }
            if(point>=LeftPs&&point<=RightPs){
                double x=X(point);
                i.L(x,y,x,y0,"#B7F6CF89",1.0);i.Circle(x,Y(value),3,line.Color,Bg,1.2);
            }
            i.Pop();
            y=y0;
        }
        if(t[CursorIndex]<LeftPs||t[CursorIndex]>RightPs){
            bool left=t[CursorIndex]<LeftPs;
            i.T(left?"◀ 游标":"游标 ▶",left?LeftInset:LeftInset+width,Header+3,11.5,Gold,true,0,75,left?0:1);
        }
    }
}

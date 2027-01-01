using System.Runtime.CompilerServices;

namespace ChipLab.Silicon;

// The screen is an optical projection of immutable GDS masks. Only the mask
// palette, relative opacity and microscope scale are illustrative. A sub-pixel
// feature contributes in proportion to its area; no minimum-width filler lines.
public readonly record struct Projection(int Width,int Height,double Left,double Top,double PixelsPerNm)
{
    public NmRect Bounds=>new((int)Math.Floor(Left),(int)Math.Floor(Top-Height/PixelsPerNm),
        (int)Math.Ceiling(Left+Width/PixelsPerNm),(int)Math.Ceiling(Top));
    public double X(double x)=>(x-Left)*PixelsPerNm;
    public double Y(double y)=>(Top-y)*PixelsPerNm;
    public static Projection All(Die d,int edge){
        double q=(double)edge/Math.Max(d.Width,d.Height);
        return new((int)Math.Ceiling(d.Width*q),(int)Math.Ceiling(d.Height*q),0,d.Height,q);
    }
}
public static class Films
{
    // Exact ordinal of Stencil.Masks. A layer mask, never a design-region tag.
    public const uint All=(1u<<22)-1,Front=(1u<<8)-1,Local=Front|0x300,Metals=((1u<<19)-1)^Local;
    public const uint Main=(1u<<19)-1;
    public const uint Devices=(1<<0)|(1u<<4)|(1u<<5)|(1u<<6)|(1u<<7);
    public static readonly int[] Colors=[
        0x436659,0x69985F,0x93664B,0x945B89,0x79AC64,0xE0C17F,0xE27E64,0xF3DFBA,
        0x72C0A6,0xFAE8AC,0xD6B376,0xF7D993,0x9FC1A6,0xFBE4C5,0xCDA680,0xFFE9BD,
        0x97BFB4,0xFDF1D8,0xE5C693,0xE4B35A,0xAC8DCD,0x72C3B2];
    public static readonly byte[] Opacity=[125,57,60,45,216,230,211,249,167,252,154,250,154,250,162,250,164,245,171,80,48,54];
    public static readonly int[] Stages=[0x82BDF4,0xBEA5FF,0x52FFD5,0xFFC16D,0xC2F683];
    public static bool Show(uint mask,int layer)=>(mask&(1u<<layer))!=0;
}
public sealed partial class Lens
{
    public readonly Die Die;
    public readonly Projection P;
    public readonly uint Mask;
    public readonly int[] Base;
    public readonly int[] Active;
    public readonly List<int> Chips=[];
    public readonly List<int> Tracks=[];
    public readonly int[] Layers=new int[22];
    public readonly ProbeFrame? Probe;
    public readonly List<int> Outer=[];
    public int ChannelsVisible{get;private set;}
    public int SelectedNet=-1;
    public int SelectedCell=-1;
    public int SelectedNode=-1;
    public int SelectedMos=-1;
    public DrivePath? Branch;
    public MaskWalk? Walk;
    public int Focus=-1;
    public int HighlightedRoutes{get;private set;}
    public int HighlightedDevices{get;private set;}
    public int HighlightedCells{get;private set;}
    readonly NmRect rect;
    readonly Penography surface;
    // SpatialDirectory maintains query stamps. Capture its indices on the
    // owning thread. Only immutable masks and private buffers cross threads.
    sealed record Selection(List<int> Cells,List<int> Segments);
    public static Func<Lens> PrepareSurface(Die d,Projection view,uint mask){
        var rect=view.Bounds;var choose=new Selection([],[]);
        d.Cells.Query(rect.Expand(300),choose.Cells);
        d.Tracks.Query(rect,choose.Segments);
        return ()=>new Lens(d,view,mask,null,choose);
    }
    public Lens(Die d,Projection view,uint mask,ProbeFrame? probe=null):this(d,view,mask,probe,null){}
    Lens(Die d,Projection view,uint mask,ProbeFrame? probe,Selection? quick){
        Die=d;P=view;Mask=mask;rect=view.Bounds;
        if(P.Width<1||P.Height<1||P.PixelsPerNm<=0||P.Width*(long)P.Height>32000000)
            throw new ArgumentOutOfRangeException(nameof(view));
        if(probe!=null){
            if(probe.Die!=d)throw new InvalidDataException("探针版核心不符");
            Probe=probe;probe.Visible(rect,Outer);
            foreach(int j in Outer)Layers[probe.Shapes[j].Mask.Layer]++;
        }
        Base=new int[P.Width*P.Height];Active=new int[Base.Length];
        if(quick!=null){Chips=quick.Cells;Tracks=quick.Segments;}
        else{d.Cells.Query(rect.Expand(300),Chips);d.Tracks.Query(rect,Tracks);}
        Chips.RemoveAll(j=>!d.Chips[j].Bounds.Expand(300).Touches(rect));
        Tracks.RemoveAll(j=>!d.Routes[j].Rect.Touches(rect));
        var salts=new List<int>[19];
        for(int j=8;j<salts.Length;j++)salts[j]=[];
        foreach(int j in Tracks){
            int layer=d.Routes[j].Layer;
            if(Films.Show(mask,layer))salts[layer].Add(j);
        }
        if(quick==null)foreach(int i in Chips){
            var c=d.Chips[i];
            foreach(var t in c.M.Mos)if(rect.Contains(c.Transform(t.Rect).X,c.Transform(t.Rect).Y))ChannelsVisible++;
            foreach(var m in c.M.Masks)if(c.Transform(m.Rect).Touches(rect))Layers[m.Layer]++;
        }
        if(quick==null)foreach(int j in Tracks)Layers[d.Routes[j].Layer]++;
        // Passes own disjoint cache-line-aligned rows. The parallel order has
        // no influence on alpha composition or on the chip's hit-test index.
        int stripes=Chips.Count>350&&view.Height>=160?Math.Min(Environment.ProcessorCount,8):1;
        Array.Fill(Base,0x0C1519);
        void RenderRows(int segment){
            int y0=P.Height*segment/stripes,y1=P.Height*(segment+1)/stripes;
            var outp=new Penography(P,Base,y0,y1);
            var box=new NmRect(rect.Left,(int)Math.Floor(P.Top-y1/P.PixelsPerNm),rect.Right,(int)Math.Ceiling(P.Top-y0/P.PixelsPerNm));
            if(probe!=null)outp.Mark(probe.Bounds,0x1B302C,255);
            outp.Mark(new(0,0,d.Width,d.Height),0x253D36,255);
            foreach(int j in Chips){
                var c=d.Chips[j];
                if(!c.Bounds.Expand(300).Touches(box))continue;
                foreach(var m in c.M.Masks){
                    if(!Films.Show(mask,m.Layer))continue;
                    outp.Film(c.Transform(m.Rect),m.Layer);
                }
            }
            for(int z=8;z<19;z++)if(Films.Show(mask,z))
                foreach(int j in salts[z]){
                    var r=d.Routes[j].Rect;
                    if(r.Touches(box))outp.Film(r,z);
                }
            if(probe!=null)foreach(int j in Outer){
                var q=probe.Shapes[j].Mask;
                if(Films.Show(mask,q.Layer)&&q.Rect.Touches(box))outp.Film(q.Rect,q.Layer);
            }
            outp.Develop(box,d.Width,d.Height);
        }
        if(stripes>1)Parallel.For(0,stripes,RenderRows);else RenderRows(0);
        if(quick!=null){Tracks.Clear();Tracks.TrimExcess();}
        Base.CopyTo(Active,0);
        surface=new(P,Active,0,P.Height);
    }

    public void ShowWalk(MaskWalk walk){
        var g=walk.Graph;
        if(g.Die!=Die)throw new InvalidDataException("走线来自其他版图");
        for(int i=0;i<Active.Length;i++)Active[i]=((Base[i]>>2)&0x3F3F3F)+0x031016;
        HighlightedRoutes=0;
        void Paint(int n,int color,int opacity,double gain){
            var q=g.Tiles[n];
            if(Films.Show(Mask,q.Layer)&&(!q.External||Probe!=null)&&q.Box.Touches(rect))
                surface.Mark(q.Box,color,opacity,gain);
        }
        for(int i=0;i<g.Tiles.Count;i++)Paint(i,0x609CCA,154,8);
        foreach(int n in walk.Path){
            var q=g.Tiles[n];
            if(!q.Via)Paint(n,0x4DF5D0,255,24);
            if(Films.Show(Mask,q.Layer)&&(!q.External||Probe!=null)&&q.Box.Touches(rect))HighlightedRoutes++;
        }
        foreach(int n in walk.Path)if(g.Tiles[n].Via)Paint(n,0xFFF0AC,255,24);
        if(walk.Step>=0)Paint(walk.Step,0xFF9960,255,48);
    }
    public void Expose(PhysicalState? state=null,TraceView? mode=null,Propagation? spread=null){
        Base.CopyTo(Active,0);
        if(Walk!=null){HighlightedCells=HighlightedDevices=0;ShowWalk(Walk);return;}
        if(mode.HasValue||SelectedNet>=0){
            // Darken only the optical background. Electrical footprints, mask
            // coverage, the underlying GDS and the hit index never change.
            double z=Math.Clamp((P.PixelsPerNm-.002)/.016,0,1);
            int shade=(int)((spread!=null?187:mode==TraceView.Dependency?148:163)*(1-z*.80));
            for(int j=0;j<Active.Length;j++){
                int value=Active[j];
                if(value==0x0C1519)continue;
                int r=(value>>16)&255,g=(value>>8)&255,b=value&255;
                Active[j]=((r+(((9-r)*shade)>>8))<<16)|((g+(((30-g)*shade)>>8))<<8)|(b+(((38-b)*shade)>>8));
            }
        }
        HighlightedCells=HighlightedRoutes=HighlightedDevices=0;
        if(state!=null&&state.Die!=Die)throw new ArgumentException("Wrong layout");
        if(spread!=null&&(spread.Physical!=state||spread.Epoch!=state?.Epoch))throw new ArgumentException("Previous state");
        if(state!=null&&mode.HasValue)Trace(state,mode.Value,spread);
        if(SelectedCell>=0){
            var c=Die.Chips[SelectedCell];
            if(Branch is DrivePath route){
                int tint=route.Level==1?0xFAAD63:0x71C0FF;
                foreach(var f in c.M.Masks)
                    if(f.Net>=0&&route.Nodes.Contains(f.Net)&&Films.Show(Mask,f.Layer))
                        surface.Mark(c.Transform(f.Rect),tint,158,1.4);
                if(Films.Show(Mask,4)&&Films.Show(Mask,6))foreach(int k in route.Devices)
                    surface.Mark(c.DeviceBox(k),tint,230,2.5);
            }
            if(SelectedNode>=0)foreach(var m in c.M.Masks){
                if(m.Net==SelectedNode&&Films.Show(Mask,m.Layer))surface.Mark(c.Transform(m.Rect),0xFDF3A0,202,1.5);
            }
            if(SelectedMos>=0&&Films.Show(Mask,4)&&Films.Show(Mask,6)){
                var box=c.DeviceBox(SelectedMos);
                surface.Mark(box,0xFFF4C0,220,2.6);
            }
        }
        if(SelectedNet>=0)Net(SelectedNet,0xFFE681,245,4.8,true);
    }
    void Net(int n,int color,int alpha,double brightness,bool pins=false){
        foreach(int j in Die.NetRoutes[n]){
            var r=Die.Routes[j];
            if(!Films.Show(Mask,r.Layer)||!r.Rect.Touches(rect))continue;
            surface.Mark(r.Rect,color,alpha,brightness);HighlightedRoutes++;
        }
        if(Probe!=null&&Probe.Traces.TryGetValue(n,out int[]? wires)){
            foreach(int j in wires){
                var r=Probe.Shapes[j].Mask;
                if(!Films.Show(Mask,r.Layer)||!r.Rect.Touches(rect))continue;
                surface.Mark(r.Rect,color,alpha,brightness);HighlightedRoutes++;
            }
        }
        if(!pins)return;
        // Hard-wired power is present in nearly every standard cell.
        foreach(int i in Chips){
            var c=Die.Chips[i];
            if(Array.IndexOf(c.Nets,n)<0)continue;
            foreach(var q in c.M.Masks)if(Films.Show(Mask,q.Layer)&&c.PinNet(q.Net)==n)
                surface.Mark(c.Transform(q.Rect),color,alpha,brightness);
        }
    }
    // A path is a list of real nets, not lines drawn between cell centres.
    // Sampled hops can share a net across cycles. The selected step wins.
    public void FaultExposure(IReadOnlyDictionary<int,int> colors,int focus){
        Expose();
        // A low-magnification optical halo follows only visible route
        // rectangles. It does not alter mask geometry, depth IDs or picking.
        int glow=P.PixelsPerNm<.004?(int)Math.Ceiling(1.65/P.PixelsPerNm):0;
        if(glow>0){
            foreach(var (n,color) in colors)if(n>=2){
                foreach(int j in Die.NetRoutes[n]){
                    var route=Die.Routes[j];
                    if(!Films.Show(Mask,route.Layer)||!route.Rect.Touches(rect))continue;
                    surface.Mark(route.Rect.Expand(glow),n==focus?0xFFD075:color,n==focus?98:53,1.3);
                }
            }
        }
        foreach(var (n,color) in colors)if(n>=2&&n!=focus)Net(n,color,245,24);
        foreach(int i in Chips){
            var c=Die.Chips[i];
            bool any=false;foreach(int n in c.Nets)if(n>=2&&colors.ContainsKey(n)){any=true;break;}
            if(!any)continue;
            foreach(var q in c.M.Masks)if(Films.Show(Mask,q.Layer)&&colors.TryGetValue(c.PinNet(q.Net),out int color))
                surface.Mark(c.Transform(q.Rect),color,228,4.6);
        }
        if(focus>=2)Net(focus,0xFFD075,255,8,true);
    }
    int Stage(byte stages){
        if(stages==0)return -1;
        if(Focus>=0)return (stages&(1<<Focus))!=0?Films.Stages[Focus]:-1;
        return Films.Stages[Math.Min(4,System.Numerics.BitOperations.TrailingZeroCount((uint)stages))];
    }
    void Trace(PhysicalState state,TraceView mode,Propagation? wave){
        byte[] now=wave?.Levels??state.Signals;
        bool detail=P.PixelsPerNm>=.003;
        if(mode!=TraceView.Conducting){
            for(int n=2;n<Die.Nets.Length;n++){
                int rgb;
                if(mode==TraceView.Dependency)rgb=Stage(state.Depend[n]);
                else {
                    if(wave!=null ? wave.Index<0||!wave.ChangedHere(n) : now[n]==state.Prior[n])continue;
                    rgb=now[n]==0?0x72BEFF:0xFFAC58;
                }
                if(rgb>=0)Net(n,rgb,249,detail?1.65:wave==null?5.4:11.0);
            }
        }
        bool canSeeChannel=Films.Show(Mask,4)&&Films.Show(Mask,6);
        if(!canSeeChannel&&mode==TraceView.Conducting)return;
        foreach(int i in Chips){
            var c=Die.Chips[i];var m=c.M;
            if(m.Mos.Length==0)continue;
            int color=-1;
            if(mode==TraceView.Dependency){
                color=Stage(state.Stages[i]);if(color<0)continue;
                HighlightedCells++;
                // A dependency identifies the active gate and its selected
                // route. It makes no claim about an individual conducting MOS.
                foreach(var q in m.Masks)if(q.Layer is 4 or 6 or 8 && Films.Show(Mask,q.Layer))
                    surface.Mark(c.Transform(q.Rect),color,detail?95:223,detail?1.0:2.3);
                continue;
            }
            var sv=wave?.DeviceState(c)??c.State(now);
            int[]? old=mode==TraceView.Toggle?(wave?.DeviceState(c,true)??c.State(state.Prior)):null;
            bool on=false;
            foreach(var t in m.Mos){
                if(mode==TraceView.Toggle){
                    if(sv[t.Gate]==old![t.Gate])continue;
                    color=sv[t.Gate]==0?0x72BEFF:0xFFAC58;
                }else{
                    if(!t.Conducts(sv))continue;
                    color=t.P?0xFFC177:0x58FFD1;
                }
                var box=c.Transform(t.Rect);
                if(!canSeeChannel||!box.Touches(rect))continue;
                on=true;HighlightedDevices++;
                surface.Mark(box,color,252,detail?1.65:7.3);
            }
            if(on)HighlightedCells++;
        }
    }
    // A separate read-only exposure. Nothing here affects the live layer.
    // Only actual signal masks and pin conductors are tinted. No straight
    // lines between placement centres stand in for the metal routes.
    public int[] Difference(NetImpact delta,IEnumerable<int> path){
        if(Die!=delta.Die||!delta.Fresh)throw new InvalidDataException("差异记录已过期");
        var trace=path.ToHashSet();
        var pixels=new int[Base.Length];
        for(int j=0;j<pixels.Length;j++)pixels[j]=((Base[j]>>2)&0x3F3F3F)+0x000912;
        var outp=new Penography(P,pixels,0,P.Height);
        void Paint(int net,NmRect rect){
            if(!delta.Different(net))return;
            bool start=net==delta.Source,hit=trace.Contains(net);
            int tint=start?0xFF9671:hit?0xFFE37D:0x42EDD3;
            outp.Mark(rect,tint,hit?255:206,hit?84:23);
        }
        if(Probe!=null)foreach(int j in Outer){
            var q=Probe.Shapes[j].Mask;
            if(Films.Show(Mask,q.Layer))Paint(q.Net,q.Rect);
        }
        foreach(int n in delta.Changed)foreach(int j in Die.NetRoutes[n]){
            var r=Die.Routes[j];if(Films.Show(Mask,r.Layer)&&r.Rect.Touches(rect))Paint(n,r.Rect);
        }
        foreach(int j in Chips){
            var c=Die.Chips[j];
            bool hit=false;
            foreach(int n in c.Nets)if(delta.Different(n)){hit=true;break;}
            if(hit)foreach(var q in c.M.Masks)if(Films.Show(Mask,q.Layer))Paint(c.PinNet(q.Net),c.Transform(q.Rect));
        }
        return pixels;
    }

    readonly struct Penography
    {
        readonly Projection p;
        readonly int[] pixels;
        readonly int yMin,yMax;
        public Penography(Projection p,int[] pixels,int lo,int hi){
            this.p=p;this.pixels=pixels;yMin=lo;yMax=hi;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Mix(int a,int b,int amount){
            if(amount>=254)return b;
            const int rb=0xFF00FF, g=0x00FF00;
            return unchecked(((((a&rb)*(256-amount)+(b&rb)*amount)>>8)&rb)|
                ((((a&g)*(256-amount)+(b&g)*amount)>>8)&g));
        }
        public void Film(NmRect box,int z){
            int op=Films.Opacity[z];
            if(z>7&&p.PixelsPerNm>.038&&z%2==0)op-=32;
            Mark(box,Films.Colors[z],op);
        }
        // Area integration on exact bounds. At high magnification the contact
        // and conductor masks retain their original rectangular edges.
        public void Mark(NmRect box,int rgb,int opacity,double gain=1){
            double y0=p.Y(box.Top),y1=p.Y(box.Bottom);
            if(y1<=yMin||y0>=yMax)return;
            double l=p.X(box.Left),r=p.X(box.Right);
            if(r<=0||l>=p.Width)return;
            int x0=Math.Max(0,(int)Math.Floor(l)),x1=Math.Min(p.Width,(int)Math.Ceiling(r));
            int t=Math.Max(yMin,(int)Math.Floor(y0)),b=Math.Min(yMax,(int)Math.Ceiling(y1));
            for(int y=t;y<b;y++){
                double line=Math.Min(y+1.0,y1)-Math.Max(y0,y);
                int row=y*p.Width;
                for(int x=x0;x<x1;x++){
                    double f=(Math.Min(x+1.0,r)-Math.Max(l,x))*line;
                    int a=(int)(opacity*Math.Min(1,f*gain)+.5);
                    if(a==0)continue;
                    int k=row+x;
                    pixels[k]=Mix(pixels[k],rgb,a);
                }
            }
        }
        public void Develop(NmRect _,int width,int height){
            int l=Math.Max(0,(int)p.X(0)),r=Math.Min(p.Width,(int)Math.Ceiling(p.X(width)));
            int lo=Math.Max(yMin,(int)p.Y(height)),hi=Math.Min(yMax,(int)Math.Ceiling(p.Y(0)));
            double gain=Math.Clamp(.003/p.PixelsPerNm,1,1.77);
            for(int y=lo;y<hi;y++)for(int j=y*p.Width+l,k=y*p.Width+r;j<k;j++){
                int pixel=pixels[j];
                int Tone(int v)=>Math.Clamp((int)Math.Round((v-111)*gain+111),0,255);
                pixels[j]=(Tone(pixel>>16)<<16)|(Tone((pixel>>8)&255)<<8)|Tone(pixel&255);
            }
        }
    }
}

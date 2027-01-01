namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // Logisim itself drew every background, in the source coordinate system.
    // Only luminance is remapped. The coloured nets below are live node IDs.
    readonly Dictionary<(string,bool),BitmapSource> bitmaps=[];
    readonly List<(string,bool)> hotImages=[];
    Part? pendingPart;
    BitmapSource CircuitMap(Block b,bool original){
        return DiagramMap(b.Sheet().Diagram,original);
    }
    BitmapSource DiagramMap(string source,bool original){
        var key=(source,original);
        if(bitmaps.TryGetValue(key,out var hit)){hotImages.Remove(key);hotImages.Add(key);return hit;}
        using var file=File.OpenRead(Path.Combine(App.ModelFolder,source));
        BitmapSource picture=BitmapFrame.Create(file,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
        if(!original){
            var mono=new FormatConvertedBitmap(picture,PixelFormats.Gray8,null,0);
            int w=mono.PixelWidth,h=mono.PixelHeight;
            var raw=new byte[w*h];mono.CopyPixels(raw,w,0);
            var palette=new List<Color>(256);
            for(int k=0;k<256;k++){
                double a=Math.Pow(1-k/255.0,.75);
                palette.Add(Color.FromRgb((byte)(16+174*a),(byte)(28+183*a),(byte)(40+184*a)));
            }
            picture=BitmapSource.Create(w,h,96,96,PixelFormats.Indexed8,new BitmapPalette(palette),raw,w);
        }
        picture.Freeze();hotImages.Add(key);bitmaps.Add(key,picture);
        while(hotImages.Count>18){bitmaps.Remove(hotImages[0]);hotImages.RemoveAt(0);}
        return picture;
    }
    static Rect BoundsOf(int[] p)=>new(p[0],p[1],Math.Max(p[2],1),Math.Max(p[3],1));
    void CircuitBase(Ink i,Block b,bool paper){
        var r=BoundsOf(b.Sheet().Box);
        if(paper)i.Rect(r.X,r.Y,r.Width,r.Height,"#FFFFFF");
        if(SheetWhenReady(b,paper) is {} art)i.D.DrawDrawing(art.Full);
    }
    int NetMask(Block b,Segment segment){
        int result=0;foreach(int bit in segment.Bits)result|=Flow.Nodes[b.Nets[bit]];return result;
    }
    int[] Nets(Block b,Segment segment)=>segment.Bits.Select(j=>b.Nets[j]).ToArray();
    bool SameSegment(Block b,Segment s,int[] pins){
        if(s.Bits.Length!=pins.Length)return false;
        for(int k=0;k<pins.Length;k++)if(b.Nets[s.Bits[k]]!=pins[k])return false;
        return true;
    }
    void PaintActiveWires(Ink i,Block b,double width,bool mini){
        bool pale=!mini&&originalColors;
        foreach(var s in b.Sheet().Wires){
            int activity=NetMask(b,s);bool marked=!mini&&wire!=null&&SameSegment(b,s,wire);
            if(!marked&&!Flow.Live(activity))continue;
            var v=s.Ends;
            string c=marked?pale?"#CB2572":"#F8A4D1":Light(activity);
            bool primary=Flow.Primary(activity);
            double thickness=width*(s.Bits.Length>1?1.37:1)*(marked?1.68:primary?1:.74);
            if(pale)c=marked?"#AB1E65":primary?"#087769":"#305CA4";
            if(!mini&&(primary||marked))i.L(v[0],v[1],v[2],v[3],Alpha(c,.19),thickness*3.2);
            i.L(v[0],v[1],v[2],v[3],primary||marked?c:Alpha(c,.83),thickness);
        }
    }
    void DrawCircuit(Ink i)=>ChartSingle(i);
    (Part? part,Segment? wire) FindHit(Point pt){
        if(pt.Y<46||pt.Y>scene.ActualHeight-35)return(null,null);
        var x=Unmap(pt);Part? p=null;double score=double.PositiveInfinity;
        foreach(var item in circuit.Drawn()){
            if(item.Name=="Text")continue;
            var box=BoundsOf(item.Shape().Box);box.Inflate(Math.Max(1,2/Scale),Math.Max(1,2/Scale));
            if(!box.Contains(x))continue;
            double rank=box.Width*box.Height;
            if(rank<score){p=item;score=rank;}
        }
        if(p!=null)return(p,null);
        double dist=Math.Min(12,5/Scale);Segment? best=null;
        foreach(var s in circuit.Sheet().Wires){
            if(s.Bits.Length==0)continue;
            var ends=s.Ends;
            Point a=new(ends[0],ends[1]),z=new(ends[2],ends[3]);
            var delta=z-a;
            double t=delta.LengthSquared==0?0:Math.Clamp(Vector.Multiply(delta,x-a)/delta.LengthSquared,0,1);
            double d=(x-a-delta*t).Length;
            if(d<dist){dist=d;best=s;}
        }
        return(null,best);
    }
    string SignalName(Block b,int[] pins){
        var src=b.Parts.FirstOrDefault(p=>p.Name is "Tunnel" or "Pin"&&p.Label.Length>0&&p.Port(0).AsSpan().SequenceEqual(pins));
        return src?.Label??(pins.Length==0?"未接线":"N"+pins[0]+(pins.Length>1?"  ["+pins.Length+" bit]":""));
    }
    string? CircuitHint(Point pt){
        var (p,s)=FindHit(pt);
        if(p!=null)return p.Title+(p.Child!=null?"  ·  双击进入":"")+"\n"+(p.Pins.Length==0?"":string.Join("   ",p.Pins.Take(3).Select(BusText)));
        if(s!=null){var bus=Nets(circuit,s);return SignalName(circuit,bus)+"   "+BusText(bus)+"   "+bus.Length+" bit";}
        return null;
    }
    bool ChartOnPaper(Point point)=>!Atlas.ModuleOpen&&Atlas.Field.Contains(point)&&!Atlas.Mini.Contains(point)&&!Atlas.Panel.Contains(point);
    void PickCircuit(Point pt,bool twice){
        var (p,s)=FindHit(pt);
        if(AtlasOn){
            if(twice&&p!=null&&ChartStepAllowed(p))ChartExpand(Atlas,p);
            else if(p!=null)ChartChoose(Atlas,p);
            else if(s!=null)ChartChoose(Atlas,null,Nets(circuit,s));
            return;
        }
        if(twice&&p!=null){if(p.Child!=null)Enter(p.Child);else if(p.Count>0)GateMap(p);else FromPart(p);return;}
        if(p!=null){SelectPart(p);return;}
        if(s!=null)SelectBus(Nets(circuit,s));
    }
    void SelectPart(Part p){
        selected=p;wire=null;following=false;unit=mos=selGroup=-1;
        if(p.Name is "Pin" or "Tunnel"&&p.Pins.Length>0)wire=p.Pins[0];
        inspectorScroll.ScrollToHome();SetToolbar();Sync();
    }
    void SelectBus(int[] bus){
        following=false;wire=bus;selected=null;unit=mos=selGroup=-1;
        inspectorScroll.ScrollToHome();SetToolbar();Sync();
    }
    void ZoomPart(Part p){pendingPart=p;scene.InvalidateVisual();}
    void Enter(Block b,Part? p=null){
        if(IsSystemPart(p)){OpenExtensionSheet(p!,unit);return;}
        var where=b.File.Id=="lru"?Area.Cache:Area.Cpu;
        ChangeView(where,3,p);
        circuit=b;selected=p;following=p==null;wire=null;unit=mos=selGroup=-1;
        if(p==null)FitDiagram();else ZoomPart(p);
        SetToolbar();Sync();
    }
    void LocateSignal(Block b,string name){
        if(b.SignalPin(name) is {} source){
            Enter(b,source.Part);
            if(AtlasOn)ChartChoose(Atlas,source.Part,source.Part.Pins[source.Index],source.Index);
            return;
        }
        var item=b.Parts.FirstOrDefault(q=>q.Label==name&&q.Name is "Pin" or "Tunnel");
        if(item!=null)Enter(b,item);else Enter(b);
    }
    void GoToRegister(int reg){
        var b=F.Cpu.Child("GRF-32");
        var nets=b.Bus("R"+reg.ToString("00"));
        var p=b.Parts.FirstOrDefault(q=>q.Child!=null&&q.Port("Q").AsSpan().SequenceEqual(nets));
        selectedRegister=reg;
        if(p!=null)Enter(p.Child!,p.Child!.Parts.FirstOrDefault(q=>q.Name=="Register"));else LocateSignal(b,"R"+reg.ToString("00"));
    }
    void FromPart(Part p){
        int q=Flow.FindCell(p);
        if(q<0){Notify("这条线由外部输入或固定电平直接驱动，没有独立晶体管");return;}
        ShowCell(q);
    }
}

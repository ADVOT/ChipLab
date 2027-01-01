using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    readonly record struct VolumeHit(Prism Prism,int Cell,int Net,int Site=-1);
    sealed partial class VolumeScene
    {
        public readonly Micro M;
        public FaultTour? Tour;
        public readonly DieCamera Camera;
        public readonly HeightProfile[] Profiles;
        public readonly ProcessData Process;
        public VolumeStack World;
        public int Profile;
        public int Ceiling=-1; // Auto, then a GDS layer ordinal
        public uint Mask=VolumeStack.All;
        public int Section; // 1 along X, 2 along Y
        public int Cut;
        public int Follow=-1;
        public int VisibleTop{get;private set;}
        public int Tier{get;private set;}
        public int Count=>used;
        public bool Panel;
        public bool Chase=true,PermitChase=true;
        public void AcknowledgeLocation(){Follow=M.Cell;trackedMos=M.Mos;}
        public bool Ready=>frame!=null;
        public double FrameMs;
        public Action<object>? MeasureFlight;
        string surfaceOrigin="";
        public string Level=>projectedTrip?"转场 · GDS 投影 · 端点 XY":Refining?"整片投影 · 正在细化":Tier switch{2=>"逐器件",1=>"布线与掩膜投影",_=>"全片投影与高层金属"};
        public string HeightLabel=>VisibleTop>=8?Stencil.Masks[VisibleTop].Name:VisibleTop==7?"Licon":VisibleTop==6?"poly":VisibleTop==4?"diff":"Si";
        public string Hardware=>gpu.Adapter;
        public bool ReducedLight=>gpu.Limited||gpu.Adapter=="Microsoft WARP";
        readonly VolumeDevice gpu;
        readonly List<int> cells=[],routes=[],outside=[];
        public ProbeFrame? Probe{get;private set;}
        public int WrapperItems{get;private set;}
        public void FitProbe(bool show){
            Probe=show?M.Probe:null;
            Camera.Extent=Probe?.Bounds??dieBox;
            stamp="";
            Whole();
        }
        public void Pad(PadSite site){
            if(Probe==null)FitProbe(true);
            if(Probe==null||Probe.Pads[site.Id-1]!=site)throw new InvalidOperationException("焊盘与裸片不匹配");
            Chase=false;Follow=-1;Section=0;Mask=VolumeStack.All;Ceiling=18;
            CancelZoom();Camera.Frame(site.Window,World.Profile[18].Top,1.5);
        }
        readonly NmRect dieBox;
        readonly Dictionary<int,List<int>> upper=[];
        GpuPrism[] boxes=new GpuPrism[4096];
        VolumeHit[] hits=new VolumeHit[4096];
        int used;
        Projection projected;
        Lens? tile;
        BitmapSource? photo,frame;
        string photoKey="",stamp="",frameKey="";
        Lens? overview;
        NmRect loaded;
        bool fromTop;
        int width,height;
        public VolumeScene(Micro m,VolumeDevice device,Rect r){
            M=m;gpu=device;
            Camera=new(m.D){Field=r};
            Camera.All();dieBox=new(0,0,m.D.Width,m.D.Height);
            string root=Path.Combine(App.Data,"Silicon");
            Profiles=HeightProfile.Load(Path.Combine(root,"stack.json"));
            Process=ProcessData.Load(root);World=new(m.D,Profiles[0],Process);
            for(int layer=14;layer<=18;layer++)upper[layer]=[];
            for(int k=0;k<m.D.Routes.Length;k++){
                var v=m.D.Routes[k];if(v.Layer>=14)upper[v.Layer].Add(k);
            }
        }
        public void ChangeHeights(){
            Profile=1-Profile;World=new(M.D,Profiles[Profile],Process);stamp="";MarkA=MarkB=null;
            if(Inspecting){BuildHeights();Peel(PeelIndex);}
        }
        public void Whole(){
            CancelZoom();ResetStudy();Camera.All();Chase=false;Section=0;Ceiling=-1;Follow=-1;Mask=VolumeStack.All;
        }
        public void Target(int index,int t=-1,bool device=false){
            if(index<0||index>=M.D.Chips.Length)return;
            var c=M.D.Chips[index];var at=t>=0&&t<c.M.Mos.Length?c.DeviceBox(t):c.Bounds;
            if(!device)at=c.Bounds.Expand(115);
            CancelZoom();Camera.Frame(at,device?50:60,device?2.05:1.42);
            if(Section!=0)Cut=Section==1?at.Y:at.X;
            Follow=index;trackedMos=t;Chase=true;
        }
        public void CutAt(int section){
            Section=section;
            if(section==0)return;
            var c=Camera;
            c.Pitch=Math.Max(51,c.Pitch);c.Yaw=section==1?-9:82;
            Cut=(int)Math.Round(section==1?c.Y:c.X);
            if(M.Chip is {} gate&&M.Mos>=0){
                var b=gate.DeviceBox(M.Mos);
                var center=Camera.Project(b.X,b.Y,0);
                if(Camera.Field.Contains(center))Cut=section==1?b.Y:b.X;
            }
        }
        public int TopForZoom(){
            if(Ceiling>=0)return Ceiling;
            if(Probe!=null&&!dieBox.Contains((int)Camera.X,(int)Camera.Y))return 18;
            if(InDetail)return DetailLimit();
            return Camera.Span switch{<6400=>6,<12000=>8,<22000=>10,<38000=>12,<72000=>14,<110000=>16,_=>18};
        }
        static uint PaintVolume(int t,MaterialTag tag,int color=0){
            if(color!=0)return (uint)color;
            return tag switch{
                MaterialTag.Projection=>0x06FFFFFF,
                MaterialTag.Substrate=>0x05455469,MaterialTag.PBody=>0x02465567,
                MaterialTag.Well=>0x023F7195,MaterialTag.GateBody=>0x02536877,
                MaterialTag.NPlus=>0x0248ACAC,MaterialTag.PPlus=>0x02CE7D73,
                MaterialTag.Channel=>0x0255DFD7,MaterialTag.Oxide=>0x03C6F4FE,
                MaterialTag.Gate=>0x04C29875,MaterialTag.Isolation=>0x034A596A,
                MaterialTag.Dielectric=>0x07859EAE,MaterialTag.PolyContact=>0x01BFC5CA,
                _=>t switch{
                    4=>0x0279A281,5=>0x02C99667,6=>0x04CAA07B,7=>0x01B8C0C8,
                    8=>0x017AA8B4,9=>0x01A8BBCB,10=>0x01D2986F,11=>0x01E4BE8E,
                    12=>0x014EA9B7,13=>0x01A6C6D4,14=>0x01CA905C,15=>0x01F4C98B,
                    16=>0x0196B7CC,17=>0x01C4D3E1,18=>0x01E5BD78,_=>0x025E7184
                }
            };
        }
        public static bool Includes(NmRect a,NmRect b)=>a.Left<=b.Left&&a.Right>=b.Right&&a.Top>=b.Top&&a.Bottom<=b.Bottom;
        NmRect ClipSide(NmRect r){
            if(Section==1)return fromTop?r with{Top=Math.Min(Cut,r.Top)}:r with{Bottom=Math.Max(Cut,r.Bottom)};
            if(Section==2)return fromTop?r with{Right=Math.Min(Cut,r.Right)}:r with{Left=Math.Max(Cut,r.Left)};
            return r;
        }
        void Emit(Prism b,int cell,int n,uint color,int site=-1){
            if(Curtain&&b.Top>SliceNm)b=b with{Top=SliceNm};
            var r=ClipSide(b.XY);
            if(r.Right<=r.Left||r.Top<=r.Bottom||b.Top<=b.Bottom||!r.Touches(loaded))return;
            if(used==boxes.Length){
                if(used>=2097152)throw new InvalidDataException("三维视野过宽，请降低倍率或重设视角");
                Array.Resize(ref boxes,used*2);Array.Resize(ref hits,used*2);
            }
            hits[used]=new(b with{XY=r},cell,n,site);
            boxes[used++]=new(r,b.Bottom,b.Top,color);
        }
        static uint Tint(uint paint,uint tint,int percent){
            uint k=(uint)percent;
            uint Shift(int n)=>((paint>>n&255u)*(100-k)+(tint>>n&255u)*k)/100u;
            return paint&0x0f000000|0x10000000u|Shift(16)<<16|Shift(8)<<8|Shift(0);
        }
        uint Colored(Prism b,int j,int net,int stage,int[]? state,int[]? old){
            uint paint=Pigment(b.Layer,b.Material);
            if(Plain)return paint;
            if(Register is {} lesson)return RegisterPaint(paint,lesson,b,j);
            bool metal=b.Layer is >=7 and <=18;
            if(Tour is {} path){
                if(net>=2&&path.Nets.TryGetValue(net,out int tint)&&b.Layer is >=4 and <=18)
                    return (paint&0x0F000000u)|(net==path.Here.Net?0x50FFD075u:0x10000000u|(uint)tint);
                if(j==path.Result.Test.Cell&&b.Mos==path.Result.Test.Mos&&b.Material is MaterialTag.Gate or MaterialTag.Channel)
                    return (paint&0x0F000000u)|0x50FF896Au;
                return b.Layer is >=4 and <=18?paint|0x80000000u:paint;
            }
            bool on=false;
            if(M.Trace==TraceView.Dependency&&M.Bench==null){
                int mask=stage<0?31:1<<stage;
                if(j>=0&&(M.S.Stages[j]&mask)!=0&&b.Layer is 6 or 8)on=true;
                if(net>1&&metal&&(M.S.Depend[net]&mask)!=0)on=true;
                if(IsolateBit&&j!=M.Cell&&(j<0||j!=ReadCell)&&(net<2||net!=M.Net&&net!=ReadNet))on=false;
                if(on){
                    var tint=b.Material switch{
                        MaterialTag.Gate=>0x109EF5DEu,
                        MaterialTag.PPlus=>0x10EA9E86u,
                        MaterialTag.NPlus=>0x1038AA99u,
                        _=>0x104EE4C4u
                    };
                    if(Tier<2&&net>1){
                        int bits=M.S.Depend[net]&mask;
                        if(bits!=0)tint=(uint)Films.Stages[System.Numerics.BitOperations.TrailingZeroCount((uint)bits)];
                    }
                    paint=Tint(paint,tint,Tier<2?63:29);
                }
            }else if(M.Trace==TraceView.Toggle){
                int v=-1;
                if(HasReference(M)&&net>1&&M.V[net]!=M.Old[net])v=M.V[net];
                if(HasReference(M)&&j>=0&&b.Node>=0&&state!=null&&old!=null&&state[b.Node] is 0 or 1&&old[b.Node] is 0 or 1&&state[b.Node]!=old[b.Node])v=state[b.Node];
                if(b.Material is MaterialTag.Channel or MaterialTag.GateBody or MaterialTag.Oxide)v=-1;
                if(v>=0){on=true;paint=Tint(paint,v==1?0x10FFAC58u:0x1072BEFFu,71);}
                else if(HistoryVisible&&net>=2&&j==-1&&Previous!.Contains(net)&&M.Net!=net)
                    paint=Tint(paint,0xAF9BCB,21);
            }else if(M.Trace==TraceView.Conducting&&b.Mos>=0&&j>=0&&state!=null){
                var t=M.D.Chips[j].M.Mos[b.Mos];
                if(t.Conducts(state)&&b.Material is MaterialTag.Gate or MaterialTag.Channel){
                    on=true;paint=Tint(paint,t.P?0x10D994FFu:0x105CFCD0u,60);
                }
            }
            // Local nodes (including internal diffusion) are scoped to one instance.
            // Equal voltages and missing external nets never imply connectivity.
            if(j>=0&&j==M.Cell&&M.Node>=0&&b.Node==M.Node&&b.Material is not (MaterialTag.Oxide or MaterialTag.GateBody or MaterialTag.Channel))
                paint=Tint(paint,0x79D9FF,61);
            else if(j==M.Cell&&M.Mos>=0&&Tier==2&&b.Layer is >=4 and <=10&&Trail is {} proof&&(M.Node<0||M.Node==proof.Fet.Gate)&&proof.Feed.Contains(b))
                paint=Tint(paint,0x82CBF6,24);
            else if(M.Net>1&&net==M.Net&&b.Material is not (MaterialTag.Oxide or MaterialTag.GateBody or MaterialTag.Channel))paint=Tint(paint,0x9ACEEE,36);
            else if(!on&&M.Trace!=null&&b.Layer is >=4 and <=18&&j!=M.Cell)paint|=0x80000000;
            if(j>=0&&M.Cell==j&&M.Mos>=0&&M.Mos==b.Mos&&b.Material is MaterialTag.Channel or MaterialTag.Gate)paint|=0x40000000;
            return paint;
        }
        void Gather(int stage){
            var d=M.D;used=0;
            bool silicon=Films.Show(Mask,VolumeStack.Silicon);
            var height=World.Profile;
            double zmax=Curtain?SliceNm:height[VisibleTop].Top;
            void Block(NmRect r,double low,double high,int layer,MaterialTag tag){
                var v=new Prism(r,low,high,layer,-1,-1,tag);Emit(v,-1,-1,Pigment(layer,tag));
            }
            if(silicon){
                var bottom=Tier==2?height[0].Bottom:height[4].Bottom;
                Block(Camera.Extent,-Process.SubstrateCropNm,bottom,VolumeStack.Silicon,MaterialTag.Substrate);
                if(Probe!=null){
                    // Outside of the cell core only the passive interconnect is
                    // available. Fill no unknown wells or device implants.
                    var b=Camera.Extent;
                    foreach(var part in new NmRect[]{new(b.Left,b.Bottom,b.Right,0),new(b.Left,d.Height,b.Right,b.Top),
                        new(b.Left,0,0,d.Height),new(d.Width,0,b.Right,d.Height)})
                        Block(part,bottom,0,VolumeStack.Silicon,MaterialTag.Substrate);
                }
            }
            if(Tier<2){
                // Far-field mip levels consist solely of the actual visible GDS masks.
                // Keep the upper conductor levels as explicit 3D boxes above the image.
                if(photo!=null)Block(dieBox,height[4].Bottom,0,VolumeStack.Projection,MaterialTag.Projection);
            }else{
                d.Cells.Query(loaded.Expand(900),cells);
                foreach(int j in cells){
                    var c=d.Chips[j];if(!c.Bounds.Expand(900).Touches(loaded))continue;
                    int[]? state=M.Trace is TraceView.Toggle or TraceView.Conducting?M.Local(c):null;
                    int[]? before=M.Trace==TraceView.Toggle?M.Local(c,true):null;
                    foreach(var piece in World.Templates[c.MasterId]){
                        if(piece.Material==MaterialTag.NPlus&&!Films.Show(Mask,1)||piece.Material==MaterialTag.PPlus&&!Films.Show(Mask,2))continue;
                        if(!Films.Show(Mask,piece.Layer)||!Curtain&&piece.Layer<19&&piece.Layer>VisibleTop)continue;
                        if((Curtain||piece.Layer>=VolumeStack.Insulator)&&piece.Bottom>=zmax)continue;
                        if(piece.Layer==VolumeStack.Oxide&&VisibleTop<6||piece.Layer==VolumeStack.Channel&&VisibleTop<4)continue;
                        var r=c.Transform(piece.XY);
                        if(!r.Touches(loaded))continue;
                        var p=piece with{XY=r};if(!IncludeDetail(p,j))continue;
                        int n=c.PinNet(p.Node);
                        Emit(p,j,n,SurfacePaint(p,j,n,stage,state,before));
                    }
                }
            }
            void Segment(int id){
                var r=d.Routes[id];
                if(Cutaway&&r.Layer>=7&&Trail?.Routing.Contains(id)!=true||!Curtain&&r.Layer>VisibleTop||!Films.Show(Mask,r.Layer)||!r.Rect.Touches(loaded))return;
                var z=height[r.Layer];var p=new Prism(r.Rect,z.Bottom,z.Top,r.Layer,-1,-1,MaterialTag.Mask);
                Emit(p,-1,r.Net,SurfacePaint(p,-1,r.Net,stage,null,null));
            }
            if(Tier==0){for(int layer=projectedTrip?transit!.Split:16;layer<=VisibleTop;layer++)foreach(int id in upper[layer])Segment(id);}
            else{
                d.Tracks.Query(loaded,routes);
                foreach(int id in routes)if(Tier==2||d.Routes[id].Layer>=12)Segment(id);
            }
            WrapperItems=0;
            if(Probe is {} ring&&VisibleTop>=12){
                ring.Visible(loaded,outside);
                foreach(int k in outside){
                    var shape=ring.Shapes[k];var r=shape.Mask;
                    if(!Films.Show(Mask,r.Layer)||r.Layer>VisibleTop)continue;
                    var z=height[r.Layer];
                    var b=new Prism(r.Rect,z.Bottom,z.Top,r.Layer,-1,-1,MaterialTag.Mask);
                    uint col=SurfacePaint(b,-2,r.Net,stage,null,null);
                    if(!Plain&&r.Net==M.Net&&M.Net>=0)col=0x51FFC55F;
                    else if(shape.Site>0&&r.Layer==18)col=0x01E8C37F;
                    else if(r.Net<2)col=r.Net==0?0x01849CB5u:0x01D78561u;
                    int prior=used;Emit(b,-2,r.Net,col,shape.Site);WrapperItems+=used-prior;
                }
            }
            // The sidewall is a separate optical surface. GPU depth testing
            // leaves the coplanar metal and via cuts visible in front of it.
            if(Section>0&&(!Inspecting||Coat>0)&&Films.Show(Mask,VolumeStack.Insulator)&&zmax>0)
                Block(Camera.Extent,0,zmax,VolumeStack.Insulator,MaterialTag.Dielectric);
            if(used==0){hits[0]=default;boxes[0]=default;used=1;}
        }
        void ProjectionFor(string moment,int stage,NmRect window){
            if(Tier==2){photo=null;photoKey="";tile=null;surfaceOrigin="geometry";return;}
            if(projectedTrip&&transit is {} still){
                projected=still.P;photo=still.Photo;tile=null;photoKey="";surfaceOrigin="transit";
                return;
            }
            // Upper tracks are true vertical solids. Never burn a second,
            // displaced copy into the surface underneath them.
            int split=Tier==0?16:12;
            uint mask=Mask&Films.Main&((1u<<Math.Min(VisibleTop+1,split))-1);
            if(mask==0||Tier==1&&!window.Expand(24000).Touches(dieBox)){photo=null;photoKey="";tile=null;return;}
            if(Tier==0){
                surfaceOrigin="reuse-overview";
                if(overview==null||overview.Mask!=mask){
                    surfaceOrigin="build-overview";
                    overview=Lens.Plate(M.D,Projection.All(M.D,1536),mask,App.Evidence);
                    photoKey="";
                }
                tile=overview;
            }else{
                var lens=ReadySurface(window,mask);surfaceOrigin="reuse-window";
                if(lens==null){
                    surfaceOrigin="build-window";lens=Surface(M.D,WindowView(window),mask);
                    Keep(lens);
                }
                if(tile!=lens)photoKey="";
                tile=lens;
            }
            if(photoKey==moment&&tile.P.Equals(projected))return;
            projected=tile.P;tile.SelectedNet=M.Net;tile.SelectedCell=M.Cell;tile.SelectedMos=M.Mos;tile.Focus=stage;
            tile.Branch=null;tile.Walk=null;tile.SelectedNode=M.Node;
            if(Plain){tile.SelectedNet=tile.SelectedCell=tile.SelectedMos=-1;tile.Expose();}
            else if(Tour is {} t){tile.SelectedMos=-1;tile.FaultExposure(t.Nets,t.Here.Net);}
            else if(IsolateBit)tile.Expose();
            else tile.Expose(M.S,M.Trace==TraceView.Toggle&&!HasReference(M)?null:M.Trace,M.Wave);
            PaintHistory(tile);
            photo=Optics.Image(tile);photoKey=moment;
        }
        public BitmapSource Draw(Rect view,int stage,double dpi){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var a=Camera;a.Field=view;
            if(PermitChase&&Chase&&M.Cell>=0&&(Follow!=M.Cell||View!=Specimen.Free&&trackedMos!=M.Mos)){
                if(Follow<0)Target(M.Cell,M.Mos);
                else LocateCurrent();
            }
            Cutaway=!Inspecting&&InDetail;
            VisibleTop=TopForZoom();
            // A neutral projection and the separate upper routes must meet
            // at exactly the same cut. Never alter an explicit layer limit.
            TakeTransit();
            if(Travelling&&Camera.Span>=TransitStart&&Ceiling<0&&!Inspecting&&!Cutaway&&Section==0&&
                transit!=null&&TravelMask==transit.Mask)VisibleTop=Math.Max(VisibleTop,transit.Split-1);
            var window=a.Window(-Process.SubstrateCropNm,World.Profile[VisibleTop].Top);
            long area=window.Width*(long)window.Height;
            Tier=area<=26_000_000_000L&&Math.Max(window.Width,window.Height)<380000?2:
                area<=320_000_000_000L&&Math.Max(window.Width,window.Height)<Math.Max(M.D.Width,M.D.Height)*.67?1:0;
            int originalTier=Tier;
            double setup=timer.Elapsed.TotalMilliseconds;
            PrepareTile(window);
            double tileAt=timer.Elapsed.TotalMilliseconds;
            fromTop=Section==1?-a.CS>0:a.SN>0;
            string moment=$"{M.Snapshot}/{M.LastScope}/{M.Cell}/{M.Mos}/{M.Net}/{M.Node}/{M.Trace}/{M.Wave?.Index}/{M.Wave?.Corner}/{M.Wave?.Timed}/{stage}/{Mask}/{VisibleTop}/{Tier}/{(projectedTrip?transit?.Mask:null)}/{IsolateBit}/{ReadCell}/{ReadNet}/{Probe?.Hash}/{Plain}/{Tour?.GetHashCode()}/{Tour?.At}/{historyStamp}";
            string scene=$"{moment}/{Register?.TintKey(M.Trace??TraceView.Dependency)}/{Section}/{Cut}/{fromTop}/{Profile}/{View}/{Cutaway}";
            if(Inspecting)scene+=$"/Z{(Curtain?SliceNm:0):R}/{FinishMode}/{Coat}";
            bool refresh=stamp!=scene||!Includes(loaded,window)||
                Tier==1&&tile!=null&&!Includes(tile.P.Bounds,window);
            double mapMs=0,gatherMs=0;
            surfaceOrigin="unchanged";
            if(refresh){
                var first=timer.Elapsed.TotalMilliseconds;
                ProjectionFor(moment,stage,window);
                mapMs=timer.Elapsed.TotalMilliseconds-first;
                var b=Camera.Extent;
                loaded=Tier==0?new(Math.Min(b.Left-500,window.Left),Math.Min(b.Bottom-500,window.Bottom),Math.Max(b.Right+500,window.Right),Math.Max(b.Top+500,window.Top)):
                    window.Expand(Math.Max(900,Math.Min(12000,window.Width/6)));
                Gather(stage);stamp=scene;gatherMs=timer.Elapsed.TotalMilliseconds-first-mapMs;
            }
            bool fast=Moving||Zooming||Travelling;
            string focus=$"{fast}/{scene}/{view}/{a.X}/{a.Y}/{a.Z}/{a.Span}/{a.Pitch}/{a.Yaw}/{a.Gain}/{dpi}";
            if(!refresh&&frame!=null&&frameKey==focus)return frame;
            double density=fast?Math.Min(Math.Clamp(dpi,1,1.4),Math.Sqrt(1720000/(view.Width*view.Height))):
                Math.Min(Math.Clamp(dpi,1,2.25)*(Tier==2&&used<24000?1.28:1),Math.Sqrt(4200000/(view.Width*view.Height)));
            if(Travelling&&ReducedLight)density=Math.Min(density,
                Math.Min(.92,Math.Sqrt(420000/(view.Width*view.Height))));
            width=Math.Clamp((int)Math.Round(view.Width*density),4,5000);
            height=Math.Clamp((int)Math.Round(view.Height*density),4,5000);
            var pr=photo==null?Projection.All(M.D,2):projected;
            var data=a.FrameData(pr,-Process.SubstrateCropNm,World.Top);
            if(!Plain&&M.Trace==TraceView.Dependency&&Tour==null)data[21]=projectedTrip&&IsolateBit?.64f:.985f;
            if(fast)data[22]=1;
            if(ProcessColor){
                data[24]=1;data[25]=(float)(Curtain?SliceNm:World.Profile[VisibleTop].Top);
                data[26]=Coat switch{0=>0,1=>.28f,_=>1};
            }
            double drawAt=timer.Elapsed.TotalMilliseconds;
            frame=gpu.Render(width,height,data,refresh?boxes:null,refresh?used:0,refresh?photo:null);
            frameKey=focus;FrameMs=timer.Elapsed.TotalMilliseconds;
            if(MeasureFlight!=null){
                var fees=gpu.LastTimings();
                MeasureFlight(new{span=a.Span,center=new[]{a.X,a.Y,a.Z},originalTier,Tier,VisibleTop,surfaceOrigin,fast,limited=gpu.Limited,Refining,projectedTrip,warmMs=transit?.Ms,
                    sourceVerified=transit?.FromGdsFile,travelMask=transit?.Mask,travelSplit=transit?.Split,activeMask=Mask,Ceiling,IsolateBit,ReadCell,ReadNet,width,height,
                    window=new[]{window.Width,window.Height},setupMs=setup,prepareMs=tileAt-setup,mapMs,gatherMs,
                    renderMs=FrameMs-drawAt,gpu.AcquireMs,gpu.PresentMs,gpu.AvoidedBusyBuffer,submitMs=fees[0],waitReadMs=fees[1],copyMs=fees[2],FrameMs,used,
                    clock=M.Revision,device=M.DeviceId,net=M.Net});
            }
            return frame;
        }
        public VolumeHit? Hit(Point pt){
            var r=Camera.Field;if(!r.Contains(pt)||frame==null)return null;
            int j=gpu.Probe((int)((pt.X-r.X)*width/r.Width),(int)((pt.Y-r.Y)*height/r.Height));
            if(j<0||j>=used)return null;
            var hit=hits[j];
            if(hit.Prism.Material!=MaterialTag.Projection)return hit;
            var p=Camera.At(pt);int cell=M.D.FindCell((int)p.X,(int)p.Y);
            return hit with{Cell=cell};
        }
    }
}

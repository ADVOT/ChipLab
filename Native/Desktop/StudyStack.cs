using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Four explanatory planes in an orthographic 3D camera. Their distance is
    // a display parameter; unlike the z axis inside the die it has no process unit.
    QuadSet? stacked;
    bool stackDrawing;
    // The changing affine transforms, z order, leader lines and targets stay
    // live. The local drawing never crosses a view, theme or sample boundary.
    sealed record SpreadPlane(DrawingGroup Image,Point Anchor,string Caption);
    readonly SpreadPlane?[] spreadPlanes=new SpreadPlane?[5];
    readonly record struct PlaneFrame(QuadSet Owner,long Revision,long Sample,int Stage,bool High,int Cell,
        int Mos,int Net,int Node,int Phase,TraceView Trace,bool Light,double W,double H,double Dpi,
        double Magnification,bool Following,uint Mask,object? Wave,int Index,bool Diagram,bool Local);
    PlaneFrame? planeFrame;
    void ClearSpreadPlanes(){planeFrame=null;Array.Clear(spreadPlanes);}
    string DrawPlane(Ink ink,QuadSet live,int k,Rect middle,bool reuse){
        if(!reuse)return DrawStudyContent(new Ink(ink.D,StoryW,StoryH,ink.Dpi),live,k,middle);
        if(spreadPlanes[k] is not {} plane){
            var group=new DrawingGroup();string caption;
            using(var paint=group.Open())caption=DrawStudyContent(new Ink(paint,StoryW,StoryH,ink.Dpi),live,k,middle);
            // Do not freeze: the shared theme brushes must remain mutable.
            spreadPlanes[k]=plane=new(group,linkTo[k],caption);
            if(journeyReview!=null)journeyReview.Recordings++;
        }
        ink.D.DrawDrawing(plane.Image);linkTo[k]=plane.Anchor;return plane.Caption;
    }
    void SpatialStack(Ink i,QuadSet q,double top){
        long start=journeyReview?.StartDrawing()??0;
        bool reuse=(waitingForStack||spreading)&&!play.IsEnabled&&!lessonClock.IsEnabled;
        if(reuse){
            var m=q.Inside;
            var next=new PlaneFrame(q,F.Revision,m.Snapshot,C.Scope,F.High,m.Cell,m.Mos,m.Net,m.Node,
                DisplayFocus,q.Trace,LightMode,i.W,i.H,i.Dpi,stackScale,following,m.Mask,m.Wave,m.Wave?.Index??-1,q.Diagram,q.ShowLocal);
            if(planeFrame!=next){ClearSpreadPlanes();planeFrame=next;}
        }else if(planeFrame!=null)ClearSpreadPlanes();
        if(stacked==null||stacked.Main!=q.Main||stacked.Inside.S!=q.Main.S){
            if(stacked is {} old)old.Main.StackPlate=old.Outside.RingFull;
            stacked=new(q.Main){CarrierOn=false};
            stacked.Outside.RingFull=q.Main.StackPlate;q.Main.StackPlate=null;
        }
        var live=stacked;
        live.Trace=q.Trace;live.Source=q.Source;
        foreach(var lens in new[]{live.Inside,live.Outside}){
            lens.Trace=q.Trace;lens.Wave=q.Inside.Wave;lens.Corner=q.Inside.Corner;lens.Timing=q.Inside.Timing;
            lens.LastScope=q.Main.LastScope;lens.Select(q.Inside.Cell,q.Inside.Mos,q.Inside.Net,q.Inside.Node);
        }
        if(live.Anchor!=q.Inside.Cell){live.Anchor=q.Inside.Cell;QuadFocusInside(live);}
        double h=i.H-top-6,unit=(h-30)/4,split=i.W*.64;
        var mid=new Point(split*.5,top+h*.5)+stackPan;
        double yaw=stackYaw*Math.PI/180,tilt=stackPitch*Math.PI/180;
        double ca=Math.Cos(yaw),sa=Math.Sin(yaw),up=Math.Sin(tilt);
        double ul=Math.Abs(ca)*StoryW+Math.Abs(sa)*StoryH,vl=(Math.Abs(sa)*StoryW+Math.Abs(ca)*StoryH)*up;
        double scale=Math.Min((split-45)/ul,unit*1.12/vl)*stackScale;
        double spacing=unit*Math.Cos(tilt)*1.10*Spread;
        double thickness=Math.Clamp(8*scale,3,14);
        var marks=new Point[5];var anchors=new bool[5];
        var captions=new string[5];
        for(int k=4;k>=1;k--){
            var trans=new Matrix(scale*ca,scale*sa*up,-scale*sa,scale*ca*up,mid.X,mid.Y+(k-2.5)*spacing);
            var center=trans.Transform(new Vector(StoryW/2,StoryH/2));
            trans.Translate(-center.X,-center.Y);stackPose[k]=trans;
            Point[] corners=[new(0,0),new(StoryW,0),new(StoryW,StoryH),new(0,StoryH)];
            trans.Transform(corners);
            string tint=tierColors[k];
            bool hover=InsidePlane(trans,i.Pointer,new(0,0,StoryW,StoryH))||i.Surface?.HoverKey=="space-plate-"+k;
            var dz=new Vector(0,thickness);
            for(int a=0;a<4;a++){
                Point p=corners[a],u=corners[(a+1)%4];
                if(u.X<=p.X)i.Poly([p,u,u+dz,p+dz],a==2?"#163844":"#1C4850","#46717B",1);
            }
            i.Poly(corners,"#0D1C27",Alpha(tint,hover?.84:.5),hover?3:1.35);
            var middle=new Rect(7,5,StoryW-14,StoryH-10);
            linkTo[k]=new(double.NaN,double.NaN);
            i.Transform(trans);i.Clip(middle);
            stackDrawing=true;
            try{captions[k]=DrawPlane(i,live,k,middle,reuse);}
            finally{stackDrawing=false;i.Pop();i.Pop();}
            anchors[k]=middle.Contains(linkTo[k]);
            if(anchors[k])marks[k]=trans.Transform(linkTo[k]);
            i.Poly(corners,"",Alpha(tint,hover?.98:.60),hover?2.5:1.04);
            var high=corners.MaxBy(p=>p.X);
            double y=top+h*.5+(k-2.5)*unit;
            int layer=k;
            var titleBox=new Rect(split+10,y-unit*.41,Math.Max(90,i.W-split-22),unit*.82);
            if(i.Over(titleBox))i.Rect(titleBox.X,titleBox.Y,titleBox.Width,titleBox.Height,Alpha(tint,.08),6);
            i.Poly([high,new Point(Math.Max(split-7,high.X+9),high.Y),new Point(split+6,y)],"",Alpha(tint,.5),1,false);
            i.T("0"+k,split+20,y-19,15,tint,true,1);
            i.T(viewTitles[k],split+52,y-23,h<440?15:18,Bright,true,0,Math.Max(70,i.W-split-73));
            i.T(captions[k],split+20,y+9,12,Sub,false,0,Math.Max(55,i.W-split-44));
            if(unit>121){
                string detail=k switch{
                    1=>live.Main.D.Report.Top,
                    2=>"",
                    3=>live.Inside.Chip?.Name??"",
                    _=>live.Inside.Fet==null?"":"T"+live.Inside.DeviceId
                };
                if(detail.Length>0&&!captions[k].Contains(detail))
                    i.T(detail,split+20,y+31,12,tint,true,1,i.W-split-39);
            }
            i.Target(titleBox,"space-plate-"+k,()=>SetSpace(SpaceMode.Lead,layer),"放大"+viewTitles[k]+"。四层共用同一时钟，虚线标出同一实例。");
        }
        // Links express correspondence of the selected instance, never fake nets.
        for(int k=1;k<=4;k++)if(anchors[k]){
            if(k<4&&anchors[k+1]){
                Point a=marks[k],b=marks[k+1];
                var v=b-a;double len=v.Length;
                if(len>0){
                    v.Normalize();
                    for(double at=0;at<len;at+=8)i.L(a+v*at,a+v*Math.Min(len,at+4),Gold,1.7);
                }
            }
            i.Circle(marks[k].X,marks[k].Y,5.4,Pane,Gold,1.6);i.Circle(marks[k].X,marks[k].Y,2.3,Gold);
        }
        journeyReview?.FinishDrawing(this,start,anchors,marks);
        StartAfterStack();
    }
}

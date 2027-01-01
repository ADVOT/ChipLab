using ChipLab.Silicon;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // Top projection of the same carrier and loop endpoints as the 3D view.
    // The projected land outline is explicitly a view through the substrate.
    static Point Printed(Carrier c,int[] point)=>new(400+800d*point[0]/c.Side,400-800d*point[1]/c.Side);
    void DrawContactPlan(Ink i,Micro m,Carrier c,View2D view,Rect field){
        view.Set(new Rect(0,0,800,800),field);
        i.Clip(field);i.Transform(view.Transform);
        double px=800d/c.Side;
        double d=c.Frame.Side*px;
        double pix=1/Math.Max(.01,view.Transform.Transform(new Vector(1,0)).Length);
        i.Rect(0,0,800,800,"#153839",0,"#809F94",pix);
        i.Circle(450000*px,450000*px,132000*px,"#E6EBDF");
        var image=m.Expose(m.FieldOfView(true,true),MicroStage(m),true);
        i.D.DrawImage(image,new Rect(400-d/2,400-d/2,d,d));
        i.Rect(400-d/2,400-d/2,d,d,"",0,"#8A9475",pix);
        var a=c.Size;
        var hot=new List<CarrierBranch>();
        void Trace(CarrierBranch p,bool focus){
            var t=p.Pad;var from=Printed(c,p.Source);var to=Printed(c,p.Finger);
            var land=Printed(c,p.Land);
            double touch=a.Land*px*.5;
            string? active=PinShade(m,t);
            string color=focus?"#FFEFA5":active??(t.Supply?"#AE8453":"#B69868");
            i.Circle(land.X,land.Y,touch,Alpha(color,.26),Alpha(color,.61),Math.Max(.3*pix,px*5000));
            var prior=to;
            for(int j=1;j<p.Path.Length;j++){
                var next=Printed(c,p.Path[j]);
                i.L(prior,next,color,Math.Max(px*a.Trace,pix*(focus?2:active==null?.52:.9)));prior=next;
            }
            double edge=a.UpperPad*px;
            i.Rect(land.X-edge*.5,land.Y-edge*.5,edge,edge,color);
            if(edge>pix*3)i.Circle(land.X,land.Y,a.Via*px/2,Alpha(Bg,.52));
            double fw=(p.Vertical?a.FingerW:a.FingerL)*px,fh=(p.Vertical?a.FingerL:a.FingerW)*px;
            i.Rect(to.X-fw*.5,to.Y-fh*.5,fw,fh,color);
            i.L(from,to,color,Math.Max(px*a.Wire,pix*(focus?2:.7)));
            i.Circle(from.X,from.Y,a.Ball*px/2,color);
            if(focus){
                i.Circle(land.X,land.Y,touch+2*pix,"",Gold,1.6*pix);
                i.Circle(from.X,from.Y,Math.Max(px*a.Ball,4*pix),"",Gold,1.15*pix);
            }
        }
        foreach(var pin in c.Pins){
            if(pin.Pad.Net==m.Net&&(m.SiteId==0||m.SiteId==pin.Id))hot.Add(pin);
            else Trace(pin,false);
        }
        foreach(var pin in hot)Trace(pin,true);
        if(m.Chip is {} picked){
            var r=picked.Bounds;
            int[] position=[r.X+c.Frame.DX-c.Frame.Side/2,r.Y+c.Frame.DY-c.Frame.Side/2];
            var q=Printed(c,position);
            i.Circle(q.X,q.Y,5*pix,"",Gold,1.5*pix);
            i.Circle(q.X,q.Y,1.5*pix,Gold);
        }
        i.Pop();i.Pop();
    }
    // Resolve against projected physical polylines after inverting the camera.
    // At low magnification choose only the closest branch, never a screen tile.
    static int PlanHit(QuadSet q,Point mouse){
        var view=q.Package;var c=q.Outside.Substrate;
        if(c==null||!view.Area.Contains(mouse))return -1;
        Point p=view.Inverse.Transform(mouse);
        if(p.X<0||p.Y<0||p.X>800||p.Y>800)return -1;
        double screen=1/Math.Max(.01,view.Transform.Transform(new Vector(1,0)).Length);
        double px=800d/c.Side,mid=c.Frame.Side*px*.5;
        bool inside=Math.Abs(p.X-400)<mid&&Math.Abs(p.Y-400)<mid;
        int nearest=inside?0:-1;
        double limit=inside?Math.Max(1.7*screen,px*27000):Math.Max(4*screen,px*c.Size.Land/2);
        double best=limit*limit;
        foreach(var pin in c.Pins){
            var land=Printed(c,pin.Land);var v=p-land;
            if(v.LengthSquared<=Math.Pow(px*c.Size.Land/2,2))return pin.Id;
            Point start=Printed(c,pin.Source);
            foreach(int[] destination in pin.Path){
                Point end=Printed(c,destination);
                var direction=end-start;
                double f=Math.Clamp((p-start)*direction/direction.LengthSquared,0,1);
                var delta=p-(start+direction*f);
                double distance=delta.LengthSquared;
                if(distance<best&&distance<=Math.Pow(Math.Max(3.5*screen,px*28000),2)){
                    best=distance;nearest=pin.Id;
                }
                start=end;
            }
            if(v.LengthSquared<best){nearest=pin.Id;best=v.LengthSquared;}
        }
        return nearest;
    }
    void PlanTap(QuadSet q,Point point,bool twice){
        int id=PlanHit(q,point);
        if(id<0||q.Outside.Ring is not {} frame)return;
        if(id==0){
            var p=q.Package.Inverse.Transform(point);
            q.CarrierOn=false;
            var m=q.Outside;
            double scale=m.Substrate!.Side/800d;
            int x=(int)((p.X-400)*scale+frame.Side*.5-frame.DX);
            int y=(int)((400-p.Y)*scale+frame.Side*.5-frame.DY);
            if(twice){
                int r=Math.Max(m.D.Width,m.D.Height)/2;
                m.FrameBox(new NmRect(x-r,y-r,x+r,y+r));
            }else m.Reset();
            scene.InvalidateVisual();return;
        }
        var pad=frame.Pads[id-1];QuadChoose(-1,net:pad.Net,pad:id);
        if(twice){
            q.CarrierOn=false;q.Outside.FrameBox(pad.Window);scene.InvalidateVisual();
        }
    }
}

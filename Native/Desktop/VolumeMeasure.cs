using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    readonly record struct PickPosition(double X,double Y,double Z,string Material,bool Corner,bool Approximate)
    {
        public Point Project(DieCamera a)=>a.Project(X,Y,Z);
        public double XY(PickPosition other)=>Math.Sqrt((X-other.X)*(X-other.X)+(Y-other.Y)*(Y-other.Y));
    }
    sealed partial class VolumeScene
    {
        public bool Ruler,Plain;
        public PickPosition? MarkA,MarkB;
        public void ToggleRuler(){
            Ruler=!Ruler;MarkA=MarkB=null;Panel=false;CancelZoom();
            RequestFrame?.Invoke();
        }
        // Intersect the camera ray with exactly the box returned by the integer
        // pick buffer. A ray can first reach the sidewall, below the top face.
        public PickPosition Position(Point screen,VolumeHit item,bool corner=false){
            var p=item.Prism;var r=p.XY;var cam=Camera;
            double lo=p.Bottom,hi=p.Top;
            var at=cam.At(screen);
            string label=World.Label(p).Split('·')[0].Trim();
            if(p.Material==MaterialTag.Projection)return new(at.X,at.Y,0,"掩膜投影",false,true);
            double slope=cam.Gain*cam.Lift/cam.Tilt;
            bool Slab(double a,double velocity,double bot,double top){
                if(Math.Abs(velocity)<1e-12)return a>=bot&&a<=top;
                double start=(bot-a)/velocity,stop=(top-a)/velocity;
                lo=Math.Max(lo,Math.Min(start,stop));hi=Math.Min(hi,Math.Max(start,stop));
                return hi>=lo;
            }
            bool centre=Slab(at.X,cam.SN*slope,r.Left,r.Right)&&Slab(at.Y,-cam.CS*slope,r.Bottom,r.Top);
            double z=centre?hi:Math.Clamp(hi,p.Bottom,p.Top);
            var pt=cam.At(screen,z);
            double x=Math.Clamp(pt.X,r.Left,r.Right),y=Math.Clamp(pt.Y,r.Bottom,r.Top);
            if(corner){
                // Use corners in database units. Never round a screen distance
                // to the nearest manufacturing pitch.
                x=x<(r.Left+r.Right)*.5?r.Left:r.Right;
                y=y<(r.Bottom+r.Top)*.5?r.Bottom:r.Top;
                z=z<p.Mid?p.Bottom:p.Top;
            }
            return new(x,y,z,label,corner,!centre);
        }
        public void Mark(Point pt,VolumeHit hit,bool snap){
            CancelZoom();var p=Position(pt,hit,snap);
            if(MarkA==null||MarkB!=null){MarkA=p;MarkB=null;}else MarkB=p;
        }
        public void MeasureHud(Ink i,Rect view){
            if(!Ruler||view.Width<288||view.Height<145||Panel)return;
            var a=Camera;
            string next=MarkA==null?"点一下起点 A":MarkB==null?"点一下终点 B":"再次点击可重测";
            string status="Shift + 点击吸附当前图形角点。Z 取自高度模型。";
            string detail="读数使用芯片坐标，旋转和调整显示比例不改变距离。";
            void Dot(PickPosition pos,string caption,string color){
                var p=pos.Project(a);if(!view.Contains(p))return;
                i.Circle(p.X,p.Y,5.2,Bg,color,1.7);
                i.Circle(p.X,p.Y,1.9,color);
                var other=caption=="A"?MarkB:MarkA;
                double sign=other is {} q&&q.Project(a).X>p.X?-1:1;
                if(other is {} peer&&Math.Abs(peer.Project(a).X-p.X)<.7)sign=caption=="A"?-1:1;
                double tx=Math.Clamp(p.X+21*sign,view.Left+13,view.Right-13);
                double ty=Math.Clamp(p.Y-1,view.Top+15,view.Bottom-15);
                i.Rect(tx-11.5,ty-11,23,22,"#F009121C",5,color);
                i.T(caption,tx,ty-9,12.4,color,true,1,0,.5);
            }
            i.Clip(view);
            static string Info(PickPosition p)=>$"{p.Material}   X {p.X*.001:0.####} μm    Y {p.Y*.001:0.####} μm    Z {p.Z:0.###} nm";
            if(MarkA is {} from){
                status="A    "+Info(from);
                if(MarkB is {} to){
                    var p0=from.Project(a);var p1=to.Project(a);
                    i.L(p0,p1,"#C0050D13",4);i.L(p0,p1,Gold,1.4);
                    Dot(to,"B",Mint);
                    string xy=(from.Corner&&to.Corner?"":"≈ ")+Nm(from.XY(to));
                    next="XY "+xy+"    ·    ΔZ "+(to.Z-from.Z).ToString("+0.###;-0.###;0")+" nm";
                    status=$"ΔX {to.X-from.X:0.###} nm    ΔY {to.Y-from.Y:0.###} nm     {from.Material} → {to.Material}";
                    detail=(from.Corner&&to.Corner?"角点坐标":"光标估读")+"   ·   Z 来自高度模型，包含剖切面。点击重测。";
                }
                Dot(from,"A",Gold);
            }
            i.Pop();
            double w=Math.Min(465,view.Width-22),x=view.Left+9,y=view.Top+43;
            if(Inspecting){
                // Use the space vacated by the height control. In a narrow
                // split pane the former caption obscured the upper probe.
                w=Math.Min(560,view.Width-20);x=view.Left+(view.Width-w)*.5;y=view.Bottom-87;
            }
            i.Rect(x,y,w,79,"#EF0C1620",6,"#66475E71");
            i.T(next,x+12,y+7,13.6,Gold,true,0,w-23);
            i.T(status,x+12,y+30,12.6,Bright,false,0,w-23);
            i.T(detail,x+12,y+53,12.1,Sub,false,0,w-23);
        }
    }
}

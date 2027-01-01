using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    enum Specimen{Free,Wiring,Device,Cross}
    sealed partial class VolumeScene
    {
        public Specimen View;
        public int Step=10;
        public Rect Plan=Rect.Empty;
        public NmRect PlanArea;
        public bool More;
        public bool AutoConnect;
        public bool Cutaway {get;private set;}
        DeviceEvidence? trace;
        int whichProfile=-1,trackedMos=-1;
        public DeviceEvidence? Trail{
            get{
                if(M.Chip is not {} c||M.Mos<0)return null;
                if(trace?.Cell!=c||trace.Mos!=M.Mos||whichProfile!=Profile){
                    whichProfile=Profile;trace=new(World,c,M.Mos);
                }
                return trace;
            }
        }
        sealed record Snapshot(double X,double Y,double Z,double Yaw,double Pitch,double Gain,double Span,
            int Cap,uint Mask,int Section,int Cut,bool Pins,bool Plain,bool Chase,int Follow,int Film,Specimen View,int Step,int Mos);
        Snapshot? previous,beforeCut;
        Snapshot SavePose()=>new(Camera.X,Camera.Y,Camera.Z,Camera.Yaw,Camera.Pitch,Camera.Gain,Camera.Span,
            Ceiling,Mask,Section,Cut,PinLabels,Plain,Chase,Follow,Profile,View,Step,trackedMos);
        public void ResetStudy(){
            ExitProcess();
            Pair=null;previous=beforeCut=null;View=Specimen.Free;PinLabels=false;Panel=More=false;Step=10;Plan=Rect.Empty;
        }
        public void ReturnPose(bool justCut=false){
            ExitProcess();
            Pair=null;var old=justCut?beforeCut:previous;
            if(old==null){ResetStudy();Section=0;return;}
            CancelZoom();
            var a=Camera;
            (a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Gain,a.Span)=(old.X,old.Y,old.Z,old.Yaw,old.Pitch,old.Gain,old.Span);
            if(Profile!=old.Film)ChangeHeights();
            (Ceiling,Mask,Section,Cut,PinLabels,Plain,Chase,Follow,View,Step)=
                (old.Cap,old.Mask,old.Section,old.Cut,old.Pins,old.Plain,old.Chase,old.Follow,old.View,old.Step);
            trackedMos=old.Mos;
            if(old.Follow!=M.Cell||trackedMos!=M.Mos)Chase=false;
            if(!justCut||View==Specimen.Free)previous=null;
            beforeCut=null;Panel=More=false;Plan=Rect.Empty;
        }
        public bool CanReturn=>previous!=null;
        public void ChooseView(Specimen next,bool preserve=false){
            ExitProcess();
            if(next==Specimen.Free){ReturnPose();return;}
            if(Trail is not {} p)return;
            Pair=null;
            if(!preserve){
                if(next==Specimen.Cross&&View==next&&Section!=0){ReturnPose(true);return;}
                previous??=SavePose();
                if(next==Specimen.Cross)beforeCut=SavePose();
            }
            CancelZoom();View=next;Step=10;Mask=VolumeStack.All;Ceiling=-1;Section=0;
            Follow=M.Cell;trackedMos=M.Mos;Chase=true;Panel=More=Plain=false;
            PinLabels=next is Specimen.Device or Specimen.Cross;
            if(Ruler)ToggleRuler();
            var a=Camera;var b=p.Gate; // world-space target
            a.X=b.X;a.Y=b.Y;a.Z=62;a.Gain=1;
            a.Yaw=-16;a.Pitch=43;
            a.Span=Math.Max(1410,Math.Max(b.Width*3.9,b.Height*1.95));
            if(next==Specimen.Cross){
                Ceiling=6;CutAt(1);
                a.Pitch=69;a.Yaw=-4;a.Z=-22;
                a.Span=Math.Max(1190,b.Width*4.4);
            }else if(next==Specimen.Wiring){
                // Frame both ends and every turn, including the real height
                // of the uppermost contact. Use only the visible path.
                var contact=p.Chain.Last();
                double sign=contact.XY.Y<b.Y?-1:1;
                a.Yaw=sign>0?-19:161;a.Pitch=44;
                var path=p.Chain;
                var extent=new NmRect(path.Min(x=>x.XY.Left)-240,path.Min(x=>x.XY.Bottom)-80,
                                      path.Max(x=>x.XY.Right)+240,path.Max(x=>x.XY.Top)+80);
                a.X=extent.X;a.Y=extent.Y;a.Z=contact.Top*.47;
                double w=Math.Abs(a.CS)*extent.Width+Math.Abs(a.SN)*extent.Height;
                double h=(Math.Abs(a.SN)*extent.Width+Math.Abs(a.CS)*extent.Height)*a.Tilt+contact.Top*a.Lift;
                a.Span=Math.Max(1850,Math.Max(w/a.Field.Width,h/a.Field.Height)*Math.Min(a.Field.Width,a.Field.Height)*1.68);
                // Include every visible branch of the connected metal, not
                // just the shortest chain, even inside a mirrored cell.
                var corners=p.Feed.Where(x=>x.Layer>=6).SelectMany(x=>{
                    var r=StackPatch.Meet(p.Cell.Bounds.Expand(480),x.XY);
                    return new[]{a.Project(r.Left,r.Bottom,x.Bottom),a.Project(r.Right,r.Top,x.Bottom),
                        a.Project(r.Left,r.Top,x.Top),a.Project(r.Right,r.Bottom,x.Top),
                        a.Project(r.Left,r.Bottom,x.Top),a.Project(r.Right,r.Top,x.Top)};
                }).ToArray();
                var center=new Point((corners.Min(x=>x.X)+corners.Max(x=>x.X))*.5,(corners.Min(x=>x.Y)+corners.Max(x=>x.Y))*.5);
                a.Shift(a.Center-center);
                var zoom=Math.Max((corners.Max(x=>x.X)-corners.Min(x=>x.X))/(a.Field.Width*.63),
                    (corners.Max(x=>x.Y)-corners.Min(x=>x.Y))/(a.Field.Height*.69));
                a.Span*=Math.Max(.64,zoom);a.Limit();
                a.Shift(new Vector(Math.Min(75,a.Field.Width*.08),0));
            }
        }
        public void LocateCurrent(){
            if(M.Chip is not {} site)return;
            CancelZoom();
            var b=M.Mos>=0?site.DeviceBox(M.Mos):site.Bounds;
            var a=Camera;
            a.X=b.X;a.Y=b.Y;
            if(Section==1)Cut=b.Y;
            if(Section==2)Cut=b.X;
            if(View==Specimen.Free&&Section==0)a.Z=60;
            Follow=M.Cell;trackedMos=M.Mos;Chase=true;
        }
        public void MoveCut(Point pt){
            if(Section==0||Plan.IsEmpty)return;
            Cut=Section==1?(int)Math.Round(PlanArea.Top-PlanArea.Height*Math.Clamp((pt.Y-Plan.Top)/Plan.Height,0,1)):
              (int)Math.Round(PlanArea.Left+PlanArea.Width*Math.Clamp((pt.X-Plan.Left)/Plan.Width,0,1));
            Chase=false;RequestFrame?.Invoke();
        }
        public bool InDetail=>AutoConnect&&Ceiling<0&&Section==0&&Tour==null&&M.Mos>=0&&M.Cell>=0&&
            (View is Specimen.Wiring or Specimen.Device||Camera.Span<6400&&M.Chip is {} c&&
                Camera.Field.Contains(Camera.Project(c.DeviceBox(M.Mos).X,c.DeviceBox(M.Mos).Y,0)));
        int DetailLimit(){
            if(!InDetail||Trail is not {} p)return 6;
            if(View==Specimen.Device)return 7;
            int top=Math.Max(6,Math.Min(p.Last,Step));
            if(View==Specimen.Wiring)return top;
            // In auto mode preserve a clear line of sight to the selected
            // gate on rotation. Lower the entire ceiling before an occluding
            // layer. Do not look through visible metal when picking.
            var a=Camera;var gate=p.Gate;
            var center=a.Project(gate.X,gate.Y,World.Profile[6].Top);
            foreach(var part in p.Feed){
                if(part.Layer<7||part.Layer>top||!Films.Show(Mask,part.Layer))continue;
                var r=part.XY.Expand(Math.Max(3,(int)Math.Ceiling(3/a.Px)));
                var lo=a.At(center,part.Bottom);var hi=a.At(center,part.Top);
                var ray=new Rect(lo,hi);
                if(ray.IntersectsWith(new(r.Left,r.Bottom,r.Width,r.Height)))top=part.Layer-1;
            }
            return top;
        }
        bool IncludeDetail(Prism piece,int j){
            if(!Cutaway||piece.Layer<7||piece.Layer>10)return true;
            if(j!=M.Cell||Trail is not {} p)return false;
            if(View==Specimen.Device)return p.Contacts.Contains(piece);
            return p.Feed.Contains(piece);
        }
        public bool Moving{get;private set;}
        DispatcherTimer? settle;
        public void Motion(bool moving){
            Moving=moving;
            if(!moving){settle?.Stop();return;}
            if(!App.Testing){
                if(settle==null){
                    settle=new(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(105)};
                    settle.Tick+=(_,_)=>{Motion(false);if(!closed)RequestFrame?.Invoke();};
                }
                settle.Stop();settle.Start();
            }
        }
    }
    void SelectStudy(VolumeScene v,Specimen pick){
        if(v.M.Mos<0||v.M.Chip==null){
            if(pick==Specimen.Cross){v.CutAt((v.Section+1)%3);scene.InvalidateVisual();return;}
            if(pick==Specimen.Device&&v.M.Cell>=0){v.Target(v.M.Cell);scene.InvalidateVisual();return;}
            Notify("先选择一个真实栅区，或按 Ctrl + F 输入管号。");return;
        }
        if(guided!=null)LeaveFaultTour(false);
        if(quad!=null)quad.ShowLocal=true;
        v.ChooseView(pick);scene.InvalidateVisual();
    }
}

using ChipLab.Silicon;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    enum Finish { Process, Teaching, Original }
    // A temporary optical inspection. Film colour, trace visibility and the
    // section plane do not own a selection, a simulation or a second camera.
    sealed partial class VolumeScene
    {
        sealed record Inspection(int Top,uint Mask,int Section,int Cut,bool Plain,bool Chase,bool Pins,bool Panel,bool More,Rect Plan);
        Inspection? entry;
        public bool Inspecting=>entry!=null;
        public Finish FinishMode{get;private set;}
        public bool ProcessColor=>Inspecting&&FinishMode==Finish.Process;
        public int Coat{get;private set;}=2;
        public bool ShowSignals{get;private set;}
        public bool Curtain=>Inspecting&&Tier==2;
        public Rect HeightTrack=Rect.Empty;
        public bool Condensed;
        // Monotone piecewise linear scale. Reserve a useful length for the
        // few-nm oxide in the same control that traverses microns of metal.
        // Thickness is interpolated in model nm; never displace mask polygons.
        double[] stops=[];
        static readonly string[] names=["沟道","栅氧","栅极","接触","LI","MCON","M1","V1","M2","V2","M3","V3","M4","V4","M5"];
        public double SliceNm{get;private set;}
        public double PeelIndex{get;private set;}
        public int PeelCount=>names.Length-1;
        public string SliceName=>names[Math.Clamp((int)Math.Ceiling(PeelIndex),0,PeelCount)];
        public int InterconnectIndex=>Camera.Span<7000?6:Camera.Span<26000?8:Camera.Span<70000?10:PeelCount;
        public double OxideNm{
            get{
                if(M.Chip is {} c&&M.Mos>=0&&Process.Oxides.TryGetValue(c.M.Mos[M.Mos].Model,out var data))return data.EquivalentNm;
                return Process.Oxides.Values.Min(p=>p.EquivalentNm);
            }
        }
        public void EnterProcess(bool signals){
            if(Inspecting)return;
            CancelZoom();AcknowledgeLocation();
            entry=new(Ceiling,Mask,Section,Cut,Plain,Chase,PinLabels,Panel,More,Plan);
            Panel=More=false;Plan=Rect.Empty;Chase=false;PinLabels=false;Section=0;
            Mask=VolumeStack.All;Coat=2;Condensed=false;
            ShowSignals=signals;SetFinish(Finish.Process);
            BuildHeights();Peel(InterconnectIndex);
        }
        void BuildHeights(){
            stops=[0,OxideNm,..Enumerable.Range(6,13).Select(layer=>World.Profile[layer].Top)];
            for(int k=1;k<stops.Length;k++)if(stops[k]<=stops[k-1])throw new InvalidDataException("高度模型顺序无效");
        }
        sealed record Magnification(double X,double Y,double Z,double Yaw,double Pitch,double Gain,double Span,int Section,int Cut,double Level);
        Magnification? zoomOrigin;
        public bool AtGate=>zoomOrigin!=null;
        public void GateCloseUp(){
            CancelZoom();
            if(zoomOrigin is {} prior){
                (Camera.X,Camera.Y,Camera.Z,Camera.Yaw,Camera.Pitch,Camera.Gain,Camera.Span,Section,Cut)=
                    (prior.X,prior.Y,prior.Z,prior.Yaw,prior.Pitch,prior.Gain,prior.Span,prior.Section,prior.Cut);
                Peel(prior.Level);zoomOrigin=null;return;
            }
            if(!Inspecting||M.Mos<0||M.Chip is not {} c)return;
            var a=Camera;
            zoomOrigin=new(a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Gain,a.Span,Section,Cut,PeelIndex);
            var b=c.DeviceBox(M.Mos);
            a.X=b.X;a.Y=b.Y;a.Z=OxideNm/2;a.Gain=1;a.Pitch=79;a.Yaw=-4;
            a.Span=Math.Max(365,b.Width*2.92);
            Peel(2);Section=1;Cut=b.Y;
        }
        public void ExitProcess(){
            if(entry is not {} old)return;
            if(AtGate)GateCloseUp();
            entry=null;HeightTrack=Rect.Empty;
            (Ceiling,Mask,Section,Cut,Plain,Chase,PinLabels,Panel,More,Plan)=
                (old.Top,old.Mask,old.Section,old.Cut,old.Plain,old.Chase,old.Pins,old.Panel,old.More,old.Plan);
            AcknowledgeLocation();stamp="";
        }
        public void SetFinish(Finish next){
            FinishMode=next;
            Plain=next==Finish.Original||next==Finish.Process&&!ShowSignals;
        }
        public void Signals(bool on){
            ShowSignals=on;
            if(FinishMode==Finish.Original||FinishMode==Finish.Teaching&&!on)SetFinish(Finish.Process);
            Plain=!on;
        }
        public void SetCoat(int mode){
            Coat=Math.Clamp(mode,0,2);
            // Only the overburden is optical. Never remove field isolation
            // at the silicon surface when the user hides the transparent film.
        }
        public void Peel(double index){
            if(!Inspecting)return;
            stops[1]=OxideNm;
            PeelIndex=Math.Clamp(index,0,PeelCount);
            int a=(int)PeelIndex,b=Math.Min(a+1,PeelCount);
            SliceNm=stops[a]+(stops[b]-stops[a])*(PeelIndex-a);
            // In a close-up, intersect all real solids with this Z plane.
            // Far views have only discrete GDS masks below the routing solids.
            Ceiling=PeelIndex==0?4:Math.Clamp((int)Math.Ceiling(PeelIndex)+4,6,18);
        }
        public void HeightAt(Point cursor,bool drag){
            if(!Inspecting||HeightTrack.IsEmpty)return;
            double x=Math.Clamp((cursor.X-HeightTrack.Left)/HeightTrack.Width,0,1);
            Peel(x*PeelCount);Motion(drag);RequestFrame?.Invoke();
        }
        public void HeightBy(double nm){
            if(!Inspecting)return;
            double z=Math.Clamp(SliceNm+nm,0,stops[^1]);
            int b=1;while(b<PeelCount&&stops[b]<z)b++;
            Peel(b-1+(z-stops[b-1])/(stops[b]-stops[b-1]));
            RequestFrame?.Invoke();
        }
        public void ThroughGate(){
            if(!Inspecting)return;
            if(Section!=0){Section=0;return;}
            // Cut through the selected gate without changing the observer.
            // Use the other axis for a nearly edge-on section.
            Section=Math.Abs(Camera.CS)>=.56?1:2;
            var p=M.Chip is {} c&&M.Mos>=0?c.DeviceBox(M.Mos):(NmRect?)null;
            Cut=Section==1?p?.Y??(int)Math.Round(Camera.Y):p?.X??(int)Math.Round(Camera.X);
        }
        public bool ExposesGate=>!Inspecting||Curtain&&Math.Abs(PeelIndex-2)<.001;
        static uint FinishColor(int layer,MaterialTag material)=>material switch{
            MaterialTag.Substrate=>0x05455970,MaterialTag.PBody=>0x02485869,
            MaterialTag.Well=>0x02376E85,MaterialTag.GateBody=>0x02567382,
            MaterialTag.NPlus=>0x02368E92,MaterialTag.PPlus=>0x02B4747E,
            MaterialTag.Channel=>0x0271DBBE,MaterialTag.Oxide=>0x03A9EFEA,
            MaterialTag.Isolation=>0x03566373,MaterialTag.Dielectric=>0x0788B4C7,
            MaterialTag.Gate=>0x04CEA16B,MaterialTag.PolyContact=>0x01B4BCCC,
            _=>layer switch{
                4=>0x0267A097,5=>0x02BA786A,6=>0x04CEA16B,7=>0x01B4BCCC,
                8=>0x0199ADB7,9=>0x01ABC4DA,10=>0x01DCA978,11=>0x01BECED9,
                12=>0x0197BDCC,13=>0x01BCC5DC,14=>0x01D7A874,15=>0x01B6C8D4,
                16=>0x01A9BCCB,17=>0x01D0CFCC,18=>0x01E2BC77,_=>PaintVolume(layer,material)
            }
        };
        uint Pigment(int layer,MaterialTag material)=>ProcessColor?FinishColor(layer,material):PaintVolume(layer,material);
        // Preserve the material while carrying signal identity into the
        // separate outline pass. The geometry and the integer hit ID never
        // depend on the pigment or on whether a device is selected.
        uint SurfacePaint(Prism b,int j,int net,int stage,int[]? state,int[]? old){
            uint paint=Colored(b,j,net,stage,state,old);
            if(!ProcessColor||(paint&0x10000000)==0)return paint;
            uint basis=FinishColor(b.Layer,b.Material);
            return Tint(basis,paint,54)|(paint&0xF0000000u);
        }
    }
}

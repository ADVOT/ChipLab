using ChipLab.Silicon;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Leader lines are annotation only. All target positions are projected
    // from the actual section; no screen position is reused after rotation.
    void SectionAnnotations(Ink ink,VolumeScene v,Rect r){
        var m=v.M;var a=v.Camera;
        if(!v.AtGate||v.Plain||v.Ruler||!v.Curtain||v.Section!=1||!v.ExposesGate||m.Chip is not {} c||
           m.Mos<0||r.Width<350||r.Height<240||Math.Abs(a.CS)<.80||a.Pitch<62)return;
        var gate=c.DeviceBox(m.Mos);var fet=c.M.Mos[m.Mos];
        if(v.Cut<=gate.Bottom||v.Cut>=gate.Top)return;
        var state=m.Local(c,v.Register?.CompareOld==true);
        string Pin(int pin)=>ChannelLevel(state[pin]);
        var blocked=new List<Rect>();
        var slot=new Rect(r.X+6,r.Y+68,r.Width-12,r.Height-158);
        void Note(Point at,double x,double y,double width,string caption,string tone){
            var target=new Rect(x-width*.5,y-11,width,22);
            if(!slot.Contains(target)||!slot.Contains(at)||blocked.Any(box=>Rect.Inflate(box,4,4).IntersectsWith(target)))return;
            blocked.Add(target);
            var end=new Point(Math.Clamp(at.X,target.Left+2,target.Right-2),Math.Clamp(at.Y,target.Top,target.Bottom));
            ink.L(at,end,"#CC0B1220",3.3);ink.L(at,end,tone,1.25);
            ink.Circle(at.X,at.Y,2.8,"#E5111B21",tone,1.4);
            ink.Rect(target.X,target.Y,width,22,"#E0101920",2,tone,.8);
            ink.T(caption,x,target.Y+2.2,12.3,tone,true,0,width-5,.5);
        }
        var projected=a.Project(gate.X,v.Cut,0);
        if(!slot.Contains(projected))return;
        var up=a.Project(gate.X,v.Cut,.46*v.SliceNm);
        Note(up,up.X,up.Y+24,81,"栅极  G "+Pin(fet.Gate),"#FFDB9C");
        double dx=Math.Abs(a.CS)*gate.Width*a.Px/2;
        double span=Math.Clamp(dx+79,102,Math.Min(201,r.Width*.32));
        foreach(var contact in v.World.Terminals[c.MasterId].Contacts[m.Mos]){
            var land=contact.Strip(c);
            if(land.Bottom>v.Cut||land.Top<=v.Cut)continue;
            double sign=contact.OnLeft(c)?-1:1;
            double x=sign<0?land.Right-Math.Min(45,land.Width*.5):land.Left+Math.Min(45,land.Width*.5);
            var pin=a.Project(x,v.Cut,.39*v.World.Profile[4].Bottom);
            string name=contact.Role+"   "+Pin(contact.Node);
            if(r.Width>570)name=(contact.IsDrain?"漏极 ":"源极 ")+name;
            Note(pin,projected.X+sign*Math.Sign(a.CS)*span,projected.Y+46,r.Width>570?86:53,name,"#C5EEE5");
        }
        Note(a.Project(gate.X-gate.Width*.26,v.Cut,v.OxideNm*.5),
            projected.X-Math.Sign(a.CS)*span,projected.Y-32,100,"栅氧   等效","#BFE5FC");
        Note(a.Project(gate.X+gate.Width*.26,v.Cut,-1),
            projected.X+Math.Sign(a.CS)*span,projected.Y-32,105,"沟道   示意","#ABF6D0");
    }
}

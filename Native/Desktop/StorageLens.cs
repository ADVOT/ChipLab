using ChipLab.Silicon;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    sealed partial class VolumeScene
    {
        public StorageStudy? Register;
        public void FrameRegister(StorageStudy s,Placement c,Rect view){
            var restore=entry;bool active=Inspecting,signals=ShowSignals,shortened=Condensed;var style=FinishMode;int cover=Coat;
            double height=PeelIndex;int cross=Section;
            CancelZoom();Camera.Field=view;Chase=false;PermitChase=false;
            ResetStudy();Section=0;Mask=VolumeStack.All;Ceiling=6;Plain=false;Pair=null;
            if(s.Framing==StorageFrame.Entry)
                (Camera.Yaw,Camera.Pitch,Camera.Gain)=s.InitialOrientation??(-9,27,1);
            if(s.Framing==StorageFrame.Die){
                var all=new NmRect(0,0,M.D.Width,M.D.Height);
                Camera.Frame(all,0,1.10);Ceiling=-1;
            }else if(s.Framing==StorageFrame.Pair){
                Camera.Frame(StorageStudy.PairBox(c,s.PairHere).Expand(120),World.Profile[6].Top,1.57);
            }else Camera.Frame(s.Panorama(c),World.Profile[6].Top,1.18);
            AcknowledgeLocation();s.Frame=false;
            if(active){
                EnterProcess(signals);entry=restore;SetFinish(style);SetCoat(cover);Peel(height);Condensed=shortened;
                if(cross!=0)ThroughGate();
            }
        }
        uint RegisterPaint(uint color,StorageStudy study,Prism part,int j){
            if(j!=study.Here)return color|0x80000000;
            var n=study.Net;int id=part.Mos,node=part.Node;
            bool channel=id>=0&&part.Material is MaterialTag.Channel or MaterialTag.Gate;
            if(channel&&part.Material==MaterialTag.Gate)node=n.Tech.Mos[id].Gate;
            bool group=channel&&study.Featured.Contains(id);
            bool pin=node>=0&&node!=n.Vss&&node!=n.Vdd&&part.Material is not (MaterialTag.Channel or MaterialTag.GateBody or MaterialTag.Oxide or MaterialTag.Gate);
            uint value=color;
            switch(M.Trace){
            case TraceView.Dependency:
                if(group&&study.Relevant(id)||pin&&study.Depends(node))
                    value=Tint(color,0x54D6C3,67);
                break;
            case TraceView.Toggle:
                if(node>=0&&part.Material is not (MaterialTag.Channel or MaterialTag.GateBody or MaterialTag.Oxide)&&study.Changed(node))
                    value=Tint(color,study.Value(node)==1?0x54E8B6u:0xFF8C75u,81);
                break;
            case TraceView.Conducting:
                if(channel&&study.Drives(id)||pin&&study.OnBranch(node))
                    value=Tint(color,study.Route.End==SupplyEnd.High?0x63E9B5u:0x83BBFFu,78);
                else if(group&&study.On(id)==true)value=Tint(color,0xB8B7FE,52);
                break;
            }
            if(channel&&id==study.Selected)return value|0x40000000;
            return value==color&&!group&&part.Material is MaterialTag.Gate or MaterialTag.Channel?color|0x80000000:value;
        }
    }
    sealed partial class StorageStudy
    {
        public StorageNetwork.Pair PairHere{
            get{
                var cells=Featured;
                int first=Array.IndexOf(cells,Selected)&~1;
                return first<0?Net.MainPair(Page):new(cells[first],cells[first+1]);
            }
        }
        public bool OnBranch(int node)=>Route.Confirmed&&(node==Target||Route.Paths.Any(path=>path.Any(j=>{
            var t=Net.Tech.Mos[j];return t.Source==node||t.Drain==node;
        })));
        public bool Relevant(int id){
            var n=Net;
            bool Is(StorageNetwork.Pair pair)=>id==pair.N||id==pair.P;
            bool master=Value(n.Clock)==0;
            // The selected feedback arm, select gates and output controls can
            // be logically significant even if their gate did not change.
            return Page switch{
                0=>Is(n.First)||Is(n.Admit)||Is(n.RetainEnable)||(master?Is(n.Input):Is(n.Retain)||Is(n.RetainReset)),
                1=>Is(n.ClockIn)||Is(n.ClockOut)||Is(n.Transfer),
                2=>Is(n.Sense)||Is(n.SenseReset)||Is(n.KeeperEnable)||master&&Is(n.Keeper),
                _=>Is(n.Output)
            };
        }
        public bool Depends(int pin){
            if(pin==Target)return true;
            foreach(int k in Featured)if(Relevant(k)&&Net.Tech.Mos[k].Gate==pin)return true;
            return Page==1&&pin==Net.Front&&Value(Net.Clock)==1;
        }
    }
    static Point StoragePoint(VolumeScene v,Placement c,int j){
        var box=c.DeviceBox(j);return v.Camera.Project(box.X,box.Y,v.World.Profile[6].Top);
    }
    static bool NAbove(StorageStudy s,VolumeScene? v,Placement c,StorageNetwork.Pair pair){
        if(v==null)return c.DeviceBox(pair.N).Y>c.DeviceBox(pair.P).Y;
        return StoragePoint(v,c,pair.N).Y<=StoragePoint(v,c,pair.P).Y;
    }
    void StoragePins(Ink i,StorageStudy s,VolumeScene v,Rect body){
        if(v.M.Chip is not {} cell||v.Tier!=2||v.VisibleTop!=6||!v.ExposesGate||v.Section!=0||v.Ruler||body.Height<94)return;
        var pair=s.PairHere;
        bool top=NAbove(s,v,cell,pair);
        Rect priorLabel=Rect.Empty;
        var selected=LensBox(v,cell,s.Selected);selected.Inflate(5,4);
        var protectedBox=Rect.Empty;
        if((s.Preview??(s.Echo>0?s.Previous:null)) is {} spot){
            protectedBox=LensBox(v,v.M.D.Chips[spot.Cell],spot.Device);
            protectedBox.Inflate(17,31);
        }
        // Place the letters at the actual projected gate windows. A lead is a
        // UI callout, not an electrical path. It follows camera rotation.
        foreach(int id in new[]{pair.N,pair.P}){
            bool p=cell.M.Mos[id].P,above=top!=p,active=id==s.Selected;
            var at=StoragePoint(v,cell,id);
            if(!body.Contains(at))continue;
            double w=104,h=26;
            // Keep the next bracket and previous location legible, even for
            // neighbouring channels that are a fraction of a micron apart.
            double y=Math.Clamp(at.Y+(above?-43:17),body.Top+(v.Inspecting?7:40),body.Bottom-h-7);
            bool preferLeft=at.X>=body.X+body.Width/2;
            Rect Site(bool left,double py)=>new(Math.Clamp(at.X+(left?-w-23:23),body.Left+5,body.Right-w-5),
                Math.Clamp(py,body.Top+(v.Inspecting?7:40),body.Bottom-h-7),w,h);
            // Near the upper edge a clamped N label can otherwise cover the
            // selected P channel. Score the actual rectangles of both gates,
            // including the other instance when moving across register bits.
            double Score(Rect r){
                double penalty=Math.Abs(y-r.Y)*.01;
                if(r.Contains(at))penalty+=120;
                if(r.IntersectsWith(selected))penalty+=80;
                if(r.IntersectsWith(protectedBox))penalty+=40;
                if(r.IntersectsWith(priorLabel))penalty+=30;
                return penalty;
            }
            var label=Site(preferLeft,y);
            void TryPlace(Rect other){if(Score(other)<Score(label))label=other;}
            if(Score(label)>0){
                TryPlace(Site(!preferLeft,y));
                foreach(double py in new[]{y-h-5,y+h+5,selected.Top-h-2,selected.Bottom+2}){
                    TryPlace(Site(preferLeft,py));TryPlace(Site(!preferLeft,py));
                }
            }
            priorLabel=label;priorLabel.Inflate(2,2);
            string color=active?Gold:v.M.Trace==TraceView.Conducting&&s.Drives(id)?s.Route.End==SupplyEnd.High?Mint:Ice:p?Lilac:Ice;
            if(!v.Plain){
                i.L(at,new Point(label.X>at.X?label.Left:label.Right,label.Top+h/2),color,1.1);
                i.Circle(at.X,at.Y,4,"#DF10171F",color,1.6);
                i.Rect(label.Left,label.Top,w,h,i.Over(label)?Lift:"#EB111A23",3,color,active?1.8:1);
                string status=s.Status(id);
                string rail=s.Drives(id)?s.Route.End==SupplyEnd.High?" · 电源":" · 地":"";
                i.T((p?"P":"N")+"   "+status+rail,label.X+w*.5,label.Y+4,12.3,color,true,0,w-6,.5);
                i.Target(label,"storage-pin-"+id,()=>PickStorageDevice(id,false),s.Net.Role(id)+" · T"+(cell.FirstDevice+id));
            }
        }
    }
}
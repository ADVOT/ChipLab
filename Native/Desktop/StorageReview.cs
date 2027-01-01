using ChipLab.Silicon;
using System.Text.Json;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    async Task ReviewStorage(Action<bool,string> check,Func<string,Task> save,Func<Task> layout){
        stepCamera=true;
        bool narrow=App.TestArgs.Contains("narrow");
        FrameHost.Width=narrow?1080:1552;FrameHost.Height=narrow?694:968;
        var status=new List<string>();
        Ink.DrawnText=(layer,message)=>{if(layer.Surface==liveBar)status.Add(message);};
        await layout();
        var laneLog=Path.Combine(App.Capture!,"lanes.jsonl");File.WriteAllText(laneLog,"");
        void AllLanes(){
            var q=quad!;var m=q.Inside;
            var dffs=new HashSet<int>();
            for(int lane=0;lane<32;lane++){
                int target=RegisterGate(10,lane);
                if(!StorageBit(q,VerifiedBit(q,target),out var bit,out var net))throw new InvalidDataException("Unverified register lane "+lane);
                var loop=bit.Loop;var ff=m.D.Chips[loop.Dff];var mux=m.D.Chips[loop.Mux];
                var low=m.Local(ff,true);var high=m.Local(ff);var selected=m.Local(mux,true);
                int expected=(21>>lane)&1;
                var down=SupplyRoute.Resolve(ff.M,low,net.Q);
                var up=SupplyRoute.Resolve(ff.M,high,net.Q);
                bool valid=bit.Word==10&&bit.Lane==lane&&dffs.Add(ff.Index)&&net.All.Distinct().Count()==28&&
                    selected[loop.SelPin]==1&&selected[loop.DataPin]==expected&&selected[loop.HoldPin]==0&&
                    selected[loop.OutPin]==expected&&low[net.D]==expected&&low[net.Front]==expected&&low[net.Rear]==0&&low[net.Q]==0&&
                    low[net.Reset]==1&&high[net.Reset]==1&&low[net.Clock]==0&&high[net.Clock]==1&&down.Includes(net.Output.N)&&
                    high[net.Rear]==expected&&high[net.Common]==1-expected&&high[net.Q]==expected&&up.Includes(expected!=0?net.Output.P:net.Output.N);
                check(valid,m.D.Key+" enabled R10["+lane+"] "+ff.Name+" value="+expected+" feedback and drive");
                string Wire(Placement chip,int pin)=>chip.PinNet(pin)>=0?m.D.Nets[chip.PinNet(pin)]:"";
                File.AppendAllText(laneLog,JsonSerializer.Serialize(new{chip=m.D.Key,version=m.D.Report.Gds,lane,gate=target,
                    ff=ff.Name,mux=mux.Name,master=ff.M.Name,firstDevice=ff.FirstDevice,gates=net.All.Length,expected,
                    n=ff.FirstDevice+net.Output.N,p=ff.FirstDevice+net.Output.P,ports=ff.M.Nodes,low,high,
                    driveBefore=down.Paths,driveAfter=up.Paths,sel=selected,pins=mux.M.Nodes,
                    feedback=Wire(ff,net.Q),hold=Wire(mux,loop.HoldPin),input=Wire(ff,net.D),output=Wire(mux,loop.OutPin)})+"\n");
            }
        }
        var pickLog=Path.Combine(App.Capture!,"switches.jsonl");File.WriteAllText(pickLog,"");
        async Task Tap(string key){
            await layout();
            var zone=scene.Zones.FirstOrDefault(z=>z.Key==key)??throw new InvalidDataException("Missing target "+key);
            var pt=new Point(zone.Area.X+zone.Area.Width*.5,zone.Area.Y+zone.Area.Height*.5);
            check(scene.Hit(pt)?.Key==key&&new Rect(scene.RenderSize).Contains(pt),"uncovered control "+key);
            if(!StudyClick(pt,false,zone))zone.Action();
            SettleTravel();
            await layout();
        }
        async Task Frame(string label){
            status.Clear();liveBar.InvalidateVisual();await save(label);var s=storage!;var m=quad!.Inside;var c=m.Chip!;var n=s.Net;
            check(m.Cell==s.Here&&s.Selected==m.Mos&&volume?.M==m&&volume.Register==s&&
                (s.Levels==m.Local(c,s.CompareOld))&&n.All.Distinct().Count()==28&&qMatch(),
                label+" real material, same selected device, 28 assigned MOS");
            check(status.Any(t=>t.Contains("T"+m.DeviceId,StringComparison.Ordinal)),label+" footer is current");
            bool qMatch()=>s.Mux[s.Bit.Loop.OutPin]==s.Levels[n.D]&&s.Routes[n.Q].Confirmed&&
                s.Routes[n.Q].Paths.Length==1&&s.Routes[n.Q].Paths[0].Length==1;
            var ids=n.All.Select(j=>{
                var t=n.Tech.Mos[j];var p=c.DeviceBox(j);
                return new{local=j,number=c.FirstDevice+j,type=t.Type,role=n.Role(j),page=n.Page(j),
                    G=t.Gate,D=t.Drain,S=t.Source,B=t.Bulk,conducting=s.On(j),box=new[]{p.Left,p.Bottom,p.Right,p.Top}};
            });
            var route=new[]{n.Front,n.Rear,n.Common,n.Q}.Select(k=>new{
                node=k,end=s.Routes[k].End.ToString(),paths=s.Routes[k].Paths
            });
            File.AppendAllText(pickLog,JsonSerializer.Serialize(new{label,design=m.D.Key,gds=m.D.Report.Gds,
                cell=c.Name,master=c.M.Name,mos=c.FirstDevice+s.Selected,trace=quad.Trace.ToString(),page=s.Page,
                cycle=C.Cycle,edge=F.High,retired=C.Retired,preview=s.CompareOld,s.HasEdge,notice=StorageMessage(s),
                reg=s.Bit.Word,bit=s.Bit.Lane,value=F.Gpr(s.Bit.Word),ports=n.Tech.Nodes,readings=s.Levels,prior=s.Last,
                markers=new{n.D,n.Clock,n.Reset,n.FrontBar,n.Front,n.PhaseL,n.PhaseH,n.Rear,n.Common,n.Q},
                mux=m.D.Chips[s.Bit.Loop.Mux].Name,muxPins=m.D.Chips[s.Bit.Loop.Mux].M.Nodes,select=s.Mux,devices=ids,route
            })+"\n");
        }
        InstallLoadLesson();await layout();
        for(int arch=0;arch<2;arch++){
            bool pipe=arch==1;int cycle=pipe?8:4;
            if(pipe){GoToLesson(0);await layout();OtherTiming();await layout();}
            var steps=Tour!.Steps(pipe);
            GoToLesson(Array.IndexOf(steps,LoadPoint.Loop));await layout();
            string prefix=pipe?"pipe":"cpu";
            check(C.Piped==pipe&&C.Cycle==cycle&&!F.High&&F.Gpr(10)==0&&C.Retired==3,"stopped at load "+prefix);
            long initial=F.Revision;
            var reader=quad;int active=lead;var layout0=space;
            await Tap("play-guide-storage");await Frame(prefix+"-01-input");
            var s=storage!;var n=s.Net;
            check(s.Page==0&&s.Value(n.Clock)==0&&s.Value(n.Reset)==1&&s.Value(n.D)==1&&s.Value(n.Front)==1&&
                s.Value(n.Rear)==0&&s.Value(n.Common)==1&&s.Value(n.Q)==0,"actual front and rear before edge");
            check(s.Mux[s.Bit.Loop.SelPin]==1&&s.Mux[s.Bit.Loop.DataPin]==1,"R10 mux new bit");
            await Tap("storage-page-1");await Frame(prefix+"-02-isolated");
            check(s.On(n.Transfer.N)==false&&s.On(n.Transfer.P)==false&&s.Route.End==SupplyEnd.Low&&s.Route.Paths.Single().Length==2,"held behind two open switches");
            await Tap("storage-page-2");await Frame(prefix+"-03-keeper");
            check(s.Routes[n.Rear].Includes(n.Keeper.N)&&s.Routes[n.Rear].Includes(n.KeeperEnable.N),"rear feedback pulls low");
            await Tap("storage-page-3");await Frame(prefix+"-04-pulldown");
            var chip=quad!.Inside.Chip!;var vol=volume!;
            check(s.Route.End==SupplyEnd.Low&&s.Route.Includes(n.Output.N)&&!s.Route.Includes(n.Output.P),
                "output has a verified path to ground");
            foreach(int id in new[]{n.Output.P,n.Output.N}){
                await Tap("storage-switch-"+id);check(quad.Inside.Mos==id,"diagram selected placed device");
                var at=StoragePoint(vol,chip,id);
                check(vol.Hit(at) is {} found&&found.Cell==s.Here&&found.Prism.Mos==id,"projected physical gate "+(chip.FirstDevice+id));
                int other=id==n.Output.N?n.Output.P:n.Output.N;
                VolumeTap(StoragePoint(vol,chip,other),false);await layout();
                check(s.Selected==other&&quad.Inside.Mos==other,"actual 3D picking selects opposite channel");
            }
            if(!narrow){
                foreach(int page in Enumerable.Range(0,4)){
                    await Tap("storage-page-"+page);
                    foreach(int k in n.Groups[page]){
                        await Tap("storage-choose-"+k);
                        var landing=StoragePoint(vol,chip,k);
                        var picked=vol.Hit(landing);
                        check(picked?.Cell==s.Here&&picked?.Prism.Mos==k&&s.Selected==k&&quad.Inside.DeviceId==chip.FirstDevice+k,
                            prefix+" physical hit "+(chip.FirstDevice+k));
                        VolumeTap(landing,false);await layout();
                        check(quad!.Inside.Mos==k&&s.Selected==k&&s.Page==page&&F.Revision==initial,"mirrored back "+k);
                    }
                }
                await Tap("storage-page-3");
            }
            var cam=vol.Camera;
            double originalYaw=cam.Yaw;
            double Row(int id)=>scene.Zones.First(z=>z.Key=="storage-switch-"+id).Area.Top;
            bool originalTop=Row(n.Output.N)<Row(n.Output.P);
            cam.Yaw=originalYaw+180;scene.InvalidateVisual();await layout();
            check(originalTop!=(Row(n.Output.N)<Row(n.Output.P))&&
                (Row(n.Output.N)<Row(n.Output.P))==NAbove(s,vol,chip,n.Output),"rotate half a turn and swap switch rows");
            await Tap("storage-switch-"+n.Output.N);
            check(quad.Inside.Mos==n.Output.N&&cam.Yaw==originalYaw+180,"rotated input target retains orientation");
            VolumeTap(StoragePoint(vol,chip,n.Output.P),false);await layout();
            check(s.Selected==n.Output.P&&quad.Inside.Mos==s.Selected,"reciprocal pick after camera rotation");
            await save(prefix+"-rotated");
            cam.Yaw=originalYaw;scene.InvalidateVisual();await layout();
            await Tap("storage-pins");await save(prefix+"-terminals");CloseSheet();await layout();
            var old=quad.Inside.DeviceId;
            await Tap("storage-trace-0");await Frame(prefix+"-05-dependency");
            await Tap("storage-trace-2");
            check(F.Revision==initial&&C.Cycle==cycle&&C.Retired==3&&old==quad.Inside.DeviceId,"no step from lenses, 3D picks, terminal details or mode changes");
            await Tap("storage-close");
            check(quad==reader&&F.Revision==initial&&lead==active&&space==layout0&&storage==null,"restored source workbench");
            GoToLesson(Array.IndexOf(steps,LoadPoint.Before));await layout();
            await Tap("play-guide-storage");await Tap("storage-page-3");
            s=storage!;n=s.Net;var card=s.Bit;
            await Tap("storage-edge");await Frame(prefix+"-06-pullup");
            check(F.High&&s.HasEdge&&C.Cycle==cycle+1&&C.Retired==4&&F.Gpr(10)==21&&s.Route.End==SupplyEnd.High&&
                s.Route.Includes(n.Output.P)&&!s.Route.Includes(n.Output.N)&&s.Changed(n.Q)&&s.Changed(n.Common),
                "single rising edge, R10=21 and P drives Q");
            long after=F.Revision;
            AllLanes();
            await Tap("storage-page-1");await Frame(prefix+"-07-joined");
            check(s.Route.End==SupplyEnd.High&&s.Route.Paths.Length==2&&s.Route.Includes(n.Transfer.N)&&
                s.Route.Includes(n.Transfer.P)&&s.Value(n.Rear)==1,"both parallel paths verified");
            await Tap("storage-pre");await Frame(prefix+"-08-recall");
            var hover=VolumeTip(StoragePoint(volume!,quad!.Inside.Chip!,s.Selected));
            check(hover!=null&&hover.Contains("沿前快照")&&hover.Contains("G=0")&&hover.Contains("截止"),"hover from exact earlier sample");
            check(s.CompareOld&&s.Value(n.Q)==0&&s.Value(n.Rear)==0&&F.Gpr(10)==21,"stored pre-edge lens is local");
            await Tap("storage-post");await Tap("storage-page-3");await Tap("storage-trace-1");await Frame(prefix+"-09-changes");
            await Tap("storage-next-bit");await Frame(prefix+"-10-held-bit1");
            check(s.Bit.Lane==1&&s.Bit.Loop.Dff!=card.Loop.Dff&&s.Value(n.Q)==0&&!s.Changed(n.Q)&&
                s.HasEdge&&quad!.Inside.Local(quad.Inside.D.Chips[s.Bit.Loop.Mux],true)[s.Bit.Loop.SelPin]==1,
                "bit 1: real distinct instance, enabled write, no change");
            await Tap("storage-prev-bit");
            check(s.Here==card.Loop.Dff&&after==F.Revision&&F.Gpr(10)==21&&C.Retired==4,"return to bit 0 with no additional clock");
            await Tap("storage-close");
            check(after==F.Revision&&F.High&&C.Retired==4,"return preserves newer user sample");
            GoToLesson(Array.IndexOf(steps,LoadPoint.After));await layout();
            await Tap("play-guide-storage");check(storage!.Page==3&&storage.HasEdge,"after guide entry");await Tap("storage-close");
            StartBitWalk(quad!,card,5);await layout();var trip=bitWalk;
            await Tap("play-guide-storage");await Tap("storage-close");
            check(bitWalk==trip&&trip?.Page==5&&after==F.Revision,"return to nested drill without extra sample");
            EndBitWalk();await layout();
            var test=chip.State(quad!.Inside.V);
            // Fabricated fault vectors are confined to this branch-classifier
            // unit test. They are not supplied to the live view or the logger.
            var x=test.ToArray();x[n.Common]=-1;
            check(SupplyRoute.Resolve(n.Tech,x,n.Q).End==SupplyEnd.Unknown,"unknown control is reported");
            x=test.ToArray();x[n.Q]=2;
            check(SupplyRoute.Resolve(n.Tech,x,n.Q).End==SupplyEnd.Conflict,"contended node");
            x=test.ToArray();x[n.PhaseL]=x[n.PhaseH]=1;x[n.FrontBar]=0;x[n.Common]=1;
            var clash=SupplyRoute.Resolve(n.Tech,x,n.Rear);
            check(clash.End==SupplyEnd.Conflict&&!clash.Confirmed&&clash.Reachable.Contains(n.Vdd)&&clash.Reachable.Contains(n.Vss),
                "contradictory clock phases reach both rails, no complete branch marked");
            x=test.ToArray();x[n.Q]=1-test[n.Q];
            check(SupplyRoute.Resolve(n.Tech,x,n.Q).End==SupplyEnd.Inconsistent,"rail/readback disagreement");
            check(SupplyRoute.Resolve(n.Tech,test,n.Q,0).End==SupplyEnd.Interrupted,"bounded search stops explicitly");
            int z=Array.IndexOf(test,-1);
            check(z>=0&&SupplyRoute.Resolve(n.Tech,test,z).End==SupplyEnd.Floating,"floating internal S/D island");
        }
        Ink.DrawnText=null;
        check(RecordRuntime(),"same process supplied digital samples and rendering");
    }
}
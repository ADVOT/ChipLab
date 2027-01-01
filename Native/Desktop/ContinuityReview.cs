using System.Diagnostics;
using System.Text.Json;
using System.Windows.Interop;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    static double[] CameraValues(DieCamera a)=>[a.X,a.Y,a.Z,a.Span,a.Yaw,a.Pitch,a.Gain];
    static double[] FramedRect(Rect r)=>[r.X,r.Y,r.Width,r.Height];
    object ContinuityState(string name,string phase){
        var q=quad!;var m=q.Inside;var s=storage;var a=volume?.Camera;
        object? gates=null;
        LoadWord? word=VisibleLoad();
        if(s!=null&&a!=null&&volume is {} v){
            var c=m.D.Chips[s.Here];var n=s.Net;
            s.Read(m,F.High);
            int[] nodes=[n.D,n.Front,n.Rear,n.Common,n.Q];
            int Number(int k)=>k<0?-1:c.FirstDevice+k;
            double[] Box(int k)=>k<0?[]:FramedRect(LensBox(v,c,k));
            int Which(Look? k)=>k==null?-1:m.D.Chips[k.Cell].FirstDevice+k.Device;
            string? Instance(Look? k)=>k==null?null:m.D.Chips[k.Cell].Name;
            double[] Spot(Look? k)=>k==null?[]:FramedRect(LensBox(v,m.D.Chips[k.Cell],k.Device));
            word=StorageWord(s,m);
            var pair=n.Output;
            gates=new{
                page=s.Page,bit=s.Bit.Lane,register=s.Bit.Word,selected=Number(s.Selected),old=Which(s.Previous),
                fromCell=Instance(s.Previous),toCell=Instance(s.Next),
                next=Which(s.Next),s.Echo,preview=s.Next!=null,hidden=s.Blind,prior=s.CompareOld,
                shared=s.Shared<0?null:n.Tech.Nodes[s.Shared],
                motion=s.Motion.ToString(),travel=s.Moving?.Route.Kind.ToString(),elapsed=s.Moving?.Elapsed,
                phase=StoragePhase(s),mode=q.Trace.ToString(),ff=c.Name,s.HasEdge,
                gate=Box(s.Selected),from=Spot(s.Previous),to=Spot(s.Next),visible=v.VisibleTop,tier=v.Tier,
                view=FramedRect(a.Field),top=v.World.Profile[6].Top,angle=a.Yaw,
                local=s.Levels,signals=nodes.Select(s.Value),labels=nodes.Select(k=>n.Tech.Nodes[k]),
                changes=nodes.Select(s.Changed),clk=s.Value(n.Clock),reset=s.Value(n.Reset),
                source=m.D.Chips[s.Bit.Loop.Mux].Name,select=s.Mux[s.Bit.Loop.SelPin],
                selectedBefore=m.Local(m.D.Chips[s.Bit.Loop.Mux],s.HasEdge)[s.Bit.Loop.SelPin],
                join=new[]{s.On(n.Transfer.N),s.On(n.Transfer.P)},hold=new[]{s.On(n.KeeperEnable.N),s.On(n.KeeperEnable.P)},
                output=new[]{s.On(pair.N),s.On(pair.P)},outputIds=new[]{Number(pair.N),Number(pair.P)},
                route=s.Routes[n.Q].Paths.Select(path=>path.Select(Number)),end=s.Routes[n.Q].End.ToString(),
                status=PlaceHint(s)
            };
        }
        var region=scene.TranslatePoint(default,content);
        return new{name,phase,qpc=Stopwatch.GetTimestamp(),gds=m.D.Report.Gds,design=m.D.Key,
            rev=F.Revision,cycle=C.Cycle,high=F.High,retired=C.Retired,stage=C.Scope,reg10=F.Gpr(10),steps=C.History.Count,
            op=AutoTarget?.Slot,receiver=m.Chip?.Name,device=m.DeviceId,net=m.Net<0?null:m.D.Nets[m.Net],
            sample=m.Net>=0?(int?)m.V[m.Net]:null,word,gates,camera=a==null?null:CameraValues(a),
            scene=new[]{region.X,region.Y,scene.ActualWidth,scene.ActualHeight},screen=new[]{content.ActualWidth,content.ActualHeight}};
    }
    void ContinuityClick(string key){
        var zone=scene.Zones.LastOrDefault(z=>z.Key==key)??throw new InvalidDataException("No target "+key);
        var pt=ChartCenter(zone.Area);
        if(scene.Hit(pt)?.Key!=key||!new Rect(scene.RenderSize).Contains(pt))
            throw new InvalidDataException("Covered target "+key+" by "+scene.Hit(pt)?.Key);
        if(!StudyClick(pt,false,zone))zone.Action();
    }
    async Task StartContinuity(Func<Task> layout){
        if(extendedProfile)SetProfile(false);
        Switch(Mode.Single);
        var demo=Asm.Demos[0];LoadProgram(Asm.Compile(demo.Source),demo.Title);
        ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,4);ReadAs(Audience.Learn);
        var q=quad!;ResumeAutoPick(q);SetTargetPreference(InterfaceView.Data,-1);
        Run(()=>C.Seek(3));FocusStage(3);await layout();
    }
    async Task ReviewContinuity(Action<bool,string> check,Func<string,Task> save,Func<Task> layout){
        bool small=App.TestArgs.Contains("narrow");
        stepCamera=true;
        FrameHost.Width=small?1080:1552;FrameHost.Height=small?694:968;
        string folder=App.Capture!,log=Path.Combine(folder,"samples.jsonl");
        File.WriteAllText(log,"");
        async Task Tap(string key){await layout();ContinuityClick(key);await layout();}
        async Task Snap(string name,bool picture=true){
            if(picture)await save(name);else await layout();
            var record=ContinuityState(name,"still");
            File.AppendAllText(log,JsonSerializer.Serialize(record)+"\n");
        }
        await layout();await StartContinuity(layout);
        await Snap("01-mem");
        var wb=quad!;var entry=VisibleLoad();long rev=F.Revision;
        check(entry is {Register:10,ReadCycle:4,Word:21,Token:4,Split:true,Lane:0,Bit:1,WriteCycle:0}&&
            AutoTarget?.Port==entry.Contact&&wb.Inside.Net==wb.Inside.D.Header.Ports[entry.Contact]&&
            wb.Inside.V[wb.Inside.Net]==1&&C.Retired==3,"accepted C4 input contact and data");
        await Tap("play-load-step");
        var journey=endpointFlight?.Journey??throw new InvalidDataException("No verified same-die camera handoff");
        MoveEndpoint(GateJourney.Preview+journey.Leg+20);await Snap("01-both");
        check(volume?.LoadSite is {} site&&volume.Camera.Field.Contains(
            volume.Camera.Project(site.Gate.X,site.Gate.Y,volume.World.Profile[6].Top))&&
            volume.Camera.Field.Contains(StoragePoint(volume,wb.Inside.Chip!,wb.Inside.Mos)),
            "both same-die contact coordinates visible, without a cross-die trace");
        MoveEndpoint(journey.Land);await Snap("02-wb");
        check(endpointFlight==null&&volume!.Camera.Field.Contains(StoragePoint(volume,wb.Inside.Chip!,wb.Inside.Mos)),
            "arrive at actual write gate");
        check(VisibleLoad()==(entry! with{WriteCycle=4})&&F.Revision==rev&&C.Scope==4&&F.Gpr(10)==0&&
            wb.Inside.DeviceId==205859&&SelectedBit(wb) is {Word:10,Lane:0},"same instruction and data, Q not written yet");
        var origin=volume!;var previous=CameraValues(origin.Camera);
        var select=(wb.Inside.Cell,wb.Inside.Mos,wb.Inside.Node,wb.Inside.Net);
        await Tap("play-load-step");await Snap("03-bit");
        check(storage is {Page:0} start&&StorageWord(start,quad!.Inside)==(entry! with{WriteCycle=4})&&F.Revision==rev,
            "ordinary WB opens verified R10[0] with matching selector and D");
        await Tap("storage-close");await Snap("04-return");
        check(quad==wb&&volume==origin&&previous.SequenceEqual(CameraValues(origin.Camera))&&
            select==(wb.Inside.Cell,wb.Inside.Mos,wb.Inside.Node,wb.Inside.Net)&&F.Revision==rev,"return to ordinary view, selection and camera");
        var x=C.Observe();
        check(!SameLoad(x.Wb,x.Issue with{Token=x.Issue.Token+1})&&!SameLoad(x.Wb,x.Issue with{Pc=0})&&
            !SameLoad(x.Wb,x.Issue with{Ir=x.Issue.Ir+1})&&!SameLoad(x.Wb,x.Issue with{Valid=false})&&
            !SameLoad(x.Wb,x.Issue with{InProgram=false}),"no pairing on PC, value or position alone");
        check(PendingRead(x with{Accepted=false},0)==null&&PendingRead(x with{Ready=false},0)==null&&
            PendingRead(x with{Memory=x.Memory with{Writing=true}},0)==null&&PendingRead(x with{Stopped=true},0)==null&&
            PendingRead(x with{Flow=x.Flow with{Exception=true}},0)==null&&PendingRead(x with{Flow=x.Flow with{BusHold=true}},0)==null,
            "invalid, waiting, conflicting or failed requests rejected");
        FocusStage(3);SetTargetPreference(InterfaceView.Address,-1);check(VisibleLoad()==null,"address is not data");
        SetTargetPreference(InterfaceView.Enable,-1);check(VisibleLoad()==null,"enable is not data");
        SetTargetPreference(InterfaceView.Data,1);check(VisibleLoad() is {Lane:1,Bit:0,Word:21},"explicit alternate data bit");
        Run(()=>C.Tick());FocusStage(4);check(VisibleLoad()==null,"ALU cannot inherit the load tag");
        Run(()=>C.Seek(2));FocusStage(3);check(VisibleLoad()==null,"store cannot inherit the load tag after rewind");
        InstallLoadLesson();await layout();
        foreach(bool pipe in new[]{false,true}){
            if(pipe){GoToLesson(0);await layout();OtherTiming();await layout();}
            string tag=pipe?"pipe":"cpu";
            var lesson=Tour!;var steps=lesson.Steps(pipe);
            GoToLesson(Array.IndexOf(steps,LoadPoint.Loop));await layout();
            var source=quad!;var original=volume;var pose=original==null?null:CameraValues(original.Camera);
            var held=(source.Inside.Cell,source.Inside.Mos,source.Inside.Net,source.Inside.Node);
            int tick=C.Cycle;long basis=F.Revision;
            await Tap("play-guide-storage");
            var s=storage!;var m=quad!.Inside;var c=m.Chip!;var n=s.Net;var v=volume!;var a=v.Camera;
            var baseCamera=CameraValues(a);
            var low=s.Levels.ToArray();var mux=s.Mux.ToArray();
            bool Frozen()=>F.Revision==basis&&C.Cycle==tick&&!F.High&&C.Retired==3&&F.Gpr(10)==0&&
                s.Levels.SequenceEqual(low)&&s.Mux.SequenceEqual(mux)&&s.Here==m.Cell&&s.Selected==m.Mos;
            async Task Shot(string name,bool picture=true)=>await Snap(tag+"-"+name,picture);
            await Shot("01-input");
            var provenance=StorageWord(s,m);
            check(Frozen()&&s.Selected==n.Admit.N&&provenance is {Register:10,Word:21,Lane:0,Bit:1}&&
                provenance.WriteCycle==tick&&(pipe?provenance.ReadCycle<tick:provenance.ReadCycle==tick),tag+" dynamic read and write pair");
            await Tap("storage-blind");check(s.Blind,"mask explanations");
            int count=0;
            foreach(int page in new[]{1,2,3,2,1,0,3}){
                int prior=s.Selected,priorPage=s.Page;count++;
                await Tap("storage-page-"+page);
                var move=s.Moving??throw new InvalidDataException("missing preview");
                int shared=Math.Abs(page-priorPage)!=1?-1:Math.Min(page,priorPage) switch{0=>n.Front,1=>n.Rear,_=>n.Common};
                check(Frozen()&&s.Page==priorPage&&s.Selected==prior&&s.Pending==s.ForPage(page)&&s.Shared==shared&&
                    a.Field.Contains(LensBox(v,c,prior))&&a.Field.Contains(LensBox(v,c,s.Pending))&&
                    move.Route.Kind==JourneyKind.Hold,tag+" preview "+count+" current and target visible");
                TravelTo(90);await Shot($"move-{count}-preview",count<=3||count==7);
                TravelTo(move.Route.Land+20);await Shot($"move-{count}-land",true);
                check(Frozen()&&s.Page==page&&s.Previous?.Device==prior&&s.Echo>.8&&s.Shared==shared&&
                    baseCamera.SequenceEqual(CameraValues(a)),tag+" stable panorama "+count);
                SettleTravel();await layout();
                check(Frozen()&&s.Echo==0&&s.Moving==null&&s.Pending==-1&&baseCamera.SequenceEqual(CameraValues(a)),
                    tag+" no movement or latch update after fade "+count);
            }
            await Shot("02-output");
            check(s.On(n.Transfer.N)==false&&s.On(n.Transfer.P)==false&&s.On(n.Output.N)==true&&s.On(n.Output.P)==false&&
                s.Routes[n.Rear].Includes(n.KeeperEnable.N)&&s.Routes[n.Q].Includes(n.Output.N),tag+" low-phase grounded Q");
            int pinned=s.Selected;
            await Tap("storage-edge");await Shot("03-edge");
            long sampled=F.Revision;
            bool High()=>sampled==F.Revision&&F.High&&C.Cycle==tick+1&&F.Gpr(10)==21&&C.Retired==4;
            check(High()&&s.HasEdge&&s.Previous==null&&s.Selected==pinned&&m.Mos==pinned&&
                new[]{n.Rear,n.Common,n.Q}.All(s.Changed)&&!s.Changed(n.D)&&!s.Changed(n.Front)&&
                s.On(n.Output.N)==false&&s.On(n.Output.P)==true&&s.Routes[n.Q].Includes(n.Output.P)&&
                baseCamera.SequenceEqual(CameraValues(a))&&StorageWord(s,m)==(provenance! with{Sampled=true}),
                tag+" exactly one rising edge, selected N stays, P drives");
            for(int r=0;r<3;r++){
                await Tap("storage-pre");
                if(r==0)await Shot("04-recall");
                check(High()&&s.CompareOld&&s.Levels.SequenceEqual(low)&&!s.HasLast&&
                    s.Selected==pinned&&baseCamera.SequenceEqual(CameraValues(a)),tag+" prior only "+r);
                await Tap("storage-post");
                if(r==0)await Shot("05-post");
                check(High()&&!s.CompareOld&&s.Value(n.Q)==1&&s.Changed(n.Q)&&
                    s.Selected==pinned&&baseCamera.SequenceEqual(CameraValues(a)),tag+" sampled only "+r);
            }
            await Tap("storage-page-1");SettleTravel();await Shot("06-joined");
            check(High()&&s.On(n.Transfer.N)==true&&s.On(n.Transfer.P)==true&&s.Value(n.Rear)==1,"parallel transfer channels connected");
            await Tap("storage-page-3");SettleTravel();await layout();
            await Tap("storage-next-bit");
            var lane=s.Moving??throw new InvalidDataException("missing transition between register bits");
            check(High()&&lane.Route.Kind==JourneyKind.Overview&&s.Next is {Lane:1}&&
                s.Bit.Lane==0&&s.Shared<0&&s.Here!=lane.Target.Cell,tag+" preview other FF without merging local nodes");
            TravelTo(GateJourney.Preview+lane.Route.Leg+60);await Shot("07-between");
            check(High()&&m.Chip==c&&s.Shared<0&&a.Field.Contains(LensBox(v,c,s.Selected))&&
                a.Field.Contains(LensBox(v,m.D.Chips[lane.Target.Cell],lane.Target.Device)),tag+" both register bits in frame");
            SettleTravel();await Shot("07-held");
            check(High()&&m.Chip!=c&&s.Bit.Lane==1&&s.Net.Tech==n.Tech&&s.Value(n.Q)==0&&!s.Changed(n.Q)&&
                StorageWord(s,m) is {Bit:0,Lane:1,Sampled:true},"different placed FF, enabled, Q held");
            await Tap("storage-prev-bit");SettleTravel();await layout();
            check(High()&&s.Bit.Lane==0&&m.Chip==c&&s.Value(n.Q)==1&&s.Shared<0,tag+" return to bit zero");
            await Tap("storage-close");
            check(High()&&source==quad&&volume==original&&(pose==null||pose.SequenceEqual(CameraValues(volume!.Camera)))&&
                held==(source.Inside.Cell,source.Inside.Mos,source.Inside.Net,source.Inside.Node),
                tag+" restored source object, pose and pick after advancing time");
            if(!pipe){
                GoToLesson(Array.IndexOf(steps,LoadPoint.Loop));await layout();await Tap("play-guide-storage");
                await ReviewTakeover(check,Tap,Snap,layout);
                await Tap("storage-close");
            }
        }
        check(C.Retired==4&&F.Gpr(10)==21,"end of continuous observation");
    }


    async Task ReviewTakeover(Action<bool,string> check,Func<string,Task> tap,Func<string,bool,Task> snap,Func<Task> layout){
        var s=storage!;var v=volume!;var a=v.Camera;var c=v.M.Chip!;
        long start=F.Revision;int origin=s.Selected;
        bool Unchanged()=>start==F.Revision&&C.Retired==3&&!F.High&&s.Here==v.M.Cell&&s.Selected==v.M.Mos;
        async Task Page(int k)=>await tap("storage-page-"+k);
        void Touch()=>scene.InvalidateVisual();
        await tap("storage-frame");
        VolumeDrag(new(13,6));await layout();
        a.Scroll(StoragePoint(v,c,origin),3,a.Z);Touch();await layout();
        var startPose=CameraValues(a);var attitude=(a.Yaw,a.Pitch,a.Gain);
        await snap("far-01-start",true);await Page(3);
        var route=s.Moving!.Route;
        check(Unchanged()&&route.Kind==JourneyKind.Overview&&route.Both.Span>a.Span,"off-screen target gets joint envelope");
        TravelTo(GateJourney.Preview+route.Leg*.6);await snap("far-02-away",true);
        TravelTo(GateJourney.Preview+route.Leg+40);await snap("far-03-both",true);
        check(Unchanged()&&s.Selected==origin&&s.Pending==s.Net.Output.N&&a.Field.Contains(LensBox(v,c,origin))&&
            a.Field.Contains(LensBox(v,c,s.Pending))&&attitude==(a.Yaw,a.Pitch,a.Gain),"both real windows before losing origin");
        TravelTo(route.Land-85);await snap("far-04-toward",true);
        SettleTravel();await snap("far-05-arrived",true);
        check(Unchanged()&&s.Selected==s.Net.Output.N&&a.Span==startPose[3]&&attitude==(a.Yaw,a.Pitch,a.Gain)&&
            a.Field.Contains(StoragePoint(v,c,s.Selected)),"far move restores orientation and scale");
        await Page(0);TravelTo(GateJourney.Preview+100);await layout();
        await Page(1);await Page(2);var chosen=s.ForPage(2);
        check(s.Pending==chosen&&s.Selected==s.Net.Output.N,"only latest pending, original pick remains until landing");
        SettleTravel();await snap("rapid-last",true);
        check(Unchanged()&&s.Selected==chosen&&s.Moving==null&&s.Previous?.Device==s.Net.Output.N,"only final page landed");
        await Page(0);TravelTo(GateJourney.Preview+85);await layout();
        VolumeDrag(new Vector(18,-12));var manual=CameraValues(a);TravelTo(6000);await layout();
        check(Unchanged()&&s.Pending<0&&s.Selected==chosen&&manual.SequenceEqual(CameraValues(a))&&
            a.Yaw!=attitude.Yaw,"manual drag takes over without late landing");
        await Page(3);var hold=s.Selected;
        VolumeScroll(a.Center,1);var scroll=CameraValues(a);TravelTo(6000);await layout();
        check(Unchanged()&&s.Pending<0&&s.Selected==hold&&scroll.SequenceEqual(CameraValues(a)),"wheel cancels pending destination");
        await tap("storage-frame");
        // Stage a normal pan, exactly as a user can do by shifting the lens
        // until the neighbouring transfer gate sits just beyond the margin.
        var to=GateJourney.Box(a,StorageStudy.PairBox(c,s.Net.Transfer),v.World.Profile[6].Top);
        double dx=a.Field.Left-to.Left-4;
        a.Shift(new(dx,0));Touch();await layout();
        double mag=a.Span;
        await Page(1);var pan=s.Moving!.Route;
        check(pan.Kind==JourneyKind.Pan&&pan.End.Span==mag,"near target pans without zoom");
        TravelTo(GateJourney.Preview+92);await snap("near-pan",true);SettleTravel();await layout();
        check(Unchanged()&&a.Span==mag&&s.Selected==s.Net.Transfer.N,"pan does not change sampled data");
        SetStorageMotion(StorageMotion.Fixed);await tap("storage-frame");
        a.Scroll(StoragePoint(v,c,s.Selected),4,a.Z);Touch();await layout();
        var locked=CameraValues(a);
        await Page(3);await snap("fixed",true);
        check(Unchanged()&&locked.SequenceEqual(CameraValues(a))&&s.Selected==s.Net.Output.N&&s.Moving==null&&s.Echo==1&&
            scene.Zones.Any(t=>t.Key=="storage-die"),"fixed close-up has offscreen target in inset");
        await tap("storage-map");check(scene.Zones.All(t=>t.Key!="storage-die"),"inset collapses");
        await tap("storage-map");
        await tap("storage-map-"+s.Net.Admit.N);await snap("inset",true);
        check(Unchanged()&&s.Selected==origin&&locked.SequenceEqual(CameraValues(a)),"real map gate pick while fixed");
        await tap("storage-die");await snap("die",true);
        check(Unchanged()&&s.Selected==origin&&v.Tier==0,"whole die keeps register selection");
        await tap("storage-group");await snap("panorama",true);
        check(Unchanged()&&s.Selected==origin&&v.Tier==2,"whole die to same selection");
        SetStorageMotion(StorageMotion.Static);await Page(3);await snap("static",true);
        check(Unchanged()&&s.Moving==null&&s.Echo>0&&s.Previous?.Device==origin,"reduced motion static double frame");
        SetStorageMotion(StorageMotion.Smooth);reduceMotion=true;
        await Page(0);check(s.Selected==origin&&s.Moving==null&&s.Echo==1,"global motion override");
        reduceMotion=false;await Page(2);
        var light=LightMode;var old=CameraValues(a);
        FlipTheme();await layout();check(Unchanged()&&LightMode!=light&&s.Pending==s.ForPage(2)&&old.SequenceEqual(CameraValues(a)),
            "theme switch does not select pending device early");FlipTheme();await layout();
        await tap("storage-edge");var revision=F.Revision;TravelTo(9999);await layout();
        check(s.Moving==null&&s.Selected==origin&&F.High&&C.Retired==4&&F.Gpr(10)==21&&F.Revision==revision,
            "clock action cancels pending move; one edge only");
        await Page(3);await tap("storage-pre");TravelTo(9999);await snap("pre-cancel",false);
        check(s.CompareOld&&s.Selected==origin&&s.Moving==null&&F.Revision==revision,"snapshot takes control");
        await Page(3);await tap("storage-next-bit");TravelTo(9999);await layout();
        check(s.Bit.Lane==1&&s.Page==0&&s.Moving==null&&F.Revision==revision,"changing lane cancels pending move");
        await Page(3);
    }
}

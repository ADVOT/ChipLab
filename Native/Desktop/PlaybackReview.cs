using System.Text.Json;
using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Drive the same shell, controls and placed logic as the desktop command.
    // The expected ID is a regression coordinate for the pinned CPU die only.
    async Task ReviewPlayback(Action<bool,string> check,Func<string,Task> save,Func<Task> layout,Action<Sketch,string> hit,Action<string> press){
        string log=Path.Combine(App.Capture!,"samples.jsonl");
        File.WriteAllText(log,"");
        FrameHost.WindowState=WindowState.Normal;FrameHost.Width=1552;FrameHost.Height=968;
        if(App.TestArgs.Contains("narrow")){FrameHost.Width=1080;FrameHost.Height=705;}
        bool light=App.TestArgs.Contains("light")||App.TestArgs.Contains("paper");
        if(light!=LightMode)FlipTheme();
        var seen=new HashSet<string>();
        Ink.DrawnText=(ink,s)=>{if(ink.Surface==scene)seen.Add(s);};
        async Task Frame(string label){
            seen.Clear();scene.InvalidateVisual();await save(label);
            var q=quad!;var m=q.Inside;var pins=Contacts(q.Outside).ToArray();
            var chip=m.Chip;var mos=m.Fet;var readings=chip==null?null:m.Local(chip);
            var walk=overlay?.Tag as MaskWalk;
            int[]? Gate(Landing end){
                if(walk==null||end.Cell<0||end.Mos<0)return null;
                var part=walk.Graph.Die.Chips[end.Cell];
                var at=part.Transform(part.M.Mos[end.Mos].Rect);
                return [at.Left,at.Bottom,at.Right,at.Top];
            }
            var screen=VisualTreeHelper.GetDpi(content);
            int[] GateBox(int k){
                var r=chip!.Transform(chip.M.Mos[k].Rect);
                return [r.Left,r.Bottom,r.Right,r.Top];
            }
            var levels=chip==null?null:m.Local(chip,true);
            File.AppendAllText(log,JsonSerializer.Serialize(new{
                dimensions=new{w=content.ActualWidth,h=content.ActualHeight,displayScale=screen.DpiScaleX,
                    rasterScale=App.TestArgs.Contains("narrow")?screen.DpiScaleX:1},
                view=volume is not {} v?null:new{v.Camera.X,v.Camera.Y,v.Camera.Z,v.Camera.Span,v.Camera.Pitch,v.Camera.Yaw,
                    v.Tier,v.Plain,v.Mask,v.HistoryPixels,v.HistoryVisible,wholeCycle,showLensTools,showIdentifiers,ShowPinList,ShowOverlays},
                devices=chip==null||mos==null?null:Enumerable.Range(0,chip.M.Mos.Length)
                    .Where(k=>k==m.Mos||volume?.Pair?.Includes(k)==true)
                    .Select(k=>{
                        var t=chip.M.Mos[k];
                        return new{number=chip.FirstDevice+k,type=t.P?"P":"N",box=GateBox(k),selected=k==m.Mos,
                            G=chip.M.Nodes[t.Gate],D=chip.M.Nodes[t.Drain],S=chip.M.Nodes[t.Source],B=chip.M.Nodes[t.Bulk],
                            before=HasReference(m)?t.Conducts(levels!):(bool?)null,after=t.Conducts(readings!)};
                    }).ToArray(),
                path=walk==null?null:new{
                    layout=walk.Graph.Die.Key,net=walk.Graph.Name,from=walk.Start.Title(walk.Graph.Die),to=walk.Finish.Title(walk.Graph.Die),
                    components=walk.Graph.ComponentCount,openCuts=walk.Graph.OpenCuts,step=walk.Cursor,
                    fromGate=Gate(walk.Start),toGate=Gate(walk.Finish),
                    pieces=walk.Path.Select(j=>walk.Graph.Tiles[j]).Select(v=>new{v.Layer,v.Via,box=new[]{v.Box.Left,v.Box.Bottom,v.Box.Right,v.Box.Top}}).ToArray()
                },
                label,mode=C.Mode.ToString(),clock=C.Cycle,retired=C.Retired,high=F.High,stage=C.Scope,profile=AudienceLabel,scope=ScopeName,trace=q.Trace.ToString(),layout=space.ToString(),lead,handoff=VisibleLoad(),
                site=SiteTag(q),role=PhysicalRole(q),design=m.D.Key,gds=m.D.Report.Gds,sample=Samples(m),focus=AutoTarget,
                cell=chip?.Name,net=m.Net>=0?m.D.Nets[m.Net]:null,device=m.DeviceId,gate=mos==null?null:chip!.M.Nodes[mos.Gate],state=mos==null?null:DeviceStatus(m,chip!,mos),
                previous=levels,readings,ports=chip?.M.Nodes,t0=F.Gpr(8),t2=F.Gpr(10),s0=F.Gpr(16),
                pads=q.Outside.Ring?.Pads.Length,signals=pins.Length,dependencies=pins.Count(c=>(m.S.Depend[c.Net]&DisplayMask)!=0),whole=pins.Count(c=>m.S.Depend[c.Net]!=0),
                switched=HasReference(m)?pins.Count(c=>m.V[c.Net]!=m.Old[c.Net]):-1,footprint=PlacementFocus(q)?.Members.Length,
                activity=m.S.ActivityCounts,armed=AutoTarget is {Unit:>=0} a?Flow.Captures[a.Unit]:0,
                facts=C.Isolated?(CycleFacts?)null:C.Observe(),steps=C.History.Count,labels=seen.Order().ToArray()
            })+"\n");
        }
        async Task Tap(string name){
            var z=scene.Zones.LastOrDefault(t=>t.Key==name)??throw new InvalidOperationException("not found "+name);
            var point=scene.Hit(ChartCenter(z.Area));
            check(point?.Key==name,"pointer hit "+name+" / "+point?.Key);
            z.Action();await layout();
        }
        try{
            if(App.TestArgs.Contains("reel")){await RecordPlayback(check,Frame,layout);return;}
            if(App.TestArgs.Contains("film")){await ReviewFilm(check,Frame,layout,Tap);return;}
            if(App.TestArgs.Contains("interfaces")){await ReviewInterfaces(check,Frame,layout,Tap,press);return;}
            if(App.TestArgs.Contains("lesson")){
                await ReviewLoadLesson(check,Frame,layout,Tap,press);return;
            }
            if(extendedProfile)SetProfile(false);
            Switch(Mode.Single);var demo=Asm.Demos[0];LoadProgram(Asm.Compile(demo.Source),demo.Title);
            ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,4);
            await layout();
            var q=quad!;var m=q.Inside;
            check(C.Linked&&C.Cycle==1&&m.D.Key=="cpu"&&HasVolume,"single-cycle linked CPU + physical view");
            QuadFit(4);await layout();check(volume!.Tier==0,"whole-chip image");
            var flowTime=F.Revision;
            for(int k=0;k<5;k++){
                FocusStage(k);await Frame($"01-c1-{k}");
                check(C.Cycle==1&&C.Retired==0&&!F.High&&F.Revision==flowTime&&DisplayFocus==k,
                    "C1 same low sample, no commit "+k+" count "+m.S.ActivityCounts[k]);
                if(k==3)check(m.Cell<0&&m.Net<0&&AutoTarget is {Role:TargetRole.Quiet}&&FocusWords(q).Contains("不访存"),"no MEM and no surrogate");
                if(k==4)check(AutoTarget is {Reg:8,Lane:5,Sampled:false}&&F.Gpr(8)==0,"addiu waits on bit 5");
            }
            SetTraceMode(q,TraceView.Toggle);await Frame("02-initial");
            check(!HasReference(m)&&Samples(m).Contains("无前一"),"no first-sample transition inferred");
            SetTraceMode(q,TraceView.Dependency);Run(()=>C.Seek(2));FocusStage(3);await Frame("03-store");
            check(C.Observe().Store&&C.Memory.Data==21&&C.Memory.Address==32&&AutoTarget is {Port:"wr_data[0]",Boundary:true}&&
                m.Net==m.D.Header.Ports["wr_data[0]"]&&m.Chip?.Name!="U000674","sw uses the real CPU write port at address 32");
            SetTargetPreference(InterfaceView.Address,-1);await Frame("04-address");
            check(AutoTarget?.Port=="mem_addr[2]"&&m.Net==m.D.Header.Ports["mem_addr[2]"],"actual address contact");
            SetTargetPreference(InterfaceView.Enable,-1);await Frame("05-enable");
            check(m.Net==m.D.Header.Ports["mem_write"]&&m.V[m.Net]==1,"store enable active");
            FocusStage(4);await Frame("06-store-no-wb");
            check(AutoTarget is {Role:TargetRole.Quiet}&&!C.Observe().RegisterWrite&&m.Cell<0,"sw has no GPR destination");
            Run(()=>C.Tick());FocusStage(3);await Frame("07-read-enable");
            check(AutoTarget?.Port=="mem_read"&&m.Net==m.D.Header.Ports["mem_read"]&&m.V[m.Net]==1,"read enable active");
            SetTargetPreference(InterfaceView.Data,-1);await Frame("08-load");
            check(C.Observe().Load&&C.Hit&&C.Memory.Address==32&&C.CurrentData==21&&AutoTarget?.Port=="rd_data[0]"&&
                m.Net==m.D.Header.Ports["rd_data[0]"]&&m.Chip?.Name!="U000674","lw hit uses mapped return bus");
            await Tap("play-operation");await Frame("09-read-facts");CloseSheet();
            FocusStage(4);SetSpace(SpaceMode.Lead,1);await Frame("10-contacts");
            int gate=RegisterGate(10,0);int other=RegisterGate(8,0);
            check(m.Chip?.Name=="U004787"&&m.DeviceId==205859&&m.D.Nets[m.Net]=="n1674"&&AutoTarget is {Role:TargetRole.Register,Reg:10,Lane:0}&&
                m.S.UnitOf[m.Cell]==gate&&(Flow.Captures[gate]&16)!=0&&(Flow.Captures[other]&16)==0&&F.Gpr(8)==32&&F.Gpr(10)==0&&C.WriteData==21,"qualified R10[0] U004787/n1674/T205859, t0 is read-only");
            var ports=Contacts(q.Outside).ToArray();
            int Active()=>ports.Count(t=>(m.S.Depend[t.Net]&DisplayMask)!=0);
            check(q.Outside.Ring?.Pads.Length==216&&ports.Length==205&&Active()==144&&ports.Count(t=>m.Old[t.Net]!=m.V[t.Net])==16&&PlacementFocus(q)?.Members.Length==6334,
                "216 pads, 205 signals, WB 144, 16 switched; GRF membership 6334");
            SwitchWindow();await Frame("11-whole");check(Active()==203&&DisplayMask==31,"203 whole-cycle signal pads");
            SwitchWindow();long mark=F.Revision;
            var order=OrderedContacts(m,ports,0);
            foreach(int g in new[]{1,2,3,0})await Tap("play-contacts-filter-"+g);
            await Tap("play-contacts-sort");
            check(OrderedContacts(m,ports,0).Take(16).All(t=>m.Old[t.Net]!=m.V[t.Net]),"paused change sort");
            play.Interval=TimeSpan.FromSeconds(40);play.Start();
            check(order.SequenceEqual(OrderedContacts(m,ports,0)),"playback restores stable group and lane order");Stop();
            await Tap("play-contacts-fold");await Frame("12-pads-hidden");await Tap("play-contacts-fold");
            await Tap("quad-1-membership");check(PlacementFocus(q)==null,"membership independent");await Tap("quad-1-membership");
            foreach(var trace in new[]{TraceView.Conducting,TraceView.Toggle,TraceView.Dependency}){
                SetTraceMode(q,trace);await layout();check(F.Revision==mark&&q.Outside.Trace==m.Trace&&m.Trace==trace,"switch without advancing "+trace);
            }
            SetSpace(SpaceMode.Lead,4);await layout();
            var phone=volume!;phone.Target(m.Cell,m.Mos);
            QuadFollow();stops.Add(BreakAddress(F.Pc));await Frame("13-target");
            var locked=(m.Cell,m.Mos,m.Net);
            (double,double,double,double,double) Camera()=>(phone.Camera.X,phone.Camera.Y,phone.Camera.Span,phone.Camera.Yaw,phone.Camera.Pitch);
            var pose=Camera();
            foreach(Audience audienceId in new[]{Audience.Learn,Audience.Watch,Audience.Debug}){
                ReadAs(audienceId);await Frame("14-"+audienceId);
                ToggleImmersion();await Frame("15-full-"+audienceId);
                await Tap("space-full-11");
                check(space==SpaceMode.Lead&&lead==4&&Camera()==pose&&C.Cycle==4&&C.Scope==4&&F.Revision==mark&&stops.Contains(BreakAddress(F.Pc))&&!following&&locked==(m.Cell,m.Mos,m.Net),
                    "restore pose, lock, program point, breakpoint and layout "+audienceId);
            }
            var mates=DirectPairs(m.D,m.Chip!,m.Mos);
            check(mates.Length==1&&m.Chip!.FirstDevice+mates[0].P==205873,"direct complementary rail pair determined by pins");
            PairSheet(q);await Frame("15-pair-details");press("同看两管");await Frame("15-pair");
            check(phone.Pair==mates[0]&&F.Revision==mark,"actual CMOS output stage framed without advancing");
            await Tap("play-pair-p");check(m.DeviceId==205873,"choose PMOS on current output");
            await Tap("play-pair-n");check(m.DeviceId==205859,"back to NMOS");
            SetTargetPreference(InterfaceView.Data,2);check(locked==(m.Cell,m.Mos,m.Net)&&!following,"manual lock wins");
            QuadFollow();check(AutoTarget is {Reg:10,Lane:2}&&m.S.UnitOf[m.Cell]==RegisterGate(10,2),"follow resumes on requested bit");
            SetTargetPreference(InterfaceView.Data,-1);QuadFollow();Run(()=>OneEdge());await Frame("16-edge");
            check(F.High&&F.Gpr(10)==21&&F.Gpr(8)==32&&locked==(m.Cell,m.Mos,m.Net)&&m.V[m.Net]==1&&m.Old[m.Net]==0,"same physical Q across rising edge");
            PairSheet(q);await Frame("16-pair-details");CloseSheet();
            var pair=mates.Single();var mosList=m.Chip!.M.Mos;var st=m.Local(m.Chip);var prev=m.Local(m.Chip,true);
            check(mosList[pair.N].Conducts(prev)&&!mosList[pair.P].Conducts(prev)&&!mosList[pair.N].Conducts(st)&&mosList[pair.P].Conducts(st),"gate 1→0, N on→off, P off→on");
            var changed=Enumerable.Range(0,32).Where(k=>{int net=FirstOutput(m.D.Chips[m.S.PickOf(RegisterGate(10,k))]);return m.V[net]!=m.Old[net];}).ToArray();
            check(changed.SequenceEqual(new[]{0,2,4}),"only Q[0,2,4] switched");
            QuadFollow();await Frame("17-receipt");
            check(AutoTarget is {Cycle:4,Reg:10,Sampled:true}&&StatusIdentity(q).Contains("C4"),"receipt distinct from next input");
            Run(()=>OneEdge());FocusStage(2);await Frame("18-addu");
            check(C.Cycle==5&&!F.High&&F.Gpr(10)==21&&C.WriteData==42,"C5 two reads of 21 produce 42");
            LoadProgram(Asm.Compile("addiu $t0, $zero, 32\naddiu $t0, $zero, 32\naddiu $zero, $zero, 9"),"同值与零寄存器");
            Run(()=>C.Seek(1));FocusStage(4);await Frame("19-same");
            check(AutoTarget is {Reg:8,Lane:5}&&FocusWords(q).Contains("同值")&&C.Observe().RegisterWrite,"same-value write is valid");
            Run(()=>C.Tick());FocusStage(4);await Frame("20-zero");
            check(m.Cell<0&&AutoTarget is {Role:TargetRole.Quiet}&&!C.Observe().RegisterWrite,"zero never shown as a physical write");
            if(App.TestArgs.Contains("narrow")){
                var home=(C,F.Revision,C.Cycle,C.Retired,program,stops.Count,m.Cell,m.Net);
                StartLoadLesson();await layout();
                check(hardwarePreview is {Tour:not null} w&&w.C!=C&&w.C.Cycle==3&&w.C.Memory.Data==21,"Ctrl+J opens an independent running model");
                hardwarePreview!.FrameHost.Close();await layout();
                check(hardwarePreview==null&&home==(C,F.Revision,C.Cycle,C.Retired,program,stops.Count,m.Cell,m.Net),"closing guide leaves caller and program intact");
            }
            check(RecordRuntime(),"runtime paths and native module match this process");
            check(true,"PLAYBACK COMPLETE");
        }finally{Ink.DrawnText=null;Stop();}
    }
}

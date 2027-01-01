using System.Text.Json;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Check the text that the native scene drew. The independent reference
    // is the GRF bus at that phase, not the tick fields used by the caption.
    async Task<string> CheckSampleHeading(Action<bool,string> check){
        var s=storage!;
        string? title=null;
        bool lane=false;
        void Watch(Ink ink,string text){
            if(ink.Surface!=scene)return;
            if(text.StartsWith("C")&&text.Contains(" ↑ ")&&text.Contains("已提交"))title=text;
            if(text==BitName(s.Bit))lane=true;
        }
        Ink.DrawnText+=Watch;
        try{
            scene.InvalidateVisual();
            await SettleTutor();
            for(int k=0;title==null&&k<30;k++)await Task.Delay(16);
        }finally{Ink.DrawnText-=Watch;}
        var bits=F.Cpu.Child("GRF-32").Bus("R"+s.Bit.Word.ToString("00"));
        uint value=Fabric.Read(bits,s.CompareOld?F.PreviousLevels:F.Values);
        int count=C.History.Count(item=>item.Committed);
        int cycle=C.Cycle;
        var tick=C.History.LastOrDefault();
        if(F.High){
            cycle--;
            if(s.CompareOld&&tick!.Committed)count--;
        }
        string status=F.High?tick!.RegisterWrite&&tick.WriteReg==s.Bit.Word?
            s.CompareOld?"待写 "+tick.WriteData:"已写入":"":
            C.Committing&&C.WriteReg==s.Bit.Word?"待写 "+C.WriteData:"";
        string expected=$"已提交 {count} 条    {Asm.R(s.Bit.Word)}={value}"+(status==""?"":"    "+status);
        string phase=s.CompareOld?"沿前快照":F.High?"沿后":"沿前";
        check(lane&&title!=null&&title.StartsWith($"C{cycle} ↑ {phase}    ")&&title.EndsWith(expected)&&
            s.Value(s.Net.Q)==(int)(value>>s.Bit.Lane&1),$"drawn {BitName(s.Bit)} C{cycle} {phase} {expected}");
        return title!;
    }

    async Task ReviewReceipts(string folder,Func<Task> layout,Func<Func<bool>,string,Task> wait){
        var checks=new List<string>();var states=new List<object>();
        bool piped=App.TestArgs.Contains("pipe");
        void Check(bool pass,string msg){
            if(!pass)FrameHost.Current.JourneyPicture(folder,"unexpected");
            ExpectJourney(pass,msg);checks.Add(msg);
        }
        await layout();await StartContinuity(layout);
        if(piped){Switch(Mode.Pipeline);ReadAs(Audience.Learn);SetSpace(SpaceMode.Lead,4);}
        else Run(()=>C.Seek(0));
        SetTargetPreference(InterfaceView.Data,-1);
        await layout();
        var origin=quad!;var a=volume!.Camera;var initial=CameraValues(a);
        stops.Add(0x3ff0);speed=4;playUnit=3;
        Check(Receipts()==null&&!scene.Zones.Any(p=>p.Key=="play-recent"),"empty history on reset");
        TogglePlay();
        await wait(()=>!play.IsEnabled,"ordinary playback");
        Check(C.End&&C.Retired==9&&F.Gpr(10)==21&&F.Gpr(17)==42&&quad==origin&&
            CameraValues(volume!.Camera).SequenceEqual(initial)&&storage==null&&recall==null,"normal play stays with the camera to end");
        var reg=C.History.Single(e=>e.RegisterWrite&&e.WriteReg==10);
        var id=Receipts()!;
        Check(id.Load?.Read is {Register:17,Word:42}&&id.Latest?.Tick.WriteReg==2&&ReadReceipt(reg,0)?.Read is
            {Token:4,Register:10,Pc:0x300c,Address:32,Word:21},"two dynamic loads and final non-load");
        ReadAs(Audience.Watch);await layout();
        Check(!scene.Zones.Any(p=>p.Key=="play-recent")&&initial.SequenceEqual(CameraValues(a)),"watch keeps its viewport and has no interruption");
        ReadAs(Audience.Learn);await layout();
        var frame=(C,program,C.Cycle,C.Retired,F.Revision,F.High,F.Pc,C.Scope,C.History.Count,quad,volume,
            origin.Inside.Cell,origin.Inside.Mos,origin.Inside.Net,origin.Inside.Node);
        var saved=C.History.ToArray();var pins=stops.ToArray();
        var stable=CameraValues(a);
        var levels=(byte[])F.Values.Clone();var savedPrior=(byte[])F.PreviousLevels.Clone();
        bool Unchanged()=>frame==(C,program,C.Cycle,C.Retired,F.Revision,F.High,F.Pc,C.Scope,C.History.Count,quad,volume,
            origin.Inside.Cell,origin.Inside.Mos,origin.Inside.Net,origin.Inside.Node)&&pins.SequenceEqual(stops)&&
            stable.SequenceEqual(CameraValues(a))&&saved.SequenceEqual(C.History)&&F.Values.SequenceEqual(levels)&&F.PreviousLevels.SequenceEqual(savedPrior);
        async Task<Shell> Ready(int cycle){
            await wait(()=>FrameHost.Current.recall?.Shown.Tick.Cycle==cycle&&FrameHost.Current.storage!=null||
                overlay!=null&&transientCancel==null&&overlay.IsVisible&&FrameHost.Current==this&&
                LiveWidgets<TextBlock>(overlay).Any(v=>v.Text.StartsWith("写回历史")),"review receipt "+cycle);
            var page=FrameHost.Current;
            Check(page!=this&&page.recall?.Shown.Tick.Cycle==cycle&&page.C!=C&&page.program==program&&
                Window.GetWindow(page)==FrameHost&&page.storage is {HasEdge:true}&&page.F.High&&
                page.quad!.Inside.D==origin.Inside.D&&page.quad.Inside.S!=origin.Inside.S&&Unchanged(),"isolated snapshot C"+cycle);
            return page;
        }
        async Task Snap(Shell w,string name){
            await w.SettleTutor();await Task.Delay(168);await w.SettleTutor();
            var s=w.storage;var m=w.quad!.Inside;
            var drive=s!=null?ReadOutput(m,s):null;
            var heading=s!=null&&w.overlay==null?await w.CheckSampleHeading(Check):null;
            states.Add(new{name,heading,source=C.Cycle,w.F.High,w.C.Cycle,w.C.Retired,hostPc=F.Pc,logged=w.recall?.Shown.Tick.Cycle,
                receipt=w.recall?.Shown.Read,live=w.receiptPath?.Text,selection=m.DeviceId,unit=m.Chip?.Name,design=m.D.Key,
                gds=m.D.Report.Gds,driver=drive?.Driver,reading=drive?.Reading(),bit=s?.Bit.Lane,old=s?.CompareOld,
                D=s?.Value(s.Net.D),Q=s?.Value(s.Net.Q),changed=s?.Changed(s.Net.Q),frozen=Unchanged()});
            w.JourneyPicture(folder,name);
        }
        await Snap(this,"01-played");
        ContinuityClick("play-recent");
        var latest=await Ready(id.Load!.Tick.Cycle);
        await Snap(latest,"02-most-recent");
        latest.PressWindowKey(Key.Left);await latest.CheckSampleHeading(Check);
        latest.PressWindowKey(Key.Right);await latest.CheckSampleHeading(Check);
        latest.PressJourney(latest.content,"history-other");
        var newest=await Ready(id.Latest!.Tick.Cycle);await Snap(newest,"03-newest-write");
        newest.PressWindowKey(Key.Left);await newest.CheckSampleHeading(Check);
        newest.PressWindowKey(Key.Right);await newest.CheckSampleHeading(Check);
        newest.PressJourney(newest.content,"history-list");await Snap(newest,"04-receipts");
        newest.PressJourney(newest.content,"history-cycle-"+reg.Cycle);
        var w=await Ready(reg.Cycle);
        var s=w.storage!;var m=w.quad!.Inside;
        Check(w.StorageWord(s,m)==ReadReceipt(reg,0)?.Read&&s.Bit.Lane==0&&s.Bit.Word==10&&
            ReadOutput(m,s) is {Gate:0,Q:1,POn:true,NOn:false}&&s.Changed(s.Net.Q)&&m.Mos==s.Net.Output.N&&
            (piped||m.DeviceId==205859&&ReadOutput(m,s)?.Driver==205873),"R10[0] selected N, P drives after rise");
        Check(!w.scene.Zones.Any(z=>z.Key=="storage-edge")&&w.receiptPath!.Text.Contains("rd_data[0]=1"),"historical readout with no clock button");
        var revision=w.F.Revision;
        async Task Cover(string name){
            var study=w.storage!;
            var rev=w.F.Revision;
            w.ContinuityClick("storage-blind");await w.SettleTutor();
            Check(study.Blind&&Unchanged()&&w.F.Revision==rev,"hidden explanation "+name);
            w.JourneyPicture(folder,name);
            w.ContinuityClick("storage-blind");await w.SettleTutor();
        }
        await Snap(w,"05-word-21");await Cover("trial-b");
        w.ContinuityClick("storage-pre");await Snap(w,"06-prior");
        Check(s.CompareOld&&s.Value(s.Net.D)==1&&s.Value(s.Net.Q)==0&&w.F.Revision==revision&&w.F.Gpr(10)==21&&Unchanged(),
            "D=1 Q=0 historical pre sample without undo");
        await Cover("trial-a");
        // Interrupt a real preview and an actual camera move. Use both the
        // canvas buttons and the window's routed key events in both directions.
        var switches=new List<object>();
        var microscope=w.volume!;
        foreach(bool moving in new[]{false,true})
        foreach(bool keyboard in new[]{false,true})
        foreach(bool prior in new[]{true,false}){
            string name=(moving?"move":"preview")+(keyboard?"-key":"-button")+(prior?"-pre":"-post");
            if(s.CompareOld==prior)w.PressWindowKey(prior?Key.Right:Key.Left);
            if(moving&&keyboard&&!prior){
                w.PressSurface(w.scene,"storage-next-bit");
                w.PressSurface(w.scene,"storage-next-bit");
                w.PressSurface(w.scene,"storage-prev-bit");
            }else w.PressSurface(w.scene,"storage-next-bit");
            await wait(()=>s.Moving==null||s.Moving.Presented&&(!moving||s.Moving.Elapsed>=GateJourney.Preview+60),name);
            var trip=s.Moving!;
            Check(trip!=null&&s.Next?.Lane==1&&s.Bit.Lane==0&&
                (moving?trip.Elapsed>GateJourney.Preview&&trip.Elapsed<trip.Route.Land&&
                    GatePose.Read(microscope.Camera)!=trip.Route.Start:trip.Elapsed<GateJourney.Preview),"pending "+name);
            double at=trip!.Elapsed;
            if(prior&&!keyboard)w.JourneyPicture(folder,name+"-during");
            if(keyboard)w.PressWindowKey(prior?Key.Left:Key.Right);
            else w.PressSurface(w.scene,prior?"storage-pre":"storage-post");
            Check(s.Moving==null&&s.IntendedLane==1&&s.Bit.Lane==1&&s.CompareOld==prior&&
                s.Here==trip.Target.Cell&&s.Here==m.Cell&&s.Selected==m.Mos,"immediate destination "+name);
            var heading=await w.CheckSampleHeading(Check);
            var output=ReadOutput(m,s);
            var read=w.StorageWord(s,m);
            int enable=m.Local(m.D.Chips[s.Bit.Loop.Mux],true)[s.Bit.Loop.SelPin];
            Check(s.HasEdge&&s.Value(s.Net.D)==0&&s.Value(s.Net.Q)==0&&enable==1&&!s.Changed(s.Net.Q)&&
                (prior||s.HasLast&&s.Last[s.Net.Q]==0)&&output is {Q:0,NOn:true,POn:false}&&output.Driver==m.DeviceId&&
                read is {Register:10,Lane:1,Bit:0,Word:21}&&w.receiptPath!.Text.Contains("rd_data[1]=0")&&
                w.receiptPath.Text.Contains("该沿写入 R10[1]=0")&&w.F.Revision==revision&&Unchanged()&&
                microscope.Camera.Field.Contains(StoragePoint(microscope,m.Chip!,s.Selected))&&
                w.scene.Zones.Any(z=>z.Key=="storage-choose-"+s.Selected&&z.Tip.Contains("T"+m.DeviceId)),
                "R10[1] diagram, die, receipt and clock "+name);
            switches.Add(new{name,at,land=trip.Route.Land,heading,enable,prior,device=m.DeviceId,unit=m.Chip!.Name,
                D=s.Value(s.Net.D),Q=s.Value(s.Net.Q),driver=output!.Driver,bit=s.Bit.Lane,source=w.receiptPath!.Text,
                changed=s.Changed(s.Net.Q),w.F.Revision,w.C.Cycle,w.C.Retired});
            if(!keyboard)w.JourneyPicture(folder,name);
            // No frame or timer tick between the minus click and the next sample.
            w.PressSurface(w.scene,"storage-prev-bit");w.PressWindowKey(prior?Key.Right:Key.Left);
            await w.SettleTutor();
            Check(s.Bit.Lane==0&&s.Moving==null&&s.Here==m.Cell&&s.CompareOld!=prior&&s.Value(s.Net.D)==1&&
                s.Value(s.Net.Q)==(prior?1:0)&&w.F.Revision==revision&&Unchanged(),"reverse to R10[0] "+name);
        }
        w.ContinuityClick("storage-post");w.ContinuityClick("storage-next-bit");
        await wait(()=>w.storage?.Bit.Lane==1&&w.storage?.Moving==null,"R10[1]");
        s=w.storage!;await Snap(w,"07-no-toggle");
        Check(w.StorageWord(s,m) is {Bit:0,Register:10,Lane:1,Word:21}&&w.receiptPath!.Text.Contains("rd_data[1]=0")&&
            s.HasLast&&s.Value(s.Net.Q)==0&&s.Last[s.Net.Q]==0&&!s.Changed(s.Net.Q)&&
            m.Local(m.D.Chips[s.Bit.Loop.Mux],true)[s.Bit.Loop.SelPin]==1&&w.F.Revision==revision&&Unchanged(),
            "R10[1] enabled, held at zero without Q toggle");
        Check(switches.Count==8&&ReadOutput(m,s)?.Driver==m.DeviceId&&s.Value(s.Net.D)==0,"same device after ordinary landing");
        await Cover("trial-c");
        w.ContinuityClick("storage-close");await layout();
        Check(FrameHost.Current==this&&w.released&&IsVisible&&Unchanged(),"base program, camera, commit, pins, selection and both electrical samples untouched");
        await Snap(this,"08-restored");
        Run(()=>C.Seek(reg.Cycle-1));await layout();
        Check(Receipts()?.Load==null&&C.History.All(t=>!ReferenceEquals(t,reg)),"rewind invalidates later receipts");
        Run(()=>C.EdgeStep());await layout();
        var newer=Receipts()?.Load;
        Check(newer?.Read is {Token:4,Word:21,Register:10}&&!ReferenceEquals(reg,newer.Tick)&&ReadReceipt(reg,0)==null,"re-execution rejects old receipt at matching PC and data");
        var demo=Asm.Demos[1];LoadProgram(Asm.Compile(demo.Source),demo.Title);await layout();
        Check(Receipts()==null&&scene.Zones.All(t=>t.Key!="play-recent"),"program change clears history");
        // A second write to the same register must not assume an old value of zero.
        LoadProgram(Asm.Compile("addiu $t2, $zero, -1\naddiu $t2, $zero, 21"),"两次写入同一寄存器");
        Run(()=>C.Seek(24));await layout();
        var rewrite=C.History.Last(e=>e.RegisterWrite);
        Check(C.Retired==2&&rewrite.PriorRegister==uint.MaxValue&&rewrite.SampledRegister==21,"nonzero overwritten register");
        ContinuityClick("play-recent");
        await wait(()=>FrameHost.Current.recall?.Shown.Tick==rewrite&&FrameHost.Current.storage!=null,"second write");
        var again=FrameHost.Current;
        again.PressWindowKey(Key.Left);string before=await again.CheckSampleHeading(Check);
        again.PressWindowKey(Key.Right);string after=await again.CheckSampleHeading(Check);
        again.PressWindowKey(Key.Escape);await layout();
        Check(again.released&&FrameHost.Current==this&&C.Retired==2&&F.Gpr(10)==21,"second write restored");
        File.WriteAllText(Path.Combine(folder,"receipts.json"),JsonSerializer.Serialize(new{checks,states,switches,before,after}));
    }
}

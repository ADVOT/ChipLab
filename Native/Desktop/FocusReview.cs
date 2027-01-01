using System.Diagnostics;
using System.Text.Json;
using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // Exercise the real WPF command bindings and Direct3D surface offscreen.
    async Task ReviewFocus(Action<bool,string> check,Func<string,Task> save,Func<Task> layout,Action<Sketch,string> click,Action<string> press){
        void Note(string s)=>File.AppendAllText(Path.Combine(App.Capture!,"interaction.txt"),s+"\n");
        async Task Hit(string key){click(scene,key);await layout();}
        async Task Paint(string id){scene.InvalidateVisual();await save(id);}
        SetProfile(false);Switch(Mode.Single);var demo=Asm.Demos[0];
        LoadProgram(Asm.Compile(demo.Source),demo.Title);C.Seek(0);C.JumpScope(0);
        ChangeView(Area.Cpu);OpenOriginal();await layout();
        long rev=F.Revision;var s=Atlas;var q=quad!;var group=F.Cpu.Sub("Controller");
        ChartHome(s);await layout();await Hit("map-part-"+group.Id);
        if(App.TestArgs.Contains("path-fit")){
            await ReviewPathFit(check,Paint,layout,Hit);return;
        }
        await Paint("01-manual");
        SetSpace(SpaceMode.Lead,2);await layout();
        foreach(var (tile,name) in new[]{("alu","ALU"),("pc","PC"),("im","IM"),("ctrl","Controller")}){
            await Hit("quad-unit-"+tile);
            var actual=ChartSelection(s.Here);
            bool fresh=actual==F.Cpu.Sub(name)&&s.Here.Block==F.Cpu;
            Note($"AT CLICK / {tile} at {C.Cycle}, L2 main {lead}, L3 {s.Here.Name} / {actual?.Name} / {s.Here.Place}, die {q.Inside.Chip?.Name} / {q.Inside.Chip?.M.Name} · {(fresh?"CURRENT":"STALE")}");
            check(fresh&&lead==2&&q.Inside.Cell==s.Here.Place&&q.Block==F.Cpu&&
                scene.Zones.All(z=>!z.Key.StartsWith("map-part-")),tile+" synchronized in passive thumbnail");
            await Paint("02-"+tile);
            var rect=scene.Zones.Single(z=>z.Key=="quad-unit-"+tile);
            check(scene.Hit(ChartCenter(rect.Area))?.Key==rect.Key,tile+" visible symbol and click target coincide");
        }
        await Hit("quad-unit-alu");await Hit("space-thumb-1");await Paint("02-footprint");
        var membership=PlacementFocus(q)!;
        var target=F.Cpu.Sub("ALU");
        check(membership.Owner==target&&membership.Members.Length>0&&membership.Members.Contains(q.Outside.Cell)&&
            membership.Members.All(j=>q.Outside.S.UnitOf[j]>=target.First&&q.Outside.S.UnitOf[j]<target.End),
            $"L1 footprint includes {membership.Members.Length} retained ALU placements at original coordinates");
        if(q.CarrierOn){await Hit("quad-1-cover");await Paint("02-bare");await Hit("quad-1-cover");}
        await Hit("space-thumb-2");await Hit("space-dock-1");await Paint("02-explain");
        check(scene.Zones.Any(x=>x.Key=="space-inspect-operand")&&s.Here.Mark==F.Cpu.Sub("ALU"),"ALU input sources on the same clock");
        await Hit("space-dock-3");await Paint("02-pinned");
        check(scene.Zones.Count(z=>z.Key.StartsWith("space-thumb-"))==3,"live pinned triple during explanation");
        await Hit("space-dock-3");await Hit("space-dock-2");await Paint("02-property");
        check(InspectorPath(q).Contains("ALU")&&InspectorPath(q).Contains(q.Inside.Chip!.Name),"full path exposes representative placement");
        await Hit("space-dock-4");check(q.Frames[3].Width==0,"collapsed dock releases main area");
        await Hit("space-unfold");
        await ReviewPicks(q,s,check,Paint,Hit,layout);
        check(rev==F.Revision&&C.History.Count==0&&C.Scope==0&&F.Gpr(8)==0&&C.Retired==0,"no edge or register change");
        await ReviewPmos(check,Paint,Hit,layout,Note);
        ChangeView(Area.Board);Demos();await layout();press("原图追踪");await Paint("03-write");
        await Hit("space-dock-1");await Paint("03-predict");
        int ff=LimitGate(quad!,-1);
        check(ff>=0&&ChartDestinationName(ff)=="$t0 [5]"&&MaskQ(ff)&&ChartIndex()!.Loop(ff)!=null,"WD5 prediction binds the verified DFF and hides preview");
        await Hit("space-inspect-yes");await Hit("space-inspect-step");await Paint("03-first");
        check(lastBit is {Before:0,Change:true}&&measuredQ==1&&F.Gpr(8)==32&&C.Cycle==2,"clocked first write changes Q to 1");
        await Hit("space-inspect-no");await Hit("space-inspect-step");await Paint("03-second");
        check(lastBit is {Before:1,Change:false}&&measuredQ==1&&F.Gpr(8)==32&&C.Cycle==3,"second write with same data keeps Q at 1");
        await Hit("space-dock-0");
        ChangeView(Area.Board);Switch(Mode.Pipeline);LoadProgram(Asm.Compile(demo.Source),demo.Title);
        C.Seek(5);C.JumpScope(1);ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,2);await Paint("04-stall");
        check(C.Stall&&C.Slots[2].Op=="lw","load-use before WB");
        click(stageStrip,"timeline");await Paint("04-clock");click(stageStrip,"timeline");await layout();
        ChangeView(Area.Board);Switch(Mode.Single);LoadProgram(Asm.Compile(demo.Source),demo.Title);
        C.Seek(0);C.JumpScope(0);ChangeView(Area.Cache);VolumeOpen();await layout();
        var v=volume!;var m=v.M;var a=v.Camera;
        long before=F.Revision;
        SetSpace(SpaceMode.Lead,2);await layout();
        var entry=C.Ways(0)[1];
        await Hit("quad-block-0-1");
        check(ChartSelection(Atlas.Here)==AtLevel(entry.Block.Owner,F.Cache)&&Atlas.Here.Place==m.Cell,"Cache block in correct group in thumbnail");
        await Hit("quad-rank-0-1");await Paint("05-rank");
        check(ChartSelection(Atlas.Here)==AtLevel(entry.RankBlock.Owner,F.Cache)&&m.Cell==Atlas.Here.Place&&q!=quad&&
           quad?.Choice?.Part==entry.RankBlock.Owner,"Cache replacement in chosen way");
        SetSpace(SpaceMode.Lead,4);await layout();
        int c=m.D.LocateDevice(136006);
        check(c>=0,"Cache physical T136006");
        int t=136006-m.D.Chips[c].FirstDevice;
        QuadChoose(c,t);v.Target(c,t);a.Span=4723.182891594007;await layout();
        var site=m.Chip!;var fet=m.Fet!;
        Note($"CACHE / {m.D.Report.Gds} / {site.Name} {site.M.Name} T{m.DeviceId} {fet.Type} G={m.Channel(site,fet.Gate)}   {PinData(site,fet,m.Local(site))}");
        check(site.Name=="U001629"&&site.M.Name=="buf_1"&&m.DeviceId==136006&&C.Cycle==1,"Cache reference identity at C1");
        Note($"POSE / {a.X},{a.Y},{a.Z} nm span {a.Span} yaw {a.Yaw} pitch {a.Pitch} gain {a.Gain} mask {v.Mask} top {v.VisibleTop} viewport {a.Field} dpi {VisualTreeHelper.GetDpi(scene).PixelsPerDip} / {v.Hardware}");
        await Paint("05-cache");
        const double priorHeight=560.6666666666666;
        double span=a.Span,px=priorHeight/span;
        a.Span=Math.Min(a.Field.Width,a.Field.Height)/px;await Paint("05-matched");
        check(Math.Abs(a.Px-px)<1e-10&&a.Gain==1&&C.Cycle==1&&m.DeviceId==136006,$"matched physical scale {a.Px:R} DIP/nm at C1; width 150 nm is {a.Px*150:F2} DIP");
        a.Span=span;await Hit("space-volume-more");await Paint("05-tools");await Hit("space-volume-more");await layout();
        var info=v.Trail!;
        Note("FEED "+info.Connection+" · "+string.Join(" → ",info.Levels.Select(DeviceEvidence.Layer))+" · adjacent T"+info.Peer);
        foreach(var p in info.Feed)Note($"  {p.Material} {p.Layer} / {p.Node} / {p.XY.Left} {p.XY.Bottom} {p.XY.Right} {p.XY.Top}");
        check(!fet.P&&m.Local(site)[fet.Gate]==1&&info.Peer==136005&&info.Levels.SequenceEqual(new[]{6,7,8})&&
           info.Feed.All(p=>p.Node==fet.Gate)&&info.Feed.All(p=>p.Layer<9),"T136006 internal LI1 gate has no fabricated M1");
        CheckMasks(v,check,Note);
        v.Ceiling=6;await Paint("05-poly");
        // Preload the same guard band as the original control. Otherwise the
        // larger new work area queries a smaller set of off-screen neighbours.
        var savedField=a.Field;var legacyField=new Rect(11,84,993.2617813333334,priorHeight);
        v.Ceiling=5;v.Draw(legacyField,MicroStage(v.M),1.5);
        v.Ceiling=6;v.Draw(legacyField,MicroStage(v.M),1.5);
        MeasureFocus(v,"cache");a.Field=savedField;
        Note($"BENCH / fixed 1008x568 DIP / x1.5 / {v.Count} prisms / layer {v.VisibleTop}");
        v.Ceiling=-1;await layout();
        var pose=(a.X,a.Y,a.Yaw,a.Pitch,a.Span);
        a.Yaw=-76;a.Pitch=61;a.Span=5320;
        var gate=site.DeviceBox(t);
        a.X=gate.X;a.Y=gate.Y;
        // Recreate the oblique view from the submitted photo in die coordinates.
        var at=a.At(a.Center+new Vector(265*a.Px*10,144*a.Px*10),v.World.Profile[6].Top);
        a.X=Math.Round(at.X);a.Y=Math.Round(at.Y);
        Note($"OBLIQUE / {a.X},{a.Y},{a.Z} nm span {a.Span} yaw {a.Yaw} pitch {a.Pitch} gain {a.Gain} gate {gate}");
        await Paint("05-oblique");
        (a.X,a.Y,a.Yaw,a.Pitch,a.Span)=pose;
        await Hit("space-volume-path");await Paint("05-wiring");
        await Hit("space-connection-7");await Paint("05-licon");check(v.VisibleTop==7&&v.Cutaway,"peel to actual licon");
        await Hit("space-connection-6");check(v.VisibleTop==6,"same device down to poly");
        await Hit("space-volume-gate");await Paint("06-pins");
        check(new[]{"D","S","G"}.All(key=>scene.Zones.Any(z=>z.Key=="space-junction-"+key)),"GDS-backed drain, source and gate callouts");
        v.Ceiling=10;await Paint("07-M1");
        v.Ceiling=6;await Hit("space-volume-cut");await Paint("08-section");
        check(v.Section==1&&v.Cut==gate.Y&&!v.Plan.IsEmpty&&scene.Zones.Any(z=>z.Key=="space-junction-B"),"section exposes body at gate");
        await ReviewTones(v,check,Paint,layout,Note);
        v.MoveCut(new Point(v.Plan.Left+2,v.Plan.Top+2));await layout();
        check(v.Cut>gate.Top&&m.DeviceId==136006,"cut plane moves in original coordinates");
        await Hit("space-volume-cut");
        check(v.View==Specimen.Device&&v.Section==0&&v.Ceiling==6&&v.PinLabels,"exit section restores prior manual ceiling");
        await Hit("space-volume-plain");await Paint("09-material");
        await Hit("space-volume-restore");
        check((a.X,a.Y,a.Yaw,a.Pitch,a.Span)==pose&&v.Ceiling==-1&&!v.Plain&&m.DeviceId==136006&&F.Revision==before&&C.Retired==0,"restore free camera, layer settings, sample and device");
        var loaded=RecordRuntime();
        check(loaded,"desktop host, managed assembly and loaded renderer from the same delivery directory");
    }
    async Task ReviewPathFit(Action<bool,string> check,Func<string,Task> save,Func<Task> layout,Func<string,Task> hit){
        Rect Symbol(string name)=>scene.Zones.Single(z=>z.Key=="quad-unit-"+name).Area;
        bool Has(string key)=>scene.Zones.Any(z=>z.Key==key);
        async Task CheckFrame(string name){
            var q=quad!;var v=q.PathFrame;var at=Symbol("rf");var pivot=ChartCenter(at);
            var state=(F.Revision,C.Scope,C.Cycle,C.Retired,q.Inside.Cell,q.Inside.DeviceId,q.Choice);
            var matrix=v.Transform;
            check(scene.Hit(pivot)?.Key=="quad-unit-rf"&&!Has("quad-2-fit")&&!Has("quad-2-turn")&&!Has("space-full-6"),
                name+" / GRF hit, no redundant camera buttons");
            scene.Wheel!(pivot,24);await layout();
            check(Symbol("rf")==at&&v.Transform==matrix,name+" / wheel over GRF keeps its size");
            var delta=new Vector(37,-19);scene.Pan!(pivot+delta,delta);QuadRotate(2,90);scene.Wheel!(pivot,-8);
            scene.InvalidateVisual();await layout();
            var bounds=Rect.Transform(v.Fit,v.Transform);var viewport=v.Area;viewport.Inflate(.01,.01);
            check(viewport.Contains(bounds)&&Symbol("rf")==at&&v.Transform==matrix&&Has("quad-unit-pc")&&Has("quad-unit-return")&&
                state==(F.Revision,C.Scope,C.Cycle,C.Retired,q.Inside.Cell,q.Inside.DeviceId,q.Choice),
                name+" / full path fits after drag, rotate and reverse scroll, same selection and sample");
        }
        SetSpace(SpaceMode.Lead,2);await layout();await hit("quad-unit-rf");
        var grf=F.Cpu.Sub("GRF-32");var s=Atlas;var rev=F.Revision;var cell=quad!.Inside.Cell;
        await CheckFrame("single");await save("01-grf");
        await hit("quad-2-original");
        check(lead==3&&s.Here.Mark==grf&&cell>=0&&s.Here.Place==cell,"03 opens on linked GRF");
        var pivot=s.Here.View.Transform.Transform(ChartCenter(BoundsOf(grf.Shape().Box)));
        for(int k=0;k<17&&s.Path.Count==1;k++){scene.Wheel!(pivot,1);await layout();}
        check(s.Here.Block==grf.Child&&s.Path.Count==2&&F.Revision==rev,"03 scroll enters GRF without a clock");
        await save("02-original");await hit("space-thumb-2");
        await hit("quad-2-regions");scene.Wheel!(ChartCenter(quad.Frames[2]),2);await layout();
        check(quad.Distribution&&quad.Architecture.Zoom>1&&Has("quad-2-fit")&&Has("quad-2-turn"),"placement keeps working camera controls");
        await hit("quad-2-regions");var wide=Symbol("rf");
        FrameHost.Width=1080;FrameHost.Height=702;await layout();
        await CheckFrame("compact");await save("03-compact");
        check(Symbol("rf").Width<wide.Width&&F.Revision==rev,"fit follows resized work area without resampling");
        SetSpace(SpaceMode.Grid,2);await layout();await CheckFrame("grid");
        PickPair(1,2);SetSpace(SpaceMode.Pair,2);await layout();await CheckFrame("pair");
        SetSpace(SpaceMode.Full,2);await layout();await CheckFrame("immersive");ToggleImmersion();
        ChangeView(Area.Board);Switch(Mode.Pipeline);var demo=Asm.Demos[0];LoadProgram(Asm.Compile(demo.Source),demo.Title);
        C.Seek(5);C.JumpScope(1);ChangeView(Area.Cpu);SetSpace(SpaceMode.Lead,2);await layout();
        await CheckFrame("pipeline");await save("04-pipeline");
        ChangeView(Area.Board);Switch(Mode.Single);ChangeView(Area.Cache);SetSpace(SpaceMode.Lead,2);await layout();
        scene.Wheel!(ChartCenter(quad!.Frames[2]),1);await layout();
        check(quad.Architecture.Zoom>1&&Has("quad-2-fit")&&!Has("quad-2-original"),"Cache table retains independent zoom");
        check(RecordRuntime(),"desktop host and renderer from same directory");
    }
    static bool RecordRuntime(){
        using var process=Process.GetCurrentProcess();
        var module=process.Modules.OfType<ProcessModule>().Single(x=>x.ModuleName.Equals("ChipLab.Volume.dll",StringComparison.OrdinalIgnoreCase));
        string exe=Environment.ProcessPath!,app=typeof(Shell).Assembly.Location,renderer=module.FileName;
        var location=Path.GetDirectoryName(exe)!;
        var loaded=new[]{exe,app,renderer,typeof(Placement).Assembly.Location,typeof(Fabric).Assembly.Location,typeof(ChipLab.Course.Workbook).Assembly.Location};
        var files=loaded.Distinct().Select(path=>{
            using var bytes=File.OpenRead(path);
            return new{path,sha256=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant()};
        }).ToArray();
        var inventory=new{files,process=Environment.ProcessId,clr=Environment.Version.ToString(),platform=System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString()};
        File.WriteAllText(Path.Combine(App.Capture!,"runtime.json"),JsonSerializer.Serialize(inventory,new JsonSerializerOptions{WriteIndented=true}));
        return files.All(f=>string.Equals(Path.GetDirectoryName(f.path),location,StringComparison.OrdinalIgnoreCase));
    }
    async Task ReviewPicks(QuadSet q,AtlasState s,Action<bool,string> check,Func<string,Task> save,Func<string,Task> tap,Func<Task> layout){
        var alu=F.Cpu.Sub("ALU");var grf=F.Cpu.Sub("GRF-32");
        foreach(var (key,p,port) in new[]{("rhs",alu,alu.Port(2)),("address",F.Cpu.Sub("DM"),F.Cpu.Sub("DM").Port("Addr")),("store",F.Cpu.Sub("DM"),F.Cpu.Sub("DM").Port("WD"))}){
            await tap("quad-unit-"+key);
            check(q.Choice?.Key==key&&s.Here.Mark==p&&s.Here.Bus!=null&&SameBus(s.Here.Bus,port)&&!following,key+" uniquely selected with actual port bus");
        }
        await save("02-store");
        await tap("space-thumb-3");await tap("map-part-"+grf.Id);
        check(s.Here.Mark==grf&&s.Here.Place==q.Inside.Cell,"manual GRF");
        int wd=Array.FindIndex(grf.Symbol.Ports,t=>t.Pin=="WD");
        ChartPoint(s,grf,grf.Pins[wd],wd,false);await layout();await tap("map-lane-5");
        var lane=s.Here.Bus![0];int old=s.Here.Place;
        await tap("space-thumb-2");Sync();await layout();
        check(s.Here.Lane==5&&s.Here.Bus is [var wire]&&wire==lane&&q.Inside.Cell==old&&q.Choice==null,"manual WD bit 5 preserved across synchronization");
        int driversGate=UnitFor(q.Inside,old);
        check(ActivePath(q,"writeback",grf,grf.Port("WD"),driversGate)&&!ActivePath(q,"rf",grf,grf.Port("RD1"),driversGate)&&
            !ActivePath(q,"link",grf,grf.Port("WD"),driversGate),"WD[5] projects to one data bus, not the source driver");
        await save("02-wd5");
        QuadFollow();await layout();
        check(following&&s.Here.Lane<0&&s.Here.Place==q.Inside.Cell,"follow clears pinned bit");
        await tap("quad-unit-alu");await tap("space-thumb-3");ChartExpand(s,alu);await layout();
        var nested=s.Here;var view=nested.View;view.Wheel(ChartCenter(view.Area),2);var camera=(view.Zoom,view.Pan);
        await tap("space-thumb-2");await tap("quad-unit-alu");await layout();
        check(s.Here==nested&&s.Here.Mark==F.Cpu.Child("ALU").Parts.Single(x=>x.Name=="Adder")&&(view.Zoom,view.Pan)==camera,"project ALU gate into expanded child without moving camera");
        await tap("quad-unit-pc");await save("02-away");
        check(s.Here==nested&&s.Elsewhere==F.Cpu.Sub("PC")&&s.Here.Mark==null&&(view.Zoom,view.Pan)==camera,"off-sheet indication, no old frame or forced recenter");
        await tap("space-thumb-3");await tap("map-locate");
        check(s.Here.Mark==F.Cpu.Sub("PC")&&s.Elsewhere==null,"explicit locate");
        ChartHome(s);await layout();await tap("map-part-"+grf.Id);
        var picked=q.Inside.Cell;
        foreach(var next in new[]{SpaceMode.Grid,SpaceMode.Pair,SpaceMode.Full,SpaceMode.Stack,SpaceMode.Lead}){
            SetSpace(next,3);await layout();
            check(q.Inside.Cell==picked&&s.Here.Mark==grf&&q.Choice==null,"retain manual selection "+next);
        }
        int cap=q.Main.D.Chips.First(c=>c.M.Name=="decap_12").Index;
        QuadChoose(cap,0);await layout();
        check(ChartSelection(s.Here)==null&&s.NoSymbol&&s.Here.Place==cap&&s.Note.Contains("无独立"),"physical-only decap clears prior box");
    }
    static void CheckMasks(VolumeScene v,Action<bool,string> check,Action<string> log){
        var d=v.M.D;int total=0,metal=0,local=0,noContact=0;
        foreach(var c in d.Chips.DistinctBy(c=>(c.MasterId,c.Flip))){
            for(int i=0;i<c.M.Mos.Length;i++){
                var route=new DeviceEvidence(v.World,c,i);
                if(route.Gate!=c.DeviceBox(i)||route.Chain[0].Mos!=i||!route.Chain.All(z=>z.Node==route.Fet.Gate)||
                    route.Chain.Zip(route.Chain.Skip(1)).Any(pair=>!DeviceEvidence.Joined(pair.First,pair.Second))||
                    route.Contacts.Any(z=>z.Layer!=7||!new[]{route.Fet.Gate,route.Fet.Source,route.Fet.Drain}.Contains(z.Node)))
                    throw new InvalidDataException("disconnected local contact "+c.Name+"/"+i);
                total++;if(route.Last==10)metal++;else if(route.HasContact)local++;else noContact++;
            }
        }
        check(total>0&&metal>0&&local>0,$"{d.Key} master × orientation gate-path samples {total} / M1 {metal}, local {local}, no direct contact {noContact}");
    }
    async Task ReviewPmos(Action<bool,string> check,Func<string,Task> save,Func<string,Task> tap,Func<Task> layout,Action<string> log){
        SetSpace(SpaceMode.Lead,2);await layout();await tap("quad-unit-alu");var q=quad!;var m=q.Inside;
        var c=m.Chip!;await tap("space-thumb-4");var v=volume!;
        CheckMasks(v,check,log);
        var candidates=Enumerable.Repeat(c,1).Concat(m.D.Chips.Where(x=>m.S.UnitOf[x.Index]>=F.Cpu.Sub("ALU").First&&m.S.UnitOf[x.Index]<F.Cpu.Sub("ALU").End));
        var choice=candidates.SelectMany(site=>Enumerable.Range(0,site.M.Mos.Length)
            .Where(i=>site.M.Mos[i].P&&site.PinNet(site.M.Mos[i].Gate)>=2)
            .Select(i=>(site,i,evidence:new DeviceEvidence(v.World,site,i))))
            .First(x=>x.evidence.Last==10&&x.evidence.Levels.SequenceEqual(new[]{6,7,8,9,10})&&x.site.M.Mos[x.i].Conducts(m.Local(x.site)));
        c=choice.site;int k=choice.i;
        log($"ALU route checked / {choice.evidence.GateName} / {m.D.Nets[choice.evidence.GateNet]} / global route IDs {string.Join(",",choice.evidence.Routing)}");
        QuadChoose(c.Index,k);v.Target(c.Index,k,true);await layout();
        int id=m.DeviceId;var g=c.DeviceBox(k);var a=v.Camera;var t=c.M.Mos[k];
        log($"PMOS / {m.D.Report.Gds} / {c.Name} {c.M.Name} T{id}   {PinData(c,t,m.Local(c))}   {g}");
        await tap("space-volume-path");await save("10-cpu-path");
        check(t.P&&v.Trail!.Levels.SequenceEqual(new[]{6,7,8,9,10})&&v.VisibleTop==10&&Atlas.Here.Mark==F.Cpu.Sub("ALU"),"PMOS from actual M1 to gate of selected ALU");
        await tap("space-volume-gate");
        var origin=(a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Span);v.Ceiling=6;v.Mask&=~(1u<<18);
        await tap("space-volume-cut");await save("11-cpu-section");
        check(v.Section==1&&v.Cut==g.Y&&m.DeviceId==id&&v.View==Specimen.Cross,"PMOS body section");
        await tap("space-volume-cut");
        check((a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Span)==origin&&v.Ceiling==6&&!Films.Show(v.Mask,18),"reversible oblique pose and manual layer mask");
        v.ToggleRuler();
        foreach(var (yaw,pitch) in new[]{(0,0),(47,32),(137,50)}){
            a.Yaw=yaw;a.Pitch=pitch;scene.InvalidateVisual();await layout();
            var pt=a.Project(g.X,g.Y,v.World.Profile[6].Top);var hit=v.Hit(pt)!.Value;
            check(hit.Cell==c.Index&&hit.Prism.Mos==k&&hit.Prism.Node==t.Gate&&
                (a.At(pt,v.World.Profile[6].Top)-new Point(g.X,g.Y)).Length<.001,$"rotation {yaw}/{pitch} physical ID T{id}");
            if(yaw==0){
                foreach(double f in new[]{.18,.82}){
                    var p=a.Project(g.Left+g.Width*f,g.Bottom+g.Height*.3,hit.Prism.Top);
                    v.Mark(p,v.Hit(p)!.Value,true);
                }
            }
        }
        a.Gain=2.5;await save("12-cpu-ruler");
        check(v.MarkA!.Value.XY(v.MarkB!.Value)==g.Width&&v.MarkA.Value.Z==v.World.Profile[6].Top,$"measured {g.Width} nm independent of Z gain");
        v.ToggleRuler();a.Gain=1;v.Chase=false;var remembered=(a.X,a.Y,a.Span,a.Yaw,a.Pitch,a.Gain);
        var at=a.Project(g.X,g.Y,v.World.Profile[6].Top);scene.InvalidateVisual();await layout();
        VolumeTap(at,false);await layout();VolumeTap(at,false);await layout();
        check(remembered==(a.X,a.Y,a.Span,a.Yaw,a.Pitch,a.Gain)&&m.DeviceId==id&&q.Main.DeviceId==id&&q.Outside.DeviceId==id&&C.Retired==0,"repeat pick does not jump in 3D");
        ChartBind(Atlas,c.Index,k);await layout();
        var settings=(a.Span,a.Yaw,a.Pitch,a.Gain,v.Ceiling,v.Mask,v.View);
        check(remembered==(a.X,a.Y,a.Span,a.Yaw,a.Pitch,a.Gain)&&v.Ceiling==6&&v.View==Specimen.Device,"same MOS via Logisim keeps manual lens and layer limit");
        await tap("space-thumb-2");await tap("quad-unit-pc");await tap("space-thumb-4");
        check(m.DeviceId!=id&&remembered==(a.X,a.Y,a.Span,a.Yaw,a.Pitch,a.Gain)&&scene.Zones.Any(z=>z.Key=="space-volume-locate"),"manual off-device camera remains stationary, location offered");
        await save("12-away");await tap("space-volume-locate");await save("12-recenter");
        var pc=m.Chip!.DeviceBox(m.Mos);
        check(a.X==pc.X&&a.Y==pc.Y&&settings==(a.Span,a.Yaw,a.Pitch,a.Gain,v.Ceiling,v.Mask,v.View)&&C.Retired==0,"explicit MOS locate keeps angle, zoom, mask and cycle");
    }
    async Task ReviewTones(VolumeScene v,Action<bool,string> check,Func<string,Task> save,Func<Task> layout,Action<string> note){
        var a=v.Camera;var m=v.M;
        var s=Atlas;var current=s.Here;var mark=current.Mark;var lens=current.View;
        var record=(m.Cell,m.DeviceId,a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Span,a.Gain,v.Section,v.Cut,v.Mask,v.Ceiling,lens.Zoom,lens.Pan,F.Revision);
        bool initial=LightMode;stops.Add(0x3004);
        foreach(bool mode in new[]{!initial,initial}){
            FlipTheme(mode);await save(mode?"08-paper":"08-graphite");
            check(SavedLight()==mode&&mode==LightMode&&!play.IsEnabled&&stops.Contains(0x3004)&&record==
                (m.Cell,m.DeviceId,a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Span,a.Gain,v.Section,v.Cut,v.Mask,v.Ceiling,lens.Zoom,lens.Pan,F.Revision)
                &&s.Here==current&&mark==s.Here.Mark,"theme "+(mode?"paper":"graphite")+" retains selection, section, stage, break and cameras");
        }
        play.Interval=TimeSpan.FromSeconds(40);play.Start();Settings();await save("08-settings");
        FlipTheme();FlipTheme();CloseSheet();check(play.IsEnabled&&stops.Contains(0x3004)&&F.Revision==record.Revision,"settings and theme preserve running playback");
        Stop();stops.Remove(0x3004);
        var w=FrameHost.Width;var h=FrameHost.Height;FrameHost.Width=1080;FrameHost.Height=702;await layout();
        check(v.Section==1&&m.DeviceId==136006&&stops.Count==0,"compact viewport retains section and current transistor");
        scene.FocusTarget("space-volume-cut");await save("08-small");
        check(scene.KeyboardTarget=="space-volume-cut"&&v.Section==1,"keyboard target present in compact layout");
        var dpi=VisualTreeHelper.GetDpi(scene);double d=dpi.PixelsPerDip;
        var picture=new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth*d),(int)Math.Ceiling(content.ActualHeight*d),96*d,96*d,PixelFormats.Pbgra32);
        picture.Render(content);var file=new PngBitmapEncoder();file.Frames.Add(BitmapFrame.Create(picture));
        using(var stream=File.Create(Path.Combine(App.Capture!,"08-scaled.png")))file.Save(stream);
        note($"SCALED / {content.ActualWidth:F2}x{content.ActualHeight:F2} DIP × {d} = {picture.PixelWidth}x{picture.PixelHeight}; section {v.Section} / selected {m.DeviceId}");
        scene.FocusTarget("");
        SelectStudy(v,Specimen.Cross);await layout();
        var g=m.Chip!.DeviceBox(m.Mos);var at=a.Project(g.X,g.Y,v.World.Profile[6].Top);
        var pick=v.Hit(at);
        check(pick?.Cell==m.Cell&&pick.Value.Prism.Mos==m.Mos&&scene.Hit(at)==null&&d>0,$"small viewport {d*100:0}% DPI gate is unobstructed and picks the same device");
        VolumeTap(at,false);await save("08-small-pick");
        check(m.DeviceId==136006&&C.Cycle==1,"small viewport direct tap preserves identity");
        SelectStudy(v,Specimen.Cross);await layout();FrameHost.Width=w;FrameHost.Height=h;await layout();
    }
    void MeasureFocus(VolumeScene v,string name){
        var a=v.Camera;var start=(a.Yaw,a.Pitch,a.Field);
        const double dpi=1.5;var field=new Rect(0,0,1008,568);
        int stage=MicroStage(v.M);
        int[] dragSize=[],stillSize=[];
        List<double> drag=[],still=[];
        double[] angles=[0,2,4,6,8,10,12,10,8,6,4,2];
        for(int pass=0;pass<5;pass++){
            v.Motion(true);
            foreach(double angle in angles){
                a.Yaw=start.Yaw+angle;a.Pitch=start.Pitch+angle*.35;
                var motion=v.Draw(field,stage,dpi);
                if(pass==0)dragSize=[motion.PixelWidth,motion.PixelHeight];
                if(pass>0)drag.Add(v.FrameMs);
            }
            v.Motion(false);
            for(int n=0;n<3;n++){
                a.Yaw=start.Yaw+n*2;a.Pitch=start.Pitch;
                var refined=v.Draw(field,stage,dpi);
                if(pass==0)stillSize=[refined.PixelWidth,refined.PixelHeight];
                if(pass>0)still.Add(v.FrameMs);
            }
        }
        (a.Yaw,a.Pitch,a.Field)=start;
        var stats=new {adapter=v.Hardware,viewport=new[]{1008,568},dpi,span=a.Span,yaw=a.Yaw,pitch=a.Pitch,gain=a.Gain,device=v.M.DeviceId,die=v.M.D.Report.Gds,film=v.VisibleTop,prisms=v.Count,dragSize,stillSize,drag,still};
        File.WriteAllText(Path.Combine(App.Capture!,name+"-timings.json"),JsonSerializer.Serialize(stats));
    }
}

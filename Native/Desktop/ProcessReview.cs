using ChipLab.Silicon;
using System.Text.Json;
using System.Security.Cryptography;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    sealed partial class VolumeScene
    {
        public VolumeHit[] Geometry()=>hits.AsSpan(0,used).ToArray();
        public (int width,int height,string ids) PickGrid(){
            var ids=gpu.InspectIds(width,height);
            if(!ids.Any(x=>x>0)||ids.Any(x=>x<0||x>used))throw new InvalidDataException("三维拾取与实体索引不符");
            var digest=SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(ids.AsSpan()));
            return (width,height,Convert.ToHexStringLower(digest));
        }
    }
    async Task ReviewProcess(Action<bool,string> check,Func<string,Task> save,Func<Task> layout){
        stepCamera=true;
        bool small=App.TestArgs.Contains("narrow");
        FrameHost.Width=small?1080:1552;FrameHost.Height=small?694:968;
        var dir=App.Capture!;var log=Path.Combine(dir,"optics.jsonl");File.WriteAllText(log,"");
        async Task Tap(string key){
            await layout();
            var z=scene.Zones.FirstOrDefault(k=>k.Key==key)??throw new InvalidDataException("No control "+key);
            var center=new Point(z.Area.X+z.Area.Width/2,z.Area.Y+z.Area.Height/2);
            check(scene.Hit(center)?.Key==key&&new Rect(scene.RenderSize).Contains(center),"reachable "+key);
            if(!StudyClick(center,false,z))z.Action();
            SettleTravel();
            await layout();
        }
        Task Lens(string key)=>Tap("space-film-"+key);
        void CaptureState(string name){
            var v=volume!;var m=v.M;var a=v.Camera;var c=m.Chip!;
            var shapes=v.Geometry();
            var hash=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(shapes.Select(k=>new{
                k.Cell,k.Net,k.Site,k.Prism.Mos,k.Prism.Node,k.Prism.Layer,tag=(int)k.Prism.Material,
                k.Prism.XY.Left,k.Prism.XY.Bottom,k.Prism.XY.Right,k.Prism.XY.Top,z=k.Prism.Bottom,cap=k.Prism.Top}))));
            var group=shapes.GroupBy(k=>k.Prism.Material.ToString()).ToDictionary(k=>k.Key,k=>k.Count());
            File.AppendAllText(log,JsonSerializer.Serialize(new{name,chip=m.D.Key,cell=c.Name,gds=m.D.Report.Gds,
                t=m.DeviceId,net=m.Net,node=m.Node,cycle=C.Cycle,retired=C.Retired,revision=F.Revision,
                high=F.High,mode=v.FinishMode.ToString(),v.Plain,v.Coat,v.SliceNm,v.PeelIndex,v.Section,v.Cut,
                v.Ceiling,v.Mask,v.Tier,v.Count,hash,group,projection=new[]{a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Gain,a.Span},
                rect=new[]{a.Field.X,a.Field.Y,a.Field.Width,a.Field.Height},v.Hardware,
                pointA=v.MarkA,pointB=v.MarkB,xy=v.MarkB is {} b&&v.MarkA is {} first?first.XY(b):0})+"\n");
        }
        bool inspect=App.TestArgs.Contains("pixel-ids");
        var idProof=new List<object>();
        (int,int,string)? coatedIds=null,gateIds=null;
        void VerifyGrid(string name,bool gate){
            var v=volume!;
            var grid=v.PickGrid();
            var expected=gate?(gateIds??=grid):(coatedIds??=grid);
            check(grid==expected,"same frontmost IDs at every pixel "+name);
            idProof.Add(new{name,gate,grid.width,grid.height,grid.ids,v.Count});
        }
        async Task Shot(string key){await save(key);CaptureState(key);
            if(!inspect)return;
            if(key is "01-coated" or "02-teaching" or "03-original")VerifyGrid(key,false);
            if(key is "09-process-ruler" or "10-teaching-ruler" or "10b-original-ruler")VerifyGrid(key,true);
        }
        await layout();InstallLoadLesson();await layout();
        var lesson=Tour!.Steps(false);GoToLesson(Array.IndexOf(lesson,LoadPoint.Before));await layout();
        await Tap("play-guide-storage");await Tap("storage-page-3");
        // Preserve the calibrated optical benchmark at its original Q-pair scale.
        await Tap("storage-frame");
        var s=storage!;var n=s.Net;var current=quad!;
        var v=volume!;var m=v.M;var c=m.Chip!;var a=v.Camera;
        var boxes0=NavigationTargets().SelectMany(x=>x).ToArray();
        var pair=n.Output;var id=m.DeviceId;
        var before=(F.Revision,m.Cell,m.Mos,m.Net,m.Node,C.Cycle,C.Retired);
        var position=(a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Span,a.Gain);
        v.Mask&=~(1u<<16);var cap=(v.Ceiling,v.Mask,v.Section,v.Cut,v.Plain);
        await Tap("storage-process");
        check(v.Curtain&&v.ProcessColor&&v.Coat==2&&v.Mask==VolumeStack.All&&id==205859,"actual U004787 selection and interconnect");
        await Lens("ink");
        check(v.Plain&&v.SliceNm==v.World.Profile[10].Top,"no overlay, actual metal 1 cap");
        await Shot("01-coated");
        var solid=v.Geometry();
        await Lens("teach");await Shot("02-teaching");
        check(!v.Plain&&!v.ProcessColor&&solid.SequenceEqual(v.Geometry()),"identical material coordinates and hit records in both looks");
        await Lens("base");await Shot("03-original");
        check(v.Plain&&solid.SequenceEqual(v.Geometry()),"original palette on same masks");
        await Lens("style");
        if(!v.Plain)await Lens("ink");
        await Lens("gate");await Shot("04-gates");
        check(v.Geometry().All(x=>x.Prism.Top<=v.SliceNm)&&v.Geometry().Any(x=>x.Prism.Material==MaterialTag.Gate),"gate cap clips crossing contacts");
        await Lens("cut");await Shot("05-section");
        check(v.Section==1&&v.Cut==c.DeviceBox(m.Mos).Y&&v.Geometry().Any(x=>x.Prism.Material==MaterialTag.Dielectric),"cut passes through actual selected gate");
        await Lens("coat");await Shot("06-faint");await Lens("coat");await Shot("07-uncoated");
        check(v.Coat==0&&!v.Geometry().Any(x=>x.Prism.Material==MaterialTag.Dielectric)&&v.Geometry().Any(x=>x.Prism.Material==MaterialTag.Isolation),"remove cover without changing isolation");
        await Lens("coat");await Lens("cut");await Lens("ink");await Shot("08-branch");
        check(!v.Plain&&s.Route.Includes(pair.N)&&s.Value(n.Q)==0,"signal returns to confirmed low branch");
        var surface=v.Geometry();
        var p=StoragePoint(v,c,pair.N);var q=StoragePoint(v,c,pair.P);
        var hitA=v.Hit(p);var hitB=v.Hit(q);
        check(hitA?.Cell==m.Cell&&hitA?.Prism.Mos==pair.N&&hitB?.Cell==m.Cell&&hitB?.Prism.Mos==pair.P,"process cap hits both expected gates");
        async Task Measure(string key){
            await Lens("measure");
            VolumeTap(p,false);VolumeTap(q,false);
            await Shot(key);
            check(v.MarkA.HasValue&&v.MarkB.HasValue,"real picked A and B "+key);
            await Lens("measure");
        }
        await Measure("09-process-ruler");

        var ptA=v.Position(p,hitA!.Value);var ptB=v.Position(q,hitB!.Value);
        await Lens("teach");
        check(v.Geometry().SequenceEqual(surface)&&v.Hit(p)==hitA&&v.Hit(q)==hitB,"same cell, local device, node, net, mask, elevation and corners");
        check(ptA==v.Position(p,v.Hit(p)!.Value)&&ptB==v.Position(q,v.Hit(q)!.Value)&&ptA.XY(ptB)>0,"identical measured points");
        await Measure("10-teaching-ruler");
        if(inspect){
            await Lens("base");
            check(v.Geometry().SequenceEqual(surface)&&v.Hit(p)==hitA&&v.Hit(q)==hitB&&
                ptA==v.Position(p,hitA!.Value)&&ptB==v.Position(q,hitB!.Value)&&Math.Abs(ptA.XY(ptB)-1425)<1e-6,
                "original, teaching, process picks and XY=1425 nm");
            await Measure("10b-original-ruler");
            File.WriteAllText(Path.Combine(dir,"pixel-ids.json"),JsonSerializer.Serialize(idProof));
        }
        await Lens("style");
        if(!v.Plain)await Lens("ink");
        if(!small)await Lens("oxide");else{v.Peel(1);scene.InvalidateVisual();await layout();}
        await Shot("11-oxide");
        check(v.Hit(v.Camera.Project(c.DeviceBox(pair.N).X,c.DeviceBox(pair.N).Y,v.SliceNm))?.Prism.Material==MaterialTag.Oxide,"equivalent oxide is pickable");
        await Lens("channel");await Shot("12-channel");
        check(v.SliceNm==0&&v.Hit(v.Camera.Project(c.DeviceBox(pair.N).X,c.DeviceBox(pair.N).Y,0))?.Prism.Material==MaterialTag.Channel,"active surface marker");
        var track=v.HeightTrack;
        check(!track.IsEmpty,"continuous clip slider visible");
        for(int k=0;k<14;k++){
            v.HeightAt(new Point(track.X+track.Width*(k+.41)/14,track.Y+7),true);
            await layout();
            var g=v.Geometry();
            check(v.Curtain&&g.Length>10&&g.All(x=>x.Prism.Top<=v.SliceNm)&&Math.Abs(v.PeelIndex-k-.41)<.0001,
                "continuous height for interval "+k);
            if(k==4)await Shot("13-mid-contact");
        }
        v.Motion(false);
        v.HeightBy(-.1);await layout();
        await Lens("gate");
        check(before==(F.Revision,m.Cell,m.Mos,m.Net,m.Node,C.Cycle,C.Retired)&&position==(a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Span,a.Gain),"all material variants leave selection, machine and camera intact");
        await Lens("micro");await Shot("13b-gate-center");
        await Lens("ink");await Shot("13c-interface");await Lens("ink");
        check(v.AtGate&&v.Cut==c.DeviceBox(m.Mos).Y&&v.Camera.Gain==1&&v.Geometry().Any(e=>e.Prism.Material==MaterialTag.Oxide&&e.Prism.Mos==m.Mos&&e.Cell==m.Cell),"microscope cuts the selected real gate at 1x");
        await Lens("micro");
        check(!v.AtGate&&position==(a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Span,a.Gain),"exit micro restores the exact view");
        v.ChangeHeights();scene.InvalidateVisual();await layout();
        check(v.Profile==1&&v.SliceNm==v.World.Profile[6].Top&&v.SliceNm==250&&v.Hit(StoragePoint(v,c,pair.N))?.Prism.Mos==pair.N,
            "D25 height scale reloaded in place, same gate");
        v.ChangeHeights();scene.InvalidateVisual();await layout();
        check(v.Profile==0&&v.SliceNm==180&&v.Hit(p)==hitA,"Magic heights and pick restored");
        if(App.TestArgs.Contains("surfaces")||App.TestArgs.Contains("film"))ExportInspection(v,dir,check);
        await Lens("close");
        check(!v.Inspecting&&cap==(v.Ceiling,v.Mask,v.Section,v.Cut,v.Plain)&&before==(F.Revision,m.Cell,m.Mos,m.Net,m.Node,C.Cycle,C.Retired),"restore the exact custom switches");
        await Tap("storage-close");
        check(F.Revision==before.Revision&&C.Retired==3,"caller stopped before edge");
        ChangeView(Area.Board);Switch(Mode.Cache);C.Seek(5);ChangeView(Area.Cache);VolumeOpen();await layout();
        check(C.Isolated&&area==Area.Cache&&!deviceTabs[Area.Cpu].IsEnabled&&deviceTabs[Area.Ram].IsEnabled,"isolated cache with CPU disabled");
        NavigateDevice(Area.Cpu);await layout();check(area==Area.Cache,"locked CPU cannot be activated");
        ReadAs(Audience.Watch);await layout();
        var cache=volume!;var cm=cache.M;
        check(VolumeFind(cache,"T136006"),"locate actual Cache gate");await layout();
        var clock=F.Revision;var cam=cache.Camera;
        var keep=(cm.DeviceId,cm.Net,cm.Node,cam.X,cam.Y,cam.Z,cam.Pitch,cam.Yaw,cam.Span);
        await Tap("space-volume-process");await Shot("14-cache-interconnect");
        await Lens("gate");await Shot("15-cache-gates");
        await Lens("cut");await Shot("16-cache-section");await Lens("close");
        check(clock==F.Revision&&keep==(cm.DeviceId,cm.Net,cm.Node,cam.X,cam.Y,cam.Z,cam.Pitch,cam.Yaw,cam.Span)&&!cache.Inspecting,
            "same Cache endpoint and camera in viewing preset");
        SetImmersion(true);await layout();
        check(immersive,"immersive work area active");SetImmersion(false);await layout();
        check(!immersive&&boxes0.SequenceEqual(NavigationTargets().SelectMany(x=>x))&&clock==F.Revision,"navigation bounds back after immersion");
        await save("17-return-cache");
        ChangeView(Area.Board);Switch(Mode.Single);await layout();
        long frozen=F.Revision;
        foreach(var dest in new[]{Area.Cpu,Area.Time,Area.Cache,Area.Board}){
            NavigateDevice(Area.Ram);await layout();
            InvokeDestination(dest);await layout();
            check(area==dest&&frozen==F.Revision&&NavigationHits()&&boxes0.SequenceEqual(NavigationTargets().SelectMany(x=>x)),
                "one navigation command from RAM to "+dest);
        }
        check(RecordRuntime(),"optics native renderer provenance");
    }
}

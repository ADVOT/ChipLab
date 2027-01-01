using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using ChipLab.Silicon;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // The pre-change source archive builds this same file, excluding only the
    // motion flag which was introduced with the two resolution renderer.
    async Task ReviewCadence(){
        SetProfile(false);Switch(Mode.Single);var demo=Asm.Demos[0];
        LoadProgram(Asm.Compile(demo.Source),demo.Title);C.Seek(0);C.JumpScope(0);
        ChangeView(Area.Cache);VolumeOpen();SetSpace(SpaceMode.Lead,4);
        content.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var v=volume!;var a=v.Camera;var m=v.M;
        int j=m.D.LocateDevice(136006);int mos=136006-m.D.Chips[j].FirstDevice;
        QuadChoose(j,mos);
        int stage=MicroStage(m);
        const double dpi=1.5;
        var field=new Rect(0,0,1008,568);
        var guard=new Rect(11,84,993.2617813333334,560.6666666666666);
        v.Target(j,mos);a.X=375590;a.Y=379440;a.Z=60;a.Yaw=-12;a.Pitch=35;a.Gain=1;a.Span=4723.182891594007;
        v.Ceiling=5;v.Draw(guard,stage,dpi);v.Ceiling=6;v.Draw(guard,stage,dpi);
        if(m.DeviceId!=136006||m.Chip?.Name!="U001629"||C.Cycle!=1||C.Retired!=0||v.VisibleTop!=6||v.Count!=1358)
            throw new InvalidDataException($"Unexpected control T{m.DeviceId} C{C.Cycle} L{v.VisibleTop} / {v.Count}");
        List<double> drag=[],still=[];
        int[] moving=[],refined=[];
        double[] angles=[0,2,4,6,8,10,12,10,8,6,4,2];
        int warm=0;
        const int repeats=24;
        void Sample(bool motion,bool record){
#if !CHIPLAB_ORIGINAL
            v.Motion(motion);
#endif
            int count=motion?angles.Length:3;
            for(int n=0;n<count;n++){
                a.Yaw=-12+(motion?angles[n]:2*n);a.Pitch=35+(motion?.35*angles[n]:0);
                var frame=v.Draw(field,stage,dpi);
                if(record){
                    if(motion&&moving.Length==0)moving=[frame.PixelWidth,frame.PixelHeight];
                    if(!motion&&refined.Length==0)refined=[frame.PixelWidth,frame.PixelHeight];
                    (motion?drag:still).Add(v.FrameMs);
                }
                if(v.Count!=1358)throw new InvalidDataException("Control geometry changed");
            }
        }
        // Warm through the laptop GPU's idle-to-load transition. Retain the
        // old, short capture separately. No timed sample is discarded here.
        var timer=Stopwatch.StartNew();
        do{Sample(true,false);Sample(false,false);warm++;}while(timer.ElapsedMilliseconds<1350||warm<3);
        var warmed=timer.Elapsed.TotalMilliseconds;
        for(int pass=0;pass<repeats;pass++){Sample(true,true);Sample(false,true);}
        using var process=Process.GetCurrentProcess();
        var module=process.Modules.OfType<ProcessModule>().Single(x=>x.ModuleName.Equals("ChipLab.Volume.dll",StringComparison.OrdinalIgnoreCase));
        string Digest(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        var metrics=new {
            adapter=v.Hardware,viewport=new[]{1008,568},dpi,span=a.Span,yaw=-12,pitch=35,gain=a.Gain,
            center=new[]{a.X,a.Y,a.Z},device=m.DeviceId,die=m.D.Report.Gds,film=v.VisibleTop,mask=v.Mask,
            prisms=v.Count,stage,cycle=C.Cycle,clock=C.Retired,instance=m.Chip.Name,
            dragSize=moving,stillSize=refined,drag,still,warm,warmed,repeats,
            renderer=Digest(module.FileName),application=Digest(typeof(Shell).Assembly.Location),engine=Digest(typeof(Fabric).Assembly.Location),
            clr=Environment.Version.ToString(),layer="poly",warmupMs=1350
        };
        File.WriteAllText(Path.Combine(App.Capture!,"cadence.json"),JsonSerializer.Serialize(metrics));
    }
}

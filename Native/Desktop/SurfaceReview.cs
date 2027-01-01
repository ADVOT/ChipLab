using ChipLab.Silicon;
using System.IO.Compression;
using System.Text.Json;
using System.Diagnostics;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    sealed partial class VolumeScene
    {
        // Diagnostic only. Re-tessellate the *same* horizontal conductor
        // rectangles. The halves are disjoint in their interiors and cover
        // exactly the input rectangle. Never expose this buffer to picking.
        public (int splits,int pixels,int max,int changed,int above4,double rms) CompareSeams(){
            if(!ProcessColor||!Curtain||!Plain||Moving||Section!=0||photo!=null||frame==null)throw new InvalidOperationException("seam control");
            var copy=new List<GpuPrism>(used*2);int splits=0;
            for(int k=0;k<used;k++){
                var p=hits[k].Prism;var r=p.XY;
                if(p.Layer is 8 or 10&&Math.Max(r.Width,r.Height)>330){
                    bool x=r.Width>=r.Height;
                    NmRect first=x?r with{Right=r.X}:r with{Top=r.Y};
                    NmRect second=x?r with{Left=r.X}:r with{Bottom=r.Y};
                    if(first.Width*first.Height+second.Width*second.Height!=r.Width*r.Height)throw new InvalidDataException("partition area");
                    copy.Add(new(first,p.Bottom,p.Top,boxes[k].Material));
                    copy.Add(new(second,p.Bottom,p.Top,boxes[k].Material));splits++;
                }else copy.Add(boxes[k]);
            }
            var data=Camera.FrameData(Projection.All(M.D,2),-Process.SubstrateCropNm,World.Top);
            data[24]=1;data[25]=(float)SliceNm;data[26]=1;
            var p1=new byte[width*height*4];var p2=new byte[p1.Length];
            frame.CopyPixels(p1,width*4,0);
            void Snapshot(byte[] pixels,string suffix){
                if(!App.TestArgs.Contains("diagnostic"))return;
                var shot=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
                var stream=new PngBitmapEncoder();stream.Frames.Add(BitmapFrame.Create(shot));
                using var file=File.Create(Path.Combine(App.Capture!,"yaw"+Camera.Yaw+suffix+".png"));stream.Save(file);
            }
            Snapshot(p1,"a");
            try{
                gpu.Render(width,height,data,copy.ToArray(),copy.Count,null).CopyPixels(p2,width*4,0);
            }finally{
                // Restore integer IDs before making another observation.
                frame=gpu.Render(width,height,data,boxes,used,null);
            }
            Snapshot(p2,"b");
            long squared=0;int max=0,changed=0,above4=0;
            for(int k=0;k<p1.Length;k+=4){
                int peak=0;
                for(int j=0;j<3;j++){int e=Math.Abs(p1[k+j]-p2[k+j]);peak=Math.Max(e,peak);squared+=e*e;}
                max=Math.Max(max,peak);if(peak>0)changed++;if(peak>4)above4++;
            }
            return (splits,width*height,max,changed,above4,Math.Sqrt(squared/(width*height*3d)));
        }
    }
    void ExportInspection(VolumeScene v,string dir,Action<bool,string> check){
        var a=v.Camera;var m=v.M;var stage=MicroStage(m);
        var field=a.Field;var start=(a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Gain,a.Span);
        var epoch=(m.Cell,m.Net,m.Mos,F.Revision,C.Cycle,C.Retired);
        var level=v.PeelIndex;var cell=m.Chip!;var dev=m.DeviceId;
        int side=v.Section,where=v.Cut;
        void Save(string file,object record)=>File.WriteAllText(Path.Combine(dir,file+".json"),JsonSerializer.Serialize(record));
        // Identical angle paths and viewport. Alternate ordering to avoid
        // making the last renderer pay for all of the GPU warm-up.
        var benchmark=new Rect(0,0,1008,568);
        var samples=new List<object>();
        var angles=new[]{0,2,4,6,8,10,12,10,8,6,4,2};
        int warm=0;var timer=Stopwatch.StartNew();
        void Series(bool display,bool motion,bool store,int pass){
            v.SetFinish(display?Finish.Process:Finish.Teaching);v.Motion(motion);
            int n=motion?angles.Length:3;
            for(int i=0;i<n;i++){
                int offset=motion?angles[i]:i*2;
                a.Yaw=-12+offset;a.Pitch=35+offset*.35;
                var bitmap=v.Draw(benchmark,stage,1.5);
                if(store)samples.Add(new{pass,i,display,motion,ms=v.FrameMs,v.Count,bitmap.PixelWidth,bitmap.PixelHeight,a.Yaw,a.Pitch});
            }
        }
        v.Peel(6);v.Signals(true);
        do{Series(true,true,false,0);Series(false,false,false,0);warm++;}while(warm<3||timer.ElapsedMilliseconds<1350);
        double warmup=timer.Elapsed.TotalMilliseconds;
        for(int k=0;k<18;k++){
            bool phase=k%2==0;
            Series(phase,true,true,k);Series(phase,false,true,k);
            Series(!phase,true,true,k);Series(!phase,false,true,k);
        }
        Save("drawing",new{device=dev,cell=cell.Name,stage,chip=m.D.Key,gds=m.D.Report.Gds,v.Hardware,center=new[]{start.X,start.Y,start.Z},start.Span,
            level=v.SliceNm,dpi=1.5,width=1008,height=568,warm,warmup,samples});
        v.Motion(false);v.SetFinish(Finish.Process);v.Signals(false);
        var lens=new Rect(0,0,1000,562.5);
        var seams=new List<object>();double worst=0;
        foreach(int yaw in new[]{-29,-21,-9,0,9,21,29}){
            a.Yaw=yaw;a.Pitch=start.Pitch;v.Draw(lens,stage,1);
            var x=v.CompareSeams();
            seams.Add(new{yaw,x.splits,x.pixels,x.max,x.changed,x.above4,x.rms});
            check(x.splits>10&&x.pixels==1280*720,"re-tessellate actual M1/LI shapes at yaw "+yaw);
            worst=Math.Max(x.rms,worst);
        }
        Save("surfaces",new{cell=cell.Name,device=dev,m.D.Report.Gds,seams});
        check(worst<1,"sub-code RGB RMS on split surfaces (not bitwise identity)");
        if(App.TestArgs.Contains("film")){
            var frames=new List<object>();
            using(var zip=ZipFile.Open(Path.Combine(dir,"inspection.zip"),ZipArchiveMode.Create)){
                void Film(string mode){
                    var frame=v.Draw(lens,stage,1);
                    int w=frame.PixelWidth,h=frame.PixelHeight;
                    if(w!=1280||h!=720||!v.Curtain||!v.Plain||v.M.DeviceId!=dev)throw new InvalidDataException("unexpected optical frame");
                    var pixels=new byte[w*h*4];frame.CopyPixels(pixels,w*4,0);
                    using var entry=zip.CreateEntry(frames.Count.ToString("D3")+".bgra",CompressionLevel.Fastest).Open();
                    entry.Write(pixels);
                    frames.Add(new{frame=frames.Count,mode,w,h,a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Span,a.Gain,v.SliceNm,v.PeelIndex,v.Section,v.Cut,v.Count});
                }
                static double Ease(double progress)=>progress*progress*(3-2*progress);
                for(int j=0;j<90;j++){
                    double t=Ease(j/89d);
                    a.Yaw=-31+40*t;a.Pitch=29+8*t;Film("metal");
                }
                for(int j=0;j<75;j++){
                    double t=Ease(j/74d);
                    a.Yaw=9-17*t;v.Peel(6-4*t);Film("peel");
                }
                v.ThroughGate();
                var b=cell.DeviceBox(m.Mos);
                for(int j=0;j<82;j++){
                    double t=Ease(j/81d);
                    a.X=start.X+(b.X-start.X)*t;a.Y=start.Y+(b.Y-start.Y)*t;
                    a.Z=start.Z+(v.OxideNm*.5-start.Z)*t;
                    a.Span=start.Span*Math.Pow(438/start.Span,t);
                    a.Yaw=-8+4*t;a.Pitch=37+42*t;Film("cut");
                }
                for(int j=0;j<35;j++){a.Yaw=-4+7*Ease(j/34d);Film("interface");}
            }
            Save("inspection",new{chip=m.D.Key,gds=m.D.Report.Gds,cell=cell.Name,device=dev,clock=C.Cycle,high=F.High,oxide=v.OxideNm,frames});
        }
        (a.X,a.Y,a.Z,a.Yaw,a.Pitch,a.Gain,a.Span)=start;v.Peel(level);v.Section=side;v.Cut=where;
        v.Draw(field,stage,1);v.RefreshGpu();scene.InvalidateVisual();
        check(epoch==(m.Cell,m.Net,m.Mos,F.Revision,C.Cycle,C.Retired),"angle review keeps actual bit and time");
    }
}

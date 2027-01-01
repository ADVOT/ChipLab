using ChipLab.Silicon;
using System.Windows.Threading;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    const string ProcessTip="在同一镜头下比较工艺、教学和原色。拖动标尺逐层剥离，Ctrl+I 复原。";
    void ToggleProcess(){
        CancelEndpoint();if(storage!=null)StopTravel();
        if(!HasVolume||space is SpaceMode.Lead or SpaceMode.Full&&lead!=4){
            VolumeOpen();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                if(HasVolume&&!volume!.Inspecting)ToggleProcess();
            }));
            return;
        }
        var v=volume!;
        if(v.Inspecting)v.ExitProcess();
        else{
            if(guided!=null){Notify("请先从故障推演返回，再比较工艺外观。");return;}
            v.EnterProcess(storage!=null);
        }
        drift=false;orbit.Stop();WakeControls();scene.Focus();
        scene.InvalidateVisual();liveBar.InvalidateVisual();
    }
    void ProcessHud(Ink i,VolumeScene v,Rect r){
        v.HeightTrack=Rect.Empty;
        if(r.Width<158||r.Height<82)return;
        double margin=r.Width<430?5:9;
        double top=r.Top+margin+(QuietStage?43:0);
        double available=r.Width-2*margin;
        bool small=available<530;
        const string under="#EC111B24",rule="#75566A78",fg="#E4ECEF",sub="#ABC1CB",mint="#A2E8CF",amber="#F9D69C";
        double x=r.Left+margin;
        void Key(double w,string caption,string id,bool active,Action act,string help){
            var box=new Rect(x,top,w,26);
            bool hot=i.Over(box);
            i.Rect(x,top,w,26,active?"#25413F":hot?"#304351":under,2,active?"#6FAF9F":rule,.75);
            i.T(caption,x+w/2,top+4,12.1,active?mint:hot?Bright:fg,true,0,w-2,.5);
            i.Target(box,"space-film-"+id,()=>{act();scene.InvalidateVisual();},help,caption:caption);
            x+=w+2;
        }
        if(v.Condensed||available<321||r.Height<139){
            Key(available>=189?100:64,available>=189?"工艺观赏  ▾":"工艺","unfold",false,()=>v.Condensed=false,"展开材质和剥层标尺");
            Key(52,"复原","close",false,ToggleProcess,ProcessTip);return;
        }
        double unit=small?39:50;
        Key(unit,"工艺","style",v.FinishMode==Finish.Process,()=>v.SetFinish(Finish.Process),"基于模型高度的包覆和材料反光，颜色为示意");
        Key(unit,"教学","teach",v.FinishMode==Finish.Teaching,()=>v.SetFinish(Finish.Teaching),"相同的栅区和高度，保留现有教学信号着色");
        Key(unit,"原色","base",v.FinishMode==Finish.Original,()=>v.SetFinish(Finish.Original),"只看原版材料色，关闭信号和端子标记");
        x+=small?2:7;
        Key(small?54:68,v.Coat switch{2=>"介质 透",1=>"介质 淡",_=>"介质 关"},"coat",v.Coat==2,()=>{
            v.SetCoat((v.Coat+2)%3);
            if(!v.ProcessColor){bool signal=!v.Plain;v.SetFinish(Finish.Process);v.Signals(signal);}
        },"依次淡化、隐藏、恢复层间介质。仅改变包覆和剖面，不移除硅表面隔离区。");
        Key(small?37:58,small?"信号":v.Plain?"信号 关":"信号 开","ink",!v.Plain,()=>v.Signals(v.Plain),
            "开关电路标记。金色只代表选中，信号含义随左侧图例变化。");
        Key(unit,"测距","measure",v.Ruler,v.ToggleRuler,"读相同的形状和位置，Shift 吸附角点 · M");
        if(available>=394&&v.M.Mos>=0)Key(small?45:52,v.AtGate?"退回":"微距","micro",v.AtGate,v.GateCloseUp,"穿过所选栅心，在 Z 1× 下观察界面，再按恢复上一个镜头");
        if(available>=550)Key(51,"参数","notes",false,()=>VolumeNotes(v),"高度依据、近似范围和当前设备");
        if(available>=467)Key(44,"收起","fold",false,()=>v.Condensed=true,"隐藏标尺，不改变相机和选择");
        Key(46,"复原","close",false,ToggleProcess,"还原进入前的制造层、剖面与外观，保留观察位置 · Ctrl+I");
        if(available>794){
            var chip=v.M.Chip;
            string info=v.World.Profile.Name+"   ·   "+(v.Curtain?"连续截面":v.Level);
            if(chip!=null)info=chip.Name+(v.M.DeviceId>=0?"   T"+v.M.DeviceId:"")+"    /    "+info;
            double length=Math.Min(368,r.Right-margin-x-6);
            i.Rect(r.Right-margin-length,top,length,26,under,2);
            i.T(info,r.Right-margin-9,top+4,12,sub,true,0,length-17,1);
        }
        double width=Math.Min(824,available),left=r.X+(r.Width-width)*.5;
        double baseY=r.Bottom-margin-(QuietStage?45:0);
        if(v.Ruler)return;
        if(v.AtGate&&v.Section!=0&&v.M.Mos>=0&&r.Height>=226&&v.M.Chip is {} c){
            var fet=c.M.Mos[v.M.Mos];
            string material=fet.Type+"   ·   T"+v.M.DeviceId+"    /    TOXE  "+v.OxideNm.ToString("0.###")+" nm 等效    ·    Z "+v.Camera.Gain.ToString("0.##")+"×";
            double len0=Math.Min(389,available);
            i.Rect(r.Left+margin,r.Top+margin+32,len0,24,under,3);
            i.T(material,r.Left+margin+8,r.Top+margin+35,12.1,sub,true,0,len0-12);
        }
        bool large=width>=528;
        double h=large?79:64;
        top=baseY-h;
        i.Rect(left,top,width,h,"#EA0F1820",5,rule,.8);
        string label=v.Curtain?v.SliceName+"   "+v.SliceNm.ToString(v.SliceNm>=10?"0.#":"0.###")+" nm":"分层投影  "+v.SliceName;
        string explain=v.Curtain?"Z 取自 "+v.World.Profile.Name+"，栅氧用模型等效厚度。亮度与介质透明度是示意。":"放大到逐器件视野后，可在每层内部连续剥离。";
        double ty=top+(large?9:6);
        i.T(label,left+11,ty,12.6,amber,true,0,large?193:126);
        if(large&&width>638)i.T(v.Curtain?"截面高度  ·  模型":"放大后可连续剥层",left+171,ty,12,sub,false,0,145);
        double originalTop=top;
        top+=large?5:2;
        double command=large?50:38;
        int level=v.InterconnectIndex;
        double cutting=large?65:46;
        bool extra=width>=410;
        int count=extra?5:3;
        x=left+width-7-cutting-count*(command+2);
        void Step(double index,string text,string key,string tip){
            Key(command,text,key,Math.Abs(v.PeelIndex-index)<.001,()=>{
                v.Peel(index);if(v.Section!=0)v.Section=0;
            },tip);
        }
        Step(level,"互连","top","局部以互连层为起点。继续向右可直到 M5。");
        if(extra)Step(3,"接触","contact","剥至 Licon 接触上表面");
        Step(2,"栅极","gate","剥至多晶硅上表面，保留穿过水平切面的接触柱");
        if(extra)Step(1,"栅氧","oxide","剥至所选管的等效栅介质上表面，非实测膜厚");
        Step(0,"沟道","channel","到达有源区界面，沟道取示意厚度");
        Key(cutting,v.Section>0?"合拢":large?"穿栅剖面":"剖切","cut",v.Section>0,v.ThroughGate,
            "剖切通过所选栅心，未选中时过镜头中心。保留角度和倍率 · C");
        top=originalTop;
        double y=top+(large?46:43),l=left+16,len=width-32;
        double knob=l+len*v.PeelIndex/v.PeelCount;
        i.L(l,y,l+len,y,"#526473",2.3);i.L(l,y,knob,y,"#9ED5C5",2.4);
        for(int k=0;k<=v.PeelCount;k++){
            double tx=l+len*k/v.PeelCount;
            string tag=k switch{0=>"Si",1=>"氧",2=>"栅",3=>"孔",4=>"LI",_ when k>=6&&k%2==0=>"M"+(k-4)/2,_=>""};
            if(!large&&k%2!=0)tag="";
            i.L(tx,y-3,tx,y+(tag!=""?5:3),k<=v.PeelIndex?mint:sub,1);
            if(tag!="")i.T(tag,tx,y+(large?10:5),large?11.2:10.1,k<=v.PeelIndex?fg:sub,k==v.PeelIndex,0,30,.5);
        }
        i.Circle(knob,y,5.9,"#E9FFF5","#295049",1.5);
        v.HeightTrack=new Rect(l,y-8,len,16);
        var track=new Rect(l-7,y-10,len+14,large?37:29);
        var pointer=i.Pointer;
        i.Target(track,"space-film-height",()=>{
            if(track.Contains(pointer))v.HeightAt(pointer,false);else v.Peel(Math.Round(v.PeelIndex+1)%(v.PeelCount+1));
            scene.InvalidateVisual();
        },explain+"\n拖动调整剥层，标尺分段放大薄层。滚轮微调 1 nm，Shift 为 0.1 nm。");
    }
}

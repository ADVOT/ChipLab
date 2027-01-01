using ChipLab.Silicon;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void VolumeLegend(QuadSet q,VolumeScene v){
        if(q!=quad||v!=volume)return;
        Stop();
        var m=q.Inside;
        string mode=v.Plain?"原色 · 信号染色和端子标记已隐藏":
            v.Tour!=null?"故障推演 · 着色沿用故障路径":QuadTraceName();
        var p=Sheet("三维图例    /    "+mode,
            StatusIdentity(q)+"\n标记与读数取自同一拍。缩放、选端子和切换图例都保持当前时钟位置。",756,742);
        SectionLabel(p,"当前选择");
        string gate=m.Chip is {} c&&m.Fet is {} fet?$"T{m.DeviceId}    ·    {(fet.P?"PMOS":"NMOS")}    ·    {DeviceStatus(m,c,fet)}":"尚未选中单管";
        DocLine(p,"所选器件",gate+"。栅区与沟道加亮，颜色保留当前材料和信号信息。",Gold);
        string target=m.Net>=0?m.D.Nets[m.Net]:m.Node>=0&&m.Chip is {} cell?cell.Name+" 内部 "+cell.M.Nodes[m.Node]:"未指定";
        DocLine(p,"同网  ·  浅蓝",target+"。根据连接关系追踪。本地节点限于当前单元，电平相同不足以判为同一网。",Ice);
        DocLine(p,"材料与尺度","平面取自版图。材料颜色、光照和局部显层辅助观察，Z 倍率只改变显示。测距保留原始坐标。");
        SectionLabel(p,"选择一种叠加方式");
        void ModeLink(TraceView trace,string title,string text){
            bool active=q.Trace==trace&&!v.Plain&&v.Tour==null;
            if(v.Tour!=null){DocLine(p,title,text);return;}
            SheetLink(p,title,text,()=>{
                if(q!=quad||v!=volume)return;
                CloseSheet();q.Trace=trace;v.Plain=false;
                SetToolbar();QuadSync();scene.InvalidateVisual();
            },active);
        }
        ModeLink(TraceView.Dependency,v.Tier==2?"数据依赖    /    近景为青绿色":"数据依赖    /    全片 IF 蓝   ID 紫   EX 青绿   MEM 橙   WB 黄绿",
            ScopeName+"。近景按实际布线和器件标记。投影按阶段着色，多阶段共享显示最前一级。输入稳定在 0 也可能决定结果。"+(m.Bench==null?"":"当前回放没有依赖标记。"));
        ModeLink(TraceView.Toggle,"实际翻转    /    升至 1 为橙色，降至 0 为蓝色",
            Samples(m)+"。两次写入同一个 1 可以只出现一次上升。样本之间的模拟毛刺需要另看波形。");
        ModeLink(TraceView.Conducting,v.Tier==2?"开关导通    /    近景 NMOS 青绿，PMOS 紫色":"开关导通    /    全片 NMOS 青绿，PMOS 橙色",
            "看单管的栅状态。还要核对串并联支路、选择端和时钟，才能判断目标寄存器会不会改变。");
        if(v.Tour!=null)DocLine(p,"故障路径","金色为当前网，橙红为试验器件。离开推演后可以切换普通追踪。",Gold);
        SheetLink(p,"查看材料与参数","核对工艺剖面的资料、比例和近似范围。",()=>VolumeNotes(v));
    }
}

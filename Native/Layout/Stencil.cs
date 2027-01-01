namespace ChipLab.Silicon;

// Layer order is part of the CLGDS004 file format. Numbers refer to the SKY130A
// PDK layer / datatype pairs. Explanations are for the actual manufacturing masks.
public sealed record MaskInfo(string Name,string Gds,string Title,string Note);
public static class Stencil
{
    public static readonly MaskInfo[] Masks=[
        new("nwell","64/20","N 阱","PMOS 的体区。与衬底隔开，借助阱接触连接正电源。"),
        new("nsdm","93/44","N 型注入","定义 N 型重掺杂区，覆盖 NMOS 源漏和相应的阱接触。"),
        new("psdm","94/20","P 型注入","定义 P 型重掺杂区，覆盖 PMOS 源漏及相应的衬底接触。"),
        new("hvtp","78/44","高阈值 PMOS","阈值选项标记。器件模型以提取后的 SPICE 名称为准。"),
        new("diff","65/20","有源区","扩散区与多晶硅相交处形成 MOS 沟道。相邻器件可以共用源漏扩散区。"),
        new("tap","65/44","阱与衬底接触","把体区连接到相应电源，整行单元可以共享接触。"),
        new("poly","66/20","多晶硅","跨过有源区的部分是栅极，其电平控制源漏通道。"),
        new("licon1","66/44","局部接触孔","把有源区、阱接触或多晶硅连接到局部互连层。"),
        new("li1","67/20","局部互连","标准单元内部短距离连接及引脚着陆区。"),
        new("mcon","67/44","金属接触孔","连接局部互连 LI1 和第一层金属。"),
        new("met1","68/20","第一层金属","单元行上的电源轨和短距离信号线。"),
        new("via","68/44","通孔 1","垂直连接 M1 与 M2。"),
        new("met2","69/20","第二层金属","第二层信号互连。跨层投影相交不代表电气连接。"),
        new("via2","69/44","通孔 2","垂直连接 M2 与 M3。"),
        new("met3","70/20","第三层金属","局部和较长距离的信号互连，可承载时钟分支。"),
        new("via3","70/44","通孔 3","垂直连接 M3 与 M4。"),
        new("met4","71/20","第四层金属","上层信号与纵向供电条带。"),
        new("via4","71/44","通孔 4","垂直连接 M4 与 M5。"),
        new("met5","72/20","第五层金属","本设计的顶层布线，包括横向供电条带。"),
        new("poly.short","66/15","多晶硅电阻标记","标明常量单元内的多晶硅连接段。"),
        new("npc","95/20","多晶硅接触标记","工艺识别层，用于区分接触区域。"),
        new("lvtn","125/44","低阈值 NMOS","阈值选项标记。只显示版图中确实存在的图形。")
    ];
}

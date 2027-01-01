using ChipLab.Silicon;
using static ChipLab.Desktop.CircuitBook;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static Rect ChartBitBox(int bit)=>new(17+(7-bit%8)*100,104+(3-bit/8)*75,93,67);
    void ChartBit(AtlasState s,Part p,int bit,int uid,Rect box){
        var prev=s.Here;
        int? row=prev.Row;
        if(ChartMemory(p) is {} mem)row=ChartAddress(mem,row);
        var bus=ChartWord(p,row);
        int w=(uint)bit<bus.Length?bus[bit]:-1;
        var join=ChartIndex();int j=uid>=0?join?.Main(uid)??-1:w>=0?join?.Memory(w)??-1:-1;
        if(uid<0&&j<0&&w<0){Notify("此位没有独立逻辑输出");return;}
        prev.Bit=bit;prev.Gate=uid;prev.Place=j;
        var page=new AtlasPage(p.Parent,$"bit {bit}",p,ChartKind.Logic){
            Mark=p,Gate=uid,Place=j,Bit=bit,Portal=box,Bus=w>=0?[w]:null,Row=row
        };
        s.Note="";ChartPlace(s,page,uid,j);
        ChartPush(s,page);
    }
    void ChartPickBit(AtlasState s,AtlasPage page,Part p,int bit,bool open){
        int? row=page.Row;
        if(ChartMemory(p) is {} m)row=ChartAddress(m,row);
        var bus=ChartWord(p,row);
        if((uint)bit>=(uint)bus.Length)return;
        int u=ChartOutputUnit(p,bit,row);
        var join=ChartIndex();int j=u>=0?join?.Main(u)??-1:join?.Memory(bus[bit])??-1;
        if(open){ChartBit(s,p,bit,u,ChartBitBox(bit));return;}
        page.Mark=p;page.Bit=bit;page.Gate=u;page.Place=j;page.Bus=[bus[bit]];
        if(ChartMemory(p)!=null)page.Row=row;
        s.TraceWire=bus[bit];s.ByHand=true;s.Close();s.Note="";
        ChartPlace(s,page,u,j);
        ChartSync(s);
    }
    void ChartCell(AtlasState s,int u,int j,Rect r){
        var m=Glass;var join=ChartIndex();
        if(m==null||join==null||j<0){Notify("该门没有可精确定位的版图单元");return;}
        var prev=s.Here;
        var c=m.D.Chips[j];
        prev.Gate=u;prev.Place=j;
        if(u>=0)prev.Bus=[F.Units[u].Y];
        var p=u>=0?F.Owner(u):prev.Entrance;
        var page=new AtlasPage(prev.Block,c.Name,p,ChartKind.Cell){
            Mark=p,Bit=prev.Bit,Gate=u,Place=j,Portal=r,Bus=prev.Bus,Row=prev.Row
        };
        ChartBind(s,j);ChartPush(s,page);
    }
    void ChartRow(AtlasState s,MemoryArray mem,int step){
        var h=s.Here;
        int bank=Array.IndexOf(F.MainRam,mem);
        int address=ChartAddress(mem,h.Row);
        h.Row=step==0?null:bank>=0?Math.Clamp(address/4+step,0,mem.Rows.Length/4-1)*4+bank:
            Math.Clamp(address+step,0,mem.Rows.Length-1);
        h.Bit=h.Gate=h.Place=-1;h.Bus=null;
        s.Note="";s.TraceWire=-1;scene.InvalidateVisual();
    }
    void ChartBits(Ink i,AtlasState s,QuadSet? q,AtlasPage page,View2D v,bool hit){
        var p=page.Entrance!;
        var mem=ChartMemory(p);
        var bus=ChartWord(p,page.Row);
        var src=Book[p.Parent];
        var drives=bus.Select(n=>F.Drivers[n]).ToArray();
        bool sequential=drives.Length>0&&drives.All(k=>k>=0&&F.Units[k].Kind==Kind.FlipFlop);
        // If the page is the exact bank just sampled, show this edge rather
        // than superimpose next-cycle combinational inputs on the receipt.
        var edge=F.High&&!C.Isolated&&!MapTransient&&sequential&&bus.Length==32&&!HoldAnswer?C.History.LastOrDefault():null;
        bool receipt=edge is {RegisterWrite:true,PriorRegister:not null,SampledRegister:not null,WriteReg:>0}
            &&SameBus(bus,F.Cpu.Child("GRF-32").Bus("R"+edge.WriteReg.ToString("00")))
            &&F.Word(bus)==edge.SampledRegister;
        uint previous=receipt?edge!.PriorRegister!.Value:0;
        bool sampling=sequential&&!MapTransient&&!C.End&&!receipt;
        bool writes=sampling&&bus.Any(ChartEnabled);
        bool predict=sampling&&drives.Any(MaskedWord);
        bool readonlyIm=mem?.ReadOnly==true;
        i.Transform(v.Transform);
        var join=ChartIndex();
        string where=src.Title(p);
        string row="";
        if(mem!=null){
            int address=ChartAddress(mem,page.Row);
            row=Array.IndexOf(F.MainRam,mem)>=0?"  /  行 "+(address>>2)+" · 字 "+address:"  /  字 "+address;
            where=mem.ReadOnly?"IM 装载位":mem.Part.Parent.Name=="DM"?"私有 DM":"主存  B"+Array.IndexOf(F.MainRam,mem);
            if(hit){
                int k=0;
                foreach(int step in new[]{-1,0,1}){
                    var rect=new Rect(616+k*64,18,59,30);
                    bool on=step==0&&page.Row==null;
                    i.Rect(rect.X,rect.Y,rect.Width,rect.Height,on?"#173931":HoverQuad(i,v,rect)?Lift:Pane,5,on?Mint:Line2);
                    i.T(step==0?"跟随":step<0?"上一字":"下一字",rect.X+29,rect.Y+5,13.2,on?Mint:Sub,true,0,55,.5);
                    QuadZone(i,v,rect,"map-row-"+step,()=>ChartRow(s,mem,step),"只改变观察的存储字");k++;
                }
            }
        }else if(p.Parent.Owner is {} parent&&Book[parent.Parent].Word.TryGetValue(parent,out int reg))
            where=$"{Asm.R(reg)}    R{reg}  /  {where}";
        i.T(where+row+"    ·    "+bus.Length+" 位",18,12,18.4,Bright,true,0,385);
        if(mem!=null){
            string port=ChartValue(s,mem.Address)?.ToString()??"—";bool pin=page.Row.HasValue;
            i.T((pin?"已锁定":"跟随中")+"   ·   地址线 "+port,604,19,13.7,pin?MapPick:Sub,true,0,207,1);
        }
        i.T("当前  "+ChartText(s,bus),18,47,17,MapData,true,1,225);
        string summary=receipt?$"C{edge!.Cycle} ↑  沿前 {Hex(previous)}":predict?"预测后核对写入":sampling?"下个上升沿  "+CircuitBook.Format(Fabric.Read(bus,F.Preview),bus.Length):
            readonlyIm?"实际串行装载链":C.End?"程序结束，已停止采样":MapTransient?"SDF / δ 传播样本":"组合逻辑输出";
        i.T(summary,258,47,16,writes?MapWrite:Sub,true,1,320);
        if(mem==null)i.T(receipt?"已写入":predict?"观察当前 Q":sampling?writes?"写使能有效":"保持":p.Name=="Multiplexer"?ChartMux(s,p):"按输出位展开",805,20,15,writes?MapWrite:Sub,true,0,320,1);
        if(receipt){
            int countChanged=System.Numerics.BitOperations.PopCount(previous^F.Word(bus));
            i.T($"实际 {countChanged} 位翻转",805,48,14,MapClock,true,0,194,1);
        }else if(sampling&&!predict){
            int flips=bus.Count(n=>F.Values[n]!=F.Preview[n]);
            i.T($"预计 {flips} 位改变",805,48,14,Sub,true,0,194,1);
        }
        i.L(18,85,808,85,Line2);
        int count=Math.Min(bus.Length,32);
        for(int bit=0;bit<count;bit++){
            int id=bit,n=bus[bit];var r=ChartBitBox(id);
            bool picked=page.Bit==bit;
            bool over=hit&&HoverQuad(i,v,r);
            uint priorBit=previous>>bit&1;
            bool flipped=receipt?priorBit!=F.Values[n]:ChartFlips(s,[n])>0;
            bool next=sampling&&!predict&&F.Values[n]!=F.Preview[n];
            bool enabled=sampling&&ChartEnabled(n);
            int u=drives[bit];int item=u>=0?join?.Main(u)??-1:join?.Memory(n)??-1;
            uint? value=ChartValue(s,[n]);
            string color=picked?MapPick:over?Bright:next?MapWrite:value==1?MapData:flipped?MapClock:Sub;
            string fill=picked?"#352F20":over?Lift:next?"#29233D":value==1?"#10322D":"#12212F";
            i.Rect(r.X,r.Y,r.Width,r.Height,fill,5,picked||next||over?color:enabled?"#493D62":"#263C4D",picked?2.2:1.1);
            i.T("b"+bit.ToString("D2"),r.X+8,r.Y+4,13.1,picked?MapPick:Sub,true,1);
            if(flipped)i.Circle(r.Right-12,r.Y+12,3.3,"",MapClock,1.5);
            if(enabled)i.Circle(r.Right-(flipped?24:12),r.Y+12,3.4,MapWrite);
            string inner=value?.ToString()??"—";
            if(next)inner+=" → "+F.Preview[n];
            if(receipt&&flipped)inner=priorBit+" → "+inner;
            i.T(inner,r.X+r.Width/2,r.Y+21,next?22:25,color,true,1,r.Width-7,.5);
            if(item<0)i.L(r.X+7,r.Bottom-5,r.Right-7,r.Bottom-5,Alpha(Gold,.55));
            if(hit)ChartZone(i,s,v,r,"bit-"+bit,()=>ChartPickBit(s,page,p,id,false),
                $"bit {bit}    {src.Name(bus)}    {inner}\n"+(item>=0?join!.Die.Chips[item].Name+"   ·   "+join.Mapping(u,item):"当前芯片没有独立映射")+
                "\n双击查看此位的实现",()=>ChartPickBit(s,page,p,id,true),3);
        }
        if(count<25){
            string detail=p.Name=="Multiplexer"?ChartMux(s,p):sampling?"D 端在上升沿同时采样":readonlyIm?"行号来自底版寻址线":"点击目标位查看驱动门及接收端";
            i.T(detail,21,128,19,Sub,true,0,741);
        }
        if(receipt){
            i.Circle(24,427,4,"",MapClock,1.7);i.T("本沿翻转     沿前 → 沿后",36,416,13.8,Sub);
        }else{
            i.Circle(24,427,4,MapWrite);i.T("将写入",36,416,13.8,Sub);
            i.Circle(126,427,4,"",MapClock,1.7);i.T("与上一样本不同",138,416,13.8,Sub);
        }
        var chosen=page.Bit>=0&&page.Bit<bus.Length?page.Bit:-1;
        string advice=chosen>=0?$"bit {chosen}    ·    "+(page.Place>=0&&join!=null?join.Die.Chips[page.Place].Name+"  "+join.Mapping(page.Gate,page.Place):"当前版图无精确对应"):
            "单击定位实体，双击展开此位";
        i.T(advice,807,415,14.2,chosen>=0?MapPick:Sub,true,0,508,1);
        i.Pop();
    }
}

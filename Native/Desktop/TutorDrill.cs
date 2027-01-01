namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Resolve every click against the currently drawn original or the verified placed
    // instance. No transistor id, transformed coordinates or screenshots are baked in.
    Part TutorGrf=>F.Cpu.Sub("GRF-32");
    Part TutorWord=>Book[TutorGrf.Child!].Word.Single(x=>x.Value==8).Key;
    Part TutorRegister=>TutorWord.Child!.Parts.Single(x=>x.Name=="Register");
    bool AtFirstWrite=>!C.Isolated&&!C.Piped&&!C.Extended&&C.Cycle==1&&C.Scope==4&&C.Retired==0&&
        C.WriteReg==8&&C.WriteData==32&&F.Gpr(8)==0&&quad?.Diagram==true&&area==Area.Cpu;
    bool AtTutorMux=>AtFirstWrite&&Atlas.Here.Kind==ChartKind.Cell&&Atlas.Here.Gate==RegisterGate(8,5)&&
        ChartIndex()?.Loop(Atlas.Here.Gate) is {} loop&&Atlas.Here.Place==loop.Mux&&quad!.Inside.Cell==loop.Mux;
    bool AtTutorMos=>AtTutorMux&&Atlas.Here.Index==1&&quad!.Inside.Mos==1&&
        quad.Inside.DeviceId==quad.Main.DeviceId&&quad.Inside.DeviceId==quad.Outside.DeviceId&&
        quad.Inside.Chip is {} place&&place.M.Mos.Length>1&&place.M.Mos[1].Gate==Atlas.Here.Node;
    Zone? DrillTarget(string id){
        if(!AtFirstWrite)return null;
        var part=id switch{"drill-grf"=>TutorGrf,"drill-word"=>TutorWord,"drill-register"=>TutorRegister,_=>null};
        if(part!=null){
            if(Atlas.Here.Block!=part.Parent||Atlas.Here.Kind!=ChartKind.Sheet)return null;
            return scene.Zones.LastOrDefault(z=>z.Key=="map-caption-"+part.Id&&z.DoubleClick!=null)??
                   scene.Zones.LastOrDefault(z=>z.Key=="map-part-"+part.Id&&z.DoubleClick!=null);
        }
        string key=id switch{
            "drill-bit"=>"map-bit-5","drill-mux"=>"map-ff-mux","drill-mos"=>"map-channel-1",
            "drill-view"=>"map-physical",_=>""
        };
        return scene.Zones.LastOrDefault(z=>z.Key==key);
    }
    void ActivateDrill(string id){
        if(DrillTarget(id) is not {} zone)return;
        if(id is "drill-mos" or "drill-view")zone.Action();
        else zone.DoubleClick?.Invoke();
    }
    TutorLesson TransistorLesson()=>new("drill","从 GRF 到一只管","用第一条 addiu 的 32 找到 $t0 第 5 位，沿反馈选择器进入真实 MOS 栅区。",
        Mode.Single,0,4,TutorOriginal,
        new("drill-grf","双击原图里的 GRF 寄存器堆","停在第 1 拍的 WB，$t0 即将写入 32。双击框内的元件或名称可以进入子电路。","已经进入 GRF。上方面包屑记录刚才的位置，时钟仍留在 C1。",
            ()=>AtFirstWrite&&Atlas.Here.Block==TutorGrf.Child,()=>ActivateDrill("drill-grf")),
        new("drill-word","双击 R8，也就是 $t0","R8 是第 8 号寄存器。打开它就能看到 32 位数据的写入端、读取端和存储元件。","R8 里可以检查写入和存储。当前值仍为 0，待写入的是 32。",
            ()=>AtFirstWrite&&Atlas.Here.Block==TutorWord.Child,()=>ActivateDrill("drill-word")),
        new("drill-register","双击框内的 Register","这是 32 位存储元件。展开后可以单独检查每一位。","位号从 0 开始。32 = 2 的 5 次方，这次要由 0 写成 1 的是第 5 位。",
            ()=>AtFirstWrite&&Atlas.Here.Kind==ChartKind.Bits&&Atlas.Here.Entrance==TutorRegister,()=>ActivateDrill("drill-register")),
        new("drill-bit","双击第 5 位，找反馈回路","单击可以读一位，双击继续展开。留意触发器 Q 怎样回到选择器。","已由寄存器位定位到真实的触发器和写使能 MUX。保持时可选回原来的 Q。",
            ()=>AtFirstWrite&&Atlas.Here.Kind==ChartKind.Logic&&Atlas.Here.Gate==RegisterGate(8,5)&&
                ChartIndex()?.Loop(Atlas.Here.Gate)!=null,()=>ActivateDrill("drill-bit")),
        new("drill-mux","双击 MUX，进入标准单元","框中是控制写入或保持的选择器。走入对应单元看它内部的开关连接。","这张 CMOS 图来自该单元实际器件连接。看栅极判断开关状态，沿源漏查通路。",
            ()=>AtTutorMux&&Atlas.Here.Network,()=>ActivateDrill("drill-mux")),
        new("drill-mos","单击框内的晶体管","先选择一只管，查看管号、栅极 G、源 S、漏 D 和体端 B。","已经按同一单元和管号定位。选中一只管并不能说明它正在驱动输出。",
            ()=>AtTutorMos&&space==SpaceMode.Lead,()=>ActivateDrill("drill-mos")),
        new("drill-view","点「到第四层」，在版图找同一只管","左边保留器件网络，右边查看真实栅区。对照两侧的 T 管号。","逻辑单元和版图选中的是同一只管。从顶层走到这里，仍是 C1 沿前，$t0 还没有写入。",
            ()=>AtTutorMos&&space==SpaceMode.Pair&&leftPair==3&&rightPair==4&&HasVolume,()=>ActivateDrill("drill-view")));
}

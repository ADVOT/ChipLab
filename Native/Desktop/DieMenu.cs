using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Only the two complete CPU implementations and the LRU use the main
    // chamber. Cutouts are separately placed and routed, with their own IDs.
    string macro="";
    bool preferChip=true;
    string ChipKey=>C.Piped?"mx5":"mx1";
    bool HasChip=>C.Extended&&File.Exists(Optics.FileName(ChipKey));
    bool FullChip=>preferChip&&HasChip&&area==Area.Cpu&&macro=="";
    void OpenWhole(int index=-1)=>OpenMacro(ChipKey,0,index);
    int ramBank;
    Die? bankGeometry;
    string MacroName=>macro switch{
        "bank"=>"主存  B"+ramBank,
        "adder"=>"32 位加法器",
        "alu"=>"ALU",
        "grf"=>"寄存器堆",
        _=>area==Area.Cache?"LRU 核心":C.Piped?"流水线核":"单周期核"
    };
    string ScopeKey=>macro=="bank"?"bank"+ramBank:DieId;
    bool HasBank=>File.Exists(Optics.FileName("bank"));
    int WhichBank(int cell){
        if(!OutsideDie(cell))return -1;
        var part=F.Owner(cell);
        for(int n=0;n<4;n++){
            var q=F.MainRam[n].Part;
            if(part==q||part.Name=="Multiplexer"&&part.Pins[0].SequenceEqual(q.Port(0)))return n;
        }
        return -1;
    }
    void OpenMacro(string id,int bank=0,int target=-1){
        Stop();CloseSheet();
        if(id is "mx1" or "mx5"&&(!HasChip||id!=ChipKey)){Notify("请切到对应的系统核后再打开整片版图");return;}
        if(id=="bank"&&(bank is <0 or >3||!C.Linked)){Notify("先接通联机主存，才能观察存储体");return;}
        if(id is "adder" or "alu" or "grf" && (C.Mode!=Mode.Single||C.Extended)){Notify("这三份独立版图从单周期底版导出");return;}
        if(!File.Exists(Optics.FileName(id))){Notify("本机暂缺 "+id+" 版图索引");return;}
        var dest=id is "cache" or "bank"?Area.Cache:Area.Cpu;
        bool changed=C.Extended&&dest==Area.Cpu&&(id==ChipKey)!=preferChip;
        if(C.Extended&&dest==Area.Cpu)preferChip=id==ChipKey;
        string cut=id is "cpu" or "pipe" or "corex" or "pipex" or "mx1" or "mx5" or "cache"?"":id;
        if(changed||dest!=area||tier!=4||macro!=cut||cut=="bank"&&ramBank!=bank)
            ChangeView(dest,4,reset:false,cut:cut,bank:bank);
        var m=BindLayout();if(m==null)return;
        idealView=false;following=true;m.AutoPick=true;m.LayerMenu=false;
        m.Select(-1);m.Reset();m.Wave=null;
        if(target>=0){
            int a=LayoutCell(m,target);
            if(a>=0){EnterMicro(a);return;}
            Notify("这个门在独立版图中被常量折叠或移除。");
        }
        SetToolbar();Sync();
    }
    void DieMenu(){
        var p=Sheet("切换版图","各版图独立做过综合与布局布线。单元坐标和 T 编号只对当前版图有效。切换时保留程序和当前时钟。",690,720);
        void Link(string name,string id,string note,int bank=0){
            if(!File.Exists(Optics.FileName(id)))return;
            SheetLink(p,name,note,()=>OpenMacro(id,bank),DieId==id&&(id!="bank"||ramBank==bank));
        }
        if(HasChip){SectionLabel(p,"片内互连");Link("整片系统    /    "+ChipKey.ToUpperInvariant(),ChipKey,"一份完整 GDS。处理器、CP0、两路 TLB、四路 Cache 与 4 KiB 触发器主存共享时钟和物理布线。");}
        SectionLabel(p,"独立模块");
        if(!C.Isolated)Link(C.Piped?"五级流水线 CPU":"单周期 CPU",SourceId,"控制器、寄存器、运算通路、指存和 DM 在一块连续的版图上。");
        Link("四路 LRU Cache","cache",C.Linked?"与当前请求连接，含标签、数据、替换逻辑及计数器。":"当前选择了原 DM，缓存读写使能为零。");
        if(C.Linked&&HasBank){
            SectionLabel(p,"主存  /  四个存储体共用一份物理设计");
            for(int b=0;b<4;b++){
                var mem=F.MainRam[b];
                Link($"Bank {b}   ·   256 × 32 位","bank",$"字节地址 [3:2] = {Asm.Bits((uint)b,2)}    ·    当前物理行 {F.Word(mem.Address)>>2}    ·    WE = {F.Values[mem.Part.Input(6)]}",b);
            }
        }
        if(C.Mode==Mode.Single&&!C.Extended){
            SectionLabel(p,"单周期底版  /  独立实现的子电路");
            Link("32 位串行进位加法器","adder","取自 ALU 内部的 Adder，使用这一拍的两个操作数和输入进位。");
            Link("32 位 ALU","alu","底版运算、选择树与分支判断。");
            Link("通用寄存器堆","grf","31 × 32 个可写状态位，三读双写。零寄存器用常量实现。");
        }else p.Children.Add(Para("切到基础核的单周期模式，可对照加法器、ALU 和寄存器堆的独立实现。",12.5,Dim));
    }
    void MacroInspector(Micro m){
        if(macro=="bank"){
            var mem=F.MainRam[ramBank];int raw=(int)F.Word(mem.Address);
            Pair("物理行 / 底版行",$"{raw>>2} / {raw}",Ice);
            Pair("写使能",F.Values[mem.Part.Input(6)].ToString(),Gold);
            Pair("当前返回值",Hex(F.Word(F.Cache.Child("RAM").Pin((ramBank+1).ToString()))),Mint);
            if(m.Cell>=0&&m.S.Qwire[m.Cell]>=0){
                int wire=m.S.Qwire[m.Cell];
                int row=Array.FindIndex(mem.Rows,r=>Array.IndexOf(r,wire)>=0);
                if(row>=0)Pair("选中字节地址",Hex((uint)row*4,3)+"  /  bit "+Array.IndexOf(mem.Rows[row],wire),Gold);
            }
            Dual("返回主存阵列","切换版图",()=>ChangeView(Area.Ram),DieMenu);
        }else if(macro!=""){
            int focus=m.Cell<0?-1:m.S.UnitOf[m.Cell];
            Dual("整核内定位","切换版图",()=>OpenMacro(SourceId,0,focus),DieMenu);
        }else if(HasChip){
            int focus=m.Cell<0?-1:m.S.UnitOf[m.Cell];
            if(FullChip)Dual("独立模块","切换版图",()=>OpenMacro(focus>=0&&InCache(F.Owner(focus))?"cache":SourceId,0,focus),DieMenu);
            else Dual("整片定位","切换版图",()=>OpenWhole(focus),DieMenu);
        }else Op("切换版图",DieMenu,"CPU");
    }
}

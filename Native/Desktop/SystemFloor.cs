namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void DrawSystem(Ink i){
        var s=F.SystemBus!;
        uint V(string n)=>F.Sys(n);
        bool lookup=V("tlb_lookup")!=0;
        int miss=lookup?(V("tlb_miss")!=0?1:V("tlb_invalid")!=0?2:V("tlb_mod")!=0?3:0):-1;
        string state=miss switch{1=>"标签缺失",2=>"页面无效",3=>"禁止写入",0=>"地址命中",_=>V("vm")==0?"直通模式":"等待访问"};
        string op=Asm.Disassemble(V("issue_ir"),V("issue_pc"),true);
        bool valid=C.Slots[3].Valid&&C.Slots[3].InProgram;
        void LineOf(string name,double x,double y,double u,double v){
            int m=Flow.ForBus(s[name]);
            bool lit=Flow.Live(m);string tint=lit?Light(m):"#40566C";
            if(lit)i.L(x,y,u,v,Alpha(tint,.16),10);
            i.L(x,y,u,v,tint,lit?3:1.75);
            Vector dir=new(u-x,v-y);dir.Normalize();var n=new Vector(-dir.Y,dir.X);Point at=new(u,v);
            i.Poly([at,at-9*dir+5*n,at-9*dir-5*n],tint);
        }
        void BoxFor(string name,string title,string code,Rect rect,string color,bool important){
            var p=s.Section(name);double x=rect.Left,y=rect.Top;
            bool over=i.Over(Map(rect));bool picked=p==selected;
            string outline=picked?Bright:important||over?color:"#33495E";
            i.Rect(x+1,y+4,rect.Width,rect.Height,"#51040A10",10);
            i.Rect(x,y,rect.Width,rect.Height,important?Alpha(color,.112):"#131F2C",9,outline,picked?2.7:important?2:1.4);
            i.Rect(x+14,y+16,5,20,important?color:Alpha(color,.65),2);
            i.T(code,x+29,y+10,20,color,true,1,rect.Width*.53);
            i.T(title,rect.Right-15,y+13,16.8,important?Bright:Sub,true,0,rect.Width*.49,1);
            Attach(i,rect,"sys-"+name,()=>SelectPart(p),SystemHelp(name)+"\n双击查看这里的门电路",()=>GateMap(p));
        }
        void Signal(string key,string label,string value,double x,double y,double w,string tint=Bright){
            var rect=new Rect(x,y,w,27);
            if(i.Over(Map(rect)))i.Rect(x,y-1,w,28,Lift,4);
            i.T(label,x+2,y+1,16.6,Sub,false,1,w*.44);
            i.T(value,x+w-2,y+1,17.4,tint,true,1,w*.65,1);
            Attach(i,rect,"sys-pin-"+key,()=>InspectSignal(key),key+"  ·  "+Asm.Bits(V(key),s[key].Length)+"\n点击按位查看信号路由");
        }
        LineOf("issue_ir",300,74,334,74);LineOf("trap",606,74,640,74);
        LineOf("eret",140,139,140,176);LineOf("exception",480,139,480,176);
        LineOf("interrupt",300,258,334,258);LineOf("epc",606,198,690,139);
        LineOf("entry_hi",473,342,473,384);LineOf("vaddr",805,384,805,342);
        LineOf("tlb_way",606,511,640,511);
        BoxFor("PrivDecode","系统译码",C.Piped?"MEM":"IR",new(8,8,292,131),Ice,valid);
        i.T(valid?op:"—",23,55,18.5,Bright,true,1,265);
        Signal("issue_pc","PC",valid?Hex(V("issue_pc")):"—",21,94,266,Ice);
        BoxFor("Exceptions","异常检测","EXC",new(334,8,272,131),Gold,V("exception")!=0);
        i.T(V("exception")==1?Asm.FaultName(V("fault_code")):"本拍无同步异常",350,55,17.8,V("exception")==1?Gold:Sub,true,0,241);
        Signal("badvaddr","BadVA",Hex(V("badvaddr")),349,94,242);
        BoxFor("Retirement","提交与重定向","WB",new(640,8,332,131),Mint,C.Committing||C.Flush);
        string wb=C.Committing?(C.WriteReg>0?Asm.R(C.WriteReg)+" ← "+Hex(C.WriteData):"提交 "+C.Slots[4].Op):"本拍无提交";
        i.T(wb,655,54,19,C.Committing?Mint:Dim,true,1,294);
        Signal("next_pc","Next PC",C.Held?Hex(F.Pc):Hex(V("next_pc")),654,94,302,C.Flush?Gold:Bright);
        BoxFor("Interrupts","中断仲裁","IRQ",new(8,176,292,166),Lilac,V("ip")!=0||V("irq_pulse")!=0||V("hw_irq")!=0);
        i.T("IP",21,241,16,Sub,true,1);i.T("IM",21,268,16,Sub,true,1);
        for(int k=0;k<6;k++){
            int j=5-k;double x=64+38*k;
            bool req=((V("ip")|V("hw_irq"))>>j&1)!=0||V("irq_pulse")!=0&&(V("timer_irq")>>j&1)!=0;
            bool enabled=(V("im")>>j&1)!=0;
            i.T((j+2).ToString(),x+12,218,15.6,req?Gold:Dim,true,1,35,.5);
            i.Rect(x,244,25,17,req?Gold:Lift,3);i.Rect(x,271,25,17,enabled?Alpha(Lilac,.81):Lift,3);
        }
        i.T($"IE {V("ie")}   EXL {V("exl")}    "+(V("interrupt")==1?"受理":"等待"),23,303,17,V("interrupt")!=0?Gold:Sub,true,1,260);
        BoxFor("CP0","系统控制","CP0",new(334,176,272,166),Lilac,V("priv")!=0||V("trap")!=0||V("exl")!=0);
        Signal("status","Status",Hex(V("status")),349,222,242,Lilac);
        Signal("cause","Cause",Hex(V("cause")),349,259,242,Gold);
        Signal("epc","EPC",Hex(V("epc")),349,296,242,Ice);
        // Bus occupies the tall right hand column. All values come from the
        // actual accepted or pending transaction, never the previous hit.
        BoxFor("DataBus","握手总线","BUS",new(640,176,332,166),Gold,V("bus_valid")!=0);
        Signal("bus_valid","Valid",V("bus_valid").ToString(),655,222,300,V("bus_valid")!=0?Mint:Dim);
        Signal("bus_ready","Ready",V("bus_ready").ToString(),655,255,300,V("bus_ready")!=0?Mint:Dim);
        i.T(C.Held?$"等待   {V("bus_count")} / {V("bus_wait")}":V("bus_accept")==1?"本沿接受一次":"没有有效传送",655,296,18,C.Held?Gold:Sub,true);
        BoxFor("DTLB","4 组 × 2 路   /   页长 256 B","D-TLB",new(8,384,598,272),Mint,lookup);
        string[] columns=["组 / 路","VPN","ASID","PFN","D V G","替换"];
        double[] xs=[24,143,279,366,438,538];
        for(int k=0;k<6;k++)i.T(columns[k],xs[k],428,15,Dim,true,1);
        for(int j=0;j<8;j++){
            int group=j/2,way=j%2,index=group+way*4;
            var q=s["slot"+index];var tag=F.Word(q[..32]);bool present=F.Values[q[39]]!=0;
            bool hit=lookup&&V("tlb_set")==group&&V("match"+way)!=0;
            var rect=new Rect(18,451+j*24.7,578,24.5);
            string color=hit?Mint:present?Bright:Dim;
            if(hit||i.Over(Map(rect))||group%2==0)i.Rect(rect.X,rect.Y,rect.Width,rect.Height,hit?Alpha(Mint,.17):i.Over(Map(rect))?Lift:Alpha(Ice,.047),3);
            string[] vals=[$"{group}  /  {way}",present?(tag>>8).ToString("X6"):"······",present?(tag&255).ToString("X2"):"··",
                present?F.Word(q[35..39]).ToString("X1"):"·",present?$"{F.Values[q[34]]} {F.Values[q[33]]} {F.Values[q[32]]}":"· · ·",
                present&&((V("tlb_lru")>>group)&1)==way?"LRU":""];
            for(int k=0;k<6;k++)i.T(vals[k],xs[k],rect.Y+1,16.4,k==5?Gold:color,hit,1);
            Attach(i,rect,"entry"+index,()=>InspectSignal("slot"+index),$"Index = {index}   {group} 组 {way} 路，点击逐位追踪到寄存器");
        }
        // Address probes are located at real CPU / cache port boundaries.
        var plate=new Rect(640,384,332,272);
        i.Rect(plate.X,plate.Y,plate.Width,plate.Height,"#111F2C",9,"#33495E",1.5);
        i.T("VA → PA",656,396,19.5,Mint,true,1);
        i.T(state,956,398,17,miss>0?Gold:Sub,true,0,152,1);
        bool address=V("bus_valid")==1||lookup||V("bad_data")!=0;
        Signal("vaddr","VA",address?Hex(V("vaddr")):"—",655,447,300,Ice);
        Signal("entry_hi","EntryHi",Hex(V("entry_hi")),655,485,300);
        Signal("entry_lo","EntryLo",Hex(V("entry_lo")),655,523,300);
        i.L(656,563,956,563,Line2);
        i.T("PA",656,577,18,Sub,true,1);
        i.T(V("bus_valid")==1?Hex(C.Memory.Address,3):"—",956,574,23,Bright,true,1,212,1);
        i.T(C.Memory.Active?$"Cache   {C.Memory.Op}    /    {CacheStatus}    →":C.Held?"等待 Ready，Cache 保持":"进入 Cache 视图    →",656,613,17.5,Mint,true);
        Attach(i,new(650,565,312,86),"system-cache",()=>ChangeView(Area.Cache,2),"跟踪物理地址到 Cache 的组和路");
    }
}

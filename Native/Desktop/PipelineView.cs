namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void PipelineFloor(Ink i){
        var cpu=F.Cpu;
        const double first=14,stride=209,tileW=185;
        double X(int k)=>first+k*stride;
        bool Good(int k)=>C.Slots[k].Valid&&C.Slots[k].InProgram;
        bool Is(string key)=>F.Bus(key)==1;
        string Bit(string key)=>F.Bus(key).ToString();
        string Word(string key)=>Hex(F.Bus(key));
        Part Named(string name)=>cpu.SignalPart(name);
        void Bus(string signal,bool on,string ink,params double[] xy){
            var pts=new Point[xy.Length/2];
            for(int k=0;k<pts.Length;k++)pts[k]=new Point(xy[k*2],xy[k*2+1]);
            if(on)i.Poly(pts,"",Alpha(ink,.19),11,false);
            string c=on?ink:"#34495C";i.Poly(pts,"",c,on?3.2:1.9,false);
            var last=pts[^1]-pts[^2];last.Normalize();var nn=new Vector(-last.Y,last.X);
            i.Poly([pts[^1],pts[^1]-last*10+nn*5,pts[^1]-last*10-nn*5],c);
            for(int j=0;j<pts.Length-1;j++){
                var rect=new Rect(pts[j],pts[j+1]);rect.Inflate(4,4);
                Attach(i,rect,"line-"+signal+"-"+j,()=>SelectPart(Named(signal)),signal+"  =  "+BusText(cpu.Signal(signal)));
            }
        }
        void Tile(int stage,int row,Part part,string name,string val,bool used,bool alert=false,string? signal=null){
            double x=X(stage),y=129+row*109;
            var r=new Rect(x,y,tileW,86);
            string ink=alert?Gold:StageColors[stage];
            bool chosen=selected==part;
            i.Rect(x,y,tileW,r.Height,used?Alpha(ink,.109):"#14202D",9,chosen?Bright:used||i.Over(Map(r))?ink:"#34485A",chosen?2.8:1.8);
            i.T(name,x+13,y+12,18.5,used?ink:Sub,true,0,tileW-23);
            i.T(val,x+13,y+47,18.8,used?Bright:Dim,true,1,tileW-23);
            if(used)i.Circle(x+tileW-13,y+14,3.5,ink);
            Attach(i,r,"block"+part.Id,()=>SelectPart(part),name+"   ·   "+part.Title+"\n双击进入元件电路",()=>{
                if(signal!=null)LocateSignal(cpu,signal);
                else if(part.Child!=null)Enter(part.Child!);
                else Enter(cpu,part);
            });
        }
        string[] names=["取指","译码","执行","访存","写回"];
        for(int k=0;k<5;k++){
            int stage=k;var s=C.Slots[k];var x=X(k);
            var col=Good(k)?StageColors[k]:Dim;
            bool focus=k==C.Scope;
            var plate=new Rect(x,6,tileW,72);
            i.Rect(x,6,tileW,72,focus||i.Over(Map(plate))?Alpha(col,.19):"#172433",8,focus?col:Line2,focus?2.3:1.1);
            i.T(Computer.Stages[k]+"   "+names[k],x+12,13,19,col,true,0);
            i.T(Good(k)?s.Address+"  "+s.Op:s.Valid?"区间外":"气泡",x+13,44,17.7,Good(k)?Bright:Dim,false,1,tileW-20);
            Attach(i,plate,"station"+stage,()=>FocusStage(stage),Good(k)?s.Label:"当前没有有效指令",()=>Track(stage));
            if(k<4){
                string valid="DEMW"[k]+"_V";
                double colX=x+tileW+12;
                for(double y=123;y<433;y+=9)i.L(colX,y,colX,y+5,Alpha(StageColors[k+1],.27),1.2);
                i.Circle(colX,42,5,Is(valid)?StageColors[k+1]:Dim);
            }
        }
        var ctl=cpu.Sub("Controller");var grf=cpu.Sub("GRF-32");var alu=cpu.Sub("ALU");
        var jump=cpu.Sub("NPC");var dm=cpu.Sub("DM");bool early=Is("D_Early")&&Good(1);
        int exKind=Asm.CorePath(C.Slots[2].Ir,C.Extended);bool usesEx=Good(2)&&exKind is >=1 and <=7;
        bool bypass=Is("WM_Bypass"),ma=Is("FM_A")||Is("FM_B"),wa=Is("FW_A")||Is("FW_B");
        bool dmId=Is("DM_FwdA")||Is("DM_FwdB");
        Bus("F_NPC",C.Flush,Lilac,236,392,213,392,213,101,108,101,108,129);
        Bus("PC",Good(0),Ice,106,215,106,238);
        Bus("Instr",Good(0)&&!C.Stall&&!C.Flush,Ice,199,276,211,276,211,170,223,170);
        Bus("D_IR",Good(1),Lilac,315,215,315,238);
        Bus("D_A",Good(1)&&Is("D_UseA")&&!C.Stall,Lilac,408,269,432,269);
        Bus("D_CA",early,Lilac,308,324,308,347);
        Bus("E_ALU",usesEx,Mint,617,276,641,276);
        Bus("M_Value",Good(3)&&Is("M_RegWr"),Gold,826,275,850,275);
        Bus("RegData",C.Writing&&C.WriteReg>0,StageColors[4],941,324,941,454,265,454,265,324);
        Bus("M_Result",Good(3)&&Is("M_Bypass")&&(ma||early&&dmId),Gold,736,324,736,474,493,474,493,324);
        Bus("RegData",Good(4)&&wa&&Good(2),"#A5DC92",946,324,946,495,560,495,560,324);
        Bus("M_WD",bypass,Gold,849,281,837,281,837,390,825,390);
        Tile(0,0,cpu.Sub("PC"),"PC",Hex(F.Pc,4),Good(0),C.Stall);
        Tile(0,1,cpu.Sub("IM"),"IM",Word("Instr"),Good(0),C.Flush);
        Tile(0,2,Named("F_EN"),"IF / ID 使能",C.Held?"等总线 · 保持":C.Decision.Redirect?"重定向":Is("F_EN")?"1   前进":"0   保持",Good(0),C.Stall,"F_EN");
        Tile(1,0,ctl,"控制器","type "+F.Bus("D_Type"),Good(1));
        Tile(1,1,grf,"GRF 读口 A",Word("D_A"),Good(1)&&Is("D_UseA"));
        Tile(1,2,jump,"比较与 NPC",!Good(1)?"—":C.Held?"总线等待":C.Decision.Redirect?Hex(F.Sys("next_pc"),4):C.Stall&&early?"等待数据":C.Flush?Hex(F.Bus("D_Target"),4):"顺序",Good(1),C.Flush||early&&C.Stall);
        Tile(2,0,Named("E_FA"),"前递 A",Word("E_FA"),Good(2)&&exKind is >=1 and <=7 and not 5,false,"E_FA");
        Tile(2,1,alu,"ALU",usesEx?Word("E_ALU"):"—",usesEx);
        Tile(2,2,Named("E_OpB"),"操作数 B",Word("E_OpB"),usesEx,false,"E_OpB");
        Tile(3,0,Named("M_ALU"),"访存地址",C.Memory.Active?Word("M_ALU"):"—",C.Memory.Active,false,"M_ALU");
        Tile(3,1,dm,C.Linked?"DM / Cache":"DM",C.Memory.Reading?Hex(C.CurrentData):C.Memory.Writing?Word("M_WD"):"—",C.Memory.Active);
        Tile(3,2,Named("WM_Bypass"),"写数据旁路",bypass?"WB → MEM":"直通",C.Memory.Writing,bypass,"WM_Bypass");
        var end=C.Observe();
        Tile(4,0,Named("W_Dest"),"目的寄存器",end.RegisterWrite?Asm.R(end.Destination):end.ZeroWrite?"R0 忽略":"—",end.RegisterWrite,false,"W_Dest");
        Tile(4,1,Named("RegData"),"写回值",end.RegisterWrite?Hex(end.Data):"—",end.RegisterWrite,false,"RegData");
        Tile(4,2,Named("RegWrite"),C.Extended?"原 WE  /  wb_we":"RegWrite",Bit("RegWrite")+(C.Extended?"  /  "+F.Sys("wb_we"):""),end.RegisterWrite,false,"RegWrite");
        string[] indicators=["Stall","Flush","M → EX","W → EX","M → ID","W → ID"];
        string[] signals=["Stall","Flush",Is("FM_A")?"FM_A":"FM_B",Is("FW_A")?"FW_A":"FW_B",Is("DM_FwdA")?"DM_FwdA":"DM_FwdB",Is("D_WA")?"D_WA":"D_WB"];
        bool[] enabled=[C.Stall,C.Flush,Good(2)&&ma,Good(2)&&((Is("FW_A")&&!Is("FM_A"))||(Is("FW_B")&&!Is("FM_B"))),early&&dmId,Good(1)&&(Is("D_WA")||Is("D_WB"))];
        for(int k=0;k<6;k++){
            var r=new Rect(14+173*k,530,159,58);string sig=signals[k];
            string tint=k<2?Gold:Mint;
            i.Rect(r.X,r.Y,r.Width,r.Height,enabled[k]?Alpha(tint,.12):"#14202D",8,enabled[k]?tint:i.Over(Map(r))?Sub:Line2,1.38);
            i.T(indicators[k],r.X+12,r.Y+16,17.8,enabled[k]?tint:Sub,true,1);
            i.T(enabled[k]?"1":"0",r.Right-13,r.Y+16,18.5,enabled[k]?tint:Dim,true,1,0,1);
            if(C.Extended&&k<2){var name=k==0?"stall":"flush";Attach(i,r,"compare"+k,()=>InspectSignal(name),"系统控制 · "+name);continue;}
            Attach(i,r,"compare"+k,()=>SelectPart(Named(sig)),"查看 "+sig+" 的控制逻辑",()=>LocateSignal(cpu,sig));
        }
        i.Rect(14,611,1021,57,"#142431",8,Line2);
        string info=C.Held||end.Flow.Redirect?DecisionHint(end.Flow):C.Stall?F.Bus("WaitID")!=0?"ID 依赖尚未就绪    ·    保持 PC 与 IF/ID，向 EX 插入气泡":"加载后立即使用    ·    暂停一拍，等待 MEM 读出":
            C.Flush?"ID 确认转移    ·    仅冲刷 IF，下次取指 "+Hex(F.Bus("D_Target"),4):
            bypass?"WB → MEM    ·    存储数据在本级才用到，无需提前暂停":"五级共享同一上升沿    ·    彩色虚线为级间边界";
        i.T(info,32,626,18.2,C.Stall||C.Flush?Gold:bypass?Mint:Sub,true,0,980);
    }
}

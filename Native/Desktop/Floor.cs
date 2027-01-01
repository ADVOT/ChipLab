namespace ChipLab.Desktop;
public sealed partial class Shell
{
    string OpInfo(uint ir)=>(C.Extended?ExtraOpInfo(ir):null)??Asm.Type(ir) switch {
        1=>"addu   ·   两个寄存器相加，取和的低 32 位",
        2=>"subu   ·   rs 减去 rt，结果写入 rd",
        3=>"addiu   ·   立即数先符号扩展，再和 rs 相加",
        4=>"ori   ·   立即数零扩展，再与 rs 按位或",
        5=>"lui   ·   立即数放在高 16 位，低 16 位清零",
        6=>"lw   ·   基址加有符号偏移，读出 32 位字",
        7=>"sw   ·   基址加有符号偏移，把 rt 写到内存",
        8=>"beq   ·   相等则跳到 PC + 4 + (偏移 << 2)",
        9=>"bne   ·   不等则跳到 PC + 4 + (偏移 << 2)",
        10=>"j   ·   拼接 PC 高 4 位、目标字段和两个 0",
        11=>"jal   ·   跳转并把 PC + 4 写到 $ra",
        12=>"jr   ·   下一条指令地址取自 rs",
        13=>"jalr   ·   跳到 rs，把 PC + 4 写到 rd",_=>"空操作   ·   不写通用寄存器和数据存储器"
    };
    void MiniFloor(Ink i,bool live){
        void Pool(double x,double y,double w,double h,bool lit,string color,string label,int cells){
            string tint=lit?color:"#678D92";
            i.Rect(x,y,w,h,lit?Alpha(tint,.28):"#142D35",6,tint,lit?4:1.7);
            int cols=Math.Max(1,(int)(w/14));
            for(double yp=y+12;yp<y+h-37;yp+=11)for(int k=0;k<cols;k++){
                i.Rect(x+7+k*(w-12)/cols,yp,(w-13)/cols-2,6,(lit&&cells>0)?color:Alpha(tint,.44),.8);
                cells--;
            }
            i.T(label,x+w/2,y+h-34,22,lit?Bright:"#91ACAD",true,1,w-5,.5);
        }
        if(area==Area.Cpu){
            void Tile(string name,string label,double x,double y,double w,double h){
                var p=F.Cpu.Sub(name);
                var mask=Flow.Parts[p.Id];
                Pool(x,y,w,h,live&&Flow.Live(mask),Light(mask),label,Flow.Counts[p.Id]);
            }
            Tile("PC","PC",26,24,106,101);Tile("IM","IM",26,139,106,257);
            Tile("Controller","CTRL",150,24,239,101);Tile("NPC","NPC",405,24,163,101);
            Tile("GRF-32","GRF",150,139,239,144);Tile("EXT","EXT",150,297,108,99);
            Tile("ALU","ALU",274,297,115,99);Tile("DM",C.Linked?"MEM":"DM",405,139,163,257);
        }else{
            for(int set=0;set<4;set++){
                var ways=C.Ways(set);
                for(int way=0;way<4;way++){
                    bool on=live&&set==C.Set&&way==C.Way;
                    Pool(27+138*way,25+94*set,126,86,on,Gold,ways[way].Valid?$"T{ways[way].Tag:D2}":"—",on?32:0);
                }
            }
        }
    }
    void DrawFloor(Ink i){
        bool cpu=area==Area.Cpu;
        double h=SystemFloor?664:cpu?(C.Piped?676:584):622;
        var r=new Rect(10,49,i.W-20,Math.Max(40,i.H-92));
        SetMap(new(0,0,SystemFloor?980:cpu&&C.Piped?1050:870,h),r);
        i.Clip(r);i.Transform(MapMatrix());
        if(SystemFloor)DrawSystem(i);else if(cpu&&C.Piped)PipelineFloor(i);else if(cpu)CpuFloor(i);else CacheFloor(i);
        i.Pop();i.Pop();
        i.Rect(0,0,i.W,43,"#F00E1620");
        i.L(12,43,i.W-12,43,Line);
        string key=cpu?NowCaption():C.Memory.Active&&C.Linked?C.Memory.ToString():"等待地址";
        i.T(key,17,11,14.5,Bright,true,1,i.W-193);
        string note=cpu?(C.Extended?SystemBadge():C.Stall?"暂停一拍":C.Flush?"冲刷取指级":StageName):CacheStatus;
        i.T(note,i.W-18,11,13.5,cpu?C.Stall||C.Flush?Gold:StageColor(focusStage):Gold,true,0,0,1);
        i.L(12,i.H-36,i.W-12,i.H-36,Line);
        i.T(cpu?Story():C.Linked?C.Memory.Active?$"写直达  ·  写分配     /     命中 {C.Hits}   访问 {C.Total}     /     沿前值":"当前没有访存，点选任意组检查内容":"原版 DM 模式已旁路 Cache",16,i.H-27,12.6,Sub,false,0,i.W-33);
    }
    void CpuFloor(Ink i){
        var b=F.Cpu;
        var im=b.Sub("IM");var pc=b.Sub("PC");var alu=b.Sub("ALU");var ext=b.Sub("EXT");
        var grf=b.Sub("GRF-32");var dm=b.Sub("DM");var npc=b.Sub("NPC");var control=b.Sub("Controller");
        bool pipe=C.Piped;
        int[] Data(string name)=>b.Signal(name);
        void Wire(int[] nets,params double[] path){
            int mask=Flow.ForBus(nets);
            var pts=new Point[path.Length/2];
            for(int j=0;j<pts.Length;j++)pts[j]=new(path[2*j],path[2*j+1]);
            bool on=Flow.Live(mask);string tint=on?Light(mask):"#3D5267";
            if(on)i.Poly(pts,"",Alpha(tint,.165),11,false);
            i.Poly(pts,"",tint,on?3.4:2.1,false);
            Vector last=pts[^1]-pts[^2];last.Normalize();var cross=new Vector(-last.Y,last.X);
            i.Poly([pts[^1],pts[^1]-last*10+cross*5,pts[^1]-last*10-cross*5],tint);
        }
        void Tile(Part p,string title,string code,string value,double x,double y,double w,double h,int color){
            byte activity=Flow.Parts[p.Id];bool on=Flow.Live(activity);string glow=on?Light(activity):StageColors[color];
            bool pick=p==selected;var rect=new Rect(x,y,w,h);bool hover=i.Over(Map(rect));
            i.Rect(x+2,y+5,w,h,"#51020307",10);
            i.Rect(x,y,w,h,on?Alpha(glow,.112):"#14202D",9,pick?Bright:on||hover?glow:"#33475A",pick?2.8:on?2.1:1.6);
            string text=on?glow:Sub;
            i.Rect(x+13,y+13,5,22,on?glow:Alpha(glow,.56),2);
            i.T(code,x+27,y+9,20,text,true,1,w-46);
            i.T(title,x+15,y+41,16.5,Bright,true,0,w-26);
            if(on)i.Circle(x+w-18,y+23,4.4,glow);
            i.L(x+14,y+73,x+w-14,y+73,Alpha(text,.21),1.1);
            i.T(value,x+14,y+84,17.7,on?Bright:Sub,false,1,w-21);
            if(h>133)i.T(on?StageList(activity&Flow.VisibleMask):Dotted(F.CountMos(p))+" MOS",x+15,y+115,14.1,on?glow:Dim,false,1,w-26);
            Attach(i,rect,"block"+p.Id,()=>SelectPart(p),title+" · "+p.Title+"\n单击看数据，双击进入电路",()=>Enter(p.Child!));
        }
        // These are functional buses. Each highlight is keyed to an actual net,
        // including the instruction latch and the writeback forwarding input.
        Wire(Data("PC"),165,241,195,241);
        Wire(Data(pipe?"D_IR":"Instr"),352,233,381,233);
        Wire(Data(pipe?"D_IR":"Instr"),276,180,276,91,381,91);
        Wire(Data(pipe?"D_I16":"imm16"),277,330,277,390);
        Wire(Data(pipe?"D_RegWr":"RegWrite"),460,143,460,180);
        Wire(pipe?Data("E_FA"):grf.Port("RD1"),546,224,579,224);
        Wire(pipe?Data("E_OpB"):grf.Port("RD2"),546,281,579,281);
        Wire(pipe?Data("E_Imm"):ext.Pins[^1],357,447,557,447,557,306,579,306);
        Wire(alu.Port("zero"),660,180,660,89,839,89,839,16,87,16,87,29);
        Wire(npc.Port("NPC"),87,143,87,180);
        Wire(dm.Port("Addr"),708,330,708,360,754,360,754,390);
        Wire(dm.Port("WD"),482,330,482,360,681,360,681,390);
        Wire(Data("RegData"),770,510,770,553,393,553,393,330);
        Wire(Data(pipe?"E_PC4":"PCplus4"),87,330,87,520,375,520,375,268,381,268);
        string P(int[] net)=>Hex(F.Word(net));
        Tile(npc,"下条地址","NPC",Hex(F.Word(npc.Port("NPC")),4),10,29,155,114,2);
        Tile(pc,"程序计数器","PC",Hex(F.Pc,4),10,180,155,150,0);
        Tile(im,"指令存储器","IM",Hex(F.Instruction),195,180,157,150,0);
        Tile(control,"控制器","CTRL","type "+F.Word(control.Port("type")),381,29,165,114,1);
        Tile(grf,"寄存器堆","GRF",P(grf.Port("RD1")),381,180,165,150,1);
        Tile(ext,"立即数扩展","EXT",P(ext.Pins[^1]),195,390,162,120,1);
        Tile(alu,"算术逻辑单元","ALU",Asm.Type(C.Slots[2].Ir) is 8 or 9?"zero "+F.Word(alu.Port("zero")):P(alu.Port("outputA")),579,180,230,150,2);
        Tile(dm,C.Linked?"数据存储接口":"数据存储器",C.Linked?"DM / CACHE":"DM",C.Memory.Active?Hex(C.Memory.Address):"—",635,390,211,120,3);
        i.T("PC + 4",118,487,15.6,Dim,false,1);
        i.T("zero",693,59,15.6,Dim,false,1);
        i.T("地址",760,338,14.6,Dim);
        i.T("WD",535,334,15.2,Dim,false,1);
        i.T("写回   "+(C.WriteReg>0?Asm.R(C.WriteReg)+" ← "+Hex(C.WriteData):"—"),423,519,15.8,Flow.Live(16)?StageColors[4]:Dim,true,1,332);
        var writeNet=Data("RegData");
        Attach(i,new(398,511,345,55),"writeback",()=>LocateSignal(b,"RegData"),"定位写回总线");
    }
    void CacheFloor(Ink i){
        var mem=C.Memory;int set=inspectSet<0?C.Set:inspectSet;
        bool access=C.Linked&&mem.Active&&!C.End;
        bool live=Flow.CacheLive;
        double x=14;
        void Field(string label,string net,int wid,uint val,string tone,double w){
            var box=new Rect(x,6,w,82);var over=i.Over(Map(box));
            i.Rect(x,6,w,82,Alpha(tone,live?.12:.06),8,over||live?tone:Line2,1.6);
            i.T(label,x+14,16,16,live?tone:Sub,true);
            i.T(access?Asm.Bits(val,wid):new string('·',wid),x+14,43,22,access?Bright:Dim,true,1);
            if(w>150)i.T(access?val.ToString():"",x+w-15,46,18,Sub,false,1,0,1);
            Attach(i,box,"address"+label,()=>LocateSignal(F.Cache,net),"地址切分 · "+label);
            x+=w+9;
        }
        Field("Tag  [11:6]","Tag",6,(uint)C.Tag,Gold,278);
        Field("组号  [5:4]","Set",2,(uint)C.Set,Mint,180);
        Field("块内字  [3:2]","Off",2,(uint)C.WordOffset,Ice,194);
        Field("字节  [1:0]","MemAddr",2,mem.Address&3,Lilac,164);
        for(int s=0;s<4;s++){
            int idx=s;
            var r=new Rect(14+s*213,115,204,59);
            var g=C.Groups[s];var ways0=C.Ways(s);
            bool focus=s==set;bool touched=live&&C.Set==s;
            i.Rect(r.X,r.Y,r.Width,r.Height,focus?"#203D42":"#15212F",8,touched||focus?Mint:i.Over(Map(r))?Sub:Line2,focus?2:1.4);
            if(touched){i.L(391,88,391,100,Mint,2.6);i.L(391,100,r.X+102,100,Mint,2.6);i.L(r.X+102,100,r.X+102,115,Mint,2.6);}
            i.T("组  "+idx,r.X+14,r.Y+15,18,focus?Mint:Sub,true);
            for(int k=0;k<4;k++)i.Rect(r.X+101+k*21,r.Y+21,14,16,ways0[k].Valid?Mint:"#324755",2);
            Attach(i,r,"set"+s,()=>{inspectWay=-1;inspectSet=idx;SelectPart(g.Owner!);},"组 "+idx+" · "+ways0.Count(w=>w.Valid)+" 个有效块",()=>Enter(g));
        }
        string[] labels=["路","V","Tag","字 0","字 1","字 2","字 3","排名"];
        int[] cols=[27,105,159,282,400,518,636,782];
        for(int n=0;n<labels.Length;n++)i.T(labels[n],cols[n],201,15.5,n==3+C.WordOffset&&access?Ice:Dim,true);
        bool groupOn=live&&set==C.Set;
        var ways=C.Ways(set);
        for(int n=0;n<4;n++){
            var w=ways[n];var r=new Rect(14,234+64*n,843,56);
            bool active=groupOn&&n==C.Way;bool chosen=inspectSet==set&&inspectWay==n;
            var tint=active?C.Hit?Mint:Gold:chosen?Ice:Sub;
            i.Rect(r.X,r.Y,r.Width,r.Height,active?Alpha(tint,.105):"#141F2D",7,chosen?Ice:active?tint:i.Over(Map(r))?Sub:Line,1.55);
            if(active)i.Rect(r.X+1,r.Y+8,4,40,tint,2);
            i.T("W"+n,cols[0],r.Y+14,18,tint,true,1);
            i.T(w.Valid?"1":"0",cols[1],r.Y+14,18,w.Valid?Mint:Dim,true,1);
            i.T(w.Valid?Asm.Bits((uint)w.Tag,6):"------",cols[2],r.Y+16,16.4,w.Compare&&groupOn?Gold:Sub,false,1);
            for(int k=0;k<4;k++){
                int u=k;var wordBox=new Rect(cols[3+k]-8,r.Y+8,108,40);
                bool word=active&&k==C.WordOffset;
                if(word||i.Over(Map(wordBox)))i.Rect(wordBox.X,wordBox.Y,108,40,Alpha(Ice,.13),5,word?Ice:Line2);
                i.T(w.Valid?w.Words[k].ToString("X8"):"········",cols[3+k],r.Y+16,16.9,word?Ice:w.Valid?Bright:Dim,word,1);
            }
            i.T(w.Rank.ToString(),cols[7]+2,r.Y+12,19,w.Valid?Lilac:Dim,true,1);
            for(int k=0;k<4;k++)i.Rect(803+k*9,r.Y+25-k*4,6,10+k*4,w.Valid&&k<=w.Rank?Lilac:"#384357",1.5);
            Attach(i,r,"way"+n,()=>{inspectSet=set;inspectWay=w.Index;SelectPart(w.Block.Owner!);},"检查 组 "+set+" / 路 "+n+"，双击进入 Cache Block",()=>Enter(w.Block));
            Attach(i,new Rect(765,r.Y,92,r.Height),"rank"+n,()=>{inspectSet=set;inspectWay=w.Index;SelectPart(w.RankBlock.Owner!);},"单路 LRU 排名，双击进入 Rank",()=>Enter(w.RankBlock));
            for(int k=0;k<4;k++){
                var nets=w.Block.Pin("Out"+(k+1));var p=w.Block.Parts.First(q=>q.Name=="Register"&&q.Port(0).AsSpan().SequenceEqual(nets));
                Attach(i,new Rect(cols[3+k]-8,r.Y+8,108,40),"word"+k+n,()=>{inspectSet=set;inspectWay=w.Index;SelectPart(p);},"双击定位本字的 32 个触发器",()=>Enter(w.Block,p));
            }
        }
        var g0=C.Groups[set];
        void Bottom(int n,string title,string val,Part block,string tint){
            var r=new Rect(14+n*284,518,275,93);
            bool hot=Flow.Live(block);
            i.Rect(r.X,r.Y,r.Width,r.Height,hot?Alpha(tint,.098):"#16202D",8,hot||i.Over(Map(r))?tint:Line2,1.6);
            i.T(title,r.X+15,r.Y+12,17,hot?tint:Sub,true);
            i.T(val,r.X+15,r.Y+47,18,Bright,true,1,240);
            Attach(i,r,"out"+n,()=>SelectPart(block),title+"  ·  双击进入电路",()=>Enter(block.Child!));
        }
        Bottom(0,"命中控制  /  Control",access&&set==C.Set?C.Hit?"HIT   W"+C.HitWay:"MISS":"—",g0.Sub("Control"),Gold);
        Bottom(1,"替换决策  /  LRU",access&&set==C.Set?"Way "+C.Way+"  →  3":"0 最旧   3 最新",g0.Sub("LRU"),Lilac);
        Bottom(2,"主存  /  RAM",access?Hex(F.RamWord(mem.Address)):"4 KiB",F.Cache.Sub("RAM"),Mint);
    }
}

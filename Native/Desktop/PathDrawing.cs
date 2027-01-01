using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // This is a signal graph, at textbook scale. The neighbouring sheet retains
    // every Logisim element. No geometric guesses enter the mapping back to it.
    static bool InGlyph(Point p,Point[] outline){
        bool inside=false;
        for(int j=0,k=outline.Length-1;j<outline.Length;k=j++){
            var a=outline[j];var b=outline[k];
            if((a.Y>p.Y)!=(b.Y>p.Y)&&p.X<(b.X-a.X)*(p.Y-a.Y)/(b.Y-a.Y)+a.X)inside=!inside;
        }
        return inside;
    }
    string PathDrawing(Ink i,QuadSet q,View2D v,Rect box){
        var m=q.Inside;var cpu=F.Cpu;bool pipe=C.Piped,events=m.Wave!=null;
        var grf=cpu.Sub("GRF-32");var alu=cpu.Sub("ALU");var dm=cpu.Sub("DM");var control=cpu.Sub("Controller");
        int[] Get(string n)=>cpu.Signal(n);
        Part Named(string n)=>cpu.SignalPart(n);
        int who=UnitFor(m,m.Cell);
        var pc=Get("PC");var ir=Get("Instr");var ctl=pipe?Get("D_Type"):control.Port("type");
        var a=alu.Port(1);var b=alu.Port(2);var ext=cpu.Sub("EXT");var imm=pipe?Get("E_Imm"):ext.Port(2);
        var ar=dm.Port("Addr");var data=dm.Port("WD");var read=dm.Port("Data");var res=alu.Port("outputA");
        var we=Get("RegWrite");var wb=Get("RegData");
        var sa=grf.Port("A1");var sb=grf.Port("A2");var wa=grf.Port("A3");var ra=grf.Port("RD1");var rb=grf.Port("RD2");
        var source=Get(pipe?"E_Src":"ALUsrc");var mw=Get("MemWrite");var memret=Get(pipe?"M_Load":"MemtoReg");
        var rval=pipe?Get("E_FB"):rb;var wbMux=cpu.Parts.Single(p=>p.Name=="Multiplexer"&&SameBus(p.Port(2),memret));
        var bypass=wbMux.Port(0);var memOut=wbMux.Pins.Last();
        var next=cpu.Sub("PC").Port(0);
        var fact=C.Observe();
        bool system=C.Extended&&!events;
        int[] endData=system?F.SystemBus!["wb_data"]:wb;
        int[] endPc=system?F.SystemBus!["next_pc"]:next;
        double band=system?EdgeBand(i,box,fact):0;
        if(!events)band+=BusRibbon(i,q,new(box.Left,box.Top,box.Width,box.Height-band),fact);
        var region=new Rect(box.X+5,box.Y+2,Math.Max(1,box.Width-10),Math.Max(1,box.Height-4-band));
        v.Set(new Rect(0,0,1040,542),region);i.Clip(region);i.Transform(v.Transform);
        double scale=Math.Sqrt(Math.Abs(v.Transform.Determinant));
        bool thumb=scale<.39,compact=scale<.77;
        uint? Value(int[] bus)=>events?q.Source!.Read(bus,m.V):F.Word(bus);
        string Val(int[] bus)=>Value(bus) is not uint value?"—":bus.Length==1?value.ToString():bus.Length<=6?value.ToString():value.ToString(bus.Length==16?"X4":"X8");
        string Reg(int[] bus)=>Value(bus) is uint x&&x<32?Asm.R((int)x):"?";
        bool Live(int[] bus){
            if(q.Trace==TraceView.Toggle)return HasReference(m)&&(events?q.Source!.Changed(bus,m.V,m.Old):bus.Any(n=>F.PreviousLevels[n]!=F.Values[n]));
            if((Flow.ForBus(bus)&DisplayMask)==0)return false;
            if(Tour is not {ShowAll:false} t||bitWalk!=null||!OnLessonStep(t)||q.Trace!=TraceView.Dependency)return true;
            // Emphasize only a subset of already measured dependencies.
            return t.Steps(pipe)[t.Index] switch{
                LoadPoint.Store=>bus==ar||bus==data||bus==mw||bus==rb,
                LoadPoint.Read=>bus==ar||bus==read||bus==memret||bus==memOut,
                LoadPoint.Sum=>bus==a||bus==b||bus==res||bus==ra||bus==rb||bus==rval,
                _=>bus==wb||bus==memret||bus==memOut||bus==we||bus==wa||bus==read
            };
        }
        string Tint(int[] bus,string token)=>Live(bus)?token:Line2;
        string Writing(string key)=>q.Choice?.Key==key?Gold:Sub;
        var inverse=v.Inverse;
        // Draw a gap only at wire crossings. Real fanout gets a solid joint.
        void Route(int[] bus,string token,bool ctlLine,bool arrow,params Point[] pts){
            bool active=Live(bus);var stroke=active?token:Line2;
            double width=(active?ctlLine?2:3.25:ctlLine?1.3:1.85)*(thumb?1.9:compact?1.25:1);
            i.Poly(pts,"",Paint.Canvas,width+3.8,false);
            if(ctlLine){
                var pen=new Pen(B(stroke),width){DashStyle=new DashStyle([3.5,2.3],0),LineJoin=PenLineJoin.Round};pen.Freeze();
                for(int n=1;n<pts.Length;n++)i.D.DrawLine(pen,pts[n-1],pts[n]);
            }else i.Poly(pts,"",stroke,width,false);
            if(arrow){
                var tip=pts[^1];var d=tip-pts[^2];d.Normalize();var wing=new Vector(-d.Y,d.X)*4.75;
                i.Poly([tip,tip-d*9+wing,tip-d*9-wing],stroke);
            }
        }
        void Wire(int[] bus,params Point[] pts)=>Route(bus,Mint,false,true,pts);
        void Qualified(int[] bus,bool enabled,string hue,params Point[] pts){
            if(enabled||events){Route(bus,hue,false,!events,pts);return;}
            // A held or cancelled request remains measurable. Terminate it
            // with a bar, never with the arrow used for a sampled value.
            bool toggled=q.Trace==TraceView.Toggle&&Live(bus);
            var color=toggled?hue:fact.Flow.BusHold?MapControl:Dim;
            i.Poly(pts,"",Paint.Canvas,5,false);
            var pen=new Pen(B(color),thumb?3:1.7){DashStyle=DashStyles.Dash};pen.Freeze();
            for(int n=1;n<pts.Length;n++)i.D.DrawLine(pen,pts[n-1],pts[n]);
            var tip=pts[^1];i.L(tip.X-3,tip.Y-7,tip.X-3,tip.Y+7,color,thumb?4:2.4);
        }
        void Command(int[] bus,params Point[] pts)=>Route(bus,MapControl,true,true,pts);
        void Joint(int[] bus,int x,int y)=>i.Circle(x,y,4.4,Tint(bus,Mint));
        void Number(int[] bus,int x,int y,string prefix="",string ink=Mint,bool force=false){
            if(thumb||compact&&!force)return;
            string s=prefix+Val(bus);
            double size=compact?17.5:14.5;double w=s.Length*size*.588+8;
            i.Rect(x-w/2,y-1,w,22,Paint.Canvas);
            i.T(s,x,y,size,Live(bus)?ink:Dim,true,1,w,.5);
        }
        void Bits(int[] bus,int x,int y){
            if(thumb)return;
            i.L(x-4,y+7,x+4,y-7,Sub,1.6);i.T(bus.Length.ToString(),x+4,y-20,13.1,Sub,false,1,29);
        }
        bool Glyph(Part p,string key,string label,int[] bus,Rect r,Point[]? shape=null,string hue=Mint,bool register=false,string? hint=null){
            bool chosen=ActivePath(q,key,p,bus,who);
            bool over=HoverQuad(i,v,r)&&(shape==null||InGlyph(inverse.Transform(i.Pointer),shape));
            bool live=Live(bus);
            bool target=chosen&&q.Choice!=null;
            var ink=chosen?Gold:over?Nav:live?hue:Dim;
            double thick=(chosen?3.9:over?2.8:live?2.25:1.6)*(thumb?1.8:compact?1.23:1);
            var fill=chosen?Alpha(Gold,.117):over?NavFill:live?Alpha(hue,.057):Pane;
            if(shape==null){
                i.Rect(r.X,r.Y,r.Width,r.Height,Paint.Canvas);
                if(chosen)i.Rect(r.X-3,r.Y-3,r.Width+6,r.Height+6,"",0,Bright,.9);
                i.Rect(r.X,r.Y,r.Width,r.Height,fill,0,ink,thick);
            }else{
                i.Poly(shape,Paint.Canvas);
                if(chosen)i.Poly(shape,"",Bright,thick+2.25);
                i.Poly(shape,fill,ink,thick);
            }
            if(chosen&&stackDrawing&&double.IsNaN(linkTo[2].X))linkTo[2]=v.Transform.Transform(ChartCenter(r));
            if(register)i.Poly([new(r.X+8,r.Bottom),new(r.X+16,r.Bottom-11),new(r.X+24,r.Bottom)],"",Ice,2,false);
            if(i.Surface!=null){
                var screen=Rect.Transform(r,v.Transform);screen.Intersect(v.Area);
                string text=(hint??p.Path)+"\n"+label+"    "+(Value(bus) is uint value?FormatBus(value,bus.Length):"未映射")+"    /    "+bus.Length+" 位";
                if(target&&Atlas.Note.Length>0)text+="\n"+Atlas.Note;
                if(!screen.IsEmpty)i.Surface.Zones.Add(new(screen,"quad-unit-"+key,()=>QuadChoosePart(p,key,label,PathTerminal(key)||pipe&&key=="return"?bus:null),text,null,
                    pt=>r.Contains(inverse.Transform(pt))&&(shape==null||InGlyph(inverse.Transform(pt),shape))));
            }
            return chosen;
        }
        void Name(string name,int x,int y,bool on=false,double width=123){
            i.T(name,x,y,thumb?29:compact?22:18.8,on?Gold:Bright,true,2,width,.5);
        }
        void Pin(string name,int x,int y,string color=Sub,double width=66){
            if(!thumb)i.T(name,x,y,compact?16:13.4,color,false,1,width,.5);
        }
        void Select(Point[] glyph,int x,int y0,int y1,int[] sel){
            if(thumb)return;
            Pin("0",x,y0-10,Value(sel)==0?Bright:Dim,19);
            Pin("1",x,y1-10,Value(sel)==1?Bright:Dim,19);
            if(Value(sel) is uint n&&n<2)i.Circle(x+10,n==0?y0:y1,2.6,MapControl);
        }

        double[] limits=[9,229,447,704,939,1031];
        for(int n=0;n<5;n++){
            double left=limits[n];int phase=n;var s=C.Slots[n];bool chosen=n==focusStage;
            Rect tab=new(left+1,7,limits[n+1]-left-2,41);
            if(chosen||HoverQuad(i,v,tab))i.Rect(tab.X,tab.Y,tab.Width,tab.Height,chosen?NavFill:Lift);
            i.L(left,48,limits[n+1],48,chosen?Nav:Line,chosen?2.4:1);
            i.T(Computer.Stages[n],left+10,16,17.5,chosen?Nav:Bright,true,1);
            if(!thumb){
                string item=pipe?s.Valid&&s.InProgram?"#"+s.Token+" "+s.Op:"气泡":Computer.StagesZh[n];
                if(pipe&&n==4)item=s.Valid&&s.InProgram?"#"+s.Token:"—";
                bool held=pipe&&fact.Flow.Holds(n);
                bool killed=pipe&&fact.Flow.Squashes(n)&&s.Valid&&s.InProgram;
                string note=killed?"冲刷 ":held?n==4?"‖":"保持 ":"";
                i.T(note+item,left+(n==3?55:n==4?39:49),16,n==4?13.8:15.5,killed?Red:held?MapControl:Sub,false,0,tab.Width-(n==4?40:54));
            }
            QuadZone(i,v,tab,"quad-stage-"+n,()=>{q.Main.Wave=null;FocusStage(phase);SetToolbar();},
               s.Label+"\n查看该阶段的数据依赖，保留手动锁定");
            if(pipe&&n>0){
                i.Rect(left-6,66,12,392,NavFill,0,NavLine,1);
                i.Poly([new(left-5,458),new(left,449),new(left+5,458)],"",Ice,1.7,false);
            }
        }
        // Functions may span the latch bars. D, E, M and W labels below
        // are from their own stage, never the same ID operand replayed.
        Qualified(endPc,!fact.Flow.Holds(0)&&!fact.Stopped,Mint,new(121,127),new(19,127),new(19,262),new(39,262));
        if(system&&!thumb){
            var r=new Rect(32,113,176,49);
            i.Rect(r.X,r.Y,r.Width,r.Height,Paint.Canvas);
            i.T("原 "+Val(next),42,114,14.2,Sub,true,1,160);
            i.T("D  "+Val(endPc),42,137,14.2,Ice,true,1,160);
            QuadZone(i,v,new(30,111,179,24),"quad-raw-npc",()=>EdgePin("NPC"),"原图候选 NPC");
            QuadZone(i,v,new(30,135,179,27),"quad-effective-npc",()=>EdgePin("next_pc"),"PC 的 D 端 · 还需使能才能在边沿采样");
        }
        Wire(pc,new(99,262),new(141,262));
        Wire(ir,new(211,262),new(257,262),new(257,233),new(290,233));
        Wire(pipe?Get("D_IR"):ir,new(257,262),new(257,277),new(290,277));
        Wire(pipe?Get("D_IR"):ir,new(257,233),new(257,108),new(290,108));
        Wire(pipe?Get("D_I16"):Get("imm16"),new(257,277),new(257,401),new(310,401));
        Joint(ir,257,233);Joint(ir,257,277);
        if(system){
            Route(wb,Sub,false,false,new(995,268),new(1015,268),new(1015,483),new(939,483));
            Qualified(endData,fact.RegisterWrite,Lilac,new(725,483),new(276,483),new(276,327),new(290,327));
        }else Qualified(wb,fact.RegisterWrite,Lilac,new(995,268),new(1015,268),new(1015,483),new(276,483),new(276,327),new(290,327));
        if(pipe){
            // Segment both paths at the ID/EX bank. The right-hand level
            // includes actual WM, FM & FW forwarding and need not equal RD.
            Route(Get("D_A"),Mint,false,false,new(407,221),new(447,221));
            Route(Get("D_B"),Mint,false,false,new(407,305),new(447,305));
            Wire(a,new(447,221),new(573,221));
            Wire(rval,new(447,305),new(484,305));
            Route(Get("D_Imm"),Mint,false,false,new(405,401),new(447,401));
            Wire(imm,new(447,401),new(467,401),new(467,368),new(484,368));
            Route(res,Mint,false,false,new(667,268),new(704,268));
            Wire(ar,new(704,268),new(751,268));
            Wire(bypass,new(715,175),new(866,175),new(866,232),new(886,232));
            Route(rval,Mint,false,false,new(460,305),new(460,441),new(704,441));
            Qualified(data,!system||fact.Store,Mint,new(704,441),new(724,441),new(724,343),new(751,343));
        }else{
            Wire(ra,new(407,221),new(573,221));
            Wire(rb,new(407,305),new(484,305));
            Wire(imm,new(405,401),new(467,401),new(467,368),new(484,368));
            Wire(res,new(667,268),new(751,268));
            Wire(bypass,new(687,268),new(687,175),new(866,175),new(866,232),new(886,232));
            Joint(res,687,268);
            Qualified(data,!system||fact.Store,Mint,new(460,305),new(460,441),new(724,441),new(724,343),new(751,343));
        }
        Joint(rval,460,305);
        Wire(b,new(520,337),new(546,337),new(546,316),new(573,316));
        Wire(read,new(855,304),new(875,304),new(875,325),new(886,325));
        if(!pipe){
            Wire(memOut,new(920,268),new(960,268));
            var pcAdd=Get("PCplus4");
            Route(pcAdd,Value(Get("PCtoReg"))==0&&q.Trace!=TraceView.Toggle?Line2:Mint,false,true,new(917,364),new(943,364),new(943,334),new(960,334));
            i.Circle(917,364,3.8,Paint.Canvas,Dim,1.6);
            Command(Get("PCtoReg"),new(411,84),new(978,84),new(978,242));
        }
        else{
            Route(memOut,Lilac,false,false,new(920,268),new(939,268));
            Route(wb,Lilac,false,false,new(939,268),new(995,268));
        }
        Command(memret,new(411,98),new(903,98),new(903,209));
        if(system){
            Route(mw,MapControl,true,false,new(411,113),new(805,113),new(805,182));
            var controlBox=new Rect(743,182,124,26);
            i.Rect(743,182,124,26,Pane,1,fact.Store?Mint:fact.RawStore?MapControl:Line2,1.4);
            string label=fact.Store?"WE 1 · 待写":fact.Flow.BusHold?"WE 0 · 等待":fact.RawStore?"WE 0 · 取消":fact.Load?"读 · WE 0":"WE 0";
            i.T(!thumb?label:fact.Store?"写":fact.Load?"读":"‖",805,183,thumb?18:14.4,fact.Store?Mint:fact.RawStore?MapControl:Sub,true,0,121,.5);
            if(fact.Store)Route(F.Cache.Pin("MemWrite"),Mint,false,true,new(805,208),new(805,222));
            else{
                i.L(805,208,805,218,Sub,1.8);i.L(796,218,814,218,Sub,2.4);
            }
            QuadZone(i,v,new(684,107,131,54),"quad-raw-store",()=>EdgePin("MemWrite"),"原图 MemWrite = "+Val(mw));
            QuadZone(i,v,controlBox,"quad-effective-store",()=>EdgePin("Cache.WE"),"联机 Cache 实际写使能   ·   "+MemoryReason(fact));
        }else Command(mw,new(411,113),new(805,113),new(805,222));
        Command(pipe?Get("E_Type"):ctl,new(411,125),new(617,125),new(617,206));
        Command(source,new(411,139),new(502,139),new(502,280));
        if(pipe){
            // WE belongs to W, not the instruction now being decoded.
            Command(we,new(457,147),new(457,166),new(432,166));
            Pin("W",475,158,MapControl,23);
        }else Command(we,new(353,151),new(353,178));
        bool enable=!events&&fact.RegisterWrite;
        Pin(system?"NPC / D":pipe?"F_NPC":"NPC",69,91,Bright,97);
        Bits(pc,116,262);Bits(ir,235,262);if(!system)Bits(wb,772,483);
        Joint(pipe?Get("D_IR"):ir,257,262);
        Pin(pipe?"E_Src":"ALUsrc",542,131,MapControl,72);
        Pin(pipe?"M_Load":"MemtoReg",857,72,MapControl,85);
        Pin(system?"原 MemWrite":"MemWrite",748,116,MapControl,112);
        Number(mw,805,144,"",MapControl,system);
        Number(source,502,175,"S=",MapControl);
        Number(memret,903,139,"S=",MapControl);
        Number(pipe?Get("E_Type"):ctl,617,158,"type=",MapControl);
        Number(a,501,211,pipe?"A ":"",Mint,true);
        Number(b,620,357,"B  ",Mint,true);
        if(!compact){
            Number(read,820,395,"RD ");
            if(!system)Number(pipe?Get("M_Result"):res,752,165,pipe?"M_Result ":"",Mint);
            Number(data,600,431,"WD ");
            if(!pipe){Pin("PC+4",923,372,Sub);Number(Get("PCtoReg"),978,185,"S=",MapControl);}
            else{Pin("取值",980,233,Sub);Pin("WD",976,278,Sub);}
        }
        var pred=Glyph(cpu.Sub("PC"),"pc","程序计数器",pc,new(39,212,60,99),register:true);
        Name("PC",69,236,pred,56);if(!thumb&&Value(pc) is uint at)Pin(at.ToString("X4"),69,268,Sub,56);
        var fetch=Glyph(cpu.Sub("IM"),"im","指令存储",ir,new(141,186,70,151));
        Name("IM",176,230,fetch,66);Pin("取指",176,264,Sub,60);
        Number(ir,176,352,"IR ",Mint,true);
        bool controlSel=Glyph(control,"ctrl","控制器",ctl,new(290,72,121,79),hue:MapControl);
        Name("控制器",351,86,controlSel,117);Pin((pipe?"D_":"")+"type "+Val(ctl),351,116,MapControl,114);
        bool rf=Glyph(grf,"rf","GRF · 双读单写",ra,new(290,178,117,182),register:true,hint:"当前使用 2 读 1 写。原始 GRF-32 提供 3 读 2 写，未使用的端口在本机接零。");
        Name("GRF",349,248,rf,100);
        if(system&&!thumb)Pin("wb_we="+Bits01(fact.WritePin),349,337,fact.RegisterWrite?MapWrite:Dim,109);
        Pin("A1",310,224);Pin("A2",310,270);Pin("WD",310,318,Lilac);
        Pin(Reg(sa),379,210,Bright,54);Pin(Reg(sb),379,292,Bright,54);
        if(enable)Pin("→"+Asm.R(fact.Destination),370,318,Lilac,72);
        bool ew=Glyph(Named("RegWrite"),"enable","写使能",we,new(367,154,64,26),hue:MapControl);
        if(!thumb)i.T((system?"原WE ":"WE ")+Val(we),399,156,system?12.8:14.4,ew?Gold:MapControl,true,1,62,.5);
        bool extend=Glyph(ext,"ext","立即数扩展",ext.Port(2),new(310,379,95,44));
        Name("EXT",357,387,extend,90);Bits(ext.Port(0),274,401);
        var s0=new Point[]{new(484,268),new(520,293),new(520,379),new(484,404)};
        bool rhs=Glyph(pipe?Named("E_OpB"):alu,"rhs","ALU 操作数 B",b,new(484,268,36,136),s0,hint:(pipe?"E_OpB · 经转发的寄存器值":"ALUsrc · RD2")+" / 扩展立即数\nD0="+Val(rval)+"   D1="+Val(imm)+"   S="+Val(source));
        Select(s0,500,305,368,source);
        if(!thumb)i.T(Value(source) switch{1=>"立即数",0=>pipe?"转发 / B":"寄存器",_=>"B ?"},505,405,13.8,rhs?Gold:Sub,rhs,0,96,.5);
        if(pipe&&!compact){
            string fwd(string side)=>Value(Get("FM_"+side))==1?"M → E":Value(Get("FW_"+side))==1?"W → E":"ID/EX";
            Pin(fwd("A"),533,239,Mint,72);Pin(fwd("B"),462,279,Mint,60);
        }
        Point[] aa=[new(573,184),new(667,231),new(667,305),new(573,352),new(573,294),new(593,268),new(573,242)];
        bool aluSelected=Glyph(alu,"alu","ALU",res,new(573,184,94,168),aa);
        Name("ALU",627,249,aluSelected,67);
        Number(res,620,389,"Y  ",Mint,true);
        var addr=Glyph(dm,"address",C.Extended?"访存虚拟地址":C.Linked?"访存地址 · Cache":"访存地址 · DM",ar,new(751,222,104,159));
        Name(C.Extended?"MMU":C.Linked?"Cache":"DM",803,282,addr,99);
        Pin("Addr",786,234,Writing("address"),82);Pin(Val(ar),802,256,Live(ar)?Mint:Dim,97);
        var store=Glyph(dm,"store","访存写数据",data,new(745,325,116,39),hue:Mint);
        Pin("WD",764,334,store?Gold:Sub,34);
        if(!thumb)i.T(Val(data),853,334,13.25,store?Gold:Sub,false,1,69,1);
        Point[] mx=[new(886,196),new(920,221),new(920,337),new(886,362)];
        Glyph(wbMux,"return","访存读出选择",memOut,new(886,196,34,166),mx,hue:Lilac);
        Select(mx,902,232,325,memret);
        if(!pipe){
            var pcsel=Get("PCtoReg");var pm=cpu.Parts.Single(p=>p.Name=="Multiplexer"&&SameBus(p.Port(2),pcsel));
            Point[] mg=[new(960,227),new(995,254),new(995,352),new(960,377)];
            Glyph(pm,"link","链接写回选择",wb,new(960,227,35,150),mg,hue:Lilac);
            Select(mg,977,268,334,pcsel);
        }
        bool wr;
        if(system){
            var r0=new Rect(724,463,216,40);var r1=new Rect(391,463,316,40);
            i.Rect(r0.X,r0.Y,r0.Width,r0.Height,Pane,0,Line2,1.6);
            i.Rect(r1.X,r1.Y,r1.Width,r1.Height,Pane,0,enable?MapWrite:Line2,1.7);
            wr=q.Choice?.Key=="writeback";
            string state=enable?"→ "+Asm.R(fact.Destination):WbReason(fact);
            if(!thumb){
                string sw=fact.RegisterWrite?fact.Producer+" · 选通":fact.RawWe?"写入阻断":"系统裁决";
                i.T(sw,832,465,13.2,enable?MapWrite:Sub,true,0,208,.5);
                i.T("原 RegData "+Val(wb),832,483,12.4,Sub,false,1,210,.5);
                i.T("wb_data "+Val(endData)+"  "+state,549,471,15.7,wr?Gold:enable?Lilac:Sub,true,1,310,.5);
            }else{
                Name(enable?"写回":fact.Flow.BusHold?"保持":"不写",549,461,wr,176);
                Name("原 WD",832,461,false,183);
            }
            QuadZone(i,v,r0,"quad-unit-writeback",()=>QuadChoosePart(Named("RegData"),"writeback","原图 RegData",wb),
                "原图端点 RegData = "+Val(wb)+"\n点左侧 wb_data 查看系统实际写回引脚");
            QuadZone(i,v,r1,"quad-effective-writeback",()=>EdgePin("wb_data"),"wb_data "+Val(endData)+"    "+state);
            QuadZone(i,v,new(291,313,114,23),"quad-effective-rd",()=>EdgePin("wb_rd"),"wb_rd="+fact.Destination+"   "+state);
            QuadZone(i,v,new(291,336,114,23),"quad-effective-enable",()=>EdgePin("wb_we"),"wb_we="+Bits01(fact.WritePin)+"   "+state);
        }else{
            wr=Glyph(Named("RegData"),"writeback","写回总线",wb,new(411,464,291,38),hue:Lilac);
            if(thumb)Name("WD",556,461,wr);
            else i.T((F.High&&!events?$"C{C.Cycle}  WD   ":"RegData   ")+Val(wb)+"  "+(events?"信号采样":enable?(F.High?"待写 ":"→ ")+Reg(wa):fact.ZeroWrite?"R0 忽略":F.High?"无写回":"未写入"),556,471,16.2,wr?Gold:enable?Lilac:Sub,true,1,286,.5);
        }
        if(!compact){
            i.T("32 位   /   总线",24,467,13.2,Dim,false,0,171);
            i.T(q.Trace==TraceView.Toggle?"翻转   ·   与前一样本比较":q.Trace==TraceView.Conducting?"这里是数据依赖，导通见 04":StageWindow?"高亮   ·   本级依赖":"高亮   ·   数据依赖",24,496,13.3,Sub,false,0,240);
            i.T(system?"原图请求可单独检查。→ 表示有效写回，虚线末端的竖线表示未采样。":pipe?"竖线为级间寄存器，端点值来自各自阶段。虚线为控制关系。":"虚线为控制关系。线交叉处有圆点才表示相连。",1020,509,13.2,Dim,false,0,660,1);
        }
        i.Pop();i.Pop();
        if(events)return "时钟内的网表源端电平    /    阶段和指令为本拍稳态标注，回放不重新提交。";
        if(stackDrawing&&C.End&&!F.High&&!C.Isolated)
            return $"已提交 {C.Retired} 条    /    PC  {Hex(F.Pc,4)}";
        var ins=C.Slots[focusStage];
        if(F.High&&C.History.LastOrDefault() is {} edge){
            string sampled=edge.RegisterWrite?$"已写 {Asm.R(edge.WriteReg)} = {edge.SampledRegister}":"已采样";
            return $"C{edge.Cycle} ↑   {sampled}     /     C{C.Cycle} 组合输入    "+Computer.Stages[focusStage]+"    "+ins.Address+"    "+ins.Label;
        }
        var why=fact.Flow.BusHold||fact.Flow.Redirect||C.Stall||C.Flush?fact.Flow.Cause:"";
        string selection=q.Choice is {} pick?Atlas.Note.StartsWith(pick.Label,StringComparison.Ordinal)?Atlas.Note:
            (pick.Label+"    "+Atlas.Note).TrimEnd():"";
        if(!stackDrawing&&(why.Length!=0||selection.Length!=0))
            return why.Length==0?selection:selection.Length==0?why:why+"    /    "+selection;
        string id=Computer.Stages[focusStage]+"    "+ins.Address+"    "+ins.Label;
        return why.Length==0?id:id+"    /    "+why;
    }
}

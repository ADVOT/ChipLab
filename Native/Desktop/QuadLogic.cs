using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static (Kind kind,string label) GateGlyph(Master m){
        string f=m.Name.Split('_')[0];
        if(m.Sequential)return(Kind.FlipFlop,"D   Q");
        return f switch{
            "xor2"=>(Kind.Xor,"XOR"),"and2" or "and3" or "and4"=>(Kind.And,"AND"),
            "or2" or "or3" or "or4"=>(Kind.Or,"OR"),"nor2" or "nor3" or "nor4"=>(Kind.Nor,"NOR"),
            "nand2" or "nand3" or "nand4"=>(Kind.Nand,"NAND"),"mux2" or "mux4"=>(Kind.Mux,"MUX"),
            "inv" or "clkinv"=>(Kind.Invert,"1"),"buf" or "clkbuf" or "bufbuf"=>(Kind.Buffer,"1"),
            _=>((Kind)255,f.ToUpperInvariant())
        };
    }
    string QuadLogic(Ink i,QuadSet q,Rect box){
        if(q.Diagram)return ChartDraw(i,q,box);
        var m=q.Inside;
        var d=m.D;int cell=m.Cell;
        if(cell<0){
            i.T("在版图中点选标准单元，或点选一个功能模块。",box.X+14,box.Y+20,13.4,Sub,false,0,box.Width-22);
            return "在同一时钟位置显示实际的驱动端与接收端";
        }
        var c=d.Chips[cell];var master=c.M;
        int u=UnitFor(m,cell);
        Part? owner=u>=0?F.Owner(u):null;
        var area=new Rect(box.X+7,box.Y+5,box.Width-14,box.Height-10);
        var view=q.Map(3);
        var inputs=master.InPins;
        int output=master.OutPins.FirstOrDefault(p=>c.Nets[p]==m.Net,master.OutPins.FirstOrDefault(-1));
        int net=c.PinNet(output);
        var consumers=net<0?Array.Empty<int>():d.Loads[net].Distinct().ToArray();
        double height=Math.Max(230,inputs.Length*55+8);
        view.Set(new(0,0,604,height),area);
        i.Transform(view.Transform);
        double y=height*.5;
        void Zone(Rect r,string key,int id,int wire,string tip){
            QuadZone(i,view,r,"quad-link-"+key,()=>QuadChoose(id,net:wire),tip,()=>{
                QuadChoose(id,net:wire);QuadOpenTier(4);
            });
        }
        void End(Rect r,int j,int n,string pin,string key,bool source){
            var gate=j>=0?d.Chips[j]:null;
            bool over=HoverQuad(i,view,r);
            string col=QuadNetHue(m,n);
            i.Rect(r.X,r.Y,r.Width,r.Height,over?Lift:"#10202C",6,n==m.Net?Gold:over?col:Line2,1.3);
            string name=gate?.Name??(n>=0?d.Nets[n]:"NC");
            i.T(name,r.X+9,r.Y+5,14.1,source?Ice:Mint,true,1,r.Width-60);
            string sample=QuadLevel(m,n);
            if(!source&&gate!=null&&m.Wave is {Timed:true}){
                var local=gate.M.InPins.Where(t=>gate.Nets[t]==n).Select(t=>QuadPinLevel(m,gate,t)).Distinct().ToArray();
                if(local.Length>0)sample=string.Join("/",local);
                if(sample!=QuadLevel(m,n))col=Gold;
            }
            i.T(sample,r.Right-9,r.Y+4,15.1,col,true,1,47,1);
            i.T((gate?.M.Name??"主端口")+(pin==""?"":"  ·  "+pin),r.X+9,r.Y+26,13.4,Sub,false,1,r.Width-15);
            Zone(r,key,j,n,name+"   ·   "+(n>=0?d.Nets[n]:"未接")+"\n"+PathLabel(m,j)+"\n单击跳到相邻实例，双击放大版图");
        }
        if(inputs.Length==0&&output<0){
            i.T(c.Name+"   /   "+master.Name,302,y-44,19,Gold,true,1,530,.5);
            i.T("此单元不含标准逻辑输入或输出。",302,y-3,17,Bright,false,0,552,.5);
            i.T(PathLabel(m,cell),302,y+30,15,Sub,false,0,555,.5);
            i.Pop();return "选择逻辑实例可查看驱动与接收端";
        }
        var (kind,label)=GateGlyph(master);
        int count=inputs.Length;
        for(int j=0;j<count;j++){
            int p=inputs[j],n=c.Nets[p];
            var drv=n>=0?d.Driver[n]:-1;
            double v=y+(j-(count-1)*.5)*Math.Min(85,(height-6)/Math.Max(1,count));
            double term=y+(j-(count-1)*.5)*Math.Min(26,46.0/Math.Max(1,count-1));
            double bend=191+11*Math.Min(j,count-1-j);
            string col=QuadNetHue(m,n);
            i.Poly([new(163,v),new(bend,v),new(bend,term),new(298,term)],"",col,2.2,false);
            string tag=master.Pins[p];
            if(m.Wave is {Timed:true}){tag+=" "+m.Local(c)[p];if(m.V[n]!=m.Local(c)[p])col=Gold;}
            i.T(tag,231,term-19,13.2,col,true,1,55,.5);
            i.Circle(163,v,3.3,col);
            string pin=drv>=0?string.Join("/",d.Chips[drv].M.OutPins.Where(k=>d.Chips[drv].Nets[k]==n).Select(k=>d.Chips[drv].M.Pins[k])):"";
            End(new Rect(3,v-24,160,48),drv,n,pin,"in-"+j,true);
        }
        string paint=QuadNetHue(m,net);
        int pages=Math.Max(1,(consumers.Length+2)/3);
        q.Page=Math.Clamp(q.Page,0,pages-1);
        var shown=consumers.Skip(q.Page*3).Take(3).ToArray();
        if(output>=0){
            i.L(345,y,408,y,paint,2.3);
            i.T(master.Pins[output],379,y-20,13.3,paint,true,1,46,.5);
            if(shown.Length==0)End(new Rect(442,y-24,158,48),-1,net,"","port",false);
            int loads=Math.Max(1,shown.Length);
            for(int j=0;j<loads;j++){
                double v=y+(j-(loads-1)*.5)*63;
                i.Poly([new(408,y),new(408,v),new(442,v)],"",paint,2.2,false);
                i.Circle(442,v,3.3,paint);
                if(loads>1)i.Circle(408,y,3.3,paint);
                if(j>=shown.Length)continue;
                int idx=shown[j];var target=d.Chips[idx];
                string pins=string.Join("/",target.M.InPins.Where(p=>target.Nets[p]==net).Select(p=>target.M.Pins[p]));
                End(new Rect(442,v-24,158,48),idx,net,pins,"out-"+j,false);
            }
        }
        var glyph=new Rect(257,y-45,96,91);
        if(stackDrawing)linkTo[3]=view.Transform.Transform(new Point(302,y));
        GateBody(i,kind,302,y,HoverQuad(i,view,glyph)?"#443724":"#332A1D",Gold,2.3);
        i.T(label,kind is Kind.Invert or Kind.Buffer?286:302,y-11,16.2,Gold,true,1,65,.5);
        i.T(c.Name,302,y-87,16.5,Gold,true,1,184,.5);
        i.T(master.Name,302,y-64,14.1,Sub,false,1,172,.5);
        i.T(net>=0?d.Nets[net]:master.OutPins.Length==0?"无逻辑输出":"端子未接",302,y+49,15.2,Bright,true,1,178,.5);
        i.T((output>=0?master.Pins[output]:"—")+"   "+QuadLevel(m,net),302,y+75,16,paint,true,1,165,.5);
        QuadZone(i,view,glyph,"quad-gate",()=>{q.ShowLocal=q.Chase=true;m.Mask=Films.Local;m.DeviceMode=true;QuadFocusInside(q);FrameDevice(q);scene.InvalidateVisual();},
            PathLabel(m,m.Cell)+"\n"+master.Mos.Length+" 只 MOS，单击居中到这个单元，双击进入第 4 层",()=>QuadOpenTier(4));
        if(pages>1){
            var pg=new Rect(440,height-25,160,24);
            i.T($"下页   {q.Page+1} / {pages}",520,pg.Y,14.3,Ice,true,1,159,.5);
            QuadZone(i,view,pg,"quad-next-loads",()=>{q.Page=(q.Page+1)%pages;scene.InvalidateVisual();},"查看后续实际接收单元");
        }
        i.Pop();
        if(m.Wave is {Timed:true})return "左侧为上游发布值，门脚和右侧为接收值。金色标出传播中的差异。";
        string flags=m.S.Stages[cell]==0?"无阶段依赖":StageList(m.S.Stages[cell]);
        return $"网表   ·   {flags}    /    {inputs.Length} 输入，{consumers.Length} 个接收单元    ·    {master.Mos.Length} 只 MOS";
    }
}

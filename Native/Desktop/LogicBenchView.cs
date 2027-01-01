using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    static string PinLevel(int value)=>value switch{0=>"0",1=>"1",_=>"?"};
    static string PinData(Placement c,Device t,int[] state){
        string Part(int p)=>c.M.Nodes[p]+"="+PinLevel(state[p]);
        return $"G {Part(t.Gate)}     D {Part(t.Drain)}     S {Part(t.Source)}     B {Part(t.Bulk)}";
    }
    // The tag anchor has to hit the actual visible gate at this orientation.
    // A hidden, occluded or cut-away transistor must never acquire a label.
    static void GateCaption(Ink i,VolumeScene v,Rect r,bool all=false){
        var m=v.M;var a=v.Camera;
        if(v.Tier!=2||v.VisibleTop>8||m.Chip is not {} c||r.Width<305||r.Height<180||v.Panel)return;
        var state=m.Local(c);List<Rect> avoid=[];
        IEnumerable<int> indices=all?Enumerable.Range(0,c.M.Mos.Length).OrderBy(z=>z==m.Mos?0:1):[m.Mos];
        foreach(int n in indices){
            if(n<0||n>=c.M.Mos.Length)continue;
            var b=c.DeviceBox(n);
            if(b.Width*a.Px<7)continue;
            double z=Films.Show(v.Mask,6)?v.World.Profile[6].Top:0;
            var pt=a.Project(b.X,b.Y,z);bool pick=n==m.Mos;
            if(!r.Contains(pt)||v.Hit(pt) is not {} hit||hit.Cell!=m.Cell||hit.Prism.Mos!=n)continue;
            var t=c.M.Mos[n];
            string text=$"T{c.FirstDevice+n}  {(t.P?"P":"N")}  {PinLevel(state[t.Gate])}";
            double w=15+text.Length*7.2,h=22;Rect rect=Rect.Empty;
            double dx=pt.X>r.X+r.Width*.5?1:-1,dy=pt.Y>r.Y+r.Height*.5?1:-1;
            foreach(var (x,y) in new (double,double)[]{(dx,dy),(dx,-dy),(-dx,dy),(-dx,-dy)}){
                Rect label=new(pt.X+x*26+(x<0?-w:0),pt.Y+y*35-h*.5,w,h);
                if(label.Top<r.Top+41||label.Bottom>r.Bottom-34||!r.Contains(label)||avoid.Any(p=>p.IntersectsWith(label)))continue;
                rect=label;break;
            }
            if(rect.IsEmpty)continue;
            avoid.Add(rect);string ink=pick?Gold:t.Conducts(state)?Mint:Sub;
            i.L(pt,new(rect.X+rect.Width*.5,rect.Y+rect.Height*.5),ink,1.2);
            i.Circle(pt.X,pt.Y,3.6,ink,Bg,1.3);
            i.Rect(rect.X,rect.Y,w,h,"#EE0C1923",4,ink,.9);i.T(text,rect.X+w*.5,rect.Y+3,11.6,ink,true,1,w-4,.5);
        }
    }
    void OpenLogicBench(int initial=2){
        var d=new Die(Optics.FileName("basics"));var b=new LogicBench(d);
        var p=Sheet("门电路与晶体管    /    SKY130 基础门","独立基础门版图   ·   点输入或门符号，右侧按同一组引脚值求解。选管后可检查四端，原 CPU 程序保持暂停。",1210);
        var m=new Micro(d){Bench=b,Trace=TraceView.Conducting};
        var host=new Sketch{Height=Math.Clamp(ActualHeight-326,397,573)};
        var row=new WrapPanel();p.Children.Add(row.Margin(0,1,0,8));p.Children.Add(host);
        var status=Para("",12.6,Sub);p.Children.Add(status.Margin(0,11,0,3));
        var footer=Para("",12.3,Dim);p.Children.Add(footer);
        var chips=new WrapPanel();p.Children.Add(chips.Margin(0,8,0,0));
        VolumeDevice? local=null;VolumeScene? world=null;int which=-1;
        try{
            local=new(Environment.GetEnvironmentVariable("CHIPLAB_WARP")=="1");
            world=new(m,local,new(0,0,640,440)){Ceiling=6};
        }catch(Exception e)when(e is InvalidOperationException or IOException or DllNotFoundException or BadImageFormatException){
            if(App.Testing)throw;
            local?.Dispose();local=null;
            p.Children.Add(Para("三维设备不可用，保留门电路与端子读数。"+e.Message,12,Gold));
        }
        host.Unloaded+=(_,_)=>{local?.Dispose();local=null;};
        var v=world;
        void Info(){
            var c=m.Chip!;var t=m.Fet;var st=m.Local(c);
            status.Text=t==null?$"{c.Name}   {c.M.Name}   /   共 {c.M.Mos.Length} 只管。点右侧栅窗或下方管号检查连接。":
                $"T{m.DeviceId}  {t.Type}   ·   {(t.Conducts(st)?"导通":"截止")}    /    {PinData(c,t,st)}    /    {t.Model}";
            footer.Text=(which switch{
                2=>"PMOS 并联上拉，NMOS 串联下拉。只有 A、B 同为 1 时，下拉支路接通，Y 变为 0。",
                3=>"PMOS 串联上拉，NMOS 并联下拉。只有 A、B 同为 0，Y 才会上升到 1。",
                8=>"S = (A XOR B) XOR Cin。左侧第二个异或门的输入 A 来自第一个异或门的输出。",
                9=>"传播项是 Cin 与 (A XOR B) 的逻辑与。若 A 与 B 不同，输入进位将传到下一位。",
                10=>"输出进位来自两项的或，分别是 A AND B、Cin AND (A XOR B)。",
                11=>"EN 打开时，时钟上升沿采样 SUM。左图的 D 已经过使能选择器，CLK 显示脉冲结束后的低电平。",
                _=>"颜色按静态栅电平区分导通和截止。输出由整片的开关真值表计算。"
            })+"   ·   ? 表示内部节点无唯一静态值。";
            host.InvalidateVisual();
        }
        void Select(int n,bool focus){
            m.Select(b.Cells[which],n);if(v!=null&&focus)v.Target(m.Cell,n,n>=0);
            chips.Children.Clear();
            var c=m.Chip!;var st=m.Local(c);
            foreach(var (k,t) in c.M.Mos.Index()){
                int id=k;
                LabButton(chips,$"T{c.FirstDevice+k}  {(t.P?"P":"N")}  {(t.Conducts(st)?"通":"断")}",()=>Select(id,false),k==n,PinData(c,t,st));
            }
            Info();
        }
        void Choose(int index){
            which=index;row.Children.Clear();
            foreach(var (k,name) in LogicBench.Names.Index()){
                int indexCopy=k;LabButton(row,name,()=>Choose(indexCopy),index==k,d.Chips[b.Cells[k]].Name);
            }
            if(v!=null){
                v.Camera.Yaw=-13;v.Camera.Pitch=33;v.Camera.Gain=1;
                v.Mask=VolumeStack.All;v.Ceiling=6;v.Section=0;
            }
            Select(-1,true);
        }
        host.Draw=i=>{
            double left=Math.Clamp(i.W*.33,Math.Min(242,i.W*.5),355),pad=13,center=left*.5;
            var viewport=new Rect(left+10,0,Math.Max(4,i.W-left-10),i.H);
            i.Rect(0,0,left,i.H,"#0B151F",7,Line);
            var c=m.Chip!;var master=c.M;var st=m.Local(c);
            i.T("01   顶层激励",pad,12,12.5,Ice,true);
            void ButtonAt(Rect r,string title,string key,Action go,bool active=false,string tip=""){
                bool hot=i.Over(r);
                i.Rect(r.Left,r.Top,r.Width,r.Height,active?Teal:hot?Line2:"#142535",5,active?"#428277":Line2);
                i.T(title,r.Left+r.Width/2,r.Top+(r.Height-18)/2,12.4,active?Mint:Bright,true,0,r.Width-4,.5);
                i.Target(r,"bench-"+key,go,tip,caption:title);
            }
            double w=(left-2*pad+4)/4;
            for(int k=0;k<4;k++){
                int bit=k;bool value=(b.Vector&(1<<k))!=0;
                ButtonAt(new(pad+k*w,40,w-4,30),LogicBench.Pins[k].ToUpperInvariant()+" "+(value?1:0),"input-"+k,
                    ()=>{b.Set(b.Vector^(1<<bit));Select(m.Mos,false);},value,"切换顶层输入");
            }
            i.T("02   "+c.Name+"   /   "+master.Name,pad,89,12.3,Sub,true,1,left-21);
            double y=161;
            var (kind,label)=GateGlyph(master);
            string Hue(int q)=>q==1?Mint:Ice;
            for(int n=0;n<master.InPins.Length;n++){
                int pin=master.InPins[n];string col=Hue(st[pin]);double v0=y+(n-(master.InPins.Length-1)*.5)*22;
                i.L(center-65,v0,center-22,v0,col,1.8);
                i.T(master.Pins[pin]+" "+st[pin],center-72,v0-9,12,col,true,1,center-74,1);
                i.Circle(center-65,v0,3,col);
            }
            int output=master.OutPins.Single(),level=st[output];
            i.L(center+20,y,center+62,y,Hue(level),1.8);i.Circle(center+62,y,3,Hue(level));
            i.T(master.Pins[output]+" "+level,center+68,y-9,12,Hue(level),true,1,center-69);
            var gateRect=new Rect(center-47,y-36,96,72);
            GateBody(i,kind,center,y,i.Over(gateRect)?"#433723":"#29261F",Gold,1.9);
            i.T(label,kind is Kind.Invert or Kind.Buffer?center-14:center,y-10,14,Gold,true,1,65,.5);
            i.Target(gateRect,"bench-gate",()=>{if(v!=null){v.Ceiling=6;v.Section=0;}Select(-1,true);},"定位整个标准单元");
            i.T("03   端口读数",pad,218,12.5,Ice,true);
            string[] outputs=["nand_ab","sum","cout","q"];
            for(int k=0;k<4;k++){
                string key=outputs[k];int col=k%2;var x=pad+col*(left-2*pad+8)*.5;var h=244+(k/2)*29;
                i.T(key,x,h,12,Sub,true,1,(left-2*pad)*.5-19);
                i.T(b.Read(key).ToString(),x+(left-2*pad)*.5-18,h,13,Hue(b.Read(key)),true,1);
            }
            ButtonAt(new(pad,311,left-2*pad,30),$"时钟脉冲    ·    {b.Pulses}","clock",()=>{b.Clock();Select(m.Mos,false);});
            ButtonAt(new(pad,350,left-2*pad,30),"复位","reset",()=>{b.Reset();Select(m.Mos,false);});
            if(which==2&&i.H>=473){
                i.T("NAND   /   选择真值表的一列",pad,403,12.2,Sub,true);
                for(int j=0;j<4;j++){
                    int u=j;ButtonAt(new(pad+j*w,430,w-4,28),$"{j&1}{j>>1}→{(j==3?0:1)}","case-"+j,()=>{
                        b.Set((b.Vector&12)|u);Select(m.Mos,false);
                    },(b.Vector&3)==u);
                }
            }
            if(v==null||local==null||viewport.Width<10)return;
            i.Clip(viewport);
            if(v.Camera.Field.Size!=viewport.Size&&v.Chase){v.Camera.Field=viewport;v.Target(m.Cell,m.Mos,false);}
            i.D.DrawImage(v.Draw(viewport,-1,i.Dpi),viewport);GateCaption(i,v,viewport,true);
            double xx=viewport.X+9;
            void View(string label,string key,Action act,bool active,double length=58){
                if(xx+length>viewport.Right)return;
                ButtonAt(new(xx,9,length,27),label,key,()=>{act();Info();},active);
                xx+=length+5;
            }
            View("单元","unit",()=>{v.Section=0;v.Ceiling=6;v.Target(m.Cell,m.Mos);},v.Chase);
            View("全片","all",()=>{v.Whole();v.Ceiling=18;},v.Camera.Span>d.Width*.65);
            View("布线","routing",()=>v.Ceiling=v.Ceiling==6?12:6,v.Ceiling>6);
            View("剖切","cut",()=>v.CutAt((v.Section+1)%3),v.Section>0);
            View(m.Trace==TraceView.Conducting?"导通":m.Trace==TraceView.Toggle?"翻转":"材料","trace",
                ()=>m.Trace=m.Trace switch{TraceView.Conducting=>TraceView.Toggle,TraceView.Toggle=>null,_=>TraceView.Conducting},m.Trace!=null);
            double yf=viewport.Bottom-31;
            i.Rect(xx=viewport.Left+9,yf,Math.Min(459,viewport.Width-18),23,"#DE0A1620",4);
            i.T($"{master.Name}   ·   {master.Mos.Length} MOS    /    滚轮缩放    拖动旋转    Shift 拖动平移",xx+9,yf+3,11.8,Bright,true,0,viewport.Width-42);
            i.Pop();
        };
        host.Pan=(pt,motion)=>{
            if(v==null||!v.Camera.Field.Contains(pt))return;v.Chase=false;
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))v.Camera.Shift(motion);else v.Camera.Orbit(motion);
            host.InvalidateVisual();
        };
        host.Wheel=(pt,delta)=>{
            if(v==null||!v.Camera.Field.Contains(pt))return;
            v.Chase=false;v.Camera.Scroll(pt,delta,v.Hit(pt)?.Prism.Top??v.Camera.Z);host.InvalidateVisual();
        };
        host.Tap=(pt,twice)=>{
            if(v==null||v.Hit(pt) is not {} h||h.Cell<0)return;
            int k=Array.IndexOf(b.Cells,h.Cell);
            if(k<0){status.Text="相邻实例 "+d.Chips[h.Cell].Name+"  ·  "+d.Chips[h.Cell].M.Name+"。点上方标签返回可激励的教学门。";return;}
            if(k!=which)Choose(k);
            if(h.Prism.Mos>=0)Select(h.Prism.Mos,twice);
        };
        host.CursorText=pt=>{
            if(v==null||v.Hit(pt) is not {} h)return null;
            string text=v.World.Label(h.Prism);if(h.Cell<0)return text;
            var c=d.Chips[h.Cell];text+="  ·  "+c.Name+"  "+c.M.Name;
            if(h.Prism.Mos>=0)text+="\nT"+(c.FirstDevice+h.Prism.Mos)+"   "+PinData(c,c.M.Mos[h.Prism.Mos],m.Local(c));
            return text;
        };
        Choose(initial);
    }
}

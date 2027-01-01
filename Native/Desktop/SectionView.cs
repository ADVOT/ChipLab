using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    HeightProfile[]? heights;
    sealed class SectionScope
    {
        public required StackPatch Patch;
        public readonly SectionCamera View=new();
        public required HeightProfile Profile;
        public required SliceShape? Focus;
        public required int X,Y;
        public int Cut,Paint;
        public uint Mask;
        public bool Solo;
        public Action Refresh=null!;
        public Action<int> SetCut=null!;
        public Action Return=null!;
    }
    void ShowSection()=>OpenSection();
    SectionScope? OpenSection(){
        if(Glass is not Micro m||!RealLayer)return null;
        try{
            heights??=HeightProfile.Load(Path.Combine(App.Data,"Silicon","stack.json"));
        }catch(Exception ex)when(ex is IOException or InvalidDataException or System.Text.Json.JsonException){
            if(App.Testing)throw;
            Notify("无法读取 PDK 高度表   ·   "+ex.Message);return null;
        }
        var d=m.D;var c=m.Chip;
        var rect=c?.Bounds.Expand(430)??new NmRect((int)m.X-2600,(int)m.Y-1960,(int)m.X+2600,(int)m.Y+1960);
        if(m.PortFocus>=0&&m.Ports?.Terminals.FirstOrDefault(v=>v.Net==m.PortFocus) is {} terminal)
            rect=terminal.Box().Expand(2080);
        if(rect.Width>47000||rect.Height>47000)rect=new(rect.X-3000,rect.Y-3000,rect.X+3000,rect.Y+3000);
        var patch=new StackPatch(d,rect);
        var local=patch.Shapes.Where(b=>b.Cell==m.Cell&&b.Cell>=0);
        SliceShape? First(IEnumerable<SliceShape> list)=>list.Select(b=>(SliceShape?)b).FirstOrDefault();
        SliceShape? focus=null;
        if(m.Mos>=0)focus=First(local.Where(b=>b.Mos==m.Mos&&b.Layer==6));
        if(focus==null&&m.Node>=0)focus=First(local.Where(b=>b.Node==m.Node));
        if(focus==null&&m.Net>=0)focus=First(patch.Shapes.Where(b=>b.Net==m.Net).OrderByDescending(b=>b.Layer==m.MaskAt));
        if(focus==null)focus=First(local.Where(b=>b.Mos>=0&&b.Layer==6))??First(local)??First(patch.Shapes);
        var q=new SectionScope{Patch=patch,Profile=heights[0],Mask=(Films.Local|(1u<<10))&patch.Available,Focus=focus,
            X=focus?.Rect.X??rect.X,Y=focus?.Rect.Y??rect.Y};
        if(focus.HasValue)q.Mask|=1u<<focus.Value.Layer;
        if(q.Mask==0)q.Mask=patch.Available;
        var s=Sheet("工艺剖面    /    "+(c==null?d.Report.Top:c.Name+"   ·   "+c.M.Name),
            $"从 {d.Report.Top} 的 GDS 裁取 {Um(rect.Width)} × {Um(rect.Height)} μm。可点选图形查看实际归属，转动观察接触孔，或沿栅极切开。",1024,809);
        var stage=q.View;
        var actions=new WrapPanel();s.Children.Add(actions);
        var mainArea=GridOf([-1,13,207],[-1]);
        mainArea.Height=Math.Clamp(ActualHeight-465,308,474);
        mainArea.Add(Box(stage,Bg,Line2,4));
        var layers=new StackPanel();
        var side=GridOf([-1],[0,-1,0]);mainArea.Add(side,2);
        var map=new Sketch{Height=mainArea.Height>380?116:87};
        side.Add(map.Margin(0,6,2),0,2);
        var bands=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=layers};
        side.Add(bands,0,1);
        var layerTitle=GridOf([-1,0],[0]);
        layerTitle.Add(Txt("制造层    /    Z",12.5,Sub,true));
        var modelSwitch=Btn("",()=>{q.Profile=heights[q.Profile==heights[0]?1:0];q.Refresh();},tip:"切换 Magic 提取高度与 KLayout D25 显示高度");
        modelSwitch.Padding=new(8,4,8,4);
        layerTitle.Add(modelSwitch,1);side.Add(layerTitle.Margin(2,0,9,6));
        s.Children.Add(mainArea.Margin(0,4,0,9));
        var row=GridOf([0,12,-1,12,0],[0]);
        var cutText=Txt("",12.2,Ice,true,true);row.Add(cutText);
        var slider=new Slider{VerticalAlignment=VerticalAlignment.Center,Minimum=0,Maximum=1,SmallChange=1,LargeChange=100,TickFrequency=1,IsSnapToTickEnabled=true};
        row.Add(slider,2);bool setting=false;
        var hand=Txt("",12,Sub);row.Add(hand,4);
        s.Children.Add(row);
        var note=GridOf([-1,160],[0,0,0]);
        var title=Txt("",14,Bright,true,true);
        var tags=Txt("",12.5,Sub,false,true);
        var pins=Txt("",12.5,Mint,false,true);
        note.Add(title);note.Add(tags.Margin(0,5,4),0,1);note.Add(pins.Margin(0,4,4),0,2);
        var jump=Btn("回到版图",()=>q.Return(),"right","在 L4 定位当前选中形状",true);
        note.Add(jump.Margin(12,4,0,4),1,0,1,3);
        s.Children.Add(Box(note,"#0C1620",Line,6,new(12,9,11,9)).Margin(0,11));
        var legend=Txt("",12.2,Sub);s.Children.Add(legend.Margin(0,9));
        var explain=Para("",11.7,Dim);s.Children.Add(explain.Margin(0,4));
        bool Same(SliceShape b)=>q.Focus is {} hit&&(b==hit||b.SameDevice(hit)||b.SameSignal(hit));
        int Value(SliceShape b,bool old=false){
            if(b.Cell>=0&&b.Node>=0)return m.Local(d.Chips[b.Cell],old)[b.Node];
            if(b.Net>=0)return (old?m.Old:m.V)[b.Net];
            return -2;
        }
        string ColorFor(SliceShape b){
            bool target=q.Focus is {} hit&&(b.SameDevice(hit)||b.Cell==hit.Cell&&b.Source==hit.Source&&b.Mos==hit.Mos);
            if(q.Paint==0)return target?"#FFDE75":MaskColor(b.Layer);
            if(q.Paint==3){
                if(b.Mos<0)return b.Layer==6?"#814F46":b.Layer==4?"#506446":"#344655";
                var chip=d.Chips[b.Cell];var f=chip.M.Mos[b.Mos];return f.Conducts(m.Local(chip))?(f.P?Gold:Mint):"#515665";
            }
            int v=Value(b),past=Value(b,true);
            if(q.Paint==2)return past==v?"#405363":v==1?Gold:v==0?Ice:Lilac;
            return v switch{0=>Ice,1=>Gold,-1=>Lilac,_=>"#41515A"};
        }
        void Describe(SliceShape? item){
            item??=q.Focus;
            if(item is not {} b){title.Text="没有选中图形";tags.Text=pins.Text="";return;}
            var info=Stencil.Masks[b.Layer];var band=q.Profile[b.Band];var r=b.Rect;
            string id=b.Cell<0?"顶层布线":d.Chips[b.Cell].Name+"  /  "+d.Chips[b.Cell].M.Name;
            string location=b.Cell<0?"R"+b.Source:"S"+b.Source;
            string pin=b.Net>=0?d.Nets[b.Net]:b.Node>=0?d.Chips[b.Cell].M.Nodes[b.Node]:"";
            int v=Value(b),old=Value(b,true);
            string bit=v< -1?"":old==v?"   "+VText(v):"   "+VText(old)+" → "+VText(v);
            title.Text=info.Name+"   "+info.Gds+"     "+id+"     "+pin+bit;
            tags.Text=$"X {r.Left}…{r.Right}    Y {r.Bottom}…{r.Top}    Z {band.Bottom:0.#}…{band.Top:0.#} nm    {location}";
            pins.Foreground=B(b.Mos>=0?Mint:Sub);
            if(b.Mos>=0){
                var owner=d.Chips[b.Cell];var t=owner.M.Mos[b.Mos];
                string pins4(string name,int k)=>name+" "+m.S.Node(owner,k)+"="+VText(m.Local(owner)[k]);
                pins.Text=$"T{owner.FirstDevice+b.Mos}  {t.Type}  "+(t.Conducts(m.Local(owner))?"导通":"截止")+"    "+
                    string.Join("   ",pins4("G",t.Gate),pins4("D",t.Drain),pins4("S",t.Source),pins4("B",t.Bulk));
            }else pins.Text=info.Title+"  ·  "+(b.Band==22?"接在多晶硅上的局部接触孔。":b.Layer==7?"接在扩散区或阱接触上的局部接触孔。":info.Note);
            title.ToolTip=title.Text;tags.ToolTip=tags.Text;pins.ToolTip=pins.Text;
        }
        void Render(){
            var items=patch.Section(q.Mask,q.Cut==1?q.Y:null,q.Cut==2?q.X:null);
            if(q.Solo)items=items.Where(Same);
            string plane=q.Cut==1?"X–Z":q.Cut==2?"Y–Z":"3D";
            string time=m.Wave==null?"稳态":m.Wave.Timed?"SDF "+Points(m.Wave):Points(m.Wave);
            stage.Note=plane+"   /   "+q.Profile.Name+"   /   "+time;
            stage.Build(patch,items,q.Profile,ColorFor);
            map.InvalidateVisual();Describe(null);
            cutText.Text=q.Cut==0?$"{stage.Count:N0} 个形体":$"{(q.Cut==1?'Y':'X')} = {(q.Cut==1?q.Y:q.X)} nm";
            jump.IsEnabled=q.Focus.HasValue;
            legend.Text=(q.Paint switch{0=>"各层按材质着色，浅黄标记选中的图形或管子。",1=>"橙 1　蓝 0　紫 Z　灰色区域无独立节点。",
                2=>"橙色变为 1，蓝色变为 0，紫色变为 Z。灰色表示没有翻转。",_=>"金色 P 管、绿色 N 管表示导通。导通取决于栅电平，不能据此判断电流。"})
                +(q.Solo?"   已隔离所选网络与器件。":"")+"   /   "+(m.Wave?.Timed==true?"SDF 数字估算，输入引脚计入线延时。":"局部开关按数字状态求值。");
        }
        void SetCut(int mode){
            q.Cut=mode;
            if(mode!=0&&q.Focus is {} hit){q.X=hit.Rect.X;q.Y=hit.Rect.Y;}
            Update();stage.Fit(mode);
        }
        void Update(){
            setting=true;
            map.Visibility=q.Cut==0?Visibility.Collapsed:Visibility.Visible;
            slider.Visibility=q.Cut==0?Visibility.Collapsed:Visibility.Visible;
            if(q.Cut!=0){
                slider.Minimum=q.Cut==1?rect.Bottom:rect.Left;
                slider.Maximum=(q.Cut==1?rect.Top:rect.Right)-1;
                slider.Value=q.Cut==1?q.Y:q.X;
            }
            setting=false;
            hand.Text=q.Cut==0?"拖动旋转    ·    右键平移    ·    滚轮缩放    ·    点击锁定":"滑动移动剖面    ·    Shift + 滚轮微调 1 nm";
            actions.Children.Clear();
            void Tool(string name,Action doIt,bool on=false,string tip=""){
                var b=Btn(name,doIt,tip:tip);b.Padding=new(9,5,9,5);
                b.Content=Txt(name,12.7,on?Mint:Sub,on);
                if(on){b.Background=B(Teal);b.BorderBrush=B("#326B60");}
                actions.Children.Add(b.Margin(0,0,5,5));
            }
            Tool("立体",()=>SetCut(0),q.Cut==0);
            Tool("X–Z",()=>SetCut(1),q.Cut==1);
            Tool("Y–Z",()=>SetCut(2),q.Cut==2);
            Tool("俯视",()=>{SetCut(0);stage.Fit(0,true);});
            void Mask(string label,uint mask){
                uint a=mask&patch.Available;
                Tool(label,()=>{q.Mask=a;q.Solo=false;Update();stage.Fit(q.Cut);},q.Mask==a&&!q.Solo);
            }
            Mask("栅极",Films.Devices&~(1u<<7));
            Mask("至 M1",Films.Local|(1u<<10));Mask("全部",Films.Main);
            Tool("隔离",()=>{if(q.Focus.HasValue){q.Solo=!q.Solo;Update();stage.Fit(q.Cut);}},q.Solo,"只显示选定的器件和可见层上与其同网的图形");
            Tool(new[]{"掩膜色","电平","翻转","导通"}[q.Paint]+"  ⟳",()=>{
                q.Paint=(q.Paint+1)%4;if(q.Paint==3){q.Mask=Films.Devices&~(1u<<7)&patch.Available;q.Solo=false;stage.Fit(q.Cut);}
                Update();
            },q.Paint>0,"切换工艺层、节点电平、翻转与 MOS 导通着色");
            if(m.S.HasPrevious){
                Tool("‹ 事件",()=>{DieStep(-1);Render();},false,"传播事件后退");
                Tool("事件 ›",()=>{DieStep(1);Render();},false,"传播事件前进");
            }
            Tool("复位视角",()=>stage.Fit(q.Cut));
            modelSwitch.Content=Txt(q.Profile.Name+"  ⇄",12,Ice,true);
            modelSwitch.ToolTip=q.Profile.File+"\nSHA256  "+q.Profile.Sha256;
            double offset=bands.VerticalOffset;
            layers.Children.Clear();
            for(int i=18;i>=0;i--){
                int k=i;if(!Films.Show(patch.Available,k))continue;
                var z=q.Profile[k];var info=Stencil.Masks[k];bool on=Films.Show(q.Mask,k);
                var line=GridOf([14,8,-1,83],[0]);line.Add(new Border{Background=on?B(MaskColor(k)):Brushes.Transparent,
                    BorderBrush=B(on?MaskColor(k):Line2),BorderThickness=new(1),Width=12,Height=12,CornerRadius=new(2)});
                line.Add(Txt(info.Name,12.3,on?Bright:Dim,on,true),2);
                string height=k==7&&patch.Shapes.Any(b=>b.Band==22)?"两种落点":$"{z.Height:g} nm";
                line.Add(Txt(height,11.8,on?Sub:Dim,false,k!=7),3).HorizontalAlignment=HorizontalAlignment.Right;
                var b=Btn("",()=>{q.Mask^=1u<<k;Update();},tip:info.Gds+"  "+info.Title+"\n"+info.Note+"\n"+z.Token+"   "+z.Bottom+" … "+z.Top+" nm",flat:true);
                b.Content=line;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=new(4,4,6,4);
                layers.Children.Add(b.Margin(0,0,6,2));
            }
            bands.ScrollToVerticalOffset(offset);
            explain.Text="横向取自 GDS。Z 为 "+q.Profile.Name+" 的建模高度，零点在有源区表面。此视图省略氧化层、介质和工艺标记，栅与沟道绝缘。两种高度表互相独立，均非实测截面。";
            Render();
        }
        slider.ValueChanged+=(_,e)=>{if(setting)return;if(q.Cut==1)q.Y=(int)e.NewValue;else q.X=(int)e.NewValue;Render();};
        stage.Annotate=i=>CutLabels(i,q,m);
        double MapScale(double w,double h)=>Math.Min((w-16)/rect.Width,(h-14)/rect.Height);
        map.Draw=i=>{
            double scale=MapScale(i.W,i.H);
            if(scale<=0)return;
            double X(int x)=>i.W*.5+(x-rect.X)*scale;
            double Y(int y)=>i.H*.5-(y-rect.Y)*scale;
            i.Rect(0,0,i.W,i.H,Bg,5,Line);
            i.Rect(X(rect.Left),Y(rect.Top),rect.Width*scale,rect.Height*scale,"#14252E",0,Line2);
            foreach(var f in patch.Shapes.OrderBy(x=>x.Layer)){
                if(f.Layer>6)continue;
                i.Rect(X(f.Rect.Left),Y(f.Rect.Top),f.Rect.Width*scale,f.Rect.Height*scale,
                      q.Focus is {} h&&f.SameDevice(h)?Gold:MaskColor(f.Layer));
            }
            if(q.Cut==1){
                i.L(X(rect.Left)-7,Y(q.Y),X(rect.Right)+7,Y(q.Y),Bg,3.2);
                i.L(X(rect.Left)-7,Y(q.Y),X(rect.Right)+7,Y(q.Y),Bright,1.45);
            }else{
                i.L(X(q.X),Y(rect.Bottom)+5,X(q.X),Y(rect.Top)-5,Bg,3.2);
                i.L(X(q.X),Y(rect.Bottom)+5,X(q.X),Y(rect.Top)-5,Bright,1.45);
            }
        };
        void MoveCut(Point p){
            double w=map.ActualWidth,h=map.ActualHeight,s=MapScale(w,h);if(s<=0)return;
            double nm=q.Cut==1?rect.Y-(p.Y-h*.5)/s:rect.X+(p.X-w*.5)/s;
            slider.Value=Math.Clamp(Math.Round(nm),slider.Minimum,slider.Maximum);
        }
        map.Tap=(pt,twice)=>MoveCut(pt);map.Pan=(pt,step)=>MoveCut(pt);
        map.ToolTip="俯视图中的白线是切面，点击或拖动改变位置。";
        stage.Hover=Describe;stage.Choose=b=>{q.Focus=b;Render();};
        stage.Scrub=step=>slider.Value+=step;
        q.Return=()=>{
            if(q.Focus is not {} b)return;
            CloseSheet();
            m.Mask|=1u<<b.Layer;
            if(b.Mos>=0){m.DeviceMode=true;m.Mask=Films.Devices;}
            else m.DeviceMode=b.Layer<8;
            m.FrameBox(b.Rect.Expand(540),.78);
            LockGlass(m,b.Cell,b.Mos,b.Net,b.Node,b.Layer);
        };
        q.Refresh=Update;q.SetCut=SetCut;
        SetCut(0);return q;
    }
    static void CutLabels(Ink i,SectionScope q,Micro m){
        if(q.Cut==0||q.Focus is not SliceShape f||f.Cell<0||f.Mos<0)return;
        var c=m.D.Chips[f.Cell];var t=c.M.Mos[f.Mos];var r=c.DeviceBox(f.Mos);
        var w=q.Patch.Window;bool yz=q.Cut==2;
        if(yz?q.X<r.Left||q.X>=r.Right:q.Y<r.Bottom||q.Y>=r.Top)return;
        Point At(int x,int y,double z)=>q.View.Project(new((x-w.X)*.001,(y-w.Y)*.001,z*.001));
        var center=At(r.X,r.Y,q.Profile[6].Top*.5);
        var limits=new Rect(5,3,i.W-10,i.H-6);
        bool Tag(Point p,double dx,double dy,string label,double length,string color){
            if(!limits.Contains(p)||length<15)return false;
            double x=Math.Clamp(p.X+dx,7+length*.5,i.W-7-length*.5);
            double y=Math.Clamp(p.Y+dy,18,i.H-18);
            if(Math.Abs(y-p.Y)<17)return false;
            i.L(p.X,p.Y,x,y,Bg,2.8);i.L(p.X,p.Y,x,y,color,1.1);
            i.Circle(p.X,p.Y,2.6,color,Bg);
            i.Rect(x-length*.5,y-12,length,24,"#F2101C27",4,color,.85);
            i.T(label,x,y-8,12.1,color,true,1,length-5,.5);
            return true;
        }
        if(Films.Show(q.Mask,6)){
            int value=m.Channel(c,t.Gate);
            string part=yz?"W "+r.Height:"L "+r.Width;
            Tag(center,0,-54,"G "+VText(value)+"   "+part+" nm",137,Gold);
        }
        if(yz||q.Solo||!Films.Show(q.Mask,4))return;
        bool dl=t.DrainLeft!=((c.Flip&1)!=0);
        for(int side=0;side<2;side++){
            bool left=side==0,drain=left==dl;int k=drain?t.Drain:t.Source;
            int x=left?r.Left-1:r.Right;
            var b=q.Patch.Shapes.FirstOrDefault(b=>b.Cell==f.Cell&&b.Node==k&&b.Layer==4&&b.Rect.Contains(x,q.Y));
            if(b.Rect.Width<1)continue;
            var pin=At(b.Rect.X,q.Y,q.Profile[4].Bottom*.46);
            double dx=left?Math.Min(-12,center.X-pin.X-53):Math.Max(12,center.X-pin.X+53);
            Tag(pin,dx,48,(drain?"D ":"S ")+VText(m.Channel(c,k)),50,Mint);
        }
    }
}

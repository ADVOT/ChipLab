using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // Literal coordinates inside the GDS. Hover and click share the same
    // channel hit test, including the transforms for mirrored placement rows.
    readonly record struct Hit(int Cell,int Mos,int Net,int Node,int Layer,int X,int Y,int Pad=0);
    Hit InspectPoint(Micro m,Point pt,bool wireFirst=false){
        var a=m.ToLayout.Transform(pt);int x=(int)Math.Floor(a.X),y=(int)Math.Floor(a.Y);
        int j=m.D.FindCell(x,y);
        var res=new Hit(j,-1,-1,-1,-1,x,y);
        bool transistors=Films.Show(m.Mask,4)&&Films.Show(m.Mask,6);
        if(j>=0){
            var c=m.D.Chips[j];var master=c.M;
            if(transistors&&!wireFirst&&m.Scale>=.012)
                for(int k=0;k<master.Mos.Length;k++)if(c.DeviceBox(k).Contains(x,y))
                    return new(j,k,-1,-1,6,x,y);
            for(int n=master.Masks.Length-1;n>=0;n--){
                var item=master.Masks[n];
                if(!Films.Show(m.Mask,item.Layer)||!c.Transform(item.Rect).Contains(x,y))continue;
                if(res.Layer<0||item.Net>=0)res=new(j,-1,c.PinNet(item.Net),item.Net,item.Layer,x,y);
                if(item.Net>=0)break;
            }
        }
        if(!m.DeviceMode||wireFirst||res.Layer<0){
            List<int> tracks=[];
            m.D.Tracks.Query(new(x,y,x+1,y+1),tracks);
            int top=-1;
            foreach(int z in tracks){
                var r=m.D.Routes[z];
                if(r.Layer>top&&Films.Show(m.Mask,r.Layer)&&r.Rect.Contains(x,y)){
                    top=r.Layer;res=new(j,-1,r.Net,-1,r.Layer,x,y);
                }
            }
        }
        if(m.Ring?.Hit(x,y,m.Mask) is WrapperShape extra&&res.Mos<0&&extra.Mask.Layer>=res.Layer)
            return new(-1,-1,extra.Mask.Net,-1,extra.Mask.Layer,x,y,extra.Site);
        if(m.Ring!=null&&m.ShowWindows&&res.Net<0&&j<0&&m.Ring.Pads.FirstOrDefault(t=>t.Window.Contains(x,y)) is {} window)
            return new(-1,-1,window.Net,-1,-1,x,y,window.Id);
        return res;
    }
    static string Um(int nm)=>(nm*.001).ToString("0.###");
    static string Nm(double n)=>n>=1e6?(n/1e6).ToString("0.###")+" mm":n>=1000?(n/1000).ToString("0.###")+" μm":n.ToString("0.#")+" nm";
    static string PathLabel(Micro m,int idx){
        if(idx<0)return "";
        int u=m.S.UnitOf[idx];
        if(u>=0)return m.S.F.Owner(u).Path;
        var p=m.D.Chips[idx];
        if(m.S.ProgramIndex[idx]>=0)return "IM  /  程序位 "+m.S.ProgramIndex[idx];
        if(p.M.Name.StartsWith("decap"))return "去耦电容 · 电源网络";
        if(p.M.Name.StartsWith("tap"))return "阱与衬底接触";
        if(p.M.Name.StartsWith("diode"))return "天线保护";
        if(p.M.Name.StartsWith("fill"))return "填充单元";
        if(p.M.Name.StartsWith("conb"))return "常量驱动";
        foreach(int k in p.M.OutPins)if(p.Nets[k] is int net&&net>1){
            var a=m.S.DriverSource[net];
            if(a>=0&&m.S.UnitOf[a]>=0)return "缓冲 · "+m.S.F.Owner(m.S.UnitOf[a]).Path;
            if(m.S.WireOf[net]==m.S.F.Source.Clk)return "时钟分配树";
        }
        return "物理互连与接口";
    }
    string? DieHint(Point pt){
        if(Glass is not Micro m||!m.Field.Contains(pt))return null;
        var h=InspectPoint(m,pt,Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        if(h.Pad>0&&m.Ring is ProbeFrame frame){
            var t=frame.Pads[h.Pad-1];
            return $"{PadLabel(t)}    {t.Name} = {ProbeLevel(m,t)}   ·   {PadSide(t)}侧\n{frame.Library}    /    {(h.Layer<0?"开口 76/20":Stencil.Masks[h.Layer].Name)}\n单击高亮整条线网，双击放大焊盘";
        }
        string who=h.Cell>=0?$"{m.D.Chips[h.Cell].Name}    {m.D.Chips[h.Cell].M.Name}":"";
        if(h.Mos>=0){
            var p=m.D.Chips[h.Cell];var t=p.M.Mos[h.Mos];
            return $"T{p.FirstDevice+h.Mos}    {t.Type}   ·   栅 {m.S.Node(p,t.Gate)} = {m.Channel(p,t.Gate)}   ·   {(t.Conducts(m.Local(p))?"导通":"截止")}\n{who}\n双击放大沟道 · Ctrl 点击上方布线";
        }
        string what=h.Layer<0?"":Stencil.Masks[h.Layer].Title;
        if(h.Net>=0)what+=$"    {m.D.Nets[h.Net]} = {m.V[h.Net]}";
        if(h.Cell<0&&h.Net<0)return null;
        return string.Join("\n",new[]{who,PathLabel(m,h.Cell),what,"双击放大  ·  "+Um(h.X)+" , "+Um(h.Y)+" μm"}.Where(t=>t!=""));
    }
    void PickDie(Point pt,bool twice){
        if(Glass is not Micro m||!m.Field.Contains(pt))return;
        bool probe=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var h=InspectPoint(m,pt,probe);
        if(h.Pad>0&&m.Ring!=null){OpenPad(m,m.Ring.Pads[h.Pad-1],twice);return;}
        if(h.Cell<0&&h.Net<0){
            if(twice)m.ScaleAt(pt,2.35);
            else{UnlockGlass();following=true;}
            SetToolbar();Sync();return;
        }
        if(twice&&h.Cell>=0&&h.Mos<0&&!probe){EnterMicro(h.Cell);return;}
        bool local=m.Scale>=.01||probe||h.Cell<0;
        // In the overview a click selects the actual placed instance, without
        // falsely declaring a sub-pixel transistor to be the user's target.
        if(!local){LockGlass(m,h.Cell);return;}
        LockGlass(m,h.Cell,h.Mos,h.Net,h.Node,h.Layer,twice&&h.Mos>=0);
        if(twice&&h.Net>=0)CenterNet();
    }
    void DieStep(int direction){
        Stop();
        if(Glass is not Micro m)return;
        if(!m.S.HasPrevious){Notify("先推进一个边沿或一个时钟，再观察这次变化如何传播");return;}
        if(m.Wave==null){
            try{m.Wave=new(m.S,m.Corner>=0?m.Timing:null,Math.Max(0,m.Corner));}
            catch(InvalidDataException e){if(App.Testing)throw;Notify("回放校验未通过 · "+e.Message);return;}
            if(direction>0)m.Wave.Seek(-1);
        }
        var w=m.Wave;if(w.Count==0){m.Wave=null;Notify("这两次采样之间没有可传播的变化");return;}
        m.Wire=null;m.Trace=TraceView.Toggle;
        w.Seek(w.Index+direction);Sync();
    }
    void SetTrace(TraceView? view){
        if(Glass is not Micro m)return;
        m.Wire=null;m.Trace=view;if(view!=TraceView.Toggle)m.Wave=null;
        Sync();
    }
    void SetFilms(uint flags,bool focus=false){
        if(Glass is not Micro m)return;
        m.Mask=flags;m.DeviceMode=focus;m.LeftFilter=0;
        Sync();
    }
    static string LegendInk(int mode)=>mode switch{1=>Ice,2=>Gold,_=>Mint};
    void DrawMicro(Ink i){
        if(Glass is not Micro m){
            i.T("版图尚未载入",26,38,22,Gold,true);
            i.T(MissingDie,26,79,13.3,Sub,false,0,i.W-52);return;
        }
        double w=i.W,h=i.H;
        double head=45,foot=h<380?33:40;
        double hud=foot;if(m.Wave!=null)foot+=52;
        Rect frame=new(0,head,w,Math.Max(1,h-head-foot));
        var field=new Rect(0,head+9,w,Math.Max(10,h-head-foot-18));
        m.Frame(field);int focus=MicroStage(m);
        i.Rect(frame.X,frame.Y,frame.Width,frame.Height,"#0C1519");
        i.Clip(frame);
        var v=m.FieldOfView(false);
        var pic=m.Expose(v,focus);
        Matrix map=m.ToScreen;
        var mat=new Matrix(1/v.P.PixelsPerNm,0,0,-1/v.P.PixelsPerNm,v.P.Left,v.P.Top);
        mat.Append(map);
        i.Transform(mat);
        i.D.DrawImage(pic,new(0,0,pic.PixelWidth,pic.PixelHeight));i.Pop();
        var boundary=m.Corners(new(0,0,m.D.Width,m.D.Height));
        i.Poly(boundary,"","#ABA288",.95);
        if(m.Ring is ProbeFrame outer)DrawRing(i,m,outer);
        if(m.Scale>.026){
            foreach(int j in v.Chips){
                var c=m.D.Chips[j];var box=c.Bounds;
                if(!c.M.Auxiliary&&m.Scale*c.M.Width>92){
                    var corners=m.Corners(box);
                    i.Poly(corners,"",Alpha(Bright,.23),.78);
                    var t=corners[0];var k=corners[1];var n=corners[3];
                    Point pt=t+(k-t)*.50+(n-t)*.5;
                    bool show=m.Legend&&j!=m.Cell&&m.Scale<.130;
                    if(show){
                        double size=Math.Clamp(box.Width*m.Scale-9,72,145);
                        var name=c.M.Name;
                        i.Rect(pt.X-size/2,pt.Y-11,size,22,"#D5102028",4);
                        i.T(name,pt.X,pt.Y-9,11.5,Bright,true,1,size-4,.5);
                    }
                }
            }
        }
        if(m.Wave is Propagation anim&&m.Scale<.012&&m.Legend){
            // Screen-size locators only, centred on affected real instances.
            var affected=anim.ActiveCells().Take(17).ToArray();
            if(affected.Length is >0 and <=16)foreach(int j in affected){
                var around=m.D.Chips[j].Bounds;
                var center=map.Transform(new Point(around.X,around.Y));
                i.Circle(center.X,center.Y,9,"","#B6081920",3.8);
                i.Circle(center.X,center.Y,9,"",Mint,1.45);
            }
        }
        if(m.Chip is Placement chip){
            var box=chip.Bounds;var p=m.Corners(box);
            var pin=map.Transform(new Point(box.X,box.Y));
            if(m.Scale*box.Width<8&&m.Scale*box.Height<8){
                i.Circle(pin.X,pin.Y,8,"",Gold,1.7);
                i.Circle(pin.X,pin.Y,2,Gold);
            }else{i.Poly(p,"","#CC142025",3.8);i.Poly(p,"",Gold,1.7);}
            if(m.Scale>.016&&m.Legend){
                var title=chip.Name+"   "+chip.M.Name;
                var anchor=p.OrderBy(q=>q.Y).First();
                double len=Math.Clamp(title.Length*7.3+20,142,245);
                if(p.Max(q=>q.X)>0&&p.Min(q=>q.X)<w&&p.Max(q=>q.Y)>frame.Top&&p.Min(q=>q.Y)<frame.Bottom){
                    double ax=Math.Clamp(anchor.X,8,Math.Max(9,w-len-8)),ay=Math.Clamp(anchor.Y-29,head+6,frame.Bottom-28);
                    i.Rect(ax,ay,len,25,"#F0101D25",4,Gold);
                    i.T(title,ax+8,ay+3,12.3,Gold,true,1,len-14);
                }
            }
            if(m.Scale>=.062&&Films.Show(m.Mask,6)&&Films.Show(m.Mask,4)){
                var state=m.Local(chip);
                for(int j=0;j<chip.M.Mos.Length;j++){
                    var t=chip.M.Mos[j];var b=chip.DeviceBox(j);
                    var r=m.Corners(b);bool chosen=j==m.Mos;
                    string hue=chosen?"#FFF2B2":t.P?"#FFCB88":"#87F3DC";
                    i.Poly(r,"",chosen?"#111F28":"#7D172120",chosen?5:2);
                    i.Poly(r,"",chosen?hue:Alpha(hue,.84),chosen?2.5:1);
                    if(m.Legend&&m.Scale*b.Width>=19&&m.Scale*b.Height>28){
                        Point q=map.Transform(new Point(b.X,b.Y));
                        string s=(t.P?"P":"N")+(j+1);
                        double labelW=s.Length>2?29:22;
                        bool on=t.Conducts(state);
                        i.Rect(q.X-labelW/2,q.Y-10,labelW,20,chosen?hue:"#E10A1A21",3,on?hue:Line2);
                        i.T(s,q.X,q.Y-9,11.4,chosen?Bg:hue,true,1,labelW,.5);
                    }
                }
            }
        }
        DrawTerminal(i,m);
        i.Pop();
        if(w>500&&h>360&&m.RelativeZoom>1.88)DrawLocator(i,m,frame);
        TopMicro(i,m,head);BottomMicro(i,m,hud);
        if(m.Wave is Propagation timeline)EventStrip(i,m,timeline,h-foot);
        if(m.LayerMenu)MaskMenu(i,m,frame);
    }
    void DrawLocator(Ink i,Micro m,Rect bounds){
        double r=i.W>720?120:84,x=i.W-r-12,y=bounds.Bottom-r-12;
        var outer=new Rect(x,y,r,r);
        i.Rect(x-4,y-4,r+8,r+8,"#F60E1C24",5,Line2);
        ThumbnailDie(i,outer);
        var p=Rect.Transform(m.Field,m.ToLayout);
        var b=m.Extent;
        var region=new Rect(x+(p.X-b.Left)/b.Width*r,y+r-(p.Bottom-b.Bottom)/b.Height*r,Math.Max(2,p.Width/b.Width*r),Math.Max(2,p.Height/b.Height*r));
        i.Clip(outer);
        i.Rect(region.X,region.Y,region.Width,region.Height,"#2239F0CE",0,"#EBFFEC",1.35);i.Pop();
        i.Target(outer,"map-center",()=>{
            var pt=i.Pointer;
            m.X=b.Left+Math.Clamp((pt.X-x)/r,0,1)*b.Width;
            m.Y=b.Bottom+Math.Clamp(1-(pt.Y-y)/r,0,1)*b.Height;
            scene.InvalidateVisual();
        },"点击缩略图，移动观察位置",Fit);
    }
    void TopMicro(Ink i,Micro m,double h){
        i.Rect(0,0,i.W,h,Pane);i.L(0,h-.5,i.W,h-.5,Line);
        double x=9;bool compact=i.W<690;
        void Tab(string label,string key,double width,bool on,string accent,Action clicked,string tip){
            var rect=new Rect(x,7,width,h-14);
            if(on||i.Over(rect))i.Rect(x,7,width,h-14,on?Alpha(accent,.13):Lift,5,on?Alpha(accent,.56):Line2);
            i.T(label,x+width*.5,12.5,12.3,on?accent:Sub,on,0,width-3,.5);
            i.Target(rect,key,clicked,tip,caption:label);x+=width+3;
        }
        Tab("原图","opt-raw",46,m.Trace==null&&m.Wire==null,Gold,()=>SetTrace(null),"只显示从 GDS 读取的掩膜几何");
        Tab(compact?"依赖":"数据依赖","opt-path",compact?47:72,m.Trace==TraceView.Dependency,Mint,()=>SetTrace(TraceView.Dependency),"所选计算依赖的门与布线。稳定的 0 和 1 也可能在路径上");
        Tab(compact?"翻转":"信号翻转","opt-change",compact?47:72,m.Trace==TraceView.Toggle,Ice,()=>SetTrace(TraceView.Toggle),"布线后门级数字求值中实际不同的线网。橙色 0→1，蓝色 1→0");
        Tab(compact?"导通":"沟道导通","opt-switch",compact?47:72,m.Trace==TraceView.Conducting,Gold,()=>SetTrace(TraceView.Conducting),"数字开关模型中由栅电平判定的通道。金色 P 管，绿色 N 管");
        x+=6;i.L(x,13,x,h-13,Line2);x+=8;
        Tab(m.Corner<0?"δ  ▾":"SDF ▾","timing-model",m.Corner<0?42:56,m.Corner>=0,Lilac,TimingMenu,"传播精度 · 等门延时或 SDF 九角回放");
        Tab("‹","delta-prev",26,false,Mint,()=>DieStep(-1),"后退一个事件 · [");
        string delta=m.Wave==null?"传播":m.Wave.Timed?"退出":$"δ{m.Wave.Index+1}/{m.Wave.Count}";
        Tab(delta,"delta",m.Wave==null||m.Wave.Timed?44:Math.Min(85,delta.Length*7+10),m.Wave!=null,Mint,()=>{
            if(m.Wave!=null){m.Wave=null;Sync();}
            else{DieStep(1);if(m.Wave!=null){m.Wave.Seek(-1);Sync();}}
        },m.Wave==null?"按所选精度重放上一次边沿的组合传播":"返回稳定态");
        Tab("›","delta-next",26,false,Mint,()=>DieStep(1),"前进一个事件 · ]");
        if(i.W-x>(compact?125:164))Tab(compact?"剖面":"3D 剖面","section-3d",compact?48:64,false,Sub,ShowSection,"立体剖面 · Z");
        x=Math.Max(x+3,i.W-(compact?72:96));
        Tab(compact?"图层":"制造层   ☷","mask-menu",compact?62:86,m.LayerMenu,Lilac,()=>{m.LayerMenu=!m.LayerMenu;scene.InvalidateVisual();},"选择 SKY130 版图的 22 种掩膜和标记层 · L");
    }
    void BottomMicro(Ink i,Micro m,double h){
        double y=i.H-h;
        i.Rect(0,y,i.W,h,Pane);i.L(0,y,i.W,y,Line);
        double cy=y+h*.5;double target=96/m.Scale;
        double exp=Math.Pow(10,Math.Floor(Math.Log10(target)));
        double n=target/exp;double measure=exp*(n>=5?5:n>=2?2:1);
        double bar=measure*m.Scale;
        i.L(14,cy,14+bar,cy,Gold,1.7);i.L(14,cy-4,14,cy+4,Gold,1.5);i.L(14+bar,cy-4,14+bar,cy+4,Gold,1.5);
        double a=bar+22;
        a+=i.T(Nm(measure),a,cy-9,12.2,Gold,true,1)+15;
        a+=i.T($"{m.RelativeZoom:0.#}×",a,cy-9,12.4,Bright,true,1)+16;
        string state=m.Trace switch{
            TraceView.Conducting=>"P 管  /  N 管", TraceView.Toggle=>"0→1  /  1→0",
            TraceView.Dependency=>m.Wave!=null?"传播中":MicroStage(m)<0?"各级依赖":C.Isolated?"访存依赖":Computer.Stages[focusStage]+" 依赖",
            _=>m.Wire==null?"掩膜原图":"所选布线分支"
        };
        if(m.Trace is TraceView.Toggle or TraceView.Conducting){
            string[] bits=state.Split("  /  ");a+=i.T(bits[0],a,cy-9,12.3,Gold,true)+10;
            a+=i.T(bits[1],a,cy-9,12.3,m.Trace==TraceView.Toggle?Ice:Mint,true);
        }else a+=i.T(state,a,cy-9,12.4,Sub,false);
        if(m.Ring!=null&&i.W-a>120){
            string label=(m.Wave?.Timed==true?"SDF 核心":m.Wave!=null?"δ 核心":"无源探针版")+(i.W-a>243?"   /   未含焊盘延时":"   ·   K");
            i.T(label,i.W-12,cy-9,12,Gold,false,0,i.W-a-17,1);
        }else if(i.W-a>130)i.T(m.Wave?.Timed==true?"SDF   /   "+m.Timing!.Header.Corners[m.Corner].Short:m.Wave!=null?"门级 δ    /    单位延时":"SKY130 HD    /    数字开关",i.W-12,cy-9,12,Dim,false,1,i.W-a-20,1);
    }
}

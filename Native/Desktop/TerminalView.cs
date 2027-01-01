using ChipLab.Silicon;
using Terminal=ChipLab.Silicon.Terminal;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    static string MetalTitle(Terminal t)=>Stencil.Masks[t.Layer].Name;
    static string TerminalInk(Micro m,Terminal t)=>t.Supply||m.V[t.Net]!=m.Old[t.Net]?Gold:t.Direction=="INPUT"?Ice:Mint;

    void TerminalView(){
        var m=Glass;
        if(m?.Ports is not {} ports){Notify("此版图未载入经核对的端子表");return;}
        var title=FullChip?(C.Piped?"流水线整片":"单周期整片"):MacroName;
        var page=Sheet("裸片端子    /    "+title,
            $"GDS 端子与 DEF 位置逐一核对。{ports.Signals} 个信号端、2 组供电网。圆点放大标示坐标，点击后按实际尺寸查看。这里不包含封装引线或静电保护焊盘。",865,703);
        var grid=GridOf([-1,16,252],[0,10,-1]);
        grid.Height=Math.Clamp(ActualHeight-396,320,442);
        var key=Row();
        foreach(var (name,color) in new[]{("●  输入",Ice),("●  输出",Mint),("●  本次翻转",Gold)})
            key.Children.Add(Txt(name,12.4,color,true).Margin(0,5,19));
        if(m.Probe is {} probe){
            var site=probe.Pads.FirstOrDefault(s=>s.Net==m.Net)??probe.Pads.FirstOrDefault(s=>s.Name=="clk")??probe.Pads[0];
            key.Children.Add(Btn("焊盘  "+PadLabel(site)+"  ·  "+site.Name,()=>OpenPad(m,site),tip:"放大实际引线与开口"));
        }
        grid.Add(key);
        var field=new TextBox{FontFamily=Fixed,FontSize=13.2,Text="",ToolTip="搜索端子，例如 clk、wb_data、hw_irq[3]"};
        var header=GridOf([0,-1],[0]);header.Add(Txt("搜索",12.6,Sub,true).Margin(0,6,9));
        header.Add(field,1);grid.Add(header,2);
        var sketch=new Sketch{InvalidateOnMove=true};grid.Add(sketch,0,2);
        var list=new StackPanel();
        var scroll=new ScrollViewer{Content=list,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        grid.Add(scroll,2,2);page.Children.Add(grid.Margin(0,6));
        var order=ports.Terminals.OrderBy(t=>t.Supply?2:t.Direction=="INPUT"?0:1)
            .ThenBy(t=>t.Bus,StringComparer.Ordinal).ThenBy(t=>t.Bit).ToArray();
        var shown=order;int over=-1;
        var tally=Txt("",12.5,Dim,true);var detail=Txt("",13.1,Bright,true,true);
        var footer=GridOf([-1,0],[0]);footer.Add(detail);footer.Add(tally,1);
        page.Children.Add(footer.Margin(0,14));
        var image=m.Expose(m.FieldOfView(preview:true),MicroStage(m),miniature:true);
        double Scale(double w,double h)=>Math.Min((w-32)/m.D.Width,(h-32)/m.D.Height);
        Point Project(Terminal t,double w,double h){
            double scale=Scale(w,h);var p=t.Box();
            return new Point(w*.5+(p.X-m.D.Width*.5)*scale,h*.5-(p.Y-m.D.Height*.5)*scale);
        }
        Terminal? Nearest(Point q){
            double w=sketch.ActualWidth,h=sketch.ActualHeight;
            if(Scale(w,h)<=0)return null;
            double best=100;Terminal? selected=null;
            foreach(var t in shown){
                if(t.Supply)continue;
                double distance=(Project(t,w,h)-q).LengthSquared;
                if(distance<best){best=distance;selected=t;}
            }
            return selected;
        }
        string Read(Terminal t)=>t.Name+"   "+t.Kind+"   "+SignalText(m,t.Net)+"   /   "+MetalTitle(t)+"   "+Um(t.Box().X)+" , "+Um(t.Box().Y)+" μm";
        void Hover(Terminal? pin){
            over=pin?.Net??-1;
            detail.Text=pin==null?"点击端子进入真实布线   ·   也可直接搜索端子名":Read(pin);
            sketch.InvalidateVisual();
        }
        sketch.Tap=(q,_)=>{if(Nearest(q) is {} t)OpenTerminal(m,t);};
        sketch.CursorText=q=>Nearest(q) is {} t?Read(t):null;
        sketch.Draw=i=>{
            if(i.W<50||i.H<50)return;
            i.Rect(0,0,i.W,i.H,"#0A131B",7,"#243643");
            double scale=Scale(i.W,i.H),width=m.D.Width*scale,height=m.D.Height*scale;
            var photo=new Rect((i.W-width)/2,(i.H-height)/2,width,height);
            i.D.PushOpacity(.56);i.D.DrawImage(image,photo);i.Pop();
            i.Rect(photo.Left,photo.Top,width,height,"",0,"#53676F");
            var focus=Nearest(i.Pointer)??shown.FirstOrDefault(t=>t.Net==over);
            foreach(var t in shown.Where(t=>!t.Supply)){
                var q=Project(t,i.W,i.H);bool marked=t==focus||t.Net==m.Net;
                i.Circle(q.X,q.Y,marked?4.5:shown.Length>185?1.8:2.35,TerminalInk(m,t),marked?Bright:"#0E1C25",.75);
            }
            if(focus==null||focus.Supply)return;
            var pt=Project(focus,i.W,i.H);var center=new Point(i.W/2,i.H/2);
            i.Circle(pt.X,pt.Y,7,"",Bright,1.6);i.L(pt,center,Bright);
            double box=Math.Min(width-6,Math.Max(114,focus.Name.Length*8.8+36));
            if(box>45){
                i.Rect(center.X-box/2,center.Y-16,box,32,"#F5132231",5,TerminalInk(m,focus));
                i.T(focus.Name,center.X,center.Y-10,13.4,Bright,true,1,box-12,.5);
            }
        };
        sketch.MouseMove+=(_,e)=>Hover(Nearest(e.GetPosition(sketch)));
        sketch.MouseLeave+=(_,_)=>Hover(null);
        void Filter(){
            string search=field.Text.Trim();
            shown=order.Where(t=>t.Name.Contains(search,StringComparison.OrdinalIgnoreCase)).ToArray();
            list.Children.Clear();scroll.ScrollToTop();Hover(null);
            tally.Text=$"{shown.Length} / {order.Length}";
            foreach(var group in shown.GroupBy(t=>(t.Direction,t.Bus))){
                var set=group.ToArray();var first=set[0];
                var line=GridOf([-1,0],[0]);
                line.Add(Txt(first.Bus,12.9,Bright,true,true));
                line.Add(Txt(first.Kind+(set.Length==1?"":"  × "+set.Length),11.6,Dim),1);
                list.Children.Add(line.Margin(0,6,9,3));var bits=new WrapPanel();
                foreach(var t in set){
                    string label=t.Bit<0?t.Name+"   "+SignalText(m,t.Net):t.Bit.ToString();
                    var button=Btn(label,()=>OpenTerminal(m,t),tip:Read(t));
                    button.Content=Txt(label,12.2,TerminalInk(m,t),true,true);
                    button.MinWidth=t.Bit<0?95:31;button.Padding=new(4,3,4,3);button.Margin=new(0,0,3,3);
                    button.MouseEnter+=(_,_)=>Hover(t);button.MouseLeave+=(_,_)=>Hover(null);
                    bits.Children.Add(button);
                }
                list.Children.Add(bits);
            }
            if(shown.Length==0)list.Children.Add(Para("未找到端子。可输入名称片段，如 clk。",12.5,Dim));
        }
        field.TextChanged+=(_,_)=>Filter();Filter();
        field.KeyDown+=(_,e)=>{if(e.Key==Key.Enter&&shown.Length==1)OpenTerminal(m,shown[0]);};
        page.Children.Add(Para("金色标出与上一采样值不同的信号。引脚表以 GDS 金属层 /16 图形和 /5 文字为准，检查它们与对应 /20 导体的实际交叠。",12.1).Margin(0,12));
    }

    void OpenTerminal(Micro m,Terminal t){
        Stop();CloseSheet();
        if(!RealLayer)ChangeView(area,4,null,false,macro,ramBank);
        if(Glass!=m)return;
        m.SiteId=0;m.LayerMenu=false;m.DeviceMode=false;m.Mask|=Films.Metals;
        if(t.Supply){SelectNet(m,t.Net,true);return;}
        m.Frame(new Rect(0,54,Math.Max(260,scene.ActualWidth),Math.Max(220,scene.ActualHeight-100)));
        m.FrameBox(t.Box().Expand(5600),.84);m.Frame(m.Field);
        double a=m.Angle*Math.PI/180,cos=Math.Abs(Math.Cos(a)),sin=Math.Abs(Math.Sin(a));
        double dx=.31/(m.Scale*(cos/m.Field.Width+sin/m.Field.Height));
        double dy=.31/(m.Scale*(sin/m.Field.Width+cos/m.Field.Height));
        m.X=Math.Clamp(m.X,dx,m.D.Width-dx);m.Y=Math.Clamp(m.Y,dy,m.D.Height-dy);
        m.PortFocus=t.Net;LockGlass(m,-1,-1,t.Net,-1,t.Layer);
    }
    void DrawTerminal(Ink i,Micro m){
        if(m.PortFocus<0||m.Ports?.Terminals.FirstOrDefault(t=>t.Net==m.PortFocus) is not {} t||!Films.Show(m.Mask,t.Layer))return;
        var b=t.Box();var q=m.ToScreen.Transform(new Point(b.X,b.Y));
        if(!m.Field.Contains(q))return;
        string color=TerminalInk(m,t);
        i.Poly(m.Corners(b),Alpha(color,.18),color,2.2);
        double width=Math.Min(i.W-16,Math.Max(120,t.Name.Length*8.5+62));
        double x=Math.Clamp(q.X+24,7,Math.Max(7,i.W-width-7));
        double y=Math.Clamp(q.Y-56,m.Field.Top+3,Math.Max(m.Field.Top+3,m.Field.Bottom-30));
        i.L(q.X,q.Y,x+10,y+13,color);i.Rect(x,y,width,27,"#F10B1C29",4,color);
        i.T(t.Name+" = "+m.V[t.Net],x+10,y+4,13,color,true,1,width-16);
    }
}

using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // Independent of activity: a physical footprint contains exactly those
    // placed cell rectangles whose retained original gate lies in the block.
    sealed class Footprint
    {
        public readonly Part Owner;
        public readonly int[] Members;
        public readonly BitmapSource? Plate;
        public readonly int Width,Height;
        public Footprint(Part owner,Micro m){
            Owner=owner;
            Members=Enumerable.Range(0,m.S.UnitOf.Length).Where(j=>m.S.UnitOf[j]>=owner.First&&m.S.UnitOf[j]<owner.End).ToArray();
            Width=m.D.Width;Height=m.D.Height;
            if(Members.Length==0)return;
            double scale=512d/Math.Max(Width,Height);
            int w=Math.Max(1,(int)Math.Round(scale*Width)),h=Math.Max(1,(int)Math.Round(scale*Height));
            int[] ink=new int[w*h];
            foreach(var j in Members){
                var r=m.D.Chips[j].Bounds;
                int x0=Math.Clamp((int)((double)r.Left*w/(double)Width),0,w-1),y0=Math.Clamp((int)((double)(Height-r.Top)*h/(double)Height),0,h-1);
                int x1=Math.Clamp((int)Math.Ceiling((double)r.Right*w/(double)Width),x0+1,w);
                int y1=Math.Clamp((int)Math.Ceiling((double)(Height-r.Bottom)*h/(double)Height),y0+1,h);
                for(int y=y0;y<y1;y++)Array.Fill(ink,unchecked((int)0xFFEEAD49),y*w+x0,x1-x0);
            }
            Plate=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,ink,w*4);Plate.Freeze();
        }
    }
    Footprint? PlacementFocus(QuadSet q){
        var m=q.Outside;
        if(!q.Membership||m.Cell<0)return null;
        int unit=m.S.UnitOf[m.Cell];
        var p=q.Choice?.Part;
        // A tunnel or a top-level alias has no gate group of its own. Don't
        // invent an internal module or assign its driver to the sink.
        if(p!=null&&p.End<=p.First)return null;
        if(p==null&&unit>=0)p=F.Owner(unit);
        if(p==null||IsSystemPart(p))return null;
        var parent=InCache(p)?F.Cache:F.Cpu;
        var root=AtLevel(p,parent);
        if(root==null||root.Count<=0)return null;
        if(q.Choice!=null&&p!=root&&(q.Choice.Key.StartsWith("rank-")||q.Choice.Key.StartsWith("block-")))root=p;
        if(q.Footprint?.Owner!=root)q.Footprint=new(root,m);
        return q.Footprint;
    }
    static string ExternalNet(Micro m){
        if(m.Net<2)return "未选定非供电信号";
        if(m.Ring is {} ring){
            var match=ring.Pads.FirstOrDefault(p=>p.Net==m.Net&&!p.Supply);
            return match==null?"片内网 · 无直接同网焊盘":"同网 P"+match.Id.ToString("D3")+"  "+match.Name;
        }
        var named=m.D.Header.Ports.FirstOrDefault(p=>p.Value==m.Net);
        return named.Key==null?"片内网 · 无直接同网端口":"同网端口   "+named.Key;
    }
    static void PaintSites(Ink i,QuadSet q,Footprint? data,Matrix screen){
        if(data?.Plate==null)return;
        var m=q.Outside;
        var projection=new Matrix(1,0,0,-1,0,data.Height);projection.Append(screen);
        i.Transform(projection);
        i.D.PushOpacity(.48);
        if(Math.Sqrt(Math.Abs(screen.Determinant))*data.Width>1480){
            // Deep zoom shows the placed rectangles rather than zoomed pixels.
            var inverse=projection;inverse.Invert();Rect focus=Rect.Transform(m.Field,inverse);
            foreach(int j in data.Members){
                var r=m.D.Chips[j].Bounds;var where=new Rect(r.Left,data.Height-r.Top,r.Width,r.Height);
                if(where.IntersectsWith(focus))i.D.DrawRectangle(Original("#F3BA58"),null,where);
            }
        }else i.D.DrawImage(data.Plate,new(0,0,data.Width,data.Height));
        i.Pop();i.Pop();
    }
    void SiteKey(Ink i,QuadSet q,Footprint? map,Rect field,Matrix screen){
        if(i.Surface==null||field.Width<238||field.Height<146)return;
        var m=q.Outside;double px=Math.Sqrt(Math.Abs(screen.Determinant));
        if(px<=0)return;
        double max=74/px,unit=Math.Pow(10,Math.Floor(Math.Log10(max))),span=unit*(max/unit>=5?5:max/unit>=2?2:1);
        double x=field.Left+10,y=field.Bottom-20,w=px*span;
        i.Rect(x-7,y-12,w+105,24,"#E3161C20",2);
        i.L(x,y,x+w,y,Bright,1.5);i.L(x,y-4,x,y+4,Bright,1.6);i.L(x+w,y-4,x+w,y+4,Bright,1.6);
        i.T(Nm(span),x+w+9,y-9,12,Bright,true,1,81);
        if(map?.Plate==null){
            if(m.Cell>=0&&q.Membership)i.T("所选端口没有独立模块范围",field.Left+8,field.Top+6,12.3,Sub,false,0,field.Width-10);
            return;
        }
        string label=map.Owner.Label!=""?map.Owner.Label:map.Owner.Name;
        double side=Math.Min(158,Math.Min(field.Height*.34,field.Width*.31));
        double fit=(side-16)/Math.Max(map.Width,map.Height);
        double mw=map.Width*fit,mh=map.Height*fit;
        var spot=new Rect(field.Right-mw-11,field.Top+11,mw,mh);
        var holder=new Rect(spot.X-6,spot.Y-6,mw+12,mh+12);
        i.Rect(holder.X,holder.Y,holder.Width,holder.Height,"#EF161C20",1,"#707B88");
        i.D.DrawImage(map.Plate,spot);
        double column=holder.X-field.Left-15;
        i.Rect(field.Left+4,field.Top+5,Math.Min(238,column),50,"#EB161C20",2);
        i.T("归属  "+label+"   "+map.Members.Length.ToString("N0")+" 实例",field.Left+12,field.Top+9,12.7,Gold,true,0,column-13);
        i.T(ExternalNet(m),field.Left+12,field.Top+30,11.9,Sub,false,0,column-12);
        var inv=screen;inv.Invert();
        Point ToMap(Point p)=>new(spot.Left+p.X*fit,spot.Bottom-p.Y*fit);
        var extent=new[]{field.TopLeft,field.TopRight,field.BottomRight,field.BottomLeft}.Select(p=>ToMap(inv.Transform(p))).ToArray();
        i.Clip(spot);
        i.Poly(extent,"#13335566",Ice,1.2);
        if(m.Chip is {} c){
            Point where=ToMap(new(c.Bounds.X,c.Bounds.Y));
            i.Circle(where.X,where.Y,4,"",Bg,3);i.Circle(where.X,where.Y,4,"",Bright,1.3);
        }
        i.Pop();
        i.Target(holder,"quad-footprint",()=>{
            if(m.Chip is not {} c)return;
            q.CarrierOn=false;m.FrameBox(c.Bounds.Expand(1600),.28);scene.InvalidateVisual();
        },"原图模块 "+map.Owner.Path+"\n按实际标准单元边界栅格化，未计入缺少门级归属的填充或布线。点此定位代表单元。");
    }
}

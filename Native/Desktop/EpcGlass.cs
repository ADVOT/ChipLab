using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    Action EpcGlass(Sketch map,WrapPanel tools,TextBlock focus,EpcExperiment run,Func<EpcRow> row){
        var r=run.Route!;var inv=run.Inverter!;var d=run.D;
        epcMos=row().Conducting;epcDelta=false;epcLayer=-1;
        string[] layers=["MCON","M1","V1","M2","V2","M3","V3","M4"];
        var holes=r.Changes.SelectMany((s,j)=>j is 2 or 4 or 6?s.Gain.Select(b=>(Layer:j,Rect:new NmRect(b[0],b[1],b[2],b[3]))):[]).ToArray();
        int via=-1;
        var overview=run.Paths[0].Graph.Extent(run.Paths.SelectMany(w=>w.Path)).Expand(730);
        double cx=overview.X,cy=overview.Y,scale=1,span=Math.Max(overview.Width,overview.Height*1.7)*1.1;
        double limit=span*1.22;
        var refresh=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(70)};
        map.Unloaded+=(_,_)=>refresh.Stop();
        BitmapSource? photo=null;
        Projection view=default;
        void Draw(){
            refresh.Stop();
            var w=map.ActualWidth>20?map.ActualWidth:535;
            var h=map.ActualHeight>20?map.ActualHeight:306;
            int width=(int)Math.Round(w*2),height=(int)Math.Round(h*2);
            double unit=width/span;
            view=new(width,height,cx-span*.5,cy+height*.5/unit,unit);
            uint layers0=epcLayer<0?Films.Main:Films.Local|(1u<<(9+epcLayer));
            var lens=new Lens(d,view,layers0);
            lens.ExlOverlay(run,epcMos,epcLayer,epcDelta);
            photo=BitmapSource.Create(width,height,96,96,PixelFormats.Bgr32,null,lens.Active,width*4);
            photo.Freeze();
            double added=0,removed=0;
            for(int j=0;j<8;j++)if(epcLayer<0||epcLayer==j){added+=r.Areas[j][0];removed+=r.Areas[j][1];}
            string filter=epcLayer<0?"8 层":layers[epcLayer];
            var item=inv.M.Mos[epcMos];
            focus.Text=epcDelta?
                $"{filter} 掩膜差集    ＋{added*1e-6:F5} µm²    −{removed*1e-6:F5} µm²\n青色为新增图形，珊瑚色为旧版移除图形。面积按层相加。":
                $"{r.Driver}.X  →  {r.Name}.A    ·    {r.Branch/1000d:F3} µm 新分支    ·    {r.Vias} 个通孔\nT{inv.FirstDevice+epcMos}   {item.Type}   G = {row().Input}    {(row().Conducting==epcMos?"允许导通":"截止")}    ·    {run.Paths[epcMos].Path.Length} 段相连图形";
            map.InvalidateVisual();
        }
        void Aim(NmRect b,double min=3000){
            cx=b.X;cy=b.Y;span=Math.Min(limit,Math.Max(min,Math.Max(b.Width,b.Height*1.83)*1.18));
            Draw();
        }
        void Hole(int j){
            via=j;epcDelta=true;epcLayer=holes[j].Layer;Buttons();Aim(holes[j].Rect,2800);
        }
        void Buttons(){
            tools.Children.Clear();
            void Tab(string t,Action click,bool current=false)=>tools.Children.Add(Btn(t,click,accent:current).Margin(0,0,5,4));
            Tab(epcDelta?"显示电极通路":"比较改线",()=>{epcDelta=!epcDelta;epcLayer=-1;via=-1;Buttons();Draw();},epcDelta);
            Tab("整段",()=>{epcLayer=-1;via=-1;Buttons();Aim(overview);});
            Tab("驱动端",()=>{via=-1;epcLayer=-1;Buttons();Aim(run.Mux!.Bounds,9150);});
            Tab("接收端",()=>{via=-1;epcLayer=-1;Buttons();Aim(inv.Bounds,6250);});
            Tab("下一通孔",()=>Hole((via+1)%holes.Length));
            Tab(inv.M.Mos[1-epcMos].Type,()=>{epcMos=1-epcMos;epcDelta=false;epcLayer=-1;via=-1;Buttons();Aim(inv.DeviceBox(epcMos),2300);});
            if(epcDelta){
                Tab("合成",()=>{epcLayer=-1;Buttons();Draw();},epcLayer<0);
                for(int j=0;j<8;j++){
                    int k=j;
                    if(r.Areas[k].Sum()==0)continue;
                    Tab(layers[k],()=>{
                        epcLayer=k;Buttons();
                        var b=r.Changes[k].Gain.Concat(r.Changes[k].Loss).ToArray();
                        Aim(new(b.Min(n=>n[0]),b.Min(n=>n[1]),b.Max(n=>n[2]),b.Max(n=>n[3])));
                    },k==epcLayer);
                }
            }
        }
        map.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,7,Line);i.Clip(new(1,1,i.W-2,i.H-2));
            scale=i.W/span;
            double X(double x)=>i.W*.5+(x-cx)*scale;
            double Y(double y)=>i.H*.5-(y-cy)*scale;
            if(photo!=null)
                i.D.DrawImage(photo,new Rect(X(view.Left),Y(view.Top),view.Width*scale/view.PixelsPerNm,view.Height*scale/view.PixelsPerNm));
            var w=run.Paths[epcMos];
            foreach(var t in new[]{w.Start,w.Finish}){
                double x=X(t.X),y=Y(t.Y);
                if(x<4||x>i.W-4||y<4||y>i.H-4)continue;
                string tag=t==w.Start?"MUX  X":"INV  A";
                i.Circle(x,y,6.5,"",Gold,1.7);i.Circle(x,y,1.7,Bright);
                double xx=x<i.W-90?x+10:x-72;
                i.Rect(xx,y-11,61,21,"#EC101925",3);
                i.T(tag,xx+5,y-9,11.6,Gold,true,1);
                i.Target(new(x-8,y-8,16,16),tag,()=>Aim(d.Chips[t.Cell].Bounds,6500),t.Title(d));
            }
            foreach(var (id,record) in holes.Index()){
                if(epcLayer>=0&&epcLayer!=record.Layer)continue;
                double x=X(record.Rect.X),y=Y(record.Rect.Y);
                i.Circle(x,y,id==via?9:3.1,"",id==via?Gold:Ice,1.15);
                i.Target(new(x-7,y-7,14,14),"hole-"+id,()=>Hole(id),$"新增 {layers[record.Layer]}  ·  {record.Rect.X} / {record.Rect.Y} nm");
            }
            i.Rect(8,8,157,22,"#E50E1623",4);
            i.T(epcDelta?"新旧 GDS  ·  "+(epcLayer<0?"合成":layers[epcLayer]):"源漏至栅极  ·  "+r.New,16,11,11.6,Ice,true);
            double length=Math.Pow(10,Math.Floor(Math.Log10(105/scale)));
            if(length*scale<48)length*=2;
            double bar=length*scale;
            i.Rect(8,i.H-32,bar+84,24,"#E50E1623",4);i.L(17,i.H-20,17+bar,i.H-20,Bright,2);
            i.T(length>=1000?$"{length/1000:0.##} µm":$"{length:0} nm",25+bar,i.H-28,11.7,Bright,false,1);
            i.Pop();
        };
        void Smooth(){
            cx=Math.Clamp(cx,r.Box[0],r.Box[2]);cy=Math.Clamp(cy,r.Box[1],r.Box[3]);
            map.InvalidateVisual();refresh.Stop();refresh.Start();
        }
        refresh.Tick+=(_,_)=>Draw();
        map.Wheel=(p,n)=>{
            double next=Math.Clamp(span/Math.Pow(1.32,n),490,limit);
            cx+=(p.X-map.ActualWidth*.5)/scale*(1-next/span);
            cy-=(p.Y-map.ActualHeight*.5)/scale*(1-next/span);
            span=next;Smooth();
        };
        map.Pan=(_,delta)=>{cx-=delta.X/scale;cy+=delta.Y/scale;Smooth();};
        map.SizeChanged+=(_,_)=>Smooth();
        return ()=>{epcMos=row().Conducting;Buttons();Draw();};
    }
}

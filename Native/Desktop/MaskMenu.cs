using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static string MaskColor(int j)=>"#"+Films.Colors[j].ToString("X6");
    void MaskMenu(Ink i,Micro m,Rect rect){
        double w=Math.Min(398,Math.Max(220,i.W-16)),x=i.W-w-8,y=rect.Y+6;
        double row=26,head=78,foot=42;
        int lines=Math.Clamp((int)((rect.Height-12-head-foot)/row),2,11);
        int size=lines*2,pages=(22+size-1)/size;
        int page=m.LeftFilter=Math.Clamp(m.LeftFilter,0,pages-1);
        double h=row*lines+head+foot;
        var outer=new Rect(x,y,w,h);
        i.Rect(x+2,y+4,w,h,"#6E030A10",9);
        i.Rect(x,y,w,h,"#FC111D29",9,Line2);
        i.Target(outer,"mask-sheet",()=>{},"点击工艺层名来开关显示");
        i.T("制造层",x+16,y+11,14,Bright,true);
        i.T("SKY130A   /   GDSII",x+84,y+13,11.7,Dim,true,1);
        var close=new Rect(x+w-41,y+3,36,34);
        i.T("×",close.X+18,y+5,19,Sub,false,0,0,.5);
        i.Target(close,"mask-done",()=>{m.LayerMenu=false;scene.InvalidateVisual();},"收起图层");
        double col=(w-24)/4;
        foreach(var (k,item) in new (string Text,uint Mask,bool Front)[]{
            ("全栈",Films.Main,false),("互连",Films.Metals|(3u<<8),false),("单元",Films.Local,true),("沟道",Films.Devices,true)
        }.Index()){
            var r=new Rect(x+12+k*col,y+38,col-4,26);bool on=item.Mask==m.Mask;
            i.Rect(r.X,r.Y,r.Width,r.Height,on?Teal:i.Over(r)?Lift:Pane,5,on?Mint:Line2);
            i.T(item.Text,r.X+r.Width/2,r.Y+4,12.2,on?Mint:Sub,true,0,0,.5);
            i.Target(r,"preset"+k,()=>SetFilms(item.Mask,item.Front),"显示"+item.Text+"视图");
        }
        double step=(w-22)/2;
        for(int j=0;j<size;j++){
            int n=page*size+j;
            if(n>=22)break;
            int z=n>=19?n:18-n; // upper conductor faces first; markers follow
            var info=Stencil.Masks[z];bool on=Films.Show(m.Mask,z);
            var r=new Rect(x+11+j/lines*step,y+head+j%lines*row,step-4,row-1);
            if(i.Over(r))i.Rect(r.X,r.Y,r.Width,r.Height,Lift,4,Line2);
            var hue=MaskColor(z);
            double a=r.X,b=r.Y;
            i.Rect(a+5,b+5,14,14,on?hue:"",3,on?hue:Line2);
            if(on)i.Poly([new(a+8,b+12),new(a+11,b+15),new(a+16,b+8)],"",Bg,1.7,false);
            i.T(info.Name,a+27,b+2,12.1,on?Bright:Dim,on,1,Math.Min(74,step*.43));
            if(step>=148)i.T(info.Gds,r.Right-3,b+3,11.4,on?Sub:Dim,false,1,60,1);
            i.Target(r,"mask-"+z,()=>{m.Mask^=1u<<z;m.DeviceMode=(m.Mask&Films.Metals)==0;Sync();},
                $"{info.Title}    {info.Name}  ·  {info.Gds}\n{info.Note}\n双击只显示这一层",
                ()=>{m.Mask=1u<<z;m.DeviceMode=z<8;Sync();});
        }
        double offset=y+h-36;i.L(x+10,offset-5,x+w-10,offset-5,Line);
        double start=x+12;
        void Choice(string label,string id,double len,Action act,bool on=false){
            var b=new Rect(start,offset,len,28);start+=len+3;
            if(i.Over(b))i.Rect(b.X,b.Y,b.Width,b.Height,Lift,4);
            i.T(label,b.X+len/2,b.Y+5,12,on?Mint:Sub,true,0,len-4,.5);
            i.Target(b,id,act,label);
        }
        Choice("全开","mask-all",50,()=>SetFilms(Films.All));
        Choice("全关","mask-off",50,()=>SetFilms(0));
        Choice("器件标注","mask-text",71,()=>{m.Legend=!m.Legend;scene.InvalidateVisual();},m.Legend);
        if(m.Ring!=null&&w>290)Choice("开口", "mask-windows",55,()=>{m.ShowWindows=!m.ShowWindows;scene.InvalidateVisual();},m.ShowWindows);
        if(pages>1)Choice($"翻页  {page+1}/{pages}  ›","mask-page",92,()=>{m.LeftFilter=(page+1)%pages;scene.InvalidateVisual();});
        else if(w>340||m.Ring==null)i.T(System.Numerics.BitOperations.PopCount(m.Mask)+" / 22  层",x+w-16,offset+5,12,Sub,true,0,0,1);
    }
}

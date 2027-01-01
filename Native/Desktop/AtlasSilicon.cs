using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // A terminal-level switch schematic. Every row is one device in the
    // extracted master; D, G, S and B are the real named SPICE nodes.
    // A highlighted terminal shares an ID, not just a signal level.
    void ChartSilicon(Ink i,AtlasState s,QuadSet? q,AtlasPage page,View2D v,bool hit){
        var m=q?.Inside??Glass;
        if(m==null||page.Place<0||page.Place>=m.D.Chips.Length)return;
        var c=m.D.Chips[page.Place];var tech=c.M;
        int[] live=m.Local(c),before=m.Local(c,true);
        int selected=m.Cell==c.Index&&m.Mos>=0?m.Mos:Math.Clamp(page.Index,0,Math.Max(0,tech.Mos.Length-1));
        if(page.Network&&ChannelDrawing(tech).Decap){
            ChartDecap(i,s,page,v,hit,m,c,selected,live);return;
        }
        if(page.Network&&ChannelDrawing(tech).Valid){
            ChartChannels(i,s,page,v,hit,m,c,selected,live,before);return;
        }
        int group=selected/7,first=group*7;
        i.Transform(v.Transform);
        string Mapping()=>ChartIndex()?.Mapping(page.Gate,page.Place)??"未确认";
        MapHeading(i,c.Name+"    /    "+tech.Name,
            "D、G、S、B 为网表端子。相同节点名表示相连。栅极稳定导通与电平翻转分开标记。",Mapping());
        if(tech.Mos.Length==0){i.T("此实例没有可验证的 MOS 记录。",20,119,15,Sub);i.Pop();return;}
        var active=tech.Mos[selected];
        bool Shared(int n)=>n==active.Gate||n==active.Source||n==active.Drain;
        string Level(int n)=>live[n] switch{0=>"0",1=>"1",2=>"X",_=>"Z"};
        string NodeName(int n)=>tech.Nodes[n];
        string Long(int n){
            int net=c.PinNet(n);
            return net>=0?m.D.Nets[net]:"内部 "+NodeName(n);
        }
        void Pick(int k){
            ChartEndpoint(s,page,c,k,k==selected&&page.Node>=0?page.Node:tech.Mos[k].Gate);
        }
        int enabled=tech.Mos.Count(k=>k.Conducts(live));
        i.T($"器件   {first+1} – {Math.Min(first+7,tech.Mos.Length)} / {tech.Mos.Length}",20,87,13.7,Sub,true);
        i.T($"导通 {enabled}",229,87,13.7,MapData,true);
        if(tech.Mos.Length>7){
            int oi=0;
            foreach(int step in new[]{-1,1}){
                int a=step;int k=(group+step+(tech.Mos.Length+6)/7)%((tech.Mos.Length+6)/7);
                var r=new Rect(367+oi++*76,81,70,29);
                if(hit&&HoverQuad(i,v,r))i.Rect(r.X,r.Y,r.Width,r.Height,Lift,5);
                i.T(a<0?"‹ 上页":"下页 ›",r.X+35,r.Y+4,13.6,Ice,true,0,69,.5);
                if(hit)QuadZone(i,v,r,"map-mos-step-"+a,()=>Pick(7*k),"查看此外的实际 MOS");
            }
        }
        for(int row=0;row<7&&first+row<tech.Mos.Length;row++){
            int k=first+row;var t=tech.Mos[k];var r=new Rect(18,116+row*42,498,38);
            bool pick=k==selected,over=hit&&HoverQuad(i,v,r);
            bool on=t.Conducts(live),flip=before[t.Gate]!=live[t.Gate];
            string paint=pick?MapPick:on?MapData:Sub;
            i.Rect(r.X,r.Y,r.Width,r.Height,pick?"#302C21":over?Lift:on?"#102B2A":"#122231",4,pick?MapPick:over?Line2:Line,1.2);
            i.T("T"+(c.FirstDevice+k),27,r.Y+8,13.4,paint,true,1,94);
            i.T(t.P?"P":"N",123,r.Y+8,13.2,t.P?Lilac:Ice,true,1,19);
            int col=0;
            foreach(var (tag,n) in new[]{("D",t.Drain),("G",t.Gate),("S",t.Source),("B",t.Bulk)}){
                double left=146+col++*80;
                if(page.Node==n)i.Rect(left+1,r.Y+3,75,32,Alpha(MapPick,.13),3,MapPick,1.45);
                else if(!pick&&Shared(n))i.Rect(left+1,r.Y+3,74,32,"#1C3943",3);
                i.T(tag,left+5,r.Y+9,12.4,tag=="G"&&flip?Gold:Dim,true,1,13);
                i.T(NodeName(n),left+18,r.Y+8,13.1,Shared(n)?Bright:Sub,true,1,44);
                i.T(Level(n),left+68,r.Y+8,13.4,NodeInk(live[n]),true,1,16,.5);
            }
            i.T(live[t.Gate] is not (0 or 1)?"?":on?"通":"断",496,r.Y+8,14.1,on?MapData:Sub,true,0,28,.5);
            if(hit)ChartZone(i,s,v,r,"mos-"+k,()=>Pick(k),$"T{c.FirstDevice+k}    {t.Id}   {t.Type}\nG  {Long(t.Gate)}   ·   D  {Long(t.Drain)}   ·   S  {Long(t.Source)}\n双击进入原位版图",
                ()=>{Pick(k);ChartReality(s,c.Index,k);},3);
            if(hit){
                foreach(var (tag,n) in PinsOf(t)){
                    int actual=tag switch{"D"=>0,"G"=>1,"S"=>2,_=>3};
                    var pad=new Rect(147+actual*80,r.Y+4,74,30);
                    QuadZone(i,v,pad,"map-electrode-"+k+"-"+tag,()=>ChartEndpoint(s,page,c,k,n),tag+" · "+Long(n)+"    = "+Level(n),
                        ()=>{ChartEndpoint(s,page,c,k,n);ChartReality(s,c.Index,k);});
                }
            }
        }
        i.L(530,88,530,410,Line2);
        var box=new Rect(546,100,260,136);
        i.Rect(box.X,box.Y,box.Width,box.Height,"#0B161A",5,Line2);
        double scale=Math.Min((box.Width-13)/tech.Width,(box.Height-13)/tech.Height);
        Rect XY(NmRect r)=>new(box.X+box.Width*.5+(r.Left-c.X-tech.Width*.5)*scale,box.Y+box.Height*.5+(tech.Height*.5-r.Top+c.Y)*scale,r.Width*scale,r.Height*scale);
        i.Clip(box);
        foreach(var r in tech.Masks){
            if(r.Layer is <0 or >10||r.Layer>=Films.Colors.Length)continue;
            var b=XY(c.Transform(r.Rect));
            string shade="#"+(Films.Colors[r.Layer]&0xffffff).ToString("X6");
            i.Rect(b.X,b.Y,b.Width,b.Height,Alpha(shade,r.Layer<4?.32:r.Layer is 5 or 7?.82:.52));
        }
        for(int j=0;j<tech.Mos.Length;j++){
            int k=j;
            var r=XY(c.DeviceBox(j));
            if(j==selected)i.Rect(r.X,r.Y,Math.Max(1.4,r.Width),Math.Max(1.4,r.Height),Alpha(MapPick,.69),0,MapPick,1.7);
            if(hit)ChartZone(i,s,v,r,"silicon-site-"+j,()=>Pick(k),"实际栅区   T"+(c.FirstDevice+j),()=>ChartReality(s,c.Index,k),4);
        }
        i.Pop();
        i.T("T"+(c.FirstDevice+selected)+"   "+active.Type,546,248,16.5,MapPick,true,1,255);
        i.T($"G  {Long(active.Gate)}   =  {Level(active.Gate)}",546,277,13.7,Bright,true,1,258);
        i.T($"D  {Long(active.Drain)}   ·   S  {Long(active.Source)}",546,300,13.6,Sub,false,1,258);
        i.T($"B  {Long(active.Bulk)}   ·   {active.Id}",546,323,13.4,Sub,false,1,258);
        var button=new Rect(546,358,259,40);
        i.Rect(button.X,button.Y,button.Width,button.Height,hit&&HoverQuad(i,v,button)?"#93EBCD":MapData,6);
        i.T("在第四层查看此栅区   ↗",676,366,15.6,Coal,true,0,243,.5);
        if(hit)QuadZone(i,v,button,"map-physical",()=>ChartReality(s,c.Index,selected),"定位真实版图上的同一实例、同一 MOS");
        var device=c.DeviceBox(selected);
        i.T($"GDS   {m.D.Key}    ·    x {device.X/1000.0:0.###} µm    y {device.Y/1000.0:0.###} µm    ·    "+
            ("栅极判定"+ChannelState(active,live))+(before[active.Gate]!=live[active.Gate]?"   /   栅极翻转":"   /   栅极未翻转"),
            20,419,13.9,Sub,true,0,784);
        i.Pop();
    }
}

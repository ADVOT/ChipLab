using ChipLab.Silicon;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    readonly record struct Contact(int Id,int Net,string Name,int Group,string Bus,int Bit);
    static Contact MakeContact(int id,int n,string name){
        int start=name.LastIndexOf('[');
        string bus=start>0?name[..start]:name;
        int bit=start>0&&int.TryParse(name.AsSpan(start+1).TrimEnd(']'),out var b)?b:-1;
        string key=bus.ToLowerInvariant();
        int group=key.Contains("addr")||key is "pc" or "wb_pc" or "epc" or "wb_rd" or "wb_reg" or "tag" or "row" or "a1" or "a2" or "a3" or "a3_2" or "a4"?1:
            key.Contains("data")||key.Contains("instr")||key is "ir" or "wb_ir" or "im_serial" or "din" or "dout" or "alu_y"
                or "bank1" or "bank2" or "bank3" or "bank4" or "rd" or "wd" or "wd2" or "rd1" or "rd2" or "rd4" or "hits" or "requests" or "cause" or "status"?3:2;
        return new(id,n,name,group,bus,bit);
    }
    IEnumerable<Contact> Contacts(Micro m){
        if(m.Ring is {} ring)return ring.Pads.Where(p=>!p.Supply&&p.Net>=2).Select(p=>MakeContact(p.Id,p.Net,p.Name));
        return m.D.Header.Ports.Where(p=>p.Value>=2).Select(p=>MakeContact(0,p.Value,p.Key));
    }
    static readonly string[] contactGroups=["全部","地址","控制","数据"];
    int pinGroup,pinPage;
    bool SortingChanges(Micro m)=>sortChanges&&!play.IsEnabled&&!lessonClock.IsEnabled&&HasReference(m);
    Contact[] OrderedContacts(Micro m,Contact[] pins,int group){
        bool recent=SortingChanges(m);
        return pins.Where(t=>group==0||group==t.Group)
            .OrderBy(t=>recent&&m.Old[t.Net]!=m.V[t.Net]?0:1).ThenBy(t=>t.Group)
            .ThenBy(t=>t.Bus,StringComparer.Ordinal).ThenBy(t=>t.Bit).ThenBy(t=>t.Id).ToArray();
    }
    void ContactTable(Ink i,QuadSet q,Rect box){
        var m=q.Outside;var ring=m.Ring;
        double x=box.X,y=box.Y,w=box.Width;
        var pins=Contacts(m).ToArray();
        var list=OrderedContacts(m,pins,pinGroup);
        int total=ring?.Pads.Length??pins.Length;
        bool reference=HasReference(m),recent=SortingChanges(m);
        int flips=reference?pins.Count(t=>m.Old[t.Net]!=m.V[t.Net]):0;
        int active=pins.Count(t=>(m.S.Depend[t.Net]&DisplayMask)!=0);
        string summary=$"{total} {(ring==null?"引脚":"触点")}  ·  {pins.Length} 信号";
        string counts=$"{ScopeName}  {active} 依赖    "+(reference?$"全表 {flips} 翻转":"无前样本");
        i.Clip(box);
        i.Rect(x,y,w,box.Height,"#0D1922");
        i.L(x,y,x,box.Bottom,Line);
        i.T(summary,x+9,y+5,12.4,Bright,true,0,w-38);
        var stats=new Rect(x+3,y+1,w-36,box.Height>=161?45:22);
        i.Target(stats,"play-contact-info",()=>OperationSheet(q),summary+"\n"+counts+"\n"+Samples(m)+"。统计对象为信号触点，排除供电触点。");
        if(box.Height>=161)i.T(counts,x+9,y+26,11.8,Sub,false,0,w-12);
        double tabs=y+(box.Height>=161?49:25),rowY=tabs+27;
        int rows=Math.Max(1,(int)((box.Bottom-rowY-27)/23));
        int pages=Math.Max(1,(list.Length+rows-1)/rows);
        int page=Math.Clamp(pinPage,0,pages-1);
        void Tab(Rect r,string label,string key,bool on,Action change,string hint){
            if(on||i.Over(r))i.Rect(r.X,r.Y,r.Width,r.Height,on?NavFill:Lift,3);
            i.T(label,r.X+r.Width/2,r.Y+(r.Height-17)/2,12.2,on?Nav:Sub,true,0,r.Width-1,.5);
            i.Target(r,"play-contacts-"+key,()=>{change();scene.InvalidateVisual();},hint,caption:label);
        }
        for(int k=0;k<4;k++){
            int g=k;double tabW=(w-8)/4;
            Tab(new(x+4+k*tabW,tabs,tabW-1,22),contactGroups[g],"filter-"+g,pinGroup==g,()=>{pinGroup=g;pinPage=0;},
                "显示"+contactGroups[g]+"信号，按总线和数字位号排序");
        }
        int row=0;
        foreach(var item in list.Skip(page*rows).Take(rows)){
            int n=item.Net,site=item.Id;
            double top=rowY+row*23;
            var r=new Rect(x+4,top,w-8,22);
            bool hot=n==m.Net;
            if(hot||i.Over(r))i.Rect(r.X,r.Y,r.Width,r.Height,hot?Line2:Lift,3);
            string ink=QuadNetHue(m,n);
            if(hot)i.Rect(x+4,top+3,2,16,Bright);
            bool wide=w>194&&showIdentifiers;
            if(wide)i.T(site>0?"P"+site.ToString("D3"):"PIN",x+9,top+2,11.6,Sub,true,1);
            double margin=wide?50:9;
            i.T(item.Name,x+margin,top+2,12.1,hot?Bright:Sub,hot,1,w-43-margin);
            i.T(QuadLevel(m,n),box.Right-9,top+2,12.1,ink,true,1,38,1);
            i.Target(r,"quad-pin-"+row,()=>QuadChoose(-1,net:n,pad:site),
                contactGroups[item.Group]+"  "+item.Name+"   ·   "+m.D.Nets[n]+"\n"+Samples(m)+"   "+QuadLevel(m,n)+"\n单击定位相连单元，双击放大焊盘",()=>{
                    QuadChoose(-1,net:n,pad:site);
                    if(site>0&&ring!=null){q.CarrierOn=false;m.FrameBox(ring.Pads[site-1].Window);}
                    scene.InvalidateVisual();
                });
            row++;
        }
        if(list.Length==0)i.T("此设计无此类信号",x+9,rowY,12,Sub);
        double foot=box.Bottom-25;
        Tab(new(x+4,foot,25,22),"‹","prev",false,()=>pinPage=(page+pages-1)%pages,"上一页");
        Tab(new(box.Right-29,foot,25,22),"›","next",false,()=>pinPage=(page+1)%pages,"下一页");
        Tab(new(x+30,foot,w-60,22),$"{page+1}/{pages}  "+(recent?"变化优先":sortChanges?"暂停排":"位序"),"sort",recent,
            ()=>{sortChanges=!sortChanges;pinPage=0;},"暂停时可按实际翻转优先。播放中始终按总线、位号排列。");
        i.Pop();
    }
    void PinTableHandle(Ink i,Rect box,bool visible){
        if(i.Surface==null||!ShowOverlays||box.Width<206||box.Height<130||stackDrawing)return;
        var r=new Rect(box.Right-(visible?29:63),visible?box.Y+1:box.Bottom-34,visible?27:60,26);
        i.Rect(r.X,r.Y,r.Width,r.Height,i.Over(r)?NavFill:"#EF101F2A",4);
        i.T(visible?"›":"触点 ‹",r.X+r.Width/2,r.Y+(visible?0:4),visible?17:12.4,Nav,true,0,r.Width-2,.5);
        i.Target(r,"play-contacts-fold",()=>{
            if(!visible&&ShowPinList){SetSpace(SpaceMode.Lead,1);return;}
            ShowPinList=!ShowPinList;scene.InvalidateVisual();
        },visible?"收起触点表，保留观察位置":ShowPinList?"当前窗格较窄，切到主视图可展开触点表":"恢复触点表");
    }
}

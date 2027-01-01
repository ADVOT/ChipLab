namespace ChipLab.Desktop;
public sealed partial class Shell
{
    void ChooseCell(int idx,bool lockIt){
        if(idx<0||idx>=F.Units.Length)return;
        if(unit!=idx){selGroup=-1;FitDiagram();}
        unit=idx;
        var c=F.Units[unit];
        if(mos<c.FirstMos||mos>c.LastMos){
            var st=F.CellState(unit,C.Sampling);
            int n=Array.FindIndex(c.Design.Devices,device=>device.Drain==c.Design.Output&&st.IsHigh(device.Gate)!=device.P);
            if(n<0)n=0;
            mos=c.FirstMos+n;
        }
        selected=F.Owner(idx);
        if(lockIt)following=false;
    }
    bool OutsideDie(int index){
        if(index<0||index>=F.Units.Length)return false;
        if(FullChip)return false;
        var ram=F.Cache.Child("RAM");
        return index>=ram.First&&index<ram.End;
    }
    void ShowCell(int index,int number=-1,bool group=false){
        if(index<0||index>=F.Units.Length){Notify("已到达外部端口或固定电平");return;}
        var p=F.Owner(index);
        if(number<0&&HasChip&&preferChip&&(area==Area.Cpu||OutsideDie(index))){
            if(FullChip&&tier==4&&Glass is Micro all&&LayoutCell(all,index)>=0){AimDie(index);return;}
            OpenWhole(index);return;
        }
        if(number<0&&C.Linked&&WhichBank(index) is int b&&b>=0&&HasBank){
            OpenMacro("bank",b,index);return;
        }
        if(macro!=""&&!OutsideDie(index)&&number<0&&Glass is Micro cut&&LayoutCell(cut,index)>=0){AimDie(index);return;}
        if(macro!=""||!HasLayers||tier!=4||InCache(p)!=(area==Area.Cache))ChangeView(InCache(p)?Area.Cache:Area.Cpu,4,p);
        ChooseCell(index,true);wire=null;
        idealView=number>0||OutsideDie(index);
        if(!idealView){AimDie(index);SetToolbar();return;}
        if(number>=F.Units[index].FirstMos&&number<=F.Units[index].LastMos)mos=number;
        selGroup=group?F.Inspect(mos,C.Sampling).Device.Group:-1;
        circuit=p.Parent;FitDiagram();inspectorScroll.ScrollToHome();SetToolbar();Sync();
    }
    void FindMos(string input){
        var s=input.Trim().ToUpperInvariant().Replace(",","").Replace(" ","");
        bool byCell=s.StartsWith('U'),byNet=s.StartsWith('N');
        if(byCell||byNet||s.StartsWith('M'))s=s[1..];
        int max=byCell?F.Units.Length:byNet?F.Values.Length-1:F.Design.MosCount;
        if(!int.TryParse(s,out int id)||id<1||id>max){Notify($"请输入 1 至 {max:N0} 之间的编号");return;}
        if(byNet)ShowCell(F.Drivers[id]);
        else if(byCell)ShowCell(id-1);
        else ShowCell(F.CellFor(id),id,true);
        scene.Focus();
    }
    void PickMos(int id,bool enlarge){
        if(id<1||id>F.Design.MosCount)return;
        var t=F.Inspect(id,C.Sampling);
        if(t.CellIndex!=unit){ShowCell(t.CellIndex,id,enlarge);return;}
        mos=id;following=false;
        if(enlarge||selGroup>=0){selGroup=t.Device.Group;FitDiagram();}
        inspectorScroll.ScrollToHome();SetToolbar();Sync();
    }
    void BrowseMos(int delta)=>PickMos(Math.Clamp(mos+delta,1,F.Design.MosCount),selGroup>=0);
    void BrowseUnit(int delta)=>ShowCell(Math.Clamp(unit+delta,0,F.Units.Length-1));
    int PriorLane(int delta){
        if(unit<0)return -1;
        var c=F.Units[unit];var p=F.Owner(unit);
        int lane=c.Lane+delta;
        if(lane<0||c.Lane<0)return -1;
        for(int j=unit+delta;j>=p.First&&j<p.End;j+=delta){
            var o=F.Units[j];
            if(o.Lane==lane&&o.Kind==c.Kind)return j;
        }
        return -1;
    }
    static string GateName(GateGroup g)=>g.Inputs.Length==1?"INV":"NAND"+g.Inputs.Length;
    void DrawTransistors(Ink i){
        if(unit<0){i.T("请选择电路元件",20,22,16);return;}
        var t=F.Inspect(mos,C.Sampling);var cell=t.Cell;var d=cell.Design;
        var state=t.State;
        int count=selGroup>=0?1:d.Groups.Length;
        int columns=count switch{1=>1,2=>2,3 or 4=>2,_=>i.W/i.H>1.40?5:4};
        if(count==2&&i.W/i.H<.84)columns=1;
        int rows=(count+columns-1)/columns;
        double groupW=402,groupH=d.Groups.Max(g=>g.Inputs.Length)==3?499:441;
        double vx=columns*(groupW+18)-18,vy=rows*(groupH+18)-18;
        double top=81;
        var r=new Rect(13,top,i.W-26,Math.Max(20,i.H-top-52));
        SetMap(new Rect(0,0,vx,vy),r);
        i.Clip(r);i.Transform(MapMatrix());
        for(int n=0;n<count;n++){
            int index=selGroup>=0?selGroup:n;
            var g=d.Groups[index];
            DrawBranch(i,t,g,n%columns*(groupW+18),n/columns*(groupH+18),groupW,groupH);
        }
        i.Pop();i.Pop();
        i.Rect(0,0,i.W,top-7,"#F8101A25");
        i.L(14,top-7,i.W-14,top-7,Line);
        i.T(Breadcrumb(t.Owner.Parent)+"   /   "+t.Owner.Title,17,10,12.8,Sub,false,0,i.W-158);
        i.T($"U{unit+1}",i.W-15,9,13.8,Mint,true,1,0,1);
        string caption=d.Label;
        if(selGroup>=0)caption=GateName(d.Groups[selGroup])+"   /   "+d.Names[d.Groups[selGroup].Output];
        i.T(caption,16,36,17,Bright,true,0,i.W-290>30?i.W-290:i.W*.52);
        if(i.W>410){
            string subtitle=selGroup>=0?$"支路 {selGroup+1} / {d.Groups.Length}":d.Count+" MOS";
            i.T(subtitle,i.W-143,39,12.5,Dim,false,1,0,1);
        }
        void ButtonAt(double x,double y,double w,string s,string key,Action action,string help,bool on=false){
            var rr=new Rect(x,y,w,27);
            i.Rect(x,y,w,27,on?Teal:i.Over(rr)?Line2:Lift,5,on?Mint:Line2);
            i.T(s,rr.X+w*.5,y+4,12.1,on?Mint:Sub,true,0,w-4,.5);
            i.Target(rr,key,action,help,caption:s);
        }
        ButtonAt(i.W-128,35,112,selGroup<0?"放大选中支路":"查看完整单元","expand-group",()=>{
            following=false;selGroup=selGroup>=0?-1:t.Device.Group;FitDiagram();SetToolbar();Sync();
        },"双击管子放大所在支路，Esc 返回",selGroup>=0);
        i.L(12,i.H-43,i.W-12,i.H-43,Line);
        ButtonAt(15,i.H-35,33,"‹","left-u",()=>BrowseUnit(-1),"上一个单元");
        ButtonAt(53,i.H-35,33,"›","right-u",()=>BrowseUnit(1),"下一个单元");
        string status=Flow.Live(Flow.Units[unit])?"路径内":"路径外";
        i.T(status,96,i.H-30,12.2,Flow.Live(Flow.Units[unit])?Light(Flow.Units[unit]):Dim,true);
        i.T("M"+cell.FirstMos+" – M"+cell.LastMos,i.W-16,i.H-30,12.3,Sub,false,1,i.W-183>68?i.W-183:70,1);
    }
    void DrawBranch(Ink i,Transistor selectedFet,GateGroup g,double x,double y,double w,double h){
        var state=selectedFet.State;var d=selectedFet.Cell.Design;
        string Table(int node)=>d.Names[node]+" = "+state.Text(node);
        string Potential(int node)=>state.IsKnown(node)?state.IsHigh(node)?Mint:Ice:Dim;
        var box=new Rect(x,y,w,h);bool focused=selectedFet.Device.Group==g.Id;
        string ink=Potential(g.Output);
        i.Rect(x,y,w,h,"#111D2A",13,focused?Lilac:"#344958",focused?2.4:1.4);
        i.Rect(x+1,y+1,w-2,50,"#172535",12);
        i.Rect(x+1,y+28,w-2,23,"#172535");
        i.T("G"+(g.Id+1).ToString("D2")+"   "+GateName(g),x+16,y+12,18,focused?Lilac:Sub,true,1);
        i.T(Table(g.Output),x+w-15,y+12,17.6,ink,true,1,w-166,1);
        int cnt=g.Inputs.Length;
        double top=y+80,mid=y+208,bottom=y+h-44,pY=y+137;
        double centerX=x+w*.56;
        double nStep=(bottom-mid)/cnt;
        void SelectGroup(){
            following=false;int id=g.First;
            for(int n=g.First;n<g.End;n++)if(state.Conducts(n)){id=n;break;}
            PickMos(selectedFet.Cell.FirstMos+id,true);
        }
        Attach(i,box,"group"+g.Id,SelectGroup,"放大 "+GateName(g)+" 阶段，查看各管连接");
        void Rail(double py,string tint,string name){
            i.L(x+40,py,x+w-39,py,tint,2.6);
            i.T(name,x+13,py-9,14.5,tint,true,1);
            i.Rect(x+w-39,py-3.5,7,7,tint,1);
        }
        Rail(top,"#F2B576","VDD");Rail(bottom,"#85B8EE","GND");
        double step=(w-28)/cnt;
        double first=x+14+step*.57,final=first+step*(cnt-1);
        i.L(Math.Min(first,centerX),mid,x+w-31,mid,ink,2.3);
        i.Circle(centerX,mid,3.6,ink);
        i.Circle(x+w-29,mid,4.5,Pane,ink,2);
        i.T(d.Names[g.Output],x+w-20,mid+9,15.3,ink,true,1,116,1);
        i.T("Y",x+w-12,mid-10,13.5,ink,true,1,0,1);
        // Draw the actual switch channels. PMOS sources go up to VDD and
        // NMOS sources down the stack to GND. Body ties are shown in inspector.
        void FetSymbol(int offset,double cx,double cy,double a,double b,bool p,int local){
            var device=d.Devices[offset];int id=selectedFet.Cell.FirstMos+offset;
            bool on=state.Conducts(offset),selected=id==mos;
            double width=p?Math.Min(step-4,158):200;
            double hh=Math.Min((b-a)*.93,98),left=cx-(p?width*.56:width*.51);
            var rect=new Rect(left,cy-hh*.5,width,hh);
            bool over=i.Over(Map(rect));
            string tint=on?Mint:"#8292A7";
            string mark=selected?Lilac:over?Ice:tint;
            if(on||selected||over)i.Rect(left,cy-hh*.5,width,hh,Alpha(mark,selected?.122:on?.047:.032),7,over||selected?mark:null,1.65);
            int above=p?device.Source:device.Drain,below=p?device.Drain:device.Source;
            const double half=17;
            i.L(cx,a,cx,cy-half,Potential(above),2.4);
            i.L(cx,cy+half,cx,b,Potential(below),2.4);
            if(local==0||p)i.Circle(cx,a,3.3,Potential(above));
            if(local>0&&!p)i.Circle(cx,a,3.1,Potential(above));
            i.Circle(cx,b,3.3,Potential(below));
            i.L(cx-12,cy-half,cx+1.2,cy-half,tint,2.6);
            i.L(cx-12,cy+half,cx+1.2,cy+half,tint,2.6);
            if(on)i.L(cx-12,cy-half,cx-12,cy+half,tint,4.4);
            else{
                i.L(cx-12,cy-half,cx-12,cy-6,tint,3.6);
                i.L(cx-12,cy+6,cx-12,cy+half,tint,3.6);
                i.L(cx-12,cy-5,cx-12,cy+5,"#2F3B4A",1.8);
            }
            i.L(cx-20,cy-19,cx-20,cy+19,Sub,2.5);
            string gate=Potential(device.Gate);
            i.L(cx-47,cy,cx-(p?30:20),cy,gate,2.1);
            if(p)i.Circle(cx-25,cy,5,Pane,gate,2);
            i.Circle(cx-47,cy,2.7,gate);
            double labelSize=p&&cnt>=3?11.6:13.4;
            string label=d.Names[device.Gate];
            i.T(label,cx-28,cy-22,labelSize,gate,true,1,Math.Max(24,cx-left-27),1);
            i.T(state.Text(device.Gate),cx-39,cy+4,13.2,gate,true,1,0,1);
            i.T(p?"P"+(local+1):"N"+(local+1),cx+9,cy-22,15.2,selected?Lilac:Sub,true,1);
            i.T(on?"导通":"截止",cx+9,cy+1,13.2,tint,true,0);
            if(hh>79&&width>132)i.T("M"+id,cx+4,cy+23,11.6,selected?Lilac:Dim,false,1,width*.48);
            Attach(i,rect,"mos"+id,()=>PickMos(id,false),$"M{id}    {(p?"PMOS":"NMOS")}    {(on?"导通":"截止")}\n{Table(device.Gate)}   ·   点击查看栅、源、漏和衬底",()=>PickMos(id,true));
        }
        for(int n=0;n<cnt;n++)FetSymbol(g.First+n,first+n*step,pY,top,mid,true,n);
        for(int n=0;n<cnt;n++)FetSymbol(g.First+cnt+n,centerX,mid+(n+.5)*nStep,mid+n*nStep,mid+(n+1)*nStep,false,n);
        for(int n=0;n<g.Internal.Length;n++){
            int v=g.Internal[n];double h0=mid+(n+1)*nStep;
            i.L(centerX,h0,centerX+15,h0,Potential(v),1.4);
            i.T(Table(v),centerX+20,h0-9,13.1,Potential(v),false,1,w*.4);
        }
        i.T("P 上拉",x+16,y+h-29,13.8,Sub,true);
        i.T("N 下拉",x+w-16,y+h-29,13.8,Sub,true,0,0,1);
    }
}

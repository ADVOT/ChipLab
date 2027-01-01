using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static string NodeInk(int level)=>level switch{2=>Red,1=>Gold,0=>Ice,_=>Lilac};
    static string SurveyName(int trial)=>trial switch{0=>"原始连接",1=>"强制开路",_=>"强制导通"};

    void SwitchLab(){
        Stop();
        if(Glass is not Micro m)return;
        int instance=m.Cell>=0?m.Cell:m.Net>=0?m.D.Driver[m.Net]:-1;
        if(instance<0||m.D.Chips[instance].M.Mos.Length==0){
            Notify("选择一只晶体管或含 MOS 的标准单元，再按 V。");return;
        }
        var c=m.D.Chips[instance];var master=c.M;
        var state=m.Local(c);var prev=m.Local(c,true);
        int j=m.Mos>=0?m.Mos:0;
        var trial=ChannelTrial.Original;
        int node=master.Mos[j].Drain;
        SwitchSurvey result=new(master,state,j,trial);
        string Label(int q)=>q<master.Pins.Length?master.Pins[q]:"n"+(q-master.Pins.Length+1);
        string Name(int q)=>Label(q)+"   ·   "+m.S.Node(c,q);
        string T(int k)=>"T"+(c.FirstDevice+k);
        string Value(int n)=>SwitchSurvey.Symbol(result.Immediate[n]);
        string Note(int n)=>Name(n)+"    "+SwitchSurvey.Symbol(state[n])+" → "+Value(n);
        string id=c.Name+"    /    "+master.Name;
        var panel=Sheet("标准单元开关实验    /    "+id,"",1096,807);
        var top=GridOf([-1,0],[0]);
        string sample=m.Wave==null?"稳态":m.Wave.Timed?"SDF 采样":"δ 采样";
        top.Add(Txt($"第 {C.Cycle} 拍   ·   {sample}   /   {master.Mos.Length} 只 MOS   /   {master.Nodes.Length} 个节点",13.1,Bright,true));
        var toggle=top.Add(new Sketch{Width=300,Height=32,InvalidateOnMove=true},1);
        panel.Children.Add(top);
        var visual=GridOf([-1,11,-1],[0]);panel.Children.Add(visual.Margin(0,10));
        var plate=visual.Add(new Sketch{Height=220,InvalidateOnMove=true});
        var diagram=visual.Add(new Sketch{Height=220,InvalidateOnMove=true},2);
        var message=Para("",12.5,Bright);
        panel.Children.Add(Box(message,"#112633","#2C4555",6,new(12,8,12,8)).Margin(0,10));
        var header=GridOf([-1,0],[0]);
        var selected=header.Add(Txt("",12.6,Sub,true));
        var actual=header.Add(Txt("",12.4,Sub,true,true),1);
        panel.Children.Add(header.Margin(0,11,0,6));
        var cellList=new Sketch{Height=master.Mos.Length*29,InvalidateOnMove=true};
        var labels=new Sketch{Height=26};
        var scroll=new ScrollViewer{Content=cellList,Height=Math.Min(Math.Clamp(ActualHeight-735,118,174),cellList.Height),
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Visible};
        panel.Children.Add(labels);panel.Children.Add(scroll);
        var box=GridOf([-1,0,0,0],[0]);
        var nodes=box.Add(Txt("",12.4,Sub,false,true));
        box.Add(Btn("定位选中节点",()=>{
            CloseSheet();m.Mask=Films.Local;m.DeviceMode=true;m.ShowBranch=false;
            LockGlass(m,instance,j,c.PinNet(node),node,zoomIn:true);
        },"probe","回到未注入故障的实际版图").Margin(6),1);
        box.Add(Btn("回到这只 MOS",()=>{
            CloseSheet();m.DeviceMode=true;m.Mask=Films.Local;
            LockGlass(m,instance,j,zoomIn:true);
        },"right","退出隔离实验，定位真实管号",accent:true).Margin(6),2);
        box.Add(Btn("追到提交",()=>{CloseSheet();m.AutoPick=following=false;m.Select(instance,j);Sync();DeviceLab(trial==ChannelTrial.Original?ChannelTrial.Open:trial);},"right","当前所选器件的跨拍对照").Margin(6),3);
        panel.Children.Add(box.Margin(0,12));
        panel.Children.Add(Para("局部数字实验。第一步固定其余管的栅极，只修改所选 D–S 通道。第二步重新枚举内部栅极，保留无争用、栅极都有明确驱动的静态解。Z 为悬空。"+(master.Sequential?"未把 Q 当作输入，多解包含其他存储状态。":"")+"未模拟电荷、寄生电容或电流，也不会改写 CPU。",12.1,Dim).Margin(0,7));
        var bounds=c.Bounds.Expand(100);
        double scale=Math.Min(1440d/bounds.Width,570d/bounds.Height);
        var lens=new Lens(m.D,new((int)Math.Ceiling(scale*bounds.Width),(int)Math.Ceiling(scale*bounds.Height),bounds.Left,bounds.Top,scale),Films.Local);
        var photo=Optics.Image(lens);
        void Update(bool center=false){
            var tx=master.Mos[j];
            result=new(master,state,j,trial);
            int supply=result.Drives.Count(v=>result.Island[v]==result.Island[node]);
            selected.Text=Name(node)+"    ·    同一导通区 "+result.Connected(node).Length+" 个节点，"+supply+" 个驱动端";
            selected.ToolTip=selected.Text;
            actual.Text=master.Name+"   /   "+tx.Id+"   /   "+tx.Rect.Height+" × "+tx.Rect.Width+" nm";
            nodes.Text=tx.Id+"   "+string.Join("   ",new[]{tx.Drain,tx.Gate,tx.Source,tx.Bulk}.Select(Label))+"   "+tx.Model;
            nodes.ToolTip=tx.Id+" "+string.Join(" ",new[]{tx.Drain,tx.Gate,tx.Source,tx.Bulk}.Select(n=>master.Nodes[n]))+
                " sky130_fd_pr__"+tx.Model+"   D G S B";
            string outputs=string.Join("，",master.OutPins.Select(q=>Label(q)+" = "+result.Result(q)));
            int total=result.Equilibria.Length;
            string instant=result.Conflict?"出现驱动争用":result.Changes.Length>0?$"{result.Changes.Length} 个节点改变":"各节点的驱动状态保持";
            string later=total==0?"没有满足条件的静态解":total+" 个可行静态解";
            message.Text=$"固定栅极时，{instant}，{Label(node)} = {Value(node)}。重新求解后，{later}"+
                (total>0&&outputs.Length>0?"，"+outputs:"")+"。";
            message.Foreground=B(result.Conflict?Gold:Bright);
            if(center)scroll.ScrollToVerticalOffset(Math.Max(0,29*j-scroll.Height/2+14));
            foreach(var plot in new[]{toggle,plate,diagram,cellList})plot.InvalidateVisual();
        }
        void SwitchTo(int index,int n=-1){
            j=index;node=n>=0?n:master.Mos[j].Drain;Update(true);
        }
        toggle.Draw=i=>{
            double w=i.W/3;
            for(int k=0;k<3;k++){
                int mode=k;bool active=k==(int)trial;
                var r=new Rect(w*k,1,w-4,30);
                string tint=k==0?Mint:k==1?Ice:Gold;
                i.Rect(r.X,r.Y,r.Width,r.Height,active?Alpha(tint,.16):i.Over(r)?Lift:Bg,5,active?tint:Line2);
                i.T(SurveyName(k),r.X+r.Width*.5,7,12.5,active?tint:Sub,true,0,r.Width-4,.5);
                i.Target(r,"trial"+k,()=>{trial=(ChannelTrial)mode;Update();},
                    k==0?"原单元在当前输入和存储状态下的连接":k==1?"断开所选 MOS 的源漏":"不依赖栅极，接通所选 MOS 的源漏");
            }
        };
        plate.Draw=i=>{
            i.Rect(0,0,i.W,i.H,"#0C171C",6,Line2);
            i.T("GDSII    /    "+c.Name,12,8,12,Sub,true,1);
            i.T("点击沟道",i.W-12,8,12,Dim,false,0,0,1);
            double factor=Math.Min((i.W-30)/photo.Width,(i.H-50)/photo.Height);
            double w=photo.Width*factor,h=photo.Height*factor,l=(i.W-w)/2,y=31+(i.H-43-h)/2;
            i.D.DrawImage(photo,new(l,y,w,h));
            Rect BoxOf(NmRect b)=>new(l+lens.P.X(b.Left)*factor,y+lens.P.Y(b.Top)*factor,b.Width*scale*factor,b.Height*scale*factor);
            foreach(var q in master.Masks)if(q.Net==node&&q.Layer<=9){
                var r=BoxOf(c.Transform(q.Rect));i.Rect(r.X,r.Y,r.Width,r.Height,"#72FAE59A");
            }
            foreach(var (k,d) in master.Mos.Index()){
                var r=BoxOf(c.DeviceBox(k));
                bool hot=j==k||i.Over(r);
                string color=hot?Gold:result.Closed[k]?Mint:"#9DB3B8";
                i.Rect(r.X,r.Y,r.Width,r.Height,hot?"#8DFDE88A":"",0,hot?Bg:"#AA1A2936",hot?4:1.5);
                i.Rect(r.X,r.Y,r.Width,r.Height,"",0,color,hot?2:1);
                i.Target(r,"layout-fet-"+k,()=>SwitchTo(k),T(k)+"    "+d.Type+"    "+d.Id);
            }
        };
        diagram.Draw=i=>{
            var tx=master.Mos[j];
            bool on=result.Closed[j];string color=on?Mint:Sub;
            i.Rect(0,0,i.W,i.H,"#0D1822",6,Line2);
            i.T(T(j)+"    /    "+tx.Type,12,9,12.7,Bright,true,1);
            i.T(on?"通道导通":"通道截止",i.W-13,9,12.4,color,true,0,0,1);
            double x=i.W*.5,y=124;
            // Electrical symbol. Top/bottom correspond to the SPICE pin
            // order; these are not absolute left/right positions on silicon.
            i.L(x,y-46,x,y-26,Sub,1.6);i.L(x,y+26,x,y+44,Sub,1.6);
            i.L(x,y-26,x-15,y-26,Sub,1.6);i.L(x,y+26,x-15,y+26,Sub,1.6);
            i.L(x-15,y-26,x-15,y-9,color,3.5);i.L(x-15,y+9,x-15,y+26,color,3.5);
            if(on)i.L(x-15,y-9,x-15,y+9,Mint,3.5);
            i.L(x-25,y-22,x-25,y+22,Ice,2.4);
            if(tx.P)i.Circle(x-30,y,4.6,"#0D1822",Ice,1.55);
            i.L(x-55,y,x-(tx.P?35:25),y,Ice,1.6);
            i.L(x+11,y,x+55,y,Lilac,1.45);i.L(x+11,y-14,x+11,y+14,Lilac,1.7);
            void Pin(int n,string letter,double cx,double cy,double width){
                var r=new Rect(cx-width/2,cy-17,width,34);bool selected=node==n;
                string ink=NodeInk(result.Immediate[n]);
                i.Rect(r.X,r.Y,r.Width,r.Height,selected?Alpha(ink,.16):i.Over(r)?Lift:Pane,5,selected?ink:Line2);
                string label=letter+"   "+Label(n)+"   "+Value(n);
                i.T(label,cx,cy-9,12.4,ink,true,1,width-8,.5);
                i.Target(r,"electrode-"+letter,()=>{node=n;Update();},Note(n));
            }
            double w=Math.Max(69,x-68);
            Pin(tx.Drain,"D",x,61,141);
            Pin(tx.Source,"S",x,185,141);
            Pin(tx.Gate,"G",x-55-w/2,y,w);
            Pin(tx.Bulk,"B",x+55+w/2,y,w);
            if(trial!=ChannelTrial.Original)i.T("干预",x+28,y-35,11.4,Gold,true);
        };
        void Table(Ink i,bool title){
            double w=(title?Math.Max(480,cellList.ActualWidth):i.W);
            double start=w*.24,end=w*.86,step=(end-start)/4;
            string[] columns=["栅极 G","漏极 D","源极 S","体端 B"];
            if(title){
                i.Rect(0,0,i.W,i.H,"#1A2935",4);
                i.T("物理管号",10,4,12,Sub,true);
                for(int n=0;n<4;n++)i.T(columns[n],start+step*n+7,4,12,Sub,true);
                i.T("通道状态",end+3,4,12,Sub,true);return;
            }
            foreach(var (k,q) in master.Mos.Index()){
                double y=k*29;
                var r=new Rect(0,y,w,28);bool pick=j==k,on=result.Closed[k];
                i.Rect(0,y,w,28,pick?"#1B3941":i.Over(r)?"#1C2F3F":k%2==0?"#101B25":"#121F2B",3,pick?Mint:null);
                i.T(T(k)+"   "+q.Type,10,y+5.2,12,pick?Mint:Bright,true,1,start-14);
                i.T(on?"导通":"截止",end+4,y+4.8,12,on?Mint:Dim,true);
                i.T(q.Id,i.W-13,y+5,11.8,Dim,true,1,w*.055,1);
                i.Target(r,"switch-"+k,()=>SwitchTo(k),T(k)+"    "+q.Model);
                int[] terminals=[q.Gate,q.Drain,q.Source,q.Bulk];
                for(int a=0;a<4;a++){
                    int n=terminals[a];string ink=NodeInk(result.Immediate[n]);
                    double x=start+step*a;
                    var b=new Rect(x,y+2,step-4,24);
                    if(result.Island[n]==result.Island[node]||i.Over(b))
                        i.Rect(b.X,b.Y,b.Width,b.Height,Alpha(ink,n==node?.19:.09),3,n==node?Alpha(ink,.51):null);
                    i.T(Label(n),x+7,y+5.4,12.1,Sub,true,1,step-61);
                    i.T(Value(n),x+step-13,y+5.2,12.2,ink,true,1,45,1);
                    i.Target(b,$"terminal-{k}-{a}",()=>SwitchTo(k,n),columns[a]+"    "+Note(n));
                }
                if(prev[q.Gate]!=state[q.Gate])i.Circle(start-16,y+14,2.6,Gold);
            }
        }
        labels.Draw=i=>Table(i,true);cellList.Draw=i=>Table(i,false);
        cellList.SizeChanged+=(_,_)=>labels.InvalidateVisual();
        Update(true);
    }
}

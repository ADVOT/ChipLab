using System.Text.Json;
using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    string antennaSelected="";
    bool antennaDelta;
    int antennaLayer;
    int antennaChoice;
    void JumpDialog(string id="",int focus=-1){
        if(id=="")id=C.Piped?"mx5":"mx1";
        var panel=Sheet("天线效应    /    从制造检查到栅极","",1110);
        try{
            var groups=new[]{"mx1","mx5"}.Select(k=>{
                string file=Path.Combine(App.Data,"Silicon",k+".jumper.json");
                var data=AntennaBridge.Load(file);
                if(data.key!=k)throw new InvalidDataException(k);
                return data;
            }).ToArray();
            int ordinal=Math.Max(0,focus);
            var item=groups.Single(g=>g.key==id);
            if(focus<0&&Glass is {} m&&m.D.Key==id&&m.Net>=0){
                int matching=Array.FindIndex(item.windows,w=>w.net==m.D.Nets[m.Net]);
                if(matching>=0)ordinal=matching;
            }
            JumpPanel(panel,groups,item,ordinal);
        }catch(Exception ex){
            if(App.Testing)throw;
            panel.Children.Add(Para("天线检查记录读取失败。"+ex.Message,13.5,Red));
        }
    }
    void VisitJump(AntennaBridge data,int ordinal,int operation,int which){
        Stop();
        try{
            CloseSheet();
            if(quadOpen)QuadToggle();
            if(!C.Extended||C.Isolated)SetProfile(true);
            var mode=data.key=="mx1"?Mode.Single:Mode.Pipeline;
            if(C.Mode!=mode)Switch(mode);
            OpenMacro(data.key);
            if(Glass is not {} m||m.D.Key!=data.key)throw new InvalidDataException("未接入指定的整片索引");
            var point=data.Bind(m.D,ordinal);var g=point.Graph;
            m.Angle=0;m.Wave=null;m.Trace=null;
            if(operation==0){
                var box=g.Tiles[point.Holes[which]].Box;
                m.DeviceMode=true;m.Mask=(1u<<10)|(1u<<11)|(1u<<12);m.Wire=null;
                m.FrameBox(box.Expand(420),.58);
                LockGlass(m,point.LoadCell.Index,-1,g.Net,point.Node,11);
                Notify($"{g.Name}   /   V1    ·    {box.X} , {box.Y} nm");
            }else if(operation==1)VisitLanding(m,g,point.Electrodes[which]);
            else BindWire(m,point.Paths[which],false);
        }catch(Exception ex){
            if(App.Testing)throw;
            Sheet("金属跳线定位失败",ex.Message);
        }
    }
    void JumpPanel(StackPanel panel,AntennaBridge[] groups,AntennaBridge active,int index){
        var w=active.windows[index];
        var changes=active.Changes(index);
        var action=new WrapPanel();panel.Children.Add(action);
        var status=new Sketch{Height=66};panel.Children.Add(status.Margin(0,6));
        var view=new Sketch{Height=203};panel.Children.Add(view.Margin(0,8));
        var layers=new WrapPanel();panel.Children.Add(layers.Margin(0,7));
        var footer=GridOf([-1.12,18,-1],[0]);panel.Children.Add(footer.Margin(0,4));
        var pins=new StackPanel();footer.Add(pins);
        var why=new StackPanel();footer.Add(why,2);
        var nav=new WrapPanel();panel.Children.Add(nav.Margin(0,12));
        var info=Para("",12.4,Dim);panel.Children.Add(info.Margin(0,5));
        string[] names=["MCON","M1","V1","M2","V2"];
        string[] tint=[Lilac,"#68CABA","#FFE1A6","#779CFF","#EEA98A"];
        antennaLayer=-1;antennaDelta=false;antennaChoice=0;
        int[] devices=[];string[] types=[];bool ready=false;
        void Label(){
            ready=false;
            var path=ArtifactFile(active.key,"jumper-check.json");
            bool have=File.Exists(path)&&File.Exists(Optics.FileName(active.key));
            if(have){
                using var jd=JsonDocument.Parse(File.ReadAllBytes(path));
                var q=jd.RootElement;
                string file=Path.Combine(App.Data,"Silicon",active.key+".jumper.json");
                var pt=q.GetProperty("paths")[index];
                if(q.GetProperty("result").GetString()!="PASS"||q.GetProperty("gds").GetString()!=active.gds||
                    q.GetProperty("files").GetProperty("Silicon/"+active.key+".jumper.json").GetString()!=AuditHash(file)||
                    pt.GetProperty("pin").GetString()!=w.pin||pt.GetProperty("net").GetString()!=w.net)
                    throw new InvalidDataException("改线与端点批次不符");
                devices=pt.GetProperty("ids").EnumerateArray().Select(v=>v.GetInt32()).ToArray();
                types=pt.GetProperty("types").EnumerateArray().Select(v=>v.GetString()!).ToArray();
                ready=devices.Length>0&&types.Length==devices.Length;
            }
            pins.Children.Clear();why.Children.Clear();
            void PinRow(string name,string old,string now,string color,bool header=false){
                var r=GridOf([-1,87,87],[0]);
                r.Add(Txt(name,12.4,color,true,!header));r.Add(Txt(old,12.4,color,true,!header),1);
                r.Add(Txt(now,12.4,color,true,!header),2);
                pins.Children.Add(Box(r,header?Lift:color==Gold?"#352D22":Bg,Bg,2,new(9,4,2,4)));
            }
            PinRow("同一线网的引脚","改线前","改线后",Ice,true);
            foreach(var peer in w.peers){
                PinRow(peer.pin,peer.before.ToString("F2"),peer.after.ToString("F2"),peer.bad?Gold:Sub);
                var line=(Border)pins.Children[^1];
                line.ToolTip=peer.master+"   ·   met1\n各自上限  "+peer.limit.ToString("F2")+"  →  "+peer.newLimit.ToString("F2")+
                    "\n原始报告 L"+peer.line+"    /    复查报告 L"+peer.newLine;
            }
            why.Children.Add(Txt("为什么要绕到第二层金属",14.5,Bright,true).Margin(0,2));
            why.Children.Add(Para("制造时，刻蚀中的长导线可能积累电荷，危及与它相连的薄栅氧。先把 M1 断开，再通过两个 V1 和一小段 M2 恢复连通，缩小形成 M1 时挂在这个引脚上的导体。",12.7,Sub).Margin(0,4));
            why.Children.Add(Para("表中是 OpenROAD 按引脚计算的 M1 侧壁面积比。各引脚可有不同上限，悬停可核对。这个数不表示执行指令时的电压或开关活动。",12.5,Sub).Margin(0,2));
            info.Text=$"{active.audit.version}    ·    antenna-before.rpt  L{w.priorLine}   →   {w.net}.rpt  L{w.postLine}    ·    GDS  {active.gds[..12]}…"+
                      (ready?"    打开整片时保留对应系统核的程序与时钟。":"    通过端点核对后开放整片定位。");
        }
        void Pick(AntennaBridge group,int ordinal){
            active=group;index=ordinal;w=active.windows[index];
            changes=active.Changes(index);antennaChoice=0;
            Label();Update();
        }
        void Update(){
            antennaSelected=w.net;
            action.Children.Clear();layers.Children.Clear();nav.Children.Clear();
            void Option(Panel host,string text,Action go,bool on=false,string help=""){
                var button=Btn(text,go,tip:help,accent:on);
                button.Padding=new(10,6,10,6);host.Children.Add(button.Margin(0,0,5,3));
            }
            foreach(var group in groups)foreach(var (ordinal,r) in group.windows.Index())
                Option(action,(group.key=="mx1"?"单周期":"流水线")+"  ·  "+r.net,()=>Pick(group,ordinal),r.net==w.net,r.pin);
            Option(layers,"五层叠加",()=>{antennaLayer=-1;Update();},antennaLayer==-1);
            for(int j=0;j<5;j++){
                int k=j;
                Option(layers,names[j],()=>{antennaLayer=k;Update();},antennaLayer==k,Stencil.Masks[k+9].Note);
            }
            Option(layers,"只看变化",()=>{antennaDelta=!antennaDelta;Update();},antennaDelta);
            int a=0,b=0;
            for(int j=0;j<5;j++)if(antennaLayer<0||antennaLayer==j){a+=w.delta.added[j];b+=w.delta.removed[j];}
            layers.Children.Add(Txt($"＋{a*1e-6:F5} µm²     −{b*1e-6:F5} µm²",12.7,Sub,false,true).Margin(9,7));
            if(ready){
                for(int j=0;j<devices.Length;j++){
                    int k=j;Option(nav,$"T{devices[j]}   {types[j]}",()=>{antennaChoice=k;Update();},antennaChoice==j);
                }
                Option(nav,"查看栅极",()=>VisitJump(active,index,1,antennaChoice),true);
                Option(nav,"追到驱动端",()=>VisitJump(active,index,2,antennaChoice));
                Option(nav,"左通孔",()=>VisitJump(active,index,0,0));
                Option(nav,"右通孔",()=>VisitJump(active,index,0,1));
                var path=ArtifactFile(active.key,"artifacts.json");
                if(File.Exists(path))Option(nav,"查原始文件",()=>{
                    if(ReadBuild(active.key) is {} c)BuildDetail(c);
                });
            }
            status.InvalidateVisual();view.InvalidateVisual();
        }

        status.Draw=i=>{
            i.Rect(0,0,i.W,i.H,Bg,6,Line);
            var tags=new[]{"曾超标的引脚","改线前","改线后","当前上限","当前余量","V1 中心距"};
            var fields=new[]{w.pin,w.prior.ToString("F2"),w.post.ToString("F2"),w.newLimit.ToString("F2"),
                (w.newLimit-w.post).ToString("F2"),((w.right-w.left)*.001).ToString("F3")+" µm"};
            double s=i.W/6.45;
            for(int j=0;j<tags.Length;j++){
                double x=j==0?0:(j+.45)*s;double wide=(j==0?1.45:1)*s;
                if(j>0)i.L(x,11,x,i.H-11,Line);
                i.T(tags[j],x+12,8,12.1,Sub,false,0,wide-16);
                i.T(fields[j],x+12,31,i.W<800?12.3:14.6,j==1?Gold:j is 2 or 4?Mint:Bright,true,1,wide-16);
            }
        };
        view.Draw=i=>{
            var box=w.Bounds;
            double width=(i.W-12)/2,scale=Math.Min((width-24)/box.Width,(i.H-67)/box.Height);
            if(scale<=0)return;
            void PaneAt(double x,bool after){
                var ink=after?Mint:Gold;
                i.Rect(x,0,width,i.H,Bg,6,Line);
                string name=after?"改线后":"改线前";
                double left=x+(width-box.Width*scale)/2,top=(i.H-box.Height*scale)/2;
                double X(int u)=>left+(u-box.Left)*scale;
                double Y(int v)=>top+(box.Top-v)*scale;
                i.T(name+"    /    "+(after?active.gds[..10]:active.priorGds[..10])+"…",x+12,7,12.5,ink,true,1,width-135);
                double bar=250*scale;
                i.L(x+width-67-bar,16,x+width-67,16,Sub,2);
                i.T("250 nm",x+width-60,8,11.8,Sub,false,1);
                i.Clip(new Rect(left,top,box.Width*scale,box.Height*scale));
                void Draw(NmRect b,string fill,string edge="",double sw=.8){
                    i.Rect(X(b.Left),Y(b.Top),b.Width*scale,b.Height*scale,fill,0,edge==""?null:edge,sw);
                }
                if(!antennaDelta)foreach(int z in new[]{10,12,9,11,13}){
                    if(antennaLayer>=0&&z!=antennaLayer+9)continue;
                    string c=tint[z-9];
                    foreach(var r in w.Masks(after).Where(m=>m.Layer==z))
                        Draw(r.Rect,Alpha(c,z%2==1?.95:z==12?.65:.48),c);
                }else{
                    foreach(var change in changes){
                        if(antennaLayer>=0&&change.Layer!=antennaLayer+9||change.Added!=after)continue;
                        Draw(change.Box,Alpha(after?Mint:Red,change.Layer is 9 or 11 or 13?1:.62));
                    }
                }
                i.Pop();
                i.Rect(left,top,box.Width*scale,box.Height*scale,"",0,Line2);
                if(after&&antennaLayer is -1 or 2){
                    foreach(int n in new[]{0,1}){
                        int center=n==0?w.left:w.right;double px=X(center),py=Y(w.y);
                        var hit=new Rect(px-75*scale,py-75*scale,150*scale,150*scale);
                        if(i.Over(hit))i.Rect(hit.X,hit.Y,hit.Width,hit.Height,"",0,Bright,2);
                        i.Target(hit,"jumper-via-"+n,()=>{if(ready)VisitJump(active,index,0,n);else{antennaLayer=2;Update();}},
                            $"V1  ·  {center} , {w.y} nm     150 × 150 nm");
                    }
                }
                var note=antennaDelta?(after?"新增的掩膜":"被移除的掩膜"):antennaLayer>=0?
                    names[antennaLayer]+"    ·    GDS "+Stencil.Masks[antennaLayer+9].Gds:
                    after?"M1    →    V1    →    M2    →    V1    →    M1":"M1 连续通过这个窗口";
                i.T(note,x+12,i.H-24,12.2,antennaDelta?(after?Mint:Red):Sub,true,0,width-24);
            }
            PaneAt(0,false);PaneAt(width+12,true);
        };
        Label();Update();
    }
}

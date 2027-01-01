using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // A laboratory entry is allowed to load a program. Ctrl+L never calls it.
    void WritebackLesson()=>WritebackLesson(0,5,false);
    void WritebackLesson(int variant,int bit,bool guidedEntry){
        Stop();CloseSheet();
        if(C.Extended||C.Isolated)SetProfile(false);
        systemView=false;
        string middle=variant switch{1=>"addiu $t1, $zero, 32",2=>"addiu $t0, $zero, 0",_=>"addiu $t0, $zero, 32"};
        var image=Asm.Compile("addiu $t0, $zero, 32\n"+middle+"\naddu $t1, $t0, $t0");
        LoadProgram(image,variant switch{1=>"只换写入目标",2=>"只换写入数据",_=>bit==5?"原图追踪":"换一位试试"});
        guess=lastBit=null;watchStart=8;
        while(!C.End&&C.Cycle<20&&!(C.Writing&&C.WriteReg==8&&C.WriteData==32))C.Tick();
        if(C.End||!C.Writing||C.WriteReg!=8||C.WriteData!=32){
            Sync();Notify("未找到第一条 addiu 的写回，已暂停");return;
        }
        C.JumpScope(4);ChangeView(Area.Cpu,3);OpenOriginal();
        if(quadOpen&&quad!=null){quad.Trace=TraceView.Dependency;QuadSync();}
        var s=Atlas;var grf=F.Cpu.Sub("GRF-32");
        int port=Array.FindIndex(grf.Symbol.Ports,p=>p.Pin=="WD");
        s.Reset();s.History.Clear();s.StageOnly=false;s.Trace=TraceView.Dependency;
        var lines=grf.Pins[port];ChartChoose(s,grf,[lines[bit]],port,false);
        ChartTapThread(s.Here,lines,lines[bit],bit);
        ChartMenu(s,RouteMode.Writes);
        int u=ChartDataPath(s)?.Selected??-1;
        if(u<0||ChartDestinationName(u)!="$t0 ["+bit+"]"||ChartIndex()?.Loop(u)==null){
            Notify("已停在 WD 端，未确认该位对应的反馈回路。");return;
        }
        practice=new(F,image,variant,bit,u,C.Cycle,guidedEntry);
        if(guidedEntry){dockPin=false;ShowDock(1);}
        Notify("已停在第一次写回前。点「写入 $t0 ["+bit+"]」看 Q，比较两次提交。");
    }
    CircuitDestinations? destinations;
    CircuitDestinations? ChartDataPath(AtlasState s){
        if(s.Menu!=RouteMode.Writes||s.Here.Bus is not [var n]||s.Here.Detached||C.End||MapTransient)return null;
        if(destinations?.F!=F)destinations=new(F);
        destinations.Query(Flow,n,ChartMask(s));
        return destinations;
    }
    string ChartDestinationName(int u){
        var p=F.Owner(u);var g=F.Units[u];
        if(Book.Storage(g.Y,out var pos)){
            int bank=Array.IndexOf(F.MainRam,pos.Memory);
            return (bank>=0?$"B{bank} 行 {pos.Row/4}":p.Name+" 字 "+pos.Row)+$" [{pos.Bit}]";
        }
        if(IsSystemPart(p))return p.Name+" · N"+g.Y;
        int bit=p.Pins.Length>0?Array.IndexOf(p.Pins[0],g.Y):-1;
        string lane=bit>=0?$" [{bit}]":" · N"+g.Y;
        var par=p.Parent.Owner;
        if(par!=null&&Book[par.Parent].Word.TryGetValue(par,out int r))return Asm.R(r)+lane;
        string name=Book[p.Parent].Title(p);
        if(name=="寄存器"&&par!=null)name=Book[par.Parent].Title(par);
        return name+lane;
    }
    IEnumerable<ChartLine> ChartDestinations(AtlasState s){
        if(C.End){yield return new("程序已结束","请退回有有效写入的拍",Sub);yield break;}
        if(MapTransient){yield return new("当前为传播事件","回到稳态再查看采样去向",Gold);yield break;}
        if(s.Here.Detached){yield return new("未绑定原图信号","可从实际网表检查端子",Gold);yield break;}
        if(ChartDataPath(s) is not {} d){
            bool many=s.Here.Bundle is {Length:>1 and <=32};
            yield return many?new("先选总线的一位","在上面的二进制格中选择位号",Ice):
                new("先选线路或端子","选择一位，或先在原图选总线",Ice,()=>ChartMenu(s,RouteMode.Terminals));
            yield return new("只跟随数据输入","MUX 只经过当前选通的一路",Sub);
            yield break;
        }
        var stops=d.Stops;
        string scope=ChartMask(s)==31?"全部有效级":"当前级";
        const string note="按本拍教学门的输入连线，遇选择器只沿选中的数据端。\n在有效写入的第一个 D 端停止，不穿过时钟边沿。\n不沿选择端、使能、复位和时钟端传播。普通门只说明组合依赖，改变该位未必改变结果。";
        if(stops.Count==0){
            yield return new("没有符合条件的 D 端",scope+"  ·  当前选通与写使能",Sub,Hint:note);
            yield return new("仍可能用于控制或输出","用「下游」查选择、使能等端口",Ice,()=>ChartMenu(s,RouteMode.Loads));
            yield break;
        }
        if(d.Selected<0){
            yield return new($"本拍可达 {stops.Count} 个 D 端",scope+"  ·  选一个查看路径",MapWrite,Hint:note);
            foreach(var stop in stops){
                int u=stop.Unit;var g=F.Units[u];
                yield return new(ChartDestinationName(u),$"{stop.Hops} 级组合门   Q {F.Values[g.Y]}"+(MaskQ(u)?"":" → "+F.Preview[g.Y]),MapPick,
                    ()=>{d.Pick(u);s.Scroll=0;scene.InvalidateVisual();},F.Owner(u).Path+"\n"+note,"dest-"+u);
            }
            yield break;
        }
        int target=d.Selected;var ff=F.Units[target];
        if(stops.Count>1)yield return new("‹  另选接收端",scope+"  ·  共 "+stops.Count+" 位",Ice,
            ()=>{d.Pick(-1);s.Scroll=0;scene.InvalidateVisual();},note,"dest-all");
        string dest=ChartDestinationName(target);
        yield return new("写入  "+dest,MaskQ(target)?$"D {F.Values[ff.A]}    Q {F.Values[ff.Y]}    EN 1":$"D {F.Values[ff.A]}    Q {F.Values[ff.Y]} → {F.Preview[ff.Y]}    EN 1",MapWrite,
            ()=>ChartJumpGate(s,target),F.Owner(target).Path+"\n"+note,"dest-end");
        int hops=d.Path.Length-1;
        yield return new(hops==0?"所选位直达 D 端":$"一条最短路径  ·  {hops} 级",scope+"  ·  数据依赖，未测时延",Ice,Hint:note);
        int n=d.Source;
        for(int k=0;k<hops;k++){
            int u=d.Path[k];var g=F.Units[u];var p=F.Owner(u);
            string pin=g.Kind==Kind.Mux?$"S={F.Values[g.C]}  选 D{F.Values[g.C]}":
                g.Design.InputCount==1?"A":g.A==g.B?"A、B":n==g.A?"A":"B";
            string line=$"{pin}   {F.Values[n]} → {F.Values[g.Y]}";
            bool view=IsSystemPart(p)||p!=F.Source.Adapter&&Book[p.Parent].Titles.ContainsKey(p);
            yield return new($"{k+1}   {GateShort(g.Kind)}   ·   教学 {u+1}",line,MapData,
                view?()=>ChartJumpGate(s,u):null,$"{p.Path}\nN{n} → N{g.Y}   {line}\n{note}","dest-step-"+k);
            n=g.Y;
        }
        yield return new("仅显示数据端依赖","不含使能、选择、复位、时钟端",Sub,Hint:note);
    }
}
using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static string VText(int v)=>v switch{0=>"0",1=>"1",_=>"Z"};
    static string Electrodes(Micro m,Placement p,int k){
        int v=m.Local(p)[k],old=m.Local(p,true)[k];
        return v==old?VText(v):VText(old)+" → "+VText(v);
    }
    static string Connection(Micro m,Placement p,int k)=>m.S.Node(p,k)+"   "+Electrodes(m,p,k);
    static string SignalText(Micro m,int n)=>m.V[n]==m.Old[n]?m.V[n].ToString():m.Old[n]+" → "+m.V[n];
    string PhysicalSummary{
        get{
            if(Glass is not Micro m)return "缺少实测版图";
            return $"{m.D.Report.Transistors:N0} MOS   ·   {m.D.Nets.Length:N0} 个线网";
        }
    }
    void DeviceSearch(Micro m){
        var grid=GridOf([-1,5,0],[-1]);searchBox.Width=double.NaN;
        searchBox.ToolTip="输入 T 管号、P 焊盘号、实例、线网名、Magic 提取名或 U、N 编号。回车定位。";
        if(!searchBox.IsKeyboardFocusWithin)
            searchBox.Text=m.DeviceId>0?"T"+m.DeviceId:m.Net>=0?m.D.Nets[m.Net]:m.Chip?.Name??"";
        grid.Add(searchBox);
        grid.Add(Btn("",()=>DoSearch(searchBox.Text),"search","定位管号、实例或线网"),2);
        Put(grid,9);
    }
    void DoSearch(string word){
        if(!RealLayer||Glass is not Micro m){FindMos(word);return;}
        string key=word.Trim().Replace(",","");
        int n;
        if(key.Length==0){LayoutCatalog();return;}
        bool Num(char letter,out int x){
            x=0;
            return char.ToUpperInvariant(key[0])==letter&&int.TryParse(key.AsSpan(1),out x);
        }
        if(FindOrigin(m,key))return;
        if(Num('P',out n)&&m.Probe!=null){
            if(n<1||n>m.Probe.Pads.Length){Notify($"焊盘号为 P1 到 P{m.Probe.Pads.Length}");return;}
            OpenPad(m,m.Probe.Pads[n-1]);
        }else if(Num('T',out n)||int.TryParse(key,out n)){
            PickChannel(n,true);
        }else if(m.D.ByName.TryGetValue(key,out int j)||m.D.ByName.TryGetValue(key.ToUpperInvariant(),out j)){
            EnterMicro(j);
        }else if((n=Array.FindIndex(m.D.Nets,q=>string.Equals(q,key,StringComparison.Ordinal)))>=0){
            SelectNet(m,n,true);
        }else if(Num('U',out n)||Num('N',out n)||Num('M',out n))FindMos(key);
        else{
            int index=Array.FindIndex(m.D.Chips,p=>string.Equals(p.Name,key,StringComparison.OrdinalIgnoreCase));
            if(index>=0)EnterMicro(index);else LayoutCatalog(key);
        }
        scene.Focus();
    }
    void PickChannel(int number,bool fit){
        var m=Glass;if(m==null)return;
        int j=m.D.LocateDevice(number);
        if(j<0){Notify($"这块版图的有效物理管号为 T1 至 T{m.D.Report.Transistors}");return;}
        m.DeviceMode=true;
        if((m.Mask&Films.Metals)!=0)m.Mask=Films.Local;
        m.Mask|=(1u<<4)|(1u<<6);
        LockGlass(m,j,number-m.D.Chips[j].FirstDevice,zoomIn:fit);
    }
    void SelectNet(Micro m,int n,bool fit=false){
        int j=ActiveTerminal(m,n);
        LockGlass(m,j,net:n);
        if(fit)CenterNet();
    }
    static string Meaning(Placement c){
        string name=c.M.Name[..c.M.Name.LastIndexOf('_')];
        return name switch{
            "xor2"=>"异或门，当两个输入不同，输出为 1。",
            "nand2"=>"与非门，两个输入同时为 1 时输出 0。",
            "nor2"=>"或非门，两个输入同时为 0 时输出 1。",
            "and2"=>"与门，A 与 B 都为 1 时输出 1。",
            "or2"=>"或门，至少一个输入为 1 就输出 1。",
            "inv" or "clkinv" or "clkinvlp" or "bufinv"=>"反相器，输入低时上拉，输入高时下拉。",
            "mux2"=>"二选一选择器，S 为 0 选 A0，S 为 1 选 A1。",
            "dfrtp"=>"带低有效异步清零的上升沿 D 触发器。RESET_B 为 0 时强制 Q 为 0。",
            "dfxtp"=>"上升沿 D 触发器。程序装载或保持由外部选择器决定。",
            "conb"=>"固定电平单元，给常量输入提供实际物理驱动。",
            "tapvpwrvgnd"=>"阱和衬底接触，连接体端与电源网络。",
            "fill"=>"填补标准单元行内空隙，保持阱与电源轨连续。",
            "diode"=>"天线保护二极管，降低加工期间栅极积累电荷的风险。",
            "decap"=>"电源去耦单元。器件在真实版图中，未参与指令逻辑。",
            "clkbuf"=>"时钟缓冲器，分担下游负载，逻辑极性不变。",
            _=>c.M.InPins.Length==1&&c.M.OutPins.Length==1?"缓冲器，隔离负载并恢复信号驱动能力。":"由 SKY130 HD 单元库的电路定义。"
        };
    }
    void InspectMicro(){
        if(Glass is not Micro m){
            Small("L4    /    GDSII",Gold);Head("没有版图数据");TextLine(MissingDie);return;
        }
        var d=m.D;var s=m.S;
        var c=m.Chip;
        bool overview=m.AutoPick&&m.Zoom<1.8;
        Small("L4    /    SKY130 HD   ·   "+(macro=="bank"?MacroName:d.Report.Top),Lilac);
        if(overview){
            Head(macro!=""?MacroName:FullChip?(C.Piped?"五级流水线 · 整片":"单周期 · 整片"):area==Area.Cache?"LRU 物理核心":C.Piped?"五级流水线核心":"单周期核心");
            if(m.Ring is ProbeFrame p)ProbeOverview(m,p);
            Pair("核心尺寸",$"{Um(d.Width)} × {Um(d.Height)} μm");
            Pair("逻辑 MOS",$"{d.Report.LogicMos:N0}");
            Pair("去耦 MOS",$"{d.Report.DecapMos:N0}",Sub);
            Pair("布局实例",$"{d.Report.Instances:N0}",Sub);
            Pair("信号与电源网",$"{d.Report.Nets:N0}",Sub);
            if(m.Ports!=null)Pair("裸片端子图",$"{m.Ports.Signals} 条信号  ↗",Ice,false,"查看真实 GDS 引脚位置 · O",TerminalView);
        }else if(m.Fet is Device device)Head($"T{m.DeviceId}    {device.Type}");
        else if(m.Net>=0)Head(d.Nets[m.Net]);
        else if(c!=null)Head(c.M.Name);
        else Head("无对应物理实例");
        if(m.Probe!=null&&overview&&m.Ring==null)
            Op($"查看 {m.Probe.Pads.Length} 个焊盘    ·    K",ToggleFrame,"probe");
        if(overview&&macro=="")Op("三维芯片空间    ·    U",VolumeOpen,"layers",true);
        DeviceSearch(m);
        if(m.ProbeRemark is {} skipped)TextLine(skipped);
        if(!overview&&c!=null&&c.M.Mos.Length>0&&File.Exists(MagicFile(m)))Op("追溯 GDS 与 SPICE    ·    M",OriginPanel,"probe");
        MacroInspector(m);
        if(overview)Op(C.Isolated?"追踪本次请求    ·    J":"追踪当前指令    ·    J",WalkDialog,"time");
        if(m.Wire is MaskWalk path)WireInspector(m,path);
        else if(!overview&&HasLink(m))Op("沿真实布线追踪    ·    B",WireView,"probe");
        if(!overview&&HasRc(m)&&WhichLink(m).Net>=2)Op("互连 RC 实验    ·    E",RcView,"time");
        if(d.Storage.Length>0&&m.Ports!=null)Op("时钟树    ·    Ctrl F2",()=>ClockExplorer(),"time");
        if(m.D.Key is "corex" or "pipex" or "mx1" or "mx5")Op("中断返回实验    ·    Shift F4",()=>EpcTrial(m.D.Key),"time");
        if(m.Ports!=null)Op("静态时序路径    ·    Shift F2",()=>StaticExplorer(),"time");
        Op("立体工艺剖面    ·    Z",ShowSection,"probe");
        if(c!=null&&LocalWindow.Candidate(c)&&HasRc(m))Op("局部电压波形    ·    F3",LocalDialog,"time");
        if(c!=null&&c.M.Mos.Length>0)Op("导通与截止复演    ·    F4",ActivationDialog,"time");
        if(c!=null&&c.M.Mos.Length>0)Op("标准单元开关实验    ·    V",SwitchLab,"probe");
        if(!overview&&DifferenceSource(m).Net>1)Op("单网反相实验    ·    X",ImpactView,"probe");
        if(ContainsAdder&&CanMeasure(d.Key))Op("片内 addu 瞬态    ·    Y",MeasureAdder,"time");
        if(ContainsAdder&&m.Mos<0)Op("ALU 进位波形    ·    A",CarryDialog,"time");
        if(m.D.Key=="adder"&&HasTrace("adder"))
            Op("独立瞬态实验    ·    ngspice",()=>ShowVoltage("adder","tt",c?.Name??"",Math.Max(0,m.Mos),m.Mos>=0?2:0),"time");
        if(m.Mos<0&&m.Wave is Propagation wave)TimingInspector(m,wave);
        if(overview){
            Section("本拍观察");
            string dep=MicroStage(m)<0?"各级合计":C.Isolated?"访存":Computer.Stages[focusStage];
            int n=MicroStage(m)<0?s.Stages.Count(x=>x!=0):s.ActivityCounts[MicroStage(m)];
            Pair(dep+"依赖",$"{n:N0} 个实例",Mint,false);
            Pair("稳态线网翻转",$"{s.Toggles:N0}",Ice);
            Pair("数字导通",$"{s.Conducting:N0} / {d.Report.Transistors:N0}",Gold);
            if(m.Trace==TraceView.Dependency)TextLine("高亮被当前指令使用的门和实际布线。稳定的操作数也参与计算。");
            else if(m.Trace==TraceView.Toggle)TextLine(F.Falling?"比较本拍的高、低时钟相位。":F.High?"比较上升沿前后的电平。":"比较相邻两拍的低相稳态。两次采样之间的短脉冲不计入此数。");
            else if(m.Trace==TraceView.Conducting)TextLine("栅极允许源漏导通，不代表存在持续电流，也不代表参与了本条指令。");
            else TextLine("颜色区分不同的工艺层。缩小后按几何覆盖率合成，放大可见原始边界。");
            if(c!=null)Op("放大当前单元  ↗",()=>EnterMicro(m.Cell),"probe",true);
            Op("器件与布线索引",()=>LayoutCatalog(),"search");
        }
        if(c!=null){
            if(!overview&&m.Fet is Device t){
                int[] v=m.Local(c);
                bool on=t.Conducts(v);
                Pair("沟道开关",on?"导通":"截止",on?Mint:Dim,false);
                bool switched=v[t.Gate]!=m.Local(c,true)[t.Gate];
                Pair("栅极是否翻转",switched?"是":"否",switched?Gold:Sub,false);
                string role=StageList(s.Stages[m.Cell]);
                Pair("所属门的依赖",role!=""?role:"本拍未选",role!=""?Ice:Sub,false);
                ChannelRole(m,c,t);
                var box=c.DeviceBox(m.Mos);
                Pair("W  /  L",box.Height+" / "+box.Width+" nm");
                Pair("GDS 位置",Um(box.X)+", "+Um(box.Y)+" μm");
                TextLine($"{t.Type} 的栅为 {(t.P?"低":"高")} 时导通。"+(on?
                    $"此刻连通 {s.Node(c,t.Drain)} 与 {s.Node(c,t.Source)}。":"此刻不连通源漏。"),on?Mint:Sub);
                Dual("‹  上一只","下一只  ›",()=>PickChannel(m.DeviceId-1,true),()=>PickChannel(m.DeviceId+1,true));
                Section("四端连接    /    "+t.Id);
                void Pin(string key,int k){
                    int n=c.PinNet(k);
                    Pair(key,Connection(m,c,k),m.Channel(c,k)<0?Gold:Ice,true,"查看这个电极的连接",()=>{
                        if(n>=0)LockGlass(m,m.Cell,m.Mos,n,k);
                        else LockGlass(m,m.Cell,m.Mos,-1,k);
                    });
                }
                Pin("栅 G",t.Gate);Pin("漏 D",t.Drain);Pin("源 S",t.Source);Pin("体 B",t.Bulk);
                var strengths=DriveStrength.Classify(c.M,v);
                if(strengths[t.Source]==LinkKind.Limited||strengths[t.Drain]==LinkKind.Limited)
                    TextLine("理想开关值只表示连向哪条电源轨。这里有内部源漏节点经 NMOS 传高或 PMOS 传低，实际电压可能未到电源轨。",Gold);
                if(v[t.Drain]<0||v[t.Source]<0)TextLine("Z 表示这块扩散区没有静态驱动。模型没有将储存电荷强行置零。",Gold);
                TextLine("sky130_fd_pr__"+t.Model,Dim,11.8);
                TextLine("源、漏采用 PDK SPICE 的端子命名。版图比较允许等价的源漏交换。",Dim,11.7);
            }
            if(m.Mos>=0&&m.Wave is Propagation transient)TimingInspector(m,transient);
            if(m.Net>=0)InspectNet(m);
            else if(m.Node>=0){
                Section("单元内部节点");
                Pair(c.M.Nodes[m.Node],Electrodes(m,c,m.Node),Gold);
                int k=0;
                foreach(var (j,t2) in c.M.Mos.Index())if(t2.Gate==m.Node||t2.Drain==m.Node||t2.Source==m.Node){
                    int num=c.FirstDevice+j;
                    Pair($"T{num}",t2.Type+"  /  "+(t2.Gate==m.Node?"G":t2.Drain==m.Node?"D":"S"),Ice,true,"查看所接晶体管",()=>PickChannel(num,true));k++;
                }
                if(k==0)TextLine("器件内部标记或体区");
            }
            if(m.MaskAt>=0){
                var layer=Stencil.Masks[m.MaskAt];Section(layer.Title+"   /   "+layer.Gds);TextLine(layer.Note);
            }
            Section(overview?"依赖路径采样":"标准单元与功能归属");
            Pair("实例",c.Name,Lilac);
            Pair("库单元",c.M.Name,Sub);
            TextLine(PathLabel(m,m.Cell),Bright);
            TextLine(Meaning(c));
            int owner=s.UnitOf[m.Cell];
            if(owner>=0){
                var u=F.Units[owner];var part=F.Owner(owner);
                Pair("逻辑编号","U"+(owner+1)+(u.Lane<0?"":"  ·  bit "+u.Lane));
                Pair("路径",StageList(s.Stages[m.Cell]) is string a&&a!=""?a:"此刻未选",Mint,false);
                Dual("定位 Logisim","展开逻辑门",()=>Enter(part.Parent,part),()=>GateMap(part,owner));
            }
            if(c.M.Mos.Length>0){
                Pair("管号",$"T{c.FirstDevice} … {c.FirstDevice+c.M.Mos.Length-1}");
                if(m.Mos<0)Dual("查看单元","第一只 MOS",()=>EnterMicro(m.Cell),()=>PickChannel(c.FirstDevice,true));
                if(!overview){
                    Section("全部器件    /    "+c.M.Mos.Length);
                    foreach(var (j,mx) in c.M.Mos.Index()){
                        int id=c.FirstDevice+j;
                        bool on=mx.Conducts(m.Local(c));
                        Pair($"{(mx.P?"P":"N")}{j+1}  ·  T{id}",on?"导通":"截止",on?Mint:Dim,false,$"{mx.Id}  ·  {s.Node(c,mx.Gate)}",()=>PickChannel(id,false));
                    }
                }
            }
            if(!overview){
                Section("引脚与线网");
                foreach(var (k,n) in c.Nets.Index()){
                    if(n<0){Pair(c.M.Pins[k],"未接外部",Dim,false);continue;}
                    int pin=k;
                    Pair(c.M.Pins[pin],d.Nets[n]+"   "+SignalText(m,n),n<=1?Dim:Ice,true,"高亮同网跨层走线",()=>LockGlass(m,m.Cell,net:n,node:pin));
                }
            }
        }else if(m.Net>=0)InspectNet(m);
        if(!overview){
            Op("返回裸片全景",()=>{UnlockGlass();following=true;Fit();SetToolbar();Sync();},"fit");
            Op("器件与布线索引",()=>LayoutCatalog(),"search");
        }
        Section("数据来源");
        Pair("GDS · SHA-256",d.Report.Gds[..14],Sub,true,d.Report.Gds);
        Pair("网表交叉核对",$"{s.CheckedState:N0} D   /   {s.CheckedOutputs:N0} 逻辑值",Mint,false);
        TextLine("载入的几何来自实际工艺版图。晶体管采用数字开关模型，提取的互连用于独立 STA 和 SDF 数字回放。",Dim,11.9);
        Op("查看物理验证记录",PhysicalReport,"probe");
    }
    void InspectNet(Micro m){
        int n=m.Net;var d=m.D;
        Section("版图线网    /    "+d.Nets[n]);
        Pair("采样电平",SignalText(m,n),Gold);
        if(m.Ports?.Terminals.FirstOrDefault(t=>t.Net==n) is {} pin){
            Pair("顶层"+pin.Kind,pin.Name,Ice,true,"打开裸片端子图",TerminalView);
            if(!pin.Supply){
                Pair("金属着陆区",MetalTitle(pin)+"  ·  "+pin.Box().Width+" × "+pin.Box().Height+" nm");
                Pair("中心坐标",Um(pin.Box().X)+", "+Um(pin.Box().Y)+" μm");
                Op("定位裸片端子",()=>OpenTerminal(m,pin),"probe");
            }
            InspectPads(m,pin);
        }
        Pair("上层布线矩形",d.NetRoutes[n].Length.ToString("N0"));
        int w=m.S.WireOf[n];if(w>=0)Pair("逻辑网号","N"+w,Ice);
        var z=d.NetRoutes[n].Select(j=>d.Routes[j].Layer).Distinct().Order().Select(j=>Stencil.Masks[j].Name);
        TextLine(string.Join(" · ",z),Sub,11.8);
        if(n<2){TextLine(n==0?"逻辑地与衬底连接。":"逻辑电源与 N 阱连接。");return;}
        Op("高亮整条线网",CenterNet,"fit");
        Op(m.Break==n?"撤销翻转断点":"此线网翻转时暂停",()=>{
            m.Break=m.Break==n?-1:n;Sync();
        },"probe",m.Break==n);
        void Row(string l,int idx){
            Pair(l,d.Chips[idx].Name,Ice,true,PathLabel(m,idx),()=>LockGlass(m,idx,net:n,zoomIn:true));
        }
        if(d.Driver[n]>=0)Row("驱动",d.Driver[n]);else Pair("驱动","顶层端口",Sub,false);
        int count=d.Loads[n].Length;Pair("接收端",count.ToString("N0"));
        foreach(int j in d.Loads[n].Take(12))Row("下游",j);
        if(count>12)Op("列出全部下游",()=>FanoutList(m,n));
    }
}

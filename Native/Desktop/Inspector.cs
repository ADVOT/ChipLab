namespace ChipLab.Desktop;
public sealed partial class Shell
{
    T Put<T>(T ui,double top=0) where T:FrameworkElement{
        ui.Margin=new(0,top,0,0);inspector.Children.Add(ui);return ui;
    }
    void Small(string s,string color=Dim)=>Put(Txt(s,11.8,color,true),1);
    void Head(string s)=>Put(Txt(s,18.2,Bright,true),6);
    void TextLine(string text,string ink=Sub,double size=12.5){if(text.Length>0)Put(Para(text,size,ink),8);}
    void Section(string value){
        Put(Rule(),16);Put(Txt(value,13.5,Bright,true),13);
    }
    void Op(string label,Action click,string icon="",bool accent=false,string help=""){
        var b=Btn(label,click,icon,help,accent);Put(b,9);
    }
    void Pair(string key,string value,string ink=Bright,bool mono=true,string tip="",Action? action=null){
        var row=GridOf([-1,0],[-1]);
        var t=Txt(key,12.2,Sub);t.ToolTip=key;row.Add(t);
        var v=Txt(value,12.4,ink,true,mono);v.MaxWidth=Math.Max(120,inspectorScroll.Width*.59);
        v.ToolTip=tip!=""?tip:value;row.Add(v.Margin(5),1);
        if(action==null){Put(row,7);return;}
        var btn=new Button{Content=row,Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,Padding=new(2,3,2,3),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        btn.Click+=(_,_)=>action();
        if(tip!="")btn.ToolTip=tip;
        Put(btn,2);
    }
    void Dual(string l,string r,Action onL,Action onR){
        var g=GridOf([-1,6,-1],[-1]);
        var a=Btn(l,onL);var b=Btn(r,onR);a.Padding=b.Padding=new(3,5,3,5);g.Add(a);g.Add(b,2);Put(g,9);
    }
    void RefreshInspector(){
        var offset=inspectorScroll.VerticalOffset;
        if(searchBox.Parent is Grid parent)parent.Children.Remove(searchBox);
        inspector.Children.Clear();
        if(area==Area.Ram)RamInspector();
        else if(tier==1)PackageInspector();
        else if(RealLayer)InspectMicro();
        else if(tier==4&&unit>=0)FetInspector();
        else if(tier==3&&gatePart!=null)GateInspector();
        else if(tier==3&&wire!=null)BusInspector(wire);
        else if(IsSystemPart(selected))SystemInspector(selected!);
        else if(selected!=null)PartInspector(selected);
        else{
            Small("当前位置");Head(BlockTitle(circuit));
            TextLine("点击元件或导线查看全名、位宽、电平和对应器件。双击子电路可以进入内部。");
            Pair("元件",Dotted(circuit.Drawn().Length));Pair("理想开关数",Dotted(F.CountMos(circuit)));Op("查找元件",SearchDialog,"search");
        }
        inspectorScroll.ScrollToVerticalOffset(offset);
    }
    void PackageInspector(){
        if(Glass is {Substrate:{} model} m0){CarrierPanel(m0,model);return;}
        if(Glass?.CarrierRemark is {} note)TextLine(note,Gold);
        var t=PhysicalNote(physical);
        Small("L1    /    封装外观",Ice);Head(t.title);TextLine(t.desc);
        if(area==Area.Cpu){
            Pair("结构",ModeName,Mint,false);
            Pair("取指 PC",Hex(F.Pc,4));Pair("指令",Hex(F.Instruction));
            Op(board.LidRaised?"合上顶盖":"升起顶盖",ToggleLid,board.LidRaised?"down":"up");
        }else{
            Pair("有效容量","256 B");
            Op(board.LidRaised?"收起裸片":"展出裸片",ToggleLid,board.LidRaised?"down":"up");
            Pair("组织","4 组 × 4 路");Pair("每块","4 × 32 bit");
            Pair("当前状态",CacheStatus,Gold,false);
        }
        Section("本拍信号");
        TextLine(area==Area.Cpu?Story():C.Linked&&C.Memory.Active?C.Memory.ToString():"当前没有有效的外部缓存访问。",Bright);
        if(Glass is Micro m)Pair("版图 MOS",Dotted(m.D.Report.Transistors));
        Op("查看功能分区",()=>ChangeView(area,2),"layers",true);
        if(Glass?.Probe is {} ring){
            Pair("探针版",$"{ring.Pads.Length} 处焊盘  ↗",Ice,false,"查看 GDS 裸焊盘 · K",ToggleFrame);
            TextLine("焊盘使用工艺库开口和真实上层金属。未建模键合线、I/O 驱动或静电保护。",Sub,12);
        }
        Op("打开顶层电路",()=>Enter(RootBlock),"CPU");
        if(Glass?.Ports is not null)Op("裸片端子图    ·    O",TerminalView,"probe");
        Op("进入 GDS 显微镜",()=>ChangeView(area,4),"probe");
        Section("模型范围");TextLine("封装与主板为教学模型，引脚和载板尺寸不代表实物封装。核心逻辑来自 Logisim，制造层只显示导入的 GDS 数据。");
    }
    string PinTitle(Part p,int j){
        if(p.Name=="MemoryLink")return "端口 "+j;
        string pin=p.Symbol.Ports[j].Pin;
        if(pin!="")return pin;
        string[] names=p.Name switch{
            "PC"=>["NPC","clk","reset","PC"],
            "IM"=>["PC","Instr"],"ALU"=>["type","A","B","outputA","zero"],
            "EXT"=>["imm16","EXTop","Ext32"],
            "Register"=>["Q","D","CLK","CLR","EN"],
            "Adder"=>["A","B","和","Cin","Cout"],"Subtractor"=>["A","B","差","Bin","Bout"],
            "RAM"=>["读数据","地址","Sel","OE","CLR","CLK","WE","写数据"],"ROM"=>["读数据","地址","Sel"],
            "Counter"=>["Q","D","CLK","CLR","LD","EN","进位"],
            "Comparator"=>["A","B",">","=","<"],
            "Multiplexer"=>Enumerable.Range(0,1<<int.Parse(p.Symbol.Attr("select","1"))).Select(a=>"D"+a).Concat(p.Symbol.Attr("enable","true")=="true"?["选择","使能","Y"]:new[]{"选择","Y"}).ToArray(),
            _=>[]
        };
        int[] bus=p.Pins[j];
        string wireName=SignalName(p.Parent,bus);
        if(j<names.Length)return names[j];
        return wireName.StartsWith("N")&&wireName.Length>1&&char.IsDigit(wireName[1])?"端口 "+j:wireName;
    }
    void PartInspector(Part p){
        int mask=Flow.Parts[p.Id];
        var visible=Flow.Live(mask);
        Small((tier==2?"L2   /   ":"L3   /   ")+Breadcrumb(p.Parent),tier==2?Mint:Gold);
        Head(PartName(p));
        Put(Txt(p.Title,12,Ice,false,true),5).ToolTip=p.Path;
        var current=visible?StageList(mask&Flow.VisibleMask):"不在当前路径";
        Put(Badge(current,visible?Light(mask):Dim),9).HorizontalAlignment=HorizontalAlignment.Left;
        if(p.Name=="Cache Group"||p.Name=="Cache Block"||p.Name=="Rank"){
            int set=inspectSet<0?C.Set:inspectSet;
            if(p.Name=="Cache Group"&&p.Child!=null)set=Array.IndexOf(C.Groups,p.Child);
            if(set>=0){
                string title="组 "+set;
                var ways=C.Ways(set);
                if(inspectWay>=0){
                    var w=ways[inspectWay];title+=" / 路 "+w.Index;
                    Pair(title,w.Valid?"有效":"空行",w.Valid?Mint:Dim,false);
                    Pair("Tag",Asm.Bits((uint)w.Tag,6));Pair("Rank",w.Rank.ToString(),Lilac);
                }else Pair(title,"有效 "+ways.Count(q=>q.Valid)+" / 4",Mint,false);
            }
        }
        if(p.Name=="DM"&&C.Linked)Pair("Cache",CacheStatus,Gold,false);
        if(p.Name=="Register"&&p.Pins.Length>=5){
            int[] bits=p.Port(0);
            Pair("Q   →   Q′",BusText(bits)+" → "+FormatBus(Fabric.Read(bits,F.Preview),bits.Length),Mint);
        }
        TextLine(PartInfo(p));
        if(p.Name=="DM"&&C.Linked)Op("查看 Cache 当前访问",()=>ChangeView(Area.Cache,2),"Cache",true);
        if(tier==2)Op("定位 Logisim 元件",()=>Enter(p.Parent,p),"probe",true);
        if(p.Child!=null)Op("进入 "+p.Child.Name+" 电路",()=>Enter(p.Child),"expand",tier==3);
        if(p.Count>0&&tier==3)Op("展开到基本逻辑门",()=>GateMap(p),"layers");
        if(Flow.FindCell(p)>=0)Op(OutsideDie(p.First)?"查看理想开关":"定位到物理版图",()=>FromPart(p),"CPU");
        int count=F.CountMos(p);
        if(count>0){
            Pair("教学开关数",Dotted(count));
            Pair("路径内单元",$"{Flow.Counts[p.Id]:N0} / {p.Count:N0}",visible?Mint:Sub);
        }
        if(p.Pins.Length>0)Section("端口与电平");
        for(int j=0;j<p.Pins.Length;j++){
            int[] bits=p.Pins[j];if(bits.Length==0)continue;
            string dir=p.Name=="MemoryLink"?"":p.Symbol.Ports[j].Dir switch{"i"=>"← ","o"=>"→ ",_=>"↔ "};
            string label=PinTitle(p,j);int active=Flow.ForBus(bits);string val=BusText(bits);
            Pair(dir+label+"   · "+bits.Length,val,Flow.Live(active)?Light(active):Sub,true,label+"  ·  "+bits.Length+" bit\n"+Asm.Bits(F.Word(bits),bits.Length)+"\n点击逐位检查",()=>{
                if(tier!=3||circuit!=p.Parent)Enter(p.Parent,p);
                SelectBus(bits);
            });
        }
        var bias=F.Design.Biases.Where(b=>b.Part==p).ToArray();
        if(bias.Length!=0){
            Section("未接输入");
            TextLine("底版有 "+bias.Length+" 个未驱动输入位。该数字实现使用明确的固定电平，并在需要时屏蔽未定义的结果。",Gold);
            foreach(var q in bias.GroupBy(a=>new{a.Port,a.High}))Pair("端口 "+q.Key.Port,q.Count()+" 位 → "+(q.Key.High?"1":"0"));
        }
        Section("图纸位置");Pair("锚点",$"({p.Shape().Pos[0]}, {p.Shape().Pos[1]})",Sub);
        if(p.Count>0)TextLine($"教学开关编号   M{F.MosOf(p.First)} 至 M{F.MosOf(p.End)-1}",Dim,11.9);
        if(p.Parent.Owner!=null)Op("上级电路",()=>Enter(p.Parent.Owner.Parent,p.Parent.Owner),"back");
    }
    void BusInspector(int[] bus){
        string label=SignalName(circuit,bus);
        Small("L3    /    信号探针",Gold);Head(label);
        uint word=F.Word(bus);
        Pair("位宽",bus.Length+" bit");Pair("无符号",word.ToString());
        Pair("十六进制",Hex(word,(bus.Length+3)/4),Mint);
        if(bus.Length==32)Pair("有符号",unchecked((int)word).ToString());
        string info=Meaning(label);
        if(info!="")TextLine(info);
        int active=Flow.ForBus(bus);
        TextLine(Flow.Live(active)?"路径   "+StageList(active&Flow.VisibleMask):"这根信号当前未被所选路径使用。",Flow.Live(active)?Light(active):Dim);
        var touching=circuit.Parts.Where(p=>p.Pins.Any(pin=>pin.AsSpan().SequenceEqual(bus))).Where(p=>p.Name!="Tunnel").Take(12).ToArray();
        if(touching.Length>0){
            Section("直接相连");
            foreach(var q in touching)Pair(PartName(q),q.Shape().Pos[0]+","+q.Shape().Pos[1],Ice,true,"定位 "+q.Title,()=>{SelectPart(q);ZoomPart(q);});
        }
        Section("逐位定位");
        for(int n=bus.Length-1;n>=0;n--){
            int id=bus[n];int driver=F.Drivers[id];bool present=Flow.Live(Flow.Nodes[id]);
            Pair($"[{n}]    N{id}",F.Values[id]+(driver>=0?"    U"+(driver+1):driver==-2?"    固定":"    外部"),present?LevelColor(id):Sub,true,driver>=0?"进入该位的驱动单元":"外部或配置输入",driver>=0?()=>ShowCell(driver):null);
        }
    }
    void FetInspector(){
        var t=F.Inspect(mos,C.Sampling);var f=t.Device;var s=t.State;var d=t.Cell.Design;
        Small("L4    /    理想开关",Lilac);
        var top=GridOf([-1,0],[-1]);
        top.Add(Txt("M"+t.Number,19,Bright,true,true));top.Add(Badge(t.IsOn?"导通":"截止",t.IsOn?Mint:Sub),1);Put(top,7);
        Put(Txt(t.Type+"   /   G"+(f.Group+1).ToString("D2")+"   /   "+GateName(d.Groups[f.Group]),13.1,Lilac,true,true),5);
        var grid=GridOf([-1,5,0],[-1]);searchBox.Width=double.NaN;
        if(!searchBox.IsKeyboardFocusWithin)searchBox.Text="M"+mos;grid.Add(searchBox);
        grid.Add(Btn("",()=>FindMos(searchBox.Text),"search","查找 M 管号、U 单元号或 N 网络号"),2);Put(grid,11);
        Dual("‹  上一只","下一只  ›",()=>BrowseMos(-1),()=>BrowseMos(1));
        TextLine($"{t.Type} 在栅极为 {(f.P?0:1)} 时导通，连接{(f.P?"上拉":"下拉")}网络。当前栅极为 {s.Text(f.Gate)}，源漏{(t.IsOn?"接通":"断开")}。",Bright);
        Op("检验这只管",ChannelPanel,"audit",true);
        Section("四端状态");
        void Term(string label,int id){
            string name=t.Pin(id),state=s.Text(id);
            string display=t.Net(id);
            int driver=id switch{
                CellDesign.A=>F.Drivers[t.Cell.A],CellDesign.B=>F.Drivers[t.Cell.B],CellDesign.C=>F.Drivers[t.Cell.C],
                _=>-1
            };
            var origin=d.Groups.FirstOrDefault(g=>g.Output==id&&g.Id!=f.Group);
            Action? click=driver>=0?()=>ShowCell(driver):origin!=null?()=>PickMos(t.Cell.FirstMos+origin.First,true):null;
            Pair(label+"   "+name,display+"  ·  "+state,s.IsKnown(id)?s.IsHigh(id)?Mint:Ice:Dim,true,display+"   "+name+" = "+state+(click!=null?"\n点击追踪驱动":"") ,click);
        }
        Term("栅 G",f.Gate);Term("源 S",f.Source);Term("漏 D",f.Drain);Term("衬底 B",f.Body);
        if(!s.IsKnown(f.Source)||!s.IsKnown(f.Drain))TextLine("此内部节点与两条电源轨都断开，标为悬空。模型不追踪残余电荷。",Gold);
        Section("U"+(unit+1)+"   ·   "+d.Label);
        TextLine(d.Formula,Mint,13.3);
        Pair("来源",t.Owner.Title,Sub,false,t.Owner.Path);
        if(t.Cell.Lane>=0)Pair("位索引",t.Cell.Lane.ToString());
        Pair("输出 N"+t.Cell.Y,s.Text(d.Output),s.IsHigh(d.Output)?Mint:Ice);
        if(t.Cell.Kind==Kind.FlipFlop){
            Pair("沿前 Q",F.Values[t.Cell.Y].ToString());
            Pair("采样 Q′",F.Preview[t.Cell.Y].ToString(),Gold);
            TextLine(C.Sampling?"当前展示 CLK 为 1 的采样结果，各寄存器将在下一步一起提交。":"当前 CLK 为 0。主锁存器跟随输入，从锁存器保持上一次的 Q。");
        }
        Op("返回来源电路",()=>{if(t.Owner.Name=="MemoryLink")Enter(F.Cpu,F.Cpu.Sub("DM"));else Enter(t.Owner.Parent,t.Owner);},"back");
        int l=PriorLane(-1),r=PriorLane(1);
        if(l>=0||r>=0)Dual("‹  前一位","后一位  ›",()=>ShowCell(l),()=>ShowCell(r));
        Section("追踪输入");
        for(int k=0;k<d.InputCount;k++){
            int node=t.Cell.Input(k),src=F.Drivers[node];
            string label=d.Names[k+2];
            string desc=src>=0?"U"+(src+1):src==-2?"常量":"外部";
            Pair(label+"   N"+node,desc+"  ·  "+s.Text(k+2),src>=0?Ice:Dim,true,src>=0?"进入上游单元":"顶层时钟、常量或程序输入",src>=0?()=>ShowCell(src):null);
        }
        Op("查看输出去向",()=>Fanout(t.Cell.Y),"right");
        Section("本管验证");
        if(proofs.TryGetValue(SourceId,out var prev)){
            TextLine(prev.Summary(t),Mint,13);
            TextLine($"全机验证包含 {prev.Samples:N0} 个沿前样本和触发器采样相位。标准单元单独穷举，整机只统计实际见到的状态。");
        }else TextLine("当前没有与此拓扑匹配的逐管观测文件。",Gold);
        Op("查看整机验证",ProofDialog,"audit");
    }
}

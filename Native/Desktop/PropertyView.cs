using ChipLab.Silicon;
using System.Windows.Automation;
using static ChipLab.Silicon.PropertyBook;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    string propSelected="",propSignal="";
    int propSource;
    // Query types are fixed by the evidence package. A solver example can
    // start at any admissible state, even when reset cannot reach that state.
    void PropertiesDialog(string key="",string initial=""){
        var m=quadOpen?quad?.Inside:RealLayer?Glass:null;
        if(key=="")key=m?.D.Key??(C.Isolated?"cache":C.Extended?(C.Piped?"pipex":"corex"):C.Piped?"pipe":"cpu");
        var p=Sheet("形式验证    /    "+Builds.Single(q=>q.Id==key).Short,"",1140);
        propSelected=propSignal="";propSource=0;
        var nav=new WrapPanel();p.Children.Add(nav);
        foreach(string name in new[]{"basics","adder","alu","grf","cpu","pipe","corex","pipex","cache","bank","mx1","mx5"}){
            var b=Btn(name.ToUpperInvariant(),()=>PropertiesDialog(name),tip:Builds.Single(x=>x.Id==name).Short,accent:key==name);
            b.Padding=new(13,6,13,6);nav.Children.Add(b.Margin(0,0,5,4));
        }
        try{
            var book=PropertyBook.Load(App.Evidence,key);
            var card=ReadBuild(key)??throw new InvalidDataException("找不到这份设计的版图索引");
            var file=card.files.Single(f=>f.relative=="Native/Evidence/"+key+".contracts.json");
            if(!file.Same(ArtifactFile(key,"contracts.json")))throw new InvalidDataException("证据索引已变更");
            PopulateProperties(p,book,card,initial);
        }catch(Exception ex){
            if(App.Testing)throw;
            p.Children.Add(Para("暂时没有相匹配的形式检查报告。"+ex.Message,13.1,Gold).Margin(0,15));
        }
    }
    static TextBox ProofText(string text,double size,double height,bool wrap=false)=>new(){
        Text=text,IsReadOnly=true,FontFamily=Fixed,FontSize=size,Background=B(Bg),Foreground=B(Bright),Padding=new(10,8,10,8),
        BorderBrush=B(Line),BorderThickness=new(1),Height=height,AcceptsReturn=true,
        HorizontalScrollBarVisibility=wrap?ScrollBarVisibility.Disabled:ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,TextWrapping=wrap?TextWrapping.Wrap:TextWrapping.NoWrap
    };
    static Button EvidenceChoice(string label,FrameworkElement content,Action choose,bool active){
        var button=new Button{Content=content,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new(9,5,9,5),
            BorderBrush=B(active?"#285E56":Bg),Background=B(active?Teal:Bg)};
        AutomationProperties.SetName(button,label);button.Click+=(_,_)=>choose();return button;
    }
    void PopulateProperties(StackPanel p,PropertyBook book,ArtifactSheet card,string initial){
        var menu=GridOf([-1,0],[0]);p.Children.Add(menu.Margin(0,7));
        var title=Txt("",14.3,Mint,true);menu.Add(title);
        menu.Add(Btn("芯片档案",()=>BuildDetail(card),"layers",flat:true),1);
        p.Children.Add(Para(book.scope,13,Sub).Margin(0,0,0,10));
        bool compact=ActualWidth<904,shortPage=ActualHeight<825;
        var frame=compact?GridOf([-1],[0,0]):GridOf([278,17,-1],[0]);
        p.Children.Add(frame);
        var list=new StackPanel();var detail=new StackPanel();
        var selector=frame.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Height=compact?176:shortPage?343:445,Background=B(Bg)});
        frame.Add(detail,compact?0:2,compact?1:0);
        var bottom=new WrapPanel();p.Children.Add(bottom.Margin(0,11));
        var note=Para("全称检查在给出的前提下搜索反例。实例主动要求条件成立，展示一组可行赋值。初始状态可能无法从复位到达，未选出的信号也不能默认补零。",12.5,Sub);
        p.Children.Add(note.Margin(0,5));
        var q=book.groups.SelectMany(g=>g.All).FirstOrDefault(e=>e.id==initial)??book.groups[0].claims[0];
        var group=book.groups.Single(g=>g.All.Contains(q));
        var rows=new Dictionary<Item,Button>();
        void Pick(Section section,Item item){
            group=section;q=item;propSource=0;propSignal="";Show();
        }
        foreach(var g in book.groups){
            if(book.groups.Length>1)list.Children.Add(Txt(g.title,13.1,Bright,true).Margin(9,8));
            void Fill(Item[] items,bool ex){
                list.Children.Add(Txt((ex?"求解器实例    /    ":"全称检查    /    ")+items.Length,12.2,ex?Gold:Mint,true).Margin(10,9,0,4));
                foreach(var t in items){
                    var strip=GridOf([24,-1],[0]);
                    strip.Add(Txt(ex?"∃":"∀",14,ex?Gold:Mint,true,true));
                    strip.Add(Txt(t.title,12.9,Bright,true),1);
                    var b=EvidenceChoice(t.title,strip,()=>Pick(g,t),t==q);
                    b.ToolTip=t.id+"    /    "+t.Invocation;
                    list.Children.Add(b);rows[t]=b;
                }
            }
            Fill(g.claims,false);Fill(g.models,true);
        }
        void FileSlice(bool log){
            string relative="/contracts/"+group.test+(log?"/run.log":"/harness.sv");
            var file=card.files.Single(x=>x.relative.EndsWith(relative,StringComparison.Ordinal));
            var path=file.Locate();
            if(path==null){detail.Children.Add(Para("保留项目中的 ASIC 目录即可查阅原件。已核对的断言和全部实例值仍可离线使用。",13,Gold));return;}
            try{
                string excerpt=PropertyBook.Extract(path,group,q,log);
                detail.Children.Add(ProofText(excerpt,12.6,340));
            }catch(Exception e){
                if(App.Testing)throw;
                detail.Children.Add(Para("未能核对原件。"+e.Message,13,Gold));
            }
        }
        void Show(){
            propSelected=q.id;
            foreach(var (item,b) in rows){
                b.Background=B(item==q?Teal:Bg);b.BorderBrush=B(item==q?"#285E56":Bg);
            }
            title.Text=$"{group.title}    ·    {book.passed} 项全称检查    /    {book.witnesses} 组实例";
            detail.Children.Clear();bottom.Children.Clear();
            string accent=q.Example?Gold:Mint;
            var h=GridOf([-1,0],[0]);detail.Children.Add(h.Margin(1,4));
            h.Add(Txt(q.title,17,Bright,true));
            h.Add(Txt(q.Example?"找到一组赋值":"前提下无反例",13.4,accent,true),1);
            detail.Children.Add(Txt($"{group.solver}    /    {q.variables:N0} 个变量    ·    {q.clauses:N0} 个子句    ·    日志 L{q.line}",12.3,Sub).Margin(1,6,0,8));
            if(propSource>0)FileSlice(propSource==2);
            else{
                detail.Children.Add(ProofText(q.statement,13,q.Example?(shortPage?53:69):108,true));
                if(q.signals is {} pins){
                    ShowPins(detail,q,pins,shortPage);
                }else{
                    detail.Children.Add(Txt("向求解器提交的条件",13.1,Ice,true).Margin(1,14,0,6));
                    detail.Children.Add(ProofText(q.Invocation,13,42));
                    detail.Children.Add(Para("把上面的错误指示信号 "+q.Target+" 固定为 1，求解器找不到满足模型与前提的输入。这证明它在所检查的范围内恒为 0。",13.3,Bright).Margin(0,9));
                    detail.Children.Add(Txt("求解日志    /    "+q.Mark,12.6,Mint,true,true).Margin(1,9,0,5));
                    detail.Children.Add(ProofText(q.Result,12.7,42));
                    detail.Children.Add(Para("可以打开检查电路，追溯判断条件里的中间信号。整组用时 "+group.elapsed.ToString("N2")+" 秒。",12.6,Sub).Margin(0,10));
                }
            }
            string[] modes=["条件与取值","检查电路  L"+q.row,"求解日志  L"+q.line];
            for(int i=0;i<modes.Length;i++){
                int v=i;
                bottom.Children.Add(Btn(modes[i],()=>{propSource=v;Show();},accent:propSource==v).Margin(0,0,5,2));
            }
            var rtl=Txt("RTL  "+book.rtl[..12]+"…     SV  "+group.harness[..12]+"…",12,Dim,false,true);
            rtl.ToolTip="RTL   "+book.rtl+"\nSV    "+group.harness+"\nLOG   "+group.log+"\nYosys "+group.rev;
            bottom.Children.Add(rtl.Margin(8,8));
        }
        Show();
        if(initial!="")selector.Loaded+=(_,_)=>{
            var button=rows[q];
            var y=button.TranslatePoint(new Point(0,0),list).Y+button.ActualHeight;
            selector.ScrollToVerticalOffset(Math.Max(0,y-selector.ViewportHeight+6));
        };
    }

    // Only published WaveJSON pins appear here. Avoid calling an instruction
    // at a different pipeline stage the "current" committed instruction.
    static string PropertyHint(Item q){
        var values=q.signals!.ToDictionary(s=>s.name,s=>s.Value);
        uint V(string name)=>values[name];
        string Hex(string name)=>Asm.Hex(V(name));
        return q.id switch{
            "wrong_high"=>$"课程电路保留 PC 高 4 位，实际跳到 {Hex("actual_ip")}。换成 PC＋4 的高 4 位会跳到 {Asm.Hex(((V("pc")+4)&0xF0000000u)|((V("ir")&0x03ffffffu)<<2))}。",
            "link_plus_eight"=>$"写入返回地址 {Hex("wb_data")}，即当前 PC＋4。带延迟槽的链接地址为 {Asm.Hex(V("pc")+8)}。",
            "mutant_mru"=>$"缺失时要找到最久未用的行。由路 0 到路 3 的排名为 {string.Join("、",Enumerable.Range(0,4).Select(i=>(V("rank_state")>>(i*2))&3))}，3 对应最近访问。",
            "counter_wrap"=>"两个 10 位计数器都取最大值，这一拍命中后同时回到 0。实例中只展示求解命令选出的信号。",
            "cross_all_bits"=>$"0x{V("a"):X8} ＋ 0x{V("b"):X8} ＋ {V("cin")}，低 32 位为 {Hex("y")}，最高位进位为 {V("cout")}。",
            "write_collision"=>$"两路都在写 {Asm.R((int)V("a3"))}，第二路的 {Hex("wd2")} 生效。比较 wd、wd2 与 newval。",
            "mutant_lane_shift"=>$"存储器字地址为 {V("addr_word")}，实际写使能为 {Asm.Bits(V("ww"),4)}。把片选旋转一位会写到另一组。",
            "wrong_unlock"=>"对照旧 Status 与本次写入生效后的异常级。Shift F4 可查看从复位启动、实际到达这类边界的另一项实验。",
            "older_irq"=>"提交端先受理中断。年轻存数的地址虽未对齐，本拍既不提交它的异常，也不能让它写内存。",
            "stall_ex"=>"译码级依赖前一条加载。检查 di 与 ei 的寄存器编号，以及当前的 stall 取值。",
            _=>"求解器找到使 "+q.Target+" 非零的赋值。选择信号查看位串，同一串数据可按无符号数或补码解释。"
        };
    }
    void ShowPins(StackPanel panel,Item q,Pin[] pins,bool shortPage){
        panel.Children.Add(Para(PropertyHint(q),12.9,Gold).Margin(0,5,0,4));
        var grid=GridOf([-1,10,-1],[0]);
        var detail=new StackPanel();
        var list=new StackPanel();
        var scroll=new ScrollViewer{Content=list,Height=shortPage?167:214,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=B(Bg)};
        grid.Add(scroll);grid.Add(detail,2);panel.Children.Add(grid);
        var pinRows=new Dictionary<Pin,Button>();
        void Peek(Pin v){
            propSignal=v.name;detail.Children.Clear();
            foreach(var (pin,button) in pinRows){
                button.BorderBrush=B(pin==v?"#285E56":Bg);
                button.Background=B(pin==v?Teal:Bg);
            }
            var bar=GridOf([-1,0],[0]);bar.Add(Txt(v.name,14.2,Ice,true,true));
            bar.Add(Txt(v.width+" bit",12.4,Sub,false,true),1);detail.Children.Add(bar.Margin(0,4));
            detail.Children.Add(Txt("0x"+v.hex,18,Mint,true,true).Margin(0,3));
            detail.Children.Add(ProofText(v.Formatted,12,52,true).Margin(0,4));
            void Display(string tag,string data){
                var line=GridOf([90,-1],[0]);line.Add(Txt(tag,12.2,Sub));line.Add(Txt(data,12.8,Bright,true,true),1);
                detail.Children.Add(line.Margin(0,3));
            }
            Display("无符号",v.unsigned);
            if(v.width>1)Display("补码",v.Signed.ToString());
            var reg=v.name is "wb_rd" or "a3" or "a3_2" or "a1" or "a2" or "a4";
            if(reg&&v.width==5)Display("寄存器",Asm.R((int)v.Value));
            if(v.name=="ir"&&pins.Any(s=>s.name=="pc")){
                var pc=pins.First(s=>s.name=="pc");
                detail.Children.Add(Para("按指令字解读    "+Asm.Disassemble(v.Value,pc.Value,true),12.1,Ice).Margin(0,2));
            }
        }
        foreach(var v in pins){
            var row=GridOf([-1,90,31],[0]);
            row.Add(Txt(v.name,12.3,Ice,true,true));row.Add(Txt("0x"+v.hex,12.1,Bright,false,true),1);
            row.Add(Txt(v.width.ToString(),11.4,Dim,false,true),2);
            var b=EvidenceChoice("信号 "+v.name,row,()=>Peek(v),false);
            b.ToolTip=v.name+" ["+(v.width-1)+":0]    "+v.Formatted;pinRows[v]=b;list.Children.Add(b);
        }
        Peek(pins.FirstOrDefault(s=>s.name==propSignal)??pins[0]);
        panel.Children.Add(Txt(q.Invocation+"     →     "+q.Target+" ≠ 0",12.2,Lilac,false,true).Margin(0,6));
        panel.Children.Add(Para("此处特意让零值断言失败，以便取出实例。日志里的 FAIL 表示找到了所需赋值。",12.3,Sub).Margin(0,3));
    }
}

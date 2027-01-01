using ChipLab.Silicon;
using ChipLab.Course;
using System.IO.Compression;
using System.Xml.Linq;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    sealed partial class CourseDesk
    {
        static Button Switcher(string label,bool selected,Action change,string tip=""){
            var button=Btn(label,change,tip:tip,flat:true);
            button.Content=Txt(label,12.9,selected?Paint.Nav:Sub,selected);
            button.Padding=new(10,5,10,5);
            button.BorderBrush=B(selected?Paint.NavLine:Line);
            button.Background=B(selected?NavFill:Bg);
            return button;
        }
        Button TopicLink(string id,string? title=null,Action? open=null,bool prompt=false){
            var entry=catalog[id];var topic=entry.Topic;
            var text=title??(prompt?entry.Prompt:topic.Title);
            var g=GridOf([-1,0],[0]);
            var titleLine=Para(text,13.5,Bright);g.Add(titleLine.Margin(1,1,10,1));
            var src=topic.Refs.FirstOrDefault(s=>s.Code!="00")??topic.Refs.First();
            var code=Txt(PageLabel(src,true)+"   ›",12.2,Paint.Nav,false,true);g.Add(code,1);
            var button=Fill(g,text,open??(()=>Visit(id)));
            button.Padding=new(4,6,7,6);button.BorderThickness=new(0,0,0,1);button.BorderBrush=B(Line);
            button.ToolTip=entry.Prompt+"\n"+topic.Source;
            return button;
        }
        void Links(params string[] ids){
            foreach(var id in ids)Reading.Children.Add(TopicLink(id));
        }
        void Questions(){
            Title("想用实验回答什么？","搜自然语言、概念或页码。每个问题都回到原课程矩阵中的同一个知识点。");
            var focus=new[]{"loaduse","rank"};
            foreach(var id in focus){
                var item=catalog[id];
                var r=GridOf([64,-1,0],[0]);
                r.Add(Txt(id=="rank"?"LRU":"RAW",16,Paint.Nav,true,true));
                var words=Para(item.Prompt,15.4,Bright);words.FontWeight=FontWeights.SemiBold;r.Add(words,1);
                r.Add(Txt("预测下一步  ›",12.7,Paint.Nav).Margin(10),2);
                var b=Fill(r,item.Prompt,()=>Visit(id));b.Padding=new(14,12,15,12);
                Reading.Children.Add(Hair(b,new(2,0,0,0),NavFill).Margin(0,0,0,8));
            }
            H("从课程问题进入",shown.Count==0?"左侧清除筛选后可以浏览全部问题。":"当前筛选可探索 "+shown.Count+" 项，按课件顺序排列。");
            foreach(var t in shown.Where(t=>!focus.Contains(t.Id)))Reading.Children.Add(TopicLink(t.Id,prompt:true));
            Foot("引导实验 2 项    /    课程推演 "+book.Topics.Length+" 项",Btn("查找问题",()=>{Find.Focus();Find.SelectAll();},"search"));
        }
        string HostLabel(){
            string place=host.area switch{Area.Cache=>"Cache",Area.Ram=>"主存",Area.Cpu=>"CPU",Area.Time=>"时序",_=>"系统主板"};
            if(HasHost){
                int layer=host.space==SpaceMode.Lead?host.lead:host.quadActive;
                place+="   /   "+layer.ToString("00")+" "+(layer switch{1=>"封装",2=>"数据通路",3=>"逻辑电路",_=>"器件"});
            }
            return place+"   ·   C"+host.C.Cycle+"   ·   "+host.programName;
        }
        void Hardware(){
            var current=host.StudyKey();
            Title("从正在看的硬件出发",HostLabel());
            var path=HasHost?host.InspectorPath(host.quad!):"";
            if(path!="")Text(path,Dim,12.4);
            Reading.Children.Add(TopicLink(current,"当前问题    "+catalog[current].Prompt,()=>Visit(current,true,false,HostLabel()+"    "+path)));
            if(host.area==Area.Cpu&&HasHost){
                var p=host.quad!;var j=host.ChartIndex();
                int u=host.LimitGate(p,j?.Teacher(p.Inside.Cell)??-1);
                if(u>=0&&j?.Loop(u) is {} lp){
                    var mux=p.Inside.D.Chips[lp.Mux];var ff=p.Inside.D.Chips[lp.Dff];
                    var v=p.Inside.Local(mux);
                    H("写回选择器    /    "+host.ChartDestinationName(u));
                    Text($"{mux.Name}   ·   {mux.M.Pins[lp.HoldPin]} 反馈 Q = {SwitchSurvey.Symbol(v[lp.HoldPin])}     {mux.M.Pins[lp.DataPin]} 写入 = {SwitchSurvey.Symbol(v[lp.DataPin])}     S = {SwitchSurvey.Symbol(v[lp.SelPin])}",Bright);
                    Text($"选择输出接 {ff.Name}.{ff.M.Pins[lp.DPin]}。S = 1 取新值，S = 0 取该触发器自己的 Q。");
                    Links("mux","dff","registers");
                }
            }
            void Group(string name,string text,params string[] ids){
                H(name,text);
                var wrap=new WrapPanel();
                foreach(var id in ids){
                    var t=catalog[id].Topic;
                    var b=Switcher(t.Title,current==id,()=>Visit(id,true,false,HostLabel()),catalog[id].Prompt);
                    wrap.Children.Add(b.Margin(0,0,6,6));
                }
                Reading.Children.Add(wrap);
            }
            Group("CPU   /   从取指到写回","PC 驱动 IM，指令字段进入控制器与 GRF，ALU 的计算结果参与访存或写回。","von","rtype","control","registers","mux","dff","alu","offset");
            Group("流水线   /   相邻指令的关系","先确认结果产生和使用的时刻，再区分转发、保持与冲刷。","pipebits","bypass","loaduse","reorder","branchhazard");
            Group("Cache   /   地址与最近使用顺序","标记与有效位决定能否命中。组内各路的秩参与替换。","block","setmap","rank","write","amat");
            Group("主存与地址转换","跟踪字节地址如何定位存储体，再区分 TLB、页表和缓存。","matrix","bank","chipselect","tlb","addressflow");
            Group("晶体管与时钟","从逻辑电平进入基本单元，区分稳态与边沿采样。","gates","dual","fulladd","setup");
            Foot("此页只读当前硬件。执行实验时保留主程序、时钟与镜头。",Btn("回到原硬件",host.CloseSheet,"back"));
        }
        void Relations(){
            var topic=catalog[Topic.Id];var id=Topic.Id;
            Title("只看一步之内的关系",catalog[id].Topic.Title+"    /    "+id);
            var g=GridOf([-.95,29,-1.2,29,-1],[0,0]);
            var left=new StackPanel();var right=new StackPanel();
            g.Add(Txt("先修    /    可直接跳过",12.8,Dim,true),0);g.Add(Txt("当前问题",12.8,Paint.Nav,true),2);g.Add(Txt("下一步验证",12.8,Dim,true),4);
            g.Add(left.Margin(0,12),0,1);g.Add(right.Margin(0,12),4,1);
            Button Link(string key,bool prompt){
                var dest=catalog[key];
                var p=new StackPanel();
                p.Children.Add(Para(prompt?dest.Prompt:dest.Topic.Title,13.3,Bright));
                p.Children.Add(Txt(key+"    ›",11.5,Paint.Nav,false,true).Margin(0,4));
                return Fill(p,dest.Topic.Title,()=>Visit(key));
            }
            if(topic.Before.Length==0)left.Children.Add(Para("起点，可直接开始。",13.2,Dim));
            foreach(var r in topic.Before)left.Children.Add(Hair(Link(r,false),new(0,0,0,1),Bg));
            foreach(var r in topic.After.Take(3))right.Children.Add(Hair(Link(r,true),new(0,0,0,1),Bg));
            if(topic.After.Count==0)right.Children.Add(Para("暂时没有直接后继。可在下方选择对照。",13,Dim));
            var current=new StackPanel();current.Children.Add(Para(topic.Prompt,15,Bright));
            current.Children.Add(Txt("回到实验   ›",12.5,Paint.Nav,true).Margin(0,7));
            g.Add(Txt("→",18,Dim).Margin(5),1,1);g.Add(Txt("→",18,Dim).Margin(5),3,1);
            g.Add(Hair(Fill(current,"回到当前实验",()=>Visit(id)),new(2,0,0,0),NavFill).Margin(0,12),2,1);
            Reading.Children.Add(g.Margin(0,11));
            if(topic.After.Count>3){
                H("其他直接后继");
                foreach(string key in topic.After.Skip(3))Reading.Children.Add(TopicLink(key,prompt:true));
            }
            H("还可以比较","对照主题独立列出，可以后看。");
            Reading.Children.Add(TopicLink(topic.Compare,prompt:true));
            H("能说明什么");
            Text(Topic.Verify);
            Foot("选择节点后可点「知识关系」继续深入，返回时保留原实验参数。",Btn("当前实验",()=>Visit(id),"next"));
        }
        void Records(){
            var a=journal.For(Topic.Id);var id=Topic.Id;
            Title("学习记录",Topic.Title+"    /    "+id);
            Text("只有你点选下方等级才会改变掌握程度。测验、预测和错误只记入本次尝试。",Dim);
            var values=new WrapPanel();
            for(int k=0;k<levels.Length;k++){
                int value=k;values.Children.Add(Switcher(levels[k],a.Level==k,()=>PickLevel(value)).Margin(0,0,6,6));
            }
            Reading.Children.Add(values);
            Reading.Children.Add(Switcher(a.Revisit?"取消待回做":"加入待回做",a.Revisit,Bookmark).Margin(0,5));
            H("最近的尝试    /    "+a.Attempts.Count);
            if(a.Attempts.Count==0)Text("尚未提交这项实验的预测。");
            foreach(var attempt in a.Attempts.AsEnumerable().Reverse().Take(8)){
                Reading.Children.Add(Txt(attempt.Time.ToLocalTime().ToString("MM/dd  HH:mm")+"     "+attempt.Version+"     "+(attempt.Correct?"符合":"需核对"),12.5,attempt.Correct?Mint:MapControl,true));
                Text("我的预测    "+attempt.Prediction+"      实测或推演    "+attempt.Measured);
            }
            if(GuidedLab.Supports(id)){
                foreach(var pair in journal.Predictions.Where(x=>(id=="rank"?Notebook.IsRank(x.Key):Notebook.IsPipe(x.Key))&&x.Value.Notes.Length>0)){
                    H(CaseTitle(pair.Key)+"    /    我的解释");Text(pair.Value.Notes);
                }
            }
            void VisitSaved(string key){
                if(journal.For(key).Place is {} prior){Push();Restore(prior);}else Visit(key);
            }
            H("待回做");
            string[] retry=journal.Records.Where(x=>x.Value.Revisit&&catalog.Items.ContainsKey(x.Key)).Select(x=>x.Key).ToArray();
            if(retry.Length==0)Text("没有待回做项。",Dim);
            foreach(var key in retry)Reading.Children.Add(TopicLink(key,open:()=>VisitSaved(key)));
            H("最近停留");
            foreach(var pair in journal.Records.Where(p=>p.Value.Place!=null&&catalog.Items.ContainsKey(p.Key)).Reverse().Take(12)){
                var rec=pair.Value;
                Reading.Children.Add(TopicLink(pair.Key,levels[rec.Level]+"    "+catalog[pair.Key].Topic.Title,()=>VisitSaved(pair.Key)));
            }
            Foot("本机保存    /    界面主题与学习记录相互独立",Btn("继续这项实验",()=>VisitSaved(id),"nextClock"));
        }
        sealed record Challenge(string Name,string Previous,string Input,string Expected,string Fault,string[] Topics);
        static readonly Challenge[] Build=[
            new("CMOS 反相器","从高、低两种数字电平开始。","令 A 依次为 0、1。","输出依次为 1、0。追踪 P 管上拉与 N 管下拉。","若下拉支路断开，A=1 时输出不能保证为 0。",["gates","dual"]),
            new("与非门与组合逻辑","复用上拉、下拉的互补关系。","依次测试 00、01、10、11。","二输入 NAND 得到 1、1、1、0。","把 N 管串联误接成并联，01 便可能同时建立上拉和下拉路径。",["gates","simplify","minterm"]),
            new("全加器与选择器","用上一关的门组合 XOR、AND、OR。","A=1，B=0，Cin=1。再用选择器取和位或进位。","S=0，Cout=1。核对 8 组输入和选择端顺序。","漏掉 Cin 的传播项，当前输入下会丢失进位。",["fulladd","mux","ahead"]),
            new("触发器与寄存器","复用选择器，分别接 Q 反馈和写入数据。","初始 Q=0。D=1、WE=0 走一拍，再让 WE=1。","Q 依次为 0 和 1。再写相同的 1，Q 保持。","反馈端误接常零时，已写入的 1 会在停写时丢失。",["rs","dff","setup"]),
            new("32 位 ALU 与 GRF","把组合位片和带使能寄存器扩至 32 位。","R9=21，R10=7，运算选择加法，写 R8。","读口给出 21 和 7。加法结果为 28，写零号寄存器仍读零。","若写地址误用 rt，R10 会被改写。",["alu","registers","rtype"]),
            new("只执行 addu 的单周期通路","把取指、GRF、ALU 和写回接成一条组合路径。","addu $t0, $t1, $t2。设 PC=0x3000，两个源分别为 21 和 7。","上升沿之后 R8=28，PC=0x3004，数据存储器没有写入。","ALU 的 B 端若误选立即数，加数会取自指令低位。",["rtype","control","singlepath"]),
            new("加入 lw、sw 与 beq","在加法通路上复用地址计算与比较。","基址 32，先 sw 写入 21，再 lw 读到另一个寄存器并比较相等。","两个访问落在同一字。相等时按 PC+4 加上左移 2 位的有符号偏移转移。","若 lw 写回 ALU 地址，就会得到 32 而非 21。",["offset","branch","control"]),
            new("五级流水线","把单周期数据和控制按阶段一起锁存。","让三条无依赖加法连续进入空流水线。","没有额外等待时，第 5 拍开始提交，第 7 拍排空。","只延迟数据、不延迟写地址，可能写进下一条指令的目标。",["throughput","pipebits","structural"]),
            new("转发、保持与冲刷","在级间寄存器上比较源、目的编号与有效位。","比较紧邻的 lw 与 addu，再在两者之间放一条独立指令。","取数命中且启用旁路时，数据暂停从 1 拍降为 0。","若转发了地址 32 而不是数据 21，最终和会变成 39。",["loaduse","bypass","reorder","branchhazard"]),
            new("Cache、异常与虚拟存储","沿访存请求检查地址翻译、组内命中及异常入口。","冷启后顺序读 0、64、128、192、0、256。另做 TLB 未命中重试。","请求 256 替换 64。地址转换独立实验核对 EPC、填表与重试。","如果刚命中 0 却没有更新次序，下一次会误换 0。",["rank","epc","tlb","addressflow"])
        ];
        void BuildCourse(){
            var item=Build[buildStep];
            Title("从零搭 CPU    /    "+(buildStep+1).ToString("00")+"   "+item.Name,
                "十关设计练习。现有入口可观察、改参数和验证，任意拖线与自动生成新芯片仍待开发。");
            var strip=GridOf(Enumerable.Repeat(-1d,10).ToArray(),[-1]);
            for(int k=0;k<Build.Length;k++){
                int n=k;var step=Build[k];
                strip.Add(Switcher((n+1).ToString("00"),k==buildStep,()=>{buildStep=n;Repaint(true);},step.Name).Margin(0,0,4),n);
            }
            Reading.Children.Add(strip.Margin(0,4,0,12));
            H("复用上一关");Text(item.Previous);H("给定输入");Text(item.Input,Bright);
            H("预期行为");Text(item.Expected,Mint);
            H("故障反例    /    设计推理");Text(item.Fault,MapControl);
            H("用现有实验核对","按题设检查参数和观察条件。反例供推理，未在自动改线后的芯片上测量。");
            Links(item.Topics);
            var next=Btn("下一关",()=>{buildStep++;Repaint(true);},"right");next.IsEnabled=buildStep<Build.Length-1;
            var back=Btn("上一关",()=>{buildStep--;Repaint(true);},"back");back.IsEnabled=buildStep>0;
            Foot("当前关卡可随时返回，进度与掌握程度分别记录。",next,back);
        }

        static string SourceFolder=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"大二上","计组","课件");
        internal static string[] SlideText(CourseDeck d,int at){
            if(!d.File.EndsWith(".pptx",StringComparison.OrdinalIgnoreCase))return [];
            string file=Workbook.MatchDeck(d,SourceFolder);
            using var z=ZipFile.OpenRead(file);
            XDocument Part(string key){
                var e=z.GetEntry(key)??throw new InvalidDataException("课件缺少 "+key);
                using var input=e.Open();
                return XDocument.Load(input);
            }
            var ids=Part("ppt/presentation.xml").Descendants().Where(e=>e.Name.LocalName=="sldId").ToArray();
            if(at<1||at>ids.Length)return [];
            string id=ids[at-1].Attributes().First(a=>a.Name.LocalName=="id"&&a.Name.NamespaceName!="").Value;
            var rels=Part("ppt/_rels/presentation.xml.rels");
            string target=rels.Descendants().First(e=>(string?)e.Attribute("Id")==id).Attribute("Target")!.Value;
            if(!target.StartsWith("slides/slide",StringComparison.Ordinal)||target.Contains(".."))return [];
            var slide=Part("ppt/"+target);
            XNamespace art="http://schemas.openxmlformats.org/drawingml/2006/main";
            return slide.Descendants(art+"p").Select(p=>string.Concat(p.Descendants(art+"t").Select(t=>t.Value)).Trim())
                .Where(s=>s.Length!=0&&s!=at.ToString()).Distinct().ToArray();
        }
        void Slides(){
            var d=book.Decks.Single(q=>q.Code==sourceDeck);
            var row=sourcePage;
            var related=book.Search(d.Code,row,"").ToArray();
            crumb.Text=d.Code+"    /    "+d.Title+"    /    第 "+row+" 页";
            Title(d.Title+"    /    "+row+" 页","本讲 "+d.Topics+" 个知识点，左侧可以切换课件或输入讲次 / 页码。");
            var prev=Btn("前一页",()=>{sourcePage--;Repaint(true);},"back");prev.IsEnabled=row>1;
            var next=Btn("后一页",()=>{sourcePage++;Repaint(true);},"right");next.IsEnabled=row<d.Pages;
            Reading.Children.Add(Row(prev,Txt(row+" / "+d.Pages,13.6,Paint.Nav,true,true).Margin(15,0,15),next,
                Btn("打开原件",OpenPage,"folder","验证 SHA-256 后打开本地完整课件",flat:true).Margin(12)));
            H("这一页能做的实验");
            if(related.Length==0)Text(book.OtherPage(d.Code,row)??"本页为补充材料，可查阅本讲其他页。",Dim);
            foreach(var topic in related)
                Reading.Children.Add(TopicLink(topic.Id,catalog[topic.Id].Prompt,()=>{
                    Push();setting=true;Find.Clear();deck=d.Code;page=row;PageNumber.Text=row.ToString();setting=false;Go(topic,guided:GuidedLab.Supports(topic.Id));
                }));
            H("课件文字    /    "+d.Code+"   p."+row);
            if(d.File.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase))Text("PDF 课件请通过「打开原件」看本页图文。");
            else try{
                var paragraphs=SlideText(d,row);
                if(paragraphs.Length==0)Text("没有可摘出的文本，请打开原件查看图形。");
                else{
                    Text(string.Join("\n",paragraphs),Bright);
                    Text("已核对文件指纹。仅读取这页形状中的文字，图形、动画与版式请查看原件。",Dim,12.1);
                }
            }catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException){
                Text("当前目录无法核对这一页。可用「打开原件」定位匹配的课件。"+e.Message,Gold);
            }
            H("本讲重点和页码");
            foreach(var topic in book.Search(d.Code,0,"").OrderBy(t=>t.Refs.First(r=>r.Code==d.Code).Start)){
                var refs=topic.Refs.Where(r=>r.Code==d.Code).ToArray();
                var name=string.Join("、",refs.Select(r=>PageLabel(r)))+"    "+topic.Title;
                Reading.Children.Add(TopicLink(topic.Id,name,()=>{sourcePage=refs[0].Start;Repaint(true);}));
            }
            Foot(d.File,Btn("返回实验",()=>{if(breadcrumbs.Count>0)Back();else Read(LessonPage.Lab);},"back"));
        }
    }
}

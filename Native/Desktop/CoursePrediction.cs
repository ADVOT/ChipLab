using ChipLab.Course;
using System.Windows.Automation;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    sealed partial class CourseDesk
    {
        internal Sketch? GuidedCanvas;
        internal TextBox? Explanation;
        internal string Warning="";
        static string CaseTitle(string key){
            if(Notebook.IsRank(key))return key=="r0"?"重访 0":"重访 64";
            string place=key[1] switch{'1'=>"移入原指令",'2'=>"额外插入",_=>"紧邻"};
            return place+(key[2]=='f'?" · 有转发":" · 无转发推演");
        }
        static string ActionName(int k,int choice)=>choice switch{
            -1=>"未选",0=>k==2?"接收 ID":"推进",_=>k==2?"插入气泡":"保持"
        };
        string What(int[] choices)=>string.Join("   ",Enumerable.Range(0,3).Select(k=>Piped.Choices[k]+" "+ActionName(k,choices[k])));
        string AnswerLabel(bool observed){
            if(Topic.Id==GuidedLab.Rank)return (observed?CacheLesson.Victim:Active.Victim)+" B 起址";
            return What(observed?Piped.Answer:Active.Actions);
        }
        internal bool Matches()=>Topic.Id==GuidedLab.Load?Active.Actions.SequenceEqual(Piped.Answer):Active.Victim==CacheLesson.Victim;
        internal void ChangeCondition(string key){
            if(key==Edition)return;
            if(Topic.Id=="rank"&&Notebook.IsRank(key))journal.LruCase=key;
            else if(Topic.Id=="loaduse"&&Notebook.IsPipe(key))journal.PipeCase=key;
            else throw new ArgumentOutOfRangeException(nameof(key));
            Warning="";UpdateNavigation();Repaint(true);Leave();
        }
        internal void Retry(){
            var old=Active;
            journal.Predictions[Edition]=new(){Notes=old.Notes};
            Warning="";UpdateNavigation();Repaint(true);Leave();
        }
        internal void Predict(int k,int value){
            var current=Active;if(current.Judged)return;
            if(Topic.Id=="rank")current.Victim=value;
            else current.Actions[k]=value;
            Warning="";Repaint();
        }
        internal void OneHint(){
            Active.Hint=!Active.Hint;Repaint();
        }
        internal void Grade(){
            var state=Active;if(state.Judged)return;
            bool lru=Topic.Id=="rank";
            if(lru?state.Victim<0:state.Actions.Any(a=>a<0)){
                Warning=lru?"请先圈出一个旧块。":"请分别选择 PC、IF/ID 和 ID/EX 的下一拍动作。";
                Repaint();return;
            }
            Warning="";state.Judged=true;state.Position=lru?6:Piped.Focus+1;UpdateNavigation();
            Remember(CaseTitle(Edition),AnswerLabel(false),AnswerLabel(true),Matches());Repaint(true);
        }
        internal void StepGuide(int to){
            var state=Active;const int first=0;
            int end=Topic.Id=="rank"?(state.Judged?6:5):(state.Judged?Piped.Beats.Length-1:Piped.Focus);
            state.Position=Math.Clamp(to,first,end);Repaint();
        }
        internal void HardwareAt(bool oneCycle=false){
            if(host.hardwarePreview is {IsVisible:true} old){old.FrameHost.Activate();return;}
            if(Topic.Id==GuidedLab.Load&&!Piped.Forward){Warning="无转发时只有教学推演。请切回有转发，查看实际五级电路。";Repaint();return;}
            var run=Run;int cursor=Active.Position;
            if(Topic.Id==GuidedLab.Rank){
                run=CacheLesson.Run;
            }else{
                run=Run with{Circuit=oneCycle?GuidedLab.Single(Gap):Piped.Circuit};
                if(oneCycle)cursor=Array.FindIndex(Piped.Image.Lines,l=>l.Text.Contains("lw",StringComparison.OrdinalIgnoreCase));
            }
            try{
                Leave();host.LaunchLesson(Topic,run,Math.Max(0,cursor));
                if(host.hardwarePreview is {} w&&w.C.Mode==Mode.Pipeline){
                    w.C.JumpScope(1);w.SetSpace(SpaceMode.Lead,2);w.showTimeline=true;w.SizeWorkbench();w.Sync();
                }
            }catch(Exception e)when(e is InvalidOperationException or InvalidDataException or IOException){
                Warning="无法在相同拍打开电路。"+e.Message;Repaint();
            }
        }
        void GuidedLesson(){
            bool rank=Topic.Id==GuidedLab.Rank;var a=Active;Explanation=null;GuidedCanvas=null;
            int focus=rank?CacheLesson.Focus:Piped.Focus;
            int end=rank?6:Piped.Beats.Length-1;
            if(a.Position<0||a.Position>(a.Judged?end:focus))a.Position=focus;
            string nav=rank?"课上 LRU 电路   /   四组、四路、16 B 块   /   每个变式从空缓存开始":
                (Piped.Forward?"课程五级流水线   /   转发开启":"无旁路教学推演   /   WB 先写，ID 同拍后读")+"   /   地址 32 已对齐，Cache 已预热，字值 21";
            Title(rank?"请求 256 前，你会换出哪个块？":"Cache 命中，紧跟 lw 的加法还用等吗？",nav);
            if(hardwareContext!="")Text("来自    "+hardwareContext,Dim,12.4);
            if(a.Judged){
                var grade=GridOf([0,-1],[-1]);
                grade.Add(Txt(Matches()?"预测符合":"再看差异",14,Matches()?Mint:MapControl,true).Margin(0,0,17));
                var verdict=Para("你的选择    "+AnswerLabel(false)+"\n"+(rank||Piped.Forward?"电路结果    ":"推演结果    ")+AnswerLabel(true),13,Bright);
                grade.Add(verdict,1);Reading.Children.Add(Hair(grade.Margin(13,7,10,7),new(2,0,0,0),NavFill).Margin(0,0,0,9));
            }
            if(rank)Ranking(a);else LoadingUse(a);
            if(Warning!="")Text(Warning,Red);
            var actions=new WrapPanel();
            if(!a.Judged){
                actions.Children.Add(Btn("提交预测",Grade,"check","只核对这一次，掌握程度保持不变",true).Margin(0,0,10));
                actions.Children.Add(Switcher(a.Hint?"收起提示":"只看一条提示",a.Hint,OneHint).Margin(0,0,7));
            }else actions.Children.Add(Btn("同条件重来",Retry,"reset","保留已提交记录，重新从同一初始状态推演").Margin(0,0,8));
            actions.Children.Add(Switcher(a.Principle?"收起原理":"先看原理",a.Principle,()=>{a.Principle=!a.Principle;Repaint();}));
            Reading.Children.Add(actions.Margin(0,9,0,4));
            if(a.Hint&&!a.Judged)Text(rank?"只看命中前后的四个秩。物理路号在这次命中时改变了吗？":"用纸画出两个相邻的 EX 和 MEM。算出地址的那一刻，加载的数据已经产生了吗？",Paint.Nav);
            if(a.Principle)Principles(rank);
            if(a.Judged)Variations(rank);
            if(!a.Judged)Text(rank?"点选一行表示选择块起始地址。路号和秩另列。":"把输入就绪和使用时刻分开判断。当前只预测观察点之后的一个边沿。",Dim,12.2);
            string note=rank?"07  /  30–39、44–48    ·    rank":"05-2  /  56–72、81    ·    loaduse";
            bool real=rank||Piped.Forward;
            var go=real?Btn("在电路中打开",()=>HardwareAt(),"layers","把当前拍送到独立的硬件窗口，保留主程序",true):Btn("切回有转发",()=>ChangeCondition("p"+Gap+"f"),"layers");
            var other=rank?Btn("地址拆分",()=>Visit("setmap"),"book",flat:true):real?
                Btn("单周期对照",()=>HardwareAt(true),"layers","对照同一段程序里的 lw 指令",flat:true):
                Btn("对照讲义",()=>NavigatePage("05-2",79),"book",flat:true);
            Foot(note,go,other);
        }

        void Principles(bool rank){
            H(rank?"地址 → 比较 → 命中与更新 → 替换":"结果产生与使用时刻");
            if(rank){
                Text("本实验只读 0 组。16 B 一块，先去掉低 4 位块内偏移，再看 2 位组号。仅当一行有效且标记相符时命中。访问会更新组内的最近使用顺序。");
                Text("本实验采用课程 LRU 电路的四组配置，页码指向映射和替换原理，课件中的其他容量例题参数可能不同。",Dim,12.6);
            }else{
                Text("lw 在 EX 完成基址加偏移，得到 32。这一步只确定去哪里取数。它在 MEM 读回 21。addu 的第一个源操作数则要在 EX 开始计算前可用。");
                Text("准备段先写入 $t3 = 21、$s0 = 32、$t2 = 7、$s1 = 1，再执行 sw 预热。完整回放已检查指定的 lw 命中，未附加存储等待。");
                Text("无转发使用直线程序的独立五级时序模型，WD 在 WB 先写，ID 后读。它没有物理开关或对应的另一颗版图。",Dim,12.4);
            }
            PageLinks(rank?[("07",30,"组相联 30–39"),("07",44,"替换 44–48")]:
                [("05-1",33,"lw / sw 33–36"),("05-2",49,"转发 49–54"),("05-2",56,"冒险 56–72"),("05-2",81,"调度 81–82")]);
        }
        void PageLinks((string code,int page,string label)[] links){
            var row=new WrapPanel();
            foreach(var p in links)row.Children.Add(Btn(p.code+"  "+p.label,()=>NavigatePage(p.code,p.page),"book","查看核对过的课件文字和出处",flat:true).Margin(0,1,4,3));
            Reading.Children.Add(row);
        }

        void LoadingUse(Prediction a){
            var data=Piped;int row=a.Position;
            var at=data.Beats[row];var anchor=data.Beats[data.Focus];var consumer=data.Beats[data.Use].Slots[2];
            if(!a.Judged){
                string current=anchor.Slots[2].Label;
                var table=GridOf([75,-1,0],[38,38,Gap>0?38:0]);
                // Omit later cycles and the value of Stall until the answer is submitted.
                void CodeLine(int n,string where,string instruction,string rhs,string ink){
                    table.Add(Txt(where,13.4,ink,true,true),0,n);
                    table.Add(Txt(instruction,15,Bright,true,true),1,n);
                    table.Add(Txt(rhs,12.5,Sub,false,true),2,n);
                }
                CodeLine(0,"#"+data.LoadAt+" EX",current,"$s0 + 0   →   地址 32",Mint);
                if(Gap>0)CodeLine(1,"#"+anchor.Slots[1].Token+" ID",anchor.Slots[1].Label,"无关指令",Dim);
                CodeLine(Gap==0?1:2,"#"+data.AddAt+(Gap==0?" ID":" IF"),consumer.Label,"$t0 + $t2   →   $t1",Lilac);
                Reading.Children.Add(Hair(table.Margin(13,5,13,5),new(2,0,0,0),Bg));
                GuidedCanvas=new Sketch{Height=Gap>0?137:107,Draw=i=>Forecast(i,data)};
                Reading.Children.Add(GuidedCanvas.Margin(0,9,0,0));
                H("C"+anchor.Clock+"   /   加法在哪一级需要 $t0？","现在停在 lw 的 EX 阶段。先判断下一拍，分别选出三个动作。");
                var grid=GridOf([92,-1,-1,-1],[42,42,42]);string[] what=["取指地址","译码指令","送入执行级"];
                for(int k=0;k<3;k++){
                    int n=k;grid.Add(Txt(data.Choices[k],14.6,Bright,true,true),0,k);
                    grid.Add(Txt(what[k],12.7,Dim),1,k);
                    for(int t=0;t<2;t++){
                        int b=t;var btn=Switcher(ActionName(k,b),a.Actions[k]==b,()=>Predict(n,b));
                        AutomationProperties.SetName(btn,"预测 "+data.Choices[n]+" "+ActionName(n,b));grid.Add(btn.Margin(5,3,0,3),2+t,k);
                    }
                }
                Reading.Children.Add(grid);
                return;
            }
            GuidedCanvas=new Sketch{Height=145,Draw=ink=>PipelineFrames(ink,data,row)};
            Reading.Children.Add(Hair(GuidedCanvas,new(0,1,0,1),Bg));
            Replay(row,data.Beats.Length-1,data.Focus,false);
            Text(ExplainBeat(data,row),Bright,13.8);
            Text("当前 PC  "+Asm.Hex(at.Pc,4)+"    /    IF/ID  "+at.Stage(1)+"    /    ID/EX  "+at.Stage(2),Paint.Nav,13);
            if(!data.Forward)Text("当前图为教学调度。最终 32 个寄存器与逐条提交均已和有旁路的课程硬件交叉核对。",MapControl,12.7);
        }

        void Forecast(Ink i,GuidedLab.PipeTrace data){
            int now=data.Focus;
            var tags=new List<int>{data.LoadAt};
            if(data.Gap>0)tags.Add(data.Beats[now].Slots[1].Token);
            tags.Add(data.AddAt);
            double width=(i.W-146)/4;
            for(int col=0;col<4;col++){
                int n=now+col-2;double x=143+width*col;bool future=col==3;
                if(col==2)i.Rect(x+2,0,width-4,i.H-1,NavFill);
                i.T("C"+(n+1)+(future?"   待预测":col==2?"   当前":""),x+width/2,5,12.4,col==2?Paint.Nav:Dim,col==2,0,width-8,.5);
            }
            for(int row=0;row<tags.Count;row++){
                int token=tags[row];double y=35+row*31;
                var inst=data.Beats[now].Slots.Single(s=>s.Token==token);
                string ink=token==data.LoadAt?Mint:token==data.AddAt?Lilac:Sub;
                i.T("#"+token+"   "+inst.Op,11,y,13.2,ink,true,1,130);
                bool had=false;
                for(int col=0;col<4;col++){
                    double x=143+width*col;bool future=col==3;
                    var trace=future?default:data.Beats[now+col-2].Slots.FirstOrDefault(s=>s.Token==token);
                    if(!future&&!trace.Valid)continue;
                    if(had){
                        double left=x-width/2+24,right=x+width/2-24;
                        if(future){for(double k=left;k<right-4;k+=8)i.L(k,y+10,k+4,y+10,Line2,1.2);}
                        else i.L(left,y+10,right,y+10,ink,1.5);
                        i.Poly([new(right-5,y+6),new(right,y+10),new(right-5,y+14)],"",future?Dim:ink,1.4,false);
                    }
                    i.T(future?"?":Computer.Stages[trace.Stage],x+width/2,y,14.6,future?Dim:ink,true,1,40,.5);had=true;
                }
            }
        }
        void PipelineFrames(Ink i,GuidedLab.PipeTrace data,int at){
            double col=(i.W-84)/5;
            for(int n=0;n<5;n++)i.T(Computer.Stages[n]+"    "+Computer.StagesZh[n],78+col*n+9,6,12.7,Sub,true,0,col-14);
            var span=Math.Clamp(at-1,0,data.Beats.Length-3);
            for(int k=0;k<3;k++){
                int row=span+k;var b=data.Beats[row];double y=31+36*k;var zone=new Rect(0,y,i.W,35);
                if(row==at||i.Over(zone))i.Rect(0,y,i.W,35,row==at?NavFill:Lift);
                i.T("C"+b.Clock,11,y+7,14,row==at?Paint.Nav:Dim,true,1);
                for(int n=0;n<5;n++){
                    var s=b.Slots[n];bool hold=b.Stall&&n<2;bool bubble=n==2&&row>0&&data.Beats[row-1].Stall;
                    string name=bubble?"注入气泡":b.Stage(n)+(hold?" 保持":"");
                    string hue=bubble||hold?MapControl:s.Token==data.LoadAt?Mint:s.Token==data.AddAt?Lilac:Sub;
                    i.L(78+n*col,y+4,78+n*col,y+32,Line);
                    i.T(name,87+n*col,y+8,col<119?11.7:13.1,hue,s.Token==data.LoadAt||s.Token==data.AddAt||hold,1,col-12);
                }
                i.Target(zone,"guide-clock-"+b.Clock,()=>StepGuide(row),b.Code(2));
            }
        }
        static string ExplainBeat(GuidedLab.PipeTrace r,int pos){
            var b=r.Beats[pos];
            if(pos==r.Focus){
                return b.Stall?"lw 刚算出地址 32。addu 下一拍就要用的 21，此时还没读出。PC 和 IF/ID 保持，给 ID/EX 注入空操作。":
                    "lw 只算出了地址。此时 ID 中的独立指令不读取 $t0，可正常进入 EX。";
            }
            if(pos==r.Focus+1){
                string head="MEM 实际命中，取回 "+b.Word+"。";
                if(!r.Forward)head="推演沿用真实命中的字 "+b.Word+"。";
                if(r.Gap==0)head+="#"+r.AddAt+" 仍在 ID，EX 是气泡。";
                else head+="EX 正在处理无关指令。";
                return head+(r.Forward?"下一拍可以从 MEM/WB 前递到 EX 的 A 端。":"关闭旁路后仍需等 WB，当前 ID 再保持一拍。");
            }
            if(pos==r.Use)return (b.ForwardA?"MEM/WB 通过 FW_A 把 21 送到 EX。":"先写后读得到 21。")+
                $"加法器读到 {b.Input} 与 7，输出 {b.Address}，随后写回 $t1。";
            if(b.Reg==8)return "$t0 在 WB 写入 21。ID 现在能读到新值，在下一拍送入 EX。";
            if(b.Reg==9)return "addu 在 WB 提交，$t1 写入 "+b.Wd+"。";
            if(pos<r.Focus)return "先由 sw 写入并预热地址 32。跟踪取指编号 #"+r.LoadAt+" 与 #"+r.AddAt+" 的位置。";
            return "本拍 EX    "+b.Code(2)+"。观察同一编号向右移动和 WB 的提交。";
        }
        void Replay(int at,int end,int point,bool rank){
            var row=GridOf([0,-1,0],[0]);
            var back=Btn(rank?"上次请求":"上一拍",()=>StepGuide(at-1),"back");back.IsEnabled=at>0;
            var next=Btn(rank?"下次请求":"下一拍",()=>StepGuide(at+1),"right");next.IsEnabled=at<end;
            row.Add(back);row.Add(next,2);
            string label=rank?"已访问 "+at+" / 6":"C"+(at+1)+" / C"+(end+1);
            var centre=Btn(label+"   ·   回判断点",()=>StepGuide(point),tip:"回到提交预测前的观察位置",flat:true);
            centre.HorizontalAlignment=HorizontalAlignment.Center;row.Add(centre,1);
            Reading.Children.Add(row.Margin(0,6,0,7));
        }
        void Ranking(Prediction a){
            var run=CacheLesson;int pos=a.Position;
            Text(run.Sequence,Paint.Nav,16);
            bool after=pos==6;var request=run.Visits[Math.Min(pos,5)];var rows=after?request.After:request.Before;
            var prev=pos==0?rows:run.Visits[pos-1].Before;
            var strip=GridOf([-1,-1,-1],[0]);
            void Field(int k,string name,string value){
                var g=new StackPanel();g.Children.Add(Txt(name,12,Dim));g.Children.Add(Txt(value,16,Bright,true,true).Margin(0,3));
                strip.Add(Hair(g.Margin(12,7,4,7),new(k>0?1:0,0,0,0),Bg),k);
            }
            Field(0,"标记   A >> 6",request.Tag.ToString());
            Field(1,"组号   [5:4]",request.Set.ToString());
            Field(2,"块内偏移   [3:0]",(request.Address&15)+" B");
            Reading.Children.Add(strip);
            H(after?"访问 256 之后":$"请求 {request.Address} 之前    /    第 {request.Set} 组",
                !a.Judged?"命中前与命中后的秩并排显示。请圈出下一次会被替换的块。":pos==0?"初始状态为四路无效。":
                $"刚完成 {run.Visits[pos-1].Address}，"+(run.Visits[pos-1].Hit?"命中":"未命中")+"，电路选中物理路 "+run.Visits[pos-1].Way+"。");
            GuidedCanvas=new Sketch{Height=183,Draw=i=>RankFrame(i,rows,prev,a)};
            Reading.Children.Add(Hair(GuidedCanvas,new(0,1,0,1),Bg));
            if(!a.Judged){
                var row=new WrapPanel();
                foreach(var line in rows.OrderBy(x=>x.Start)){
                    int address=line.Start;row.Children.Add(Switcher("块起址 "+address,a.Victim==address,()=>Predict(0,address)).Margin(0,6,6));
                }
                Reading.Children.Add(row);
            }else{
                Replay(pos,6,5,true);
                int way=run.Visits[5].Way;
                Text($"第五次访问命中 {Touch*64}，同一块仍在原路，秩升至 3。第六次请求的标记为 4，各路都不匹配。满组时物理路 {way} 的秩为 0，因此换出起址 {run.Victim} 的块。",Bright);
                Text("块号 = 起址 ÷ 16。物理路表示存放位置，秩 0 最旧，秩 3 最新。",Dim);
            }
        }
        void RankFrame(Ink i,GuidedLab.Line[] rows,GuidedLab.Line[] before,Prediction state){
            string[] tags=["物理路","V","标记","块号","起址 / B","上次秩 → 当前秩"];
            double[] xs=[.023,.188,.283,.425,.555,.735];
            for(int j=0;j<tags.Length;j++)i.T(tags[j],i.W*xs[j],7,12.4,Dim,j==5);
            foreach(var line in rows){
                double y=34+37*line.Way;
                var r=new Rect(0,y,i.W,36);
                var prior=before[line.Way];
                bool on=!state.Judged&&state.Victim==line.Start,change=prior!=line;
                if(on||i.Over(r)&&!state.Judged||change)i.Rect(0,y,i.W,36,on?NavFill:change?Alpha(Mint,.06):Lift);
                string[] value=["W"+line.Way,line.Valid?"1":"0",line.Valid?line.Tag.ToString():"—",line.Valid?line.Block.ToString():"—",
                    line.Valid?line.Start.ToString():"—",(prior.Valid?prior.Rank.ToString():"–")+"   →   "+(line.Valid?line.Rank.ToString():"–")];
                for(int j=0;j<value.Length;j++)i.T(value[j],i.W*xs[j],y+6,14,j==5&&change?Mint:on?Paint.Nav:Bright,j==4||j==5,1);
                i.L(0,r.Bottom,i.W,r.Bottom,RuleSoft);
                if(!state.Judged&&line.Valid){
                    i.Circle(i.W*.957,y+17,7,"",on?Paint.Nav:Dim,1.45);
                    if(on)i.Circle(i.W*.957,y+17,4,Paint.Nav);
                    i.Target(r,"guide-block-"+line.Start,()=>Predict(0,line.Start),"选择物理路 "+line.Way+" 中块起始地址 "+line.Start);
                }
            }
        }

        void Variations(bool rank){
            H("只改一个条件，再试一次");
            var variants=new WrapPanel();
            void Add(string key,string title,string help){
                variants.Children.Add(Switcher(title,Edition==key,()=>ChangeCondition(key),help).Margin(0,0,6,5));
            }
            if(rank){
                Add("r0","重访 0","把第五次访问改成 0");Add("r1","重访 64","把第五次访问改成 64");
            }else{
                string tail=Bypass?"f":"n";
                Add("p0"+tail,"紧邻","保持原顺序");
                Add("p1"+tail,"移入一条无关指令","把原来加法之后的 addiu $s3, $s3, 1 移入间隙，提交数不变");
                Add("p2"+tail,"额外插入一条","额外执行 ori $s1, $zero, 1，当前 $s1 已经是 1");
                Add("p"+Gap+(Bypass?"n":"f"),Bypass?"关闭转发 · 推演":"开启转发 · 电路","只改转发条件，指令顺序不变");
            }
            Reading.Children.Add(variants);
            var keys=rank?new[]{"r0","r1"}:new[]{"p0f","p1f","p2f","p0n","p1n","p2n"};
            var attempted=keys.Where(key=>journal.Predictions.TryGetValue(key,out var p)&&p.Judged).ToArray();
            var table=GridOf(rank?[-1.5,-1,-1,-1]:[-2.5,-1,-1,-1,-1],Enumerable.Repeat(27d,attempted.Length+1).ToArray());
            void RowData(int idx,string[] values,bool highlight=false){
                for(int j=0;j<values.Length;j++){
                    var label=Txt(values[j],12.65,idx==0?Dim:highlight?Paint.Nav:Bright,highlight,j>0&&idx!=0);
                    label.ToolTip=values[j];table.Add(label.Margin(7),j,idx);
                }
            }
            RowData(0,rank?["已验证条件","换出起址","块号","物理路"]:["已验证条件","暂停","提交","总拍数","$t1"]);
            foreach(var (idx,key) in attempted.Index()){
                if(rank){
                    var trial=GuidedLab.Lru(Topic,key[1]-'0');
                    RowData(idx+1,[CaseTitle(key),trial.Victim.ToString(),(trial.Victim/16).ToString(),"W"+trial.Visits[5].Way],key==Edition);
                }else{
                    var trace=GuidedLab.Pipeline(Topic,key[1]-'0',key[2]=='f');
                    RowData(idx+1,[CaseTitle(key),trace.Stalls.ToString(),trace.Commits.ToString(),trace.Beats.Length.ToString(),trace.Registers[9].ToString()],key==Edition);
                }
            }
            Reading.Children.Add(Hair(table.Margin(0,5,0,5),new(0,1,0,1),Bg).Margin(0,4,0,7));
            if(!rank){
                Text("预热指令计入总拍数。移动已有指令保持工作量，额外插入会多一次提交。两种情况下寄存器结果与单周期硬件核对。",Sub,12.9);
            }
            H(rank?"重访改变了什么，为什么路号不能当作秩？":"为什么结果相同，提交数和总拍数却可能不同？");
            var draft=Active;
            Explanation=new TextBox{Text=draft.Notes,MinHeight=61,MaxHeight=176,TextWrapping=TextWrapping.Wrap,
                AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,FontSize=13.5,Padding=new(9,6,9,6)};
            AutomationProperties.SetName(Explanation,"我的解释");
            Explanation.TextChanged+=(_,e)=>{if(e.Source is TextBox value)draft.Notes=value.Text;};
            Reading.Children.Add(Explanation.Margin(0,1,0,7));
            Reading.Children.Add(Btn("保存我的解释",()=>{Leave();host.Notify(journal.Error==""?"已记到这次实验，掌握程度不变。":journal.Error);},"save"));
            if(rank)PageLinks([("07",30,"组号和标记"),("07",44,"替换策略"),("07",47,"例题")]);
            else PageLinks([("05-2",56,"装载冒险"),("05-2",68,"冻结与气泡"),("05-2",79,"关闭转发"),("05-2",81,"代码调度")]);
            H("接下来可以验证");
            if(rank)Links("policies","write");else Links("bypass","reorder","branchhazard");
        }
    }
}

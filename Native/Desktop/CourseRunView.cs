using ChipLab.Course;
using System.Windows.Automation;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    sealed partial class CourseDesk
    {
        internal Sketch? Trace;
        Button? send;
        TextBlock? progress,stepNote;
        bool dirty;
        int Steps=>Run.Circuit?.Beats is {Length:>0} states?states.Length:Run.Rows.Length;
        void Render(){
            var t=Topic;var d=book.Decks.First(k=>k.Code==Primary(t).Code);
            int showPage=page>0&&deck==d.Code?page:Primary(t).Start;
            crumb.Text=$"{d.Code}    /    {d.Title}    /    第 {showPage} 页";
            crumb.ToolTip=d.File+"    "+t.Source;
            tools.Children.Clear();route.Children.Clear();Reading.Children.Clear();
            sourceStatus.Text="";fields.Clear();Verdict=null;Trace=null;progress=null;stepNote=null;BitsView=null;dirty=false;
            Answer=null;send=null;
            StudyTabs();
            if(panel!=LessonPage.Lab){ShowReading();return;}
            var title=GridOf([-1,0],[-1]);title.Add(Txt(t.Title,21,Bright,true));
            var small=Row(Btn("",()=>Next(-1),"back","上一个知识点",flat:true),
                Btn("",()=>Next(1),"right","下一个知识点",flat:true));
            tools.Add(title);tools.Add(small,1);
            if(hardwareContext!="")Text("来自    "+hardwareContext,Dim,12.6);
            var intro=GridOf([-1],[0,0]);intro.Add(Para(t.Idea,14.4,Bright));
            intro.Add(Para(t.Trial,13.4,Ice).Margin(0,5),0,1);
            Reading.Children.Add(intro);
            var parameters=GridOf(Enumerable.Repeat(-1d,Run.Knobs.Length).Append(0d).ToArray(),[0]);
            for(int i=0;i<Run.Knobs.Length;i++)parameters.Add(Field(i).Margin(0,0,12),i);
            var apply=Btn("计算",Commit,"nextClock","按当前输入重新计算 · Enter");
            var actions=Row(apply,Btn("",()=>Load(null),"reset","恢复本题初值",flat:true).Margin(4));
            actions.VerticalAlignment=VerticalAlignment.Bottom;parameters.Add(actions,Run.Knobs.Length);
            Reading.Children.Add(parameters.Margin(0,15,0,8));
            Reading.Children.Add(sourceStatus);
            var header=GridOf([-1,0],[-1]);var mode=Row(Badge(Run.Precision,Run.Circuit!=null?Mint:Ice));
            header.Add(mode);header.Add(Row(Choice("推演",!Masked,()=>Mask(false)),Choice("自测",Masked,()=>Mask(true)).Margin(5)),1);
            Reading.Children.Add(header.Margin(0,3,0,10));
            if(!Masked){
                if(WordFields() is {} word){
                    BitsView=new Sketch{Height=83,Draw=ink=>BitsDiagram(ink,word),InvalidateOnMove=true};
                    Reading.Children.Add(Box(BitsView,"#0B131D",Line,8).Margin(0,0,0,10));
                }
                Trace=new Sketch{InvalidateOnMove=true,Height=TableHeight(),Draw=Diagram};
                Trace.KeyDown+=(_,e)=>{
                    if(e.Key is Key.Left or Key.Up){Set(Cursor-1);e.Handled=true;}
                    if(e.Key is Key.Right or Key.Down){Set(Cursor+1);e.Handled=true;}
                };
                Reading.Children.Add(Box(Trace,"#0B131D",Line,8));
                var playback=GridOf([0,-1,0],[-1]);progress=Txt("",12.2,Sub,false,true);
                playback.Add(Row(Btn("",()=>Set(0),"previous","第一步",flat:true),Btn("上一步",()=>Set(Cursor-1),"back").Margin(4)));
                playback.Add(progress,1);progress.HorizontalAlignment=HorizontalAlignment.Center;
                playback.Add(Row(Btn("下一步",()=>Set(Cursor+1),"right"),Btn("",()=>Set(Steps-1),"next","最后一步",flat:true).Margin(4)),2);
                Reading.Children.Add(playback.Margin(0,8,0,9));
                stepNote=Para("",12.9,Ice);
                Reading.Children.Add(stepNote.Margin(3,0,3,9));
                if(Run.Circuit?.Beats is {Length:>0}){
                    var info=Run.Rows.Where(r=>!System.Text.RegularExpressions.Regex.IsMatch(r.Part,@"^C\d+(?:\s|$)")).ToArray();
                    foreach(var line in info.Take(5))Reading.Children.Add(Para($"{line.Part}    {line.How}     {line.Result}",12.5,Sub).Margin(0,0,0,4));
                }
            }
            var challenge=new StackPanel();
            challenge.Children.Add(Txt(Masked?"先独立判断":"检验一下",13.5,Gold,true));
            challenge.Children.Add(Para(Run.Prompt,14.2,Bright).Margin(0,5,0,8));
            Answer=new TextBox{Text=lastAnswer??"",FontFamily=Fixed,FontSize=14,Height=36,VerticalContentAlignment=VerticalAlignment.Center,
                ToolTip="整数，可填十进制、0x 十六进制或 0b 二进制。"};
            AutomationProperties.SetName(Answer,"我的答案");
            var bottom=GridOf([-1,0,0,0],[-1]);
            bottom.Add(Answer);bottom.Add(Txt(Run.Unit,13,Sub).Margin(8,0,8),1);
            bottom.Add(Btn("核对",()=>Judge(false),"check","核对当前输入",true),2);
            bottom.Add(Btn("查看推导",()=>Judge(true),"book").Margin(6),3);
            Answer.TextChanged+=(_,_)=>{if(Verdict!=null)Verdict.Text="";};
            Answer.KeyDown+=(_,e)=>{if(e.Key==Key.Return){e.Handled=true;Judge(false);}};
            challenge.Children.Add(bottom);Verdict=Para("",13.2,Mint);
            challenge.Children.Add(Verdict.Margin(0,6,0,0));
            Reading.Children.Add(Box(challenge,"#13202E",Line,8,new(16,13,16,9)).Margin(0,Masked?8:3));
            if(!Masked)PresentCheck();
            var refs=new WrapPanel();
            foreach(var r in t.Refs){
                var b=Btn(PageLabel(r,true),()=>Filter(r.Code,r.Start),"book","只看这一页关联的知识点",flat:true);
                refs.Children.Add(b);
            }
            Reading.Children.Add(refs.Margin(0,11));
            Reading.Children.Add(Para($"原件    {d.File}    ·    SHA-256 {d.Sha256[..12]}…",12,Dim));
            if(t.Jump=="none")Reading.Children.Add(Para("这项内容只在课程模型中演算。",12,Dim));
            var detail=Txt($"实验 {Index+1:D3}  /  {book.Topics.Length}     ·     {t.Id}",12.2,Dim,false,true);
            detail.ToolTip=t.Source;route.Add(detail);
            route.Add(Btn("原课件",OpenPage,"folder","核对文件指纹并打开本地原件",flat:true).Margin(0,0,8),1);
            send=null;
            if(t.Jump!="none"||Run.Circuit!=null){
                send=Btn(RouteCaption(),OpenHardware,"layers","在独立窗口中打开，保留本题与原程序的进度。",true);
                route.Add(send,2);
            }
            Set(Cursor);
            if(pendingDraft!=null)foreach(var (k,box) in fields)if(k<pendingDraft.Length&&pendingDraft[k]!=null)box.Text=pendingDraft[k]!;
            if(feedback!=""){Verdict.Text=feedback;Verdict.Foreground=B(good?Mint:Gold);}
        }
        void PresentCheck(){
            Reading.Children.Add(Para("验证方法    "+Topic.Verify,13.2,Sub).Margin(0,13));
        }
        internal void Mask(bool hide){
            if(Masked==hide||!EnsureCurrent())return;
            lastAnswer=Answer?.Text;Masked=hide;feedback="";Render();
            if(hide){Answer?.Focus();Answer?.SelectAll();}
        }
        internal void Judge(bool reveal){
            if(Verdict==null||Answer==null)return;
            if(dirty){sourceStatus.Text="输入尚未生效。请先计算，再回答更新后的问题。";sourceStatus.BringIntoView();return;}
            string message;string color;
            if(reveal){
                message=$"结果    {Run.Answer} {Run.Unit}\n{Run.Explanation}\n{Topic.Verify}";color=Gold;
            }else if(!LabRun.Number(Answer.Text,out long guess)){
                message="请输入整数。十六进制以 0x 开头，二进制以 0b 开头。";color=Gold;
            }else if(guess==Run.Answer){
                message="正确。"+Run.Explanation;color=Mint;
            }else{message="再核对一步。"+Topic.Verify;color=Gold;}
            feedback=message;good=color==Mint;
            Verdict.Text=message;Verdict.Foreground=B(color);
            if(!reveal&&LabRun.Number(Answer.Text,out long submitted))Remember("自测 · "+string.Join(" ",Run.Values),Answer.Text,Run.Answer+" "+Run.Unit,submitted==Run.Answer);
            Verdict.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>Verdict?.BringIntoView());
        }
        internal void Set(int i){
            Cursor=Math.Clamp(i,0,Steps-1);
            if(progress!=null)progress.Text=(Run.Circuit?.Beats is {Length:>0}?"C":"步骤 ")+(Cursor+1)+"  /  "+Steps;
            if(stepNote!=null){
                if(Run.Circuit?.Beats is {Length:>0} beats){
                    var b=beats[Cursor];
                    var state=Run.Circuit.Machine==Mode.Cache?"表中为沿后各路，电路打开在本次访问前。":
                        "电路打开在该拍上升沿前。";
                    stepNote.Text=$"C{b.Cycle}    "+(b.Detail.Length>0?b.Detail.Replace("\n","       "):"本拍无程序内指令")+"     ·     "+state;
                }else{
                    var row=Run.Rows[Cursor];
                    stepNote.Text=$"{row.Part}    {row.How}    →    {row.Result}";
                }
            }
            Trace?.InvalidateVisual();
        }
        Grid Field(int id){
            var k=Run.Knobs[id];var block=GridOf([-1],[0,36]);
            block.Add(Txt(k.Name,12.5,Sub,true).Margin(0,0,0,5));
            var inputs=GridOf([0,-1,0],[-1]);
            Button Nudge(int dx){
                var b=Btn("",()=>MoveInput(id,dx),dx>0?"plus":"minus",k.Name+(dx>0?" · 增大":" · 减小"),flat:true);
                b.Padding=new(5,6,5,6);return b;
            }
            inputs.Add(Nudge(-1));inputs.Add(Nudge(1),2);
            if(k.Choices==null){
                var entry=new TextBox{Text=k.Display,VerticalContentAlignment=VerticalAlignment.Center,FontFamily=Fixed,
                    HorizontalContentAlignment=HorizontalAlignment.Center,FontSize=13.5,ToolTip=k.Range,Padding=new(3,3,3,3)};
                AutomationProperties.SetName(entry,k.Name);fields[id]=entry;
                entry.KeyDown+=(_,e)=>{
                    if(e.Key==Key.Enter){e.Handled=true;Commit();}
                    if(e.Key is Key.Up or Key.Down){e.Handled=true;MoveInput(id,e.Key==Key.Up?1:-1);}
                };
                entry.TextChanged+=(_,_)=>{
                    dirty=fields.Any(kv=>!LabRun.Number(kv.Value.Text,out var x)||x!=Run.Knobs[kv.Key].Value);
                    sourceStatus.Text=dirty?"参数已更改。按 Enter 或点击计算后更新结果。":"";
                    if(Trace!=null)Trace.Opacity=dirty?.48:1;
                    if(BitsView!=null)BitsView.Opacity=dirty?.48:1;
                    if(Verdict!=null)Verdict.Text="";
                };
                inputs.Add(entry,1);
            }else{
                var txt=Txt(k.Display,13.2,Mint,true);txt.TextAlignment=TextAlignment.Center;
                var pick=Fill(txt,k.Name+" · "+k.Display,()=>MoveInput(id,1));
                pick.Padding=new(2,3,2,3);pick.ToolTip=k.Range;
                inputs.Add(pick,1);
            }
            block.Add(Box(inputs,"#0C151F",Line2,6),0,1);
            return block;
        }
        long[]? ReadInputs(){
            long[] x=Run.Values;
            foreach(var (j,box) in fields){
                var k=Run.Knobs[j];
                if(!LabRun.Number(box.Text,out long n)||n<k.Min||n>k.Max){
                    sourceStatus.Text=$"「{k.Name}」请输入 {k.Min} 至 {k.Max} 之间的整数。";
                    box.Focus();box.SelectAll();return null;
                }
                x[j]=n;
            }
            return x;
        }
        bool EnsureCurrent()=>!dirty||ReadInputs() is {} v&&Load(v);
        internal void Commit(){if(ReadInputs() is {} v)Load(v);}
        internal void MoveInput(int id,int amount){
            if(ReadInputs() is not {} values)return;
            var k=Run.Knobs[id];long value=values[id]+amount;
            if(k.Choices!=null)value=value<k.Min?k.Max:value>k.Max?k.Min:value;
            values[id]=Math.Clamp(value,k.Min,k.Max);Load(values);
        }
    }
}

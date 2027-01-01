using ChipLab.Course;
using System.Windows.Automation;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    sealed partial class CourseDesk
    {
        internal readonly StudyCatalog catalog;
        internal readonly Notebook journal;
        internal LessonPage panel;
        readonly Stack<LessonSpot> breadcrumbs=new();
        readonly WrapPanel pages=new();
        string hardwareContext="",sourceDeck="",feedback="";
        bool good,restoring;
        int sourcePage,buildStep;
        string?[]? pendingDraft;
        static readonly string[] levels=["未学习","已了解","能分析","能应用","已掌握","能设计"];
        internal bool Loading=>restoring;
        internal string Edition=>Topic.Id==GuidedLab.Rank?journal.LruCase:journal.PipeCase;
        internal Prediction Active=>journal.Session(Edition);
        internal int Gap=>journal.PipeCase[1]-'0';
        internal bool Bypass=>journal.PipeCase[2]=='f';
        internal int Touch=>journal.LruCase[1]-'0';
        internal GuidedLab.PipeTrace Piped=>GuidedLab.Pipeline(catalog[GuidedLab.Load].Topic,Gap,Bypass);
        internal GuidedLab.CacheTrace CacheLesson=>GuidedLab.Lru(catalog[GuidedLab.Rank].Topic,Touch);
        bool HasHost=>host.HasLayers&&host.quadOpen&&host.quad!=null;

        internal void BeginAt(string? requested,bool fromHardware){
            if(requested==null&&journal.Last is {} last&&catalog.Items.ContainsKey(last.Id)&&Restore(last))return;
            var key=requested!=null&&catalog.Items.ContainsKey(requested)?requested:host.courseLast;
            Go(catalog[key].Topic,true,guided:GuidedLab.Supports(key));
            if(fromHardware){
                hardwareContext=HostLabel();
                if(HasHost)hardwareContext+="   ·   "+host.InspectorPath(host.quad!);
                Render();
            }
        }
        LessonSpot Snapshot(){
            string?[]? drafts=null;
            if(dirty){
                drafts=new string?[Run.Knobs.Length];
                foreach(var pair in fields)drafts[pair.Key]=pair.Value.Text;
            }
            return new(Topic.Id,panel,Find.Text,deck,page,Cursor,Run.Values,Masked,
                Answer?.Text??lastAnswer??"",readingScroll.VerticalOffset,navScroll.VerticalOffset,hardwareContext,
                GuidedLab.Supports(Topic.Id)?Edition:"",buildStep,sourceDeck,sourcePage,feedback,good,drafts??pendingDraft);
        }
        bool Restore(LessonSpot s){
            if(!catalog.Items.TryGetValue(s.Id,out var entry)||s.Values==null||!Enum.IsDefined(s.View))return false;
            if(s.View==LessonPage.Guide&&!GuidedLab.Supports(s.Id))return false;
            if(s.Deck!=""&&!book.Decks.Any(d=>d.Code==s.Deck&&s.Page>=0&&s.Page<=d.Pages))return false;
            if(s.View==LessonPage.Slides&&!book.Decks.Any(d=>d.Code==s.SourceDeck&&s.SourcePage>=1&&s.SourcePage<=d.Pages))return false;
            try{
                restoring=true;Warning="";var run=LabModel.Run(entry.Topic,s.Values);
                setting=true;deck=s.Deck;page=s.Page;Find.Text=s.Query;PageNumber.Text=s.Page==0?"":s.Page.ToString();
                setting=false;openPicker=false;
                Topic=entry.Topic;Run=run;host.courseLast=s.Id;host.courseInputs[s.Id]=run.Values;
                Masked=s.Masked;lastAnswer=s.Draft;Cursor=Math.Clamp(s.Cursor,0,Math.Max(0,Steps-1));
                hardwareContext=s.Context;panel=s.View;buildStep=Math.Clamp(s.Step,0,Build.Length-1);
                if(Notebook.IsPipe(s.Edition))journal.PipeCase=s.Edition;
                if(Notebook.IsRank(s.Edition))journal.LruCase=s.Edition;
                sourceDeck=s.SourceDeck;sourcePage=s.SourcePage;feedback=s.Feedback;good=s.Good;pendingDraft=s.Drafts;
                UpdateNavigation();Render();RestoreOffset(s.Top,s.Left);
                return true;
            }catch(Exception ex)when(ex is ArgumentException or InvalidDataException or InvalidOperationException or IndexOutOfRangeException){
                if(App.Testing)throw;host.Notify("上次记录与当前实验不匹配，已回到实验入口。");return false;
            }finally{setting=false;restoring=false;}
        }
        void RestoreOffset(double y,double? nav=null){
            void Apply(){readingScroll.ScrollToVerticalOffset(y);if(nav.HasValue)navScroll.ScrollToVerticalOffset(nav.Value);}
            Apply();var topic=Topic;var mode=panel;
            Pane.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{if(Topic==topic&&panel==mode)Apply();});
        }
        void SaveSpot(LessonSpot spot){
            var record=journal.For(spot.Id);record.Inputs=spot.Values;
            if(spot.View is LessonPage.Guide or LessonPage.Lab or LessonPage.Slides)record.Place=spot;
        }
        internal void Leave(){
            if(restoring||Topic==null||Run==null)return;
            var spot=Snapshot();SaveSpot(spot);journal.Last=spot;journal.Save();
            if(journal.Error!="")host.Notify(journal.Error);
        }
        void Remember(string version,string prediction,string outcome,bool correct){
            journal.For(Topic.Id).Attempts.Add(new(DateTimeOffset.Now,version,prediction,outcome,correct));
            Leave();
        }
        void Push(){
            var old=Snapshot();SaveSpot(old);breadcrumbs.Push(old);
        }
        internal void Back(){
            if(!breadcrumbs.TryPop(out var saved))return;
            SaveSpot(Snapshot());if(!Restore(saved))Go(catalog[saved.Id].Topic,true);
        }
        internal void Visit(string key,bool guided=true,bool keepFilter=false,string context=""){
            Push();Go(catalog[key].Topic,!keepFilter,guided:guided&&GuidedLab.Supports(key));
            if(context!=""){hardwareContext=context;Render();}
        }
        internal void Read(LessonPage target,bool keep=false){
            if(target==panel)return;
            if(target==LessonPage.Guide&&!GuidedLab.Supports(Topic.Id)){Visit(GuidedLab.Load);return;}
            if(!keep)Push();
            if(panel==LessonPage.Lab){
                lastAnswer=Answer?.Text;pendingDraft=Snapshot().Drafts;
            }
            panel=target;openPicker=false;UpdateNavigation();
            if(target==LessonPage.Slides){
                var r=Primary(Topic);sourceDeck=r.Code;sourcePage=page>0&&r.Code==deck?page:r.Start;
                if(Find.Text.Contains('/')&&int.TryParse(Find.Text.Split('/').Last(),out int p)&&Topic.Has(r.Code,p))sourcePage=p;
            }
            Render();readingScroll.ScrollToTop();
        }
        internal void NavigatePage(string code,int number){
            Push();sourceDeck=code;sourcePage=number;panel=LessonPage.Slides;Render();readingScroll.ScrollToTop();
        }
        void Repaint(bool start=false){
            double y=start?0:readingScroll.VerticalOffset;
            Render();RestoreOffset(y);
        }
        void StudyTabs(){
            pages.Children.Clear();
            void Tab(string title,LessonPage mode,string tip){
                bool selected=mode==panel;
                var b=Btn(title,()=>Read(mode),tip:tip,flat:true);b.Padding=new(9,5,9,5);
                b.Content=Txt(title,13,selected?Paint.Nav:Sub,selected);
                b.BorderThickness=new(0,0,0,2);b.BorderBrush=selected?B(Paint.Nav):Brushes.Transparent;
                pages.Children.Add(b.Margin(0,1,2));
            }
            var back=Btn("",Back,"back","返回刚才的页码、参数和观察位置",flat:true);
            back.IsEnabled=breadcrumbs.Count>0;pages.Children.Add(back.Margin(0,0,8));
            Tab("课件",LessonPage.Slides,"逐页对照本地课件、出处与本讲重点");
            Tab("从硬件看",LessonPage.Hardware,"按选中的信号、器件或部件查找相关知识");
            Tab("从问题学",LessonPage.Questions,"选择一个可以用实验回答的问题");
            if(GuidedLab.Supports(Topic.Id))Tab("预测实验",LessonPage.Guide,"先预测，再按拍核对");
            Tab("推演与自测",LessonPage.Lab,"保留课程原有参数、验证与电路跳转");
            Tab("知识关系",LessonPage.Relations,"直接先修、可比知识和下一步");
            Tab("从零搭 CPU",LessonPage.Build,"十个可复验关卡与搭建边界");
            Tab("学习记录",LessonPage.Journal,"掌握程度由自己设置，做题不自动升级");
        }
        void Title(string text,string subtitle=""){
            var stack=new StackPanel();
            var heading=Para(text,20.3,Bright);heading.FontWeight=FontWeights.SemiBold;stack.Children.Add(heading);
            if(subtitle!="")stack.Children.Add(Para(subtitle,12.7,Sub).Margin(0,3));
            tools.Add(stack);
        }
        void H(string title,string detail=""){
            Reading.Children.Add(Txt(title,15,Bright,true).Margin(0,15,0,6));
            if(detail!="")Text(detail);
        }
        void Text(string text,string color=Sub,double size=13.4){
            Reading.Children.Add(Para(text,size,color).Margin(0,1,0,6));
        }
        void ShowReading(){
            try{
                switch(panel){
                    case LessonPage.Guide:GuidedLesson();break;
                    case LessonPage.Questions:Questions();break;
                    case LessonPage.Hardware:Hardware();break;
                    case LessonPage.Relations:Relations();break;
                    case LessonPage.Build:BuildCourse();break;
                    case LessonPage.Journal:Records();break;
                    case LessonPage.Slides:Slides();break;
                }
                if(journal.Error!="")Text(journal.Error,Red);
            }catch(Exception ex)when(ex is InvalidDataException or ArgumentException or IOException or InvalidOperationException or UnauthorizedAccessException){
                if(App.Testing)throw;
                tools.Children.Clear();Reading.Children.Clear();route.Children.Clear();
                Title("本次实验暂时无法核对");
                Text(ex.Message,Red);
                Text("先核对课程原件与实验前提。可以进入知识关系，复习地址、转发或组相联映射。");
                route.Add(Btn("返回推演",()=>Read(LessonPage.Lab)));
            }
        }
        void Foot(string note,Button? last=null,Button? extra=null){
            var label=Txt(note,12.3,Dim);label.ToolTip=note;route.Add(label);
            if(extra!=null)route.Add(extra.Margin(0,0,7),1);
            if(last!=null)route.Add(last,2);
        }
        void Bookmark(){
            var rec=journal.For(Topic.Id);
            rec.Revisit=!rec.Revisit;Leave();Repaint();
        }
        void PickLevel(int level){
            journal.For(Topic.Id).Level=level;Leave();Repaint();
        }
        internal void ChooseLevel(int index)=>PickLevel(index);
        internal void ToggleRedo()=>Bookmark();
    }
}

using ChipLab.Course;
using System.Windows.Automation;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    static readonly Lazy<Workbook> lessons=new(()=>Workbook.Load(Path.Combine(App.Evidence,"course.json")));
    CourseDesk? courseDesk;
    string courseLast="loaduse";
    readonly Dictionary<string,long[]> courseInputs=[];
    Notebook? notebook;
    void CourseDialog(string? start=null,bool fromHardware=false){
        Stop();if(overlay!=null)CloseSheet();
        var b=lessons.Value;
        if(start!=null&&b.Topics.Any(t=>t.Id==start))courseLast=start;
        main.IsEnabled=false;
        overlay=new Grid{Background=B("#E3050C14")};content.Children.Add(overlay);
        courseDesk=new(this,b);
        overlay.Children.Add(courseDesk.Pane);
        courseDesk.BeginAt(start,fromHardware);
        if(!App.Testing)Fade(courseDesk.Pane,110);
    }

    sealed partial class CourseDesk
    {
        readonly Shell host;
        readonly Workbook book;
        internal readonly Border Pane;
        internal readonly TextBox Find=new(){FontSize=13.5,Height=36,VerticalContentAlignment=VerticalAlignment.Center},
            PageNumber=new(){Width=67,VerticalContentAlignment=VerticalAlignment.Center,FontFamily=Fixed,ToolTip="指定讲义后，输入页码，回车定位。清空则查看整讲。"};
        internal readonly StackPanel Nav=new(),Reading=new();
        readonly ScrollViewer navScroll=Scroll(),readingScroll=Scroll();
        readonly TextBlock crumb=Txt("",12.4,Sub),count=Txt("",12,Dim),sourceStatus=Para("",12,Gold);
        readonly Grid route=GridOf([-1,0,0],[-1]),tools=GridOf([-1,0],[-1]),indexHeader=GridOf([-1,0],[-1]);
        readonly Grid deckControl=new(),searchBox=new();
        internal CourseTopic Topic=null!;
        internal LabRun Run=null!;
        internal TextBox? Answer;
        internal TextBlock? Verdict;
        internal int Cursor;
        internal bool Masked;
        string deck="";int page;
        bool setting,lockAction;
        bool openPicker;
        int Index=>Array.IndexOf(book.Topics,Topic);
        List<CourseTopic> shown=[];
        readonly Dictionary<int,TextBox> fields=[];
        string? lastAnswer;
        readonly Dictionary<string,Button> buttons=[];
        static ScrollViewer Scroll()=>new(){HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        static Button Fill(UIElement body,string caption,Action click,bool active=false){
            var btn=new Button{Content=body,Background=B(active?"#143932":"#00101922"),BorderBrush=Brushes.Transparent,Padding=new(10,7,10,7),
                HorizontalContentAlignment=HorizontalAlignment.Stretch,HorizontalAlignment=HorizontalAlignment.Stretch};
            AutomationProperties.SetName(btn,caption);
            btn.Click+=(_,_)=>click();return btn;
        }
        internal CourseDesk(Shell owner,Workbook b){
            host=owner;book=b;catalog=new(b);journal=owner.notebook??=Notebook.Read();
            var root=GridOf([-1],[59,-1]);
            var title=GridOf([0,-1,0,0],[-1]);title.Add(Row(Icon("book",20,Paint.Nav),Txt("课程实验",17,Bright,true).Margin(10)));
            title.Add(crumb.Margin(14),1);
            title.Add(Txt($"{b.Decks.Length} 份课件     /     {b.Pages} 页     /     {b.Topics.Length} 个实验",12.5,Sub).Margin(0,0,14),2);
            title.Add(Btn("",host.CloseSheet,"close","关闭课程实验 · Esc",flat:true),3);
            root.Add(Hair(title.Margin(22,0,15),new(0,0,0,1),Paint.Pane));
            var split=GridOf([289,-1],[-1]);
            var left=GridOf([-1],[0,0,0,-1]);var search=GridOf([-1,0],[-1]);
            Find.ToolTip="搜索标题、术语、编号或页码，如 1101、冒险、05-2/56";
            var hint=Txt("问题、术语、编号或 05-2/56",12.7,Dim);hint.IsHitTestVisible=false;
            searchBox.Children.Add(Find);searchBox.Children.Add(hint.Margin(11));
            search.Add(searchBox);
            search.Add(Btn("",()=>{Find.Clear();PageNumber.Clear();Filter("",0);},"reset","清除筛选",flat:true).Margin(5),1);
            left.Add(search.Margin(14,17,10,12));
            var picker=GridOf([-1,0],[-1]);
            var pageArea=new Grid();var pageHint=Txt("页码",12,Dim);
            pageHint.IsHitTestVisible=false;pageHint.HorizontalAlignment=HorizontalAlignment.Center;
            pageArea.Children.Add(PageNumber);pageArea.Children.Add(pageHint);
            AutomationProperties.SetName(PageNumber,"课件页码");
            AutomationProperties.SetName(Find,"搜索知识点");
            PageNumber.TextChanged+=(_,_)=>pageHint.Visibility=string.IsNullOrWhiteSpace(PageNumber.Text)?Visibility.Visible:Visibility.Collapsed;
            picker.Add(deckControl);picker.Add(pageArea.Margin(7),1);left.Add(picker.Margin(14,0,14,10),0,1);
            indexHeader.Add(count);indexHeader.Add(Txt("页码",11.6,Dim),1);
            left.Add(indexHeader.Margin(19,0,24,7),0,2);
            navScroll.Content=Nav;left.Add(navScroll,0,3);
            split.Add(Hair(left,new(0,0,1,0),"#0E1822"));
            var right=GridOf([-1],[0,0,-1,0]);
            right.Add(Hair(pages.Margin(13,5,12,5),new(0,0,0,1),Chrome));
            right.Add(tools.Margin(25,13,20,0),0,1);
            readingScroll.Content=Reading;Reading.Margin=new(26,11,24,17);
            right.Add(readingScroll,0,2);right.Add(Hair(route.Margin(22,8,18,8),new(0,1,0,0),Paint.Pane),0,3);
            split.Add(right,1);root.Add(split,0,1);
            Pane=Box(root,"#101B27",Line2,10);
            Pane.MaxWidth=1380;Pane.MaxHeight=907;Pane.Margin=new(21,17,21,19);
            void Fit(object? s,SizeChangedEventArgs? e){split.ColumnDefinitions[0].Width=new(Pane.ActualWidth>=1130?289:250);}
            Pane.SizeChanged+=Fit;
            Find.TextChanged+=(_,_)=>{
                hint.Visibility=Find.Text==""?Visibility.Visible:Visibility.Collapsed;
                if(!setting){
                    openPicker=false;
                    if(catalog.Question(Find.Text)!=null||Find.Text.Contains('/')){deck="";page=0;PageNumber.Clear();}
                    UpdateNavigation(auto:true);
                }
            };
            Find.KeyDown+=(_,e)=>{
                if(e.Key!=Key.Enter)return;
                var fields=Find.Text.Trim().Split('/');
                if(fields.Length==2&&book.Decks.FirstOrDefault(d=>d.Code.Equals(fields[0],StringComparison.OrdinalIgnoreCase)) is {} doc
                    &&int.TryParse(fields[1],out int p)&&p>=1&&p<=doc.Pages){
                    e.Handled=true;Filter(doc.Code,p);return;
                }
                if(shown.Count>0){e.Handled=true;Go(shown[0],guided:GuidedLab.Supports(shown[0].Id));}
            };
            PageNumber.KeyDown+=(_,e)=>{
                if(e.Key!=Key.Enter)return;
                e.Handled=true;
                if(deck==""){Picker();return;}
                int max=book.Decks.Single(d=>d.Code==deck).Pages;
                if(PageNumber.Text.Trim()==""){Filter(deck,0);return;}
                if(int.TryParse(PageNumber.Text,out int n)&&n>0&&n<=max)Filter(deck,n);
                else{count.Text=$"请输入 1 至 {max} 的页码";PageNumber.SelectAll();}
            };
        }
        static string PageLabel(CourseRef r,bool showCode=false)=>(showCode?r.Code+"  ":"")+
            (r.End==r.Start?r.Start.ToString():$"{r.Start}–{r.End}");
        CourseRef Primary(CourseTopic topic)=>
            topic.Refs.FirstOrDefault(r=>r.Code==deck&&(page==0||r.Contains(deck,page)))??
            topic.Refs.FirstOrDefault(r=>r.Code!="00")??topic.Refs[0];
        void Header(){
            deckControl.Children.Clear();
            var label=deck==""?"选择讲义":book.Decks.First(d=>d.Code==deck).Title;
            var grid=GridOf([-1,0],[0]);
            grid.Add(Txt(label,12.7,deck==""?Sub:Mint,true));
            grid.Add(Icon(openPicker?"up":"down",14,Sub),1);
            var button=Fill(grid,"选择讲义",()=>{if(openPicker){openPicker=false;UpdateNavigation();}else Picker();});
            button.BorderBrush=B(Line2);button.Background=B(Lift);
            deckControl.Children.Add(button);
            PageNumber.IsEnabled=deck!="";
            PageNumber.ToolTip=deck==""?"先选择一份讲义":"输入页码后按 Enter。空白表示整讲。";
        }
        void Picker(){
            openPicker=true;Header();
            Nav.Children.Clear();count.Text="讲义目录";buttons.Clear();
            Nav.Children.Add(Fill(Txt("全部知识点",13.5,Bright,true),"全部知识点",()=>Filter("",0),deck=="").Margin(8,2,8));
            foreach(var d in book.Decks){
                var g=GridOf([47,-1,39],[-1]);g.Add(Txt(d.Code,12,Mint,true,true));
                g.Add(Txt(d.Title,13,Bright),1);var n=Txt(d.Pages.ToString(),12,Sub,false,true);
                n.HorizontalAlignment=HorizontalAlignment.Right;g.Add(n,2);
                var button=Fill(g,"讲义 "+d.Code,()=>Filter(d.Code,0),d.Code==deck);button.ToolTip=d.File;Nav.Children.Add(button.Margin(8,2,8));
            }
            navScroll.ScrollToTop();
        }
        internal void Filter(string code,int number){
            deck=code;page=number;openPicker=false;
            setting=true;Find.Clear();PageNumber.Text=page==0?"":page.ToString();setting=false;
            UpdateNavigation(auto:true,filterChanged:true);navScroll.ScrollToTop();
        }
        void UpdateNavigation(bool auto=false,bool filterChanged=false){
            Header();Nav.Children.Clear();buttons.Clear();
            string query=Find.Text.Trim();shown=catalog.Search(book,deck,page,query).ToList();
            count.Text=(deck==""?"全部":deck)+(page>0?$" · 第 {page} 页":"")+"    /    "+shown.Count+" 项";
            if(shown.Count==0){
                string reason=book.OtherPage(deck,page)??"没有匹配项。可以清除筛选，或试试搜 LRU、补码、转发。";
                Nav.Children.Add(Para(reason,13,Sub).Margin(19,18,17,10));
                if(page>0)Nav.Children.Add(Btn("查看本讲全部",()=>Filter(deck,0),"back").Margin(14));
                return;
            }
            bool intent=catalog.Question(query)!=null||query.Contains('/')||page>0||query=="loaduse"||query=="rank";
            if(auto&&(filterChanged||!shown.Contains(Topic)||intent)){
                var next=intent?shown[0]:shown.Contains(Topic)?Topic:shown[0];
                Go(next,autoScroll:false,guided:GuidedLab.Supports(next.Id)&&intent);return;
            }
            string chapter="";
            foreach(var t in shown){
                var p=Primary(t);var key=p.Code;
                if(key!=chapter&&deck==""){
                    var d=book.Decks.Single(a=>a.Code==key);
                    Nav.Children.Add(Txt($"{d.Code}    {d.Title}",11.8,Ice,true).Margin(18,11,8,6));chapter=key;
                }
                bool active=t==Topic;
                var row=GridOf([-1,0],[-1]);
                string name=active&&panel==LessonPage.Guide&&!Active.Judged?
                    t.Id=="loaduse"?"装载后立即使用":"四路 LRU 访问序列":t.Title;
                var text=Txt(name,13.2,active?Bright:Sub,active);
                row.Add(text.Margin(1,0,6));
                row.Add(Txt(PageLabel(p),11.3,active?Mint:Dim,false,true),1);
                var choose=Fill(row,t.Title,()=>Visit(t.Id,GuidedLab.Supports(t.Id),keepFilter:true),active);choose.ToolTip=name+"    ·    "+t.Source;
                if(active)choose.BorderBrush=B(Paint.NavLine);
                buttons[t.Id]=choose;Nav.Children.Add(choose.Margin(8,1,8,0));
            }
            if(auto)navScroll.ScrollToTop();
        }
        internal void Go(CourseTopic t,bool clear=false,bool autoScroll=true,bool guided=false){
            Warning="";
            panel=guided&&GuidedLab.Supports(t.Id)?LessonPage.Guide:LessonPage.Lab;
            hardwareContext="";sourceDeck="";sourcePage=0;feedback="";pendingDraft=null;
            Topic=t;host.courseLast=t.Id;openPicker=false;
            if(clear){deck="";page=0;setting=true;Find.Clear();PageNumber.Clear();setting=false;}
            UpdateNavigation();
            if(!host.courseInputs.TryGetValue(t.Id,out long[]? args)&&journal.Records.TryGetValue(t.Id,out var saved)&&saved.Inputs.Length>0)args=saved.Inputs;
            if(!Load(args,true)&&args!=null)Load(null,true);
            if(autoScroll&&buttons.TryGetValue(t.Id,out var active))active.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>active.BringIntoView());
        }
        void Next(int step){
            int index=shown.IndexOf(Topic);
            if(shown.Count>0&&index>=0)Visit(shown[(index+step+shown.Count)%shown.Count].Id,true,true);
        }
        internal bool Load(long[]? values,bool initial=false){
            try{
                var v=LabModel.Run(Topic,values);
                host.courseInputs[Topic.Id]=v.Values;
                Run=v;
                Cursor=v.Circuit?.Beats is {Length:>0} line?Math.Max(0,Array.FindIndex(line,e=>e.Stalled||e.Flushed)):0;
                lastAnswer=null;sourceStatus.Text="";feedback="";pendingDraft=null;
                Render();
                if(initial)readingScroll.ScrollToTop();
                return true;
            }catch(Exception ex){
                if(ex is ArgumentException&&Run!=null&&!initial){sourceStatus.Text=ex.Message;return false;}
                Reading.Children.Clear();route.Children.Clear();tools.Children.Clear();
                Reading.Children.Add(Para("实验未能核对，已停止显示结果。"+ex.Message,14,Red));
                if(App.Testing)throw;
                return false;
            }
        }
        internal void OpenPage(){
            var r=Primary(Topic);var d=book.Decks.Single(q=>q.Code==(panel==LessonPage.Slides&&sourceDeck!=""?sourceDeck:r.Code));
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"大二上","计组","课件");
            try{
                if(!File.Exists(Path.Combine(folder,d.File))){
                    var picker=new Microsoft.Win32.OpenFileDialog{Title="定位课件 · "+d.File,Filter="本讲文件|"+d.File,FileName=d.File};
                    if(picker.ShowDialog(host)!=true)return;
                    folder=Path.GetDirectoryName(picker.FileName)!;
                }
                string path=Workbook.MatchDeck(d,folder);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true});
            }catch(Exception ex){sourceStatus.Text="未能打开对应原件。"+ex.Message;host.Notify(sourceStatus.Text);}
        }
    }
}

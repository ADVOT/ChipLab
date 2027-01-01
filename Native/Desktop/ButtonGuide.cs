using System.Windows.Automation;
using System.Windows.Threading;

namespace ChipLab.Desktop;
public sealed partial class Shell
{
    // Build the list from visible controls and the same clipped hit regions
    // as the diagram. No coordinates are retained across a resize.
    sealed record ButtonStop(string Group,PointerNote Note);
    sealed class ButtonWalk
    {
        public readonly GuideSpot Spot=new();
        public ButtonStop[] Steps=[];
        public int Index;
        public PointerNote? Reading;
        public Action<int> Step=null!;
        public Action<int> Group=null!;
        public Action<Point> Inspect=null!;
    }
    ButtonWalk? buttonWalk;
    static readonly string[] buttonOrder=[
        "transport-play","transport-next","transport-clock","transport-edge","transport-commit","transport-unit",
        "transport-unit-list","transport-speed","transport-back","transport-undo","transport-reset","transport-time",
        "stage0","stage1","stage2","stage3","stage4","stage5","timeline","track","walk","step-path",
        "nav-Board","nav-Cpu","nav-Cache","nav-Ram","nav-Time","nav-Back",
        "lab-machine","lab-profile","lab-sidebar","lab-demos","lab-course","lab-proof","lab-theme","lab-settings","onboarding",
        "source-list","source-edit","source-tab-0","source-tab-1","source-tab-2","regs-up","regs-dn",
        "open-Cpu","open-Cache","open-Ram","tools-chart","tools-out","tools-in","tools-fit","hardware"
    ];
    static string ButtonSection(string id)=>id switch{
        "transport-next" or "transport-clock" or "transport-edge" or "transport-commit" or "transport-play" or "transport-unit"=>"播放与步长",
        _ when id.StartsWith("transport-")=>"速度与回退",
        _ when id.StartsWith("history-")=>"写回历史",
        _ when id.StartsWith("coach-")||id=="sum-return"=>"练习操作",
        "walk" or "track" or "timeline" or "step-path"=>"观察点",
        _ when id.StartsWith("stage")=>"观察点",
        _ when id.StartsWith("nav-")=>"切换视图",
        _ when id.StartsWith("source-")||id.StartsWith("regs-")=>"程序与读数",
        _ when id.StartsWith("lab-")||id=="onboarding"=>"实验工具",
        _ when id.StartsWith("space-mode-")||id.StartsWith("space-dock-")=>"四层布局",
        _ when id.StartsWith("space-film-")||id.StartsWith("space-volume-")||id.StartsWith("storage-")=>"器件与工艺",
        _ when id.StartsWith("map-")=>"逻辑电路",
        _ when id.StartsWith("quad-")||id.StartsWith("space-")||id.StartsWith("play-")=>"联动与调试",
        _=>"当前视图"
    };
    static IEnumerable<T> LiveWidgets<T>(DependencyObject root)where T:FrameworkElement{
        if(root is T t)yield return t;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var sub in LiveWidgets<T>(VisualTreeHelper.GetChild(root,i)))yield return sub;
    }

    IEnumerable<FrameworkElement> GuideSurfaces(){
        if(overlay!=null){yield return overlay;yield break;}
        if(training is {} t)yield return t.Bar;
        if(practiceSum||recall!=null)foreach(var row in content.Children.OfType<Border>())yield return row;
        if(recall!=null)yield return sceneFrame;
        else yield return main;
    }
    ButtonStop[] VisibleButtons(){
        List<ButtonStop> result=[];
        var added=new HashSet<string>();
        void Include(PointerNote note){
            if(note.Focus.IsEmpty||note.Focus.Width<4||note.Focus.Height<4)return;
            string key=note.Key==""?note.Title:note.Key;
            if(!added.Add(key))return;
            result.Add(new(ButtonSection(key),note));
        }
        foreach(var surface in GuideSurfaces())
        foreach(var b in LiveWidgets<Button>(surface)){
            if(!b.IsVisible||!b.IsEnabled)continue;
            var target=OnScreen(b,new Rect(b.RenderSize));
            if(target.IsEmpty||target.Width<b.ActualWidth-1||target.Height<b.ActualHeight-1)continue;
            var pt=content.TranslatePoint(ChartCenter(target),surface);
            if(surface.InputHitTest(pt) is not Visual child||child!=b&&!child.IsDescendantOf(b))continue;
            Include(ButtonMeaning(b));
        }
        foreach(var surface in GuideSurfaces())
        foreach(var canvas in LiveWidgets<Sketch>(surface)){
            if(!canvas.IsVisible||canvas.ActualHeight<8||canvas.ActualWidth<8)continue;
            foreach(var z in canvas.Zones){
                // Cells and wires are inspectable on demand. They must not turn
                // the button walk into thousands of stops on a large drawing.
                if(z.Caption==""&&!z.Key.StartsWith("storage-page-")&&!buttonOrder.Contains(z.Key)&&
                    z.Key is not ("play-recent" or "play-receipts" or "board-practice" or "board-variants" or "space-unfold"))continue;
                if(!new Rect(canvas.RenderSize).Contains(z.Area))continue;
                var pos=ChartCenter(z.Area);
                if(canvas.Hit(pos)!=z||surface.InputHitTest(canvas.TranslatePoint(pos,surface))!=canvas)continue;
                Include(SketchMeaning(canvas,z));
            }
        }
        int Rank(string k){
            int order=Array.IndexOf(buttonOrder,k);
            return order<0?int.MaxValue:order;
        }
        return result.OrderBy(p=>Rank(p.Note.Key))
            .GroupBy(p=>p.Group).SelectMany(group=>group.OrderBy(p=>Rank(p.Note.Key))
                .ThenBy(p=>Math.Round(p.Note.Focus.Top/12)).ThenBy(p=>p.Note.Focus.Left)).ToArray();
    }

    void StartButtonGuide(){
        if(pointerSheet!=null||released||welcome!=null||FrameHost.Current!=this)return;
        if(boardLoading||pendingEntry!=null||training?.Busy==true)return;
        PausePracticeShow();Stop();
        if(overlay!=null&&AutomationProperties.GetAutomationId(overlay)=="tutorial-hub")CloseSheet();
        var walk=buttonWalk=new();
        var layer=pointerSheet=new Canvas{Background=Brushes.Transparent,ClipToBounds=true,Focusable=true,Cursor=Cursors.Help};
        AutomationProperties.SetAutomationId(layer,"button-walk");
        if(training is {} t)FrameTutorTarget(t);
        Grid.SetRowSpan(layer,2);content.Children.Add(layer);
        var picture=new Canvas{IsHitTestVisible=false,ClipToBounds=true};
        layer.Children.Add(picture);
        var controls=GridOf([-1,5,-1,5,-1,5,-1],[33]);
        void Add(int index,string id,string text,string tip,Action action){
            var b=GuideButton("buttons-"+id,Btn(text,action,tip:tip,accent:index==2));
            b.Padding=new(2,4,2,4);b.Cursor=Cursors.Hand;
            controls.Add(b,index*2);
        }
        void Show(PointerNote note,bool step){
            if(buttonWalk!=walk||walk.Steps.Length==0)return;
            var item=walk.Steps[walk.Index];
            string group=step?item.Group+"   "+(walk.Steps.Take(walk.Index).Count(t=>t.Group==item.Group)+1)
                +" / "+walk.Steps.Count(t=>t.Group==item.Group):"按钮说明";
            walk.Reading=note;
            walk.Spot.Explain(picture,note,walk.Index+1,group+"    ·    点按钮只看说明");
            if(!walk.Spot.Visible&&picture.ActualHeight>0){
                if(!step){Show(item.Note,true);return;}
                StopPointerHelp();
            }
        }
        walk.Step=delta=>{
            int n=walk.Steps.Length;if(n==0)return;
            walk.Index=(walk.Index+delta+n)%n;
            Show(walk.Steps[walk.Index].Note,true);
        };
        walk.Group=delta=>{
            var names=walk.Steps.Select(t=>t.Group).Distinct().ToArray();
            if(names.Length==0)return;
            int next=(Array.IndexOf(names,walk.Steps[walk.Index].Group)+delta+names.Length)%names.Length;
            walk.Index=Array.FindIndex(walk.Steps,s=>s.Group==names[next]);walk.Step(0);
        };
        walk.Inspect=pt=>{
            var note=InspectPointer(pt);
            if(note.Focus.IsEmpty)return;
            int found=Array.FindIndex(walk.Steps,t=>t.Note.Key==note.Key&&t.Note.Focus.Contains(pt));
            if(found>=0){walk.Index=found;walk.Step(0);}
            else Show(note,false);
        };
        Add(0,"group","换组","跳到下一组按钮 · Tab，Shift+Tab 返回上一组",()=>walk.Group(1));
        Add(1,"previous","上一个","上一项 · ←",()=>walk.Step(-1));
        Add(2,"next","下一个","下一项 · → 或空格",()=>walk.Step(1));
        Add(3,"close","结束","回到刚才的界面 · Esc",StopPointerHelp);
        walk.Spot.Install(picture,layer,controls);
        void Refresh(){
            if(buttonWalk!=walk||!layer.IsVisible)return;
            picture.Width=layer.ActualWidth;picture.Height=layer.ActualHeight;
            picture.Measure(layer.RenderSize);picture.Arrange(new Rect(layer.RenderSize));
            var key=walk.Reading?.Key;
            walk.Steps=VisibleButtons();
            if(walk.Steps.Length==0){StopPointerHelp();Notify("当前没有可定位的按钮，可以按 F1 使用操作速查。");return;}
            walk.Index=Math.Max(0,Array.FindIndex(walk.Steps,t=>t.Note.Key==key));
            walk.Step(0);
        }
        bool pending=false;
        void Queue(){
            if(pending)return;
            pending=true;
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,()=>{pending=false;Refresh();});
        }
        layer.SizeChanged+=(_,_)=>Queue();
        layer.MouseDown+=(_,e)=>{
            if(e.OriginalSource!=layer)return;
            e.Handled=true;layer.Focus();
        };
        layer.MouseUp+=(_,e)=>{
            if(e.OriginalSource!=layer)return;
            e.Handled=true;
            if(e.ChangedButton==MouseButton.Left)walk.Inspect(e.GetPosition(content));
            if(e.ChangedButton==MouseButton.Right)StopPointerHelp();
        };
        layer.MouseWheel+=(_,e)=>e.Handled=true;
        layer.Focus();Queue();
    }
    void ButtonGuideKey(Key key){
        if(buttonWalk is not {} walk)return;
        switch(key){
            case Key.Left:case Key.Up:walk.Step(-1);break;
            case Key.Right:case Key.Down:case Key.Space:case Key.Enter:walk.Step(1);break;
            case Key.Tab:walk.Group(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?-1:1);break;
            case Key.OemQuestion:StopPointerHelp();break;
        }
    }
}

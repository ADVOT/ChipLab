using System.Windows.Automation;
using System.Windows.Media.Animation;
using ShapePath=System.Windows.Shapes.Path;
using DockCanvas=System.Windows.Controls.Canvas;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // The overlay is purely visual. Native buttons and diagram hit tests keep
    // receiving their original routed events, including double clicks.
    sealed class GuideSpot
    {
        readonly ShapePath veil=new();
        readonly Border focus=TutorOutline();
        readonly Border halo=new(){CornerRadius=new(9),BorderThickness=new(5),BorderBrush=B(Alpha(Mint,.21))};
        readonly ShapePath arrow=new(){Fill=B(Mint),Stroke=B(Mint),StrokeLineJoin=PenLineJoin.Round,StrokeThickness=1};
        readonly TextBlock cue=Txt("",12.1,Mint,true);
        readonly TextBlock action=Para("",16,Bright);
        readonly TextBlock detail=Para("",13.2,Sub);
        readonly Border card;
        Canvas? layer;
        Grid? commands;
        bool hadCommands;
        TutorTask? last;
        bool previousLight,previousNudge,previousAuto;
        Size viewport;
        public Rect Target {get;private set;}=Rect.Empty;
        public Rect Placement {get;private set;}=Rect.Empty;
        public bool Visible=>layer?.Visibility==Visibility.Visible&&!Target.IsEmpty&&!Placement.IsEmpty;
        public string Tip=>detail.Text;
        public bool HasRoom=>Visible&&Math.Abs(card.ActualHeight-Placement.Height)<1.2&&
            (commands?.IsVisible!=true||detail.TranslatePoint(new(0,detail.ActualHeight),card).Y+8<Placement.Height-47);
        public GuideSpot(){
            var body=new StackPanel();
            body.Children.Add(cue.Margin(0,0,0,7));
            action.FontWeight=FontWeights.SemiBold;
            action.LineHeight=24;detail.LineHeight=21;
            body.Children.Add(action.Margin(0,0,0,3));body.Children.Add(detail);
            card=Box(body,Pane,NavLine,9,new(16,13,16,14));card.CornerRadius=new(8);
            AutomationProperties.SetAutomationId(card,"guide-explanation");
            AutomationProperties.SetLiveSetting(card,System.Windows.Automation.AutomationLiveSetting.Polite);
            AutomationProperties.SetAutomationId(focus,"guide-target");
        }
        public void Install(Canvas canvas,Canvas input,Grid actions){
            layer=canvas;commands=actions;input.Children.Add(actions);
            canvas.Children.Add(veil);canvas.Children.Add(halo);canvas.Children.Add(focus);
            canvas.Children.Add(arrow);canvas.Children.Add(card);
            Hide();
        }
        public void Hide(){
            if(layer!=null)layer.Visibility=Visibility.Hidden;
            if(commands!=null)commands.Visibility=Visibility.Collapsed;
            Target=Placement=Rect.Empty;last=null;
        }
        static Rect Inset(Rect box,double dx,double dy){
            box.Inflate(dx,dy);return box;
        }
        static void Position(FrameworkElement element,Rect r){
            DockCanvas.SetLeft(element,r.X);DockCanvas.SetTop(element,r.Y);
            element.Width=r.Width;element.Height=r.Height;
        }
        // Each candidate is outside the cutout. Prefer short leaders, preserve
        // room for the explanation, and avoid obscuring the component itself.
        static (Rect box,int side) Pick(Rect r,Size view,Size size){
            const double pad=10,gap=21;
            double w=size.Width,h=size.Height;
            double x=r.X+r.Width*.5,y=r.Y+r.Height*.5;
            double cx=Math.Clamp(x-w*.5,pad,Math.Max(pad,view.Width-w-pad));
            double cy=Math.Clamp(y-h*.5,pad,Math.Max(pad,view.Height-h-pad));
            var choices=new[]{
                new Rect(r.Right+gap,cy,w,h),new Rect(r.Left-gap-w,cy,w,h),
                new Rect(cx,r.Top-gap-h,w,h),new Rect(cx,r.Bottom+gap,w,h)
            };
            double best=double.PositiveInfinity;int pick=-1;
            for(int i=0;i<choices.Length;i++){
                var a=choices[i];
                if(a.Left<pad||a.Top<pad||a.Right>view.Width-pad||a.Bottom>view.Height-pad)continue;
                double off=i<2?Math.Abs(y-(a.Y+h*.5)):Math.Abs(x-(a.X+w*.5));
                // Bottom controls read upward, tall targets read to the side.
                double score=off*.17+(i<2?0:8);
                if(r.Bottom>view.Height-94&&i==2)score-=55;
                if(r.Top<72&&i==3)score-=55;
                if(r.Width>view.Width*.24&&i<2)score+=36;
                if(i==0&&x<view.Width*.45||i==1&&x>view.Width*.55)score-=4;
                if(score<best){best=score;pick=i;}
            }
            return pick<0?(Rect.Empty,-1):(choices[pick],pick);
        }
        public void Place(Canvas canvas,Rect raw,int n,TutorTask item,bool nudge,bool auto,bool choose)=>
            Draw(canvas,raw,n,item,nudge,auto,choose,null,"");
        public void Explain(Canvas canvas,PointerNote note,int index,string label)=>
            Draw(canvas,note.Focus,index,null,false,false,true,note,label);
        void Draw(Canvas canvas,Rect raw,int n,TutorTask? item,bool nudge,bool auto,bool choose,PointerNote? note,string label){
            var view=canvas.RenderSize;
            raw.Intersect(new Rect(view));
            if(view.Width<340||view.Height<175||raw.IsEmpty||raw.Width<1||raw.Height<1){Hide();return;}
            if(note==null&&Visible&&last==item&&Target==raw&&viewport==view&&previousLight==LightMode&&
               nudge==previousNudge&&previousAuto==auto&&hadCommands==choose)return;
            hadCommands=choose;
            card.Padding=new(16,13,16,choose?59:14);
            bool animate=last!=item||nudge&&!previousNudge;
            previousLight=LightMode;previousNudge=nudge;previousAuto=auto;last=item;viewport=view;
            Target=raw;
            var ring=Inset(raw,3.5,3.5);
            var window=new Rect(view);
            veil.Fill=new SolidColorBrush(Color.FromArgb(LightMode?(byte)101:(byte)116,2,8,14));
            var cutout=new GeometryGroup{FillRule=FillRule.EvenOdd};
            cutout.Children.Add(new RectangleGeometry(window));
            cutout.Children.Add(new RectangleGeometry(ring,5,5));
            cutout.Freeze();veil.Data=cutout;
            var accent=nudge?Gold:Mint;
            focus.BorderBrush=arrow.Fill=arrow.Stroke=cue.Foreground=B(accent);
            card.BorderBrush=B(nudge?Gold:NavLine);
            Position(halo,Inset(ring,4,4));Position(focus,ring);focus.Visibility=Visibility.Visible;
            cue.Text=note!=null?label:nudge?(item!.Target.StartsWith("drill-")&&item.Action.Contains("双击")?
                "请双击亮框里的元件":"点亮框内的目标，或选自由操作"):auto?"自动演示":"";
            cue.Visibility=cue.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
            action.Text=note?.Title??item!.Action;detail.Text=note?.Detail??item!.Hint;
            AutomationProperties.SetName(card,$"{(note==null?$"第 {n} 步":label)}。{action.Text}。{detail.Text}");
            // Text changes queue a WPF measure pass. The next callout must use
            // its own wrapped height immediately, before the next layout tick.
            card.Child.InvalidateMeasure();card.InvalidateMeasure();
            var box=Rect.Empty;int side=-1;
            foreach(double width in note!=null?new[]{356d,321d,300d}:new[]{view.Width>=1230?342d:314d,279d,242d}){
                card.Width=width;
                card.Measure(new Size(width,double.PositiveInfinity));
                (box,side)=Pick(ring,view,card.DesiredSize);
                if(side>=0)break;
            }
            if(side<0){Hide();return;}
            Placement=box;
            if(commands!=null){
                commands.Visibility=choose?Visibility.Visible:Visibility.Collapsed;
                if(choose)Position(commands,new Rect(box.Left+17,box.Bottom-47,box.Width-34,33));
            }
            DockCanvas.SetLeft(card,box.X);DockCanvas.SetTop(card,box.Y);
            double tx=ring.X+ring.Width*.5,ty=ring.Y+ring.Height*.5;
            bool lateral=side<2;
            double ax=Math.Clamp(tx,box.Left+14,box.Right-14);
            double ay=Math.Clamp(ty,box.Top+14,box.Bottom-14);
            Point origin=side switch{0=>new(box.Left,ay),1=>new(box.Right,ay),2=>new(ax,box.Bottom),_=>new(ax,box.Top)};
            Point tip=side switch{0=>new(ring.Right+4,ty),1=>new(ring.Left-4,ty),2=>new(tx,ring.Top-4),_=>new(tx,ring.Bottom+4)};
            var delta=lateral?new Vector(0,7):new Vector(7,0);
            var pointer=new StreamGeometry();
            using(var dc=pointer.Open()){
                dc.BeginFigure(origin-delta,true,true);
                dc.LineTo(tip,true,false);dc.LineTo(origin+delta,true,false);
            }
            pointer.Freeze();arrow.Data=pointer;
            canvas.Visibility=Visibility.Visible;
            if(animate&&!App.Testing&&SystemParameters.ClientAreaAnimation){
                halo.BeginAnimation(OpacityProperty,new DoubleAnimation(.18,1,TimeSpan.FromMilliseconds(340)){AutoReverse=true,FillBehavior=FillBehavior.Stop});
                card.BeginAnimation(OpacityProperty,new DoubleAnimation(.6,1,TimeSpan.FromMilliseconds(135)));
            }
        }
    }

    void ToggleExploration(){
        if(training is not {Busy:false,Disposed:false} t)return;
        if(t.Explore){_=PreparePractice(t.Lesson,t.Step);return;}
        PausePracticeShow();Stop();t.Explore=true;
        RenderPractice();scene.Focus();
    }
    void NudgePractice(Training t){
        t.NudgeUntil=Environment.TickCount64+1700;
        FrameTutorTarget(t);
    }

    bool PracticeKey(Training t,KeyEventArgs e){
        if(e.Key is Key.System or Key.Tab or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LeftCtrl or Key.RightCtrl or Key.LWin or Key.RWin)return true;
        if(e.Key==Key.F1||Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key is Key.B or Key.T)
            return true;
        if(e.Key is Key.Enter or Key.Space&&e.OriginalSource is Button button){
            if(button.IsDescendantOf(t.Bar)||button.IsDescendantOf(t.Choices)||coachTargets.GetValueOrDefault("help")==button)return true;
            if(t.Matched)return false;
            var target=TutorBounds(TaskHere.Target);
            var b=OnScreen(button,new Rect(button.RenderSize));
            return !b.IsEmpty&&target.Contains(new Point(b.X+b.Width*.5,b.Y+b.Height*.5));
        }
        if(t.Matched)return e.Key==Key.Enter;
        if((Keyboard.Modifiers&ModifierKeys.Alt)!=0)return true;
        return AllowedPracticeKey(TaskHere.Target,e.Key,Keyboard.Modifiers);
    }
    bool AllowedPracticeKey(string target,Key key,ModifierKeys mods){
        if(mods==ModifierKeys.Control)return target switch{
            "clock"=>key==Key.Right,"undo"=>key==Key.Left,"reset"=>key==Key.R,
            "space-mode-0"=>key==Key.D1,"space-mode-2"=>key==Key.D3,"space-mode-3"=>key==Key.D4,
            "quad-3-link"=>key==Key.L&&quad?.Diagram==false,
            "space-volume-process" or "space-film-close"=>key==Key.I,
            _=>false
        };
        if(mods!=ModifierKeys.None)return false;
        return target switch{
            "next"=>key==Key.Right,
            "clock"=>key==Key.F10,"edge" or "storage-edge"=>key==Key.F9,
            "commit"=>key==Key.F12,"play"=>key is Key.F5 or Key.Space,
            "space-mode-3" or "space-full-11"=>key==Key.F11,
            "quad-4-depth"=>key==Key.U,"track"=>key==Key.T,
            "space-volume-layers" or "space-film-102"=>key==Key.L,"space-volume-measure"=>key==Key.M,
            _=>key==Key.Right&&target=="stage"+(C.Scope+1)&&playUnit==0
        };
    }
    bool PracticePointAllowed(Training t,Point p){
        if(t.Explore)return true;
        if(coachTargets.TryGetValue("help",out var entry)&&OnScreen(entry,new Rect(entry.RenderSize)).Contains(p))return true;
        return !t.Matched&&TutorBounds(TaskHere.Target).Contains(p);
    }
    void GuardPracticeClick(object sender,MouseButtonEventArgs e){
        if(training is not {Busy:false,Disposed:false} t||overlay!=null)return;
        PausePracticeShow();
        if(t.Explore)return;
        if(pendingEntry!=null&&e.OriginalSource is DependencyObject src&&entryBadge?.IsAncestorOf(src)==true)return;
        if(e.ChangedButton==MouseButton.Left&&PracticePointAllowed(t,e.GetPosition(content)))return;
        e.Handled=true;
        if(!t.Matched)NudgePractice(t);
    }
}

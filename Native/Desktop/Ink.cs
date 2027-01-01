global using System.IO;
global using System.Windows;
global using System.Windows.Media;
global using System.Windows.Media.Imaging;
global using System.Windows.Input;
global using System.Windows.Controls;
global using System.Windows.Threading;
global using ChipLab.Engine;
global using static ChipLab.Desktop.Paint;
global using Path=System.IO.Path;
using System.Globalization;
using System.Windows.Automation;
using System.Windows.Media.Animation;

namespace ChipLab.Desktop;
public static partial class Paint
{
    public const string Bg="#0B1119", Pane="#111923", Lift="#172330", Line="#273646", Line2="#35485B";
    public const string Bright="#EBF3FC", Sub="#A9BACC", Dim="#8196AD", Ice="#82BDF4", Gold="#F5BF73", Mint="#68E4C6", Red="#F59083", Lilac="#B6A3F1", Teal="#133933", Coal="#08231E";
    public static readonly string[] StageColors=[Ice,Lilac,Mint,Gold,"#A5DC92"];
    public static readonly FontFamily Body=new("Microsoft YaHei UI"), Fixed=new("Cascadia Mono, Microsoft YaHei UI"), Brand=new("Segoe UI Variable Display, Segoe UI");
    static readonly Dictionary<string,SolidColorBrush> colors=[];
    static readonly Dictionary<(string,double),Pen> pens=[];
    static readonly Dictionary<(int,bool),Typeface> fonts=[];
    public static SolidColorBrush B(string hex)=>Tinted(hex);
    public static string Alpha(string hex,double fraction)=>"#"+Math.Clamp((int)(255*fraction),0,255).ToString("X2")+hex[^6..];
    public static Pen Stroke(string hex,double width=1){
        var key=(material>0?"M"+hex:hex,width);
        if(!pens.TryGetValue(key,out var p)){
            p=new(B(hex).CloneCurrentValue(),width){LineJoin=PenLineJoin.Round};p.Freeze();
            if(pens.Count<3800)pens[key]=p;
        }
        return p;
    }
    public static LinearGradientBrush Gradient(string a,string b,double angle=90){
        var g=new LinearGradientBrush(B(a).Color,B(b).Color,angle);g.Freeze();return g;
    }
    public static Typeface Face(int font,bool bold){
        if(!fonts.TryGetValue((font,bold),out var f)){
            f=new Typeface(font==1?Fixed:font==2?Brand:Body,FontStyles.Normal,bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal);
            fonts[(font,bold)]=f;
        }
        return f;
    }
    public static FrameworkElement Icon(string name,double size=17,string color=Sub){
        string s=name switch{
          "tutor"=>"M1 8L12 3L23 8L12 13Z M5 10V16Q12 22 19 16V10 M22 9V16",
          "board"=>"M2 3H22V21H2Z M6 7H13V14H6Z M17 7H19 M17 10H19 M17 13H19 M6 17H11 M13 17H17",
          "CPU"=>"M5 5H19V19H5Z M9 9H15V15H9Z M8 2V5 M12 2V5 M16 2V5 M8 19V22 M12 19V22 M16 19V22 M2 8H5 M2 12H5 M2 16H5 M19 8H22 M19 12H22 M19 16H22",
          "Cache"=>"M3 6H21V18H3Z M7 10H10V14H7Z M14 10H17V14H14Z M6 3V6 M10 3V6 M14 3V6 M18 3V6 M6 18V21 M10 18V21 M14 18V21 M18 18V21",
          "RAM"=>"M2 6H22V17H2Z M5 9V13 M9 9V13 M13 9V13 M17 9V13 M4 17V20 M8 17V20 M12 17V20 M16 17V20 M20 17V20",
          "back"=>"M20 12H4 M11 5L4 12L11 19",
          "layers"=>"M2 7L12 2L22 7L12 12Z M2 12L12 17L22 12 M2 17L12 22L22 17",
          "search"=>"M16 16L22 22 M18 10A8 8 0 1 0 2 10A8 8 0 1 0 18 10",
          "code"=>"M7 6L1 12L7 18 M17 6L23 12L17 18 M14 3L10 21",
          "edit"=>"M3 16L16 3L21 8L8 21H3Z M13 6L18 11 M13 21H21",
          "reset"=>"M3 4V10H9 M4 10A8.5 8.5 0 1 1 4 16",
          "previous"=>"M5 5V19 M19 5L8 12L19 19Z",
          "next"=>"M19 5V19 M5 5L16 12L5 19Z",
          "nextClock"=>"M2 18H7V5H16V18H22 M2 12L6 8L10 12",
          "play"=>"M6 4L20 12L6 20Z",
          "pause"=>"M7 5V19 M17 5V19",
          "up"=>"M5 15L12 8L19 15",
          "down"=>"M5 9L12 16L19 9",
          "right"=>"M9 5L16 12L9 19",
          "check"=>"M4 12L9 17L20 6",
          "audit"=>"M12 2L21 6V12Q20 19 12 22Q4 19 3 12V6Z M8 12L11 15L16 9",
          "plus"=>"M4 12H20 M12 4V20","minus"=>"M4 12H20","close"=>"M5 5L19 19 M19 5L5 19",
          "settings"=>"M3 6H14 M18 6H21 M3 12H6 M10 12H21 M3 18H12 M16 18H21 M14 4H18V8H14Z M6 10H10V14H6Z M12 16H16V20H12Z",
          "rotate"=>"M20 10 A8 8 0 1 0 20 14 M20 4 V10 H14",
          "fit"=>"M3 9V3H9 M15 3H21V9 M21 15V21H15 M9 21H3V15",
          "time"=>"M12 3A9 9 0 1 1 11.9 3 M12 7V13L16 15",
          "book"=>"M2 5Q8 3 12 6Q16 3 22 5V20Q16 18 12 21Q8 18 2 20Z M12 6V21",
          "probe"=>"M4 9L9 4L20 15L15 20Z M2 2L6 6 M17 17L22 22 M7 12L12 7",
          "expand"=>"M14 4H20V10 M20 4L13 11 M10 20H4V14 M4 20L11 13",
          "folder"=>"M2 5H10L13 8H22V20H2Z M2 11H22",
          "save"=>"M12 3V16 M7 11L12 16L17 11 M3 16V21H21V16",
          "help"=>"M12 3A9 9 0 1 1 11.9 3 M9 9Q9 6 12 6Q16 6 15 10L12 13V14 M12 17V18",
          _=>"M4 12H20"
        };
        var path=new System.Windows.Shapes.Path{Data=Geometry.Parse(s),Stroke=B(color),StrokeThickness=name=="pause"?3:1.8,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Fill=name=="play"?B(color):null};
        var shell=new Grid{Width=24,Height=24};shell.Children.Add(path);
        return new Viewbox{Child=shell,Width=size,Height=size,Stretch=Stretch.Uniform};
    }
    public static TextBlock Txt(string value,double size=13,string color=Bright,bool bold=false,bool mono=false){
        return new TextBlock{Text=value,Foreground=B(color),FontFamily=mono?Fixed:Body,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    }
    public static TextBlock Para(string value,double size=13,string color=Sub){
        var t=Txt(value,size,color);t.LineHeight=Math.Round(size*1.72);t.TextWrapping=TextWrapping.Wrap;t.TextTrimming=TextTrimming.None;return t;
    }
    public static Button Btn(string text,Action action,string icon="",string tip="",bool accent=false,bool flat=false){
        var p=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var c=accent?ActionText:flat?Sub:Bright;
        if(icon.Length>0){var ico=Icon(icon,text.Length>0?16:17,c);if(text.Length>0)ico.Margin=new(0,0,7,0);p.Children.Add(ico);}
        if(text.Length>0)p.Children.Add(Txt(text,13,c,accent));
        var b=new Button{Content=p,HorizontalContentAlignment=HorizontalAlignment.Center,Padding=text.Length>0?new(11,7,11,7):new(8,7,8,7)};
        if(flat){b.Background=Brushes.Transparent;b.BorderBrush=Brushes.Transparent;}
        if(accent){b.Background=B(ActionFill);b.BorderBrush=B(ActionFill);}
        AutomationProperties.SetName(b,text.Length>0?text:tip.Length>0?tip:icon);
        if(tip.Length>0){b.ToolTip=tip;ToolTipService.SetInitialShowDelay(b,500);}
        b.Click+=(_,_)=>action();
        return b;
    }
    public static Border Box(UIElement content,string bg=Pane,string stroke=Line,int corner=7,Thickness pad=default){
        return new Border{Child=content,Background=B(bg),BorderBrush=B(stroke),BorderThickness=new(1),CornerRadius=new(Math.Min(4,corner)),Padding=pad};
    }
    public static Grid GridOf(double[] columns,double[] rows){
        var g=new Grid();
        static GridLength Len(double n)=>n==0?GridLength.Auto:n<0?new(-n,GridUnitType.Star):new(n);
        foreach(double w in columns)g.ColumnDefinitions.Add(new(){Width=Len(w)});
        foreach(double h in rows)g.RowDefinitions.Add(new(){Height=Len(h)});
        return g;
    }
    public static T Add<T>(this Grid g,T element,int col=0,int row=0,int colSpan=1,int rowSpan=1) where T:UIElement{
        Grid.SetColumn(element,col);Grid.SetRow(element,row);Grid.SetColumnSpan(element,colSpan);Grid.SetRowSpan(element,rowSpan);g.Children.Add(element);return element;
    }
    public static T Margin<T>(this T e,double l,double top=0,double right=0,double bottom=0) where T:FrameworkElement{e.Margin=new(l,top,right,bottom);return e;}
    public static Border Rule()=>new(){Height=1,Background=B(Line)};
    public static void Fade(UIElement e,double ms=180){
        if(SystemParameters.ClientAreaAnimation)e.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.15,1,TimeSpan.FromMilliseconds(ms)){EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}});
    }
}

public sealed class Ink
{
    // Opt-in observer for offscreen WPF regression captures only.
    internal static Action<Ink,string>? DrawnText;
    public readonly DrawingContext D;
    public readonly double W,H,Dpi;
    public readonly Sketch? Surface;
    public Point Pointer=>Surface?.Pointer??new(-100,-100);
    public Ink(DrawingContext d,double w,double h,double dpi=1,Sketch? surface=null){D=d;W=w;H=h;Dpi=dpi;Surface=surface;}
    public void Rect(double x,double y,double w,double h,string fill,double r=0,string? stroke=null,double sw=1){
        if(w<0||h<0)return;
        D.DrawRoundedRectangle(fill==""?null:B(fill),stroke==null?null:Stroke(stroke,sw),new(x,y,w,h),r>4&&r<10?3:r,r>4&&r<10?3:r);
    }
    public void Circle(double x,double y,double r,string fill,string? edge=null,double sw=1)=>D.DrawEllipse(fill==""?null:B(fill),edge==null?null:Stroke(edge,sw),new(x,y),r,r);
    public void L(double a,double b,double c,double e,string ink,double weight=1)=>D.DrawLine(Stroke(ink,weight),new(a,b),new(c,e));
    public void L(Point a,Point b,string color,double weight=1)=>D.DrawLine(Stroke(color,weight),a,b);
    public void Poly(Point[] pt,string fill,string? edge=null,double sw=1,bool closed=true){
        if(pt.Length<2)return;
        var shape=new StreamGeometry();
        using(var ctx=shape.Open()){
            ctx.BeginFigure(pt[0],fill!="",closed);for(int j=1;j<pt.Length;j++)ctx.LineTo(pt[j],true,false);
        }
        shape.Freeze();D.DrawGeometry(fill==""?null:B(fill),edge==null?null:Stroke(edge,sw),shape);
    }
    public double T(string value,double x,double y,double size=13,string color=Bright,bool bold=false,int font=0,double width=0,double center=0){
        if(string.IsNullOrEmpty(value)||size<=0)return 0;
        var t=new FormattedText(value,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,Face(font,bold),size,B(color),Dpi);
        if(width>0){t.MaxTextWidth=width;t.MaxLineCount=1;t.Trimming=TextTrimming.CharacterEllipsis;}
        if(center!=0)x-=center*t.Width;
        D.DrawText(t,new(x,y));DrawnText?.Invoke(this,value);return t.Width;
    }
    public void Target(Rect bounds,string key,Action onClick,string help="",Action? twice=null,string caption="")=>
        Surface?.Zones.Add(new(bounds,key,onClick,help,twice){Caption=caption});
    public bool Over(Rect rect)=>rect.Contains(Pointer);
    public void Clip(Rect area)=>D.PushClip(new RectangleGeometry(area));
    public void Transform(Matrix m)=>D.PushTransform(new MatrixTransform(m));
    public void Pop()=>D.Pop();
}
public sealed record Zone(Rect Area,string Key,Action Action,string Tip,Action? DoubleClick=null,Func<Point,bool>? Precise=null){
    // Dynamic buttons supply the same title they paint, including narrow layouts.
    public string Caption{get;init;}="";
}
public class Sketch:FrameworkElement
{
    public List<Zone> Zones{get;}=[];
    public Point Pointer{get;private set;}=new(-100,-100);
    public Action<Ink>? Draw;
    public Action<Point,Vector>? Pan;
    public Action<Point,double>? Wheel;
    public Action<Point,bool>? Tap;
    public Func<Point,bool,Zone?,bool>? Intercept;
    public bool InvalidateOnMove;
    public string HoverKey{get;private set;}="";
    public Func<Point,string?>? CursorText;
    public string DragKey{get;private set;}="";
    public Point DragOrigin=>down;
    public string KeyboardTarget{get;private set;}="";
    public void FocusTarget(string name){
        var z=Zones.Find(v=>v.Key==name);
        KeyboardTarget=z?.Key??"";
        System.Windows.Automation.AutomationProperties.SetName(this,z==null?"画布":String.IsNullOrWhiteSpace(z.Tip)?z.Key:z.Tip);
        InvalidateVisual();
    }
    void MoveTarget(int by){
        if(Zones.Count==0)return;
        int row=Zones.FindIndex(v=>v.Key==KeyboardTarget);
        FocusTarget(Zones[row<0?0:(row+by+Zones.Count)%Zones.Count].Key);
    }
    Point down,last;bool drag,twice;
    public Sketch(){
        ClipToBounds=true;Focusable=true;
        GotKeyboardFocus+=(_,_)=>{if(Mouse.LeftButton!=MouseButtonState.Pressed&&KeyboardTarget.Length==0&&Keyboard.IsKeyDown(Key.Tab))MoveTarget(1);};
        LostKeyboardFocus+=(_,_)=>FocusTarget("");
        KeyDown+=(_,e)=>{
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)&&key is Key.Right or Key.Left or Key.Up or Key.Down){
                MoveTarget(key is Key.Right or Key.Down?1:-1);e.Handled=true;
            }else if(key==Key.Enter&&KeyboardTarget!=""&&Zones.Find(z=>z.Key==KeyboardTarget) is {} z){
                z.Action();e.Handled=true;
            }
        };
        ToolTipService.SetInitialShowDelay(this,380);ToolTipService.SetShowDuration(this,9000);
        MouseDown+=(_,e)=>{
            if(e.ChangedButton is not(MouseButton.Left or MouseButton.Middle))return;
            Focus();FocusTarget("");down=last=e.GetPosition(this);DragKey=Hit(down)?.Key??"";drag=false;twice=e.ClickCount==2;
            CaptureMouse();e.Handled=true;
        };
        MouseUp+=(_,e)=>{
            if(!IsMouseCaptured)return;
            ReleaseMouseCapture();
            var q=e.GetPosition(this);e.Handled=true;
            if(drag)return;
            var z=Hit(q);
            if(Intercept?.Invoke(q,twice,z)==true)return;
            if(z!=null){if(twice&&z.DoubleClick!=null)z.DoubleClick();else z.Action();}
            else Tap?.Invoke(q,twice);
        };
        MouseMove+=(_,e)=>{
            Point q=e.GetPosition(this);Pointer=q;
            if(IsMouseCaptured&&Pan!=null&&(q-down).Length>4)drag=true;
            if(drag&&IsMouseCaptured){Cursor=DragKey=="space-grip"?Cursors.SizeWE:Cursors.SizeAll;Pan?.Invoke(q,q-last);last=q;return;}
            var h=Hit(q);
            string next=h?.Key??"";
            string? tip=h?.Tip;
            if(h==null&&CursorText!=null)tip=CursorText(q);
            if(!Equals(ToolTip,tip))ToolTip=string.IsNullOrWhiteSpace(tip)?null:tip;
            Cursor=next=="space-grip"?Cursors.SizeWE:h!=null||!string.IsNullOrWhiteSpace(tip)?Cursors.Hand:Pan!=null?Cursors.Arrow:Cursors.Arrow;
            if(HoverKey!=next||InvalidateOnMove){HoverKey=next;InvalidateVisual();}
        };
        MouseLeave+=(_,_)=>{Pointer=new(-100,-100);HoverKey="";InvalidateVisual();};
        MouseWheel+=(_,e)=>{if(Wheel==null)return;Wheel(e.GetPosition(this),e.Delta/120d);e.Handled=true;};
    }
    internal event Action? FrameSubmitted;
    public Zone? Hit(Point p)=>Zones.LastOrDefault(z=>z.Area.Contains(p)&&(z.Precise?.Invoke(p)??true));
    protected override void OnRender(DrawingContext dc){
        base.OnRender(dc);Zones.Clear();FrameSubmitted?.Invoke();
        using var paint=Paint.Drawing();
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        if(ActualWidth>8&&ActualHeight>8)Draw?.Invoke(new(dc,ActualWidth,ActualHeight,VisualTreeHelper.GetDpi(this).PixelsPerDip,this));
        if(KeyboardTarget!=""&&Zones.Find(z=>z.Key==KeyboardTarget) is {} slot){
            var r=slot.Area;r.Inflate(2,2);
            dc.DrawRectangle(null,Stroke(Bg,4),r);dc.DrawRectangle(null,Stroke(Nav,2.1),r);
        }
    }
}

using System.Windows.Automation;

namespace ChipLab.Desktop;

// A short-lived child of the actual window. No shadow window, simulated
// percentage or extra action is required to reach the first experiment.
sealed class OpeningView : Grid
{
    readonly TextBlock status=Txt("正在准备主板与仿真器",13,Sub);
    public OpeningView(){
        Background=B(Bg);
        var body=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,0,26)};
        Children.Add(body);
        var mark=new Sketch{IsHitTestVisible=false,Focusable=false,Width=212,Height=106};
        mark.Draw=i=>{
            double x=i.W*.5,y=45;
            // Registration marks echo the symbol used in the top bar.
            foreach(int sign in new[]{-1,1}){
                i.L(x+sign*52,y-7,x+sign*78,y-7,Line2);
                i.Circle(x+sign*80,y-7,2,Nav);
                i.L(x+sign*39,y+19,x+sign*56,y+28,Line2);
            }
            Shell.DrawLogo(i,x-36,y-36,72);
        };
        body.Children.Add(mark);
        var title=Txt("ChipLab",37,Bright,true);title.FontFamily=Brand;
        title.HorizontalAlignment=HorizontalAlignment.Center;
        body.Children.Add(title);
        var subtitle=Txt("计算机组成实验室",15,Sub);
        subtitle.HorizontalAlignment=HorizontalAlignment.Center;
        body.Children.Add(subtitle.Margin(0,5,0,0));
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        var dot=new Border{Background=B(Mint),Height=7,Width=7,CornerRadius=new(4),VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(dot.Margin(0,1,9,0));row.Children.Add(status);
        AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        body.Children.Add(row.Margin(0,32,0,0));
    }
    public void Report(bool board,bool machine){
        status.Text=board&&machine?"正在打开实验室":board?"正在连接 CPU 与 Cache":machine?"正在载入主板模型":"正在准备主板与仿真器";
    }
    public void Capture(string folder){
        double dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
        var pixels=new RenderTargetBitmap((int)Math.Ceiling(ActualWidth*dpi),(int)Math.Ceiling(ActualHeight*dpi),
            96*dpi,96*dpi,PixelFormats.Pbgra32);
        pixels.Render(this);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(pixels));
        using var output=File.Create(Path.Combine(folder,"00-launch.png"));encoder.Save(output);
    }
}

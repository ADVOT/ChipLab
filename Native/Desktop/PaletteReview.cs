namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // ScRGB already contains linear-light components. Compare solid inks on
    // opaque surfaces, independent of antialiasing and the physical 3D view.
    static double InkLight(Color c)=>.2126*c.ScR+.7152*c.ScG+.0722*c.ScB;
    static double InkContrast(Color a,Color b){
        double x=InkLight(a),y=InkLight(b);
        return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
    }
    // Exercise existing controls in place. Rebuilding the page would hide stale WPF resources.
    async Task ReviewPalette(Action<bool,string> check,Func<string,Task> save,Func<Task> layout,Action<string> press){
        if(App.TestArgs.Contains("narrow")){FrameHost.Width=1080;FrameHost.Height=710;}
        await layout();
        var switcher=(Button)themeLabel.Parent;
        var side=(Border)sidebarGrid.Parent;
        var tab=(Button)((Grid)tabs.Child).Children[0];
        var step=(Button)speedWrap.Child;
        var header=(Border)((Grid)modes.Parent).Parent;
        var lens=board.View.Camera;
        var state=(C,C.Cycle,C.Scope,C.Retired,F.Revision,area,sourceTab,program,lens.Transform.Value,board.Project(-3.73,board.LidY,0));
        bool first=LightMode;
        string Tone()=>LightMode?"paper":"graphite";
        var stale=new List<string>();
        void Inspect(string name){
            var trail=new List<string>();
            void Sample(string item,Brush? brush,string token){
                using var draw=Drawing();
                var expected=B(token).Color;
                var actual=brush as SolidColorBrush;
                trail.Add($"{item}={actual?.Color}"+(actual?.IsFrozen==true?"*":""));
                if(actual?.Color!=expected)stale.Add($"{name}/{item} {actual?.Color} expected {expected}");
            }
            Sample("header",header.Background,Chrome);
            Sample("sidebar",side.Background,Pane);
            Sample("rule",side.BorderBrush,Line);
            Sample("title",programTitle.Foreground,Bright);
            Sample("clock",clkTxt.Foreground,Bright);
            Sample("state",runTxt.Foreground,Sub);
            Sample("theme",themeLabel.Foreground,Nav);
            Sample("tab",tab.Background,NavFill);
            Sample("speed",step.Background,Pane);
            Sample("speed-label",((StackPanel)step.Content).Children.OfType<TextBlock>().Single().Foreground,Bright);
            Sample("field",Application.Current.Resources["Field"] as Brush,Paint.Canvas);
            File.AppendAllText(Path.Combine(App.Capture!,"interaction.txt"),name+" "+string.Join(" ",trail)+"\n");
            using var ink=Drawing();
            double Minimum(string bg,params string[] fg)=>fg.Min(key=>InkContrast(B(bg).Color,B(key).Color));
            var ui=new[]{Minimum(Pane,Bright,Sub,Dim,MapWrite),Minimum(Chrome,Bright,Sub,Dim,Nav),
                Minimum(NavFill,[Nav,Bright,..StageColors]),Minimum(ActionFill,ActionText)};
            var sheet=new[]{Minimum("#F6FAFF",MapTone(CircuitBook.SignalKind.Data,true),
                MapTone(CircuitBook.SignalKind.Clock,true),MapTone(CircuitBook.SignalKind.Control,true)),
                Minimum("#FFFEF5",MapChosen(true)),Minimum("#FFFFFF","#23282E","#26435B",MapPending(true))};
            check(ui.Min()>=4.5&&sheet.Min()>=4.5,FormattableString.Invariant(
                $"{name} minimum contrast UI={ui.Min():F2} paper labels={sheet.Min():F2}"));
            check(themeLabel.Text==(LightMode?"深色":"浅色")&&state==(C,C.Cycle,C.Scope,C.Retired,F.Revision,area,
                sourceTab,program,lens.Transform.Value,board.Project(-3.73,board.LidY,0)),name+" retains program, clock, stage, view and sidebar");
        }
        await save("01-start-"+Tone());Inspect("start");
        switcher.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await save("02-switch-"+Tone());Inspect("switch");
        check(LightMode!=first&&SavedLight()==LightMode,"header toggles into isolated preference");
        switcher.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await save("03-return-"+Tone());Inspect("return");
        check(LightMode==first&&SavedLight()==first,"header round trip");
        Settings();await layout();press(first?"深色 · 石墨":"浅色 · 图纸");
        await save("04-settings-"+Tone());Inspect("settings");
        check(LightMode!=first&&SavedLight()==LightMode,"settings select target theme");
        CloseSheet();await layout();
        check(stale.Count==0,"controls match current drawing palette"+(stale.Count>0?"\n"+string.Join("\n",stale):""));
    }
}

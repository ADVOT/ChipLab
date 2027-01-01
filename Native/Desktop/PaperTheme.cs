using System.Windows.Interop;
namespace ChipLab.Desktop;

public static partial class Paint
{
    // Semantic UI tokens are deliberately disjoint from electrical colours.
    public const string Nav="#91BDE0",NavFill="#273946",NavLine="#46718C",ActionFill="#395F7A",ActionText="#F1F6FA",
        Canvas="#101A20",Chrome="#121A21",RuleSoft="#263442";
    // HUD elements drawn inside a material pass need the same literal paper colours.
    internal const string PaperPane="#F7F9FA",PaperEdge="#A4B5BD",PaperText="#202D35",
        PaperNav="#1D5273",PaperSelection="#DCEBF3";
    public static bool LightMode {get;private set;}
    [ThreadStatic] static int material;
    [ThreadStatic] static int drawing;
    public readonly struct ColorScope:IDisposable{
        readonly bool raw;
        internal ColorScope(bool original){raw=original;if(raw)material++;else drawing++;}
        public void Dispose(){if(raw)material--;else drawing--;}
    }
    public static ColorScope MaterialView()=>new(true);
    public static ColorScope Drawing()=>new(false);
    static readonly Dictionary<string,SolidColorBrush> originals=new(),drawColors=new();
    public static SolidColorBrush Original(string key){
        if(!originals.TryGetValue(key,out var b)){
            b=new((Color)ColorConverter.ConvertFromString(key));b.Freeze();originals.Add(key,b);
        }
        return b;
    }
    // Legacy canvases still have individual status shades. Classify those at
    // the paint boundary, preserving opacity and the meaning of signal colours.
    static Color Resolve(string key){
        var input=Original(key).Color;string rgb="#"+key[^6..].ToUpperInvariant();
        bool light=LightMode;
        string? value=rgb switch{
            Bg or Canvas or "#09111A" or "#0A141E" or "#0B131D" or "#0D1924" or "#0B1720"=>light?"#FAFAF6":"#191C1E",
            Chrome or "#101823" or "#101821" or "#0F1822" or "#111B26"=>light?"#EEF2F3":"#25292B",
            Pane or "#101B27" or "#0E1822" or "#0F1721" or "#0E1924"=>light?PaperPane:"#202426",
            Lift or "#15202C" or "#162738" or "#131D28" or "#13202E"=>light?"#E4EBEF":"#2C3033",
            Line or "#293D4E"=>light?"#CAD5DA":"#3A4043",
            RuleSoft=>light?"#DCE4E7":"#303538",
            Line2 or "#395469"=>light?PaperEdge:"#515A5F",
            Bright or "#EBF2FA"=>light?PaperText:"#E6E8E9",
            Sub=>light?"#3D505C":"#C1C7CB",
            Dim=>light?"#51636F":"#9DA7AC",
            Nav=>light?PaperNav:"#9FCAE7",
            NavFill or "#1A383A" or "#143932" or "#143331"=>light?PaperSelection:"#304451",
            NavLine or "#295851" or "#305E55"=>light?"#59839A":"#486579",
            ActionFill=>light?"#315B76":"#406986",
            ActionText=>"#FCFDFE",
            Mint or "#62DFAC" or "#67E5C6"=>light?"#016749":"#78CEAB",
            Teal=>light?"#DAEBE4":"#243F36",
            Coal=>light?"#FCFDFB":"#10221F",
            Gold or "#FFDA69"=>light?"#895700":"#FFCF66",
            "#FFAD64"=>light?"#A54508":"#F5A569",
            Ice or "#70B9FF"=>light?"#165F9C":"#88BCED",
            Lilac or "#CB9CFF"=>light?"#73429B":"#C4A5E9",
            "#A5DC92"=>light?"#447018":"#A4C987",
            Red=>light?"#AA3528":"#F09080",
            "#526C7F"=>light?"#77858A":"#6E7D83",
            "#03080E" or "#050C14"=>light?"#293436":"#0C1012",
            // Original schematic artwork is already dark ink on white paper.
            // Keep the tunnel labels, off-sheet locator and inactive nets with it.
            "#F4FBFE" or "#F0F8FA" or "#F6FAFF" or "#FFFEF5" or
            "#F9FBFD" or "#FDFEFF" or "#FCFEFF" or "#FFFFFF"=>light?"#FAFAF6":rgb,
            "#3B556D" or "#23282E" or "#26435B" or "#473308"=>rgb,
            "#946400" or "#135BA3" or "#B45416" or "#087858" or "#7838A9"=>rgb,
            _=>null
        };
        if(value!=null){var c=Original(value).Color;c.A=input.A;return c;}
        double high=Math.Max(input.R,Math.Max(input.G,input.B)),low=Math.Min(input.R,Math.Min(input.G,input.B));
        double l=.24*input.R+.65*input.G+.11*input.B;
        static byte Byte(double x)=>(byte)Math.Clamp((int)Math.Round(x),0,255);
        if(high<99&&l<71){
            double baseTone=light?Math.Clamp(268-l*.86,205,250):Math.Clamp(l*1.06+9,24,88);
            double tune=high-low>31?.48:.16;
            return Color.FromArgb(input.A,Byte(baseTone+(input.R-l)*tune),Byte(baseTone+(input.G-l)*tune+1),
                Byte(baseTone+(input.B-l)*tune+(light?-2:3)));
        }
        if(light&&high>=146&&l>=101){
            double k=Math.Min(1,91/l);
            return Color.FromArgb(input.A,Byte((input.R-low*.48)*k),Byte((input.G-low*.48)*k),Byte((input.B-low*.48)*k));
        }
        return input;
    }
    // WPF can freeze Freezables in Application.Resources. Only publish immutable
    // snapshots there. Controls holding a brush directly need a live instance
    // whose identity survives theme changes, including while its page is hidden.
    static SolidColorBrush Snapshot(string hex){
        if(!drawColors.TryGetValue(hex,out var b)){
            b=new(Resolve(hex));b.Freeze();drawColors.Add(hex,b);
        }
        return b;
    }
    static SolidColorBrush Tinted(string hex){
        if(material>0)return Original(hex);
        if(drawing>0)return Snapshot(hex);
        if(!colors.TryGetValue(hex,out var b))colors.Add(hex,b=new(Resolve(hex)));
        return b;
    }
    static string PreferenceRoot=>App.Testing?App.Capture!:App.SettingsDir;
    static string ThemePath=>Path.Combine(PreferenceRoot,"reading-theme.txt");
    internal static bool SavedLight(){
        try{return File.Exists(ThemePath)&&File.ReadAllText(ThemePath).Trim()=="paper";}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return false;}
    }
    internal static bool SetTheme(bool light,bool remember=true){
        LightMode=light;pens.Clear();drawColors.Clear();
        foreach(var entry in colors)if(!entry.Value.IsFrozen)entry.Value.Color=Resolve(entry.Key);
        var r=Application.Current.Resources;
        foreach(var (key,token) in new[]{("Paper",Bg),("Line",Line),("White",Bright),("Secondary",Sub),
                 ("Mint",Mint),("Control",Pane),("Hover",NavFill),("Field",Canvas),("Ring",Nav),("Frame",Line2),("Tool",Lift)})
            r[key]=Snapshot(token);
        foreach(var w in Application.Current.Windows.OfType<WorkbenchWindow>()){
            if(!w.Mounted)continue;
            w.Current.ApplyChrome();w.Current.EntryThemeChanged();
            void Redraw(DependencyObject root){
                if(root is Sketch view)view.InvalidateVisual();
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)Redraw(VisualTreeHelper.GetChild(root,i));
            }
            Redraw(w);
        }
        if(remember)try{
            Directory.CreateDirectory(PreferenceRoot);File.WriteAllText(ThemePath,light?"paper":"graphite");
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){return false;}
        return true;
    }
}
public sealed partial class Shell
{
    readonly TextBlock themeLabel=Txt("",12.5,Nav);
    internal void ApplyChrome(){
        themeLabel.Text=LightMode?"深色":"浅色";
        ColorTitleBar(FrameHost);
    }
    internal static void ColorTitleBar(Window window){
        var h=new WindowInteropHelper(window).Handle;if(h==IntPtr.Zero)return;
        var color=B(Chrome).Color;
        int dark=LightMode?0:1,frame=color.R|(color.G<<8)|(color.B<<16);
        DwmSetWindowAttribute(h,20,ref dark,4);DwmSetWindowAttribute(h,35,ref frame,4);
    }
    void FlipTheme(bool? light=null){
        if(!SetTheme(light??!LightMode,training==null&&!practiceSum))Notify("显示已切换，无法保存外观偏好。");
    }
}

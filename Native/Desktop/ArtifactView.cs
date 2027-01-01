using System.Text.Json;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows.Automation;

namespace ChipLab.Desktop;

public sealed partial class Shell
{
    static readonly (string Id,string Short)[] Builds=[
        ("mx1","单周期整片"),("mx5","流水线整片"),("cache","四路 LRU Cache"),("bank","256 × 32 主存体"),
        ("cpu","单周期基础核"),("pipe","五级流水线基础核"),("corex","单周期系统核"),("pipex","流水线系统核"),
        ("basics","基础门与触发器"),("adder","32 位加法器"),("alu","32 位 ALU"),("grf","32 × 32 寄存器堆")];
    static string ArtifactFile(string key,string ext)=>Path.Combine(App.Evidence,key+"."+ext);
    static string AuditHash(string file){
        using var s=File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(s));
    }
    sealed record StageAsset(string group,string label,string relative,long bytes,string sha){
        public string? Locate(){
            // A copied standalone viewer can lack a sibling ASIC workspace.
            // Restrict all paths to the local project. No downloads or shell associations.
            if(Path.IsPathRooted(relative)||relative.Contains(':')||relative.Split('/','\\').Contains(".."))return null;
            var root=new DirectoryInfo(App.Data);
            for(int level=0;level<8&&root!=null;level++,root=root.Parent){
                if(!File.Exists(Path.Combine(root.FullName,"ASIC","isa.json")))continue;
                var file=Path.GetFullPath(Path.Combine(root.FullName,relative));
                if(!file.StartsWith(root.FullName+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return null;
                return File.Exists(file)?file:null;
            }
            return null;
        }
        public bool Same(string path)=>new FileInfo(path).Length==bytes&&AuditHash(path)==sha;
        public string Size=>bytes>=1048576?$"{bytes/1048576d:N1} MiB":bytes>=1024?$"{bytes/1024d:N1} KiB":bytes+" B";
    }
    sealed record Slack(double setupSlack,double holdSlack);
    sealed record ArtifactSheet(string key,string title,string preview,string report,string gds,string atlas,
        int nmos,int pmos,int decap,int storage,int nets,int width,int height,int instances,double period,
        int pads,int frame,Dictionary<string,Slack> timing,StageAsset[] files){
        public string Size=>$"{width/1000d:N2} × {height/1000d:N2} μm";
        public long Count=>(long)nmos+pmos;
        public int Checks;
        public BitmapImage? Picture;
    }
    static ArtifactSheet? ReadBuild(string key){
        string data=ArtifactFile(key,"artifacts.json"),validation=ArtifactFile(key,"validation.json");
        if(!File.Exists(data)||!File.Exists(validation))return null;
        var card=JsonSerializer.Deserialize<ArtifactSheet>(File.ReadAllBytes(data))??throw new InvalidDataException("损坏的记录 "+key);
        string image=ArtifactFile(key,"overview.png");
        using var stream=File.OpenRead(image);
        using var report=JsonDocument.Parse(File.ReadAllBytes(validation));var r=report.RootElement;
        if(card.key!=key||r.GetProperty("key").GetString()!=key||r.GetProperty("status").GetString()!="PASS"||
           card.report!=AuditHash(validation)||card.gds!=r.GetProperty("gds").GetString()||card.atlas!=r.GetProperty("atlas").GetString()||
           card.Count!=r.GetProperty("mos").GetInt64()||card.timing.Count!=9||card.preview!=AuditHash(image)||
           !File.Exists(Optics.FileName(key)))throw new InvalidDataException("索引、预览和报告批次不同 "+key);
        card.Checks=r.GetProperty("items").EnumerateArray().Count(row=>row.GetProperty("status").GetString()=="PASS");
        var pic=new BitmapImage();
        pic.BeginInit();pic.CacheOption=BitmapCacheOption.OnLoad;pic.StreamSource=stream;pic.EndInit();pic.Freeze();
        card.Picture=pic;
        return card;
    }
    static Image ChipImage(ArtifactSheet card,double size)=>new(){
        Source=card.Picture,Width=size,Height=size,Stretch=Stretch.Uniform};
    void BuildsDialog(){
        var p=Sheet("芯片档案    /    SKY130A","按功能查看实际生成的版图，选择一项核对尺寸、晶体管数、九组时序裕量及原始文件。缩略图各自适配方框，同一处理器的多种实现不能相加。",1030,862);
        var width=Math.Min(1030,Math.Max(440,ActualWidth-80));
        int columns=width>=935?4:width>=720?3:width>=510?2:1;
        var layout=GridOf(Enumerable.Repeat(-1d,columns).ToArray(),new double[(Builds.Length+columns-1)/columns]);
        p.Children.Add(layout);
        foreach(var (i,item) in Builds.Index()){
            string id=item.Id;
            var stack=new StackPanel{HorizontalAlignment=HorizontalAlignment.Stretch};
            var headline=GridOf([-1,0],[0]);
            headline.Add(Txt(item.Short,13.2,Bright,true));
            headline.Add(Txt(id.ToUpperInvariant(),11.7,Mint,true,true).Margin(4),1);
            stack.Children.Add(headline);
            ArtifactSheet? card=null;string error="等待匹配的报告";
            try{card=ReadBuild(id);}catch(Exception e) when(e is IOException or JsonException or InvalidDataException or FormatException or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException){
                error="数据未通过核对";
            }
            if(card!=null){
                var art=ChipImage(card,112);art.HorizontalAlignment=HorizontalAlignment.Center;
                stack.Children.Add(art.Margin(0,10,0,9));
                stack.Children.Add(Txt($"{card.Count:N0} MOS",14.6,Mint,true,true));
                stack.Children.Add(Txt(card.Size,11.8,Sub).Margin(0,4));
            }else{
                var pending=Txt(error,12.7,Gold);
                pending.Height=176;stack.Children.Add(pending);
            }
            var b=new Button{Content=stack,Padding=new(13,12,13,12),HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Margin=new(4),IsEnabled=card!=null,BorderBrush=B(Line2),Background=B("#101E2B")};
            AutomationProperties.SetName(b,id+"  "+item.Short);
            if(card!=null)b.Click+=(_,_)=>BuildDetail(card);
            layout.Add(b,i%columns,i/columns);
        }
    }
    void ShowBuild(ArtifactSheet d){
        // Verify the rendered atlas before making a provenance claim.
        if(AuditHash(Optics.FileName(d.key))!=d.atlas){Notify("几何文件和报告版本不符");return;}
        CloseSheet();
        if(d.key=="basics"){ShowVoltage("basics");return;}
        if(d.key=="cache"){
            Switch(Mode.Cache);OpenMacro("cache");return;
        }
        if(d.key=="bank"){
            if(!C.Linked)SetProfile(true);
            OpenMacro("bank");return;
        }
        bool system=d.key is "mx1" or "mx5" or "corex" or "pipex";
        if(C.Isolated||C.Extended!=system)SetProfile(system);
        Switch(d.key is "pipe" or "pipex" or "mx5"?Mode.Pipeline:Mode.Single);
        OpenMacro(d.key);
    }
    void BuildDetail(ArtifactSheet d){
        string key=d.key;
        var p=Sheet("芯片档案    /    "+d.title,"",880,854);
        var nav=GridOf([0,-1,0],[0]);
        nav.Add(Btn("全部版图",BuildsDialog,"back",flat:true));
        nav.Add(Txt(key.ToUpperInvariant()+"   ·   "+d.Checks+" 项记录通过",12.6,Mint,true).Margin(10),1);
        nav.Add(Btn(key=="basics"?"查看瞬态":"进入显微镜",()=>ShowBuild(d),"CPU",accent:true),2);
        p.Children.Add(nav);
        var f=GridOf([204,-1],[0]);var body=new StackPanel();
        f.Add(ChipImage(d,182));f.Add(body,1);
        f.Background=B("#0B151D");
        p.Children.Add(Box(f,"#0B151D",Line,8,new(6,11,11,11)).Margin(0,11));
        body.Children.Add(Txt(d.Size,18,Mint,true));
        body.Children.Add(Txt($"{d.instances:N0} 实例    ·    {d.nets:N0} 线网    ·    {d.storage:N0} 状态位",12.6,Sub).Margin(0,7));
        body.Children.Add(Txt($"{d.Count:N0} MOS",22,Bright,true,true).Margin(0,13));
        body.Children.Add(Para($"{d.nmos:N0} NMOS    +    {d.pmos:N0} PMOS。含 {d.decap:N0} 只去耦器件。",12.7,Sub).Margin(0,2));
        body.Children.Add(Para($"另有 {d.pads} 个被动焊盘的探针验证版，边长 {d.frame/1e6:N3} mm。上图只显示核心。",12.3,Gold).Margin(0,6));
        SectionLabel(p,$"静态时序    /    {d.period:G} ns    ·    核心引脚约束");
        var grid=GridOf([-1,-1,-1,-1],[0,0,0,0]);
        var names=new[]{"FF  −40°C  1.95 V","TT    25°C  1.80 V","SS  100°C  1.60 V"};
        grid.Add(Txt("布线寄生",12.2,Dim,true).Margin(4,7,0,6));
        for(int i=0;i<3;i++)grid.Add(Txt(names[i],12.1,Sub,true).Margin(4,7,0,6),i+1);
        var rc=new[]{"min","nom","max"};var corner=new[]{"ff","tt","ss"};
        double lowSetup=d.timing.Values.Min(x=>x.setupSlack),lowHold=d.timing.Values.Min(x=>x.holdSlack);
        for(int j=0;j<3;j++){
            grid.Add(Txt(rc[j].ToUpperInvariant(),12.3,Ice,true,true).Margin(4,6,0,7),0,j+1);
            for(int i=0;i<3;i++){
                var x=d.timing.Single(y=>y.Key.StartsWith(rc[j]+"_"+corner[i]+"_")).Value;
                var t=Txt($"{x.setupSlack:0.000}  /  {x.holdSlack:0.000}",12.2,x.setupSlack==lowSetup||x.holdSlack==lowHold?Gold:Mint,false,true);
                t.ToolTip=$"建立裕量 {x.setupSlack:N6} ns\n保持裕量 {x.holdSlack:N6} ns";
                grid.Add(t.Margin(4,6,0,7),i+1,j+1);
            }
        }
        p.Children.Add(Box(grid,Lift,Line,7,new(8,3,5,4)).Margin(0,6));
        p.Children.Add(Para("每格为建立 / 保持裕量，单位 ns。金色标出至少一个全表最小值。组合模块采用虚拟时钟。时序未覆盖被动焊盘、板外互连或封装。",12.5,Sub).Margin(0,7));
        if(key is "mx1" or "mx5")SheetLink(p,"天线效应与金属跳线","对照改线前后的 GDS，定位 M1、V1、M2 及接收端栅极    ·    Shift F7",()=>JumpDialog(key));
        SheetLink(p,"形式检查与具体实例","按条件查看求解结果、逐位信号值和检查电路    ·    Ctrl F7",()=>PropertiesDialog(key));
        SheetLink(p,"查看核对范围及各项记录",d.gds[..20]+"…     /     GDSII SHA-256",()=>BuildEvidence(d));
        p.Children.Add(Para("选择文件后先核对 SHA-256，再在资源管理器中定位。单独拷贝桌面版时，请保留项目旁的 ASIC 和 Native 目录以访问原始文件。",12.3,Dim).Margin(0,13,0,3));
        foreach(var category in d.files.GroupBy(x=>x.group)){
            SectionLabel(p,category.Key);
            foreach(var asset in category){
                var line=GridOf([165,-1,81,22],[0]);
                line.Add(Txt(asset.label,12.6,Bright,true));line.Add(Txt(Path.GetFileName(asset.relative),12.3,Sub,false,true),1);
                line.Add(Txt(asset.Size,11.9,Dim),2);line.Add(Icon("right",15,Ice),3);
                var action=new Button{Content=line,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new(12,9,5,9),
                    BorderBrush=B(Line),Background=B(Lift),Margin=new(0,4,0,0),ToolTip=asset.relative+"\n"+asset.sha};
                AutomationProperties.SetName(action,asset.label);
                action.Click+=async(_,_)=>{
                    action.IsEnabled=false;
                    try{
                        var full=asset.Locate();
                        if(full==null){Notify("在当前项目中没找到 "+asset.relative);return;}
                        if(!await Task.Run(()=>asset.Same(full))){Notify("文件已变更，不能对应当前报告");return;}
                        if(!App.Testing)Process.Start(new ProcessStartInfo(
                            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                            "/select,\""+full+"\""){UseShellExecute=true});
                    }catch(Exception e){Notify("无法定位文件  "+e.Message);}
                    finally{action.IsEnabled=true;}
                };
                p.Children.Add(action);
            }
        }
    }
    void BuildEvidence(ArtifactSheet d){
        string path=ArtifactFile(d.key,"validation.json");
        if(AuditHash(path)!=d.report){Notify("报告版本已变更，请重新打开档案");return;}
        var p=Sheet("核对范围    /    "+d.title,"每项结果只对应本次构建。范围说明和验证通过分开标记。",830,816);
        p.Children.Add(Btn("返回芯片档案",()=>BuildDetail(d),"back",flat:true));
        using var json=JsonDocument.Parse(File.ReadAllBytes(path));var r=json.RootElement;
        foreach(var row in r.GetProperty("items").EnumerateArray()){
            var status=row.GetProperty("status").GetString()!;
            DocLine(p,row.GetProperty("name").GetString()!,status+"   ·   "+row.GetProperty("detail").GetString()!,status=="PASS"?Mint:Gold);
        }
        DocLine(p,"GDSII",d.gds);DocLine(p,"约束",r.GetProperty("timingNote").GetString()!);
    }
}

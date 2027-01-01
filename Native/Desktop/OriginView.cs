using ChipLab.Silicon;
namespace ChipLab.Desktop;
public sealed partial class Shell
{
    static string MagicFile(Micro m)=>Path.Combine(App.Data,"Silicon",m.D.Key+".magic.gz");
    MagicTrace? SourceMap(Micro m){
        try{
            return m.Provenance??=new(m.D,MagicFile(m));
        }catch(Exception ex)when(ex is InvalidDataException or IOException){
            if(App.Testing)throw;
            Sheet("无法核对这版网表",ex.Message);return null;
        }
    }
    bool FindOrigin(Micro m,string key){
        if(!key.StartsWith("sky130_fd_sc_hd__")&&!key.StartsWith("Xsky130_fd_sc_hd__"))return false;
        var map=SourceMap(m);if(map==null)return true;
        int net=Array.IndexOf(map.Alias,key);
        if(net>=0){SelectNet(m,net,true);return true;}
        var ids=map.Find(key);
        if(ids.Length==0){
            int idx=Array.FindIndex(m.D.Chips,c=>map.Call(c)==key||map.Call(c)[1..]==key);
            if(idx<0)return false;
            EnterMicro(idx);return true;
        }
        if(ids.Length==1){PickChannel(ids[0],true);return true;}
        var p=Sheet("同一组并联器件",key+"\n这些沟道具有相同端点、型号和尺寸。单凭一条 SPICE 语句无法唯一选择其中一只。点击下方的实际栅区进行定位。",725);
        foreach(int id in ids){
            int j=m.D.LocateDevice(id);var c=m.D.Chips[j];int k=id-c.FirstDevice;
            var site=c.DeviceBox(k);var source=map.Device(c,k);
            SheetLink(p,$"T{id}   ·   {c.Name}    /    {c.M.Mos[k].Id}",
               $"GDS  ({Um(site.X)}, {Um(site.Y)}) μm    ·    .ext 第 {source.Marker} 行",()=>{CloseSheet();PickChannel(id,true);});
        }
        return true;
    }
    void OriginPanel(){
        if(Glass is not {} m||m.Chip is not Placement c||c.M.Mos.Length==0){
            Notify("在版图选择含 MOS 的标准单元或具体器件。");return;
        }
        var map=SourceMap(m);if(map==null)return;
        int k=Math.Max(0,m.Mos);
        var t=c.M.Mos[k];var src=map.Device(c,k);var pos=map.Uses[m.Cell];var site=c.DeviceBox(k);
        var h=map.Header;var d=m.D;
        string call=map.Call(c);string s=call+"/"+src.Names[0].Id;
        int id=c.FirstDevice+k;
        var p=Sheet($"T{id}    /    从掩模到网表",$"{d.Report.Top}    ·    {c.Name}    ·    sky130_fd_sc_hd__{c.M.Name}    ·    {t.Type}    ·    {t.Model}",926,805);
        string[] directions=["N","FN","FS","S"];
        var band=GridOf([-1,-1,-1],[0]);
        void Field(int n,string name,string value,string color){
            var line=new StackPanel();
            line.Children.Add(Txt(name,12.3,Sub));
            line.Children.Add(Txt(value,15,color,true,true).Margin(0,5));
            band.Add(Box(line,Bg,Line,6,new(12,9,5,9)).Margin(0,0,n<2?8:0),n);
        }
        Field(0,"沟道中心    /    μm",$"{Um(site.X)}, {Um(site.Y)}",Ice);
        Field(1,"W × L    /    nm",$"{site.Height} × {site.Width}",Bright);
        Field(2,"PDK 管号    /    摆放方向",$"{t.Id}   ·   {directions[c.Flip]}",Mint);
        p.Children.Add(band);
        DocLine(p,"顶层实例",call+"    ·    "+d.Report.Top+".spice 第 "+pos.Line+" 行");
        DocLine(p,"物理位置",$"顶层 .ext 第 {pos.Marker} 行。{c.M.Name}.ext 第 {src.Marker} 行记录此管的栅区坐标。");
        DocLine(p,"栅区边界",$"局部 [{t.Rect.Left}, {t.Rect.Bottom}]–[{t.Rect.Right}, {t.Rect.Top}]    →    全片 [{site.Left}, {site.Bottom}]–[{site.Right}, {site.Top}] nm");
        SectionLabel(p,"电极对应    /    选择一行定位");
        var table=GridOf([68,136,153,-1,86],[0,0,0,0,0]);
        foreach(var (j,title) in new[]{"电极","库内节点","物理信号","Magic 提取名","数字值"}.Index())table.Add(Txt(title,12.2,Dim).Margin(8,5,0,4),j);
        foreach(var (j,(tag,v)) in new[]{("G",t.Gate),("D",t.Drain),("S",t.Source),("B",t.Bulk)}.Index()){
            int n=c.PinNet(v);var cells=GridOf([68,136,153,-1,86],[0]);
            string[] values=[tag,c.M.Nodes[v],n>=0?d.Nets[n]:"单元内部",map.Term(c,v),Electrodes(m,c,v)];
            for(int a=0;a<values.Length;a++){
                var q=Txt(values[a],12.2,a==0?Ice:a==4?Mint:Bright,a==0,true);
                q.ToolTip=values[a];cells.Add(q.Margin(8,0,4,0),a);
            }
            var b=new Button{Content=cells,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new(0,6,0,6),Background=B(j%2==0?Lift:Pane),BorderThickness=new(0)};
            b.Click+=(_,_)=>{CloseSheet();LockGlass(m,c.Index,k,n,v,zoomIn:true);};
            table.Add(b,0,j+1,5);
        }
        p.Children.Add(table);
        SectionLabel(p,$"Magic 提取的 SPICE    /    {src.Names.Length} 条匹配记录");
        p.Children.Add(Para(src.Names.Length==1?"按模型、尺寸及四端连接对应。提取时源漏命名可以互换，显示电极沿用 PDK 定义。":
            "多只并联管的型号、尺寸和端点相同。坐标可以区分每个沟道，SPICE 语句仅能定位这组器件。",12.6,Gold).Margin(0,0,0,5));
        var listing=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,FontFamily=Fixed,FontSize=12.7,
            Background=B(Bg),Foreground=B(Mint),Padding=new(10,8,10,8),BorderBrush=B(Line),MinHeight=53,MaxHeight=126,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Text=string.Join("\n",src.Names.Select(a=>$"{a.Line,4}   {a.Text}"))};
        p.Children.Add(listing);
        var row=GridOf([-1,134,124,116],[0]);
        var query=new TextBox{Text=s,FontFamily=Fixed,FontSize=12.4,IsReadOnly=true};
        query.GotKeyboardFocus+=(_,_)=>query.SelectAll();row.Add(query);
        row.Add(Btn("反查提取名",()=>{CloseSheet();FindOrigin(m,s);}).Margin(8),1);
        row.Add(Btn("查看沟道",()=>{CloseSheet();PickChannel(id,true);},accent:true).Margin(8),2);
        row.Add(Btn("开关实验",()=>{CloseSheet();LockGlass(m,c.Index,k);SwitchLab();}).Margin(8),3);
        p.Children.Add(row.Margin(0,10));
        DocLine(p,"这份设计",$"已对齐 {h.Mos:N0} 个沟道和 {h.Pins:N0} 个实例端子。并联等价组涉及 {h.Parallel:N0} 个沟道。");
        DocLine(p,"原始文件",$"ASIC/runs/{h.Key}/{d.Report.Top}.spice  与  origin/sky130_fd_sc_hd__{c.M.Name}.ext");
        DocLine(p,"GDS · SHA-256",h.Gds);
        DocLine(p,"SPICE · SHA-256",h.Spice);
    }
}

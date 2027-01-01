using System.Security.Cryptography;
using System.Text.Json;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Renderings come from the installed Logisim 2.7.1 drawing factories.
    // The table ties each symbol to an exact Y electrode of the live CPU.
    sealed record SheetData(string Sheet,string Sha,int Width,int Height,int Cols,int Rows,int[][] Gates,Dictionary<string,string> Files);
    readonly Dictionary<string,SheetData> sheets=[];
    readonly HashSet<string> checkedTiles=[];
    bool onSheet;
    int aimSymbol=-1;
    bool IsCircuitSheet=>onSheet&&tier==3&&area==Area.Cpu&&IsSystemPart(gatePart);
    static string Fingerprint(string path){
        using var file=File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(file));
    }
    string SheetDirectory=>Path.Combine("Schematics",SourceId);
    SheetData GateSheet(){
        if(sheets.TryGetValue(SourceId,out var ready))return ready;
        var path=Path.Combine(App.ModelFolder,SheetDirectory,"tiles.json");
        var data=JsonSerializer.Deserialize<SheetData>(File.ReadAllBytes(path))??throw new InvalidDataException("缺少扩展图索引");
        var aux=F.SystemBus!;
        if(data.Sheet!=(C.Piped?"Pipeline-System.circ":"Single-System.circ")||
           Fingerprint(Path.Combine(App.ModelFolder,data.Sheet))!=data.Sha||
           data.Gates.Length!=aux.End-aux.First||data.Gates.Select(v=>v[0]).Distinct().Count()!=data.Gates.Length)
            throw new InvalidDataException("扩展图与当前工程不符，请重新导出");
        foreach(var row in data.Gates){
            int k=row[0];
            if(k<aux.First||k>=aux.End||F.Units[k].Y!=row[1]||F.Units[k].Kind!=(Kind)row[5])
                throw new InvalidDataException("Logisim 探针无法对应数字门");
        }
        return sheets[SourceId]=data;
    }
    BitmapSource SheetImage(SheetData data,string name){
        string rel=Path.Combine(SheetDirectory,name+".png");
        if(!checkedTiles.Contains(rel)){
            if(!data.Files.TryGetValue(name,out var sha)||Fingerprint(Path.Combine(App.ModelFolder,rel))!=sha)
                throw new InvalidDataException("图块与导出版本不一致  "+name);
            checkedTiles.Add(rel);
        }
        return DiagramMap(rel,originalColors);
    }
    void OpenExtensionSheet(Part p,int focus=-1){
        if(!IsSystemPart(p))return;
        GateMap(p,focus>=p.First&&focus<p.End?focus:-1);
        try{
            var data=GateSheet();
            _=SheetImage(data,"preview");
            SaveDiagram();onSheet=true;aimSymbol=gateFocus;
            FitDiagram();SetToolbar();Sync();
        }catch(Exception ex)when(!App.Testing&&ex is InvalidDataException or IOException or JsonException){
            onSheet=false;Notify(ex.Message);
        }
    }
    void ChooseOnSheet(int idx,bool centerOn){
        if(!IsSystemPart(F.Owner(idx))){GateMap(F.Owner(idx),idx);return;}
        if(centerOn)aimSymbol=idx;
        FocusGate(idx);
    }
    void ReturnToSystem(){
        var p=gatePart;
        ShowSystem();
        if(IsSystemPart(p))SelectPart(p!);
    }
    void DrawExtensionSheet(Ink i){
        var data=GateSheet();
        var frame=new Rect(7,47,Math.Max(1,i.W-14),Math.Max(20,i.H-89));
        var all=new Rect(0,0,data.Width*data.Cols,data.Height*data.Rows);
        SetMap(all,frame);
        if(aimSymbol>=0){
            var seek=data.Gates.Single(r=>r[0]==aimSymbol);
            zoom=Math.Max(1,Math.Clamp(frame.Width/918,.56,1.4)/baseScale);
            var delta=(modelCenter-new Point(seek[2]-18,seek[3]+12))*Scale;
            var turn=Matrix.Identity;turn.Rotate(diagramAngle);pan=turn.Transform(delta);
            aimSymbol=-1;
        }
        var view=MapMatrix();view.Invert();
        var clip=Rect.Transform(frame,view);
        i.Clip(frame);i.Transform(MapMatrix());
        bool fine=Scale>.36;
        if(!fine)i.D.DrawImage(SheetImage(data,"preview"),all);
        else{
            for(int row=0;row<data.Rows;row++)for(int col=0;col<data.Cols;col++){
                Rect tile=new(col*data.Width,row*data.Height,data.Width,data.Height);
                if(clip.IntersectsWith(tile))i.D.DrawImage(SheetImage(data,col+"-"+row),tile);
            }
        }
        foreach(var q in data.Gates){
            int k=q[0],n=q[1],x=q[2],y=q[3];
            Rect box=new(x-211,y-56,364,159);
            if(!clip.IntersectsWith(box))continue;
            bool hit=k==gateFocus,live=Flow.Live(Flow.Nodes[n]);
            int level=LogicLevel(n);
            string color=originalColors?level!=0?"#098369":"#296691":level!=0?Mint:Ice;
            string select=originalColors?"#B05304":Gold;
            if(hit||live){
                double stroke=Math.Clamp(1.6/Scale,1,14);
                i.Rect(box.X+6,box.Y+4,box.Width-12,box.Height-6,Alpha(hit?select:color,hit?.16:.08),8,hit?select:Alpha(color,.62),stroke);
            }
            if(Scale>.21){
                i.L(x+1,y,x+30,y,color,Math.Clamp(2.7/Scale,1.6,8));
                i.Circle(x,y,Math.Clamp(4/Scale,3,8),color);
                if(Scale>.46){
                    i.Rect(x+108,y-12,25,24,Alpha(color,.2),4,color);
                    i.T(level.ToString(),x+120,y-11,16,color,true,1,0,.5);
                }
                var bounds=Map(box);
                bounds.Intersect(frame);
                if(!bounds.IsEmpty)i.Target(bounds,"sheet"+k,()=>ChooseOnSheet(k,false),$"U{q[4]:D6}   /   {F.Owner(k).Name}   /   {F.Units[k].Kind}    N{n} = {level}\n双击查看扇入与扇出",()=>GateMap(F.Owner(k),k));
            }
        }
        i.Pop();i.Pop();
        i.Rect(0,0,i.W,43,Pane);i.L(0,42,i.W,42,Line);
        i.T("‹  七个系统模块",15,10,13.5,Gold,true);
        i.Target(new(10,4,124,34),"sheet-back",ReturnToSystem,"返回 CP0 和总线视图");
        i.T(data.Sheet+"    /    "+gatePart!.Name,149,11,13.2,Sub,true,1,Math.Max(90,i.W-355));
        i.T("居中",i.W-174,11,13.3,Ice,true);
        i.Target(new(i.W-184,3,57,35),"sheet-center",()=>{aimSymbol=gateFocus;scene.InvalidateVisual();},"定位选中的单元");
        i.T("相邻逻辑级  ›",i.W-14,11,13.3,Gold,true,0,0,1);
        i.Target(new(i.W-119,4,112,34),"sheet-logic",()=>GateMap(gatePart,gateFocus),"查看扇入与扇出");
        i.Rect(0,i.H-34,i.W,34,Pane);
        i.T(fine?"隧道同名即相连    ·    双击单元查看前后级":"滚轮放大查看各门和隧道    ·    金框为当前探针",15,i.H-26,12.2,Sub);
        i.T($"N{F.Units[gateFocus].Y}   =   {LogicLevel(F.Units[gateFocus].Y)}",i.W-15,i.H-26,13.5,Mint,true,1,155,1);
    }
}

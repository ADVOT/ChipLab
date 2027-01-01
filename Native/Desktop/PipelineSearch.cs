using MapDevice=ChipLab.Desktop.PipelineProjection.Device;
using MapPage=ChipLab.Desktop.PipelineProjection.Page;
namespace ChipLab.Desktop;

public sealed partial class Shell
{
    // Limit this index to the active compact circuit. A physical unit number
    // and an exported U ordinal may differ, so source results are labelled.
    sealed record ModuleMatch(MapPage[] Path,MapDevice? Device,int Origin,string Label,string Hint);
    IEnumerable<ModuleMatch> ModuleMatches(ModuleBrowser browser,string text){
        if(string.IsNullOrWhiteSpace(text))yield break;
        var terms=text.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        bool Match(string words)=>terms.All(t=>words.Contains(t,StringComparison.OrdinalIgnoreCase));
        string last=terms[^1];
        int u=-1;
        if(last.Length>=2&&last[0] is 'u' or 'U'&&int.TryParse(last.AsSpan(1),out int id))u=id;
        var pages=browser.Data.Pages;
        var todo=new Queue<MapPage[]>();todo.Enqueue([browser.Data.Root]);
        var seen=new HashSet<string>();
        while(todo.TryDequeue(out var chain)){
            var current=chain[^1];string name=current.Layout.Name;
            if(!seen.Add(name))continue;
            string title=ModuleTitle(name);string path=string.Join("  ›  ",chain.Select(p=>ModuleTitle(p.Layout.Name)));
            if(u<0&&Match(name+" "+title))yield return new(chain,null,-1,path,name+"   ·   "+ModuleHelp(name));
            foreach(var d in current.Devices){
                if(d.Shape.Sub&&pages.TryGetValue(d.Shape.Name,out var sub)){todo.Enqueue([..chain,sub]);continue;}
                if(d.Result.Length==0||d.Shape.Name is "Pin" or "Probe" or "Tunnel" or "Text" or "Splitter" or "Constant")continue;
                var label=CompactTag(d);
                int origin=u<0?-1:Array.IndexOf(d.SourceIds,u);
                if(u>=0){
                    if(origin<0||terms.Take(terms.Length-1).Any(t=>!(name+" "+title+" 源门").Contains(t,StringComparison.OrdinalIgnoreCase)))continue;
                    yield return new(chain,d,origin,title+"  ›  "+label,$"扩展网表源门 U{u:D6}    ·    {origin+1} / {d.SourceIds.Length}");
                    yield break;
                }
                if(!Match($"{name} {title} {d.Tag} {label} {d.Shape.Name} {ModuleTitle(d.Shape.Name)}"))continue;
                yield return new(chain,d,-1,title+"  ›  "+label,
                    $"{d.Result.Length} bit    {d.Shape.Key}"+(d.SourceIds.Length>0?$"    ·    {d.SourceIds.Length} 个源门":""));
            }
        }
    }

    void OpenMatch(AtlasState s,ModuleBrowser b,ModuleMatch match){
        if(b.Data.Machine!=F||s!=Atlas)return;
        if(quadOpen){
            if(space==SpaceMode.Full)SetSpace(SpaceMode.Full,3);
            else if(space!=SpaceMode.Lead||lead!=3)SetSpace(SpaceMode.Lead,3);
            quadActive=3;
        }
        b.Path.RemoveRange(1,b.Path.Count-1);
        foreach(var next in match.Path.Skip(1))b.Push(next);
        s.Hot.Clear();
        if(match.Device is {} part){
            var f=b.Current;
            f.PickBus(part.Result,CompactTag(part),part);
            f.Origin=match.Origin;
            if(match.Origin>=0){
                int gate=ModuleGate(b);
                int bit=Array.FindIndex(f.Nodes,n=>F.Drivers[n]==gate);
                if(bit>=0)f.Lane=bit;
            }
            ModuleProbe(s,b);
            if(PrimaryPipe&&f.Name=="Forward"){
                f.View.Reset();f.ToFrame=null;EnterForwardMux(s,f);
            }else f.ToFrame=part;
        }else{
            b.Current.View.Reset();
            b.Current.PickBus([],"");RestoreProbe(s,b);
        }
        scene.InvalidateVisual();
    }

    void ModuleResults(StackPanel list,string text){
        if(!C.Piped||area!=Area.Cpu||string.IsNullOrWhiteSpace(text)||
           Atlas is not {ModuleOpen:true,Browser:{} browser} state)return;
        var links=ModuleMatches(browser,text).Take(10).ToArray();
        if(links.Length==0)return;
        SectionLabel(list,C.Extended?"整机图":"五级模块图");
        foreach(var match in links)
            SheetLink(list,match.Label,match.Hint,()=>{CloseSheet();OpenMatch(state,browser,match);},false,"probe");
    }
}

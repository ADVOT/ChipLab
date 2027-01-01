using System.Text.Json;
using System.Text.Json.Serialization;
namespace ChipLab.Desktop;

internal enum LessonPage { Lab,Guide,Questions,Hardware,Relations,Build,Journal,Slides }
internal sealed record LessonSpot(string Id,LessonPage View,string Query,string Deck,int Page,int Cursor,
    long[] Values,bool Masked,string Draft,double Top,double Left,string Context,string Edition,int Step,
    string SourceDeck="",int SourcePage=0,string Feedback="",bool Good=false,string?[]? Drafts=null);

// Manual proficiency is independent of attempts, errors, progress and bookmarks.
internal sealed class LearningRecord
{
    public int Level{get;set;}
    public bool Revisit{get;set;}
    public long[] Inputs{get;set;}=[];
    public LessonSpot? Place{get;set;}
    public List<Attempt> Attempts{get;set;}=[];
}
internal sealed record Attempt(DateTimeOffset Time,string Version,string Prediction,string Measured,bool Correct);
internal sealed class Prediction
{
    public int[] Actions{get;set;}=[-1,-1,-1];
    public int Victim{get;set;}=-1;
    public bool Hint{get;set;}
    public bool Judged{get;set;}
    public int Position{get;set;}=-1;
    public bool Principle{get;set;}
    public bool Understood{get;set;}
    public string Notes{get;set;}="";
}
internal sealed class Notebook
{
    public const int Version=1;
    public int Schema{get;set;}=Version;
    public long Serial{get;set;}
    public LessonSpot? Last{get;set;}
    public Dictionary<string,LearningRecord> Records{get;set;}=[];
    public Dictionary<string,Prediction> Predictions{get;set;}=[];
    public string PipeCase{get;set;}="p0f";
    public string LruCase{get;set;}="r0";
    [JsonIgnore] public string Error{get;private set;}="";
    public LearningRecord For(string id){
        if(!Records.TryGetValue(id,out var rec))Records[id]=rec=new();
        return rec;
    }
    public Prediction Session(string edition){
        if(!Predictions.TryGetValue(edition,out var rec)||rec.Actions is not {Length:3})
            Predictions[edition]=rec=new();
        return rec;
    }
    // A second execution of a capture must start from its own blank notebook.
    static readonly string Sample=Guid.NewGuid().ToString("N");
    static string Folder=>App.Testing?Path.Combine(App.Capture!,"records",Sample):App.SettingsDir;
    internal static string FileName(long serial)=>Path.Combine(Folder,"learning-v1."+(serial&1)+".json");
    public static bool IsPipe(string key)=>key is "p0f" or "p0n" or "p1f" or "p1n" or "p2f" or "p2n";
    public static bool IsRank(string key)=>key is "r0" or "r1";
    // Alternating snapshots keep the previous valid notebook available after a
    // partial write. No profiling or capture session touches the user's files.
    public static Notebook Read(){
        Notebook? best=null;bool failure=false;
        for(int part=0;part<2;part++){
            string path=FileName(part);
            if(!File.Exists(path))continue;
            try{
                var loaded=JsonSerializer.Deserialize<Notebook>(File.ReadAllBytes(path));
                if(loaded==null||loaded.Schema!=Version||loaded.Records==null||loaded.Predictions==null||
                    !IsPipe(loaded.PipeCase)||!IsRank(loaded.LruCase)||
                    loaded.Records.Values.Any(r=>r==null||r.Level is <0 or >5||r.Attempts==null||r.Inputs==null)||
                    loaded.Predictions.Values.Any(p=>p==null||p.Actions is not {Length:3}||p.Actions.Any(a=>a is < -1 or >1)))failure=true;
                else if(best==null||loaded.Serial>best.Serial)best=loaded;
            }catch(Exception e)when(e is UnauthorizedAccessException or IOException or JsonException){failure=true;}
        }
        if(best==null&&failure)return new(){Error="已有学习记录无法读取。文件已保留，本次暂在内存中记录。",blocked=true};
        return best??new();
    }
    bool blocked;
    public void Save(){
        if(blocked)return;
        try{
            Directory.CreateDirectory(Folder);
            long target=Serial+1;
            // A second course window should never blindly overwrite newer work.
            if(File.Exists(FileName(target))&&Read().Serial>Serial){
                Error="另一个窗口已有新记录。为保留它，本窗口暂不覆盖。";blocked=true;return;
            }
            Serial=target;
            var payload=JsonSerializer.SerializeToUtf8Bytes(this);
            using var file=new FileStream(FileName(target),FileMode.Create,FileAccess.Write,FileShare.Read);
            file.Write(payload);file.Flush(true);Error="";
        }catch(Exception e)when(e is UnauthorizedAccessException or IOException or JsonException){
            Error="学习记录未写入。当前内容暂存在本窗口。"+e.Message;
        }
    }
}

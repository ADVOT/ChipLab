using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ChipLab.Course;

public sealed record CourseDeck(string Code,string Title,string File,int Pages,int Content,int Topics,string Sha256);
public sealed record CourseRef(string Code,int Start,int End)
{
    public bool Contains(string code,int p)=>Code==code&&Start<=p&&p<=End;
    public override string ToString()=>$"{Code} · p.{Start}"+(End>Start?$"–{End}":"");
}
public sealed record CourseNote(CourseRef[] Refs,string Reason,string Source);
public sealed record CourseTopic(string Id,string Title,CourseRef[] Refs,string Model,string Jump,
    string Idea,string Trial,string Verify,string Source)
{
    public bool Has(string code,int page=0)=>Refs.Any(r=>r.Code==code&&(page==0||r.Contains(code,page)));
    public bool Matches(string query)
    {
        if(query.Length==0)return true;
        var refQuery=query.Split('/');
        if(refQuery.Length==2&&int.TryParse(refQuery[1],out int p)&&p>0)
            return Has(refQuery[0].ToUpperInvariant(),p);
        var hay=string.Join(" ",Id,Title,Idea,Trial,Verify,Source,Model);
        return query.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(k=>hay.Contains(k,StringComparison.OrdinalIgnoreCase));
    }
}
public sealed record Workbook(int Schema,CourseDeck[] Decks,CourseTopic[] Topics,CourseNote[] Notes,
    int Pages,int Content,Dictionary<string,string> Manifest,string Builder)
{
    public static Workbook Load(string path)
    {
        var b=JsonSerializer.Deserialize<Workbook>(File.ReadAllBytes(path),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})
            ??throw new InvalidDataException("课程清单为空");
        if(b.Schema!=1||b.Pages!=b.Decks.Sum(d=>d.Pages)||b.Content!=b.Decks.Sum(d=>d.Content)
            ||b.Topics.Length!=b.Topics.Select(t=>t.Id).Distinct().Count())throw new InvalidDataException("课程索引不完整");
        return b;
    }
    public IEnumerable<CourseTopic> Search(string code,int page,string query)=>
        Topics.Where(t=>(code==""||t.Has(code,page))&&t.Matches(query.Trim()));
    public string? OtherPage(string code,int page)=>Notes.FirstOrDefault(n=>n.Refs.Any(r=>r.Contains(code,page)))?.Reason;
    public static string MatchDeck(CourseDeck deck,string folder)
    {
        if(deck.File!=Path.GetFileName(deck.File)||!(Path.GetExtension(deck.File) is ".pptx" or ".pdf"))
            throw new InvalidDataException("课件文件名无效");
        string path=Path.Combine(folder,deck.File);
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
        if(!Convert.ToHexStringLower(SHA256.HashData(stream)).Equals(deck.Sha256,StringComparison.Ordinal))
            throw new InvalidDataException("这份文件的内容与建索引时不同，页码需要重新核对。");
        return path;
    }
}

public sealed record Knob(string Name,long Value,long Min,long Max,string[]? Choices=null,bool Hex=false)
{
    public string Display=>Choices is not null?Choices[(int)(Value-Min)]:Hex?$"0x{Value:X}":Value.ToString(CultureInfo.InvariantCulture);
    public string Range=>Choices==null?$"{Min} … {Max}":string.Join(" / ",Choices);
}
public sealed record LabRow(string Part,string How,string Result);
public sealed record LabBeat(int Cycle,string[] Inputs,string Outcome,string Detail,bool Stalled=false,bool Flushed=false);
public sealed record LabProgram(Mode Machine,Image32 Image,Request[]? Requests=null,LabBeat[]? Beats=null);
public sealed record LabRun(Knob[] Knobs,LabRow[] Rows,string Prompt,long Answer,string Explanation,string Unit,string Precision,int Checks,LabProgram? Circuit)
{
    public long[] Values=>Knobs.Select(x=>x.Value).ToArray();
    public static bool Number(string input,out long result)
    {
        result=0;
        var text=input.Trim().Replace('−','-');
        if(!Regex.IsMatch(text,@"^[+-]?(?:0[xX][a-fA-F0-9]+|0[bB][01]+|[0-9]+)$",RegexOptions.CultureInvariant))return false;
        int sign=text.StartsWith('-')?-1:1;
        text=text.TrimStart('+','-');
        int b=text.StartsWith("0x",StringComparison.OrdinalIgnoreCase)?16:text.StartsWith("0b",StringComparison.OrdinalIgnoreCase)?2:10;
        try{result=checked(sign*(long)Convert.ToUInt64(b==10?text:text[2..],b));return true;}
        catch(OverflowException){return false;}
    }
}

// Each model evaluates only from its input vector. All transitions start at the
// stated initial state. No writes escape into the running die or student program.
public sealed partial class LabModel
{
    readonly CourseTopic topic;
    readonly List<Knob> inputs=[];
    readonly List<LabRow> rows=[];
    readonly long[]? given;
    int assertions;
    LabProgram? circuit;
    string request="",reason="",unit="",precision="课程计算模型";
    long answer;
    LabModel(CourseTopic t,long[]? values){topic=t;given=values;}
    public static LabRun Run(CourseTopic topic,long[]? values=null)
    {
        var m=new LabModel(topic,values);
        if(!m.Overview()&&!m.Numbers()&&!m.Digital()&&!m.Sequential()&&!m.Verilog()
            &&!m.Instructions()&&!m.Processor()&&!m.Memory()&&!m.Caches()&&!m.VirtualMemory())
            throw new NotSupportedException($"知识点 {topic.Id} 缺少实验 {topic.Model}");
        if(m.request.Length==0||m.reason.Length==0||m.rows.Count<2||m.inputs.Count is <1 or >3||
            (values!=null&&values.Length!=m.inputs.Count)||m.assertions<1)
            throw new InvalidDataException($"实验 {topic.Id} 缺少步骤、输入或核对");
        return new([..m.inputs],[..m.rows],m.request,m.answer,m.reason,m.unit,m.precision,m.assertions,m.circuit);
    }
    long Param(string name,long seed,long lo,long hi,string[]? choices=null,bool hex=false)
    {
        if(lo>hi||seed<lo||seed>hi)throw new InvalidDataException(topic.Id+" 的参数范围有误");
        long v=given is null?seed:given[inputs.Count];
        if(v<lo||v>hi)throw new ArgumentOutOfRangeException(name,$"取值范围为 {lo} … {hi}");
        inputs.Add(new(name,v,lo,hi,choices,hex));return v;
    }
    int I(string name,int seed,int lo=0,int hi=255,bool hex=false)=>(int)Param(name,seed,lo,hi,null,hex);
    uint Word(string name,uint seed)=>(uint)Param(name,seed,0,uint.MaxValue,null,true);
    int Pick(string name,int def,params string[] options)=>(int)Param(name,def,0,options.Length-1,options);
    int Bit(string name,int seed)=>Pick(name,seed,"0","1");
    void Step(string part,string how,object value)=>rows.Add(new(part,how,Convert.ToString(value,CultureInfo.InvariantCulture)!));
    void Ask(string question,long correct,string why,string u="")
    {request=question;answer=correct;reason=why;unit=u;}
    void Confirm(bool ok)
    {
        if(!ok)throw new InvalidDataException($"实验 {topic.Id} 的独立核对失败，参数为 {string.Join(",",inputs.Select(q=>q.Display))}");
        assertions++;
    }
    static string Bits(long x,int n=8)=>Convert.ToString(x&((1L<<n)-1),2).PadLeft(n,'0');
    static string H(long x,int digits=8)=>"0x"+x.ToString("X"+digits);
    static long Ceil(long x,long div)=>(x+div-1)/div;
    static int B(bool x)=>x?1:0;
    static long Signed(long x,int bits)=>((x&((1L<<bits)-1))^(1L<<(bits-1)))-(1L<<(bits-1));
    static string F(double x)=>x.ToString("0.####",CultureInfo.InvariantCulture);
}

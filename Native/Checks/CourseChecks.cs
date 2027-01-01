using ChipLab.Course;
using System.Security.Cryptography;
using System.Text.Json;

static class CourseChecks
{
    static string Sha(string path)
    {
        using var s=File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(s));
    }
    static void Require(bool ok,string reason){if(!ok)throw new InvalidDataException(reason);}
    static bool Small(Knob[] k)=>k.Aggregate(1d,(a,q)=>a*(q.Max-q.Min+1))<=256;
    static IEnumerable<long[]> Vectors(LabRun sample)
    {
        var k=sample.Knobs;yield return sample.Values;
        if(Small(k)){
            IEnumerable<long[]> All(long[] v,int i){
                if(i==k.Length){yield return v;yield break;}
                for(long x=k[i].Min;x<=k[i].Max;x++){
                    long[] a=(long[])v.Clone();a[i]=x;
                    foreach(var b in All(a,i+1))yield return b;
                }
            }
            foreach(var v in All(sample.Values,0))yield return v;
        }else{
            yield return k.Select(q=>q.Min).ToArray();yield return k.Select(q=>q.Max).ToArray();
            for(int i=0;i<k.Length;i++){
                var terms=k[i].Max-k[i].Min<9
                    ?Enumerable.Range(0,(int)(k[i].Max-k[i].Min)+1).Select(x=>k[i].Min+x)
                    :new long[]{k[i].Min,k[i].Max,(k[i].Min+k[i].Max)/2,0,1,127,255,32768,65535};
                foreach(long value in terms.Where(v=>v>=k[i].Min&&v<=k[i].Max)){
                    var a=sample.Values;a[i]=value;yield return a;
                }
            }
        }
    }
    public static void Run(string[] args)
    {
        const string src="Evidence/course.json";
        var b=Workbook.Load(src);
        Require(b.Builder==Sha("../tools/course_source.py"),"rebuild course index");
        foreach(var file in b.Manifest)Require(Sha("Course/"+file.Key)==file.Value,file.Key);
        var h=JsonDocument.Parse(File.ReadAllBytes("Evidence/course-verilog.json")).RootElement;
        foreach(var (name,path) in new[]{("source","Course/lesson_vectors.sv"),("builder","../tools/course_vectors.py"),("trace","../verification/course-icarus.log")})
            Require(h.GetProperty(name).GetString()==Sha(path),"rebuild HDL set "+path);
        int content=0;
        foreach(var deck in b.Decks){
            int count=0;
            for(int p=1;p<=deck.Pages;p++){
                bool tech=b.Search(deck.Code,p,"").Any();string? note=b.OtherPage(deck.Code,p);
                Require(tech^(note!=null),deck.Code+" p."+p);
                if(tech)count++;
            }
            Require(count==deck.Content&&deck.Topics==b.Search(deck.Code,0,"").Count(),"coverage "+deck.Code);
            content+=count;
        }
        Require(content==b.Content&&b.Search("",0,"1101").Count()>=2,"page index");
        Require(LabRun.Number("0x80000000",out var v)&&v==2147483648&&LabRun.Number("−0b101",out v)&&v==-5&&
                !LabRun.Number("12x",out _)&&!LabRun.Number("0xFFF_FF",out _),"integer answer parser");
        int topics=0,runs=0,asserts=0,live=0,fully=0;
        List<object> fields=[];Dictionary<string,string> errors=[];
        foreach(var t in b.Topics.Where(t=>args.Length==0||args.Contains(t.Id))){
            string phase="default";
            try{
                var seed=LabModel.Run(t);topics++;
                int n=0,tests=0;
                foreach(var vector in Vectors(seed).DistinctBy(a=>string.Join(',',a))){
                    phase=string.Join('/',vector);var q=LabModel.Run(t,vector);
                    Require(q.Values.SequenceEqual(vector)&&q.Rows.Length>1&&q.Rows.All(k=>k.Part.Length>0&&k.How.Length>0),"steps or bounds");
                    Require(LabRun.Number(q.Answer.ToString(),out var x)&&x==q.Answer,"answer round trip");
                    n++;runs++;asserts+=q.Checks;tests+=q.Checks;if(q.Circuit!=null)live++;
                }
                if(Small(seed.Knobs))fully++;
                fields.Add(new{t.Id,t.Model,t.Jump,runs=n,assertions=tests,exhaustive=Small(seed.Knobs),seed.Precision,seed.Answer,
                    chip=seed.Circuit?.Machine.ToString()});
            }catch(Exception ex){errors.Add(t.Id,$"{phase} · {ex.Message} @ {ex.StackTrace?.Split('\n').FirstOrDefault(x=>x.Contains("Course\\"))}");}
        }
        foreach(var failure in errors)Console.WriteLine($"FAIL {failure.Key} {failure.Value}");
        Require(errors.Count==0&&runs>0,$"{errors.Count} failed topics out of {b.Topics.Length}");
        Console.WriteLine($"PASS {b.Decks.Length} files, {b.Pages} pages, {content} linked, {topics} topics, {runs} sets incl. {live} with circuit data, {fully} fully enumerated, {asserts} checks.");
        if(args.Length==0){
            var files=Directory.GetFiles("Course","*.cs").Select(x=>x.Replace('\\','/'))
                .Concat(new[]{"Checks/CourseChecks.cs","Evidence/course-verilog.json",src,"../verification/课程知识点覆盖矩阵.md","../verification/课程逐页索引.csv"})
                .Concat(Directory.GetFiles("Engine","*.cs").Select(x=>x.Replace('\\','/'))).Order(StringComparer.Ordinal).ToDictionary(x=>x,Sha);
            var result=new{schema=1,result="PASS",topics,runs,live,fully,asserts,b.Pages,content,fields,files,
                limits="Coverage is per indexed page. Checks are model-specific numeric invariants and circuit executions, not a proof that all statements or exercises in the original lectures are reproduced."};
            File.WriteAllText("Evidence/course-checks.json",JsonSerializer.Serialize(result,new JsonSerializerOptions{WriteIndented=true}));
        }
    }
}

using System.Security.Cryptography;
using System.Text.Json;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ChipLab.Silicon;

/// <summary>
/// Ordered SAT requests and their exact, authenticated assertion text. Claims
/// and concrete satisfying assignments must stay separate in clients.
/// </summary>
public sealed record PropertyBook(string key,string rtl,string scope,int passed,int witnesses,PropertyBook.Section[] groups)
{
    public sealed record Pin(string name,int width,string bits,string hex,string unsigned){
        public uint Value=>Convert.ToUInt32(bits,2);
        public long Signed=>bits[0]=='0'?Value:(long)Value-(1L<<width);
        public string Formatted=>string.Join(" ",bits.Select((bit,i)=>(bit,i)).GroupBy(p=>(width-1-p.i)/4).Select(q=>new string(q.Select(s=>s.bit).ToArray())));
    }
    public sealed record Item(string id,string title,string test,int variables,int clauses,int line,int row,string statement,Pin[]? signals){
        public bool Example=>signals!=null;
        public string Target=>test.Split(' ')[0];
        public string Mark=>(Example?"WITNESS_":"VERIFY_")+id;
        public string Invocation=>"sat "+(Example?"-falsify":"-verify")+" -prove "+test;
        public string Result=>Example?"SAT proof finished - model found: FAIL!":"SAT proof finished - no model found: SUCCESS!";
    }
    public sealed record Section(string test,string title,string solver,string rev,double elapsed,string harness,string log,string proof,Item[] claims,Item[] models){
        public IEnumerable<Item> All=>claims.Concat(models);
    }
    static void Expect(bool condition,string message){
        if(!condition)throw new InvalidDataException("形式检查记录不符  "+message);
    }
    public static PropertyBook Load(string evidence,string key){
        string FileFor(string suffix)=>Path.Combine(evidence,key+"."+suffix+".json");
        using var doc=JsonDocument.Parse(File.ReadAllBytes(FileFor("validation")));
        var report=doc.RootElement;
        var bytes=File.ReadAllBytes(FileFor("contracts"));
        Expect(report.GetProperty("key").GetString()==key&&report.GetProperty("status").GetString()=="PASS"&&
            report.GetProperty("properties").GetString()==Convert.ToHexStringLower(SHA256.HashData(bytes)),key);
        var book=JsonSerializer.Deserialize<PropertyBook>(bytes)??throw new InvalidDataException("空的性质表");
        Expect(book.rtl==report.GetProperty("rtl").GetString()&&book.key==key&&!string.IsNullOrWhiteSpace(book.scope),"RTL");
        Expect(book.groups.Length>0&&book.passed==book.groups.Sum(g=>g.claims.Length)&&
            book.witnesses==book.groups.Sum(g=>g.models.Length)&&book.groups.DistinctBy(g=>g.test).Count()==book.groups.Length,key+" 数量");
        foreach(var g in book.groups){
            Expect(g.claims.Length>0&&g.claims.All(q=>!q.Example)&&g.models.Length>0&&g.models.All(q=>q.Example)&&
                g.All.DistinctBy(q=>q.id).Count()==g.All.Count()&&g.elapsed>0&&g.solver.StartsWith("Yosys ")&&
                g.harness.Length==64&&g.log.Length==64&&g.proof.Length==64,g.title);
            int previous=0;
            foreach(var q in g.All){
                Expect(q.variables>0&&q.clauses>0&&q.line>previous&&q.row>0&&q.statement.EndsWith(';')&&
                    Regex.IsMatch(q.test,@"^\w+ 0( -set \w+ \d+)*$")&&
                    Regex.IsMatch(q.statement,@"^assign\s+"+Regex.Escape(q.Target)+@"\b"),q.id);
                previous=q.line;
                if(q.signals is not {} pins)continue;
                Expect(pins.Length>0&&pins.DistinctBy(v=>v.name).Count()==pins.Length,q.id);
                foreach(var v in pins){
                    Expect(v.width is >=1 and <=32&&v.bits.Length==v.width&&v.bits.All(b=>b is '0' or '1')&&
                        v.hex==v.Value.ToString("X"+((v.width+3)/4),CultureInfo.InvariantCulture)&&
                        v.unsigned==v.Value.ToString(CultureInfo.InvariantCulture),q.id+" / "+v.name);
                }
            }
        }
        return book;
    }
    /// <summary>Read only a matching local asset, with line numbers relative to the solver file.</summary>
    public static string Extract(string path,Section group,Item selected,bool log){
        byte[] bytes=File.ReadAllBytes(path);
        Expect(Convert.ToHexStringLower(SHA256.HashData(bytes))==(log?group.log:group.harness),Path.GetFileName(path));
        var lines=System.Text.Encoding.UTF8.GetString(bytes).Replace("\r\n","\n").Split('\n');
        int start=(log?selected.line:selected.row)-1;
        Expect(start>=0&&start<lines.Length,selected.id);
        int first,last;
        if(log){
            first=start;
            int next=group.All.Where(z=>z.line>selected.line).Select(z=>z.line-1).DefaultIfEmpty(lines.Length).Min();
            last=Math.Min(next,lines.Length);
            Expect(lines[first]==selected.Mark&&lines[first..last].Any(s=>s.Contains(selected.Result)),selected.Mark);
        }else{
            int n=selected.statement.Count(c=>c=='\n')+1;
            Expect(start+n<=lines.Length&&string.Join("\n",lines[start..(start+n)]).Contains(selected.statement),selected.id);
            first=Math.Max(0,start-6);last=Math.Min(lines.Length,start+n+7);
        }
        return string.Join("\n",Enumerable.Range(first,last-first).Select(i=>
            (i==start?"▶ ":"  ")+(i+1).ToString().PadLeft(5)+"   "+lines[i]));
    }
}

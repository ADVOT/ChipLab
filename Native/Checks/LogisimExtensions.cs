using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ChipLab.Engine;
using ChipLab.Silicon;

static partial class Integrated
{
    // Record only nets crossing from the classroom core to our seven new sections.
    // No internal Q or D can be forced during the Java reference replay.
    public static void ExtensionVectors(string folder){
        var tests=ExtendedCases();
        var dir=Directory.CreateDirectory("../ASIC/benches/extended").FullName;
        foreach(var key in new[]{"corex","pipex"}){
            var c=Computer.Create(folder,key=="corex"?Mode.Single:Mode.Pipeline,tests[0].Image,extended:true);
            var f=c.F;var aux=f.SystemBus!;var plan=new Blueprint(f,key);
            int[] sections=aux.Modules.Select(x=>x.Id).ToArray();
            bool Inside(int k)=>k>=aux.First&&k<aux.End;
            var nodes=plan.Indices.Where(Inside).ToArray();
            if(nodes.Length!=aux.End-aux.First||nodes.Any(i=>!sections.Contains(f.Units[i].Owner)))
                throw new InvalidDataException("Boundary omits internal gates");
            IEnumerable<int> Loads(Cell cell)=>Enumerable.Range(0,cell.Design.InputCount).Select(cell.Input);
            var checks=nodes.Select(i=>f.Units[i].Y).ToArray();
            var outputs=checks.ToHashSet();
            var external=nodes.SelectMany(i=>Loads(f.Units[i])).Where(n=>n>1&&!outputs.Contains(n)).Distinct().Order().ToArray();
            var observed=plan.Indices.Where(i=>!Inside(i)).SelectMany(i=>Loads(f.Units[i])).Concat(plan.Outputs)
                .Concat(aux.Outputs.Values.SelectMany(x=>x)).Where(outputs.Contains).Distinct().Order().ToArray();
            var named=new Dictionary<int,string>();
            void Bus(string name,int[] bits){foreach(var (bit,n) in bits.Index())if(n>1)named.TryAdd(n,name+(bits.Length==1?"":$"[{bit}]"));}
            Bus("clk",[f.Source.Clk]);Bus("rst",[f.Source.Rst]);
            foreach(var (n,b) in aux.Wires)Bus(n,b);
            foreach(var port in plan.Ports)Bus(port.Name,port.Bits);
            foreach(var i in external.Where(n=>!named.ContainsKey(n))){
                var driver=f.Drivers[i];
                if(driver>=0)named.TryAdd(i,f.Owner(driver).Name+"."+f.Units[driver].Lane);
            }
            if(!external.Contains(f.Source.Rst)||!external.Contains(f.Source.Clk)||checks.Length!=outputs.Count)
                throw new InvalidDataException("Clock/reset or fan-in conflict");
            var meta=new{key,sections,external,checks,observed,named,clk=f.Source.Clk,rst=f.Source.Rst};
            File.WriteAllText(Path.Combine(dir,key+".boundary.json"),JsonSerializer.Serialize(meta),new UTF8Encoding(false));
            using var gz=new GZipStream(File.Create(Path.Combine(dir,key+".edges.gz")),CompressionLevel.Optimal);
            using var w=new StreamWriter(gz,new UTF8Encoding(false)){NewLine="\n"};
            int vectors=0;
            foreach(var (id,p) in tests.Index()){
                c.Load(p.Image);
                while(!c.End){
                    if(c.Cycle>550||f.High||f.Values[f.Source.Rst]!=0)throw new InvalidDataException("Not a stable pre-edge");
                    w.Write(id);w.Write(' ');w.Write(c.Cycle);w.Write(' ');
                    foreach(int n in external)w.Write((char)('0'+f.Values[n]));
                    w.Write(' ');
                    foreach(int n in checks)w.Write((char)('0'+f.Values[n]));
                    w.WriteLine();
                    c.Tick();vectors++;
                }
            }
            Console.WriteLine($"{key}: {external.Length} boundary bits, {observed.Length} exported bits, {checks.Length} internal gates, {vectors} observations");
        }
    }
}

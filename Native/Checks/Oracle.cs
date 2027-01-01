using ChipLab.Engine;
using System.IO.Compression;
using System.Text;

static class Oracle
{
    record Tap(string Key,int[] Bus,Part Part,int Port);
    static string Text(BinaryReader reader)=>Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadInt32()));
    public static int Compare(Mode mode,string folder,bool verbose=false,string? wired=null){
        string id=mode switch {Mode.Single=>"cpu",Mode.Pipeline=>"pipe",_=>"cache"};
        var f=new Fabric(new Synthesis(new Netlist(folder,mode,MemoryPath.Original)));
        var evidence=new ChannelEvidence(f);
        bool drawing=wired!=null;
        if(drawing&&mode!=Mode.Pipeline)throw new ArgumentException("Expected a pipeline trace");
        var parts=drawing?f.Source.Blocks.Where(b=>b.File==f.Cpu.File).SelectMany(b=>b.Drawn())
              .Where(p=>p.Name!="Text").ToDictionary(t=>t.SheetPath()):f.Source.Parts.ToDictionary(t=>t.Path);
        string trace=drawing?Path.Combine(wired!,"wired.trace.gz"):"Checks/"+id+".trace.gz";
        using var zip=new GZipStream(File.OpenRead(trace),CompressionMode.Decompress);
        using var reader=new BinaryReader(new BufferedStream(zip,65536));
        if(Text(reader)!="ChipLab/Logisim/2")throw new InvalidDataException("reference version");
        var file=drawing?f.Cpu.SheetFile():(mode==Mode.Cache?f.Cache:f.Cpu).File;
        if(!string.Equals(Text(reader),file.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("trace source digest");
        string root=Text(reader);
        if(root!=(mode==Mode.Cache?f.Cache:f.Cpu).Name)throw new InvalidDataException("reference top");
        int runs=reader.ReadInt32(),count=reader.ReadInt32(),frames=0;
        Tap[] taps=new Tap[count];
        for(int i=0;i<count;i++){
            string key=Text(reader);int pos=key.LastIndexOf(':');
            var part=parts[key[..pos]];int k=int.Parse(key[(pos+1)..]);
            var bus=part.Port(k);
            if(reader.ReadInt32()!=bus.Length)throw new InvalidDataException("width "+key);
            taps[i]=new(key,bus,part,k);
        }
        long observed=0,unknown=0,totalError=0;int failed=0,wrong=0;
        var differences=new Dictionary<string,int>();
        var unknownKeys=new Dictionary<string,int>();
        for(int run=0;run<runs;run++){
            string title=Text(reader);
            int n=reader.ReadInt32();var data=new uint[reader.ReadInt32()];
            for(int i=0;i<data.Length;i++)data[i]=reader.ReadUInt32();
            if(mode==Mode.Cache)f.Reset();else f.Program(data);
            int mismatchClocks=0;
            for(int clk=0;clk<n;clk++){
                if(mode==Mode.Cache)f.SetCacheRequest(data[3*clk+1],data[3*clk]==1,data[3*clk]==2,data[3*clk+2]);
                evidence.Observe(f);
                int bad=0;
                foreach(var t in taps){
                    uint expected=reader.ReadUInt32(),known=reader.ReadUInt32(),err=reader.ReadUInt32();
                    uint actual=f.Word(t.Bus);
                    int knownBits=System.Numerics.BitOperations.PopCount(known);
                    observed+=knownBits;unknown+=t.Bus.Length-knownBits;totalError+=System.Numerics.BitOperations.PopCount(err);
                    if(knownBits<t.Bus.Length)unknownKeys[t.Key]=unknownKeys.GetValueOrDefault(t.Key)+1;
                    if(((expected^actual)&known)==0)continue;
                    if(verbose&&mismatchClocks==0&&bad<10)Console.WriteLine($"{id} {title} C{clk+1} {t.Key} {t.Part.Label} LOG={expected:X} CMOS={actual:X} mask={known:X}");
                    differences[t.Key]=differences.GetValueOrDefault(t.Key)+1;
                    bad++;
                }
                if(bad>0){mismatchClocks++;wrong+=bad;}
                frames++;f.Rising();
            }
            if(verbose)Console.WriteLine($" {id} {title,-15} clocks {n,2}, mismatched {mismatchClocks}");
            failed+=mismatchClocks;
        }
        if(reader.BaseStream.ReadByte()!=-1)throw new InvalidDataException("reference length");
        foreach(var entry in differences.OrderByDescending(v=>v.Value).Take(8))Console.WriteLine($" {entry.Value} differences at {entry.Key}");
        if(verbose)foreach(var entry in unknownKeys.OrderByDescending(v=>v.Value).Take(5))Console.WriteLine($" {entry.Value} X at {entry.Key}");
        Console.WriteLine($"{(failed==0&&totalError==0?"PASS":"CHECK")} original Logisim vs. {id} CMOS: {frames} clocks × {count} terminal buses, {observed} known bit observations, X={unknown}, E={totalError}; {wrong} mismatched port samples on {failed} clocks.");
        if(failed==0&&totalError==0){
            var report=DeviceAudit.CheckAll(f,evidence);
            Console.WriteLine($"AUDIT {id} {report.Switches:N0} MOS · {report.BoundDevices:N0} terminal maps · {report.ObservedOnAndOff:N0} channels in both states in the reference runs");
            string evidenceDir=wired??"Evidence";
            if(drawing)id="wired";
            Directory.CreateDirectory(evidenceDir);
            string traceHash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(trace)));
            var detail=new ReferenceReport(report.Topology,file.Sha256,traceHash,runs,frames,count,observed,unknown-totalError,totalError,wrong,failed);
            File.WriteAllText(evidenceDir+"/"+id+".reference.json",System.Text.Json.JsonSerializer.Serialize(detail,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
            evidence.Save(evidenceDir+"/"+id+".coverage.gz",f);
            File.WriteAllText(evidenceDir+"/"+id+".audit.json",System.Text.Json.JsonSerializer.Serialize(report,new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
        }
        return failed+(totalError>0?1:0);
    }
}

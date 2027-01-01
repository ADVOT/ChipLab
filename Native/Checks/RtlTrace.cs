using ChipLab.Engine;
using ChipLab.Silicon;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

static partial class RtlExport
{
    sealed record Row(string Key,int[] Bits);
    static string ReadString(BinaryReader r)=>Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
    static string HexBits(int[] pins,byte[] values){
        var chars=new char[(pins.Length+3)/4];
        for(int j=0;j<chars.Length;j++){
            int n=0;
            for(int i=0;i<4&&4*j+i<pins.Length;i++)n|=values[pins[4*j+i]]<<i;
            chars[chars.Length-1-j]="0123456789abcdef"[n];
        }
        return new string(chars);
    }
    static void Vectors(Blueprint p)
    {
        var f=p.F;string dir=Out(p.Id),path=$"Checks/{p.Id}.trace.gz";
        using var input=new BinaryReader(new BufferedStream(new GZipStream(File.OpenRead(path),CompressionMode.Decompress)));
        if(ReadString(input)!="ChipLab/Logisim/2"||!string.Equals(ReadString(input),p.Root.File.Sha256,StringComparison.OrdinalIgnoreCase)
            ||ReadString(input)!=p.Root.Name)throw new InvalidDataException("Logisim capture is not from the selected circuit");
        int runs=input.ReadInt32(),tapCount=input.ReadInt32();
        var names=f.Source.Parts.ToDictionary(q=>q.Path);
        var taps=new List<Row>();
        var valid=p.LiveNodes.ToHashSet();
        for(int j=0;j<tapCount;j++){
            string key=ReadString(input);int cut=key.LastIndexOf(':');
            var bus=names[key[..cut]].Port(int.Parse(key[(cut+1)..]));
            if(bus.Length!=input.ReadInt32())throw new InvalidDataException(key);
            taps.Add(new(key,bus));
        }
        // Canonicalize aliases, preserving X masks. Compare one value per distinct
        // electrical bit instead of counting the same signal at every terminal.
        int[] probes=taps.SelectMany(t=>t.Bits).Where(valid.Contains).Distinct().Order().ToArray();
        int[] outputs=p.Outputs;
        var val=new byte[f.Values.Length];var mask=new byte[val.Length];
        var labels=new List<(string Name,int Frames,uint[] Data)>();
        using var all=new StreamWriter(Path.Combine(dir,"logisim.hex"),false,Utf);
        using var ports=new StreamWriter(Path.Combine(dir,"logisim-ports.hex"),false,Utf);
        all.NewLine=ports.NewLine="\n";
        long compared=0,exposed=0;
        for(int i=0;i<runs;i++){
            string name=ReadString(input);int n=input.ReadInt32();
            var data=new uint[input.ReadInt32()];for(int j=0;j<data.Length;j++)data[j]=input.ReadUInt32();
            labels.Add((name,n,data));
            for(int t=0;t<n;t++){
                Array.Clear(val);Array.Clear(mask);
                foreach(var row in taps){
                    uint v=input.ReadUInt32(),known=input.ReadUInt32(),err=input.ReadUInt32();
                    if(err!=0)throw new InvalidDataException(row.Key+" error mask");
                    foreach(var (bit,id) in row.Bits.Index()){
                        if((known>>bit&1u)==0)continue;
                        byte level=(byte)(v>>bit&1u);
                        if(mask[id]!=0&&val[id]!=level)throw new InvalidDataException("Inconsistent Logisim alias "+row.Key);
                        val[id]=level;mask[id]=1;
                    }
                }
                if(p.Processor){
                    // The external write/read ports probe the explicitly inserted
                    // board adapter and are zero in the unmodified local-DM trace.
                    foreach(string name2 in new[]{"mem_read","mem_write"}){
                        int id=p.Ports.Single(port=>port.Name==name2).Bits[0];mask[id]=0;
                    }
                }
                all.WriteLine(HexBits(probes,val)+" "+HexBits(probes,mask));
                ports.WriteLine(HexBits(outputs,val)+" "+HexBits(outputs,mask));
                compared+=probes.Sum(id=>mask[id]);exposed+=outputs.Sum(id=>mask[id]);
            }
        }
        if(input.BaseStream.ReadByte()!=-1)throw new InvalidDataException("trailing records");
        var stats=new {source=p.Root.File.Original,sha256=p.Root.File.Sha256,captureSha=Hash(path),
            frames=labels.Sum(e=>e.Frames),uniqueBits=probes.Length,known=compared,excluded=labels.Sum(e=>e.Frames)*(long)probes.Length-compared,
            knownPorts=exposed,portWidth=outputs.Length,probes,outputs};
        File.WriteAllText(Path.Combine(dir,"trace.json"),JsonSerializer.Serialize(stats),Utf);
        Console.WriteLine($"Logisim oracle {p.Id}: {stats.frames} frames / {compared} known unique bit samples, {exposed} port bit samples.");
        TraceBench(p,probes,labels,false);TraceBench(p,outputs,labels,true);
    }

    static void TraceBench(Blueprint p,int[] signals,List<(string Name,int Frames,uint[] Data)> labels,bool atPorts)
    {
        string suffix=atPorts?"-ports":"";
        using var w=new StreamWriter(Path.Combine(Out(p.Id),"trace"+suffix+".sv"),false,Utf){NewLine="\n"};
        w.WriteLine("`timescale 1ns/1ps\n`default_nettype none\nmodule check_logisim;");
        foreach(var a in p.Ports){
            var driven=a.Name.StartsWith("bank")||a.Output;
            w.WriteLine($"  {(driven?"wire":"reg")} {Bus(a.Bits.Length)}{a.Name}{(driven?"":"=0")};");
        }
        w.WriteLine($"  {p.Top} dut(.*);");
        if(!p.Processor)w.WriteLine("  chiplab_memory backing(.*);");
        else w.WriteLine("  reg [1023:0] image_bits;");
        w.WriteLine($"  localparam integer W={signals.Length};");
        w.WriteLine("  reg [W-1:0] golden,mask;\n  integer fd,rc,frame,i,j,bad,ones;");
        if(atPorts)w.WriteLine("  wire [W-1:0] probe="+Join(p.Ports.Where(x=>x.Output).Select(q=>q.Name))+";");
        else{
            w.WriteLine("  wire [W-1:0] probe;");
            for(int j=0;j<signals.Length;j+=64){
                var chunk=signals.Skip(j).Take(64).Select(n=>"dut.n"+n).ToArray();
                w.WriteLine($"  assign probe[{j+chunk.Length-1}:{j}]="+Join(chunk)+";");
            }
        }
        w.WriteLine("  task automatic sample;\n    begin #4;");
        w.WriteLine("""
              rc=$fscanf(fd,"%h %h",golden,mask);
              if(rc!=2) $fatal(1,"Trace ended at %d",frame);
              if((probe & mask) !== (golden & mask)) begin
                bad=0;
                for(j=0;j<W;j=j+1) if(mask[j] && probe[j]!==golden[j]) begin
                  if(bad<12) $display("Mismatch frame=%0d index=%0d expected=%b actual=%b",frame,j,golden[j],probe[j]);
                  bad=bad+1;
                end
                $fatal(1,"Mismatches %0d",bad);
              end
              ones=ones+$countones(mask);
              frame=frame+1; clk=1; #4; clk=0; #3;
            end
          endtask
          initial begin
        """);
        w.WriteLine($"    fd=$fopen(\"logisim{suffix}.hex\",\"r\"); if(!fd) $fatal(1,\"missing Logisim oracle\"); frame=0; ones=0; #2;");
        foreach(var (name,n,data) in labels){
            w.WriteLine("    // "+name);
            w.WriteLine("    rst=1; #3;");
            if(p.Processor){
                w.WriteLine($"    image_bits=1024'h{string.Concat(data.Reverse().Select(v=>v.ToString("x8")))};");
                w.WriteLine("    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end");
                w.WriteLine($"    im_load=0; im_serial=0; #3; rst=0; repeat({n}) sample();");
            }else{
                w.WriteLine("    rst=0;");
                for(int k=0;k<n;k++)w.WriteLine($"    mem_read={(data[k*3]==1?1:0)}; mem_write={(data[k*3]==2?1:0)}; addr_word=10'h{data[k*3+1]>>2:X}; wr_data=32'h{data[k*3+2]:X8}; sample();");
            }
        }
        w.WriteLine($"    $display(\"PASS Logisim {p.Id}{suffix} cycles=%0d known_bits=%0d mismatches=0\",frame,ones); $finish;");
        w.WriteLine("  end\nendmodule\n`default_nettype wire");
    }
}

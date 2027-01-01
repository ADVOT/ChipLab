using ChipLab.Engine;
using System.Security.Cryptography;
using System.Text.Json;
using System.Globalization;
using System.IO.Compression;

static partial class Integrated
{
    sealed class StressPins:IDisposable{
        readonly int[] external,checks;
        readonly StreamWriter writer;
        public StressPins(string key){
            using var map=JsonDocument.Parse(File.ReadAllBytes($"../ASIC/benches/extended/{key}.boundary.json"));
            int[] Wires(string name)=>map.RootElement.GetProperty(name).EnumerateArray().Select(p=>p.GetInt32()).ToArray();
            external=Wires("external");checks=Wires("checks");
            var zip=new GZipStream(File.Create($"../ASIC/benches/stress/{key}.edges.gz"),CompressionLevel.Optimal);
            writer=new(zip,new System.Text.UTF8Encoding(false)){NewLine="\n"};
        }
        public void Record(int id,int cycle,Fabric f){
            writer.Write(id);writer.Write(' ');writer.Write(cycle);writer.Write(' ');
            foreach(int wire in external)writer.Write((char)('0'+f.Values[wire]));
            writer.Write(' ');
            foreach(int wire in checks)writer.Write((char)('0'+f.Values[wire]));
            writer.WriteLine();
        }
        public void Dispose()=>writer.Dispose();
    }
    // Python scores raw opcodes. This independently clocks the imported circuits
    // and records the public pins expected by the second HDL simulator.
    public static void Stress(string folder){
        const string root="../ASIC/benches/stress/";
        using var f=File.OpenText(root+"stress.hex");
        using var pins=new StreamWriter(root+"cycles.hex",false,new System.Text.UTF8Encoding(false)){NewLine="\n"};
        uint[] Row(int length){
            var line=(f.ReadLine()??throw new EndOfStreamException()).Split(' ');
            if(line.Length!=length)throw new InvalidDataException($"bad row {line.Length}/{length}");
            return line.Select(x=>uint.Parse(x,NumberStyles.HexNumber)).ToArray();
        }
        int tests=(int)Row(1)[0],retired=0,events=0,accesses=0,hits=0;
        var systems=new Computer?[2];
        using var single=new StressPins("corex");using var pipeline=new StressPins("pipex");
        var totals=new int[2];var holds=new int[2];var interrupts=new int[2];var traces=new List<int[]>();
        for(int id=0;id<tests;id++){
            var x=Row(12);Equal(x[0],(uint)id,"sequence");
            int n=(int)x[1],h=(int)x[2];
            var image=Row(64);
            var expected=Enumerable.Range(0,(int)x[9]).Select(_=>Row(34)).ToArray();
            var traps=Enumerable.Range(0,(int)x[10]).Select(_=>Row(5)).ToArray();
            var bus=Enumerable.Range(0,(int)x[11]).Select(_=>Row(5)).ToArray();
            var ram=Row(1024);var cp=Row(11);
            var entries=Enumerable.Range(0,8).Select(_=>Row(3)).ToArray();
            var lines=new List<Listing>();
            for(int k=0;k<n+h;k++){
                uint pc=(k<n?Asm.Base+4u*(uint)k:Asm.Kernel+4u*(uint)(k-n));
                var word=image[k<n?k:k-n+32];lines.Add(new(pc,word,Asm.Disassemble(word,pc,true),"",k+1));
            }
            var program=new Image32("",lines.ToArray()){
                Extended=true,MainCount=n,WaitStates=x[3],InterruptAfter=x[4],IrqMask=x[5]
            };
            if(!program.Words.SequenceEqual(image))throw new InvalidDataException("image padding");
            var clocks=new int[2];
            for(int which=0;which<2;which++){
                var c=systems[which]??=Computer.Create(folder,which==0?Mode.Single:Mode.Pipeline,program,extended:true);
                c.Load(program);var m=c.F;
                int na=0,nf=0,nh=0;
                uint S(string key)=>m.Sys(key);
                string tag=$"fixture {id} {c.Mode}";
                var timeline=new System.Text.StringBuilder();
                while(!c.End){
                    int cycle=c.Cycle;
                    if(cycle>2500)throw new InvalidDataException(tag+" does not terminate");
                    if((x[6]>>((cycle-1)&31)&1)!=0)c.Schedule(cycle,new(0,true));
                    var wb=c.Slots[4];var req=c.Memory;int nr=c.Retired;
                    string step=$"{tag} C{cycle}";
                    if(c.Held){
                        if(c.Writing||c.Committing||req.Active)throw new InvalidDataException(step+" held side-effect");
                        holds[which]++;
                    }
                    if(req.Active){
                        var b=bus[na++];
                        Equal(req.Writing?1u:0,b[0],step+" write");
                        Equal(S("vaddr"),b[1],step+" va");Equal(req.Address,b[2],step+" pa");
                        Equal(req.Writing?req.Data:c.OutData,b[3],step+" data");
                        Equal(c.Hit?1u:0,b[4],step+" hit");if(c.Hit)nh++;
                    }
                    uint[] sample=[m.Pc,m.Instruction,S("wb_pc"),S("wb_ir"),S("wb_valid"),S("wb_we"),S("wb_rd"),S("wb_data"),
                        S("bus_hold"),S("exception"),S("interrupt"),req.Writing?1u:0,req.Reading?1u:0,req.Address>>2,
                        S("tlb_hit"),S("exc_code"),S("epc"),S("badvaddr"),S("status")>>16&1,S("exl")];
                    timeline.Append(string.Join(' ',sample.Select(v=>v.ToString("x")))).Append('\n');
                    (which==0?single:pipeline).Record(id,cycle,m);
                    var edge=c.Tick()!;var action=edge.SystemEvent!.Value;
                    if(edge.Committed){
                        var row=expected[nr];
                        Equal(wb.Pc,row[0],step+" pc");Equal(wb.Ir,row[1],step+" ir");
                        for(int j=0;j<32;j++)Equal(m.Gpr(j),row[j+2],step+" r"+j);
                    }
                    if(action.Interrupt||action.Exception){
                        var fault=traps[nf++];
                        if(action.Interrupt)interrupts[which]++;
                        Equal(action.Interrupt?1u:0,fault[0]==0?1u:0,step+" classification");
                        Equal(S("exc_code"),fault[0],step+" code");
                        if(!action.Interrupt)Equal(action.Pc,fault[1],step+" fault pc");
                        Equal(S("epc"),fault[2],step+" epc");Equal(m.Pc,fault[3],step+" vector");
                        Equal(S("badvaddr"),fault[4],step+" badvaddr");Equal(S("exl"),1,step+" exl");
                    }
                }
                if(na!=bus.Length||nf!=traps.Length||c.Retired!=expected.Length)throw new InvalidDataException(tag+" unmatched events");
                Equal(c.Total,(uint)na,tag+" counter");Equal(c.Hits,(uint)nh,tag+" hits");
                for(uint k=0;k<1024;k++)Equal(m.RamWord(k*4),ram[k],tag+" RAM "+k);
                string[] keyNames=["index","entry_lo","badvaddr","entry_hi","status","cause","epc"];
                for(int k=0;k<keyNames.Length;k++)Equal(S(keyNames[k]),cp[k],tag+" "+keyNames[k]);
                for(int k=0;k<4;k++)Equal(m.Values[m.SystemBus!["tlb_lru"][k]],cp[7+k],tag+" TLB LRU "+k);
                for(int k=0;k<8;k++){
                    var slot=m.SystemBus!["slot"+k];var t=entries[k];
                    Equal(m.Values[slot[39]],t[0],tag+" present "+k);
                    Equal(m.Word(slot[..32]),t[1],tag+" vpn "+k);
                    Equal(m.Word(slot[32..35])|m.Word(slot[35..39])<<8,t[2],tag+" pfn "+k);
                }
                var count=m.ClockCount;
                if(x[7+which]!=0)Equal((uint)count,x[7+which],tag+" clocks");
                clocks[which]=count;totals[which]+=count;
                pins.WriteLine($"{id:x} {which:x} {count:x}");pins.Write(timeline.ToString());
                if(which==0)hits+=nh;
            }
            traces.Add(clocks);retired+=expected.Length;events+=traps.Length;accesses+=bus.Length;
            if(id%50==49)Console.WriteLine($"Scored {id+1} programs in both modes, {retired} commits each.");
        }
        pins.Close();single.Dispose();pipeline.Dispose();if(f.ReadLine()!=null)throw new InvalidDataException("trailing input");
        if(interrupts[0]!=interrupts[1])throw new InvalidDataException("IRQ count");
        string Hash(string name)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(root+name)));
        var report=new{result="PASS",tests,retired,events,accesses,hits,ramWords=1024*tests,totals,holds,interrupts,traces,
            sheets=new[]{Hash("corex.edges.gz"),Hash("pipex.edges.gz")},stimulus=Hash("stress.hex"),timeline=Hash("cycles.hex"),suite=Hash("suite.json")};
        File.WriteAllText("Evidence/stress.json",JsonSerializer.Serialize(report));
        Console.WriteLine($"PASS single and pipeline {totals[0]}/{totals[1]} clocks, {retired} commits, {events} traps, {accesses} accesses, {hits} hits, {holds[0]}/{holds[1]} bus holds");
    }
}

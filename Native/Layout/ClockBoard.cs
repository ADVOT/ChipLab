using ChipLab.Engine;
namespace ChipLab.Silicon;

// The board is a pin-level driver. It may replay external stimuli and program
// bits, but never imports Q values, bus responses, or decoded control signals
// from the teaching engine. The latter is a cross-check and source of names.
public sealed class ClockBoard:IHardwareClock
{
    public sealed class Socket
    {
        public readonly ClockDie Chip;
        public readonly PhysicalState Map;
        public readonly string Key;
        public readonly int Bank;
        public readonly (int Physical,int Teaching)[] Tests;
        public Socket(Fabric f,Die d,int bank){
            Chip=new(d);Map=new(d,f,bank);Key=d.Key;Bank=bank;
            var tests=new Dictionary<int,int>();
            foreach(var p in Map.Plan.Ports){
                for(int i=0;i<p.Bits.Length;i++)if(p.Bits[i]>=0)tests[d.Header.Ports[p.At(i)]]=p.Bits[i];
            }
            for(int i=0;i<Chip.Image.Length;i++)if(Map.ProgramIndex[Chip.Image[i].Cell]!=i)
                throw new InvalidDataException("装载链和指令字对应关系不符");
            foreach(var c in d.Chips){
                if(Map.UnitOf[c.Index]<0||c.Name.StartsWith('E')||c.M.OutPins.Length!=1)continue;
                int net=c.Nets[c.M.OutPins[0]];
                if(net>=0)tests[net]=f.Units[Map.UnitOf[c.Index]].Y;
            }
            Tests=tests.Select(p=>(p.Key,p.Value)).ToArray();
        }
        public string Tag=>Key=="bank"?Key+Bank:Key;
        public void Verify(Fabric f,byte[] data){
            var v=Chip.V;
            if(Chip.High!=f.High)throw new InvalidDataException("CLK");
            void Mismatch(int n,int w,int expected,string field){
                throw new InvalidDataException($"C{f.ClockCount+1} {Tag} {field} 物理 {Chip.Die.Nets[n]} = {v[n]}，教学 N{w} = {expected}");
            }
            foreach(ref readonly var t in Tests.AsSpan())
                if(v[t.Physical]!=f.Values[t.Teaching])Mismatch(t.Physical,t.Teaching,f.Values[t.Teaching],"组合或端口");
            foreach(ref readonly var q in Chip.Storage.AsSpan()){
                int wire=Map.Qwire[q.Cell];
                if(v[q.Q]!=f.Values[wire])Mismatch(q.Q,wire,f.Values[wire],"Q");
                int want=q.ResetN==1?f.Values[wire]:f.Preview[wire];
                if(v[q.D]!=want)Mismatch(q.D,wire,want,"D");
                if(v[q.Clk]!=v[Map.ClockPort]||v[q.ResetN]!=1)throw new InvalidDataException("控制线失配");
                data[wire]=v[q.D];
            }
        }
    }
    public readonly Socket[] Sockets;
    public readonly bool OneDie;
    public readonly Fabric Fabric;
    public ClockDie? Processor{get;}
    public ClockDie? Cache{get;}
    public ClockDie[] Banks{get;}
    public int Ticks=>history.Count;
    public int OnCount=>Sockets.Sum(t=>t.Chip.Storage.Length);
    public int TiedOff=>unused.Length;
    public int DetachedReadBits=>readHistory.Length;
    readonly Cell[] readHistory;
    public long Comparisons{get;private set;}
    public long Samples{get;private set;}
    public long ChangedQ{get;private set;}
    public int LastSwitches=>Ticks==0?0:history[^1].Sum(a=>a.Length);
    public int VerifiedFrames{get;private set;}
    public readonly ClockDie[] Dies;
    readonly byte[] sampled;
    readonly int[] unused;
    readonly List<int[][]> history=[];
    public ClockBoard(Fabric f,bool oneDie,Func<string,Die> resolve){
        Fabric=f;OneDie=oneDie;
        var sockets=new List<Socket>();
        ClockDie Add(Die d,int bank=0){
            var s=new Socket(f,d,bank);sockets.Add(s);return s.Chip;
        }
        if(oneDie){
            if(!f.Source.Extended||f.Source.Memory!=MemoryPath.Linked||f.Source.Mode==Mode.Cache)
                throw new ArgumentException("整片硬件仅适用于联机系统核");
            Processor=Add(resolve(f.Source.Mode==Mode.Single?"mx1":"mx5"));
            Banks=[];
        }else{
            if(f.Source.Mode!=Mode.Cache)Processor=Add(resolve(Blueprint.Key(f)));
            Cache=Add(resolve("cache"));
            var d=resolve("bank");
            Banks=Enumerable.Range(0,4).Select(i=>Add(d,i)).ToArray();
        }
        Sockets=sockets.ToArray();
        Dies=Sockets.Select(s=>s.Chip).ToArray();
        sampled=new byte[f.Values.Length];
        var bound=new HashSet<int>();
        foreach(var socket in Sockets)foreach(var q in socket.Chip.Storage)
            if(!bound.Add(socket.Map.Qwire[q.Cell]))throw new InvalidDataException("存储映射重叠");
        (unused,readHistory)=ClassifyOmissions(f,oneDie?Sockets[0].Map.Plan:null,bound);
    }
    // The integrated package has no private DM. Prove that the only dynamic
    // reference flops outside its netlist are the five retained read-address
    // bits of the original Logisim single-cycle memory. Never use wire IDs
    // to identify them: the actual mux, data, enable and clock must match.
    static (int[] Fixed,Cell[] Reads) ClassifyOmissions(Fabric f,Blueprint? die,HashSet<int> bound){
        static void Check(bool ok,string what){
            if(!ok)throw new InvalidDataException("状态映射检查失败 · "+what);
        }
        var fixedZero=new HashSet<int>();
        foreach(var (bank,m) in f.MainRam.Index())
            foreach(var (i,row) in m.Rows.Index())if((i&3)!=bank)fixedZero.UnionWith(row);
        var refs=new List<Cell>();
        if(die!=null){
            var link=f.Source.Link!;
            var dm=f.Dm!;var root=f.Cpu.Child("DM");
            Check(die.Monolithic&&f.Source.Memory==MemoryPath.Linked&&
                f.Drivers[f.Source.Linked]==-2&&f.Values[f.Source.Linked]==1,"整片选通");
            // Blueprint has already checked that every bound input is driven.
            // The entire DM is absent, including its decoder and output tree.
            Check(!die.Indices.Any(i=>i>=root.First&&i<root.End)&&
                !die.LiveNodes.Intersect(Blueprint.Range(root).Select(i=>f.Units[i].Y)).Any(),"私有 DM 泄漏");
            fixedZero.UnionWith(dm.Rows.SelectMany(w=>w));
            Cell Driver(int y){
                int i=f.Drivers[y];Check(i>=0,"缺少驱动 N"+y);return f.Units[i];
            }
            var cache=f.Cache.Pin("OutData");
            Check(link.Output.Length==32&&link.PrivateRead.Length==32&&cache.Length==32,"存储总线");
            for(int i=0;i<cache.Length;i++){
                int y=link.Output[i];var m=Driver(y);var kept=die.Bound(f.Drivers[y]);
                Check(m.Kind==Kind.Mux&&m.A==link.PrivateRead[i]&&m.B==cache[i]&&m.C==f.Source.Linked&&
                    kept==(m with{A=0})&&Array.BinarySearch(die.LiveNodes,y)>=0,"Cache 选通位 "+i);
            }
            if(f.Source.Mode==Mode.Single){
                var addr=dm.Part.Port(1);
                Check(addr.Length==5&&dm.Address.Length==5,"地址宽度");
                foreach(var (i,y) in dm.Address.Index()){
                    var mux=Driver(y);var q=Driver(mux.A);var en=Driver(q.B);var run=Driver(en.B);
                    Check(mux.Kind==Kind.Mux&&mux.Owner==dm.Part.Id&&mux.B==addr[i]&&
                          q.Owner==dm.Part.Id&&q.Kind==Kind.FlipFlop&&q.A==mux.B&&q.Clock==f.Source.Clk&&q.C==f.Source.Rst&&
                          en.Kind==Kind.And&&en.A==mux.C&&run.Kind==Kind.Invert&&run.A==f.SystemBus!["bus_hold"][0],
                          "私有读地址保持位 "+i);
                    refs.Add(q);
                }
            }
        }
        var omitted=f.Storage.Select(i=>f.Units[i].Y).Where(y=>!bound.Contains(y)).ToHashSet();
        Check(refs.Select(c=>c.Y).Distinct().Count()==refs.Count&&omitted.Count==fixedZero.Count+refs.Count&&
              omitted.SetEquals(fixedZero.Concat(refs.Select(c=>c.Y))),"物理状态未完整映射");
        return (fixedZero.Order().ToArray(),refs.ToArray());
    }
    // Only the disconnected reference diagram sees held read addresses.
    // Do not credit these bits as physical samples or force them to zero.
    void CheckOmitted(){
        var f=Fabric;var v=f.Values;var preview=f.Preview;
        foreach(int y in unused)if(v[y]!=0||preview[y]!=0)
            throw new InvalidDataException("未选中的存储字发生变化 N"+y);
        if(!OneDie)return;
        if(v[f.Source.Linked]!=1||v[f.Source.Link!.PrivateWrite[0]]!=0)
            throw new InvalidDataException("私有 DM 未隔离");
        foreach(var q in readHistory){
            byte value=v[q.C]!=0?(byte)0:v[q.B]!=0?v[q.A]:v[q.Y];
            if(preview[q.Y]!=value)throw new InvalidDataException("教学读地址保持位不符 N"+q.Y);
            sampled[q.Y]=value;
        }
    }
    public Socket? Placed(string key,int bank=0)=>Sockets.FirstOrDefault(s=>s.Key==key&&(key!="bank"||s.Bank==bank));
    public void Boot(Computer c){
        if(c.F!=Fabric)throw new InvalidOperationException("教学电路不同");
        history.Clear();Comparisons=Samples=ChangedQ=VerifiedFrames=0;
        uint[] words=c.Isolated?[]:c.Program.Words;
        foreach(var d in Dies)d.ColdLoad(d==Processor?words:[]);
        if(Processor is ClockDie core){
            if(!OneDie)core.Drive("use_cache",c.Linked?1u:0);
            if(c.Extended){
                core.Drive("bus_wait",c.Program.WaitStates);
                core.Drive("timer_irq",c.Program.IrqMask);
                core.Drive("irq_after",c.Program.InterruptAfter);
            }
        }
        // Recreate an already-running session exclusively from the external
        // requests and clocked IRQ/busy samples, never from a register dump.
        foreach(var t in c.History){
            Drive(c.Isolated?t.Mem:null,t.SystemEvent?.Input??default,false);
            Edge();
        }
        Settle(c);
    }
    static readonly Request Idle=new(false,false,0,0);
    void Drive(Request? stimulus,ExternalPins pins,bool high){
        var cpu=Processor;
        if(cpu!=null){
            if(Fabric.Source.Extended){
                cpu.Drive("hw_irq",pins.Irq);cpu.Drive("bus_busy",pins.Busy?1u:0);
            }
            cpu.Phase(high);
            if(OneDie)return;
        }
        var cache=Cache!;
        for(int pass=0;pass<4;pass++){
            uint addr,wr,rd,value;
            if(cpu==null){
                var s=stimulus??Idle;addr=s.Address;wr=s.Writing?1u:0;rd=s.Reading?1u:0;value=s.Data;
            }else{
                addr=cpu.Read("mem_addr");wr=cpu.Read("mem_write");rd=cpu.Read("mem_read");value=cpu.Read("wr_data");
            }
            uint word=addr>>2&1023;
            cache.Drive("addr_word",word);cache.Drive("mem_read",rd);
            cache.Drive("mem_write",wr);cache.Drive("wr_data",value);
            cache.Phase(high);
            uint found=cache.Read("found");
            uint row=found==1&&wr==0?0:word>>2;
            for(int i=0;i<4;i++){
                var bank=Banks[i];
                bank.Drive("row",row);bank.Drive("we",wr==1&&(word&3)==i?1u:0);
                bank.Drive("wd",value);bank.Phase(high);
                cache.Drive("bank"+(i+1),bank.Read("rd"));
            }
            cache.Evaluate();
            if(cache.Read("found")!=found)throw new InvalidDataException("命中信号错误依赖主存返回值");
            if(cpu==null)return;
            uint data=cache.Read("rd_data");
            if(data==cpu.Read("rd_data"))return;
            cpu.Drive("rd_data",data);cpu.Evaluate();
        }
        throw new InvalidDataException("片间引脚未收敛");
    }
    void Edge(){
        // Freeze all D values first. Publish the edge only after every chip
        // has sampled, including Cache and all four RAM banks.
        var delta=new int[Dies.Length][];
        for(int i=0;i<Dies.Length;i++)delta[i]=Dies[i].Sample();
        for(int i=0;i<Dies.Length;i++){
            Dies[i].Toggle(delta[i]);ChangedQ+=delta[i].Length;
        }
        history.Add(delta);Samples+=OnCount;
    }
    public byte[] Capture(Computer c){
        if(c.F.High)c.F.ClockLevel(false);
        if(Dies[0].High)Settle(c);
        if(Ticks!=c.History.Count||c.F!=Fabric)throw new InvalidOperationException("硬件时钟未同步");
        // Recheck just before the edge. A changed wire can never pass silently
        // into architectural state, even if a debugger intervened in between.
        foreach(var socket in Sockets)socket.Verify(Fabric,sampled);
        CheckOmitted();
        Edge();
        return sampled;
    }
    public void Settle(Computer c){
        if(c.F!=Fabric||Ticks!=c.History.Count||Ticks!=c.F.ClockCount)throw new InvalidDataException("版图与教学时钟失步");
        Drive(c.Isolated&&Ticks<c.Requests.Count?c.Requests[Ticks]:null,c.Pins,c.F.High);
        foreach(var s in Sockets){
            s.Verify(c.F,sampled);
            Comparisons+=s.Tests.Length+2*s.Chip.Storage.Length;
        }
        CheckOmitted();
        VerifiedFrames++;
    }
    public void Rewind(){
        if(Ticks==0)throw new InvalidOperationException("已到上电位置");
        var delta=history[^1];history.RemoveAt(history.Count-1);
        for(int i=0;i<Dies.Length;i++)Dies[i].Toggle(delta[i]);
    }
}

package com.cburch.logisim.std.memory;

import com.cburch.hex.HexModel;
import com.cburch.logisim.circuit.*;
import com.cburch.logisim.comp.Component;
import com.cburch.logisim.data.*;
import com.cburch.logisim.file.*;
import com.cburch.logisim.instance.StdAttr;
import com.cburch.logisim.proj.Project;
import com.cburch.logisim.std.wiring.*;
import java.io.*;
import java.nio.file.*;
import java.util.*;

// Direct observation of native RAM requires its package-local MemState.
// Expected cycles and commits are read only by the comparator, never driven.
public final class SocChecks {
    static final String[] PIN=("pc ir mem_addr wr_data mem_read mem_write rd_data found hits requests stall flush "+
        "wb_pc wb_ir wb_valid wb_we wb_rd wb_data retire status cause epc badvaddr vaddr tlb_hit "+
        "exception interrupt bus_valid bus_ready bus_accept bus_hold bus_store redirect").split(" ");
    static final Set<String> INPUTS=Set.of("reset","bus_wait","bus_busy","hw_irq","timer_irq","irq_after");
    final Map<String,Component> pins=new HashMap<>();
    final Map<String,Location> probes=new HashMap<>();
    final HexModel rom;
    final int[] loaded=new int[64];
    final Project project;
    final Circuit top;
    final Component clk;
    final HexModel[] ram=new HexModel[4];
    final Location[] regs=new Location[32];
    CircuitState state,grf;
    String context="";
    record Site(Circuit circuit,CircuitState local) {
        Site sub(String key){
            for(var c:circuit.getNonWires())
                if(c.getFactory() instanceof SubcircuitFactory s&&key.equals(s.getSubcircuit().getName()))
                    return new Site(s.getSubcircuit(),s.getSubstate(local,c));
            throw new AssertionError(circuit.getName()+" missing "+key);
        }
    }
    SocChecks(Path path)throws Exception {
        var file=new Loader(null).openLogisimFile(path.toFile());
        project=new Project(file);
        top=file.getMainCircuit();
        if(!top.getName().equals("Pipeline-SoC"))throw new AssertionError("standalone top required");
        for(var c:file.getCircuits()) {
            var bad=c.getWidthIncompatibilityData();
            if(bad!=null&&!bad.isEmpty())throw new AssertionError("bus width "+c.getName());
        }
        Set<String> inputs=new HashSet<>();
        for(var c:top.getNonWires()){
            var tag=c.getAttributeSet().getValue(StdAttr.LABEL);
            if(c.getFactory() instanceof Pin) {
                if(pins.put(tag,c)!=null)throw new AssertionError("duplicate IO "+tag);
                if(c.getEnd(0).isOutput())inputs.add(tag);
            }
            if(c.getFactory().getName().equals("Tunnel"))probes.put(tag,c.getLocation());
        }
        if(!inputs.equals(INPUTS)||pins.size()!=INPUTS.size()+PIN.length-1)throw new AssertionError("unexpected IO "+inputs);
        clk=top.getNonWires().stream().filter(c->c.getFactory() instanceof Clock).findFirst().orElseThrow();
        var memory=file.getCircuit("Program64").getNonWires().stream().filter(c->c.getFactory() instanceof Rom).findFirst().orElseThrow();
        rom=memory.getAttributeSet().getValue(Rom.CONTENTS_ATTR);
        for(int i=0;i<64;i++)loaded[i]=rom.get(i);
    }
    void pin(String key,int v) {
        if(!INPUTS.contains(key))throw new AssertionError(key);
        var c=pins.get(key);
        Pin.FACTORY.setValue(state.getInstanceState(c),Value.createKnown(c.getEnd(0).getWidth(),v));
        state.markComponentAsDirty(c);
    }
    void stable(){
        var p=state.getPropagator();
        p.propagate();
        if(p.isOscillating())throw new AssertionError(context+" unstable");
    }
    void start(String image,int wait,int after,int irq,boolean boot) {
        String bits="0".repeat(512-image.length())+image;
        for(int i=0;i<64;i++){
            int v=hex(bits.substring(504-8*i,512-8*i));
            if(boot&&v!=loaded[i])throw new AssertionError("boot image differs "+i);
            if(!boot)rom.set(i,v);
        }
        state=new CircuitState(project,top);
        pin("bus_wait",wait);pin("bus_busy",0);pin("hw_irq",0);pin("timer_irq",irq);pin("irq_after",after);
        stable();pin("reset",1);stable();pin("reset",0);stable();
        var root=new Site(top,state);
        var words=root.sub("FiveStage").sub("RegisterFile").sub("GRF-32");
        grf=words.local();
        for(var c:words.circuit().getNonWires()) if(c.getFactory().getName().equals("Tunnel")){
            var label=c.getAttributeSet().getValue(StdAttr.LABEL);
            if(label.matches("R[0-9]{2}"))regs[Integer.parseInt(label.substring(1))]=c.getLocation();
        }
        if(Arrays.asList(regs).contains(null))throw new AssertionError("missing GRF probe");
        var banks=root.sub("Cache").sub("RAM");
        var chips=banks.circuit().getNonWires().stream().filter(c->c.getFactory() instanceof Ram)
                .sorted(Comparator.comparingInt(c->-c.getLocation().getY())).toList();
        if(chips.size()!=4)throw new AssertionError("expected four banks");
        for(int i=0;i<4;i++){
            var c=chips.get(i);
            ram[i]=((Ram)c.getFactory()).getState(banks.local().getInstanceState(c)).getContents();
        }
        check("initial clock",actual(state,clk.getLocation(),"clk"),0);
    }
    void tick(){
        for(int i=1;i>=0;i--){
            state.getPropagator().tick();stable();
            check("clock",actual(state,clk.getLocation(),"clk"),i);
        }
    }
    int actual(CircuitState s,Location at,String key){
        Value v=s.getValue(at);
        if(v==null||!v.isFullyDefined())throw new AssertionError(context+" "+key+" unknown/error "+v);
        return v.toIntValue();
    }
    int read(String k){return actual(state,pins.get(k).getLocation(),k);}
    int tap(String k){return actual(state,probes.get(k),k);}
    int reg(int j){return actual(grf,regs[j],"R"+j);}
    int word(int j){return ram[j&3].get(j);}
    static int hex(String n){return Integer.parseUnsignedInt(n,16);}
    static String x(int n){return String.format(Locale.ROOT,"%08x",n);}
    void check(String key,int got,int expected){
        if(got!=expected)throw new AssertionError(context+" "+key+" got "+x(got)+" want "+x(expected));
    }
    static int retire(int pc,int valid,int length,int handler) {
        int hi=pc>>>7;
        boolean service=hi==0x1000003||hi==0x1000000||hi==0x17f8008;
        return valid!=0&&(pc&3)==0&&((pc>=0x3000&&pc<0x3000+4*length)||(service&&((pc>>>2)&31)<handler))?1:0;
    }
    static String[] line(BufferedReader f,int length)throws IOException{
        var row=f.readLine().trim().split("\\s+");
        if(row.length!=length)throw new IOException("malformed reference "+row.length+" instead of "+length);
        return row;
    }
    void compare(Path base,Path out,int only,boolean verbose)throws Exception{
        Files.createDirectories(out);
        int clocks=0,commits=0,events=0,total=0,access=0,holds=0,ret=0;
        try(var vectors=Files.newBufferedReader(base.resolve("soc.hex"));
            var records=Files.newBufferedReader(base.resolve("commits.hex"));
            var raw=Files.newBufferedWriter(out.resolve("soc.samples.tsv"));
            var gprs=Files.newBufferedWriter(out.resolve("soc.registers.tsv"));
            var reports=Files.newBufferedWriter(out.resolve("soc.results.tsv"))){
            raw.write("program\tcycle\t"+String.join("\t",PIN)+"\tM_PC\tM_IR\treturning\tnext_pc\tpost_pc\tpost_epc\tpost_cause\n");
            gprs.write("program\tcycle\tindex\tpc\tir");
            for(int j=0;j<32;j++)gprs.write("\tR"+j);
            gprs.write("\n");
            reports.write("program\tclocks\tcommits\ttraps\taccepted\tholds\treturns\tramWords\n");
            for(int id=0;id<44;id++){
                var h=line(vectors,10);
                check("program",Integer.parseInt(h[0]),id);
                int length=Integer.parseInt(h[1]),handler=Integer.parseInt(h[2]),
                    sc=Integer.parseInt(h[3]),cycles=Integer.parseInt(h[4]),wanted=Integer.parseInt(h[5]);
                for(int i=0;i<sc;i++)line(vectors,33);
                if(only>=0&&id!=only){
                    for(int i=0;i<cycles;i++)line(vectors,33);
                    line(vectors,1024);
                    for(int i=0;i<wanted;i++)line(records,36);
                    continue;
                }
                context="P"+id+" boot";
                start(h[9],Integer.parseInt(h[6]),Integer.parseInt(h[7]),Integer.parseInt(h[8]),only==2);
                int count=0,faults=0,transactions=0,held=0,returns=0;
                int[] v=new int[PIN.length];
                for(int cycle=1;cycle<=cycles;cycle++){
                    context="P"+id+" C"+cycle;
                    var row=line(vectors,33);
                    raw.write(id+"\t"+cycle);
                    if(verbose){
                        StringBuilder s=new StringBuilder(context);
                        for(String k:PIN)if(!k.equals("retire")){
                            var q=state.getValue(pins.get(k).getLocation());
                            s.append(' ').append(k).append('=').append(q.isFullyDefined()?Integer.toHexString(q.toIntValue()):q.toString());
                        }
                        System.out.println(s);
                    }
                    for(int i=0;i<v.length;i++){
                        v[i]=i==18?retire(v[12],v[14],length,handler):read(PIN[i]);
                        raw.write("\t"+x(v[i]));
                        check(PIN[i],v[i],hex(row[i]));
                    }
                    check("bus handshake",v[29],v[27]&v[28]);
                    check("unique access",v[29],v[4]+v[5]);
                    if(v[30]!=0)check("side effects during wait",v[14]|v[15]|v[29],0);
                    if(v[25]!=0)check("fault access",v[29],0);
                    int eret=tap("returning");
                    raw.write("\t"+x(tap("M_PC"))+"\t"+x(tap("M_IR"))+"\t"+x(eret)+"\t"+x(tap("next_pc")));
                    tick();
                    raw.write("\t"+x(read("pc"))+"\t"+x(read("epc"))+"\t"+x(read("cause"))+"\n");
                    if(v[18]!=0){
                        var sample=line(records,36);
                        check("ID",Integer.parseInt(sample[0]),id);
                        check("ordinal",Integer.parseInt(sample[1]),count);
                        check("retired PC",v[12],hex(sample[2]));check("retired IR",v[13],hex(sample[3]));
                        gprs.write(id+"\t"+cycle+"\t"+count+"\t"+x(v[12])+"\t"+x(v[13]));
                        for(int j=0;j<32;j++){
                            int q=reg(j);check("GRF"+j,q,hex(sample[4+j]));gprs.write("\t"+x(q));
                        }
                        gprs.write("\n");
                        count++;
                    }
                    transactions+=v[29];faults+=v[25]+v[26];held+=v[30];returns+=eret;
                }
                check("commits",count,wanted);
                var expected=line(vectors,1024);
                for(int j=0;j<1024;j++)check("RAM["+j+"]",word(j),hex(expected[j]));
                reports.write(id+"\t"+cycles+"\t"+count+"\t"+faults+"\t"+transactions+"\t"+held+"\t"+returns+"\t1024\n");
                total++;clocks+=cycles;commits+=count;events+=faults;access+=transactions;holds+=held;ret+=returns;
                reports.flush();raw.flush();gprs.flush();
                if(only>=0||id%5==0)System.out.println(context+" pass");
            }
            if(vectors.readLine()!=null||records.readLine()!=null)throw new AssertionError("unused vectors");
        }
        if(only<0){
            check("test count",total,44);check("cycles",clocks,1587);
            check("retired",commits,635);check("events",events,28);
        }
        System.out.printf("PASS standalone 2.7.1 programs=%d clocks=%d commits=%d events=%d accesses=%d waits=%d eret=%d RAM=%d%n",
                total,clocks,commits,events,access,holds,ret,total*1024);
    }
    public static void main(String[] args){
        int rc=0;
        try{
            var runner=new SocChecks(Path.of(args[0]));
            runner.compare(Path.of(args[1]),Path.of(args[2]),args.length>3?Integer.parseInt(args[3]):-1,args.length>4);
        }catch(Throwable e){e.printStackTrace();rc=1;}
        System.exit(rc);
    }
}

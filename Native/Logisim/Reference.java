import com.cburch.logisim.circuit.*;
import com.cburch.hex.HexModel;
import com.cburch.logisim.comp.Component;
import com.cburch.logisim.data.*;
import com.cburch.logisim.file.*;
import com.cburch.logisim.instance.StdAttr;
import com.cburch.logisim.proj.Project;
import com.cburch.logisim.std.memory.Rom;
import com.cburch.logisim.std.wiring.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import java.util.zip.GZIPOutputStream;
import java.io.*;

// Reference execution uses the unmodified 2.7.1 simulator, not the synthesized
// switches. Record each instantiated component terminal, including hierarchy.
// Unknown and error bits stay distinct; no conversion of X to zero.
public class Reference {
    static final boolean TRACE=false;
    final LogisimFile file;
    final String digest;
    final Circuit top;
    final boolean cache;
    final Map<String,Component> pins=new HashMap<>();
    final Project project;
    Component clock;
    CircuitState state;
    HexModel program;
    record Tap(String id,CircuitState state, Location loc,int width){}
    final ArrayList<Tap> taps=new ArrayList<>();
    Reference(Path path)throws Exception{
        file=new Loader(null).openLogisimFile(path.toFile());
        digest=HexFormat.of().formatHex(java.security.MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(path)));
        project=new Project(file);
        top=file.getMainCircuit();
        cache=top.getName().equals("Cache");
        for(var p:top.getNonWires()){
            if(p.getFactory() instanceof Pin)pins.put(p.getAttributeSet().getValue(StdAttr.LABEL),p);
            if(p.getFactory() instanceof Clock)clock=p;
        }
        if(!cache){
            var rom=file.getCircuit("IM").getNonWires().stream().filter(c->c.getFactory() instanceof Rom).findFirst().orElseThrow();
            program=(HexModel)rom.getAttributeSet().getValue(Rom.CONTENTS_ATTR);
        }
    }
    void settle(){
        var p=state.getPropagator();
        p.propagate();
        if(p.isOscillating())throw new IllegalStateException("Logisim oscillation");
    }
    void pin(String key,int bits){
        var p=pins.get(key);
        Pin.FACTORY.setValue(state.getInstanceState(p),Value.createKnown(p.getEnd(0).getWidth(),bits));
      state.markComponentAsDirty(p);
    }
    void start(int[] rom){
        if(!cache)for(int k=0;k<32;k++)program.set(k,k<rom.length?rom[k]:0);
        state=new CircuitState(project,top);
        if(cache){pin("Clk",0);pin("MemWrite",0);pin("MemRead",0);pin("MemAddr",0);pin("MemData",0);}
        settle();
        pin(cache?"Reset":"reset",1);settle();
        pin(cache?"Reset":"reset",0);settle();
        if(!cache&&state.getValue(clock.getLocation()).equals(Value.TRUE))
            throw new IllegalStateException("Initial clock high");
        taps.clear();collect(top,state,cache?"Cache":"CPU");
    }
    void edge(){
        if(cache){pin("Clk",1);settle();pin("Clk",0);settle();}
        else {
            boolean rose=false;
            for(int k=0;k<8;k++){
                state.getPropagator().tick();settle();
                var clockValue=state.getValue(clock.getLocation());
                if(clockValue.equals(Value.TRUE))rose=true;
                if(rose&&clockValue.equals(Value.FALSE))return;
            }
            throw new IllegalStateException("no falling edge");
        }
    }
    void collect(Circuit cir,CircuitState local,String path){
        var order=Comparator.comparingInt((Component c)->c.getLocation().getX()).thenComparingInt(c->c.getLocation().getY()).thenComparing(c->c.getFactory().getName());
        for(var p:cir.getNonWires().stream().sorted(order).toList()){
            String name=p.getFactory() instanceof SubcircuitFactory sub?sub.getSubcircuit().getName():p.getFactory().getName();
            var loc=p.getLocation();String id=path+"/"+name+"@"+loc.getX()+","+loc.getY();
            for(int j=0;j<p.getEnds().size();j++){
                var e=p.getEnd(j);
                int w=e.getWidth().getWidth();
                if(w==0)w=cir.getWidth(e.getLocation()).getWidth();
                if(w>0)taps.add(new Tap(id+":"+j,local,e.getLocation(),w));
            }
            if(p.getFactory() instanceof SubcircuitFactory sub)
                collect(sub.getSubcircuit(),sub.getSubstate(local,p),id);
        }
    }
    static void word(DataOutputStream s,int v)throws IOException{s.writeInt(Integer.reverseBytes(v));}
    static void text(DataOutputStream s,String v)throws IOException{
        byte[] data=v.getBytes(StandardCharsets.UTF_8);word(s,data.length);s.write(data);
    }
    void capture(DataOutputStream s)throws IOException{
        for(var tap:taps){
            var v=tap.state().getValue(tap.loc());
            int bits=0,known=0,error=0;
            if(v!=null){
                int w=Math.min(tap.width(),v.getWidth());
                if(v.isFullyDefined()){bits=v.toIntValue();known=w==32?-1:(1<<w)-1;}
                else for(int k=0;k<w;k++){
                    var q=v.get(k);
                    if(q.equals(Value.ERROR))error|=1<<k;
                    if(q.equals(Value.TRUE))bits|=1<<k;
                    if(q.equals(Value.TRUE)||q.equals(Value.FALSE))known|=1<<k;
                }
            }
            word(s,bits);word(s,known);word(s,error);
        }
    }
    static int[] words(String line){
        return line.isBlank()?new int[0]:Arrays.stream(line.trim().split(" +")).mapToInt(v->Integer.parseUnsignedInt(v,16)).toArray();
    }
    void run(Path cases,Path out)throws Exception{
        var lines=Files.readAllLines(cases,StandardCharsets.UTF_8).stream().filter(x->!x.isBlank()&&!x.startsWith("#")).toList();
        try(var s=new DataOutputStream(new BufferedOutputStream(new GZIPOutputStream(Files.newOutputStream(out))))){
            text(s,"ChipLab/Logisim/2");text(s,digest);text(s,top.getName());word(s,lines.size());
            int n=0;
            for(String line:lines){
                String[] f=line.split("\\|",-1);
                int frames=Integer.parseInt(f[1]),a[]=words(f[2]);
                start(cache?new int[0]:a);
                if(n++==0){
                    word(s,taps.size());for(var tap:taps){text(s,tap.id());word(s,tap.width());}
                }
                text(s,f[0]);word(s,frames);word(s,a.length);for(int i:a)word(s,i);
                for(int i=0;i<frames;i++){
                    if(cache){
                        int kind=a[i*3];pin("MemRead",kind==1?1:0);pin("MemWrite",kind==2?1:0);
                        pin("MemAddr",a[i*3+1]);pin("MemData",a[i*3+2]);settle();
                    }
                    capture(s);edge();
                }
                System.out.printf("%s %-20s %3d clocks x %d ports%n",top.getName(),f[0],frames,taps.size());
            }
        }
    }
    public static void main(String[] args){
        int code=0;
        try{
            System.setProperty("java.awt.headless","true");
            new Reference(Path.of(args[0])).run(Path.of(args[1]),Path.of(args[2]));
        }catch(Throwable ex){ex.printStackTrace();code=1;}
        System.exit(code);
    }
}

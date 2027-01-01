import com.cburch.logisim.circuit.*;
import com.cburch.logisim.comp.Component;
import com.cburch.logisim.data.Location;
import com.cburch.logisim.data.Value;
import com.cburch.logisim.file.*;
import com.cburch.logisim.instance.StdAttr;
import com.cburch.logisim.proj.Project;
import com.cburch.logisim.std.wiring.Pin;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.security.MessageDigest;
import java.util.*;
import java.util.zip.GZIPInputStream;
import java.io.*;

// Use the original jar to calculate all circuit states. Only input pins and
// positive clock edges are driven. Each observed terminal is also checked
// against the expected factory *and* the actual terminal on the sheet.
public class SystemReference {
    record Tap(int n,Location at,String instance,int type) {}
    final Map<Integer,Component> in=new HashMap<>();
    final Map<Integer,Component> out=new HashMap<>();
    final Map<Integer,Integer> position=new HashMap<>();
    final ArrayList<Tap> taps=new ArrayList<>();
    final Project project;
    final Circuit top;
    final String[] names={"Buffer","NOT Gate","AND Gate","OR Gate","XOR Gate","Multiplexer","NAND Gate","NOR Gate","Register"};
    final CircuitState state;
    int clk,rst,flops;
    int[] inputs;
    long bits,portbits,toggles;
    int count,tests;
    static String hash(Path p)throws Exception{
        return HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(p)));
    }
    SystemReference(Path circuit, Path boundary)throws Exception{
        var data=Files.readAllLines(boundary,StandardCharsets.UTF_8);
        int[] spec=Arrays.stream(data.get(0).split(" ")).mapToInt(Integer::parseInt).toArray();
        clk=spec[0];rst=spec[1];flops=spec[4];
        inputs=Arrays.stream(data.get(1).split(" ")).mapToInt(Integer::parseInt).toArray();
        for(int i=2;i<data.size();i++){
            var row=data.get(i).split("\\s+");
            int n=Integer.parseInt(row[0]);
            position.put(n,taps.size());
            taps.add(new Tap(n,Location.create(Integer.parseInt(row[1]),Integer.parseInt(row[2])),row[3],Integer.parseInt(row[5])));
        }
        if(inputs.length!=spec[2]||taps.size()!=spec[3])throw new IllegalArgumentException("boundary counts");
        var file=new Loader(null).openLogisimFile(circuit.toFile());
        project=new Project(file);top=file.getMainCircuit();
        var gate=new HashMap<Location,Component>();
        for(var c:top.getNonWires()){
            if(c.getFactory() instanceof Pin){
                int n=Integer.parseInt(c.getAttributeSet().getValue(StdAttr.LABEL).substring(1));
                var endpoints=c.getEnd(0).isOutput()?in:out;
                if(endpoints.put(n,c)!=null)throw new IllegalStateException("duplicate boundary pin");
            }else if(!Set.of("Text","Tunnel","Constant").contains(c.getFactory().getName())){
                if(gate.put(c.getLocation(),c)!=null)throw new IllegalStateException("duplicate gate");
            }
        }
        if(gate.size()!=taps.size()||in.size()!=inputs.length||out.isEmpty())throw new IllegalStateException("Unexpected factory or missing pins: "+gate.size()+" gates, "+in.size()+" inputs, "+out.size()+" outputs");
        for(var tap:taps){
            var c=gate.get(tap.at());
            if(c==null||!c.getFactory().getName().equals(names[tap.type()])||
                    c.getEnds().stream().noneMatch(e->e.getLocation().equals(tap.at())&&e.isOutput()))
                throw new IllegalStateException("Gate mismatch "+tap);
        }
        if(taps.stream().filter(t->t.type()==8).count()!=flops)throw new IllegalStateException("FFs");
        for(int n:inputs)if(!in.containsKey(n)||position.containsKey(n))throw new IllegalStateException("Unexpected input "+n);
        for(int n:out.keySet())if(!position.containsKey(n))throw new IllegalStateException("Missing output "+n);
        state=new CircuitState(project,top);
        System.out.println(top.getName()+" loaded "+taps.size()+" primitives, "+flops+" registers, "+in.size()+" inputs, "+out.size()+" outputs");
    }
    void settle(){
        var prop=state.getPropagator();prop.propagate();
        if(prop.isOscillating())throw new IllegalStateException("Did not settle");
    }
    void drive(int n,int v){
        Component p=in.get(n);
        if(p==null||v<0||v>1)throw new IllegalArgumentException("Bad stimulus N"+n+"="+v);
        Pin.FACTORY.setValue(state.getInstanceState(p),v==1?Value.TRUE:Value.FALSE);
        state.markComponentAsDirty(p);
    }
    void verify(Location l,char c,String id,int test,int tick){
        var actual=state.getValue(l);
        if(!((c=='0'&&Value.FALSE.equals(actual))||(c=='1'&&Value.TRUE.equals(actual))))
            throw new IllegalStateException("Test "+test+" cycle "+tick+" "+id+" at "+l+" expected "+c+" received "+actual);
    }
    void run(Path file)throws Exception{
        int prevTest=-1,prevTick=-1;
        String last=null,previous=null;
        try(var r=new BufferedReader(new InputStreamReader(new GZIPInputStream(Files.newInputStream(file)),StandardCharsets.UTF_8))){
            for(String line;(line=r.readLine())!=null;){
                String[] cols=line.split(" ");int test=Integer.parseInt(cols[0]),tick=Integer.parseInt(cols[1]);
                boolean init=test!=prevTest;
                if((init&&(test!=prevTest+1||tick!=1))||(!init&&tick!=prevTick+1))throw new IllegalStateException("missing observation");
                String pattern=cols[2],expected=cols[3];
                if(pattern.length()!=inputs.length||expected.length()!=taps.size())throw new IllegalStateException("truncated observation");
                for(int i=0;i<inputs.length;i++){
                    int v=pattern.charAt(i)-'0';
                    if((inputs[i]==clk||inputs[i]==rst)&&v!=0)throw new IllegalStateException("unstable clock/reset");
                    if(init||last.charAt(i)!=pattern.charAt(i))drive(inputs[i],v);
                }
                if(init){drive(rst,1);settle();drive(rst,0);tests++;}
                settle();
                for(int j=0;j<taps.size();j++){
                    var probe=taps.get(j);
                    verify(probe.at(),expected.charAt(j),probe.instance(),test,tick);bits++;
                    if(!init&&expected.charAt(j)!=previous.charAt(j))toggles++;
                }
                for(var entry:out.entrySet()){
                    int n=entry.getKey();
                    verify(entry.getValue().getLocation(),expected.charAt(position.get(n)),"Boundary N"+n,test,tick);portbits++;
                }
                drive(clk,1);settle();drive(clk,0);settle();
                count++;prevTest=test;prevTick=tick;last=pattern;previous=expected;
                if(count%250==0)System.out.println("checked "+count+" cycles");
            }
        }
        if(tests==0||count==0||bits!=(long)taps.size()*count||toggles==0)throw new IllegalStateException("Empty capture");
    }
    public static void main(String[] args){
        try{
            System.setProperty("java.awt.headless","true");
            Path input=Path.of(args[0]),term=Path.of(args[1]),vectors=Path.of(args[2]),result=Path.of(args[3]);
            var r=new SystemReference(input,term);
            r.run(vectors);
            String json="""
                {
                  "status":"PASS", "simulator":"Logisim 2.7.1", "sheet":"%s", "terminals":"%s", "edges":"%s", "jar":"%s",
                  "tests":%d, "frames":%d, "gates":%d, "registers":%d, "inputs":%d, "outputs":%d,
                  "gateBits":%d, "outputBits":%d, "transitions":%d, "unknown":0, "errors":0
                }
                """.formatted(hash(input),hash(term),hash(vectors),hash(Path.of(args[4])),r.tests,r.count,r.taps.size(),r.flops,r.in.size(),r.out.size(),r.bits,r.portbits,r.toggles);
            Files.writeString(result,json,StandardCharsets.UTF_8);
            System.out.println("PASS "+r.top.getName()+" on "+r.tests+" programs, "+r.count+" pre-edge samples, "+r.bits+" primitive observations, "+r.portbits+" pins");
            System.exit(0);
        }catch(Throwable e){e.printStackTrace();System.exit(1);}
    }
}

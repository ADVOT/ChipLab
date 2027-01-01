import com.cburch.logisim.circuit.*;
import com.cburch.logisim.comp.Component;
import com.cburch.logisim.data.Value;
import com.cburch.logisim.file.*;
import com.cburch.logisim.instance.StdAttr;
import com.cburch.logisim.proj.Project;
import com.cburch.logisim.std.memory.Rom;
import com.cburch.logisim.std.wiring.Pin;
import java.nio.file.*;
import java.util.*;

// Stimulate the subcircuits from the saved file. In particular conflict 11
// must choose the younger result in M on either operand, independently.
public class SelectorChecks {
    final Map<String,Component> pins=new HashMap<>();
    final CircuitState state;
    SelectorChecks(LogisimFile file, Project project, String group) {
        var circuit=file.getCircuit(group);
        for(var c:circuit.getNonWires()) if(c.getFactory() instanceof Pin)
            pins.put(c.getAttributeSet().getValue(StdAttr.LABEL),c);
        state=new CircuitState(project,circuit);
    }
    void input(String name,int v){
        var c=pins.get(name);
        Pin.FACTORY.setValue(state.getInstanceState(c),Value.createKnown(c.getEnd(0).getWidth(),v));
        state.markComponentAsDirty(c);
    }
    void step(){
        var p=state.getPropagator();
        p.propagate();
        if(p.isOscillating())throw new AssertionError("oscillation");
    }
    int read(String name){
        var q=state.getValue(pins.get(name).getLocation());
        if(!q.isFullyDefined())throw new AssertionError(name+" "+q);
        return q.toIntValue();
    }
    static void check(Path f)throws Exception{
        var file=new Loader(null).openLogisimFile(f.toFile());
        var project=new Project(file);
        var u=new SelectorChecks(file,project,"Forward");
        int a=0x4321cdc1,b=0xc6724152,m=0xee941113,w=0x414e0004;
        u.input("M_Result",m);u.input("RegData",w);u.input("E_A",a);u.input("E_B",b);
        int[] count=new int[4];
        int[] ids={0,1,13,31};
        for(int rs:ids)for(int rt:ids)for(int md:ids)for(int wd:ids)for(int en=0;en<4;en++){
            u.input("E_read",rs|(rt<<5));u.input("M_Dest",md);u.input("W_Dest",wd);
            u.input("W_CAN",en&1);u.input("M_Bypass",en>>1);
            u.step();
            for(int op=0;op<2;op++){
                int src=op==0?rs:rt;
                boolean fm=(en&2)!=0&&md==src,fw=(en&1)!=0&&wd==src;
                int val=op==0?a:b;
                if(fw)val=w;
                if(fm)val=m;
                if(u.read(op==0?"E_FA":"E_FB")!=val)
                    throw new AssertionError("forward "+rs+" "+rt+" "+md+" "+wd+" "+en);
                count[(fm?2:0)|(fw?1:0)]++;
            }
        }
        if(Arrays.stream(count).min().orElseThrow()==0)throw new AssertionError("missed priority");
        var rom=file.getCircuit("Decode").getNonWires().stream().filter(p->p.getFactory() instanceof Rom).findFirst().orElseThrow();
        com.cburch.hex.HexModel table=rom.getAttributeSet().getValue(Rom.CONTENTS_ATTR);
        for(int i=0;i<16;i++) {
            int useA=((i==0||i==5)||(i==10||i==11))?0:1;
            int useB=i==1||i==2?2:0;
            int bne=i==9?4:0;
            if(table.get(i)!=(useA|useB|bne))throw new AssertionError("decode row "+i);
        }
        var d=new SelectorChecks(file,project,"Decode");
        // Distinct rs=5, rt=7, rd=13. A jal writes the link register.
        int[][] tests={{0x00,0x21,13},{0x00,0x23,13},{0x09,0,7},{0x23,0,7},{0x03,0,31}};
        for(var test:tests){
            d.input("D_IR",test[0]<<26|5<<21|7<<16|13<<11|test[1]);
            d.step();
            if(d.read("D_Dest")!=test[2])throw new AssertionError("destination "+test[0]+" "+test[1]);
        }
        System.out.println("PASS 2.7.1 Forward [00,01,10,11] "+Arrays.toString(count)+
                           "   Decode LUT 16/16   Destinations "+tests.length+"/"+tests.length);
    }
    public static void main(String[] args) {
        int rc=0;
        try{check(Path.of(args[0]));}
        catch(Throwable e){e.printStackTrace();rc=1;}
        System.exit(rc);
    }
}

import com.cburch.logisim.circuit.*;
import com.cburch.logisim.file.*;
import java.io.*;
import java.util.*;

// Probe the installed 2.7.1 factories rather than inferring offsets from a drawing.
public final class Terminals {
    public static void main(String[] argv) {
        try {
            System.setProperty("java.awt.headless","true");
            var circuit=new Loader(null).openLogisimFile(new File(argv[0])).getMainCircuit();
            for(var c: circuit.getNonWires()) {
                var p=c.getLocation();
                System.out.print(c.getFactory().getName()+":");
                for(var end:c.getEnds()) {
                    var q=end.getLocation();
                    System.out.print(" "+(q.getX()-p.getX())+","+(q.getY()-p.getY()));
                }
                System.out.println();
            }
            System.exit(0);
        }catch(Throwable t){t.printStackTrace();System.exit(1);}
    }
}

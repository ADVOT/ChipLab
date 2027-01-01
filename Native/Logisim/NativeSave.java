import java.nio.file.*;
import com.cburch.logisim.file.Loader;

public class NativeSave {
  public static void main(String[] a) {
    int code=0;
    try {
      System.setProperty("java.awt.headless","true");
      var out=Path.of(a[1]);
      String expected=a.length==3?a[2]:"Pipeline";
      if(Files.exists(out))throw new IllegalStateException("Choose a fresh destination: "+out);
      var loader=new Loader(null);
      var f=loader.openLogisimFile(Path.of(a[0]).toFile());
      if(!f.getMainCircuit().getName().equals(expected))throw new IllegalArgumentException("expected a new pipeline derivative");
      if(!loader.save(f,out.toFile()))throw new IllegalStateException("Save failed");
      var g=new Loader(null).openLogisimFile(out.toFile());
      if(!g.getMainCircuit().getName().equals(expected))throw new IllegalStateException("main lost");
      for(var c:g.getCircuits())if(c.getWidthIncompatibilityData()!=null&&!c.getWidthIncompatibilityData().isEmpty())throw new IllegalStateException(c.getName()+" bus width");
      System.out.println("PASS Logisim 2.7.1 native save + reload: "+out);
    } catch(Throwable e){e.printStackTrace();code=1;}
    System.exit(code);
  }
}

import com.cburch.logisim.circuit.*;
import com.cburch.logisim.comp.ComponentDrawContext;
import com.cburch.logisim.file.Loader;
import com.cburch.logisim.proj.Project;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import java.security.MessageDigest;
import java.awt.image.BufferedImage;
import java.awt.RenderingHints;
import java.awt.Color;
import javax.imageio.ImageIO;

// Keep every label and factory symbol exactly where the Logisim drawing puts
// it. Tile the very large sheets so the debugger need not decode a 300 MP image.
public final class SheetTiles {
    final Circuit root;final CircuitState state;final Path dest;
    final java.awt.Canvas canvas=new java.awt.Canvas();
    final int tw=2100,th=1750;
    final StringJoiner hashes=new StringJoiner(",","{","}");
    String digest(Path f)throws Exception{
        return HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(f)));
    }
    void render(String name,int x,int y,int width,int height,double scale)throws Exception{
        var img=new BufferedImage((int)Math.ceil(width*scale),(int)Math.ceil(height*scale),BufferedImage.TYPE_BYTE_GRAY);
        var g=img.createGraphics();
        g.setRenderingHint(RenderingHints.KEY_ANTIALIASING,RenderingHints.VALUE_ANTIALIAS_ON);
        g.setRenderingHint(RenderingHints.KEY_TEXT_ANTIALIASING,RenderingHints.VALUE_TEXT_ANTIALIAS_ON);
        g.setColor(Color.WHITE);g.fillRect(0,0,img.getWidth(),img.getHeight());
        g.setColor(Color.BLACK);g.scale(scale,scale);g.translate(-x,-y);g.setClip(x,y,width,height);
        var context=new ComponentDrawContext(canvas,root,state,g,g,true);
        context.setShowColor(false);context.setShowState(false);
        root.draw(context,null);
        g.dispose();
        var path=dest.resolve(name+".png");
        ImageIO.write(img,"PNG",path.toFile());
        hashes.add("\""+name+"\":\""+digest(path)+"\"");
    }
    SheetTiles(Path file,Path probes,Path dir)throws Exception{
        var model=new Loader(null).openLogisimFile(file.toFile());
        root=model.getMainCircuit();state=new CircuitState(new Project(model),root);
        dest=Files.createDirectories(dir);
        var g=new BufferedImage(4,4,BufferedImage.TYPE_BYTE_GRAY).createGraphics();
        var b=root.getBounds(g);g.dispose();
        if(b.getX()<0||b.getY()<0)throw new IllegalStateException("negative bounds");
        int cols=(b.getX()+b.getWidth()+tw+29)/tw,rows=(b.getY()+b.getHeight()+th+29)/th;
        var cells=new StringJoiner(",","[","]");
        var lines=Files.readAllLines(probes,StandardCharsets.UTF_8);
        for(var line:lines.subList(2,lines.size())){
            var row=line.split("\\s+");
            cells.add("["+row[4]+","+row[0]+","+row[1]+","+row[2]+","+Integer.parseInt(row[3].substring(1))+","+row[5]+"]");
        }
        render("preview",0,0,tw*cols,th*rows,.12);
        for(int row=0;row<rows;row++){
            for(int col=0;col<cols;col++)render(col+"-"+row,col*tw,row*th,tw,th,1);
            System.out.println(root.getName()+" · band "+(row+1)+" of "+rows);
        }
        String data="""
                {"Sheet":"%s","Sha":"%s","Width":%d,"Height":%d,"Cols":%d,"Rows":%d,"Gates":%s,"Files":%s}
                """.formatted(file.getFileName(),digest(file),tw,th,cols,rows,cells,hashes);
        Files.writeString(dest.resolve("tiles.json"),data,StandardCharsets.UTF_8);
    }
    public static void main(String[] args){
        try{
            System.setProperty("java.awt.headless","true");
            new SheetTiles(Path.of(args[0]),Path.of(args[1]),Path.of(args[2]));
            System.exit(0);
        }catch(Throwable t){t.printStackTrace();System.exit(1);}
    }
}

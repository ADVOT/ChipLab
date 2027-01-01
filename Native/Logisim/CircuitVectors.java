package com.cburch.logisim.circuit;

import com.cburch.logisim.comp.Component;
import com.cburch.logisim.comp.ComponentDrawContext;
import com.cburch.logisim.data.Bounds;
import com.cburch.logisim.file.Loader;
import java.awt.*;
import java.awt.font.*;
import java.awt.geom.*;
import java.awt.image.*;
import java.awt.image.renderable.RenderableImage;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.security.MessageDigest;
import java.text.AttributedCharacterIterator;
import java.util.*;
import java.util.zip.GZIPOutputStream;

/**
 * Intercept the actual Logisim 2.7.1 draw calls in circuit coordinates.
 * File order is the order in Extract.java. Store no electrical data here:
 * vector art and the independent bit-thread reader share a source digest.
 * Each component retains its own scene for focus/dimming and portal views.
 */
public final class CircuitVectors extends Graphics2D {
    static final class Ink {
        final DataOutputStream out;
        int shapes,segments,labels;
        Ink(DataOutputStream out){this.out=out;}
        void integer(int n)throws IOException{out.writeInt(Integer.reverseBytes(n));}
        void text(String s)throws IOException{byte[] b=s.getBytes(StandardCharsets.UTF_8);integer(b.length);out.write(b);}
        void shape(Shape s,AffineTransform m,Color ink,boolean label)throws IOException{
            var it=s.getPathIterator(m);
            if(it.isDone())return;
            out.writeByte(label?2:1);integer(ink.getRGB());out.writeByte(it.getWindingRule());
            float[] tmp=new float[6];
            shapes++;if(label)labels++;
            while(!it.isDone()){
                int op=it.currentSegment(tmp);segments++;out.writeByte(op);
                int size=switch(op){case 0,1->2;case 2->4;case 3->6;case 4->0;default->throw new AssertionError();};
                for(int j=0;j<size;j++){
                    if(!Float.isFinite(tmp[j]))throw new IOException("bad vertex");
                    integer(Float.floatToIntBits(tmp[j]));
                }
                it.next();
            }
            out.writeByte(255);
        }
        void end()throws IOException{out.writeByte(0);}
    }
    final Graphics2D g;
    final Ink ink;
    CircuitVectors(Graphics2D g,Ink ink){this.g=g;this.ink=ink;}
    private void record(Shape s,boolean label){
        if(s==null)return;
        if(!(g.getPaint() instanceof Color c))throw new UnsupportedOperationException("paint "+g.getPaint());
        if(c.getAlpha()==0)return;
        Shape clip=g.getClip();
        if(clip!=null&&!clip.contains(s.getBounds2D())){
            Area a=new Area(s);a.intersect(new Area(clip));s=a;
        }
        try{ink.shape(s,g.getTransform(),c,label);}
        catch(IOException e){throw new UncheckedIOException(e);}
    }
    public void draw(Shape s){record(g.getStroke().createStrokedShape(s),false);}
    public void fill(Shape s){record(s,false);}
    public void drawString(String s,int x,int y){drawString(s,(float)x,(float)y);}
    public void drawString(String s,float x,float y){
        if(s!=null&&!s.isEmpty())record(new TextLayout(s,getFont(),getFontRenderContext()).getOutline(AffineTransform.getTranslateInstance(x,y)),true);
    }
    public void drawString(AttributedCharacterIterator it,int x,int y){drawString(it,(float)x,(float)y);}
    public void drawString(AttributedCharacterIterator it,float x,float y){
        if(it.getEndIndex()>it.getBeginIndex())record(new TextLayout(it,getFontRenderContext()).getOutline(AffineTransform.getTranslateInstance(x,y)),true);
    }
    public void drawGlyphVector(GlyphVector v,float x,float y){record(v.getOutline(x,y),true);}
    public void drawLine(int x,int y,int u,int v){draw(new Line2D.Double(x,y,u,v));}
    public void drawRect(int x,int y,int w,int h){draw(new Rectangle(x,y,w,h));}
    public void fillRect(int x,int y,int w,int h){fill(new Rectangle(x,y,w,h));}
    public void clearRect(int x,int y,int w,int h){Color was=getColor();setColor(getBackground());fillRect(x,y,w,h);setColor(was);}
    public void drawRoundRect(int x,int y,int w,int h,int a,int b){draw(new RoundRectangle2D.Double(x,y,w,h,a,b));}
    public void fillRoundRect(int x,int y,int w,int h,int a,int b){fill(new RoundRectangle2D.Double(x,y,w,h,a,b));}
    public void drawOval(int x,int y,int w,int h){draw(new Ellipse2D.Double(x,y,w,h));}
    public void fillOval(int x,int y,int w,int h){fill(new Ellipse2D.Double(x,y,w,h));}
    public void drawArc(int x,int y,int w,int h,int a,int b){draw(new Arc2D.Double(x,y,w,h,a,b,Arc2D.OPEN));}
    public void fillArc(int x,int y,int w,int h,int a,int b){fill(new Arc2D.Double(x,y,w,h,a,b,Arc2D.PIE));}
    public void drawPolyline(int[] x,int[] y,int n){
        if(n<1)return;var p=new Path2D.Double();p.moveTo(x[0],y[0]);for(int i=1;i<n;i++)p.lineTo(x[i],y[i]);draw(p);
    }
    public void drawPolygon(int[] x,int[] y,int n){draw(new Polygon(x,y,n));}
    public void fillPolygon(int[] x,int[] y,int n){fill(new Polygon(x,y,n));}
    public Graphics create(){return new CircuitVectors((Graphics2D)g.create(),ink);}
    public void dispose(){g.dispose();}
    public GraphicsConfiguration getDeviceConfiguration(){return g.getDeviceConfiguration();}
    public void setComposite(Composite v){g.setComposite(v);}
    public Composite getComposite(){return g.getComposite();}
    public void setPaint(Paint v){g.setPaint(v);}
    public Paint getPaint(){return g.getPaint();}
    public void setStroke(Stroke v){g.setStroke(v);}
    public Stroke getStroke(){return g.getStroke();}
    public void setRenderingHint(RenderingHints.Key k,Object v){g.setRenderingHint(k,v);}
    public Object getRenderingHint(RenderingHints.Key k){return g.getRenderingHint(k);}
    public void setRenderingHints(Map<?,?> m){g.setRenderingHints(m);}
    public void addRenderingHints(Map<?,?> m){g.addRenderingHints(m);}
    public RenderingHints getRenderingHints(){return g.getRenderingHints();}
    public void translate(int x,int y){g.translate(x,y);}
    public void translate(double x,double y){g.translate(x,y);}
    public void rotate(double a){g.rotate(a);}
    public void rotate(double a,double x,double y){g.rotate(a,x,y);}
    public void scale(double x,double y){g.scale(x,y);}
    public void shear(double x,double y){g.shear(x,y);}
    public void transform(AffineTransform t){g.transform(t);}
    public void setTransform(AffineTransform t){g.setTransform(t);}
    public AffineTransform getTransform(){return g.getTransform();}
    public void setBackground(Color v){g.setBackground(v);}
    public Color getBackground(){return g.getBackground();}
    public void clip(Shape v){g.clip(v);}
    public FontRenderContext getFontRenderContext(){return g.getFontRenderContext();}
    public Color getColor(){return g.getColor();}
    public void setColor(Color v){g.setColor(v);}
    public void setPaintMode(){g.setPaintMode();}
    public void setXORMode(Color v){throw unsupported();}
    public Font getFont(){return g.getFont();}
    public void setFont(Font v){g.setFont(v);}
    public FontMetrics getFontMetrics(Font f){return g.getFontMetrics(f);}
    public Rectangle getClipBounds(){return g.getClipBounds();}
    public void clipRect(int x,int y,int w,int h){g.clipRect(x,y,w,h);}
    public void setClip(int x,int y,int w,int h){g.setClip(x,y,w,h);}
    public Shape getClip(){return g.getClip();}
    public void setClip(Shape v){g.setClip(v);}
    public boolean hit(Rectangle r,Shape s,boolean on){return g.hit(r,s,on);}
    static UnsupportedOperationException unsupported(){return new UnsupportedOperationException("Non-vector operation in Logisim");}
    public void copyArea(int x,int y,int w,int h,int dx,int dy){throw unsupported();}
    public boolean drawImage(Image i,int a,int b,ImageObserver o){throw unsupported();}
    public boolean drawImage(Image i,int a,int b,Color c,ImageObserver o){throw unsupported();}
    public boolean drawImage(Image i,int a,int b,int d,int e,ImageObserver o){throw unsupported();}
    public boolean drawImage(Image i,int a,int b,int d,int e,Color c,ImageObserver o){throw unsupported();}
    public boolean drawImage(Image i,int a,int b,int d,int e,int f,int h,int j,int k,ImageObserver o){throw unsupported();}
    public boolean drawImage(Image i,int a,int b,int d,int e,int f,int h,int j,int k,Color c,ImageObserver o){throw unsupported();}
    public boolean drawImage(Image i,AffineTransform m,ImageObserver o){throw unsupported();}
    public void drawImage(BufferedImage i,BufferedImageOp op,int x,int y){throw unsupported();}
    public void drawRenderedImage(RenderedImage i,AffineTransform t){throw unsupported();}
    public void drawRenderableImage(RenderableImage i,AffineTransform t){throw unsupported();}
    static void write(Path models,String id,String fileName)throws Exception{
        Path source=models.resolve(fileName);
        var file=new Loader(null).openLogisimFile(source.toFile());
        var project=new com.cburch.logisim.proj.Project(file);
        var output=models.resolve(id+".vectors.gz");
        MessageDigest sha=MessageDigest.getInstance("SHA-256");
        try(var out=new DataOutputStream(new BufferedOutputStream(new GZIPOutputStream(Files.newOutputStream(output),65536)))){
            Ink ink=new Ink(out);
            out.writeBytes("CLVECT02");
            out.write(sha.digest(Files.readAllBytes(source)));
            out.write(sha.digest(Files.readAllBytes(models.resolve(id+".json"))));
            ink.integer(file.getCircuits().size());
            var order=Comparator.comparingInt((Component c)->c.getLocation().getX())
                .thenComparingInt(c->c.getLocation().getY()).thenComparing(c->c.getFactory().getName());
            for(var circuit:file.getCircuits()){
                var graphics=new BufferedImage(8,8,BufferedImage.TYPE_INT_ARGB).createGraphics();
                graphics.setRenderingHint(RenderingHints.KEY_ANTIALIASING,RenderingHints.VALUE_ANTIALIAS_ON);
                graphics.setRenderingHint(RenderingHints.KEY_TEXT_ANTIALIASING,RenderingHints.VALUE_TEXT_ANTIALIAS_ON);
                graphics.setColor(Color.BLACK);
                var b=circuit.getBounds(graphics).expand(24);
                ink.text(circuit.getName());
                for(int v:new int[]{b.getX(),b.getY(),b.getWidth(),b.getHeight(),circuit.getNonWires().size(),circuit.getWires().size()})ink.integer(v);
                var g=new CircuitVectors(graphics,ink);
                var context=new ComponentDrawContext(new Canvas(),circuit,new CircuitState(project,circuit),g,g,true);
                context.setShowColor(false);context.setShowState(false);
                Graphics wire=g.create();context.setGraphics(wire);circuit.wires.draw(context,null);wire.dispose();ink.end();
                for(var c:circuit.getNonWires().stream().sorted(order).toList()){
                    var loc=c.getLocation();
                    ink.text(c.getFactory() instanceof SubcircuitFactory sub?sub.getSubcircuit().getName():c.getFactory().getName());
                    ink.integer(loc.getX());ink.integer(loc.getY());
                    Graphics part=g.create();context.setGraphics(part);c.draw(context);part.dispose();ink.end();
                }
                g.dispose();
            }
            ink.integer(ink.shapes);ink.integer(ink.segments);ink.integer(ink.labels);
            System.out.println(id+" "+file.getCircuits().size()+" sheets, "+ink.shapes+" vector shapes, "+ink.segments+" path commands, "+ink.labels+" labels");
        }
    }
    public static void main(String[] args){
        try{
            System.setProperty("java.awt.headless","true");
            Path models=Path.of(args[0]);
            for(int i=1;i<args.length;i+=2)write(models,args[i],args[i+1]);
            System.exit(0);
        }catch(Throwable e){e.printStackTrace();System.exit(1);}
    }
}

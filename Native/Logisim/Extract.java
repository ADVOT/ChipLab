package com.cburch.logisim.circuit;

import com.cburch.logisim.comp.Component;
import com.cburch.logisim.comp.ComponentDrawContext;
import com.cburch.logisim.comp.EndData;
import com.cburch.logisim.data.Attribute;
import com.cburch.logisim.data.AttributeSet;
import com.cburch.logisim.data.Bounds;
import com.cburch.logisim.data.Location;
import com.cburch.logisim.file.Loader;
import com.cburch.logisim.instance.StdAttr;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import java.util.stream.*;
import java.security.MessageDigest;
import java.awt.image.BufferedImage;
import java.awt.Graphics2D;
import java.awt.RenderingHints;
import java.awt.Color;
import javax.imageio.ImageIO;

// Read-only adapter to Logisim 2.7.1. Use the simulator's actual bit-thread
// equivalence classes. That handles splitter permutations, tunnels and direct
// connections at identical locations without a second geometric router.
public final class Extract {
    private final Circuit circuit;
    static com.cburch.logisim.proj.Project project;
    private final Map<WireThread,Integer> threadIds = new IdentityHashMap<>();
    private final Map<Location,Map<Integer,Integer>> directIds = new HashMap<>();
    private int nextId = 0;
    Extract(Circuit c){circuit=c;}
    static String q(Object value){
        if(value==null)return "null";
        StringBuilder r=new StringBuilder("\"");
        for(char c:value.toString().toCharArray()){
            if(c=='"'||c=='\\')r.append('\\').append(c);
            else if(c<32)r.append(String.format("\\u%04x",(int)c));
            else r.append(c);
        }
        return r.append('"').toString();
    }
    static String xy(Location l){return l.getX()+","+l.getY();}
    static String bounds(Bounds b){return "["+b.getX()+","+b.getY()+","+b.getWidth()+","+b.getHeight()+"]";}
    @SuppressWarnings({"unchecked","rawtypes"})
    static String attr(AttributeSet attrs,Attribute a){
        Object x=attrs.getValue(a);
        if(x==null)return "null";
        try{return a.toStandardString(x);}catch(RuntimeException ex){return String.valueOf(x);}
    }
    String bits(Location p,int w){
        WireBundle b=circuit.wires.getWireBundle(p);
        if(b!=null)b=b.find();
        if(b!=null&&b.threads!=null&&b.threads.length>0){
            if(w>0&&w!=b.threads.length)throw new AssertionError("thread width "+circuit.getName()+p+" "+w+" vs "+b.threads.length);
            return Arrays.stream(b.threads).map(t->""+threadIds.computeIfAbsent(t.find(),k->nextId++)).collect(Collectors.joining(",","[","]"));
        }
        if(w<=0)w=circuit.getWidth(p).getWidth();
        var map=directIds.computeIfAbsent(p,k->new TreeMap<>());
        var out=new StringJoiner(",","[","]");
        for(int i=0;i<w;i++)out.add(""+map.computeIfAbsent(i,k->nextId++));
        return out.toString();
    }
    String part(Component c,Graphics2D g){
        var attrs=c.getAttributeSet();
        String type=c.getFactory().getName();
        var params=new StringJoiner(",","{","}");
        for(var a:attrs.getAttributes()){
            if(a.getName()==null||a.getName().isEmpty()||a.getName().equals("contents"))continue;
            String s=attr(attrs,a);
            if(s!=null&&s.length()<=2000)params.add(q(a.getName())+":"+q(s));
        }
        var ports=new StringJoiner(",","[","]");
        var labels=new HashMap<Location,String>();
        var inner=new HashMap<Location,Location>();
        if(c.getFactory() instanceof SubcircuitFactory sub){
            var offset=sub.getSubcircuit().getAppearance().getPortOffsets(attrs.getValue(StdAttr.FACING));
            for(var p:offset.entrySet()){
                inner.put(p.getKey().translate(c.getLocation().getX(),c.getLocation().getY()),p.getValue().getLocation());
                labels.put(p.getKey().translate(c.getLocation().getX(),c.getLocation().getY()),p.getValue().getAttributeValue(StdAttr.LABEL));
            }
            type=sub.getSubcircuit().getName();
        }
        for(EndData p:c.getEnds()){
            if(p==null)throw new AssertionError("null end");
            Location loc=p.getLocation();
            String label=labels.getOrDefault(loc,"");
            if(!labels.isEmpty()&&!labels.containsKey(loc))throw new AssertionError(type+" "+loc);
            ports.add("{\"at\":["+xy(loc)+"],\"dir\":"+q(p.isInput()?p.isOutput()?"io":"i":"o")+
               ",\"inside\":"+(inner.containsKey(loc)?"["+xy(inner.get(loc))+"]":"null")+",\"pin\":"+q(label)+",\"bits\":"+bits(loc,p.getWidth().getWidth())+"}");
        }
        return "{\"name\":"+q(type)+",\"sub\":"+(c.getFactory() instanceof SubcircuitFactory)+",\"pos\":["+xy(c.getLocation())+"],\"box\":"+bounds(c.getBounds(g))+",\"attrs\":"+params+",\"ports\":"+ports+"}";
    }
    String read(Path folder,String stem,int index,boolean raster) throws Exception{
        var bad=circuit.getWidthIncompatibilityData();
        if(bad!=null&&!bad.isEmpty())throw new AssertionError("width mismatch "+circuit.getName()+": "+bad);
        var test=new BufferedImage(8,8,BufferedImage.TYPE_INT_ARGB);
        Graphics2D g=test.createGraphics();
        Bounds bounds=circuit.getBounds(g).expand(24);
        var parts=new StringJoiner(",","[","]");
        var order=Comparator.comparingInt((Component c)->c.getLocation().getX()).thenComparingInt(c->c.getLocation().getY()).thenComparing(c->c.getFactory().getName());
        for(Component c:circuit.getNonWires().stream().sorted(order).toList())parts.add(part(c,g));
        var wires=new StringJoiner(",","[","]");
        for(Wire w:circuit.getWires().stream().sorted(Comparator.comparing((Wire w)->xy(w.getEnd0())+"/"+xy(w.getEnd1()))).toList()){
            wires.add("{\"ends\":["+xy(w.getEnd0())+","+xy(w.getEnd1())+"],\"bits\":"+bits(w.getEnd0(),0)+"}");
        }
        g.dispose();
        String png=stem+"-"+String.format("%02d",index)+".png";
        if(raster){
            int scale=Math.max(bounds.getWidth(),bounds.getHeight())>3100?1:2;
            BufferedImage img=new BufferedImage(bounds.getWidth()*scale,bounds.getHeight()*scale,BufferedImage.TYPE_INT_ARGB);
            g=img.createGraphics();
            g.setRenderingHint(RenderingHints.KEY_ANTIALIASING,RenderingHints.VALUE_ANTIALIAS_ON);
            g.setRenderingHint(RenderingHints.KEY_TEXT_ANTIALIASING,RenderingHints.VALUE_TEXT_ANTIALIAS_ON);
            g.setColor(Color.WHITE);g.fillRect(0,0,img.getWidth(),img.getHeight());g.scale(scale,scale);g.translate(-bounds.getX(),-bounds.getY());
            g.setColor(Color.BLACK);
            var context=new ComponentDrawContext(new java.awt.Canvas(),circuit,new CircuitState(project,circuit),g,g,true);
            context.setShowColor(false);context.setShowState(false);
            circuit.draw(context,null);
            g.dispose();
            ImageIO.write(img,"PNG",folder.resolve(png).toFile());
        }
        System.out.println(stem+" / "+circuit.getName()+" parts="+circuit.getNonWires().size()+" wires="+circuit.getWires().size()+" threads="+nextId+"   "+bounds);
        return "{\"name\":"+q(circuit.getName())+",\"count\":"+nextId+",\"box\":"+bounds(bounds)+",\"diagram\":"+q(png)+",\"parts\":"+parts+",\"wires\":"+wires+"}";
    }
    public static void main(String[] args){
        int exit=0;
        try{
            System.setProperty("java.awt.headless","true");
            var source=Path.of(args[0]);var dir=Path.of(args[1]);String stem=args[2];
            Files.createDirectories(dir);
            var file=new Loader(null).openLogisimFile(source.toFile());
            String sha=HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(Files.readAllBytes(source)));
            project=new com.cburch.logisim.proj.Project(file);
            var modules=new StringJoiner(",\n","[","]");
            int n=0;
            for(var c:file.getCircuits()){
                boolean render=args.length<4||("top".equals(args[3])&&c==file.getMainCircuit());
                modules.add(new Extract(c).read(dir,stem,n++,render));
            }
            Files.writeString(dir.resolve(stem+".json"),"{\"original\":"+q(source.getFileName())+",\"sha256\":"+q(sha)+",\"main\":"+q(file.getMainCircuit().getName())+",\"modules\":"+modules+"}\n",StandardCharsets.UTF_8);
        }catch(Throwable e){e.printStackTrace();exit=1;}
        System.exit(exit);
    }
}

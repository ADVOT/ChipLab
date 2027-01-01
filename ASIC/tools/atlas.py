"""Build the offline microscope database *from the final DEF and GDS*.

Staffing each master with a solved switch graph is not sufficient: verify the
placements and pin bindings, then physically label metal using the GDS masks.
The reviewer can reconstruct every instance, master and routing rectangle.
"""
from extract_cells import *
import struct,gzip
from array import array
from collections import Counter,defaultdict
import numpy as np

TOOLS=Path(__file__).parent
def field(text,key):
    m=re.search(r'^'+key+r'\s+(\d+)\s*;(.*?)^END '+key+r'\b',text,re.M|re.S)
    if not m:raise ValueError('DEF section '+key)
    entries=re.findall(r'^\s*-\s+([^;]+);',m[2],re.M)
    if len(entries)!=int(m[1]):raise ValueError((key,len(entries),int(m[1])))
    return entries

def clean(n):
    return n.replace('\\','')

class Def:
    def __init__(self,path):
        text=path.read_text()
        if not re.search(r'UNITS DISTANCE MICRONS 1000\s*;',text):raise ValueError('unsupported DEF units')
        bounds=[int(n) for n in re.findall(r'-?\d+',re.search('DIEAREA([^;]+);',text,re.S)[1])]
        if len(bounds)!=4 or bounds[:2]!=[0,0]:raise ValueError(bounds)
        self.width,self.height=bounds[2:]
        self.placed={}
        self.by_name={}
        self.nets=['VGND','VPWR']
        self.named={name:i for i,name in enumerate(self.nets)}
        self.terms={}
        self.ports={}
        self.fan=Counter()
        self.padShapes=[]
        for line in field(text,'COMPONENTS'):
            name,full=line.split()[:2]
            name=clean(name)
            m=re.search(r'\+\s+(?:PLACED|FIXED|COVER)\s+\(\s*(-?\d+)\s+(-?\d+)\s*\)\s+(\w+)',line)
            if not m:raise ValueError(line[:150])
            if not full.startswith(CELL):raise ValueError(full+' unsupported master')
            key=full.removeprefix(CELL)
            inst=(key,int(m[1]),int(m[2]))
            if inst in self.placed or name in self.by_name:raise ValueError('duplicate placement')
            self.placed[inst]=(name,m[3]);self.by_name[name]=inst
        for line in field(text,'NETS'):
            key=clean(line.split()[0]);nid=self.net(key)
            used=line.split('+',1)[0]
            for instance,pin in re.findall(r'\(\s*(\S+)\s+(\S+)\s*\)',used):
                instance,pin=clean(instance),clean(pin)
                if instance=='PIN':
                    self.ports[pin]=nid
                else:
                    if instance not in self.by_name:raise KeyError(instance)
                    if self.terms.setdefault((instance,pin),nid)!=nid:raise ValueError((instance,pin,'two nets'))
                self.fan[nid]+=1
        # Ports use the actual DEF pin landing shapes as electrical probes,
        # never as display geometry. GDS is the source of every displayed track.
        for line in field(text,'PINS'):
            pin=clean(line.split()[0]);key=re.search(r'\+\s+NET\s+(\S+)',line)
            if not key:continue
            nid=self.net(clean(key[1]))
            if nid>1:self.ports[pin]=nid
            for fragment in re.split(r'\+\s+PORT\b',line):
                where=re.search(r'\+\s+(?:PLACED|FIXED)\s+\(\s*(-?\d+)\s+(-?\d+)\s*\)\s+(\w+)',fragment)
                if not where:continue
                x,y,rot=int(where[1]),int(where[2]),where[3]
                for piece in re.finditer(r'\+\s+LAYER\s+(\w+)[^(]*\(\s*(-?\d+)\s+(-?\d+)\s*\)\s+\(\s*(-?\d+)\s+(-?\d+)\s*\)',fragment):
                    z=LABELS[piece[1]]
                    xa,ya,xb,yb=map(int,piece.groups()[1:])
                    if rot!='N':raise ValueError((pin,rot))
                    self.padShapes.append([z,nid,xa+x,ya+y,xb+x,yb+y])
    def net(self,name):
        if name not in self.named:
            self.named[name]=len(self.nets);self.nets.append(name)
        return self.named[name]

def check_masks(layout,cell,ref,other):
    for ln,dt,key in LAYER:
        r1=k.Region(cell.begin_shapes_rec(layout.layer(ln,dt)))
        r2=k.Region(other.begin_shapes_rec(ref.layer(ln,dt)))
        if not (r1^r2).is_empty():raise ValueError(f'GDS master {cell.name} differs from PDK on {key}')

def place(layout,top,d,db,hard):
    seen=set();placed=[]
    ref=k.Layout();ref.read(str(GDS))
    for it in top.each_inst():
        master=it.cell
        if not master.name.startswith(CELL):continue
        name=master.name.removeprefix(CELL)
        if name not in hard:
            m=db[name]
            other=ref.cell(CELL+name)
            check_masks(layout,master,ref,other)
            # GDS stream-out may elide text on internal pin markers. The masks
            # are required to be identical. Use the matching PDK pin texts.
            hard[name]=extract(ref,m)
            hard[name]['pins']=m.pins
        data=hard[name]
        width,height=data['width'],data['height']
        for trans in it.cell_inst.each_trans():
            u=trans.trans(k.Vector(1,0));v=trans.trans(k.Vector(0,1))
            if u.y or v.x:raise ValueError('rotated placement outside row orientation')
            flip=(1 if u.x<0 else 0)|(2 if v.y<0 else 0)
            bbox=k.Box(0,0,width,height).transformed(trans)
            key=(name,bbox.left,bbox.bottom)
            inst,orient=d.placed[key]
            if inst in seen or orient!=['N','FN','FS','S'][flip]:
                raise ValueError((inst,key,orient,flip))
            seen.add(inst)
            pins=[]
            for port in data['pins']:
                if port in POWER:nid=POWER[port]
                else:nid=d.terms.get((inst,port),-1)
                if nid==-1 and port in data['input'] and port!='DIODE':
                    raise ValueError(('open input',inst,port))
                pins.append(nid)
            placed.append((name,inst,bbox.left,bbox.bottom,flip,pins))
    if seen!=d.by_name.keys():
        raise ValueError(f'GDS missing DEF placements {sorted(d.by_name.keys()-seen)[:10]}')
    # Physical order is stable under changes to file or hierarchy iteration order.
    placed.sort(key=lambda q:(q[3],q[2],q[1]))
    return placed

def routing(layout,top):
    # Include all non-stdcell geometry, including any separate via instances.
    for z in range(8,19):
        ln,dt,_=LAYER[z]
        it=top.begin_shapes_rec(layout.layer(ln,dt))
        it.unselect_cells(CELL+'*')
        # raw mode avoids merging coincident electrical rectangles with
        # different provenance merely for the sake of prettier pictures.
        region=k.Region(it)
        for p in region.each():
            for b in rects(p):yield (z,-1,*b)

def metal(d,defn,routes,placed,hard):
    exe=BASE/'metal_graph'
    code=TOOLS/'metal_graph.cpp'
    if not exe.exists() or code.stat().st_mtime>exe.stat().st_mtime:
        cmd(['g++','-std=c++20','-O3','-Wall','-Wextra',code,'-o',exe],d.root,'metal-build.log')
    seeds={}
    for name,m in hard.items():
        pos={m['nodes'].index(label):j for j,label in enumerate(m['pins'])}
        seeds[name]=[(z,pos[n],x,y,u,v) for z,n,x,y,u,v in m['shapes'] if 8<=z<=18 and n in pos]
    top=len(routes)
    # Use small batches to bound peak memory independent of total cell count.
    fmt=struct.Struct('<6i')
    path=d.root/'shapes.bin'
    with path.open('wb') as f:
        f.write(bytes(12))
        routes.tofile(f)
        for row in defn.padShapes:f.write(fmt.pack(*row))
        for name,inst,x,y,flip,pins in placed:
            m=hard[name];w=m['width'];h=m['height']
            for z,k0,l,b,r,t in seeds[name]:
                nid=pins[k0]
                if nid<0:continue
                if flip&1:l,r=w-r,w-l
                if flip&2:b,t=h-t,h-b
                f.write(fmt.pack(z,nid,l+x,b+y,r+x,t+y))
        n=(f.tell()-12)//24
        f.seek(0);f.write(struct.pack('<3i',n,top,len(defn.nets)))
    cmd([exe,'shapes.bin','metal.ids','metal-report.json'],d.root,'metal.log')
    r=load(d.root/'metal-report.json')
    print((d.root/'metal.log').read_text().strip(),flush=True)
    islands=r.pop('islands')
    r['split']={defn.nets[n]:v for n,v in enumerate(islands) if v>1}
    r['unresolved']=[defn.nets[n] for n,v in enumerate(islands) if v==0 and defn.fan[n]>1]
    r['nets']=len(islands)
    r['connected']=sum(v==1 for v in islands)
    r['pinShapes']=len(defn.padShapes)
    r['result']='PASS' if not any(r[k] for k in ('conflicts','unbridged','unseeded','split','unresolved')) else 'REVIEW'
    save(d.out/'metal-check.json',r)
    if r['result']!='PASS':
        print('Metal connectivity pending',str(r['examples'])[:300],list(r['split'].items())[:6],r['unresolved'][:6])
        raise ValueError('layout metal labels failed independent verification')
    routes[:,1]=np.fromfile(d.root/'metal.ids',dtype=np.int32)
    return r


def atlas(d):
    layout=k.Layout()
    file=d.out/(d.name+'.gds')
    path=d.out/(d.name+'.def')
    print('Reading',d.name,flush=True)
    design=Def(path)
    layout.read(str(file))
    top=layout.cell(d.name)
    if top is None or abs(layout.dbu-.001)>1e-10:raise ValueError('GDS top/units mismatch')
    db=library()
    hard={}
    placed=place(layout,top,design,db,hard)
    masters=sorted(hard)
    ids={n:i for i,n in enumerate(masters)}
    cnt=Counter(p[0] for p in placed)
    def total(field):return sum(cnt[n]*hard[n][field] for n in masters)
    report={'top':d.name,'width':design.width,'height':design.height,
        'gds':digest(file),'def':digest(path),'library':digest(GDS),'spice':digest(SPICE),
        'masters':dict(cnt),'instances':len(placed),'transistors':total('matched'),
        'nmos':sum(cnt[n]*sum(not t['p'] for t in hard[n]['mos']) for n in masters),
        'contactsInsideCells':total('contacts'),'staticByCell':total('static'),
        'layers':[z[2] for z in LAYER],'gateNetworkMatches':total('matched')}
    report['pmos']=report['transistors']-report['nmos']
    report['decapMos']=sum(cnt[n]*len(hard[n]['mos']) for n in masters if n.startswith('decap'))
    report['logicMos']=report['transistors']-report['decapMos']
    if (d.src/'fabric.json').exists():
        f=load(d.src/'fabric.json')
        report.update(logisim=f['logisim'],logisimSha=f['logisimSha'],rtlSha=f['rtlSha'])
    else:report.update(logisim='',logisimSha='',rtlSha=digest(d.rtl))
    print(len(placed),'GDS ↔ DEF placements;',total('matched'),'GDS ↔ SPICE MOS;',len(hard),'masters',flush=True)
    tracks=np.asarray(array('i',(i for r in routing(layout,top) for i in r)),dtype=np.int32).reshape((-1,6))
    report['routingRectangles']=len(tracks)
    report['routeLayers']={LAYER[i][2]:int(np.sum(tracks[:,0]==i)) for i in range(8,19)}
    save(d.out/'geometry.json',report)
    verification=metal(d,design,tracks,placed,hard)
    report['wireCheck']=verification['result']
    report['nets']=len(design.nets)
    report['ports']=len(design.ports)
    save(d.out/'geometry.json',report)
    # No assembly of fake display geometry. The C# consumer only transforms
    # the master rectangles and uses these immutable conductor masks.
    header={'schema':4,'key':d.key,'report':report,'library':[hard[s] for s in masters],
        'layers':LAYER,'ports':design.ports}
    payload=json.dumps(header,ensure_ascii=False,separators=(',',':')).encode()
    dest=ASIC.parent/'Native'/'Silicon'
    dest.mkdir(exist_ok=True)
    datafile=dest/(d.key+'.die.gz')
    with datafile.open('wb') as stream, gzip.GzipFile(fileobj=stream,mode='wb',compresslevel=5,mtime=0) as out:
        def number(n):out.write(struct.pack('<i',n))
        def string(s):
            v=s.encode('utf8');number(len(v));out.write(v)
        out.write(b'CLGDS004')
        number(len(payload));out.write(payload)
        number(len(design.nets))
        for name in design.nets:string(name)
        number(len(placed))
        for master,inst,x,y,flip,pins in placed:
            string(inst);out.write(struct.pack('<iiii',ids[master],x,y,flip))
            out.write(struct.pack('<'+'i'*len(pins),*pins))
        number(len(tracks));out.write(tracks.astype('<i4',copy=False).tobytes())
        out.write(b'END4')
    print('PASS',d.name,'atlas',datafile.stat().st_size,'bytes',flush=True)
    report['atlasSha']=digest(datafile)
    save(d.out/'geometry.json',report)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('designs',nargs='*')
    args=ap.parse_args()
    for key in args.designs or IDS:atlas(Design(key))

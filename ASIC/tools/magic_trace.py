"""Close the link from each visible transistor to Magic's GDS extraction.

The top-level use transform and *all* local channel rectangles must agree
with the separate KLayout mask reader. Keep all interchangeable, same-net
parallel SPICE device names. Arbitrary file order is not physical identity.
"""
from sky_cells import *
from array import array
import struct, gzip, argparse
NATIVE=ASIC.parent/'Native'
DIES=NATIVE/'Silicon'
def must(b,why):
    if not b:raise ValueError(why)

def locate(d,p):
    candidates=[BASE/d.key]+[x/d.key for x in Path('/work').glob('chiplab*')]+[p/d.key for p in Path('/mnt/d/work/ChipLab-EDA').glob('*') if p.is_dir()]
    for folder in candidates:
        for where in (folder/'runs'/p['extraction']).glob('*-magic-spiceextraction/extraction'):
            if (where/(d.name+'.ext')).exists():return where
    raise FileNotFoundError(p['extraction']+' GDS extraction directory')

def logical_lines(path):
    prev=None
    with path.open() as stream:
        for l,raw in enumerate(stream,1):
            s=raw.strip()
            if s.startswith('+'):
                prev=prev[0],prev[1]+' '+s[1:].strip()
            else:
                if prev and prev[1] and not prev[1].startswith('*'):yield prev
                prev=l,s
    if prev and prev[1]:yield prev

def chip(path):
    with gzip.open(path,'rb') as s:
        def num():return struct.unpack('<i',s.read(4))[0]
        def string():return s.read(num()).decode()
        must(s.read(8)==b'CLGDS004','geometry schema')
        h=json.loads(string())
        nets=[string() for _ in range(num())]
        n=num();by_name={};by_position={};masters=h['library']
        for j in range(n):
            name=string()
            m,x,y,flip=struct.unpack('<4i',s.read(16))
            key=(m,x,y,flip)
            count=len(masters[m]['pins'])
            pins=struct.unpack('<'+str(count)+'i',s.read(count*4))
            by_name[name]=(j,m,pins);by_position[key]=name
        must(n==len(by_name)==len(by_position)==h['report']['instances'],'duplicate placement')
    return h,nets,by_name,by_position

def split_models(stream,top):
    models={};block=None
    for line,t in stream:
        if t.startswith('.subckt'):
            name=t.split()[1]
            if name==top:return models,t.split()[2:]
            block=name.removeprefix(CELL);must(block not in models,name);models[block]=[]
        must(block is not None,'unexpected statement '+t[:40])
        models[block].append((line,t))
        if t.startswith('.ends'):block=None
    raise ValueError('missing top circuit')

def ext_devices(path):
    # _01v8 process and dimensions are independently checked against the
    # channel intersections. The Magic scale line is in units of 1e-6 cm.
    lines=path.read_text().splitlines()
    must('tech sky130A' in lines and 'scale 1000 1 500000' in lines,'unexpected extraction grid')
    for line,s in enumerate(lines,1):
        if not s.startswith('device '):continue
        q=s.replace('"','').split()
        if q[1]=='rsubckt' or 'diode' in q[2]:continue
        must(q[1]=='msubckt' and len(q)==19,'bad ext device '+s)
        x,y,xx,yy=map(int,q[3:7]);l,w=(int(a.split('=')[1]) for a in q[7:9])
        must(xx==x+1 and yy==y+1 and q[7].startswith('l=') and q[8].startswith('w='),'marker')
        yield (x*5,y*5,(x+l)*5,(y+w)*5),(line,q[2].removeprefix('sky130_fd_pr__'),[q[16],q[10],q[13],q[9]])

def match_master(d,src,rows):
    name=d['name'];n=d['nodes']
    m=Master('\n'.join(t for line,t in rows))
    must(m.name==name and set(m.pins)==set(d['pins']),name+' ports')
    ext=list(ext_devices(src))
    markers=dict(ext)
    must(len(markers)==len(m.mos)==len(ext)==len(d['mos']),name+' MOS counts disagree')
    if not ext:
        if name.startswith('conb'):must(len(m.other)==2,name)
        elif name=='diode_2':must(len(m.other)==1,name)
        else:must(not m.other,'unknown device '+name)
        return dict(pins=m.pins,nodes=[],devices=[])
    must(not m.other,name+' unsupported device')
    expected={}
    for j,p in enumerate(d['pins']):expected[p]={j}
    def constrain(w,sites):
        values=expected.setdefault(w,set(sites));values.intersection_update(sites)
        must(values,name+' pin '+w+' conflict')
    trans=defaultdict(list)
    spice={}
    for t,(line,s) in zip(m.mos,rows[1:-1],strict=True):
        trans[(t.model,t.length,t.width,t.g,t.b,*sorted([t.s,t.d]))].append(t.ident)
        spice[t.ident]=dict(id=t.ident,line=line,text=s)
    physical=[];picked=Counter()
    for mos in d['mos']:
        box=tuple(mos['box'])
        must(box in markers,name+' missing rectangle '+str(box))
        line,model,terminals=markers.pop(box)
        must(model==mos['model'],name+' model '+model)
        drain,gate,source,bulk=terminals
        constrain(gate,[mos['gate']]);constrain(bulk,[mos['bulk']])
        for t in [source,drain]:constrain(t,[mos['source'],mos['drain']])
        sig=(model,box[2]-box[0],box[3]-box[1],gate,bulk,*sorted([source,drain]))
        candidates=trans[sig]
        must(candidates,name+' no SPICE name '+str(sig))
        picked[sig]+=1
        physical.append(dict(id=mos['id'],box=list(box),marker=line,ds=terminals,
                        names=[spice[a] for a in candidates]))
    must(not markers and picked==Counter({t:len(v) for t,v in trans.items()}),name+' SPICE multiplicity')
    while any(len(v)>1 for v in expected.values()):
        fixed={next(iter(v)) for v in expected.values() if len(v)==1}
        before=sum(map(len,expected.values()))
        for v in expected.values():
            if len(v)>1:v.difference_update(fixed)
        must(sum(map(len,expected.values()))<before,name+' unresolved terminal permutation')
    to_id={k:next(iter(v)) for k,v in expected.items()}
    must(sorted(to_id.values())==list(range(len(n))),name+' not a pin bijection')
    for item,mos in zip(physical,d['mos']):
        a,g,b,c=[to_id[t] for t in item['ds']]
        must(g==mos['gate'] and c==mos['bulk'] and sorted([a,b])==sorted([mos['drain'],mos['source']]),name+' electrode')
        item['pins']=[a,g,b,c]
    return dict(pins=m.pins,nodes=sorted(to_id,key=to_id.get),devices=physical)

def archive(file,items):
    with file.open('wb') as raw,gzip.GzipFile(fileobj=raw,mode='wb',mtime=0,compresslevel=4) as f:
        for q in items:f.write(q)

def run(key):
    d=Design(key);file=DIES/(key+'.die.gz');g=load(d.out/'geometry.json');p=load(d.out/'physical.json')
    src=locate(d,p);netlist=d.out/(d.name+'.spice')
    must(digest(file)==g['atlasSha'] and g['gds']==p['gds'] and digest(netlist)==p['hashes'][netlist.name],'revision mismatch')
    h,nets,labels,loc=chip(file);lib=h['library']
    masters={m['name']:i for i,m in enumerate(lib)}
    stream=logical_lines(netlist)
    sub,ports=split_models(stream,d.name)
    refs={};out=d.out/'origin';out.mkdir(exist_ok=True)
    sources={}
    for name,rows in sub.items():
        cell=src/(CELL+name+'.ext')
        refs[name]=match_master(lib[masters[name]],cell,rows)
        shutil.copyfile(cell,out/cell.name)
        sources[cell.name]=digest(cell)
    top=src/(d.name+'.ext')
    usefile=out/'placements.txt.gz'
    vias=Counter()
    poses={};code=array('i',[-1,-1,-1])*len(labels)
    def positions():
        summary=set()
        with top.open() as f:
            for line,s in enumerate(f,1):
                if line<8:summary.add(s.strip())
                if not s.startswith('use '):continue
                _,master,tag,*coords=s.split()
                if master.startswith('VIA_'):
                    vias[master]+=1;continue
                name=master.removeprefix(CELL);i=masters[name];m=lib[i]
                a,b,x,c,e,y=map(int,coords)
                must(abs(a)==abs(e)==1 and b==c==0 and tag.startswith(master+'_'),'bad use '+s)
                x=5*x-(m['width'] if a<0 else 0);y=5*y-(m['height'] if e<0 else 0)
                pos=(i,x,y,int(a<0)+2*int(e<0))
                must(pos in loc and tag not in poses,'transform '+tag)
                sym=loc.pop(pos);j,_,_=labels[sym]
                code[3*j]=int(tag[len(master)+1:]);code[3*j+1]=line
                poses[tag]=sym
                yield f'{line}\t{s}'.encode()
        must('tech sky130A' in summary and 'scale 1000 1 500000' in summary,'top grid mismatch')
    archive(usefile,positions());sources[usefile.name]=digest(usefile)
    must(not loc and len(poses)==len(labels),'incomplete placement map')
    alias={};inverse={};orphan={};checked=0
    def bind(w,n,at):
        if n<0:
            must(w not in alias and w not in orphan,'unconnected output shorted '+at+' '+w)
            orphan[w]=at
            return
        must(w not in orphan and alias.setdefault(w,n)==n and inverse.setdefault(n,w)==w,
              'split or short '+at+' '+str(n)+' '+w+' '+str(inverse.get(n))+' '+str(alias.get(w)))
    for pin in ports:bind(pin,{'VGND':0,'VPWR':1}.get(pin,h['ports'].get(pin)),'port '+pin)
    must(set(ports)==set(h['ports'])|{'VGND','VPWR'},'port names')
    count=0;ambiguous=0;active=0;diodes=0;resistors=0
    for line,t in stream:
        if t.startswith('.ends'):break
        raw,*pins,full=t.split();tag=raw[1:]
        sym=poses.pop(tag);j,i,conns=labels[sym]
        m=lib[i];master=m['name']
        must(raw.startswith('X') and full==CELL+master and code[3*j+2]==-1 and len(pins)==len(conns),raw)
        code[3*j+2]=line
        ref=refs[master]
        for name,w in zip(ref['pins'],pins,strict=True):
            bind(w,conns[m['pins'].index(name)],sym+'.'+name);checked+=1
        count+=len(m['mos']);active+=1
        ambiguous+=sum(len(t['names'])>1 for t in ref['devices'])
        diodes+=int(master=='diode_2');resistors+=2*int(master.startswith('conb'))
    off=Counter()
    for name in poses.values():
        j,i,pins=labels[name];m=lib[i]
        must(not m['mos'] and m['name'].startswith(('fill_','tap')),'lost SPICE device '+name)
        off[m['name']]+=1
    must(count==g['transistors'] and len(alias)==len(inverse)==len(nets) and set(inverse)==set(range(len(nets))),
         (d.key,count,g['transistors'],len(alias),len(inverse),len(nets),[nets[i] for i in range(len(nets)) if i not in inverse][:12]))
    header=dict(schema=1,key=key,atlas=g['atlasSha'],gds=g['gds'],spice=digest(netlist),extraction=p['extraction'],
        instances=len(labels),calls=active,pins=checked,unused=len(orphan),nets=len(alias),mos=count,
        viaMacros=dict(vias),parallel=ambiguous,diodes=diodes,resistors=resistors,mechanical=dict(off),masters=refs)
    result=DIES/(key+'.magic.gz')
    def blocks():
        data=json.dumps(header,sort_keys=True,separators=(',',':')).encode()
        yield b'CLMAG001'+struct.pack('<i',len(data))+data
        yield code.tobytes()
        for i in range(len(nets)):
            s=inverse[i].encode();yield struct.pack('<i',len(s))+s
        yield b'MEND'
    archive(result,blocks())
    header.pop('masters')
    save(out/'verified.json',dict(**header,status='PASS',inputs=sources,top=digest(top),index=digest(result),
         reader=digest(Path(__file__)),sky=digest(Path(__file__).with_name('sky_cells.py')),
         note='Each Magic use transform, each channel anchor and full terminal incidence checked. Parallel indistinguishable SPICE devices retain all aliases.'))
    print('PASS origin',key,len(labels),'placements,',count,'MOS,',ambiguous,'parallel,',len(alias),'nets,',checked,'pins,',len(orphan),'unused',flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('designs',nargs='+',choices=IDS)
    for k in ap.parse_args().designs:run(k)

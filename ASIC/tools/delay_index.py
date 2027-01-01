"""Bind actual OpenSTA SDF terminal-to-terminal arcs to the *same* GDS/DEF.
Rows are ordered by placed instance and formal input. All values in ps.
Zero is preserved as a reported zero. 65535 is a missing or inapplicable arc.
"""
from foundation import *
import argparse, re, struct, gzip, math
from array import array
from concurrent.futures import ProcessPoolExecutor

SILICON=ASIC.parent/'Native/Silicon'
MISSING=65535
CORNERS=[r+'_'+p for r in ('nom','min','max') for p in ('tt_025C_1v80','ff_n40C_1v95','ss_100C_1v60')]
def read_atlas(d):
    file=SILICON/(d.key+'.die.gz')
    with gzip.open(file,'rb') as f:
        def ints(n):return struct.unpack('<'+'i'*n,f.read(4*n))
        def integer():return ints(1)[0]
        def string():return f.read(integer()).decode()
        if f.read(8)!=b'CLGDS004':raise ValueError('atlas version')
        h=json.loads(string())
        names=[string() for n in range(integer())]
        eps=dict(h['ports']);masters={};inputs={};pins=[];required=set()
        for i in range(integer()):
            name=string();j,x,y,flip=ints(4)
            m=h['library'][j];masters[name]=m
            for pin,net in zip(m['pins'],ints(len(m['pins']))):
                if net>=0:eps[name+'.'+pin]=net
            for pin in m['input']:
                label=name+'.'+pin
                idx=len(inputs);inputs[label]=idx
                pins.append((name,pin,m,eps.get(label,-1)))
                if m['output'] and (not m['sequential'] or pin=='CLK'):required.add(idx)
    if h['key']!=d.key:raise ValueError('atlas id')
    return h,names,eps,masters,inputs,pins,required

EVT=re.compile(r'^\s*\((IOPATH|INTERCONNECT|INSTANCE|CELLTYPE)\s+([^\n]*?)\)\s*$')
DELAY=re.compile(r'\(([^()]*)\)')
def bins(v):
    if not v:return MISSING
    t=v.split(':')
    if len(t) not in (1,3):raise ValueError(v)
    z=t[0] if len(t)==1 else t[1]
    if not z:return MISSING
    p=float(z)*1000
    if not 0<=p<MISSING or abs(p-round(p))>.0001:raise ValueError(v)
    return round(p)
def delays(s):
    pieces=DELAY.findall(s)
    if len(pieces)==1:
        k=bins(pieces[0]);return k,k
    if len(pieces)!=2:raise ValueError(s)
    return bins(pieces[0]),bins(pieces[1])

def corner_data(d,atlas,corner,ph):
    h,names,eps,masters,inputs,pins,required=atlas
    f=d.out/'timing'/(corner+'.sdf.gz')
    src=digest(f)
    if src!=ph['hashes']['timing/'+f.name]:raise ValueError('SDF digest')
    text=gzip.decompress(f.read_bytes()).decode()
    if '(TIMESCALE 1ns)' not in text or f'(DESIGN "{d.name}")' not in text or '(COND' in text:
        raise ValueError('unexpected SDF dialect or unit')
    instance=None
    records=[[MISSING]*4 for _ in pins]
    kind=None
    endpoints=set()
    ports={}
    io=rep=nint=0
    for line in text.splitlines():
        m=EVT.fullmatch(line)
        if not m:continue
        typ,body=m.groups()
        if typ=='CELLTYPE':
            kind=body.strip('"').removeprefix(CELL)
        elif typ=='INSTANCE':
            instance=body
            if masters[instance]['name']!=kind:raise ValueError((instance,kind))
        elif typ=='INTERCONNECT':
            a,b,v=body.split(maxsplit=2);nint+=1
            if b in endpoints or eps[a]!=eps[b]:raise ValueError((corner,a,b))
            endpoints.add(b)
            z=delays(v)
            if b in inputs:records[inputs[b]][0:2]=z
            elif b in h['ports']:ports[b]=list(z)
            else:raise ValueError((a,b))
        else:
            srcpin,dstpin,v=body.split(maxsplit=2);io+=1
            master=masters[instance]
            if dstpin not in master['output']:raise ValueError((kind,dstpin))
            row=records[inputs[instance+'.'+srcpin]]
            if row[2:]!=[MISSING]*2:rep+=1
            for ix,x in enumerate(delays(v),2):
                if x!=MISSING:row[ix]=max(row[ix] if row[ix]!=MISSING else 0,x)
    if text.count('(IOPATH ')!=io or text.count('(INTERCONNECT ')!=nint:raise ValueError('SDF lines were skipped')
    missingWire=[];missingArc=[]
    for j,(inst,pin,m,net) in enumerate(pins):
        if m['output'] and net>1 and MISSING in records[j][:2]:missingWire.append(inst+'.'+pin)
        if j in required and MISSING in records[j][2:]:missingArc.append(inst+'.'+pin)
    if missingWire or missingArc:
        raise ValueError((d.key,corner,len(missingWire),missingWire[:6],len(missingArc),missingArc[:6]))
    stats={'sha256':src,'id':corner,'interconnects':nint,'ioPaths':io,'parallel':rep,
        'signalPins':len(pins),'requiredCellArcs':len(required),'outputPads':ports,
        'reportedZero':sum(0 in records[i][2:] for i in required)}
    buf=array('H',(v for row in records for v in row))
    if buf.itemsize!=2 or struct.pack('=H',1)[0]!=1:raise ValueError('little endian 16-bit required')
    return stats,buf.tobytes()

def build(key):
    d=Design(key)
    ph=load(d.out/'physical.json')
    a=read_atlas(d)
    f=SILICON/(d.key+'.die.gz')
    if a[0]['report']['gds']!=ph['gds'] or digest(f)!=load(d.out/'geometry.json')['atlasSha']:
        raise ValueError('atlas changed')
    rows=[];blobs=[]
    for k in CORNERS:
        s,b=corner_data(d,a,k,ph)
        rows.append(s);blobs.append(b)
    report={'schema':1,'design':d.name,'gds':ph['gds'],'atlas':digest(f),'rows':len(a[5]),'corners':rows,
        'policy':'ps from typ slot of each OpenSTA 3.0 SDF. If multiple arcs share one pin pair use the largest for that polarity. Unannotated arcs never replaced by guessed delays.'}
    dest=SILICON/(d.key+'.delay.gz')
    head=json.dumps(report,separators=(',',':')).encode()
    with dest.open('wb') as file,gzip.GzipFile(fileobj=file,filename='',mode='wb',mtime=0,compresslevel=5) as out:
        out.write(b'CLSDF001'+struct.pack('<I',len(head))+head)
        for blob in blobs:out.write(blob)
        out.write(b'END1')
    report['index']=digest(dest)
    save(d.out/'delays.json',report)
    print(key,len(a[5]),'sink pins',len(rows),'SDFs',s['ioPaths'],'IOPATH',s['interconnects'],'wires per corner,',dest.stat().st_size,'bytes',flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('designs',nargs='*')
    ap.add_argument('-j',type=int,default=1)
    args=ap.parse_args()
    if args.j==1:
        for k in args.designs or IDS:build(k)
    else:
        with ProcessPoolExecutor(args.j) as pool:list(pool.map(build,args.designs or IDS))

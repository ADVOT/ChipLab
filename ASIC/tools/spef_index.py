"""Random access index of routed OpenRCX SPEF, without assigning fictitious
locations to lumped nodes. Validate *every* terminal against the GDS atlas.
Resistors in Ohms and all capacitor quantities in fF. A coupling capacitor
is stored in each endpoint's view, never twice within one net's capacitance.
"""
from foundation import *
import argparse, gzip, math, re, struct, zlib
from collections import Counter
from functools import lru_cache

PVT=('tt_025C_1v80','ff_n40C_1v95','ss_100C_1v60')
VARIANTS=('nom','min','max')
SILICON=ASIC.parent/'Native/Silicon'
CHUNK=128

def check(ok,label):
    if not ok:raise ValueError(label)

@lru_cache(None)
def liberty(pvt):
    file=HD/'lib'/(CELL[:-2]+'__'+pvt+'.lib')
    s=file.read_text()
    check('capacitive_load_unit(1.0000000000, "pf");' in s,'Liberty units')
    result={}
    for cell in s.split('\n    cell ("'+CELL)[1:]:
        name=cell.split('"',1)[0]
        for entry in cell.split('\n        pin ("')[1:]:
            pin=entry.split('"',1)[0]
            segment=entry.split('\n        }',1)[0]
            if 'direction : "input";' not in segment:continue
            def val(label):
                p=re.search(r'^            '+label+r'\s*:\s*([0-9.Ee+-]+);',segment,re.M)
                return float(p[1])*1000 if p else None
            up,down=val('rise_capacitance'),val('fall_capacitance')
            if up is not None and down is not None:result[name+'.'+pin]=[up,down]
    check(len(result)>100,pvt+' Liberty input pin capacitances')
    return dict(id=pvt,sha=digest(file),pins=result)

class ContactMap:
    def __init__(self,d):
        file=SILICON/(d.key+'.die.gz')
        self.sha=digest(file)
        self.geom=load(d.out/'geometry.json')
        check(self.geom['atlasSha']==self.sha,'GDS atlas mismatch')
        with gzip.open(file,'rb') as f:
            def nums(n):return struct.unpack('<'+'i'*n,f.read(4*n))
            def num():return nums(1)[0]
            def txt():return f.read(num()).decode()
            check(f.read(8)==b'CLGDS004','wrong atlas')
            h=json.loads(txt());check(h['key']==d.key,'key')
            self.names=[txt() for _ in range(num())]
            self.num={s:i for i,s in enumerate(self.names)}
            self.endpoint={};self.ports={}
            self.owners=[dict() for _ in self.names]
            self.caps=set()
            for term in load(d.out/'ports.json')['terminals']:
                n=term['net']
                if n<2:continue
                name=term['name']
                check(term['netName']==self.names[n] and h['ports'][name]==n,'terminal-to-DEF alias '+name)
                self.ports[name]=(n,-1)
                self.owners[n][-1]=('P',term['direction'][0],'')
            for i in range(num()):
                tag=txt();m=h['library'][nums(4)[0]]
                check(len(m['pins'])<=64,'pin code width')
                for j,(pin,n) in enumerate(zip(m['pins'],nums(len(m['pins'])))):
                    if n<2:continue
                    ident=i*64+j
                    direction='I' if pin in m['input'] else 'O'
                    check(direction=='I' or pin in m['output'],tag+' '+pin)
                    if direction=='I':self.caps.add(m['name']+'.'+pin)
                    self.endpoint[tag+':'+pin]=(n,ident)
                    self.owners[n][ident]=('I',direction,CELL+m['name'])
        self.nodes=len(self.names)
        self.labels=len(self.endpoint)+len(self.ports)
        self.table=[]
        for pvt in PVT:
            row=liberty(pvt)
            missing=self.caps-set(row['pins'])
            check(not missing,pvt+' incomplete Liberty '+str(missing))
            self.table.append(dict(row,pins={k:row['pins'][k] for k in sorted(self.caps)}))

def records(raw):
    pending=None
    for s in raw:
        if s.startswith('*D_NET '):
            check(pending==None,'nested network');pending=s.strip().split();lines=[[],[],[]];state=-1
        elif s.startswith('*END'):
            check(state==2 and pending is not None,'unexpected end')
            yield pending[1],float(pending[2]),lines
            pending=None
        elif s.startswith('*'):
            if s.startswith(('*P ','*I ')):lines[0].append(s.split())
            else:
                state+=1
                check(s.strip()==('*CONN','*CAP','*RES')[state],s)
        elif s.strip():lines[state].append(s.split())
    check(pending is None,'truncated SPEF')

def parse(d,atlas,variant,out):
    path=d.out/'timing'/(variant+'.spef.gz')
    digest_in=digest(path)
    reader=gzip.open(path,'rt',encoding='ascii')
    preamble=set()
    for s in reader:
        if s.startswith('*NAME_MAP'):break
        preamble.add(s.strip())
    for field in ('*DESIGN "'+d.name+'"','*C_UNIT 1 PF','*R_UNIT 1 OHM','*DELIMITER :',
        '*DESIGN_FLOW "NAME_SCOPE LOCAL" "PIN_CAP NONE"'):
        check(field in preamble,'unrecognized SPEF header '+field)
    lookup={}
    for line in reader:
        if not line.strip():
            if lookup:break
            continue
        key,value=line.split()
        check(key not in lookup,key)
        lookup[key]=value
    def name(t):
        if not t.startswith('*'):return t
        first,sep,pin=t.partition(':')
        return lookup[first]+sep+pin
    for s in reader:
        if s.strip():
            check(s.strip()=='*PORTS','missing port section')
            break
    found_ports={}
    for s in reader:
        if not s.strip():break
        token,direction=s.split()
        label=name(token)
        check(label not in found_ports,'duplicate port')
        found_ports[label]=direction
    check(found_ports=={label:atlas.owners[n][i][1] for label,(n,i) in atlas.ports.items()},'port directions')
    def resolve(token):
        s=name(token)
        if ':' not in s:return atlas.ports[s]
        t=s.rsplit(':',1)
        if t[1].isdigit():return (atlas.num[t[0]],-2-int(t[1]))
        return atlas.endpoint[s]
    wires=[None]*atlas.nodes
    pending={};pending_nodes=set();all_internal=set()
    nres=ncross=nnode=nend=0
    maximum=0
    for raw,total,(conn,caps,res) in records(reader):
        nm=name(raw);net=atlas.num[nm]
        if wires[net]!=None or net<2:raise ValueError('duplicate '+nm)
        terms=set();drivers=[]
        for kind,s,direction,*cell in conn:
            n,ident=resolve(s)
            if n!=net or ident in terms or cell and (len(cell)!=2 or cell[0]!='*D'):raise ValueError(nm+' connector')
            if atlas.owners[n][ident]!=(kind[1],direction,cell[1] if cell else ''):raise ValueError(nm+' pin mismatch '+s)
            terms.add(ident)
            if (direction=='I')==(kind=='*P'):drivers.append(ident)
        if terms!=atlas.owners[net].keys() or len(drivers)!=1:raise ValueError('incomplete endpoint set '+nm)
        nend+=len(terms)
        # Original endpoint codes are retained. Only within-record references
        # are compacted, with the single active driver in slot zero.
        root=drivers[0];gnd={};couplings=[];edges=[];counted=0.
        for row in caps:
            c=float(row[-1])*1000
            if c<0 or not math.isfinite(c):raise ValueError('bad C')
            counted+=c
            n,i=resolve(row[1])
            if len(row)==3:
                if n!=net or i in gnd:raise ValueError('bad shunt '+nm)
                gnd[i]=c
                if i< -1:all_internal.add((n,i))
                continue
            if len(row)!=4:raise ValueError('C format')
            m,j=resolve(row[2])
            if n!=net:n,i,m,j=m,j,n,i
            if n!=net or m==net:raise ValueError('bad cross capacitor '+nm)
            if j< -1:pending_nodes.add((m,j))
            couplings.append((i,m,j,c))
            # The other view must contain this exact pair, value and count.
            if n<m:mark=(n,i,m,j,c)
            else:mark=(m,j,n,i,c)
            cnt=pending.get(mark,0)+(1 if n<m else -1)
            if cnt:pending[mark]=cnt
            else:pending.pop(mark)
        check(math.isclose(counted,total*1000,abs_tol=1e-8,rel_tol=1.05e-5),'SPEF cap total '+nm)
        if not terms<=gnd.keys():raise ValueError('missing node cap '+nm)
        ids=[root]+[i for i in gnd if i!=root];pos={j:i for i,j in enumerate(ids)}
        parents=list(range(len(ids)))
        def find(i):
            while parents[i]!=i:
                parents[i]=parents[parents[i]];i=parents[i]
            return i
        for _,a,b,x in res:
            u,i=resolve(a);v,j=resolve(b);r=float(x)
            if u!=net or v!=net or i==j or not 0<r<math.inf:raise ValueError('resistance '+nm)
            a=pos[i];b=pos[j];a1=find(a);b1=find(b)
            if a1==b1:raise ValueError('loop in extracted tree '+nm)
            parents[b1]=a1;edges.append((a,b,r))
        if len(ids)!=len(edges)+1:raise ValueError('disconnected '+nm)
        nres+=len(edges);ncross+=len(couplings);nnode+=len(ids)
        maximum=max(maximum,len(ids))
        chunks=[struct.pack('<dHH',total*1000,len(ids),len(couplings))]
        chunks.extend(struct.pack('<id',v,gnd[v]) for v in ids)
        chunks.extend(struct.pack('<HHd',a,b,r) for a,b,r in edges)
        chunks.extend(struct.pack('<Hiid',pos[i],m,j,c) for i,m,j,c in couplings)
        wires[net]=b''.join(chunks)
    reader.close()
    check(nend==atlas.labels and not pending and pending_nodes<=all_internal and all(wires[2:]),'missing networks or coupling pair')
    offsets=[]
    for start in range(2,len(wires),CHUNK):
        group=wires[start:start+CHUNK]
        b=b''.join(struct.pack('<I',len(a))+a for a in group)
        offsets.append(out.tell())
        out.write(zlib.compress(b,4))
    offsets.append(out.tell())
    report=dict(rc=variant,sha=digest_in,nodes=nnode,resistors=nres,coupling=ncross//2,terminals=nend,
        maxNodes=maximum,offsets=offsets)
    print(d.key,variant,nnode,'nodes',nres,'R',ncross//2,'coupled C',maximum,'largest tree',flush=True)
    return report

def main(key):
    d=Design(key);a=ContactMap(d)
    sdc=d.out/'course.sdc'
    check('set_load 0.025 [all_outputs]' in sdc.read_text(),'external load')
    dest=SILICON/(key+'.rc')
    target=d.root/'spef.rc'
    with target.open('wb') as f:
        f.write(b'CLRC0001')
        tables=[parse(d,a,v,f) for v in VARIANTS]
        report=dict(schema=1,result='PASS',design=d.name,key=key,gds=a.geom['gds'],atlas=a.sha,
            script=digest(__file__),sdc=digest(sdc),nets=a.nodes,blocks=CHUNK,outputLoad=25.,
            variants=tables,liberty=a.table)
        header=json.dumps(report,sort_keys=True,separators=(',',':')).encode()
        f.write(header+struct.pack('<i',len(header))+b'RC01')
    shutil.copyfile(target,dest)
    report['index']=digest(dest)
    save(d.out/'spef.json',report)
    print('PASS',key,'SPEF + Liberty',a.labels,'terminals',dest.stat().st_size,'bytes',flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('designs',nargs='*')
    for k in ap.parse_args().designs or IDS:main(k)

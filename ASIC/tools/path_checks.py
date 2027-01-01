"""Reproduce OpenSTA timing paths at all signoff corners from retained post-route inputs.
Path reports keep the numerical sign of *each* external, clock, cell and wire term.
The C# side independently resolves all segments to terminals and polygons.
"""
from foundation import *
import argparse,collections,gzip,math,re
from concurrent.futures import ThreadPoolExecutor
from functools import lru_cache

TOOLS=ASIC/'tools'
DEST=ASIC.parent/'Native'/'Silicon'
SCENES=[rc+'_'+p for rc in ('nom','min','max') for p in ('tt_025C_1v80','ss_100C_1v60','ff_n40C_1v95')]
FAMS=['ports','storage','reset','carry']
def expect(ok,why):
    if not ok:raise ValueError('time path: '+str(why))

def tap(d):
    if d.key not in ('cpu','pipe','corex','pipex','mx1','mx5'):return ''
    f=load(d.src/'fabric.json')
    ids=[i for i,c in enumerate(f['cells']) if c[1]==3 and c[3]==15 and
         '/ALU' in f['parents'][str(c[2])] and 'Adder' in f['parents'][str(c[2])]]
    expect(len(ids)==1,ids)
    return f'U{ids[0]:06d}/X'

def names(n,probe):
    return [f+'-'+a for f in FAMS[:3 if n else 1] for a in ('max','min')]+(['carry-max'] if probe else [])

def path_file(path,probe):
    t=path.read_text()
    h=re.match(r'Startpoint: (\S+) .*\nEndpoint: (\S+) .*\nPath Group: (\S+)\nPath Type: (max|min)',t)
    expect(h,str(path))
    start,end,group,kind=h.groups()
    f=path.stem.split('-')[0]
    expect(group==('asynchronous' if f=='reset' else 'CLCLK') and path.stem==f+'-'+kind,path)
    start_at=t.index('-----')
    ar=re.search(r'([-0-9.]+) +data arrival time',t)
    req=re.search(r'([-0-9.]+) +data required time',t)
    slack=re.search(r'([-0-9.]+) +slack \((MET|VIOLATED)\)',t)
    a,b,s=[float(m[1]) for m in (ar,req,slack)]
    # OpenSTA accumulates in single precision. 0.2 ps is below SDF resolution.
    expect(abs((b-a if kind=='max' else a-b)-s)<.0002 and (s>=0)==(slack[2]=='MET'),path)
    def parse(rows,target):
        pins=[];terms={};value=0.
        for row in rows.splitlines():
            fields=row.split()
            if not fields or fields[0].startswith('---'):continue
            if fields[-1]=='(net)':
                expect(len(fields)==2 and pins and not pins[-1]['net'],row)
                pins[-1]['net']=fields[0]
                continue
            if len(fields)>3 and fields[-3] in ('^','v'):
                maker=fields[-1][1:-1]
                expect(len(fields) in (6,8) and (maker.startswith(CELL) or maker in ('in','out')),row)
                dt,ts=map(float,fields[-5:-3])
                expect(math.isfinite(ts) and abs(ts-value-dt)<.0002,row)
                pins.append(dict(node=fields[-2],master=maker.removeprefix(CELL),rise=fields[-3]=='^',
                    time=ts,delay=dt,slew=float(fields[-6]),cap=float(fields[1]) if len(fields)==8 else 0,
                    fanout=int(fields[0]) if len(fields)==8 else 0,net=''))
            else:
                m=re.fullmatch(r'\s*(?:[-0-9.]+\s+)?([-0-9.]+)\s+([-0-9.]+)\s+[\^v ]?\s*((?:clock|library|input|output) .+)',row)
                expect(m,row)
                dt,ts=float(m[1]),float(m[2])
                expect(abs(ts-value-dt)<.0002 and m[3] not in terms,row)
                terms[m[3]]=dt
            value=ts
        expect(abs(value-target)<.0002,(path,value,target))
        return pins,terms
    front,src=parse(t[start_at:ar.start()],a)
    capture,dst=parse(t[ar.end():req.start()],b)
    regs='input external delay' not in src
    i=next(j for j,n in enumerate(front) if n['node']==start+'/Q') if regs else 0
    launch,data=front[:i],front[i:]
    expect((launch and launch[-1]['node']==start+'/CLK') if regs else data[0]['node']==start,path)
    port='output external delay' in dst
    expect((not capture and data[-1]['node']==end) if port else
           (capture[-1]['node']==end+'/CLK' and data[-1]['node']==end+('/RESET_B' if f=='reset' else '/D')),path)
    expect((f not in ('storage','carry') or (regs and not port)) and
           (f!='carry' or any(n['node']==probe for n in data)),path)
    for vec in (launch,data,capture):
        expect(len(vec)%2==0 and all(bool(n['net'])==(j%2==0) for j,n in enumerate(vec)),str(path))
        for j in range(1,len(vec)-1,2):
            expect(vec[j]['node'].split('/')[0]==vec[j+1]['node'].split('/')[0],vec[j])
    return dict(category=f,late=kind=='max',start=start,end=end,launch=launch,data=data,capture=capture,
                source=src,sink=dst,arrival=a,required=b,slack=s)

@lru_cache(None)
def libhash(pvt):return digest(HD/'lib'/(CELL+pvt+'.lib'))

def enrich(g,sfile):
    pol={}
    lines={}
    arms=[]
    cells=collections.defaultdict(set)
    for item in g['paths']:
        for arm in ('data','launch','capture'):
            v=item[arm]
            for ix in range(0,len(v),2):
                a,b=v[ix:ix+2]
                u=a['node'].replace('/','.')
                w=b['node'].replace('/','.')
                lines[(u,w)]=[]
                ins=None
                if a['master']!='in':
                    inst,output=u.split('.')
                    src=v[ix-1]['node'].split('/')[1] if ix else 'CLK'
                    ins=(inst,src,output)
                    pol[ins]=[]
                    cells[inst].add((src,output))
                arms.append((item['late'],a,b,ins,(u,w)))
    def values(txt):
        m=re.findall(r'\(([^()]*)\)',txt)
        expect(len(m) in (1,2),txt)
        if len(m)==1:m*=2
        return [tuple(round(float(a)*1000) for a in x.split(':')) if x else () for x in m]
    inst=''
    with gzip.open(sfile,'rt') as source:
        for line in source:
            if line.startswith('  (INSTANCE '):
                inst=line.split()[1][:-1]
            if line.startswith('    (INTERCONNECT '):
                _,a,b,t=line.split(maxsplit=3)
                if (a,b) in lines:lines[a,b].append(values(t))
            if inst in cells and line.startswith('    (IOPATH '):
                _,a,b,t=line.split(maxsplit=3)
                if (a,b) in cells[inst]:pol[(inst,a,b)].append(values(t))
    hits=[]
    for late,a,b,io,wire in arms:
        for n,lst,delay,obj in ((b,lines[wire],b['delay']+(a['delay'] if io is None else 0),wire),
                    (a,pol[io] if io else [],a['delay'],io)):
            if obj is None:continue
            poss=[s[int(not n['rise'])] for s in lst if s[int(not n['rise'])]]
            if not poss:raise ValueError(obj)
            errors=[abs(c[2 if late else 0]-1000*delay)for c in poss]
            # SDF rounds to a picosecond. STA also subtracts 32-bit
            # accumulated arrival times to print the increment column.
            tol=.50002+max(1,abs(n['time']),abs(n['time']-delay))*1000*2**-22
            expect(min(errors)<=tol,(obj,late,n['rise'],delay,poss,tol))
            # Entries identify analysis contexts, not sorted observations.
            # Early/late input slew can make the local early arc slower.
            expect(all(len(c)==3 and abs(c[0]+c[2]-2*c[1])<=1 for c in poss),poss)
            n['slots']=poss
            n['chosen']=errors.index(min(errors))
            hits.append((min(errors),len(poss),max(c[1]for c in poss)-1000*delay))
    return hits

def check(d,generate=False,threads=1,repack=False):
    p=load(d.out/'physical.json')
    ff=load(d.out/'synthesis.json')['storage']
    probe=tap(d)
    files=names(ff,probe)
    def scene(c):
        rc,pvt=c.split('_',1)
        path=d.out/'path-lab'/c
        if generate and not repack:
            path.mkdir(parents=True,exist_ok=True)
            env=dict(os.environ,CL_CASE=str(d.out),CL_TOP=d.name,CL_SCENE=c,CL_RC=rc,CL_PERIOD=str(p['period']),
                     CL_TIMING=str(HD/'lib'/(CELL+pvt+'.lib')),CL_FF=str(ff),CL_TAP=probe)
            cmd(['sta','-no_splash','-no_init','-exit',TOOLS/'path_report.tcl'],path,'run.log',env)
        log=(path/'run.log').read_text()
        expect(f'TIMED {d.name} {c} {ff}' in log and 'Error:' not in log,c)
        worst=dict(re.findall(r'worst slack (max|min) ([-0-9.]+)',log))
        entries=[path_file(path/(f+'.rpt'),probe) for f in files]
        e=[]
        for k,t in [('max','setup'),('min','hold')]:
            value=float(worst[k])
            delta=abs(value-p['timing'][c][t+'Slack'])
            expect(delta<.0002,(c,t,value,p['timing'][c][t+'Slack']))
            v=min(x['slack'] for x in entries if x['late']==(k=='max'))
            expect(abs(v-value)<.0002,(c,t,v,value))
            e.append(delta)
        group=dict(corner=c,paths=entries)
        hits=enrich(group,d.out/'timing'/(c+'.sdf.gz'))
        return group,max(e),{str(s.relative_to(d.out)):digest(s) for s in
                [path/'run.log']+[path/(f+'.rpt') for f in files]},hits
    with ThreadPoolExecutor(max_workers=threads) as pool:
        triplets=list(pool.map(scene,SCENES))
    groups=[r for r,e,h,bins in triplets]
    data=dict(key=d.key,gds=p['gds'],tap=probe,period=p['period'],groups=groups)
    encoded=json.dumps(data,sort_keys=True,separators=(',',':'),allow_nan=False).encode()
    out=DEST/(d.key+'.sta.gz')
    payload=gzip.compress(encoded,6,mtime=0) if generate else out.read_bytes()
    if not generate:expect(gzip.decompress(payload)==encoded,d.key+' path payload')
    inputs=['course.sdc','routed.v','physical.json','synthesis.json']+['timing/'+rc+'.spef.gz' for rc in ('min','nom','max')]
    allpaths=[p for group in groups for p in group['paths']]
    wires=sum(len(p[k])//2 for p in allpaths for k in ('launch','data','capture'))
    hits=[x for r,e,h,bins in triplets for x in bins]
    inputs+=['timing/'+c+'.sdf.gz' for c in SCENES]
    evidence=dict(sdfArcs=len(hits),multi=sum(v[1]>1 for v in hits),maxArcDeltaPs=round(max(x[0] for x in hits),7),
        result='PASS',key=d.key,gds=p['gds'],corners=len(groups),tap=probe,paths=len(allpaths),wires=wires,
        pins=wires*2,setup=min(p['slack'] for p in allpaths if p['late']),hold=min(p['slack'] for p in allpaths if not p['late']),
        maxDifferencePs=round(1000*max(e for r,e,h,bins in triplets),7),sha=hashlib.sha256(payload).hexdigest(),
        tools={n:digest(TOOLS/n) for n in ('path_checks.py','path_report.tcl')},
        inputs={i:digest(d.out/i) for i in inputs},libraries={v:libhash(v) for v in (c.split('_',1)[1] for c in SCENES[:3])},
        reports={k:v for r,e,h,bins in triplets for k,v in h.items()})
    proof=d.out/'path-lab.json'
    if repack:
        previous=load(proof)
        expect(previous['tools']['path_report.tcl']==evidence['tools']['path_report.tcl'] and
               all(previous[n]==evidence[n] for n in ('reports','libraries','key','gds','tap')) and
               all(evidence['inputs'][n]==h for n,h in previous['inputs'].items()),'cannot reuse changed timing inputs')
    if generate:
        out.write_bytes(payload)
        save(proof,evidence)
    else:expect(load(proof)==evidence,d.key+' path audit')
    return evidence

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('keys',nargs='+',choices=IDS)
    ap.add_argument('--jobs',type=int,default=1)
    ap.add_argument('--read',action='store_true')
    ap.add_argument('--pack',action='store_true')
    a=ap.parse_args()
    for key in a.keys:
        r=check(Design(key),not a.read,a.jobs,a.pack)
        print(key,r['paths'],'paths',r['wires'],'routed hops',r['maxDifferencePs'],'ps max slack delta',flush=True)

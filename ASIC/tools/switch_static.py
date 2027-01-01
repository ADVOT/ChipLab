"""Classify gate levels missing from the dynamic record.

Construct a time-free cut at every physical Q. Include the asynchronous clear
relation. For each undecided channel query the opposite gate voltage. SAT
means combinationally possible, never a claim of software reachability.
Independently solve the union of all impossible conditions. Carry only
external inputs and stored Q in each witness; the viewer re-evaluates the
routed gates itself. No gate annotation is allowed to act as a stimulus.
"""
from foundation import *
from live_audit import check_live,N,EV,need
import gzip,struct,argparse,sys
from collections import defaultdict

ATPG=Path(os.environ.get('CL_ATPG','/opt/chiplab/atpg'))
sys.path.insert(0,str(ATPG))
from pysat.solvers import Cadical195,Glucose4
import pysat

def write_gz(path,data):
    with open(path,'wb') as raw:
        with gzip.GzipFile(filename='',mode='wb',fileobj=raw,mtime=0,compresslevel=6) as f:
            f.write(data)

def solve(key):
    out=ASIC/'runs'/key
    g=load(out/'geometry.json');raw={}
    check_live(key,g,lambda *args:None,export=raw)
    header=raw['header'];db=header['library'];dev=raw['devices']
    nets=raw['nets'];drivers=raw['source'];inputs=raw['inputs'];outputs=raw['outputs']
    todo=raw['todo'];qbits={};source=set()
    for i,(_,m,w) in enumerate(dev):
        lib=db[m]
        if lib['sequential']:
            need(len(outputs[m])==1 and lib['output']==['Q'] and lib['name'].split('_')[0] in ('dfrtp','dfxtp'),'FF type')
            reset=w[lib['pins'].index('RESET_B')] if 'RESET_B' in lib['pins'] else 1
            q=w[outputs[m][0]]
            need(q>=2 and q not in drivers and q not in qbits and reset>=1,'state cut')
            qbits[q]=reset
    source.update(qbits)
    source.update(j for j in header['ports'].values() if j>=2 and j not in drivers)
    need(len(source)+len(drivers)+2==len(nets),'not all nets covered by boundary')
    need(len(todo)==raw['evidence']['unknown'],'incorrect open questions')
    print(key,len(todo),'devices,',len(qbits),'Q,',len(source)-len(qbits),'primary inputs',flush=True)
    # Reserve variable n+1 for physical net n, including the two supplies.
    # Build a closed union of cones; do not truncate a cone at a buffer.
    clauses=[[-1],[2]];active=set([0,1]);driven=set();groups=defaultdict(list)
    table={}
    def rule(k,pin):
        tag=k,pin
        if tag not in table:
            states=db[k]['states']
            need(all(row[pin] in (0,1) for row in states),'non-binary output')
            table[tag]=sum(row[pin]<<r for r,row in enumerate(states))
        return table[tag]
    def support(k,w,pin):
        a=tuple(w[j] for j in inputs[k])
        need(all(n>=0 for n in a),'undriven input')
        return a,rule(k,pin)
    def drive(v,a,mask):
        # One implication per truth-table row. Equality of repeated input
        # nets is imposed by using the same Boolean variable for that net.
        for code in range(1<<len(a)):
            row=[-(n+1) if code>>j&1 else n+1 for j,n in enumerate(a)]
            row.append(v if mask>>code&1 else -v)
            clauses.append(row)
    def follow(n):
        if n in active:return
        active.add(n)
        if n in source:
            if n in qbits and qbits[n]!=1:
                r=qbits[n];follow(r);clauses.append([r+1,-(n+1)])
            return
        i,pin=drivers[n];_,k,w=dev[i]
        a,mask=support(k,w,pin)
        for d in a:follow(d)
        drive(n+1,a,mask);driven.add(n)
    for device,(i,pin,desired) in todo.items():
        _,k,w=dev[i];a,mask=support(k,w,pin)
        if not desired:mask^=(1<<(1<<len(a)))-1
        groups[a,mask].append(device)
    goals={}
    for j,((a,mask),ids) in enumerate(groups.items(),len(nets)+1):
        for n in a:follow(n)
        drive(j,a,mask);goals[j]=ids
    need((active&source)|driven|{0,1}==active,'open cone')
    exposed=sorted(active&source)
    # All unused Q and primary inputs may be set to 0. For included Q the
    # solver enforces Q=0 on a low asynchronous clear pin.
    observations=[];negative=[];solved={};remaining=dict.fromkeys(goals)
    print(key,len(goals),'questions,',len(clauses),'clauses,',len(exposed),'independent sources',flush=True)
    with Cadical195(bootstrap_with=clauses) as solver:
        need(solver.solve(),'circuit constraints inconsistent')
        while remaining:
            goal=next(iter(remaining))
            if not solver.solve(assumptions=[goal]):
                negative.append(goal);remaining.pop(goal)
                for t in goals[goal]:solved[t]=-1
                continue
            model=solver.get_model()
            need(len(model)>=goal and model[goal-1]==goal,'bad SAT assignment')
            bits=bytearray((len(exposed)+7)//8)
            for j,n in enumerate(exposed):
                need(abs(model[n])==n+1,'solver numbering')
                if model[n]>0:bits[j>>3]|=1<<(j&7)
            index=len(observations)
            observations.append(bytes(bits))
            for k in list(remaining):
                if model[k-1]>0:
                    for t in goals[k]:solved[t]=index
                    remaining.pop(k)
    # Fresh solver, reverse clause order, no learned clauses shared. Test a
    # single disjunction instead of repeating n assumptions.
    with Glucose4(bootstrap_with=reversed(clauses)) as other:
        need(other.solve(),'independent solver base')
        if negative:
            other.add_clause(negative)
            need(not other.solve(),'independent solver disagrees')
    need(set(solved)==set(todo),'unclassified devices')
    name=out/'mos-cut.cnf.gz'
    num=len(nets)+len(goals)
    lines=bytearray(f'p cnf {num} {len(clauses)+int(bool(negative))}\n'.encode())
    for c in clauses+([negative] if negative else []):
        lines.extend((' '.join(map(str,c))+' 0\n').encode())
    write_gz(name,lines)
    del clauses,lines
    # Portable, bit-packed digital snapshots. No internal combinational
    # value is stored. Record uses one-based T numbers, zero-based samples.
    nblocked=sum(j<0 for j in solved.values())
    info=dict(schema=1,key=key,gds=g['gds'],atlas=g['atlasSha'],live=raw['evidence']['sha'],cnf=digest(name),
              devices=len(todo),fixed=nblocked,possible=len(todo)-nblocked,frames=len(observations),
              sources=len(exposed),inputs=len(source)-len(qbits),state=len(qbits),qUsed=sum(n in qbits for n in exposed),
              cone=len(driven),goals=len(goals),negative=len(negative),pysat=pysat.__version__,
              first='CaDiCaL 1.9.5',second='Glucose 4',semantics='Q-cut with asynchronous clear; no sequential reachability implied')
    data=EV/(key+'.cut.gz')
    binary=bytearray(b'CLGATE01')
    h=json.dumps(info,separators=(',',':')).encode()
    binary.extend(struct.pack('<I',len(h)));binary.extend(h)
    binary.extend(struct.pack('<'+'i'*len(exposed),*exposed))
    for bits in observations:binary.extend(bits)
    for t in sorted(todo):binary.extend(struct.pack('<iiB',t,solved[t],todo[t][2]))
    write_gz(data,binary)
    info.update(result='PASS',sha=digest(data),evidence=digest(EV/(key+'.live.json')),
                scripts={p.name:digest(p) for p in [Path(__file__),Path(__file__).with_name('live_audit.py')]},
                wheels={p.name:digest(p) for p in sorted(ATPG.with_name('atpg-wheels').glob('*.whl'))})
    save(EV/(key+'.cut.json'),info)
    print('PASS',key,nblocked,'excluded,',info['possible'],'need sequential verification,',info['frames'],'cut patterns',flush=True)

if __name__=='__main__':
    for key in sys.argv[1:] or ['cpu','pipe','corex','pipex','mx1','mx5']:solve(key)

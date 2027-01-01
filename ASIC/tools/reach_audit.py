"""Verify a complete logical trajectory without the desktop event scheduler.

Use one bit of an arbitrary-precision integer per time sample. Each equation
is checked at ALL time indices in parallel. Register Q deltas are untrusted:
check reset, the shift muxes, D(t)=Q(t+), and hold to the following falling
edge. Then independently establish every reported first MOS gate hit.
"""
from foundation import *
from live_audit import read_head,check_live
from stress_audit import N,EV,match,manifest,need
from functools import lru_cache
import sys,array,struct,gzip,re
from collections import defaultdict

@lru_cache(None)
def plan(rows):
    # Decompose by the high input bit. Bit 0 is the first input in the atlas.
    if len(set(rows))==1:return -rows[0]
    half=len(rows)//2
    a,b=plan(rows[:half]),plan(rows[half:])
    if a==b:return a
    return (half.bit_length()-1,a,b)

def compute(op,args):
    if isinstance(op,int):return op
    i,lo,hi=op
    x=args[i]
    if x==0:return compute(lo,args)
    if x==-1:return compute(hi,args)
    u=compute(lo,args);v=compute(hi,args)
    return (u&~x)|(v&x)

def take(x,k):return x>>k&1
def span(first,length):return ((1<<length)-1)<<first

def read_cut(key,raw,cert):
    data=EV/(key+'.cut.gz');match(data,cert['sha'])
    with gzip.open(data) as f:
        h=read_head(f,b'CLGATE01')
        f.seek(h['sources']*4+((h['sources']+7)//8)*h['frames'],1)
        results={i:(r,v) for i,r,v in struct.iter_unpack('<iiB',f.read())}
    need(set(results)==set(raw['todo']),'raw MOS set')
    need(all(v==raw['todo'][i][2] for i,(r,v) in results.items()),'polarity')
    return {i for i,(r,v) in results.items() if r>=0}

class Graph:
    def __init__(self,raw,serial):
        self.raw=raw
        self.n=len(raw['nets']);self.nets=raw['nets']
        self.lib=raw['header']['library'];self.cells=raw['devices']
        self.drivers=raw['source'];self.inputs=raw['inputs']
        self.ports=raw['header']['ports'];self.states={}
        self.gates=[None]*len(self.cells)
        for i,(name,k,w) in enumerate(self.cells):
            m=self.lib[k];pins=m['pins']
            nodes=tuple(w[j] for j in self.inputs[k])
            self.gates[i]=nodes
            if not m['sequential']:continue
            q=w[pins.index('Q')]
            clear=w[pins.index('RESET_B')] if 'RESET_B' in pins else 1
            self.states[q]=(w[pins.index('D')],w[pins.index('CLK')],clear,i)
        self.ext={name:n for name,n in self.ports.items() if n>=2 and n not in self.states and n not in self.drivers}
        self.serial=serial
        need(len(self.states)+len(self.ext)+len(self.drivers)+2==self.n,'external pin map')
        need(len(serial)==len(set(serial)) and set(serial)=={q for q,(d,c,r,i) in self.states.items() if r==1},'shift registers')
        self.prove_controls()
    @lru_cache(None)
    def equation(self,k,p):
        bits=tuple(r[p] for r in self.lib[k]['states'])
        need(set(bits)<={0,1},'unknown output state')
        return plan(bits)
    def values(self,initial):
        vals={0:0,1:-1,**initial}
        def read(n):
            if n in vals:return vals[n]
            if n not in self.drivers:raise ValueError('unsupported source in cone: '+self.nets[n])
            i,p=self.drivers[n];k=self.cells[i][1]
            vals[n]=v=compute(self.equation(k,p),[read(s) for s in self.gates[i]])
            return v
        return read
    def prove_controls(self):
        # The absence of other leaves is mandatory. Evaluate all 4 polarities
        # of reset/clock, and all 8 assignments of the three load-mux leaves.
        ck=self.ext['clk'];reset=self.ext['rst']
        read=self.values({ck:0b1010,reset:0b1100})
        for q,(d,c,r,i) in self.states.items():
            need(read(c)&15==10 and (r==1 or read(r)&15==3),'clock polarity / async reset')
        prev=self.ext['im_serial'];load=self.ext['im_load']
        for q in self.serial:
            d=self.states[q][0]
            need(prev!=q and load!=prev,'serial cycle')
            read=self.values({load:0xaa,q:0xcc,prev:0xf0})
            need(read(d)&255==0xe4,'serial mux truth table')
            prev=q
        # A separate structural check on every state transition. No digital
        # race through a clock-dependent D is allowed by this trajectory model.
        @lru_cache(None)
        def safe(n):
            if n==ck:return False
            if n not in self.drivers:return True
            return all(safe(j) for j in self.gates[self.drivers[n][0]])
        need(all(safe(d) for d,c,r,i in self.states.values()),'clocked data cone')
        safe.cache_clear()
    def prove_zero(self,targets):
        # Prove an inductive invariant over the routed FF and its real data
        # cone. All other Q and primary pins are free. Feedback through a
        # proven-zero Q is allowed, assuming asynchronous reset at boot.
        fixed={self.gates[i][-1] for dev in targets for i,p,want in (self.raw['todo'][dev],)
               if self.lib[self.cells[i][1]]['sequential']}
        fixed={q for q in fixed if self.states[q][2]!=1}
        @lru_cache(None)
        def domain(n):
            if n in fixed or n==0:return 1
            if n==1:return 2
            if n not in self.drivers:return 3
            return outputs(*self.drivers[n])
        def outputs(i,p):
            k=self.cells[i][1]
            a=[domain(s) for s in self.gates[i]]
            bits=0
            for j,row in enumerate(self.lib[k]['states']):
                if all(v & (1<<take(j,b)) for b,v in enumerate(a)):
                    bits|=1<<row[p]
            need(0<bits<=3,'binary invariant')
            return bits
        while True:
            remove={q for q in fixed if domain(self.states[q][0])!=1}
            if not remove:break
            fixed-=remove;domain.cache_clear()
        blocked=[]
        for device in targets:
            i,p,want=self.raw['todo'][device]
            if outputs(i,p)==1<<(1-want):blocked.append(device)
        rows=[]
        for q in sorted(fixed):
            d,c,r,i=self.states[q]
            rows.append(dict(q=q,d=d,clock=c,resetN=r,cell=self.cells[i][0],qName=self.nets[q],dName=self.nets[d]))
        domain.cache_clear()
        return sorted(blocked),rows

def transitions(f,g,trial,index,counts):
    u=struct.unpack
    j,ticks=u('<II',f.read(8))
    need(j==index==counts['Trial'] and ticks==trial['Cycles'] and 0<ticks<=500000,'position in clock stream')
    size=2*ticks+1
    nb=(size+7)//8
    words=trial['Words']
    need(len(words)*32==len(g.serial) and all(0<=x<2**32 for x in words),'program image')
    init={n for j,n in enumerate(g.serial) if take(words[j//32],j%32)}
    waves={};changes=0
    for t in range(ticks):
        n=u('<I',f.read(4))[0]
        need(n<=len(g.states),'excess Q changes')
        changed=u('<'+str(n)+'I',f.read(4*n))
        byte=t>>2;mask=2<<((t&3)*2);last=-1
        for q in changed:
            if q<=last or q not in g.states:raise ValueError('duplicated or non-FF event')
            last=q
            if q not in waves:waves[q]=bytearray(nb)
            waves[q][byte]|=mask
        changes+=n
    need(changes==counts['Changes'],'register delta count')
    full=(1<<size)-1
    pins=defaultdict(list)
    for event in trial['Pins']:
        t,s,v=event['Cycle'],event['Signal'],event['Data']
        need(s in ('use_cache','rd_data','hw_irq','timer_irq','irq_after','bus_wait','bus_busy') and 0<=t<=ticks,'external stimulus')
        dest=[g.ext[s]] if s in g.ext else [g.ext[f'{s}[{b}]'] for b in range(32) if f'{s}[{b}]' in g.ext]
        need(len(dest)>0 and v>=0 and v>>len(dest)==0,'pin widths')
        for b,n in enumerate(dest):
            need(not pins[n] or t>pins[n][-1][0],'ambiguous edge drive')
            pins[n].append((t,take(v,b)))
    values={g.ext['clk']:((1<<(size-1))-1)//3*2}
    for n,p in pins.items():
        v=0
        for t,data in p:v=(v&((1<<(2*t))-1))|((-data)<<(2*t))
        values[n]=v&full
    for q in init:values[q]=full
    for q,delta in waves.items():
        v=int.from_bytes(delta,'little')
        # Parallel prefix XOR of transitions, going forward in time.
        shift=1
        while shift<size:
            v=(v^(v<<shift))&full;shift*=2
        values[q]=values.get(q,0)^v
        need(take(values[q],0)==int(q in init),'reset boundary')
    return size,values

def batch(graph,indices,trials,certs,f,wanted,remaining,first,key):
    total=0;mask=0;settings={};start={}
    for j in indices:
        size,values=transitions(f,graph,trials[j],j,certs[j])
        start[j]=total
        mask|=(((1<<(size-1))-1)//3)<<total
        for n,v in values.items():
            if v:settings[n]=settings.get(n,0)|(v<<total)
        total+=size
    huge=(1<<total)-1
    roots=dict.fromkeys([*graph.states,*graph.ext.values()],0)
    roots.update({n:-1 if v==huge else v for n,v in settings.items()})
    read=graph.values(roots)
    # If a single stored endpoint bit were to be changed, the associated
    # sampled D check must fail. Exercise this on a resettable FF explicitly.
    flipCanary=False
    for q,(d,c,r,i) in graph.states.items():
        x=read(q);sampled=read(d)
        if sampled!=x or x not in (0,-1):
            if ((x>>1)^sampled)&mask:raise ValueError('D-Q mismatch in '+graph.cells[i][0])
            need(not (((x>>1)^(x>>2))&mask),'falling-edge hold')
        if not flipCanary and r!=1:
            need((((x^2)>>1)^sampled)&mask==1,'D corruption was not detected')
            flipCanary=True
    need(flipCanary,'no FF to test')
    def port(n):return read(graph.ports[n])
    valid=-1 if key=='cpu' else port('wb_valid')
    system=key not in ('cpu','pipe')
    irq=port('interrupt') if system else 0
    fault=port('exception') if system else 0
    for j in indices:
        s=start[j];t=trials[j]['Cycles'];c=certs[j]
        select=mask&span(s,2*t)
        counts=tuple((select&v).bit_count() for v in (valid,irq,fault))
        need(counts==(c['Commits'],c['Irqs'],c['Faults']),'output event counts')
        need(c['Audits']>=3 and c['Evaluations']>0,'reference crosscheck')
        if t>60000:need(counts[0]>=65537 and counts[1]==6 and counts[2]==0,'full interrupt carry')
    def word(name,pos):
        return sum(take(port(f'{name}[{k}]'),pos)<<k for k in range(32))
    for dev in list(remaining):
        i,p,want=graph.raw['todo'][dev];k=graph.cells[i][1]
        bits=[read(n) for n in graph.gates[i]]
        v=compute(graph.equation(k,p),bits)
        fired=(v if want else ~v)&huge
        if not fired:continue
        need(dev in wanted,'unreported physical witness')
        pos=(fired&-fired).bit_length()-1
        rec=wanted[dev]
        trial=rec['Trial'];clock=rec['Cycle'];high=rec['High']
        need(trial in start and 0<=clock<=trials[trial]['Cycles'] and pos==start[trial]+clock*2-high,'wrong first occurrence')
        need(sum(take(value,pos)<<j for j,value in enumerate(bits))==rec['Vector'],'wrong input vector')
        prefix='' if key=='cpu' else 'wb_'
        need((word(prefix+'pc',pos),word(prefix+'ir',pos),bool(take(valid,pos)))==
             (rec['Pc'],rec['Ir'],rec['Valid']),'misidentified instruction')
        remaining.remove(dev);first[trial]+=1
    return total

def verify_reach(key,geom,add,raw=None,write=False):
    if raw is None:
        raw={}
        check_live(key,geom,lambda *args:None,export=raw)
    path=EV/(key+'.reach.json')
    t=load(path)
    cut=load(EV/(key+'.cut.json'))
    need((t['Schema'],t['Key'],t['Gds'],t['Atlas'],t['Cut'])==(1,key,geom['gds'],geom['atlasSha'],cut['sha']),'reach revision')
    manifest(N,t['Files'],['Layout/ReachFile.cs','Layout/SequentialPort.cs','Layout/ClockDie.cs',
        'Checks/ReachChecks.cs','Evidence/'+key+'.cut.json'])
    stream=EV/(key+'.reach.gz');match(stream,t['Trace'])
    possible=read_cut(key,raw,cut)
    trials=t['Trials'];counts=t['Counts']
    need(len(trials)==len(counts)>=20 and len(possible)==t['Possible']==cut['possible'],'coverage scope')
    hits={item['Device']:item for item in t['Witnesses']}
    need(len(hits)==len(t['Witnesses']) and set(hits)<=possible and len(possible)-len(hits)==t['Remaining'],'reach targets')
    with gzip.open(stream) as f:
        need(f.read(8)==b'CLREACH1','trace type')
        size=struct.unpack('<I',f.read(4))[0]
        need(size==(1024 if key in ('cpu','pipe') else 2048),'serial width')
        serial=struct.unpack(f'<{size}I',f.read(4*size))
        graph=Graph(raw,serial)
        left=possible.copy();first=[0]*len(trials)
        split=len(trials)-(key not in ('cpu','pipe'))
        n=batch(graph,range(split),trials,counts,f,hits,left,first,key)
        if split<len(trials):n+=batch(graph,[split],trials,counts,f,hits,left,first,key)
        need(first==[a['Hits'] for a in counts] and left==possible-set(hits) and not f.read(1),'trace completeness')
    blocked,ff=graph.prove_zero(left)
    unresolved=sorted(left-set(blocked))
    clocks=sum(x['Cycles'] for x in trials)
    stateChecks=len(graph.states)*clocks
    live=raw['evidence']
    active=live['both']+len(hits)
    fixed=live['constant']+cut['fixed']+len(blocked)
    need(active+fixed+len(unresolved)==geom['transistors'],'transistor count')
    cert=dict(schema=1,key=key,gds=t['Gds'],atlas=t['Atlas'],cut=t['Cut'],trace=t['Trace'],index=digest(path),
        programs=len(trials),serial=size,loadPulses=len(trials)*size,rises=clocks,frames=n,checked=stateChecks,
        switches=sum(x['Changes'] for x in counts),registers=len(graph.states),both=active,fixed=fixed,
        reached=len(hits),invariant=ff,excluded=blocked,unresolved=unresolved,
        scripts={p:digest(Path(__file__).with_name(p)) for p in ['reach_audit.py','live_audit.py']},
        coverage='Two stable gate levels or digital exclusion under ideal reset and clock. Includes pin tests and out-of-profile ROM words. No timing or analogue claim.')
    dest=EV/(key+'.reach-check.json')
    if write:save(dest,cert)
    else:need(load(dest)==cert,'stale sequential proof')
    add('复位后再现',f'{len(trials)} 组串行装载、{clocks:,} 次运行上升沿。独立检查 {stateChecks:,} 次 D 采样与 Q 保持关系，补充 {len(hits):,} 只器件的相反栅极电平。含越界或非课程字的电路实验。')
    add('时序可达性',f'{active:,} 只 MOS 观察过两态，{fixed:,} 只在稳定数字模型下可排除另一态，其中 {len(blocked):,} 只依靠复位归纳。剩余 {len(unresolved):,} 只待确认。仅限稳态，未推断瞬间脉冲或电流。')
    graph.equation.cache_clear()
    return cert

if __name__=='__main__':
    for key in sys.argv[1:]:
        print('Checking',key,flush=True)
        result=verify_reach(key,load(ASIC/'runs'/key/'geometry.json'),print,write=True)
        print('Induction',result['invariant'][:3],'unresolved',len(result['unresolved']),flush=True)

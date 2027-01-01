"""Read every recorded gate-vector address and classify the GDS channels anew.
A sampled witness is a stable digital vector, *not* current or delay evidence.
This reader does not use the desktop classes or their constant propagation.
"""
from stress_audit import N,EV,match,manifest,need
import struct, io, gzip,json,array,sys
from functools import lru_cache
from collections import Counter
from pathlib import Path
from foundation import load, ASIC

def read_head(f,prefix):
    need(f.read(8)==prefix,'live header')
    n=struct.unpack('<I',f.read(4))[0]
    need(12<n<32000000,'live header size')
    return json.loads(f.read(n))
def check_live(key,g,add,debug=False,strict=True,export=None):
    p=load(EV/(key+'.live.json'))
    need(p['result']=='PASS' and p['key']==key and p['gds']==g['gds'],'live belongs to different die')
    if strict:
        names=[str(f.relative_to(N)) for f in (N/'Engine').glob('*.cs')]
        names+=['Layout/'+a+'.cs' for a in ('ActivationBook','PinStand','Hardwired','ClockDie','ClockBoard','PhysicalState','Die','Blueprint','Replay')]
        names+=['Models/'+a+'.json' for a in ('cpu','pipe','lru')]+['Checks/LiveWitnesses.cs','Silicon/'+key+'.die.gz']
        names+=['Silicon/'+a+'.die.gz' for a in ('cache','bank') if key in ('cpu','pipe','corex','pipex')]
        if key=='cache':names+=['Silicon/bank.die.gz']
        if key=='bank':names+=['Silicon/cache.die.gz']
        manifest(N,p['files'],names)
    atlas=N/'Silicon'/(key+'.die.gz')
    match(atlas,g['atlasSha']);path=EV/(key+'.live.gz');match(path,p['sha'])
    with gzip.open(path) as f:
        data=read_head(f,b'CLLIVE01')
        count=struct.unpack('<I',f.read(4))[0]
        words=array.array('i',f.read())
        if sys.byteorder=='big':words.byteswap()
        need(len(words)==count,'live length')
    need((data['Atlas'],data['Gds'],data['Key'],data['Board'])==
         (g['atlasSha'],g['gds'],key,key not in ('adder','grf','alu')),'live metadata')
    need((data['Extended'],data['Board'])==(key in ('corex','pipex','mx1','mx5'),p['board']),'live execution')
    clocks=data['Clocks'];cases=data['Programs']
    need(len(clocks)==len(cases)==p['programs'] and all(0<c<=4097 for c in clocks) and sum(clocks)==p['clocks']
         and sum(clocks)*2+len(clocks)==data['StableSamples']==p['frames'],'stable snapshots')
    if data['Extended']:
        match(EV/'replays.gz',data['Suite'])
        need(data['Suite']==p['deck'] and sorted(u['Fixture'] for u in cases if u['Fixture']>=0)==list(range(300)),'witness suite')
    with io.BufferedReader(gzip.open(atlas),1<<20) as f:
        header=read_head(f,b'CLGDS004')
        lib=header['library']
        def number():return struct.unpack('<i',f.read(4))[0]
        def string():return f.read(number()).decode()
        nets=[string() for j in range(number())]
        pins=[struct.Struct('<'+'i'*len(m['pins'])) for m in lib]
        devices=[];source={}
        inputs=[];outputs=[];on=[]
        for m in lib:
            ix=m['pins'].index
            inputs.append([ix(u) for u in m['input']])
            outputs.append([ix(u) for u in m['output']])
            if m['sequential']:inputs[-1]+=outputs[-1]
            for t in m['mos']:need(all(r[t['gate']] in (0,1) for r in m['states']),'undefined gate')
            on.append([sum(1<<j for j,row in enumerate(m['states']) if row[t['gate']]==int(not t['p'])) for t in m['mos']])
        for i in range(number()):
            name=string();k,x,y,flip=struct.unpack('<4i',f.read(16));a=pins[k].unpack(f.read(pins[k].size))
            devices.append((name,k,a))
            if not lib[k]['sequential']:
                for j in outputs[k]:
                    if a[j]>=2:
                        need(a[j] not in source,'duplicate driver')
                        source[a[j]]=(i,j)
    need(len(nets)==g['nets'] and len(devices)==g['instances'] and header['report']['gds']==g['gds'],'placement')
    # Recursively propagate through the physical driver cone. All primary
    # pins, unknowns and stored bits are unconstrained; nets repeated on two
    # pins receive the same bit. No recorded sample is used in this proof.
    @lru_cache(None)
    def possibilities(n):
        if n==0:return 1
        if n==1:return 2
        if n not in source:return 3
        i,pin=source[n];mask=allowed(i);res=0
        for r,row in enumerate(lib[devices[i][1]]['states']):
            if (mask>>r)&1:res|=(1<<row[pin]) if row[pin] in (0,1) else 3
        return res
    @lru_cache(None)
    def allowed(i):
        _,k,wires=devices[i]
        ids=[wires[p] for p in inputs[k]]
        options=[possibilities(n) for n in ids]
        rows=0
        for r in range(len(lib[k]['states'])):
            if all((opts>>((r>>j)&1))&1 and (n<0 or (r>>ids.index(n))&1==(r>>j)&1)
                   for j,(n,opts) in enumerate(zip(ids,options))):rows|=1<<r
        need(rows>0,'empty input set')
        return rows
    outstanding={}
    split=Counter();missing=Counter();samples=[];at=vec=mos=bench=program=0;stamps=set()
    if debug:
        mapping=load(ASIC/'src'/key/'fabric.json');modules=Counter();groups=Counter()
    for i,(name,k,wires) in enumerate(devices):
        if not on[k]:continue
        m=lib[k];observed=0;regular=0;used=set()
        for r,row in enumerate(m['states']):
            v=words[at];at+=1
            if v==0:continue
            j=(v>>17)-1;edge=v&131071
            need(0<=j<len(cases) and edge<=clocks[j]*2 and v not in used,'invalid or repeated clock address '+name)
            used.add(v);stamps.add(v);observed|=1<<r;vec+=1
            if cases[j]['Bench']<0:regular|=1<<r
            else:bench+=1
        choices=allowed(i)
        need(observed!=0 and not (observed&~choices),'disallowed sample '+name)
        for t,mask in zip(m['mos'],on[k]):
            mos+=1
            if regular&mask and regular&~mask:program+=1
            if observed&mask and observed&~mask:kind='both'
            elif choices&mask and choices&~mask:
                kind='unknown'
                if export is not None:
                    # Desired electrical gate level, not the on/off polarity.
                    target=int(not(observed&mask))^int(t['p'])
                    outstanding[mos]=(i,t['gate'],target)
                if debug:
                    a=name.removeprefix('E');label='other'
                    if a.startswith('U') and a[1:].isdigit():
                        owner=mapping['parents'][str(mapping['cells'][int(a[1:])][2])]
                        label=owner.split('/')[1].split('@')[0]
                    elif a.startswith('I') and a[1:].isdigit():label='IM'
                    elif a.startswith('clk'):label='clock'
                    elif a.startswith('input'):label='input'
                    elif a.startswith('output'):label='output'
                    groups[label]+=1
                    modules[(label,m['name'])]+=1
                    missing[m['name'],m['nodes'][t['gate']]]+=1
                    if len(samples)<6:samples.append((name,m['name'],t['id'],m['nodes'][t['gate']],hex(observed),hex(choices),[nets[wires[j]] for j in inputs[k]]))
            else:kind='constant'
            split[kind]+=1
    possibilities.cache_clear();allowed.cache_clear()
    need(at==len(words) and vec==p['vectors']==data['Vectors'] and mos==g['transistors'],'cell vector totals')
    for field,token in zip(['both','constant','unknown'],['Both','Constant','Untested']):
        need(p[field]==data[token]==split[field],'live MOS totals '+field)
    if strict:
        need(p['examples']==vec and p['distinct']==len(stamps),'partial vector replay')
        need(bench==data['BenchVectors']==p['benchVectors'] and program==data['InProgram']==p['inProgram'],'pin fixture classification')
    if debug:print(key,'unseen',groups.most_common(16),modules.most_common(8))
    add('器件向量复演',f"{len(cases):,} 个激励，{p['frames']:,} 个稳定时刻，逐一复演 {vec:,} 组单元输入。{program:,} 只 MOS 在课程激励中出现两种开关状态，独立端口实验另覆盖 {p['both']-program:,} 只，{p['constant']:,} 只可由接线证明固定，{p['unknown']:,} 只仅观察到一种且未证明固定。F4 可查。")
    if export is not None:export.update(header=header,devices=devices,nets=nets,inputs=inputs,outputs=outputs,
        source=source,todo=outstanding,evidence=p)
    return split

if __name__=='__main__':
    for k in sys.argv[1:]:
        if k.startswith('-'):continue
        g=load(ASIC/'runs'/k/'geometry.json')
        print(k,check_live(k,g,print,'--debug' in sys.argv,'--old' not in sys.argv),flush=True)

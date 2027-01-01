"""Physical sampling and ngspice checks, independent of the .NET replay.
Audit the exported clock constraints, source cells and terminal bindings,
all output R/C elements, all saved raw samples, and both digital endpoints.
A deliberate coincident-launch bank test must disagree, not qualify as a pass.
"""
from stress_audit import ROOT,N,EV,need,match,manifest
from foundation import load,digest,PDK,CELL
from live_audit import read_head
from term_audit import ammeters
import re,io,math,struct,gzip,json,zipfile,hashlib,zlib
from collections import Counter
SIL=N/'Silicon'
HERE=ROOT/'verification/native-spice'
PVT={'tt':(25,1.8),'ss':(100,1.6),'ff':(-40,1.95)}
CHECKS=['Checks/SdfChecks.cs','Layout/ClockObservation.cs','Layout/TimedPropagation.cs',
    'Layout/Propagation.cs','Layout/DelayAtlas.cs','Layout/PhysicalState.cs','Layout/Die.cs']
LOCAL=['Checks/LocalChecks.cs','Layout/LocalWindow.cs','Layout/LocalCapture.cs','Layout/local_spice.py',
    'Layout/EdgeScope.cs','Layout/RcAtlas.cs','Layout/MagicTrace.cs','Layout/TimedPropagation.cs','Layout/Die.cs',
    'Layout/ClockObservation.cs','Layout/Propagation.cs','Layout/TerminalCapture.cs']
def near(a,b):return math.isclose(a,b,abs_tol=1e-9,rel_tol=1e-11)
def sha(b):return hashlib.sha256(b).hexdigest()
def ok(c,why):
    if not c:raise ValueError('local transient: '+why)
def sampling(d,g,timing,s,add):
    key=d.key
    manifest(N,s['files'],CHECKS+['Silicon/'+key+'.die.gz'])
    t=load(SIL/(key+'.ports.json'))
    external={p['name'] for p in t['terminals'] if p['direction']=='INPUT' and p['name']!='clk'}
    sdc=(d.out/(d.name+'.sdc')).read_text()
    limits=re.findall(r'(?m)^set_input_delay (\S+) -clock \[get_clocks \{CLCLK\}\] -min -add_delay \[get_ports \{([^}]+)\}\]',sdc)
    ok(len(limits)==len(external)>0 and {name for _,name in limits}==external and
        {float(q)*1000 for q,_ in limits}=={s['actualInput']}=={2500},'input times '+key)
    clocks=s['clocks'];seq=s['storage']
    ok([v['Id'] for v in clocks]==[v['Id'] for v in s['corners']]==[v['id'] for v in timing['corners']],'clock corners')
    ok((key in ('alu','adder'))==(seq==0) and seq==load(d.out/'synthesis.json')['storage'],'storage coverage')
    for r,c in zip(clocks,s['corners']):
        ok(c['traces']>0 and r['rising']==(c['traces']//2 if seq else 0) and r['reads']==r['rising']*seq and
            r['ambiguous']==r['different']==0 and 0<=r['later']<=r['reads'] and 0<=r['preceding']<=r['reads'] and
            (r['minimumSeparationPs']>0 if r['later'] else r['minimumSeparationPs'] is None),'edge samples')
    ok(not s['issues'] and s['external']>=0,'clock issue list')
    if seq:
        count=sum(v['reads'] for v in clocks);changes=sum(v['later'] for v in clocks)
        add('时钟端采样',f"{len(external)} 个外部非时钟输入与导出的 SDC 逐端口核对，最早 +2,500 ps。{seq:,} 只触发器累计 {count:,} 次采样，{changes:,} 次在时钟后有 D 变化。同刻及采样不符均为 0。独立于 Q 回放，不替代 STA。")
def sources(key,g,desired):
    where={};lookup=[]
    with io.BufferedReader(gzip.open(SIL/(key+'.die.gz')),1<<20) as f:
        hd=read_head(f,b'CLGDS004')
        ok(hd['report']['gds']==g['gds'],'GDS reference')
        def number():return struct.unpack('<i',f.read(4))[0]
        def word():return f.read(number()).decode()
        for _ in range(number()):word()
        lib=hd['library'];sizes=[4*len(m['pins']) for m in lib]
        count=number()
        for i in range(count):
            cell=word();k=number();f.read(12);pins=f.read(sizes[k]);lookup.append((cell,lib[k]))
            if cell in desired:
                ok(cell not in where,'duplicate physical instance')
                where[cell]=(i,lib[k],struct.unpack('<'+'i'*(len(pins)//4),pins))
    ok(set(where)==desired,'physical instances')
    with gzip.open(SIL/(key+'.magic.gz')) as f:
        h=read_head(f,b'CLMAG001');b=f.read(12*count)
        ok(h['gds']==g['gds'] and h['spice']==g['extractedDeck'] and h['atlas']==g['atlasSha'],'Magic')
        for cell,(index,m,nets) in where.items():
            suffix,mark,line=struct.unpack_from('<iii',b,index*12)
            ok(mark>0 and suffix>=0 and line>0,'device origin')
            where[cell]=(index,m,nets,h['masters'][m['name']],line,'X'+CELL+m['name']+'_'+str(suffix))
    return where,lookup
def check_rc(net,idx,pin,lib,rc,meta,lines,lookup,master):
    # Decode this net from the checked OpenRCX index and rebuild the RC tree.
    ix,offset=divmod(net-2,meta['blocks']);table=rc['offsets'];a,b=table[ix:ix+2]
    with (SIL/(meta['key']+'.rc')).open('rb') as f:f.seek(a);body=io.BytesIO(zlib.decompress(f.read(b-a)))
    for _ in range(offset+1):
        n=struct.unpack('<I',body.read(4))[0]
        payload=body.read(n)
    r=io.BytesIO(payload)
    def parse(fmt):return struct.unpack('<'+fmt,r.read(struct.calcsize('<'+fmt)))
    total,n,cn=parse('dHH')
    nodes=[parse('id') for _ in range(n)]
    links=[parse('HHd') for _ in range(n-1)]
    other=[parse('Hiid') for _ in range(cn)]
    ok(not r.read(1) and nodes[0][0]==idx*64+pin,'RC driver')
    caps=[c for name,c in nodes]
    for i,_,_,c in other:caps[i]+=c
    attach=0;labels={}
    for j,(q,_) in enumerate(nodes):
        if not j or q< -1:continue
        if q==-1:load=meta['outputLoad'];labels[j]=None
        else:
            name,m=lookup[q//64];term=m['pins'][q%64]
            values=lib['pins'][m['name']+'.'+term]
            load=sum(values)/2;labels[j]=name+':'+term
        attach+=load;caps[j]+=load
    def point(j):return 'n'+str(len(master['nodes'])+j if j else pin)
    expected={'C'+str(i):(point(i),'0',c) for i,c in enumerate(caps) if c>0}
    expected.update({'R'+str(i):(point(a),point(b),z) for i,(a,b,z) in enumerate(links)})
    for line in lines:
        if line[0] in ('C','R') and not line.startswith('ChipLab'):
            k,u,v,value=line.split();p,q,c=expected.pop(k)
            ok((p,q)==(u,v) and near(c,float(value.removesuffix('f'))),'wrong R or C value')
    ok(not expected,'R/C omitted')
    return total,len(links),attach,labels
def classification(m,levels):
    reach={j for j,name in enumerate(m['nodes']) if name in m['input']+['VPWR','VGND','VNB','VPB']}
    while True:
        n=len(reach)
        for t in m['mos']:
            q=t['p'];a,b=t['source'],t['drain']
            if levels[t['gate']]==int(not q) and levels[a]==levels[b]==int(q) and (a in reach or b in reach):reach.update([a,b])
        if n==len(reach):break
    return ['floating' if s<0 else 'checked' if j in reach else 'limited' for j,s in enumerate(levels)]
def raw_table(raw,meta,channels):
    hdr,sep,body=raw.partition(b'Binary:\n')
    ok(sep and len(hdr)<65536,'binary header');header=hdr.decode().splitlines()
    def field(key):return next(s.split(':',1)[1].strip() for s in header if s.startswith(key+':'))
    cols=int(field('No. Variables'));n=int(field('No. Points'))
    ok(field('Plotname')=='Transient Analysis' and field('Flags')=='real' and len(body)==n*cols*8,'raw shape')
    first=header.index('Variables:')+1
    names=[s.split()[1] for s in header[first:first+cols]]
    ok(names[0]=='time' and set(names[1:])==set(channels) and len(names)==1+len(channels),'raw nodes')
    samples=list(struct.iter_unpack('<'+'d'*cols,body))
    ok(all(math.isfinite(x) for row in samples for x in row) and all(a[0]<b[0] for a,b in zip(samples,samples[1:])),'raw samples')
    ts=[row[0]*1e12-meta['rawZeroPs'] for row in samples]
    first=max(i for i,t in enumerate(ts) if t< -870)
    return ts[first:],{name:[v[i] for v in samples[first:]] for i,name in enumerate(names) if i}
def downcase(x):
    if type(x)==list:return list(map(downcase,x))
    if type(x)==dict:return {k.lower():downcase(v) for k,v in x.items()}
    return x
def trace(key,g,timing,rc,revision,item,negative,places,lookup):
    path=HERE/item['archive']
    with zipfile.ZipFile(path) as z:
        ok(sorted(z.namelist())==['analysis.log','local.cir','ngspice.raw','scope.csv','source.json'],'ZIP contents')
        meta=json.loads(z.read('source.json'));deck=z.read('local.cir');raw=z.read('ngspice.raw');table=z.read('scope.csv')
        log=z.read('analysis.log')
        ok(b'active PDK include tree' in log and not re.search(rb'(?im)^(Error|Fatal|doAnalyses|run simulation\(s\) aborted)',log),'ngspice status')
    ok(sha(deck)==item['Hash']==meta['Hash'] and meta['pdk']==revision['library'] and
        (meta['design'],meta['gds'],meta['atlas'],meta['spice'],meta['magic'])==(key,g['gds'],g['atlasSha'],g['extractedDeck'],revision['origin']),'revisions')
    corner=meta['corner'];variant,pvt=corner.split('_',1);process=pvt[:2]
    lib=next(a for a in rc['liberty'] if a['id']==pvt);network=next(a for a in rc['variants'] if a['rc']==variant)
    ok(meta['liberty']==lib['sha'] and meta['spef']==network['sha'] and
        meta['sdf']==next(v['sha256'] for v in timing['corners'] if v['id']==corner),'SDF/SPEF/Liberty')
    ok((meta['Temperature'],meta['Vdd'])==PVT[process] and meta['externalInputPs']==(0 if negative else 2500),'test settings')
    lines=deck.decode().splitlines()
    ok(lines[1]=='.lib /opt/chiplab/pdk/sky130A/libs.tech/ngspice/sky130.lib.spice '+process and
        lines[3]=='.temp '+str(meta['Temperature']) and lines[-1]=='.end' and
        all(not s.startswith(('.ic ','.nodeset ','.control')) for s in lines),'simulation deck')
    idx,m,nets,ex,line,call=places[meta['cell']]
    ok(meta['master']==m['name'] and line==meta['line'] and meta['origin']==call and
        downcase(meta['devices'])==ex['devices'],'actual placement and transistor aliases')
    if not negative:
        ok((item['master'],item['gate'],item['corner'],item['eventCount'],item['sequential'],item['sample'])==
            (m['name'],meta['cell'],corner,len(meta['Changes']),m['sequential'],meta['sampledClock']),'stored test conditions')
    labels=m['nodes'];out=labels.index(m['output'][0]);Nloc=len(labels);vdd=meta['Vdd']
    def node(n):
        name=labels[n]
        if name in ('VGND','VNB'):return '0'
        if name in ('VPWR','VPB'):return 'vdd'
        return 'n'+str(n)
    xa={v['line']:v['text'] for t in ex['devices'] for v in t['names']}
    actual=[s.split() for s in lines if s.startswith('X')]
    ok(len(xa)==len(actual)==len(m['mos']),'channel count')
    def params(p):return {k:float(v) for k,v in (t.split('=') for t in p)}
    for j,entry in enumerate(actual):
        ref=xa[sorted(xa)[j]].split()
        ok(entry[0]=='X'+str(j) and entry[1:5]==[node(ex['nodes'].index(q)) for q in ref[1:5]] and
            entry[5]==ref[5] and params(entry[6:])==params(ref[6:]),'device identity or dimensions')
    total,resistors,loads,ends=check_rc(nets[out],idx,out,lib,network,rc,lines,lookup,m)
    ok(near(total,meta['Total']) and resistors==meta['resistors'] and near(loads,meta['loadFf']),'wire loading')
    inputs=[labels.index(n) for n in m['input']]
    ok({v.split()[1] for v in lines if v.startswith('V')}=={'vdd',*(node(n) for n in inputs)},'only external inputs are driven')
    low,high=(m['states'][meta[i]] for i in ('Before','After'))
    pre=meta['rawZeroPs'];far=meta['Sink']
    ok(pre==(12500 if m['sequential'] else 5200) and meta['SampleStep']==5 and meta['RequestedRamp']==120,'PWL boundary')
    for n in inputs:
        text=next(v for v in lines if v.startswith('V'+str(n)+' '))
        ramp=[]
        if 'PWL(' in text:
            data=text.split('PWL(')[1].split(')')[0].split();ok(len(data)%4==2,'PWL')
            for i in range(2,len(data),4):
                t0,x,t1,y=data[i:i+4];start=float(t0[:-1])-pre;end=float(t1[:-1])-pre
                if end< -870:continue
                ramp.append(((start+end)/2,end-start,int(float(y)>vdd/2)))
                ok({float(x),float(y)}=={0,vdd} and start<end,'stimulus amplitude')
        expected=[(v['Stamp'],v['Width'],v['Logic']) for v in meta['Changes'] if v['Pin']==n]
        ok(len(ramp)==len(expected) and all(all(near(a,b) for a,b in zip(left,right)) for left,right in zip(ramp,expected)),'PWL is not pin arrival')
    if m['sequential']:
        clk=labels.index('CLK');d=labels.index('D')
        tick,=[e['Stamp'] for e in meta['Changes'] if e['Pin']==clk and e['Logic']==1]
        history=[e for e in meta['Changes'] if e['Pin']==d]
        pri=[v for v in history if v['Stamp']<tick];nexts=[v for v in history if v['Stamp']>tick]
        code=pri[-1]['Logic'] if pri else low[d];rec=meta['sampledClock']
        ok((rec['Instance'],rec['ClockPs'],rec['Expected'],rec['Sampled'],rec['D'],rec['Matches'],rec['Ambiguous'])==
            (idx,tick,high[out],code,code,not negative,False) and rec['PreviousD']==(pri[-1]['Stamp'] if pri else None)
            and rec['NextD']==(nexts[0]['Stamp'] if nexts else None),'sampling crossed the clock incorrectly')
        if negative:ok((tick,code,rec['PreviousD'],high[out])==(2128,0,1770,1) and rec==item['capture'],'counterexample')
    var={n:'v('+node(n)+')' for n in range(Nloc) if node(n).startswith('n')}
    save=set(re.findall(r'v\(n\d+\)',deck.decode()))
    if far:
        extra=save-set(var.values());ok(len(extra)==1,'far receiver');farvar=extra.pop()
        i=int(farvar[3:-1])-Nloc
        ok(i in ends and ends[i] in (None,far),'RC sink identity');var[Nloc]=farvar
    ok(set(var.values())==save,'unobserved nodes')
    t,ys=raw_table(raw,meta,save)
    signals=[ys[var[j]] if j in var else [vdd if node(j)=='vdd' else 0]*len(t) for j in range(Nloc+bool(far))]
    ok(len(t)==item['Count'] and len(t)>600 and near(t[-1],float(lines[-2].split()[2][:-1])-pre),'sample count and duration')
    csv=table.decode('utf-8-sig').splitlines()
    ok(csv[0].split(',')==['t_ps']+[f'n{j}_{s}' for j,s in enumerate(labels+([far] if far else []))] and len(csv)==len(t)+1,'scope CSV')
    for r,line in enumerate(csv[1:]):
        v=list(map(float,line.split(',')))
        ok(len(v)==len(signals)+1 and v[0]==t[r] and all(col[r]==w for col,w in zip(signals,v[1:])),'CSV is not original raw data')
    for n,z in [(out,'Output'),(Nloc,'Farthest')]:
        crossings=[]
        if n<len(signals):
            for j,(u,v) in enumerate(zip(signals[n],signals[n][1:])):
                if (u>=vdd/2)!=(v>=vdd/2):
                    crossings.append((t[j]+(t[j+1]-t[j])*(vdd/2-u)/(v-u),v>u))
        stored=meta[z]
        ok(item[z]==stored and len(stored)==len(crossings) and all(near(u,v['Ps']) and sign==v['Rise'] for (u,sign),v in zip(crossings,stored)),'50 percent crossings')
        ok(bool(crossings)==(n<len(signals) and not negative),'output crossing expectation')
    cnt=Counter();errors=0
    for levels,index in [(low,min(range(len(t)),key=lambda j:abs(t[j]+705))),(high,-1)]:
        classes=classification(m,levels)
        for n,col in enumerate(signals):
            j=n if n<Nloc else out;kind=classes[j];cnt[kind]+=1
            if kind=='checked':errors+=int(col[index]<.8*vdd if levels[j] else col[index]>.2*vdd)
    ok(errors==len(meta['Differences'])==item['difference'] and (errors>0)==negative and
        all(cnt[q.lower()]==meta[q]==item[q] for q in ('Checked','Limited','Floating')),'power rail checks')
    if key=='cpu':
        # Independently measured full-library runs that predate the fast path.
        with zipfile.ZipFile(HERE/'library-baseline'/item['archive']) as z:
            ok(z.read('local.cir')==deck and z.read('ngspice.raw').partition(b'Binary:\n')[2]==raw.partition(b'Binary:\n')[2],
               'pruned PDK view changed raw samples')
    return len(t),cnt['checked'],len(actual)

def local(d,g,timing,s,add):
    k=d.key
    g=dict(g,extractedDeck=digest(d.out/(d.name+'.spice')))
    sampling(d,g,timing,s,add)
    p=load(EV/(k+'.local.json'));rc=load(d.out/'spef.json')
    ok(p['result']=='PASS' and p['key']==k and p['gds']==g['gds'] and p['atlas']==g['atlasSha'] and
       p['rc']==rc['index'] and p['library']==digest(PDK/'libs.tech/ngspice/sky130.lib.spice'),'identity')
    match(SIL/(k+'.magic.gz'),p['origin'])
    trials=p['results'];negative=p['counterexample']
    ok((negative is not None)==(k=='bank') and len(trials)==(4 if k=='cpu' else (2 if s['storage'] else 1)) and
        any(q['sequential'] for q in trials)==bool(s['storage']) and
        {v['corner'].split('_')[1] for v in trials}==({'tt','ff','ss'} if k=='cpu' else {'tt'}),'case list')
    names=['Native/'+v for v in LOCAL+['Silicon/'+k+'.delay.gz','Silicon/'+k+'.ports.json']]
    runs=trials+([negative] if negative else [])
    measured=p['terminalTests']
    paired={r['source']:r for r in measured}
    ok(len(paired)==len(runs)==len(measured) and set(paired)=={q['Hash'] for q in runs},'all ammeter runs')
    names+=['verification/native-spice/'+q['archive'] for q in runs+measured]
    manifest(ROOT,p['files'],names)
    places,lookup=sources(k,g,{q['gate'] for q in trials})
    results=[trace(k,g,timing,rc,p,q,False,places,lookup) for q in trials]
    if negative:
        ok(negative['expected']=='OUTSIDE_SDC','counterexample classification')
        trace(k,g,timing,rc,p,negative,True,places,lookup)
        add('输入早到反例','同一 U000586，CLK 在 2,128 ps。数据与芯片时钟同时发起时 D 提前 358 ps 变低，采到 0。按约束后采到 1。两次均从反提取器件电压核对。','对照')
    current=[ammeters(HERE,q,paired[q['Hash']],places,lookup,raw_table,sha,ok) for q in runs]
    add('四端电流复核',f"{len(runs)} 组插表前后对照，{sum(v[1] for v in current):,} 个器件样本、{sum(v[0] for v in current):,} 个时间点。复核 D/G/S/B、供电积分和 CSV。最大电压差 {max(v[2] for v in current)*1e6:.3f} µV，四端和残差 {max(v[3] for v in current):.2e} A，内部与供电、输入节点残差 {max(v[4] for v in current):.2e} A。")
    add('逐门仿真抽查',f"{len(trials)} 组 ngspice 局部瞬态，{sum(v[0] for v in results):,} 个时间点。逐项核对全部反提取器件、引脚到达、输出网 RC、原始波形和 {sum(v[1] for v in results)} 个首尾强驱动电平。弱传输及悬空单列。"+('四组完整库和选用器件库的原始采样逐位相同。' if k=='cpu' else ''))
if __name__=='__main__':
    import sys
    from foundation import Design
    for k in sys.argv[1:]:
        d=Design(k)
        local(d,load(d.out/'geometry.json'),load(d.out/'delays.json'),load(EV/(k+'.sdf.json')),lambda *msg:None)
        print('PASS local',k,flush=True)

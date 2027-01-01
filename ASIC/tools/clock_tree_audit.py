"""Independent reverse lookup of all clock-tree endpoints in raw STA outputs.

Do not use the native SDF index to derive delays. Parse every relevant SDF
interconnect and buffer arc, follow cell truth tables in the GDS atlas, and
check the native traces for both polarities. Compare against the unrounded
network latency extrema from STA, accounting for each 1 ps SDF quantization.
"""
from foundation import *
from stress_audit import N,EV,need,match,manifest
from live_audit import read_head
import gzip,struct,io,sys,re
from functools import lru_cache
from collections import Counter
from decimal import Decimal

def clock_files(key,g):
    path=EV/(key+'.cts.json')
    c=load(path)
    require=['Checks/ClockTreeTests.cs','Layout/ClockTree.cs','Layout/Conductor.cs','Layout/DelayAtlas.cs',
        'Layout/Die.cs',f'Silicon/{key}.ports.json',f'Silicon/{key}.delay.gz']
    manifest(N,c['files'],require)
    need((c['key'],c['result'],c['atlas'],c['gds'],c['clock'])==(key,'PASS',g['atlasSha'],g['gds'],'clk'),'clock revision')
    match(EV/(key+'.cts.gz'),c['sha'])
    return c

def graph(d,info):
    lookup={};wires={};nets={};links={};adjacent=Counter()
    with gzip.open(EV/(d.key+'.cts.gz')) as f:
        need(f.read(8)==b'CLCTREE1','clock format')
        r,n=struct.unpack('<II',f.read(8))
        need((r,n)==(info['receivers'],info['nets']),'clock dimensions')
        for _ in range(r):
            i,up,net,pin,row,leaves,flags=struct.unpack('<6iB',f.read(25))
            need(i not in lookup and 0<=flags<=2 and leaves>=1,'clock node')
            lookup[i]=(up,net,pin,row,leaves,flags)
        for _ in range(n):
            net,tiles,count=struct.unpack('<3i',f.read(12))
            need(tiles>count>=0 and net not in nets,'clock conductor')
            nets[net]=(tiles,count)
        need(set(nets)=={v[1] for v in lookup.values()} and sum(t for t,n in nets.values())==info['tiles']
             and sum(n for t,n in nets.values())==info['vias'],'clock masks')
        times=[dict(zip(lookup,struct.iter_unpack('<ii',f.read(8*r)))) for _ in range(18)]
        need(not f.read(1) and all(len(t)==r for t in times),'clock payload length')
    with io.BufferedReader(gzip.open(N/'Silicon'/(d.key+'.die.gz')),1<<20) as f:
        header=read_head(f,b'CLGDS004')
        lib=header['library'];port=header['ports']['clk']
        need(info['clockNet']==port and header['report']['gds']==info['gds'],'clock terminal')
        def integer():return int.from_bytes(f.read(4),'little')
        for _ in range(integer()):f.read(integer())
        enc=[struct.Struct('<'+'i'*len(m['pins'])) for m in lib]
        src={port:b'clk'};desc={};leaves=set();buffer={};spare=protection=contacts=base=0
        for i in range(integer()):
            name=f.read(integer())
            k,x,y,o=struct.unpack('<4i',f.read(16));m=lib[k];pins=m['pins']
            a=enc[k].unpack(f.read(enc[k].size))
            for b in m['output']:
                n=a[pins.index(b)]
                if n not in nets:continue
                need(n not in src,'multiple clock sources')
                src[n]=name+b'.'+b.encode()
            for order,p in enumerate(m['input']):
                pin=pins.index(p);n=a[pin]
                if n not in nets:continue
                if i not in lookup:
                    if not m['mos'] and not m['output']:protection+=1
                    else:
                        need(len(m['output'])==1 and a[pins.index(m['output'][0])]<0 and not m['sequential'],'unused CLK instance')
                        spare+=1
                    continue
                up,net,position,row,total,flags=lookup[i]
                need((net,position,row)==(n,pin,base+order),'clock label')
                contacts+=sum(t['gate']==pin for t in m['mos'])
                if m['sequential']:
                    need(flags==2 and p=='CLK' and total==1,'leaf')
                    leaves.add(i)
                else:
                    need(len(m['input'])==len(m['output'])==1,'non-unary clock stage')
                    u=m['output'][0];out=pins.index(u)
                    need([r[out] for r in m['states']]==[flags,1-flags],'transmission polarity')
                    buffer[name]=(i,p.encode(),u.encode())
                name1=name+b'.'+p.encode()
                need(name1 not in wires,'duplicate sink')
                wires[name1]=(i,n);desc[i]=name.decode()
            need(not m['sequential'] or i in leaves,'FF absent from clock fanout')
            base+=len(m['input'])
    need(len(wires)==len(lookup) and (len(leaves),spare,protection,contacts)==
        (info['leaves'],info['unloaded'],info['protection'],info['contacts']),'physical clock devices')
    need(len(buffer)==len(lookup)-len(leaves) and set(src)==set(nets),'intermediate drivers')
    depth={}
    for node in leaves:
        p=node;count=0
        while p>=0:
            adjacent[p]+=1
            up,n,*_=lookup[p]
            expect=src[n].split(b'.')[0].decode()
            need((up==-1 and n==port and expect=='clk') or up>=0 and desc[up]==expect,'parent connection')
            p=up;count+=1;need(count<=info['depth'],'clock cycle')
        depth[node]=count
    need(max(depth.values())==info['depth'] and all(adjacent[i]==e[4] for i,e in lookup.items()),'branch load')
    return dict(lookup=lookup,depth=depth,names=desc,leaves=leaves,buffer=buffer,wires={p:(i,src[n]) for p,(i,n) in wires.items()},times=times)

@lru_cache(None)
def pair(body):
    vals=[]
    for field in re.findall(rb'\(([0-9.:]+)\)',body):
        a=field.split(b':')
        raw=Decimal(a[1 if len(a)==3 else 0].decode())*1000
        need(int(raw)==raw and raw>=0,'SDF resolution')
        vals.append(int(raw))
    need(len(vals) in (1,2),'SDF entry')
    return (vals[0],vals[-1])

def arcs(path,scope):
    sources=scope['wires'];cells=scope['buffer']
    wires={};gates={};current=None
    with gzip.open(path) as f:
        for line in f:
            if line.startswith(b'    (INTERCONNECT '):
                _,source,sink,rest=line.split(None,3)
                if sink not in sources:continue
                i,expected=sources[sink]
                need(source==expected and i not in wires,'SDF clock origin')
                wires[i]=pair(rest)
            elif line.startswith(b'  (INSTANCE '):
                current=cells.get(line.split()[1].rstrip(b')'))
            elif current and line.startswith(b'    (IOPATH '):
                i,x,y=current
                _,p,q,rest=line.split(None,3)
                need((x,y)==(p,q) and i not in gates,'ambiguous clock arc')
                gates[i]=pair(rest)
    need(len(wires)==len(sources) and len(gates)==len(cells),'missing SDF timing')
    return wires,gates

def check_direction(g,wires,gates,clock,stamp,entry):
    rise=entry['rising']
    @lru_cache(None)
    def visit(i):
        up,n,pin,row,total,mode=g['lookup'][i]
        before,pol=(0,rise) if up==-1 else visit(up)
        start=before+wires[i][not pol]
        after=pol^(mode==1)
        out=start+(0 if mode==2 else gates[i][not after])
        need((start,out)==stamp[i],'SDF discrepancy '+g['names'][i])
        return out,after
    result={}
    for i in g['leaves']:
        ps,pol=visit(i)
        need(pol==rise,'incorrect edge polarity')
        result[g['names'][i]]=ps
    visit.cache_clear()
    need((min(result.values()),max(result.values()))==(entry['firstPs'],entry['lastPs'])==
        (result[entry['first']],result[entry['last']]),'leaf extrema')
    section=clock.split('rise -> rise' if rise else 'fall -> fall',1)[1].split('skew',1)[0]
    ends=re.findall(r'([-+0-9.]+)\s+network latency (\S+)/CLK',section)
    need(len(ends)==2,'STA bounds missing')
    # A path with h wires has h-1 buffer arcs. Each reported SDF value has
    # at most 0.5 ps rounding error. STA reports here round to 10^-6 ns.
    errors=[];bound=(max(g['depth'].values())*2-1)*0.5+0.00051
    for (value,pin),p in zip(ends,(entry['firstPs'],entry['lastPs'])):
        actual=float(value)*1000
        errors.extend([abs(actual-result[pin]),abs(actual-p)])
    need(max(errors)<=bound,'outside SDF precision: '+str((ends,entry,errors)))
    return dict(id=entry['id'],rise=rise,first=ends[0][1],last=ends[1][1],
        earlyPs=float(ends[0][0])*1000,latePs=float(ends[1][0])*1000,
        maxErrorPs=round(max(errors),5),boundPs=bound)

def create(key):
    d=Design(key);p=load(d.out/'geometry.json');info=clock_files(key,p)
    match(N/'Silicon'/(key+'.die.gz'),p['atlasSha'])
    g=graph(d,info);corners=[]
    files={}
    for ix in range(9):
        a,b=info['meta'][2*ix:2*ix+2]
        name=a['id']
        need(a['rising'] and not b['rising'] and b['id']==name,'condition order')
        sdf=d.out/'timing'/(name+'.sdf.gz');clk=d.out/'reports/clocks'/(name+'.clock.rpt')
        files.update({str(f.relative_to(d.out)):digest(f) for f in (sdf,clk)})
        wires,gates=arcs(sdf,g)
        for j,e in enumerate((a,b)):
            corners.append(check_direction(g,wires,gates,clk.read_text(),g['times'][2*ix+j],e))
    q=dict(result='PASS',key=key,checked=len(g['lookup'])*18,layout=p['gds'],sha=info['sha'],
        script=digest(__file__),metadata=digest(EV/(key+'.cts.json')),files=files,corners=corners)
    save(EV/(key+'.cts-audit.json'),q)
    verify_tree(d,p,print)

def verify_tree(d,p,add):
    k=d.key;doc=clock_files(k,p)
    a=load(EV/(k+'.cts-audit.json'));index=load(d.out/'delays.json')
    s=load(d.out/'clock-audit.json')
    need(a['layout']==p['gds']==s['gds']==index['gds'] and a['script']==digest(__file__) and a['result']=='PASS'
        and a['key']==k and a['sha']==doc['sha'] and a['checked']==doc['receivers']*18 and
        doc['leaves']==load(d.out/'synthesis.json')['storage'] and doc['receivers']==doc['chains'] and
        doc['receivers']==doc['leaves']+doc['nets']-1,'clock traversal evidence')
    match(EV/(k+'.cts.json'),a['metadata'])
    required={}
    for c in index['corners']:
        name=c['id']
        required['timing/'+name+'.sdf.gz']=c['sha256']
        required['reports/clocks/'+name+'.clock.rpt']=s['corners'][name]['files']['clock.rpt']
    need(required==a['files'] and len(required)==len(a['corners'])==18,'timing corners')
    seen=set()
    for c in a['corners']:
        seen.add((c['id'],c['rise']))
        need(0<c['earlyPs']<=c['latePs'] and c['maxErrorPs']<=c['boundPs']<doc['depth'],'STA check')
    need(seen=={(n,b) for n in s['corners'] for b in (False,True)},'edge coverage')
    err=max(e['maxErrorPs'] for e in a['corners'])
    add('时钟树走线',f"{doc['leaves']:,} 个采样端，{doc['nets']:,} 条分支线，实测几何连通。另有 {doc['unloaded']:,} 个输出悬空的负载单元，无寄存器行为。")
    add('时钟双沿',f"9 组条件、双沿共 {a['checked']:,} 个接收端时刻，已从原始 SDF 分段复算。与 STA 最早、最晚时刻及对应端点的最大差值为 {err:.3f} ps，在逐段取整范围内。")

if __name__=='__main__':
    for k in sys.argv[1:]:
        print('Clock',k,flush=True);create(k)

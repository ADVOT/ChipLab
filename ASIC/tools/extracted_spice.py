"""Run extracted teaching macros with full signal RC and archive honest samples.
Output voltage traces are precomputed. They are not a CPU-wide analog model.
"""
from paired_rc import *
from channels import solve
import argparse,struct,csv
from itertools import product
import numpy as np

CORNERS={'tt':(1.8,25,'nom'),'ff':(1.95,-40,'min'),'ss':(1.60,100,'max')}
LIB=PDK/'libs.tech/ngspice/sky130.lib.spice'
LOAD=25 # fF per external output
RAMP=120 # ps

def schedule(key):
    seq=[]
    if key=='basics':
        # Start with an asserted async reset. Give enable and data a full
        # interval to settle before a positive edge. Include inhibited writes
        # and an asynchronous clear applied while CLK is high and Q is one.
        last=0;previous=0
        def row(a,b,c,e,h,r):
            nonlocal last,previous
            word=a+b+c
            if r:last=0
            elif h and not previous and e:last=word&1
            previous=h
            seq.append((len(seq)*4000,dict(a=a,b=b,cin=c,en=e,clk=h,rst=r),
                  dict(inv_a=1-a,buf_a=a,nand_ab=1-(a&b),nor_ab=1-(a|b),xor_ab=a^b,
                       and_ab=a&b,or_ab=a|b,sel_ab=b if c else a,sum=word&1,cout=word>>1,q=last)))
        row(0,0,0,0,0,1)
        for a,b,c in product((0,1),repeat=3):
            for e in (0,1):
                for clk in (0,1,0):row(a,b,c,e,clk,0)
        for clk,r in ((0,0),(1,0),(1,1),(1,0),(0,0)):row(0,1,0,1,clk,r)
        return seq,len(seq)*4000
    def bus(name,v):return {f'{name}[{j}]':(v>>j)&1 for j in range(32)}
    for t,a,b,ci in [(0,0x7fffffff,0,0),(4000,0x7fffffff,1,0),(49000,0xffffffff,1,0),(55000,0xffffffff,0,0)]:
        w=a+b+ci
        seq.append((t,bus('a',a)|bus('b',b)|dict(cin=ci),bus('y',w)|dict(cout=w>>32)))
    return seq,100000

def make_deck(p,corner,seq,stop):
    vdd,temp,_=CORNERS[corner]
    deck=['ChipLab / '+p.d.name+' / GDS devices + distributed OpenRCX interconnect',
          f'.lib {LIB} {corner}', '.option scale=1u method=gear reltol=0.0001',f'.temp {temp}',f'VDD vdd 0 {vdd}']
    deck.extend(p.devs);deck.extend(p.rc.elements())
    for n,(port,role) in enumerate(sorted(p.rc.ports.items())):
        node=p.rc.nodes[port]
        if role=='O':
            deck.append(f'Cload{n} {node} 0 {LOAD}f');continue
        last=seq[0][1][port];pts=[f'0 {vdd*last}']
        for t,v,_ in seq[1:]:
            if v[port]!=last:
                pts.extend([f'{t}p {vdd*last}',f'{t+RAMP}p {vdd*v[port]}'])
                last=v[port]
        deck.append(f'Vin{n} {node} 0 PWL('+' '.join(pts)+')')
    signals=sorted((set(p.rc.nodes.values())|{v for q in p.chips.values() for v in q['signals'].values()})-{'0','vdd'})
    for off in range(0,len(signals),10):
        deck.append('.save '+' '.join('v('+a+')' for a in signals[off:off+10]))
    deck.extend([f'.tran 20p {stop}p 0 20p','.end'])
    return '\n'.join(deck)+'\n',signals

def read_binary(path,expected,stop):
    with path.open('rb') as src:
        fields={}
        while True:
            l=src.readline().decode('ascii').strip()
            if l=='Variables:':break
            if not l:raise ValueError('incomplete ngspice header')
            k,s=l.split(':',1);fields[k]=s.strip()
        require(fields['Flags']=='real' and fields['Plotname']=='Transient Analysis','not a real transient')
        n=int(fields['No. Variables']);steps=int(fields['No. Points'])
        names=[]
        for j in range(n):
            i,v,role=src.readline().decode('ascii').split()[:3]
            require(int(i)==j and role==('voltage' if j else 'time'),'channel')
            if j:
                require(v.startswith('v(') and v.endswith(')'),'unexpected variable '+v)
                names.append(v[2:-1])
        require(src.readline().strip()==b'Binary:' and set(names)==set(expected) and n-1==len(expected),'node set')
        data=np.fromfile(src,dtype='<f8').reshape(steps,n)
    time=data[:,0]*1e12
    require(np.isfinite(data).all() and abs(time[0])<1e-6 and np.all(np.diff(time)>0) and abs(time[-1]-stop)<.01,'incomplete timeline')
    return time,{v:data[:,i+1] for i,v in enumerate(names)}

def ideal(p,v,golden):
    # Independent, simultaneous word-level expectation for every external
    # output. Only propagate settled gate values once all fan-ins are known.
    stable=dict(v);local={};rem=set(p.logic)
    for tag,(cell,pins) in p.logic.items():
        if p.db[cell].seq:stable[pins['Q']]=golden['q']
    while rem:
        fresh=set()
        for tag in sorted(rem):
            cell,pins=p.logic[tag];m=p.db[cell]
            if any(pins[i] not in stable for i in m.input):continue
            inputs={n:stable[pins[n]] for n in m.input}
            expected={'Q':golden['q']} if m.seq else m.logic(inputs)
            state=solve(m,inputs,golden['q'] if m.seq else None)
            for n,want in expected.items():
                require(state[n]==want and stable.setdefault(pins[n],want)==want,tag)
            local[tag]=state;fresh.add(tag)
        if not fresh:raise ValueError('combinational cycle')
        rem-=fresh
    require(all(stable[n]==v for n,v in golden.items()),'independent arithmetic')
    require(stable.keys()==p.rc.nets,'net coverage')
    return stable,local

def crossing(time,wave,lo,hi,vdd,start,finish):
    idx=np.flatnonzero((time[:-1]>=lo-1e-6)&(time[1:]<=hi+.001)&
        ((wave[:-1]<vdd*.5)!=(wave[1:]<vdd*.5)))
    rising=wave[idx+1]>wave[idx]
    require(len(idx)==1 and int(rising[0])==finish and start!=finish,'non-unique threshold '+str((lo,hi,len(idx))))
    j=idx[0];ratio=(.5*vdd-wave[j])/(wave[j+1]-wave[j])
    return round(float(time[j]+ratio*(time[j+1]-time[j])),4)

def full_strength(cell,state):
    # Classify diffusion islands from the transistor graph *without looking at
    # their measured voltages*. A high passed only through nFETs or a low only
    # through pFETs need not reach a logic rail. Never waive a gate or output.
    strong=set(cell.input+list(POWER))
    while True:
        old=len(strong)
        for tr in cell.mos:
            if state[tr.g]==int(tr.p) or state[tr.s]!=int(tr.p):continue
            if tr.s in strong or tr.d in strong:strong.update((tr.d,tr.s))
        if old==len(strong):return strong

def score(p,corner,times,waves,schedule,stop,out):
    vdd,_,_=CORNERS[corner]
    failed=[];counts=Counter();nfloat=0;holds=[];maxlo=-10.;minhi=10.
    diffusion=[];degraded=0;opposite=0;weak=0
    for idx,(t,v,gold) in enumerate(schedule):
        next_t=schedule[idx+1][0] if idx+1<len(schedule) else stop
        j=np.searchsorted(times,next_t-200)
        when=float(times[j]);stable,local=ideal(p,v,gold)
        def verify(group,trace,want):
            nonlocal nfloat,maxlo,minhi
            if trace in ('0','vdd'):return
            x=float(waves[trace][j])
            if want==-1:
                nfloat+=1;return
            counts[group]+=1
            if want:minhi=min(x,minhi)
            else:maxlo=max(x,maxlo)
            if (x<.8*vdd if want else x>.2*vdd):failed.append((idx,group,trace,want,x))
        for n,net in p.rc.owner.items():verify('spef',p.rc.nodes[n],stable[net])
        for tag,m in p.chips.items():
            cell=p.db[m['master']]
            s=local[tag];strong=full_strength(cell,s)
            for k in cell.nodes:
                if k in cell.pins:continue
                trace=m['signals'][k];bit=s[k]
                if k in cell.gates:
                    require(bit in (0,1),'floating gate')
                    verify('gate',trace,bit)
                elif k in strong:
                    require(bit in (0,1),'floating strongly driven diffusion')
                    verify('strongDiffusion',trace,bit)
                else:
                    x=float(waves[trace][j])
                    if bit<0:
                        nfloat+=1
                        diffusion.append([idx,when,tag,k,trace,'Z','floating',x,'',''])
                    else:
                        weak+=1
                        outside=(x<.8*vdd if bit else x>.2*vdd)
                        disagree=int(x>.5*vdd)!=bit
                        degraded+=int(outside);opposite+=int(disagree)
                        diffusion.append([idx,when,tag,k,trace,bit,'pass-limited',x,int(outside),int(disagree)])
        for pin in sorted(gold):
            trace=p.rc.nodes[pin]
            verify('output',trace,gold[pin])
            holds.append([idx,when,pin,gold[pin],float(waves[trace][j])])
    with (out/'diffusion.csv').open('w',newline='') as h:
        csv.writer(h).writerows([['index','ps','instance','node','trace','idealDrive','classification','measured_V','outside20_80','opposite50'],*diffusion])
    with (out/'readings.csv').open('w',newline='') as w:
        rows=csv.writer(w);rows.writerow(['index','ps','port','logic','measured_V']);rows.writerows(holds)
    print('Settled samples',p.d.key,corner,dict(counts),'Z',nfloat,'pass-limited',weak,'outside 20/80',degraded,'opposite 50%',opposite,'failed',len(failed),flush=True)
    require(not failed,f'wrong samples ({len(failed)}): {failed[:8]}')
    edges=[]
    if p.d.key=='adder':
        for n in (1,3):
            t=schedule[n][0];u=schedule[n+1][0] if n<3 else stop
            bit=1 if n==1 else 0
            ref=crossing(times,waves[p.rc.nodes['b[0]']],t,u,vdd,1-bit,bit)
            points=[]
            for j in range(31 if bit else 32):
                ident=f'U{5*j+4:06}'
                require(p.chips[ident]['master'].startswith('or2_'),'ripple topology')
                name=p.chips[ident]['signals']['X']
                value=crossing(times,waves[name],t,u,vdd,1-bit,bit)
                require(value>ref,'non-causal carry')
                points.append(dict(bit=j,instance=ident,node=name,time=value,delay=round(value-ref,4)))
            edges.append(dict(source='b[0]',rise=bool(bit),time=ref,carry=points))
    return dict(samples=dict(counts),floatingExcluded=nfloat,passLimited=weak,passOutsideRails=degraded,passOppositeHalf=opposite,maxLow=maxlo,minHigh=minhi,wrong=0,edges=edges)

def encode(p,out,corner,times,waves,seq,score):
    vdd,temp,rc=CORNERS[corner]
    names=sorted(waves)
    rows={n:i for i,n in enumerate(names)}|{'0':-1,'vdd':-2}
    chips={n:dict(master=m['master'],pins={k:rows[v] for k,v in m['signals'].items()}) for n,m in p.chips.items()}
    connection={k:rows[p.rc.nodes[k]] for k in p.rc.ports}
    header=dict(schema=1,key=p.d.key,top=p.d.name,gds=p.g['gds'],atlas=p.g['atlasSha'],measure='ps',stepV=0.0001,
                nsamples=len(times),vdd=vdd,temp=temp,corner=corner,rc=rc,load=LOAD,ramp=RAMP,
                chips=chips,ports=connection,labels=names,source=seq,summary=score)
    data=json.dumps(header,sort_keys=True,separators=(',',':')).encode('utf8')
    dest=ASIC.parent/'Native/Silicon'/(p.d.key+'.'+corner+'.pex.gz')
    with dest.open('wb') as raw,gzip.GzipFile(fileobj=raw,mode='wb',compresslevel=4,mtime=0) as f:
        f.write(b'CLPEX001'+struct.pack('<I',len(data))+data)
        f.write(times.astype('<f8').tobytes())
        for n in names:
            v=np.rint(waves[n]*10000)
            require(v.min()>=-32768 and v.max()<32768,'quantization overload')
            f.write(v.astype('<i2').tobytes())
        f.write(b'PEND')
    return dest

def run(key,corner):
    vdd,temp,rc=CORNERS[corner]
    p=Pex(key,rc);work=BASE/'pex'/key/corner;out=p.d.out/'pex'/corner
    for folder in (work,out):folder.mkdir(exist_ok=True,parents=True)
    seq,stop=schedule(key)
    deck,expected=make_deck(p,corner,seq,stop)
    circuit=work/'macro.cir';circuit.write_text(deck)
    save(out/'bindings.json',p.bindings(),None)
    print('Transient',key,corner,len(p.devs),'MOS',len(expected),'nodes',stop,'ps',flush=True)
    elapsed=cmd(['ngspice','-n','-b','-r','transient.raw','macro.cir'],work,'analysis.log')
    log=work/'analysis.log'
    require(not re.search(r'^(?:Error|Fatal|doAnalyses|run simulation\(s\) aborted)',log.read_text(),re.I|re.M),'ngspice error')
    times,waves=read_binary(work/'transient.raw',expected,stop)
    stats=score(p,corner,times,waves,seq,stop,out)
    dest=encode(p,out,corner,times,waves,seq,stats)
    for file in (circuit,log):shutil.copyfile(file,out/file.name)
    report=dict(result='PASS',corner=corner,vdd=vdd,temperature=temp,rc=rc,steps=len(times),durationPs=stop,
                wires=len(expected),loadFf=LOAD,rampPs=RAMP,elapsed=elapsed,summary=stats,
                files={n:digest(out/n) for n in ['analysis.log','readings.csv','diffusion.csv','macro.cir','bindings.json']},
                libraries={str(LIB):digest(LIB),str(SPICE):digest(SPICE)},trace=digest(dest),raw=digest(work/'transient.raw'),
                policy='20/80 rail test on external pins, all SPEF nodes, all MOS controls and full-strength diffusion. Floating and pass-limited internal source/drain nodes classified by graph before checking voltage and reported separately.',
                limits='Ideal external voltage sources and power rails. OpenRCX distributed signal RC. No package or whole-CPU analog transient.',
                **p.summary())
    save(out/'verified.json',report)
    print('PASS extracted',key,corner,len(times),'points',elapsed,'s','max 0',stats['maxLow'],'min 1',stats['minHigh'],
        [(z['rise'],z['carry'][-1]['delay']) for z in stats['edges']],flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('designs',nargs='+',choices=['basics','adder'])
    ap.add_argument('--corners',nargs='+',default=list(CORNERS),choices=CORNERS)
    args=ap.parse_args()
    for c in args.corners:
        for k in args.designs:run(k,c)

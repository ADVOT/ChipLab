"""Check the desktop's RC first moment against an independent transient.
Read selected networks from original OpenRCX SPEF, not the binary index or the
desktop topology. Keep neighbour potentials fixed, include Liberty pin loads
and the core output load. The source is ideal. No gate propagation is implied.
"""
from foundation import *
import argparse, gzip, math, re
from functools import lru_cache
from collections import defaultdict
import numpy as np

def check(flag,caption):
    if not flag:raise ValueError(caption)

@lru_cache(None)
def pins(pvt):
    # Separate reader for Liberty, not sharing indexing logic with the viewer.
    path=HD/'lib'/('sky130_fd_sc_hd__'+pvt+'.lib')
    result={}
    with path.open() as f:
        for line in f:
            if line.startswith('    cell ('):
                cell=line.split('"')[1];pin=None
            elif line.startswith('        pin ('):
                pin=line.split('"')[1]
            elif line.startswith('        }'):pin=None
            elif line.startswith(('            rise_capacitance :','            fall_capacitance :')) and pin!=None:
                result[cell,pin,'rise_' in line]=float(line.split()[-1].strip(';'))*1000
    return result

def networks(path,required):
    table={}
    with gzip.open(path,'rt') as f:
        for s in f:
            if s.startswith('*NAME_MAP'):break
        for s in f:
            if s.startswith('*PORTS'):break
            if s.strip():
                token,n=s.split()
                table[token]=n
        def decode(word):
            if word[0]!='*':return word
            k,sep,t=word.partition(':')
            return table[k]+sep+t
        for s in f:
            if not s.startswith('*D_NET '):continue
            name=decode(s.split()[1])
            if name not in required:continue
            body=[]
            for line in f:
                if line.startswith('*END'):break
                body.append(line)
            ends,rest=''.join(body).split('*CAP\n');p,q=rest.split('*RES\n')
            terms={};cuts=[];gnd={};links=[]
            for line in ends.strip().splitlines()[1:]:
                data=line.split();tag,role=data[0],data[2]
                n=decode(data[1])
                terms[n]=role,(data[-1] if tag=='*I' else '')
            for line in p.splitlines():
                x=line.split()
                if len(x)==3:gnd[decode(x[1])]=float(x[2])*1000
                else:cuts.append((decode(x[1]),decode(x[2]),float(x[3])*1000))
            for line in q.splitlines():
                _,a,b,r=line.split();links.append((decode(a),decode(b),float(r)))
            yield name,(terms,gnd,cuts,links)

def simulate(folder,out,tag,case,raw):
    terms,caps,coupling,resistors=raw
    rise=case['rise']
    pvt=case['pvt'];pin=pins(pvt)
    drive=case['drive'];sink=case['sink']
    attach=defaultdict(float)
    for k,(direc,master) in terms.items():
        if master:
            if direc=='I':attach[k]=pin[master,k.split(':')[-1],rise]
            else:check(drive==k,'cell driver')
        elif direc=='O':attach[k]=25.
        else:check(drive==k,'port driver')
    check(sink in attach and drive not in attach,'bad receiver')
    check(math.isclose(sum(attach.values()),case['loads'],rel_tol=1e-10),'pin loads')
    check(math.isclose(sum(caps.values()),case['ground'],rel_tol=1e-10),'shunt')
    check(math.isclose(sum(v for _,_,v in coupling),case['coupled'],rel_tol=1e-10),'coupling')
    idx={w:'n'+str(i) for i,w in enumerate(caps)}
    check(case['taps']==len(idx),'SPEF size')
    val=case['momentFs']*1e-15
    # The integral of a normalized input minus the response of a passive
    # unity-gain network is independent of the linear source rise time.
    span=max(5e-12,val*52)
    start=span*.02;stop=span*.06
    a,b=(0,1) if rise else (1,0)
    src=[f"ChipLab    {case['key']} {case['rc']} {pvt} {drive} -> {sink}    normalized linear RC",
         '.option reltol=2e-7 vntol=1e-10 abstol=1e-14 method=trap',
         f'Vsrc {idx[drive]} 0 PWL(0 {a} {start:.12g} {a} {stop:.12g} {b})']
    for i,(name,c) in enumerate(caps.items()):
        if c>0:src.append(f'Cg{i} {idx[name]} 0 {c:.12g}f')
    for i,(name,c) in enumerate(attach.items()):
        if c>0:src.append(f'Cp{i} {idx[name]} 0 {c:.12g}f')
    for i,(l,r,c) in enumerate(coupling):
        check((l in idx)!=(r in idx),'coupling endpoints')
        if c>0:src.append(f'Cc{i} {idx.get(l,idx.get(r))} 0 {c:.12g}f')
    for i,(l,r,ohm) in enumerate(resistors):
        src.append(f'R{i} {idx[l]} {idx[r]} {ohm:.12g}')
    src.extend(['.control','set noaskquit','set wr_singlescale','set numdgt=14',
        f'tran {span/4096:.12g} {span:.12g} 0 {span/4096:.12g}',
        f'wrdata {tag}.dat v({idx[drive]}) v({idx[sink]})','quit','.endc','.end'])
    cir=folder/(tag+'.cir')
    cir.write_text('\n'.join(src)+'\n')
    log=tag+'.log'
    cmd(['ngspice','-b',cir.name],folder,log)
    check('No. of Data Rows :' in (folder/log).read_text() and 'Error' not in (folder/log).read_text(),'transient '+tag)
    samples=np.loadtxt(folder/(tag+'.dat'))
    t,x,y=samples.T
    check(len(t)>2000 and min(np.diff(t))>0 and t[-1]>.999*span and
          abs(y[-1]-b)<.000001 and abs(y[0]-a)<.000001,'transient endpoint '+tag)
    area=(b-a)*(x-y)
    fs=float(np.dot((area[1:]+area[:-1])*.5,np.diff(t))*1e15)
    error=abs(fs-case['momentFs'])/case['momentFs']
    check(error<.001,'area '+str((case,fs,error)))
    # Also retain the distinct 50% crossing from the normalized experiment.
    def cross(q):
        u=(q-a)/(b-a)
        j=np.flatnonzero(u>=.5)[0]
        return float((t[j-1]+(.5-u[j-1])*(t[j]-t[j-1])/(u[j]-u[j-1]))*1e15)
    crossFs=cross(y)-cross(x)
    # Retain the unrounded circuit and all native samples on disk.
    bundle=out/(tag+'.dat.gz')
    bundle.write_bytes(gzip.compress((folder/(tag+'.dat')).read_bytes(),compresslevel=5,mtime=0))
    for file in [cir,folder/log]:shutil.copyfile(file,out/file.name)
    return dict(tag=tag,reference=case,firstMomentFs=fs,halfHeightFs=crossFs,rampFs=(stop-start)*1e15,
        samples=len(t),fractionalError=error,files={tag+ext:digest(out/(tag+ext)) for ext in ['.cir','.dat.gz','.log']})

def run(key):
    d=Design(key)
    root=d.root/'rc-check';root.mkdir(exist_ok=True)
    out=d.out/'rc-check';out.mkdir(exist_ok=True)
    meta=ASIC.parent/'Native/Evidence'/(key+'.rc.json')
    data=load(meta);record=load(d.out/'spef.json')
    check(data['result']=='PASS' and data['rc']==record['index'] and data['atlas']==record['atlas'],'wrong RC index')
    entries=data['tests'];views=[]
    for v in record['variants']:
        corner=v['rc']
        spef=d.out/'timing'/(corner+'.spef.gz')
        check(digest(spef)==v['sha'],'raw SPEF changed')
        records=[t for t in entries if t['rc']==corner]
        lookup=dict(networks(spef,{t['net'] for t in records}))
        for i,t in enumerate(records):
            tag=corner+'-'+str(i).zfill(2)
            row=simulate(root,out,tag,t,lookup[t['net']])
            views.append(row)
    worst=max(t['fractionalError'] for t in views)
    save(out/'audit.json',dict(result='PASS',script=digest(__file__),native=digest(meta),index=data['rc'],
        experiments=views,maxRelativeError=worst,bound=.001))
    print('PASS',key,len(views),'ngspice charge integrals, worst fractional error',round(worst,9),flush=True)
if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('designs',nargs='*')
    for k in ap.parse_args().designs or IDS:run(k)

"""Break a long antenna island with a two-via jumper, then recheck all views.
Coordinates are in DEF database units (nm). This is a design-specific late ECO.
Do not use a stale wire length or a net that was not reported by the checker.
"""
from foundation import *
from datetime import datetime
import argparse,mmap,re

# Name, layer, axis, fixed coordinate, span and the gap to lift to the next metal.
SPANS={'mx5':[
    ('net15365',1,'X',574430,738990,796490,755550,756930),
    ('net34829',1,'X',282370,1079850,1124930,1099630,1101010),
    ('net41680',1,'X',1519970,1877030,1895890,1883930,1885310)],
    'mx1':[('net15631',1,'X',981070,277150,298310,282670,284050)]}
def fragment(data,name):
    i=data.find(b'\n    - '+name.encode()+b' (')
    if i<0:raise ValueError('net not found: '+name)
    i+=1;j=data.find(b';',i)+1
    if j<=i:raise ValueError('missing end of net')
    return i,j,data[i:j].decode()

def splice(a,level,axis,t,start,end,left,right):
    if not (start+500<left and left+460<=right and right<end-500):
        raise ValueError('gap must be internal')
    def coord(p):return f'{p} {t}' if axis=='X' else f'{t} {p}'
    def route(m,p,q):
        x=f'{q} *' if axis=='X' else f'* {q}'
        return f'met{m} ( {coord(p)} ) ( {x} )'
    def via(p):return f'met{level} ( {coord(p)} ) M{level}M{level+1}_PR'
    old=route(level,start,end)
    if a.count(old)!=1:raise ValueError('missing or ambiguous span '+old)
    new='\n      NEW '.join([route(level,start,left),route(level,right,end),
        route(level+1,left,right),via(left),via(right)])
    return a.replace(old,new)

def emit(d,run,stage):
    s=load(next(run.glob('*-odb-removeroutingobstructions/state_in.json')))
    src=next(run.glob('*-openroad-checkantennas-1/reports/antenna.rpt'))
    bad=set(re.findall('(?m)^Net: (\\S+)',src.read_text()))
    if bad!={a[0] for a in SPANS[d.key]}:raise ValueError('unexpected antenna list '+str(bad))
    records={}
    with open(s['def'],'rb') as f,mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ) as data:
        if b'UNITS DISTANCE MICRONS 1000 ;' not in data[:512]:raise ValueError('DEF scale')
        for name,*params in SPANS[d.key]:
            a=records.get(name) or fragment(data,name)[2]
            records[name]=splice(a,*params)
    body='\n'.join(records.values())
    (stage/'bridge.def').write_text(f'VERSION 5.8 ;\nDESIGN {d.name} ;\nUNITS DISTANCE MICRONS 1000 ;\nNETS {len(records)} ;\n{body}\nEND NETS\nEND DESIGN\n')
    return s,records,src

def verify(d,s,records,src,stage):
    out=stage/'fixed.def'
    # Full file verification including the placement, power grid, pin ordering,
    # every other route, and both unpowered and powered cell connectivity.
    def remainder(p):
        with open(p,'rb') as f,mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ) as data:
            offsets=sorted(fragment(data,n) for n in records)
            digest0=hashlib.sha256();prev=0
            for i,j,part in offsets:
                digest0.update(memoryview(data)[prev:i]);prev=j
                if p==out and part not in records.values():raise ValueError('wire changed on import\n'+part)
            digest0.update(memoryview(data)[prev:])
            return digest0.hexdigest()
    original=remainder(s['def'])
    if original!=remainder(out):raise ValueError('outside named net')
    for k in ('nl','pnl'):
        q=stage/f'fixed.{k}.v'
        if digest(q)!=digest(s[k]):raise ValueError('Verilog changed: '+k)
    log=(stage/'bridge.log').read_text()
    if 'ROUTE_BRIDGE_COMPLETE' not in log or '(VIOLATED)' in (stage/'bridge.rpt').read_text() or \
       not all('Found 0 '+x+' violations.' in log for x in ('net','pin')):
        raise ValueError('antenna recheck incomplete')
    before={k:digest(s[k]) for k in ['nl','pnl','def','odb']}
    # Keep every initial snapshot input on the same filesystem as its run.
    # Hard links are used by the signoff snapshot collector.
    for view in ('nl','pnl','sdc','vh','json_h'):
        if not s.get(view):continue
        f=Path(s[view])
        if f.stat().st_dev!=stage.stat().st_dev:
            dest=stage/('input-'+f.name)
            if view in ('nl','pnl'):dest=stage/f'fixed.{view}.v'
            else:shutil.copyfile(f,dest)
            if digest(dest)!=digest(f):raise ValueError('copy changed '+view)
            s[view]=str(dest)
    s.update(odb=str(stage/'fixed.odb'),**{'def':str(out)})
    after={k:digest(s[k]) for k in before}
    save(stage/'state.json',s)
    data={'top':d.name,'before':before,'after':after,'remainingDefSha':original,'sourceReport':digest(src),
          'spans':SPANS[d.key],'unmodifiedPoweredAndDigital':True,'unmodifiedOtherDEF':True,'antenna':0,
          'files':{p:digest(stage/p) for p in ['bridge.def','bridge.log','bridge.rpt']},
          'tools':{p:digest(Path(__file__).with_name(p)) for p in ['antenna_bridge.py','antenna_bridge.tcl']},
          'upstreamRouterViolations':s['metrics']['route__drc_errors'],
          'scope':'TritonRoute counts precede the jumper. Post-ECO checks are all-net OpenROAD antenna, new RCX+STA, Magic and KLayout DRC, GDS XOR, two Netgen LVS checks.'}
    save(stage/'bridge.json',data)
    for p in ['bridge.def','bridge.log','bridge.rpt','bridge.json']:d.stash(stage/p)
    d.stash(src,'antenna-before.rpt')
    print('PASS pin and route isolation, antenna',list(records),stage,flush=True)

def resume(d,stage,threads,until):
    from physical import prepare
    prepare(d,threads,{'KLAYOUT_DRC_THREADS':4,'KLAYOUT_XOR_THREADS':4})
    tag=datetime.now().strftime('P%Y%m%d_%H%M%S')
    args=['python3',Path(__file__).with_name('large_sta.py'),'--manual-pdk','--pdk-root',PDK_ROOT,'--pdk','sky130A',
        '--jobs',str(threads),'--run-tag',tag,'--condensed','--with-initial-state',stage/'state.json',
        '--from','Odb.RemoveRoutingObstructions']
    if until:args+=['--to',until]
    (d.root/'latest').write_text(tag+'\n')
    print('Carrying the corrected route into a fresh run',tag,flush=True)
    cmd(args+['config.json'],d.root,tag+'.log')

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('key',choices=SPANS)
    ap.add_argument('source',type=Path)
    ap.add_argument('--verify-only',action='store_true')
    ap.add_argument('--resume',action='store_true')
    ap.add_argument('--to')
    ap.add_argument('--jobs',type=int,default=3)
    args=ap.parse_args()
    d=Design(args.key);stage=d.root/('bridge-'+args.source.name);stage.mkdir(exist_ok=True)
    s,records,src=emit(d,args.source,stage)
    if not args.verify_only:
        cmd(['openroad','-no_init','-no_splash','-threads',str(args.jobs),'-exit',
             Path(__file__).with_name('antenna_bridge.tcl')],stage,'bridge.log',
             env=os.environ|{'CL_SOURCE':s['odb'],'CL_NETS':' '.join(records)})
    verify(d,s,records,src,stage)
    if args.resume:resume(d,stage,args.jobs,args.to)

"""Apply one EXL receiver change to a previously routed database.

Generate an OpenROAD Tcl script using the same WireEncoder as the sidewall
jumpers. Compare whole unpowered and powered netlists, unchanged DEF bytes,
two expected fragments, all nets' antenna checks, then start a fresh run.
"""
from foundation import *
from antenna_bridge import fragment
from entryhi_eco import audit,need
import re,mmap,argparse
from datetime import datetime
HERE=Path(__file__).parent
TAP="""
set name $::env(CL_HEAD)
set i [$block findInst $name]
set t [$i findITerm A]
set old $::env(CL_PRIOR)
set n [$block findNet n299097]
if {[[$i getMaster] getName] ne "sky130_fd_sc_hd__inv_1"} {error "inverter master mismatch"}
if {[[$t getMTerm] getIoType] ne "INPUT" || [[$t getNet] getName] ne $old} {error "unexpected source"}
if {$n eq "NULL" || [$n getSigType] ne "SIGNAL"} {error "invalid target"}
set drv [[$block findInst $::env(CL_DRV)] findITerm X]
if {[$drv getNet] ne $n} {error "bad mux output"}
$t disconnect
$t connect $n
if {[$t getNet] ne $n} {error "connect failed"}
puts "EPC_EXL $name A $old n299097"
"""
def change(d,before,after):
    base=Path(before).read_bytes()
    token=b'sky130_fd_sc_hd__inv_1 '+after['head'].encode()+b' (.A(n296448), .Y(n299167))'
    source=b'status[1]' if d.key=='corex' else b'n296448'
    token=token.replace(b'n296448',source)
    alt=token.replace(source,b'n299097')
    need(base.count(token)==1 and base.replace(token,alt)==(d.out/'mapped.v').read_bytes(),'mapped delta')
    need(load(d.out/'synthesis.json')['verilog']==digest(d.out/'mapped.v'),'mapped identity')

def fragments(path,expected,stage):
    with open(path,'rb') as f,mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ) as data:
        offsets=sorted(fragment(data,n) for n in expected)
        h=hashlib.sha256();prev=0
        for i,j,r in offsets:
            h.update(memoryview(data)[prev:i]);prev=j
            n=r.split()[1]
            if stage:
                (stage/('emitted-'+n+'.def')).write_text(r+'\n')
                x,y=r.splitlines()[0],expected[n].splitlines()[0]
                need(sorted(re.findall(r'\( [^()]+ \)',x))==sorted(re.findall(r'\( [^()]+ \)',y)),('DEF pins',n,x,y))
                need(r.splitlines()[1:]==expected[n].splitlines()[1:],('wire changed on import',n))
            else:need(r==expected[n],'source changed')
        h.update(memoryview(data)[prev:])
        return h.hexdigest()
def apply(d,before):
    stage=d.root/'irq'
    r=load(stage/'region.json');s=load(r['path']);p=load(stage/'route.json')
    need(p['region']==digest(stage/'region.json') and r['state']==digest(r['path']) and
         r['beforeDef']==digest(s['def']) and r['design']==d.name,'stale crop or state')
    need(p['patch']==digest(stage/'irq.def') and p['router']==digest(HERE/'irq_route.py') and
         r['reader']==digest(HERE/'irq_masks.py'),'stale route')
    change(d,before,p)
    template=HERE/'antenna_bridge.tcl'
    script=template.read_text().replace('set tech [ord::get_db_tech]',TAP+'\nset tech [ord::get_db_tech]') \
        .replace('bridge.def','irq.def').replace('bridge.rpt','irq.rpt').replace('ROUTE_BRIDGE_COMPLETE','IRQ_ROUTE_COMPLETE')
    (stage/'irq.tcl').write_text(script)
    cmd(['openroad','-no_init','-no_splash','-exit','irq.tcl'],stage,'irq.log',
        env=os.environ|{'CL_HEAD':p['head'],'CL_PRIOR':p['prior'],'CL_SOURCE':s['odb'],
             'CL_DRV':p['driver'],'CL_NETS':' '.join(p['records'])})
    log=(stage/'irq.log').read_text()
    need('IRQ_ROUTE_COMPLETE'in log and log.count('REPLACED ')==2,'ECO script')
    need('(VIOLATED)'not in (stage/'irq.rpt').read_text() and
         all('Found 0 '+x+' violations.'in log for x in ('net','pin')),'ECO antenna')
    ch=[dict(inst=p['head'],pin='A',prior=p['prior'],next=p['after'])]
    for k in ('nl','pnl'):audit(s[k],stage/f'fixed.{k}.v',ch)
    old=fragments(s['def'],{p['prior']:r['old'],p['after']:r['new']},None)
    need(old==fragments(stage/'fixed.def',p['records'],stage),'additional DEF changes')
    signature=lambda:{k:digest(s[k])for k in ('def','nl','pnl','odb')}
    first=signature()
    for k,ext in (('def','def'),('nl','nl.v'),('pnl','pnl.v'),('odb','odb')):
        s[k]=str(stage/('fixed.'+ext))
    for t in ('sdc','vh','json_h'):
        if s.get(t):
            origin=Path(s[t]);dest=stage/('in-'+origin.name)
            shutil.copyfile(origin,dest);s[t]=str(dest)
    for k in ('sdf','spef','gds','klayout_gds','mag_gds','spice','lib'):
        if k in s:s[k]=None
    save(stage/'state.json',s)
    files=['irq.def','irq.log','irq.tcl','irq.rpt','region.json','route.json','emitted-'+p['prior']+'.def','emitted-'+p['after']+'.def']
    for f in files:d.stash(stage/f,'irq-'+f)
    out=dict(key=d.key,before=first,after=signature(),pins=ch,otherDEF=old,remainingAntenna=0,
             upstreamDRC=s['metrics']['route__drc_errors'],oldMapped=digest(before),mapped=digest(d.out/'mapped.v'),
             files={f:digest(stage/f)for f in files},tools={f:digest(HERE/f)for f in
             ('irq_masks.py','irq_route.py','irq_eco.py','antenna_bridge.tcl','entryhi_eco.py')},
             sourceGds=r['gds'],result='PASS',
             limits='TritonRoute DRC and pre-route reports predate this ECO. Independent KLayout and Magic DRC, stream XOR, LVS, STA and SAT are required on the new data.')
    save(stage/'irq-eco.json',out);d.stash(stage/'irq-eco.json')
    print('PASS',d.key,'only one input and two DEF signals changed, antennas clean',flush=True)
def run(d,jobs,until):
    from physical import prepare
    stage=d.root/'irq';q=load(stage/'irq-eco.json')
    need(q['after']['odb']==digest(stage/'fixed.odb') and q['mapped']==digest(d.out/'mapped.v'),'stale ECO')
    prepare(d,jobs,{'KLAYOUT_DRC_THREADS':4,'KLAYOUT_XOR_THREADS':4})
    tag=datetime.now().strftime('P%Y%m%d_%H%M%S')
    app=['python3',HERE/'large_sta.py'] if d.key in SOC_IDS else ['librelane']
    args=app+['--manual-pdk','--pdk-root',PDK_ROOT,'--pdk','sky130A','--jobs',str(jobs),
        '--run-tag',tag,'--condensed','--with-initial-state',stage/'state.json','--from','Odb.RemoveRoutingObstructions']
    if until:args+=['--to',until]
    (d.root/'latest').write_text(tag+'\n')
    print('Running fresh post-route checks',d.key,tag,flush=True)
    cmd(args+['config.json'],d.root,tag+'.log')

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('key',choices=('corex','mx1'))
    ap.add_argument('--old-mapped',type=Path)
    ap.add_argument('--run',action='store_true')
    ap.add_argument('--jobs',type=int,default=4)
    ap.add_argument('--to')
    a=ap.parse_args();d=Design(a.key)
    if a.old_mapped:apply(d,a.old_mapped)
    if a.run:run(d,a.jobs,a.to)

"""Digital self-checks in Icarus using either RTL or the PDK's functional Verilog."""
import argparse
from foundation import *

def simulate(d,view):
    tag='sim_'+view
    if view=='rtl':sources=[SRC/'primitives.v',d.rtl]
    else:
        sources=[HD/'verilog/primitives.v',HD/'verilog/sky130_fd_sc_hd.v',d.out/(view+'.v')]
    if d.key in ['cpu','pipe','cache']:
        suffix='' if view=='rtl' else '-ports'
        top='check_logisim'
        sources.extend([SRC/'chiplab_memory.sv',d.src/('trace'+suffix+'.sv')])
        v=d.src/('logisim'+suffix+'.hex')
        shutil.copyfile(v,d.root/v.name)
        stats=load(d.src/'trace.json')
        count=stats['known' if view=='rtl' else 'knownPorts']
        expected=f'cycles={stats["frames"]} known_bits={count} mismatches=0'
    else:
        top='check_'+d.key
        sources.append(ASIC/'benches'/('bank.sv' if d.key=='bank' else 'units.sv'))
        expected='PASS '+d.key+':'
    evidence=sources+([v,d.src/'trace.json',ASIC.parent/'Native/Checks'/(d.key+'.trace.gz')] if d.key in ['cpu','pipe','cache'] else [])
    print('Icarus',d.name,view,flush=True)
    sec=cmd(['iverilog','-g2012','-DFUNCTIONAL','-DUNIT_DELAY=','-s',top,'-o',tag+'.vvp',*sources],d.root,tag+'.compile.log')
    sec+=cmd(['vvp',tag+'.vvp'],d.root,tag+'.log')
    log=(d.root/(tag+'.log')).read_text()
    if expected not in log:
        raise ValueError(log)
    print(log.splitlines()[0],'%.1fs'%sec,flush=True)
    d.stash(d.root/(tag+'.log'))
    save(d.out/(tag+'.json'),dict(result='PASS',test=log.splitlines()[0],seconds=round(sec,2),
        design=d.name,view=view,inputs={p.name:digest(p) for p in evidence},log=digest(d.root/(tag+'.log'))))

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('--view',choices=['rtl','mapped','routed'],default='rtl')
    ap.add_argument('designs',nargs='*')
    args=ap.parse_args()
    for key in args.designs or CLASSROOM:simulate(Design(key),args.view)

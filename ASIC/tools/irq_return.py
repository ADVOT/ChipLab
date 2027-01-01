"""Exercise the CP0 EXL-clear case on unaltered serial-loadable hardware."""
from foundation import *
import argparse

def test(k,view,old=False):
    d=Design(k)
    raw=ASIC/'benches'/'irq_return.sv'
    pins=['clk','rst','im_load','im_serial','bus_wait','bus_busy','hw_irq','timer_irq','irq_after',
        'wb_pc','wb_ir','wb_valid','wb_we','wb_rd','wb_data','bus_hold','exception','interrupt','mem_write']
    if k in SYSTEM_IDS:pins+=['use_cache','rd_data']
    top=f'{d.name} dut('+','.join(f'.{n}({n})' for n in pins)+');'
    r=d.root/('irq_return_'+view+('_old' if old else ''))
    r.mkdir(exist_ok=True)
    bench=r/'exercise.sv';bench.write_text(raw.read_text().replace('// PLACEHOLDER',top))
    libraries=[SRC/'primitives.v'] if view=='rtl' else [HD/'verilog/primitives.v',HD/'verilog/sky130_fd_sc_hd.v']
    net=d.rtl if view=='rtl' else d.out/(view+'.v')
    cmd(['iverilog','-g2012','-DFUNCTIONAL','-DUNIT_DELAY=','-s','return_test','-o','test.vvp',*libraries,net,bench],r,'build.log')
    with open(r/'actual.log','w') as f:
        rc=subprocess.run(['vvp','test.vvp'],cwd=r,stdout=f,stderr=subprocess.STDOUT).returncode
    log=(r/'actual.log').read_text()
    fail=old and k in ('corex','mx1')
    if fail:
        if rc==0 or 'IRQ_RETURN_EPC expected 00003010, got 00000000' not in log:raise ValueError(log[-450:])
    elif rc or 'PASS IRQ_RETURN scenarios=4 commits=28' not in log:raise ValueError(log[-450:])
    u=d.out/'irq-return'
    u.mkdir(exist_ok=True)
    tag=view+('-r4' if old else '')
    files={f:digest(d.stash(r/f,'irq-return/'+tag+'-'+f)) for f in ('actual.log','exercise.sv','build.log')}
    doc=dict(key=k,view=view,net=digest(net),bench=digest(raw),script=digest(__file__),files=files,
             libraries={str(s):digest(s)for s in libraries},result='COUNTEREXAMPLE' if fail else 'PASS')
    save(u/(tag+'.json'),doc)
    print(k,tag,doc['result'],flush=True)
if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('keys',nargs='+',choices=SYSTEM_IDS+SOC_IDS)
    ap.add_argument('--legacy',action='store_true')
    ap.add_argument('--views',nargs='+',choices=['rtl','mapped','routed'],default=['rtl'])
    a=ap.parse_args()
    for k in a.keys:
        for v in a.views:test(k,v,a.legacy)

"""Replay independent clocked input schedules on RTL and both physical views.

Use the same unmodified DUTs and port/retirement monitors as the 44-program
suite. Only the stimulus reader gains two columns. Keep the instrumented
fixture next to each result so that its stimulus timing is inspectable.
"""
from foundation import *
from monolithic import probes
import argparse, re

def prepare(key,p):
    template=ASIC/'benches'/('monolithic.sv' if key in SOC_IDS else 'extended/soc.sv')
    s=template.read_text()
    def sub(a,b):
        nonlocal s
        if s.count(a)!=1:raise ValueError('incompatible test fixture: '+a)
        s=s.replace(a,b)
    sub('x[0:32]','x[0:34]')
    sub('i<33;i=i+1','i<35;i=i+1')
    sub('#2; rst=1; im_load=1;', '#2; rst=1; im_load=1; bus_busy=0; hw_irq=0;')
    sub('if(d==PIPELINED)begin','''if(d==PIPELINED)begin
                        if(x[33]>1 || x[34]>63) $fatal(1,"external drive width");
                        bus_busy=x[33][0]; hw_irq=x[34][5:0];''')
    (p/'inputs.sv').write_text(s)
    return template

def pin_trial(key,view):
    d=Design(key);pipe=key in ('pipex','mx5')
    full=key in SOC_IDS
    vpath=lambda x:x.rtl if view=='rtl' else x.out/(view+'.v')
    bench=ASIC/'benches/inputs'
    programs=load(bench/'programs.json')
    p=d.root/('pins_'+view)
    p.mkdir(exist_ok=True)
    for fn in ('soc.hex','commits.hex'):shutil.copyfile(bench/fn,p/fn)
    template=prepare(key,p)
    model=[SRC/'primitives.v'] if view=='rtl' else [HD/'verilog/primitives.v',HD/'verilog/sky130_fd_sc_hd.v']
    src=model+[vpath(d)]
    files=['inputs.sv','test.log','retired.log']
    if full:
        probes(d,view,p/'probe.vh')
        files+=['probe.vh']
        top='verify_chip'
    else:
        src+=[vpath(Design('cache')),SRC/'chiplab_memory.sv',SRC/'chiplab_protected.sv']
        top='check_soc'
    print('Icarus external pin suite',key,view,flush=True)
    t=cmd(['iverilog','-g2012','-DFUNCTIONAL','-DUNIT_DELAY=','-s',top,
           f'-P{top}.PIPELINED={int(pipe)}',f'-P{top}.TESTS={len(programs)}','-o','pins.vvp',*src,'inputs.sv'],p,'build.log')
    t+=cmd(['vvp','pins.vvp'],p,'test.log')
    log=(p/'test.log').read_text().splitlines()[0]
    if not log.startswith('PASS '):raise ValueError(log)
    counts={k:int(v) for k,v in re.findall(r'([a-zA-Z]+)=(\d+)',log)}
    expected=dict(programs=len(programs),cycles=sum(x['cycles'][pipe] for x in programs),
        commits=sum(x['retired'] for x in programs),accesses=sum(x['accesses'] for x in programs),
        RAM=1024*len(programs))
    if full:expected['traps']=sum(len(x['exceptions']) for x in programs)
    if expected!=counts:raise ValueError((expected,counts))
    a=(bench/'commits.hex').read_text().lower().split()
    b=(p/'retired.log').read_text().lower().split()
    if len(a)!=36*counts['commits'] or a!=b:raise ValueError('commit mismatch')
    inputs=[*src,template,bench/'soc.hex',bench/'programs.json',bench/'commits.hex']
    if full:inputs.append(d.src/'probes.json')
    summary=dict(result='PASS',view=view,design=d.name,counts=counts,seconds=t,
        inputs={str(path.relative_to(ASIC) if path.is_relative_to(ASIC) else path):digest(path) for path in inputs},
        outputs={fn:digest(p/fn) for fn in files})
    for fn in files:d.stash(p/fn,'pins_'+view+'_'+fn)
    save(d.out/('pins_'+view+'.json'),summary)
    print(log,round(t,1),'s',flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('keys',nargs='+',choices=SOC_IDS+SYSTEM_IDS)
    ap.add_argument('--views',nargs='+',default=['rtl','mapped','routed'],choices=['rtl','mapped','routed'])
    args=ap.parse_args()
    for view in args.views:
        for k in args.keys:pin_trial(k,view)

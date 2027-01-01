"""Test the complete flat die, including every RAM word, on the actual storage outputs."""
from foundation import *
import argparse, re

def probes(d,view,path):
    p=load(d.src/'probes.json')
    pins={}
    if view!='rtl':
        text=(d.out/(view+'.v')).read_text()
        for m in re.finditer(r'sky130_fd_sc_hd__\w+\s+U(\d+)\s*\(([^;]*)\)\s*;',text):
            name=int(m[1]);pout=re.findall(r'\.(Q|X|Y)\s*\(',m[2])
            if len(pout)!=1:raise ValueError((m[1],pout))
            pins[name]=pout[0]
    def bundle(bits):
        return '{'+','.join('dut.U%06d.%s'%(k,'Y' if view=='rtl' else pins[k]) for k in reversed(bits))+'}'
    with path.open('w') as w:
        w.write(f'{d.name} dut (.*);\n')
        for name,bus in p['signals'].items():
            if name=='addr':bus=bus[2:]
            w.write(f'wire [{len(bus)-1}:0] mon_{name} = {bundle(bus)};\n')
        w.write("wire [31:0] actual_gpr [0:31];\nassign actual_gpr[0]=0;\n")
        w.write('wire [31:0] actual_ram [0:1023];\n')
        if len(p['regs'])!=31 or len(p['words'])!=1024:raise ValueError('probe geometry')
        if len({k for r in p['words'] for k in r})!=32768:raise ValueError('RAM aliases')
        for suffix,rows,base in [('gpr',p['regs'],1),('ram',p['words'],0)]:
            for i,row in enumerate(rows,base):
                if len(row)!=32:raise ValueError('probe width')
                w.write('assign actual_%s[%d]=%s;\n'%(suffix,i,bundle(row)))

def test(d,view):
    bench=ASIC/'benches'/'extended'
    programs=load(bench/'programs.json')
    pipe=SOC_IDS.index(d.key)
    out=d.out
    p=d.root/('exercise_'+view)
    p.mkdir(exist_ok=True,parents=True)
    for name in ('soc.hex','commits.hex'):shutil.copyfile(bench/name,p/name)
    probes(d,view,p/'probe.vh')
    top=ASIC/'benches'/'monolithic.sv'
    v=d.rtl if view=='rtl' else d.out/(view+'.v')
    src=[SRC/'primitives.v'] if view=='rtl' else [HD/'verilog/primitives.v',HD/'verilog/sky130_fd_sc_hd.v']
    src+=[v,top]
    print('Icarus full die',d.key,view,flush=True)
    elapsed=cmd(['iverilog','-g2012','-DFUNCTIONAL','-DUNIT_DELAY=','-s','verify_chip',
        f'-Pverify_chip.PIPELINED={pipe}',f'-Pverify_chip.TESTS={len(programs)}','-o','die.vvp',*src],p,'build.log')
    elapsed+=cmd(['vvp','die.vvp'],p,'test.log')
    first=(p/'test.log').read_text().splitlines()[0]
    if not first.startswith('PASS Monolithic'):raise ValueError(first)
    ref=ASIC/'runs'/'protected'/'rtl'/('pipex-retired.log' if pipe else 'corex-retired.log')
    if digest(ref)!=digest(p/'retired.log'):raise ValueError('commit history differs from separately verified cores')
    info=dict(view=view,result='PASS',design=d.name,programs=len(programs),test=first,reference=digest(ref),
        words=1024*len(programs),commits=sum(r['retired'] for r in programs),events=sum(len(r['exceptions']) for r in programs),
        cycles=sum(r['cycles'][pipe] for r in programs),log=digest(p/'test.log'),elapsed=elapsed,
        inputs={str(path.relative_to(ASIC) if path.is_relative_to(ASIC) else path):digest(path)
            for path in src+[d.src/'probes.json',bench/'commits.hex',bench/'programs.json',bench/'soc.hex']},
        probe=digest(p/'probe.vh'))
    for fn in ['test.log','retired.log','probe.vh']:d.stash(p/fn,'chip_'+view+'_'+fn)
    save(out/('chip_'+view+'.json'),info)
    print(first,round(elapsed,2),'s',flush=True)
if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('design',choices=SOC_IDS)
    ap.add_argument('views',nargs='+',choices=['rtl','mapped','routed'])
    args=ap.parse_args()
    for view in args.views:test(Design(args.design),view)

"""Second HDL engine. Compare 1M leaf patterns or a full, serially loaded
SoC against an independent ISA interpreter, the physical teaching netlist,
and the corresponding Logisim 2.7.1 extension-sheet observations.
"""
from foundation import *
from monolithic import probes
import argparse,gzip,re
from itertools import zip_longest

WORK=Path(os.getenv('CL_VERILATED','/work/chiplab-verilated'))
STRESS=ASIC/'benches/stress'
EVIDENCE=ASIC.parent/'Native/Evidence'
BENCH=ASIC/'benches'

def hash_files(inputs):
    return {str(path.relative_to(ASIC.parent)):digest(path) for path in inputs}

def check(ok,reason):
    if not ok:raise ValueError(reason)

def version():
    return subprocess.check_output(['verilator','--version'],text=True).strip()

def source(d,w):
    source=d.rtl.read_text()
    m=re.search(r'module '+d.name+r'\((.*?)\n\);',source,re.S)
    # Port remains 'interrupt' in the physical design. Expose it as irq_taken
    # at the C++ boundary, avoiding Verilator's SYMRSVDWORD mangling.
    check(m[1].count('output wire interrupt,')==1,'interrupt output')
    header=m[1].replace('output wire interrupt,','output wire irq_taken,')
    probes(d,'rtl',w/'physical.vh')
    declarations=[];body=[]
    for line in (w/'physical.vh').read_text().splitlines():
        if line.startswith('wire '):
            var,_,value=line.partition(' = ')
            declarations.append('    output '+var.rstrip(';'))
            if value:body.append("assign "+var.split()[-1]+' = '+value)
        else:body.append(line.replace(' dut (.*);',' dut (.interrupt(irq_taken), .*);'))
    key=SYSTEM_IDS[SOC_IDS.index(d.key)]
    boundary=load(BENCH/'extended'/(key+'.boundary.json'))
    nodes=boundary['external']+boundary['checks']
    available={int(n) for n in re.findall(r'\bn([0-9]+)\b',source)}
    kept=[n for n in nodes if n in available]
    skipped=[n for n in nodes if n not in available]
    check(len(skipped)==64 and len(kept)==len(set(kept)),'private DM boundary')
    for field in ('external','checks'):
        check(len(set(skipped)&set(boundary[field]))==32,'private DM term count')
    groups=(len(kept)+31)//32
    declarations.append(f'    output wire [31:0] mon_sheet [0:{groups-1}]')
    items=['dut.n'+str(n) for n in kept]+["1'b0"]*(groups*32-len(kept))
    for i in range(groups):
        body.append(f'assign mon_sheet[{i}]={{'+','.join(reversed(items[32*i:32*(i+1)]))+'};')
    (w/'taps.h').write_text(f'#pragma once\n#define TAP_CHUNKS {groups}\n')
    (w/'vchip.sv').write_text('module vchip('+header+',\n'+',\n'.join(declarations)+'\n);\n'+'\n'.join(body)+'\nendmodule\n')
    save(w/'observation.json',dict(layer=key,nodes=kept,omitted=skipped,groups=groups))
    return key

def check_observations(w,d):
    tap=load(w/'observation.json')
    key=tap['layer'];nbyte=tap['groups']*4
    cut=load(BENCH/'extended'/(key+'.boundary.json'))
    nodes=cut['external']+cut['checks']
    removed=set(tap['omitted'])
    check(tap['nodes']==[n for n in nodes if n not in removed],'signal order')
    mask=tuple(j for j,n in enumerate(nodes) if n in removed)
    q=STRESS/(key+'.edges.gz')
    n=0
    with gzip.open(q,'rt') as oracle,(w/'extension.bin').open('rb') as values:
        for line in oracle:
            test,cycle,boundary,gates=line.split()
            packed=boundary+gates
            check(len(packed)==len(nodes),'signal count')
            keep=[];start=0
            for k in mask:
                keep.append(packed[start:k]);start=k+1
            keep.append(packed[start:])
            expected=int(''.join(keep)[::-1],2)
            read=values.read(nbyte);check(len(read)==nbyte,'truncated extension capture')
            got=int.from_bytes(read,'little')
            if got!=expected:
                bit=((expected^got)&-(expected^got)).bit_length()-1
                raise ValueError((d.key,test,cycle,'extension node',tap['nodes'][bit]))
            n+=1
        check(not values.read(1),'trailing extension signals')
    return n,len(tap['nodes'])*n

def prepare(d,w):
    w.mkdir(parents=True,exist_ok=True)
    nt=source(d,w)
    inputs=[SRC/'primitives.v',d.rtl,BENCH/'vchip.cpp',d.src/'probes.json',
        BENCH/'extended'/(nt+'.boundary.json'),Path(__file__).with_name('monolithic.py')]
    stamp=dict(tool=version(),inputs=hash_files(inputs),wrapper=digest(w/'vchip.sv'),mapper=digest(w/'observation.json'))
    save(w/'prepared.json',stamp)
    return stamp

def run(d,stage,jobs):
    w=WORK/d.key
    if stage=='emit':print('Generated',d.key,prepare(d,w)['wrapper'],flush=True);return
    stamp=prepare(d,w)
    if stage in ('all','build','cpp'):
        print('Verilating',d.key,flush=True)
        args=['verilator','--cc','--exe','--prefix','Vchip','--top-module','vchip','--verilate-jobs','1',
          '--output-groups','0','--output-split','12500','--output-split-cfuncs','2500',
          '-CFLAGS','-std=c++20 -I'+str(w),SRC/'primitives.v',d.rtl,w/'vchip.sv',BENCH/'vchip.cpp']
        elapsed=cmd(args,w,'verilate.log')
        save(w/'cpp.json',dict(**stamp,seconds=elapsed,args=list(map(str,args))))
        print('Generated native C++',elapsed,'s',flush=True)
        if stage=='cpp':return
    if stage in ('all','build','compile'):
        cpp=load(w/'cpp.json')
        check(all(cpp[k]==v for k,v in stamp.items()),'source changed since Verilation')
        elapsed=cmd(['make','-C','obj_dir','-f','Vchip.mk','-j',str(jobs),'OPT_FAST=-O1','OPT_SLOW=-O0'],w,'make.log')
        save(w/'compiled.json',dict(**stamp,compile=elapsed,verilate=cpp['seconds'],exe=digest(w/'obj_dir/Vchip')))
        print('Compiled',d.key,elapsed,'s',flush=True)
        if stage in ('compile','build'):return
    mode=SOC_IDS.index(d.key);soc=SYSTEM_IDS[mode]
    manifest=load(w/'compiled.json')
    check(all(manifest[k]==v for k,v in stamp.items()) and digest(w/'obj_dir/Vchip')==manifest['exe'],'stale simulator')
    sys=load(EVIDENCE/'stress.json')
    suite=load(STRESS/'suite.json')
    for attr,name in [('stimulus','stress.hex'),('timeline','cycles.hex'),('suite','suite.json')]:
        check(sys[attr]==digest(STRESS/name),'desktop vectors '+name)
    check(sys['sheets'][mode]==digest(STRESS/(soc+'.edges.gz')),'extension observations')
    print('Simulating 2048 serial loads per program',d.key,flush=True)
    for name in ['stress.hex','cycles.hex']:shutil.copyfile(STRESS/name,w/name)
    elapsed=cmd(['obj_dir/Vchip',str(mode)],w,'simulation.log')
    msg=(w/'simulation.log').read_text().splitlines()[-1]
    check(msg.startswith('PASS Verilator '),msg)
    check(digest(w/'actual.log')==digest(STRESS/'retire.log'),'retirement stream')
    stats={k:int(v) for k,v in re.findall(r'(\w+)=(\d+)',msg)}
    expected=dict(mode=mode,programs=suite['programs'],clocks=sys['totals'][mode],commits=suite['commits'],traps=suite['traps'],
        loads=suite['opcodes']['lw'],stores=suite['opcodes']['sw'],hits=suite['hits'],held=sys['holds'][mode],
        words=suite['words'],shift=2048*suite['programs'])
    check(stats==expected,(stats,expected))
    timing=(w/'latency.hex').read_text().splitlines()
    for row,t,sample in zip(timing,sys['traces'],suite['fixtures'],strict=True):
        k,c,h,n,e,b=[int(x,16) for x in row.split()]
        check((k,c,n,e,b)==(sample['index'],t[mode],sample['commits'],sample['traps'],sample['accesses']),'alignment')
    count,bits=check_observations(w,d)
    check(count==stats['clocks'],'incomplete .circ data')
    observations=load(w/'observation.json')
    report=dict(result='PASS',design=d.name,elapsed=elapsed,stats=stats,compile=manifest,observedBits=bits,
        signals=len(observations['nodes']),privateExcluded=observations['omitted'],stream=digest(w/'extension.bin'),
        witness=hash_files([EVIDENCE/'stress.json',STRESS/'stress.hex',STRESS/'cycles.hex',STRESS/'suite.json',
            STRESS/'retire.log',STRESS/(soc+'.edges.gz'),Path(__file__)]))
    payload=w/'extension.bin.gz'
    with (w/'extension.bin').open('rb') as raw, payload.open('wb') as file:
        with gzip.GzipFile(fileobj=file,filename='',mode='wb',mtime=0,compresslevel=8) as packed:
            shutil.copyfileobj(raw,packed)
    files=['extension.bin.gz','vchip.sv','taps.h','simulation.log','actual.log','latency.hex','observation.json','verilate.log']
    for path in files:d.stash(w/path,'verilated-'+path)
    report['files']={name:digest(w/name) for name in files}
    save(d.out/'verilator.json',report)
    print(msg,'aligned signals',bits,flush=True)

def leaves():
    w=WORK/'vleaf';w.mkdir(parents=True,exist_ok=True)
    names=[SRC/'primitives.v',Design('basics').rtl,Design('adder').rtl,BENCH/'vleaf.sv',BENCH/'vleaf.cpp']
    cmd(['verilator','--cc','--exe','--build','-j','1','--prefix','Vleaf','--top-module','vleaf','-CFLAGS','-std=c++20',*names],w,'build.log')
    elapsed=cmd(['obj_dir/Vleaf'],w,'run.log')
    msg=(w/'run.log').read_text().strip()
    check(msg=='PASS Verilator leaves samples=1048576',msg)
    save(ASIC/'runs/verilator-leaves.json',dict(result='PASS',version=version(),elapsed=elapsed,patterns=1048576,
        inputs=hash_files(names+[Path(__file__)]),exe=digest(w/'obj_dir/Vleaf'),output=msg))
    print(msg,flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('designs',choices=SOC_IDS+['leaves'],nargs='+')
    ap.add_argument('--stage',default='all',choices=['all','build','cpp','emit','compile','run'])
    ap.add_argument('--jobs',type=int,default=3)
    args=ap.parse_args()
    for key in args.designs:
        if key=='leaves':leaves()
        else:run(Design(key),args.stage,args.jobs)

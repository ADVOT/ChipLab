"""Cross-check Logisim's observed primitive and boundary values in the uncut CPU RTL.
Only the normal testbench drives the RTL. The replay file is never an RTL input.
"""
from foundation import *
import argparse,gzip
BENCH=ASIC/'benches'/'extended'
def check(key):
    d=Design(key);pipe=SYSTEM_IDS.index(key)
    prefix=BENCH/key
    boundary=load(prefix.with_suffix('.boundary.json'))
    sheet=load(prefix.with_suffix('.sheet.json'))
    ref=load(d.out/'logisim-extension.json')
    vectors=prefix.with_suffix('.edges.gz')
    if not(ref['status']=='PASS' and ref['unknown']==ref['errors']==0 and ref['sheet']==sheet['sha256']
        and ref['edges']==sheet['vectors']==digest(vectors) and sheet['rtl']==digest(d.rtl)
        and ref['terminals']==sheet['terminals']==digest(prefix.with_suffix('.terminals.tsv'))
        and sheet['boundary']==digest(prefix.with_suffix('.boundary.json'))
        and ref['sheet']==digest(ASIC.parent/'Native/Models'/sheet['sheet'])
        and sheet['fabric']==digest(d.src/'fabric.json')):raise ValueError('inconsistent or stale sheet input')
    count=ref['frames'];programs=load(BENCH/'programs.json')
    if len(programs)!=ref['tests'] or sum(s['cycles'][pipe] for s in programs)!=count:raise ValueError('cycle count')
    p=d.root/'sheet'
    p.mkdir(exist_ok=True)
    for n in ['soc.hex','commits.hex']:shutil.copyfile(BENCH/n,p/n)
    template=BENCH/'soc.sv';text=template.read_text()
    assert text.count('match(0,pc);')==1
    path='board.'+('multistage.' if pipe else 'single.')+'core.'
    nodes=boundary['external']+boundary['checks']
    probes=','.join(path+'n'+str(n) for n in nodes)
    # A single output record per settled sample (same left-to-right bit order).
    text=text.replace('    initial begin','    integer watch;\n    initial begin\n        watch=$fopen("terminals.bin","w");\n        if(!watch)$fatal(1,"trace");')
    text=text.replace('match(0,pc);','$fwrite(watch,"%0d %0d %b\\n",k,n+1,{'+probes+'});\n                        match(0,pc);')
    text=text.replace('$fclose(t);','$fclose(t); $fclose(watch);')
    sv=p/'inspect.sv';sv.write_text(text)
    src=[SRC/'primitives.v',d.rtl,Design('cache').rtl,SRC/'chiplab_memory.sv',SRC/'chiplab_protected.sv']
    print('Comparing',key,len(nodes),'primitive/boundary nodes per sample in the connected design',flush=True)
    cmd(['iverilog','-g2012','-s','check_soc',f'-Pcheck_soc.PIPELINED={pipe}',
        f'-Pcheck_soc.TESTS={len(programs)}','-o','inspect.vvp',*src,sv],p,'build.log')
    cmd(['vvp','inspect.vvp'],p,'run.log')
    if not (p/'run.log').read_text().startswith('PASS Linked'):raise ValueError('reference program failed')
    seen=0
    with (p/'terminals.bin').open() as rtl,gzip.open(vectors,'rt') as oracle:
        for line in oracle:
            case,tick,bits,checks=line.split()
            k,n,value=rtl.readline().split()
            match=bits+checks
            if len(match)!=len(nodes) or len(value)!=len(nodes) or k!=case or n!=tick:raise ValueError('misaligned trace')
            if match!=value:
                i=next(i for i,(a,b) in enumerate(zip(match,value)) if a!=b)
                raise ValueError(f'{key} test {k} cycle {n}: N{nodes[i]} expected {match[i]}, RTL {value[i]}')
            seen+=1
        if rtl.read().strip() or seen!=count:raise ValueError('extra or missing RTL samples')
    with (p/'terminals.bin').open('rb') as original,(d.out/'sheet-rtl.gz').open('wb') as stream,gzip.GzipFile(filename='',mode='wb',fileobj=stream,mtime=0) as gz:
        shutil.copyfileobj(original,gz)
    d.stash(sv,'sheet-probes.sv')
    result={'result':'PASS','frames':seen,'bits':len(nodes)*seen,'gates':len(boundary['checks']),
        'boundary':len(boundary['external']),'logisim':digest(d.out/'logisim-extension.json'),
        'programs':len(programs),'sheet':digest(prefix.with_suffix('.sheet.json')),
        'rtlObservation':digest(d.out/'sheet-rtl.gz'),'bench':digest(sv),
        'sources':{str(path.relative_to(ASIC)):digest(path) for path in src+[template,BENCH/'programs.json',BENCH/'soc.hex',BENCH/'commits.hex']}}
    save(d.out/'sheet-rtl.json',result)
    print('PASS',key,'RTL matches every extension input & primitive observation.',result['bits'],'bits',flush=True)
if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('keys',nargs='*')
    for k in ap.parse_args().keys or SYSTEM_IDS:check(k)

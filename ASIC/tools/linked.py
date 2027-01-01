"""Run CPU + LRU + banked external memory; compare in-order commits despite different cycle counts."""
from foundation import *
import argparse,concurrent.futures

def bank_probes(bench):
    # Read from the actual macro output pins, with the board clock stopped
    # after each program. Do not rely on VVP's hierarchical flop names.
    text=(bench/'soc.sv').read_text()
    l=text.index('            for(j=0;j<1024;j=j+1)begin')
    h=text.index('        end\n        $fclose(t);',l)
    text=text[:l]+"""            if(clk!==0)$fatal(1,"clock at debug port");
            force board.ram.wen=4'b0000;
            for(j=0;j<1024;j=j+1)begin
                if((j&3)==0)begin
                    probe=j[9:2];
                    force board.ram.row=probe;
                    #1;
                end
                rc=$fscanf(f,"%h",expected);
                case(j&3)
                    0:actual=board.ram.bank1;
                    1:actual=board.ram.bank2;
                    2:actual=board.ram.bank3;
                    3:actual=board.ram.bank4;
                endcase
                if(rc!=1 || actual!==expected)$fatal(1,"RAM read mismatch P%0d word %0d got %h expected %h",k,j,actual,expected);
            end
            release board.ram.row;
            release board.ram.wen;
"""+text[h:]
    dest=bench/'soc-banks.sv'
    text=text.replace('    integer f,g,','    reg [7:0] probe;\n    integer f,g,')
    if not dest.is_file() or dest.read_text()!=text:dest.write_text(text)
    return dest

def run(view,banks=False,workers=2,extended=False):
    bench=ASIC/'benches'
    if extended:bench=bench/'extended'
    suite=('protected' if extended else 'system')+('-banks' if banks else '')
    scratch=('protected' if extended else 'soc')+('-banks' if banks else '')
    programs=load(bench/'programs.json')
    tb=bank_probes(bench) if banks else bench/'soc.sv'
    out=ASIC/'runs'/suite/view
    out.mkdir(parents=True,exist_ok=True)
    def test(pipe):
        d=Design((SYSTEM_IDS if extended else ['cpu','pipe'])[pipe])
        cache=Design('cache')
        p=BASE/scratch/view/d.key
        p.mkdir(parents=True,exist_ok=True)
        for name in ('soc.hex','commits.hex'):
            shutil.copyfile(bench/name,p/name)
        if view=='rtl':src=[SRC/'primitives.v',d.rtl,cache.rtl]
        else:src=[HD/'verilog/primitives.v',HD/'verilog/sky130_fd_sc_hd.v',d.out/(view+'.v'),cache.out/(view+'.v')]
        if banks:
            ram=Design('bank')
            src+=[ram.rtl if view=='rtl' else ram.out/(view+'.v'),SRC/'chiplab_memory_banks.sv']
        else:src+=[SRC/'chiplab_memory.sv']
        src+=[SRC/('chiplab_protected.sv' if extended else 'chiplab_soc.sv'),tb]
        elapsed=cmd(['iverilog','-g2012','-DFUNCTIONAL','-DUNIT_DELAY=','-s','check_soc',
          f'-Pcheck_soc.PIPELINED={pipe}',f'-Pcheck_soc.TESTS={len(programs)}','-o','soc.vvp',*src],p,'build.log')
        elapsed+=cmd(['vvp','soc.vvp'],p,'test.log')
        first=(p/'test.log').read_text().splitlines()[0]
        if not first.startswith('PASS Linked'):raise ValueError(first)
        print(view,first,round(elapsed,1),'s',flush=True)
        for name in ['test.log','retired.log']:shutil.copyfile(p/name,out/(d.key+'-'+name))
        return {'cycles':sum(pr['cycles'][pipe] for pr in programs),'commits':digest(p/'retired.log'),
            'inputs':{str(path.relative_to(ASIC) if path.is_relative_to(ASIC) else path):digest(path) for path in src},
            'test':first,'log':digest(p/'test.log'),'seconds':round(elapsed,2)}
    with concurrent.futures.ThreadPoolExecutor(workers) as pool:
        s,p=pool.map(test,[0,1])
    if s['commits']!=p['commits']:raise ValueError('commit sequences differ')
    summary=dict(result='PASS',extended=extended,view=view,structuralRam=banks,programs=len(programs),single=s,pipe=p,
        retirements=sum(pr['retired'] for pr in programs),wordsPerCPU=1024*len(programs),
        programData=digest(bench/'programs.json'),isa=digest(bench/'commits.hex'),vectors=digest(bench/'soc.hex'))
    save(out/'summary.json',summary)
    print('PASS matched 32-register architectural commit transcripts:',view,summary['retirements'])
if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('view',choices=['rtl','mapped','routed'])
    parser.add_argument('--banks',action='store_true')
    parser.add_argument('--jobs',type=int,choices=[1,2],default=2)
    parser.add_argument('--extended',action='store_true')
    args=parser.parse_args()
    run(args.view,args.banks,args.jobs,args.extended)

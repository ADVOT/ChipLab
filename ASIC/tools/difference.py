"""Independent three-state reproduction of the desktop force experiment.

No Q or state restore is used. The HDL implementation loads a fixed program
over the serial interface. Every routed digital net is then observed before,
during and after a forced level, without clocking in the changed data.
"""
from foundation import *
import re,argparse
PROGRAM=(
    0x3c097fff,   # lui   $t1, 0x7fff
    0x3529ffff,   # ori   $t1, $t1, 0xffff
    0x240a0001,   # addiu $t2, $zero, 1
    0x012a4021,   # addu  $t0, $t1, $t2
    0xac080000,   # sw    $t0, 0($zero)
    0x8c100000,   # lw    $s0, 0($zero)
)
def bench(d,params,names):
    pin=params['stimulus']
    k=d.key;processor='im_load' in pin;seq='clk' in pin
    width=2048 if k in SOC_IDS+SYSTEM_IDS else 1024
    source=params['source'];lo=params['from']
    if not all(re.fullmatch(r'[A-Za-z_]\w*(?:\[[0-9]+\])?',p) for p in [source,*names]):raise ValueError('unescaped terminal')
    if lo not in (0,1) or source not in names:raise ValueError('source')
    lines=['`timescale 1ns/1ps','`default_nettype none','module difference;','integer f,i;']
    for p,v in pin.items():
        if not re.fullmatch(r'\w+',p) or not re.fullmatch(r'[01]+',v):raise ValueError('stimulus')
        w='' if len(v)==1 else f'[{len(v)-1}:0] '
        lines.append(f"reg {w}{p}={len(v)}'b{v};")
    lines.append(d.name+' dut ('+', '.join(f'.{p}({p})' for p in pin)+');')
    if processor:
        data=''.join('%08x'%i for i in reversed(PROGRAM))
        lines.append(f"reg [{width-1}:0] image={width}'h{data};")
    lines.append('task snapshot; begin')
    for i in range(0,len(names),256):
        refs=', '.join('dut.'+n for n in names[i:i+256])
        lines.append('    $fwrite(f,"%b",{'+refs+'});')
    lines.extend(['    $fdisplay(f,"");','end endtask','initial begin','    f=$fopen("signals.txt","w");'])
    if seq:
        lines.append('    #1; rst=1; #2;')
        if processor:
            lines.extend([f'    im_load=1; for(i={width-1};i>=0;i=i-1) begin',
                          '        im_serial=image[i]; #1; clk=1; #1; clk=0; #1;',
                          '    end','    im_serial=0; im_load=0; #2;'])
        lines.append('    rst=0; #2;')
        if processor:
            lines.append(f'    repeat({params["clock"]-1}) begin #3; clk=1; #3; clk=0; end')
    lines.extend(['    #5; snapshot;',
                  f"    if(dut.{source} !== 1'b{lo}) $fatal(1,\"unexpected initial level\");",
                  f"    force dut.{source}=1'b{1-lo}; #5; snapshot;",
                  f'    release dut.{source}; #5; snapshot;',
                  '    $fclose(f); $finish;','end','endmodule',''])
    return '\n'.join(lines)

def verify(d):
    out=d.out/'difference'
    ref=out/'reference.tsv';case=out/'case.json'
    fixture=load(case);g=load(d.out/'geometry.json')
    if fixture['key']!=d.key or fixture['gds']!=g['gds'] or fixture['atlas']!=g['atlasSha']:raise ValueError('fixture')
    names,original,changed=zip(*(z.split() for z in ref.read_text().splitlines()))
    if len(set(names))!=len(names) or len(names)+2!=g['nets']:raise ValueError('net coverage')
    expect=[''.join(v) for v in (original,changed,original)]
    if any(set(v)-set('01') for v in expect) or sum(a!=b for a,b in zip(original,changed))!=fixture['changed']:raise ValueError('vector')
    work=d.root/'force';work.mkdir(exist_ok=True,parents=True)
    sv=out/'force.sv'
    sv.write_text(bench(d,fixture,names))
    src=[HD/'verilog/primitives.v',HD/'verilog/sky130_fd_sc_hd.v',d.out/'routed.v',sv]
    print('Probing',d.name,len(names),'nets',fixture['source'],flush=True)
    elapsed=cmd(['iverilog','-g2012','-DFUNCTIONAL','-DUNIT_DELAY=','-s','difference','-o','force.vvp',*src],work,'build.log')
    elapsed+=cmd(['vvp','force.vvp'],work,'test.log')
    pts=(work/'signals.txt').read_text().splitlines()
    if len(pts)!=3:raise ValueError('incomplete trace')
    for stage,(row,gold) in enumerate(zip(pts,expect)):
        if len(row)!=len(gold):raise ValueError(('width',len(row),len(gold)))
        errors=[(n,a,b) for n,a,b in zip(names,row,gold) if a!=b]
        if errors:raise ValueError(('initial force released'.split()[stage],len(errors),errors[:6]))
    d.stash(work/'signals.txt','difference/signals.txt')
    save(out/'verified.json',dict(result='PASS',elapsed=round(elapsed,2),vector=fixture,wires=len(names),comparisons=3*len(names),
         sources={str(p.relative_to(ASIC) if p.is_relative_to(ASIC) else p):digest(p) for p in [*src,case,ref,Path(__file__),out/'signals.txt']}))
    print('PASS',d.key,fixture['changed'],'changed,',len(names)*3,'routed values compared,',round(elapsed,2),'s',flush=True)

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('keys',nargs='+',choices=IDS[1:])
    for key in parser.parse_args().keys:verify(Design(key))

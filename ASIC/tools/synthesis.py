"""Map ChipLab's structural Verilog with Yosys, preserving gate/bit identities.

Only remove logic with no top-level or state fan-out. Retain every state bit.
Generate separate tie cells at loads and give techmap's nested enable muxes
stable, legal Verilog names. Read the resulting netlist back against Liberty.
"""
from foundation import *
import argparse
import re
from collections import Counter

def write_flat(top, d):
    raw=top['cells']
    names={}
    primary={}
    declarations=[]
    outputs={}
    for base,port in top['ports'].items():
        bits=port['bits']
        decl=base if len(bits)==1 else f'[{len(bits)-1}:0] {base}'
        declarations.append('    '+port['direction']+' wire '+decl)
        for j,bit in enumerate(bits):
            pin=base if len(bits)==1 else f'{base}[{j}]'
            if port['direction']=='input':
                if bit in names:raise ValueError('aliased inputs')
                names[bit]=pin
                primary[bit]=pin
            else:
                outputs[pin]=bit
                if isinstance(bit,int):names.setdefault(bit,pin)
    for name,net in top['netnames'].items():
        if net['hide_name'] or len(net['bits'])!=1 or not re.fullmatch(r'[a-zA-Z_]\w*',name):continue
        bit=net['bits'][0]
        if isinstance(bit,int):
            names.setdefault(bit,name)
    cells={}
    drivers={}
    seeds=set(outputs.values())
    # The selected PDK cell set has exactly one functional output.
    for instance,c in raw.items():
        short=c['type'].removeprefix(CELL)
        if not c['type'].startswith(CELL):raise ValueError('unmapped '+str(c['type']))
        pins={k:v[0] for k,v in c['connections'].items() if v}
        if any(len(v)>1 for v in c['connections'].values()):
            raise ValueError('multi-bit std cell')
        out,=[p for p in pins if p in ('X','Y','Q')]
        q=pins[out]
        if q in drivers or q in primary:raise ValueError('multiple drivers')
        if out=='Q':seeds.add(q)
        if instance.startswith('$'):
            m=re.search(r'([IU]\d+)\.enable$',instance)
            if not m:raise ValueError(instance)
            instance='E'+m[1]
            names[q]='di_'+m[1]
        if instance in cells:raise ValueError('duplicate cell')
        drivers[q]=instance
        names.setdefault(q,'z'+str(q))
        cells[instance]=(short,pins,out)
    todo=list(seeds)
    used=set()
    while todo:
        bit=todo.pop()
        if bit in primary or bit in ('0','1'):continue
        i=drivers[bit]
        if i in used:continue
        used.add(i)
        _,pins,y=cells[i]
        todo.extend(v for p,v in pins.items() if p!=y)
    nets=set()
    rows={}
    def gate(cell,ins,pins):
        if ins in rows:raise ValueError(ins)
        rows[ins]=(cell,pins)
    def tie(bit,name,dst=None):
        if bit not in ('0','1'):raise ValueError(bit)
        pin='HI' if bit=='1' else 'LO'
        q=dst or 'const_'+name
        if not dst:nets.add(q)
        gate('conb_1','T'+name,{pin:q})
        return q
    def conn(n,ref):
        if isinstance(n,str):return tie(n,ref)
        q=names[n]
        if n not in primary and q not in outputs:nets.add(q)
        return q
    for i in sorted(used):
        short,pins,_=cells[i]
        gate(short,i,{p:conn(b,i+'_'+p) for p,b in pins.items()})
    for j,(pin,b) in enumerate(outputs.items()):
        if isinstance(b,str):
            tie(b,'P'+str(j),pin)
        elif b in primary or names[b]!=pin:
            gate('buf_1','P'+str(j),{'A':names[b],'X':pin})
    path=d.root/'mapped.v'
    with path.open('w') as w:
        w.write('// ChipLab, SKY130 HD. Yosys techmap with stable names and point-of-use tie cells.\n')
        w.write('module '+d.name+'(\n'+',\n'.join(declarations)+'\n);\n')
        for n in sorted(nets):
            w.write('  wire '+n+';\n')
        for name,(cell,pins) in sorted(rows.items()):
            w.write('  '+CELL+cell+' '+name+' ('+', '.join('.'+p+'('+b+')' for p,b in pins.items())+');\n')
        w.write('endmodule\n')
    return {'cells':len(rows),'storage':sum('Q' in v[1] for v in rows.values()),
        'masters':dict(sorted(Counter(c for c,p in rows.values()).items())),
        'pruned':sorted(set(cells)-used),'functional':len(used),'verilog':digest(path)}

def synth(d):
    print('Yosys mapping',d.name,flush=True)
    seconds=d.run_yosys(f'''read_verilog -lib {SRC/'primitives.v'}
read_verilog {d.rtl}
hierarchy -check -top {d.name}
proc
techmap -map {SRC/'sky130_map.v'}
stat
write_json mapping.json
''','synthesis')
    report=write_flat(load(d.root/'mapping.json')['modules'][d.name],d)
    report.update(rtl=digest(d.rtl),primitives=digest(SRC/'primitives.v'),techmap=digest(SRC/'sky130_map.v'),
       design=d.name,yosys=subprocess.check_output(['yosys','-V'],text=True).strip())
    if TT.is_file():
        seconds+=d.run_yosys(f'''read_liberty -lib -ignore_miss_func {TT}
read_verilog mapped.v
hierarchy -check -top {d.name}
check -assert
stat -liberty {TT}
''','library_check')
        report['liberty']=digest(TT)
        d.stash(d.root/'library_check.log')
    else:
        print('PDK checks pending',flush=True)
    report['elapsed']=seconds
    save(d.root/'synthesis.json',report)
    for name in ('mapped.v','synthesis.json','synthesis.ys','synthesis.log'):
        d.stash(d.root/name)
    print(d.name,report['cells'],'HD cells,',report['storage'],'state bits,',len(report['pruned']),'dead cells omitted',flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('designs',nargs='*')
    args=ap.parse_args()
    for key in args.designs or IDS:synth(Design(key))

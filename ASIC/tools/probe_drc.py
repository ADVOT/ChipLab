"""Independent DRC and extracted-device comparison of the passive extension.
No active circuitry or substituted IO model is introduced here.
"""
from foundation import *
import re,xml.etree.ElementTree as ET,argparse

TECH=PDK/'libs.tech'
RC=TECH/'magic/sky130A.magicrc'
RULE=TECH/'klayout/drc/sky130A_mr.drc'
SET=TECH/'netgen/sky130A_setup.tcl'
SPICES=sorted((HD/'spice').glob('*.spice'))

def run(d,threads,which):
    out=d.out/'probe'
    work=d.root/'probe';work.mkdir(parents=True,exist_ok=True)
    plan=load(out/'design.json');top=plan['top']
    gds=out/(top+'.gds')
    if digest(gds)!=plan['probe']:raise ValueError('changed input')
    def archive(names):
        return {n:digest(d.stash(work/n,'probe/'+n)) for n in names}
    def evidence(check,elapsed,files,libs,count):
        record=dict(core=plan['gds'],probe=plan['probe'],top=top,tool=check,elapsed=elapsed,
            violations=count,result='PASS' if count==0 else 'REVIEW',files=archive(files),
            libraries={str(l):digest(l) for l in libs},script=digest(__file__))
        save(out/(check+'.json'),record)
        print(record['result'],check,d.key,'issues',count,'time',elapsed,flush=True)
    if 'klayout' in which:
        report='drc.lyrdb'
        args=['klayout','-b','-zz','-r',RULE]
        for name,v in dict(input=gds,topcell=top,report=work/report,feol=1,beol=1,floating_metal=0,offgrid=1,seal=1,thr=threads,threads=threads).items():
            args+=['-rd',f'{name}={v}']
        t=cmd(args,work,'klayout.log')
        xml=ET.parse(work/report).getroot()
        if xml.tag!='report-database' or xml.find('items') is None or len(xml.findall('.//category'))<25:raise ValueError('invalid KLayout report')
        rows=xml.findall('items/item')
        for node in rows[:4]:print(node.findtext('category'),node.findtext('values/value')[:155])
        evidence('klayout',t,[report,'klayout.log'],[RULE],len(rows))
    magic=['magic','-dnull','-noconsole','-rcfile',RC]
    header=f"""crashbackups disable
locking disable
drc off
gds readonly true
gds maskhints true
"""
    if 'magic' in which:
        code=header+f"""gds read {gds}
load {top}
select top cell
drc euclidean on
drc style drc(full)
drc check
drc catchup
set count 0
set f [open drc.rpt w]
puts $f [cellname list self]
foreach {{reason items}} [drc listall why] {{
    puts $f $reason
    foreach coord $items {{
        puts $f $coord
        incr count
    }}
}}
puts $f "COUNT $count"
close $f
feedback save drc.feedback
puts "DRC_DONE {top} $count"
quit -noprompt
"""
        (work/'drc.tcl').write_text(code)
        t=cmd([*magic,'drc.tcl'],work,'magic.log')
        log=(work/'magic.log').read_text()
        rows=(work/'drc.rpt').read_text().splitlines()
        count=int(rows[-1].split()[-1])
        if top!=rows[0] or f'DRC_DONE {top} {count}' not in log or 'CIF file read' in log and 'error' in log.lower():raise ValueError('Magic DRC protocol')
        print(str(rows[:5])[:340],flush=True)
        evidence('magic',t,['drc.tcl','magic.log','drc.rpt','drc.feedback'],[RC],count)
    if 'lvs' in which:
        annotated='\n'.join(f'readspice {f}' for f in SPICES)
        (work/'ext').mkdir(exist_ok=True)
        # Flatten just the passive pad and the core-level wrapper, keeping the
        # extracted standard cells and their individual MOS. No black boxes.
        code=header+f"""gds flatglob sky130_ef_io__bare_pad
gds flatglob {d.name}
gds read {gds}
{annotated}
load {top} -dereference
cd {work}/ext
extract do local
extract no capacitance
extract no coupling
extract no resistance
extract no adjust
extract unique all
extract
ext2spice lvs
ext2spice -o {work}/extracted.spice {top}.ext
feedback save {work}/lvs.feedback
puts "EXT_DONE {top}"
quit -noprompt
"""
        (work/'extract.tcl').write_text(code)
        t=cmd([*magic,'extract.tcl'],work,'extract.log')
        if 'EXT_DONE '+top not in (work/'extract.log').read_text():raise ValueError('Magic extraction protocol')
        text=(work/'extracted.spice').read_text()
        if not re.search(r'(?mi)^\.subckt\s+'+top+r'\b',text) or 'sky130_fd_pr__nfet' not in text:raise ValueError('extraction incomplete')
        pnl=d.out/(d.name+'.pnl.v')
        values='\n'.join(f'readnet spice {f} $gold' for f in SPICES)
        netlist=f"""set chip [readnet spice {work}/extracted.spice]
set gold [readnet verilog /dev/null]
{values}
readnet verilog {pnl} $gold
lvs "$chip {top}" "$gold {d.name}" {SET} {work}/probe.rpt -json
"""
        (work/'compare.tcl').write_text(netlist)
        t+=cmd(['netgen','-noconsole','-batch','source',work/'compare.tcl'],work,'netgen.log')
        rep=(work/'probe.rpt').read_text()
        tail='\n'.join(rep.splitlines()[-7:])
        print(tail,flush=True)
        bad='Final result: Circuits match' not in tail or 'treated as black boxes' in rep or 'failed pin matching' in rep.lower()
        evidence('lvs',round(t,3),['extracted.spice','compare.tcl','extract.tcl','probe.rpt','netgen.log','extract.log','lvs.feedback'],[SET,RC,pnl,*SPICES],int(bad))
if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('keys',nargs='+',choices=IDS)
    ap.add_argument('--jobs',type=int,default=3)
    ap.add_argument('--check',nargs='+',default=['klayout','magic','lvs'],choices=['klayout','magic','lvs'])
    args=ap.parse_args()
    for k in args.keys:run(Design(k),args.jobs,args.check)

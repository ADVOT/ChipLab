"""Choose the high-load AND2 drivers from the failed max-C SS corner.
The old route is measurement input, not the output of this ECO.
Place larger gates on actual row sites, never shift a tap or fixed cell.
"""
from foundation import *
import re
from collections import defaultdict
def locations(path):
    start=False
    with path.open() as stream:
        for line in stream:
            if line.startswith('COMPONENTS '):
                count=int(line.split()[1]);start=True;continue
            if not start:continue
            if line.startswith('END COMPONENTS'):break
            if not line.strip():continue
            m=re.match(r'\s*- (\S+) (\S+) .*?\+ (PLACED|FIXED|COVER) \( (\d+) (\d+) \) (\w+) ;\s*$',line)
            if not m:raise ValueError(line[:140])
            name,cell,status,x,y,orient=m.groups()
            count-=1
            yield name,(cell,status,int(x),int(y),orient)
    if not start or count:raise ValueError('placement count')

def plan(d,parent,state,before,measurement=None):
    # Across the EntryHi ECO, only the S pins in a mux bank changed.
    # Infer candidate sizes using the corresponding stable, named U drivers
    # in the prior layout. Never use its parasitics for signoff.
    if measurement is not None:
        if load(measurement/'resolved.json')['DESIGN_NAME']!=d.name:
            raise ValueError('wrong reference die')
        parent=measurement
    ref=load(next(parent.glob('*-openroad-stamidpnr-3/state_out.json')))
    original_nl=Path(ref['nl']).read_text()
    corner=next(parent.glob('*-openroad-stapostpnr/max_ss_100C_1v60/checks.rpt'))
    spef=next(parent.glob('*-openroad-rcx/max/*.max.spef'))
    reports=corner.read_text()
    offending=re.findall(r'(?m)^(\w+)/X\s+0[.]750000\s+(\S+)\s+-\S+\s+\(VIOLATED\)',reports)
    if not offending:raise ValueError('no original slew violations')
    inv={net:(name,int(drive)) for drive,name,net in re.findall(
        r'sky130_fd_sc_hd__and2_([01])\s+(\w+)\s*\([^;]*?\.X\((\w+)\)',original_nl)}
    table={};loads={}
    with spef.open() as stream:
        for line in stream:
            if line.startswith('*D_NET '):
                _,idx,val=line.split()
                if idx in table:
                    net=table[idx];name,strength=inv[net]
                    loads[name]=(net,strength,float(val)*1000)
            elif line.startswith('*') and line[1].isdigit():
                parts=line.split()
                if len(parts)==2 and parts[1] in inv:table[parts[0]]=parts[1]
    if len(loads)!=len(inv):raise ValueError('incomplete RC extraction')
    # Capacitive guard is inferred from this layout, not a relaxed SDC.
    promote={c for c,(_,size,load) in loads.items() if size==1 and load>=44}
    promote.update(name for name,v in offending if loads[name][1]==1)
    if measurement is not None:
        new={name:(net,int(drive)) for drive,name,net in re.findall(
            r'sky130_fd_sc_hd__and2_([01])\s+(\w+)\s*\([^;]*?\.X\((\w+)\)',before)}
        for name in promote:
            if name not in new or new[name][1]!=1:raise ValueError('missing hot reference driver '+name)
        loads={name:(net,size,loads[name][2] if name in loads else None) for name,(net,size) in new.items()}
    original=dict(locations(Path(state['def'])))
    lef=(HD/'lef/sky130_fd_sc_hd.lef').read_text()
    widths={name:round(float(value)*1000) for name,value in re.findall(r'(?ms)^MACRO (\S+).*?^\s*SIZE (\S+) BY ',lef)}
    desired={}
    for name,(net,size,ff) in loads.items():
        if size==0 or name in promote:desired[name]=CELL+'and2_'+str(size+1)
    rows=defaultdict(list)
    for name,(lib,status,x,y,rot) in original.items():rows[y].append((x,name))
    delta={}
    for y,places in rows.items():
        order=sorted(places)
        if not any(name in promote for x,name in order):
            for x,name in order:
                if name in desired:delta[name]=[original[name][0],desired[name],x,y,x]
            continue
        # Dynamic programming over the three legal row sites for each
        # instance. Fixed taps split the row; no cell may cross a neighbour.
        prior={-1:0};back=[]
        for x,name in order:
            m,status,_,_,rot=original[name];new=desired.get(name,m)
            choices=(0,460,-460) if status=='PLACED' and 'tap' not in m else (0,)
            current={};prev={}
            for shift in choices:
                left=x+shift;edge=left+widths[new]
                feasible=[(cost,stop) for stop,cost in prior.items() if stop<=left]
                if not feasible:continue
                score,stop=min(feasible)
                current[edge]=score+((20 if 'dfrtp' in m else 1) if shift else 0)
                prev[edge]=(stop,left)
            if not current:raise ValueError('one-site search exhausted at '+name)
            prior=current;back.append(prev)
        end=min(prior,key=prior.get)
        for (x,name),links in zip(reversed(order),reversed(back),strict=True):
            end,left=links[end]
            m=original[name][0];new=desired.get(name,m)
            if x!=left or m!=new:delta[name]=[m,new,x,y,left]
    lines='\n'.join('apply_move '+name+' '+' '.join(map(str,ops)) for name,ops in sorted(delta.items()))
    route=d.root/'repair_sites.tcl'
    route.write_text(lines+'\n')
    src=Path(__file__).with_name('drive_hot.tcl')
    cmd(['openroad','-no_init','-no_splash','-exit',src],d.root,'strengthen.log',env=os.environ|{'CL_DB':state['odb']})
    log=(d.root/'strengthen.log').read_text()
    if 'REPAIR_DONE' not in log or re.findall(r'(?m)^REPAIR_OK (\w+) ',log)!=sorted(delta):
        raise ValueError('incomplete replacement')
    expected=re.sub(r'sky130_fd_sc_hd__and2_[01](\s+)(\w+)(?=\s*\()',lambda m:
        desired[m[2]]+m[1]+m[2] if m[2] in desired else m[0],before)
    after=(d.root/'resized.nl.v').read_text()
    if after!=expected:raise ValueError('netlist changes other than planned AND2 masters')
    for name,m in original.items():
        if name in delta:
            _,lib,_,_,x=delta[name];original[name]=(lib,m[1],x,m[3],m[4])
    if dict(locations(d.root/'resized.def'))!=original:raise ValueError('unplanned placement movement')
    d.stash(route);d.stash(corner,'pre-resize-max-ss.rpt')
    proof=dict(source=digest(Path(__file__)),commands=digest(route),extraction=digest(spef),priorReport=digest(corner),
        measurement=str(parent),priorVerilogSha=digest(ref['nl']),reports=dict(offending),widened={n:loads[n] for n in sorted(promote)},sameSite=sum(a==0 for _,a,_ in loads.values()),
        moves={n:p for n,p in delta.items() if p[2]!=p[4]},thresholdFf=44)
    print('ECO',len(promote),'widened',proof['sameSite'],'same-size',len(proof['moves']),'shifted by one site',flush=True)
    return src,sorted(desired),proof

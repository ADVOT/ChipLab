"""Connectivity-only ECO at the placed, clocked checkpoint.

Prove the structural RTL delta survives Yosys as exactly 24 mux S pins.
Cut only subtrees with exclusively those sinks. Reattach to the nearest
branch of the correct bit in the IR distribution tree, including the
pipelined MEM/WB distinction. Check the full Verilog diff on re-export.
The independent SAT pass subsequently checks the complete routed design.
"""
from foundation import *
from collections import defaultdict,Counter
from functools import cache
import re,argparse

def need(value,label):
    if not value:raise ValueError(label)

def delta(old,new):
    a=b=None;targets=set()
    for x,y in zip(old.read_text().splitlines(),new.read_text().splitlines(),strict=True):
        if x==y:continue
        pat=r'  sky130_fd_sc_hd__mux2_1 (U[0-9]+) \(.+\.S\(([\w\[\]]+)\), .+\);'
        u,v=re.fullmatch(pat,x),re.fullmatch(pat,y)
        need(u and v and u[1]==v[1] and u[2]!=v[2] and x.replace('.S('+u[2]+')','.S('+v[2]+')')==y,x)
        a=a or u[2];b=b or v[2]
        need((a,b)==(u[2],v[2]),'multiple selectors')
        targets.add((u[1],'S'))
    need(len(targets)==24,'one selector per VPN bit')
    s=new.read_text()
    def driver(net):
        match=re.findall(r'(?m)^  sky130_fd_sc_hd__\w+ (\w+) \([^\n]*\.(X|Q|Y)\('+re.escape(net)+r'\)(?=,|\);)',s)
        need(len(match)==1,('drivers',net,match))
        return match[0]
    return targets,a,b,driver(a),driver(b)

def coords(defpath):
    from repair_sites import locations
    with Path(defpath).open() as f:
        for line in f:
            if line.startswith('UNITS DISTANCE MICRONS '):
                need(line.split()[3]=='1000','expected SKY130 nm/DEF')
                break
        else:raise ValueError('missing units')
    return {name:(x,y) for name,(_,_,x,y,_) in locations(Path(defpath))}

def plan(state,targets,old,new):
    pos=coords(state['def'])
    names={};feed=defaultdict(list);src={}
    pattern=r'sky130_fd_sc_hd__(\w+)\s+(\w+)\s*\(([^;]+)\);'
    for row in re.finditer(pattern,Path(state['nl']).read_text()):
        master,name,body=row.groups()
        pins=dict(re.findall(r'\.(\w+)\s*\(\s*(\S+?)\s*\)',body))
        names[name]=master,pins
        for pin,n in pins.items():
            if pin in ('Q','X','Y'):src[n]=name
            else:feed[n].append((name,pin))
    def output(drv):return names[drv[0]][1][drv[1]]
    def buffer(inst):return re.fullmatch(r'(?:clk)?buf_\d+',names[inst][0])!=None
    @cache
    def leaves(n):
        ls=set()
        for i,p in feed[n]:
            if buffer(i):
                need(p=='A','unexpected buffer pin')
                ls.update(leaves(names[i][1]['X']))
            else:ls.add((i,p))
        return frozenset(ls)
    previous=output(old);opcode=output(new)
    need(targets<=leaves(previous) and len(leaves(previous)-targets)==2,'old probe fanout')
    need(not leaves(opcode)&targets,'already connected')
    # The cell U003140 is a physical buffer, not necessarily the pad driver.
    # Walk downstream only, never through a Boolean function or a new register.
    nets=set()
    def downstream(net):
        need(net not in nets,'cycle in distribution tree')
        nets.add(net)
        for name,pin in feed[net]:
            if buffer(name):downstream(names[name][1]['X'])
    downstream(opcode)
    root=defaultdict(list)
    for name,pin in sorted(targets):
        a,p=name,pin;n=names[a][1][p]
        while n in src and leaves(n)<=targets and buffer(src[n]):
            a,p=src[n],'A';n=names[a][1][p]
        root[a,p,n].append(name)
    changes=[];used=Counter()
    for (inst,port,before),sinks in sorted(root.items(),key=lambda kv:(-len(kv[1]),kv[0])):
        def dist(net):
            return sum(abs(x-y) for x,y in zip(pos[inst],pos[src[net]]))
        def weight(net):
            degree=len(feed[net])+used[net]
            return (dist(net)+degree*4800+max(0,degree-3)*7400,net)
        available=[n for n in nets if len(feed[n])+used[n]<7 and n in src and src[n] in pos
                   and re.fullmatch(r'[A-Za-z_]\w*',n)]
        after=min(available,key=weight)
        changes.append(dict(inst=inst,pin=port,prior=before,next=after,driver=src[after],
            fanout=len(feed[after])+used[after]+1,lengthNm=dist(after),sinks=sinks))
        used[after]+=1
    need(sum(len(x['sinks']) for x in changes)==24,'lost sinks')
    return changes

def audit(before,after,changes):
    planned={row['inst']:row for row in changes}
    need(len(planned)==len(changes),'duplicated tap')
    # Ensure no unrelated changes (including placement-dependent buffer
    # substitutions or Verilog assignments) slipped into the exported netlist.
    pattern=r'(sky130_fd_sc_hd__\w+\s+)(\w+)(\s*\([^;]+\);)'
    found=set()
    def edit(m):
        prefix,name,body=m.groups()
        if name not in planned:return m[0]
        row=planned[name];pin=row['pin']
        token='.'+pin+'('+row['prior']+')'
        need(body.count(token)==1 and name not in found,'unexpected export '+name)
        found.add(name)
        return prefix+name+body.replace(token,'.'+pin+'('+row['next']+')')
    patched=re.sub(pattern,edit,Path(before).read_text())
    need(found==set(planned) and patched==Path(after).read_text(),'unexpected differences after physical rewiring')

def reconnect(d,parent,inspect=False):
    parent=Path(parent).resolve()
    state=load(parent/'serial.json');cert=load(parent/'serial-eco.json')
    need(digest(state['odb'])==cert['database'] and digest(state['nl'])==cert['logicAfter'],'stale source checkpoint')
    need(parent.name==d.key and d.key in SYSTEM_IDS+SOC_IDS,'design')
    need(digest(parent/'course.sdc')==digest(SRC/'course.sdc'),'constraint mismatch')
    need(digest(d.out/'mapped.v')==load(d.out/'synthesis.json')['verilog'],'new mapping')
    targets,a,b,old,new=delta(parent/'mapped.v',d.out/'mapped.v')
    need(b==dict(corex='ir[30]',pipex='n1434',mx1='wb_ir[30]',mx5='n1434')[d.key],'opcode identity')
    changes=plan(state,targets,old,new)
    print(d.key,'24 mux select pins',a,'->',b,'cuts',len(changes),'spans (um)',
        [c['lengthNm']/1000 for c in changes],flush=True)
    if inspect:return
    need(digest(d.root/'guard.sdc')==digest(parent/'guard.sdc'),'guard mismatch')
    tcl=d.root/'entryhi-nets.tcl'
    tcl.write_text(''.join('tap {inst} {pin} {prior} {next}\n'.format(**item) for item in changes))
    src=Path(__file__).with_name('entryhi_eco.tcl')
    cmd(['openroad','-no_init','-no_splash','-exit',src],d.root,'entryhi.log',env=os.environ|{'CL_DB':state['odb']})
    log=(d.root/'entryhi.log').read_text()
    need(log.count('REWIRED ')==len(changes) and 'ENTRYHI_COMPLETE' in log,'tap count')
    info=dict(source=str(parent),mappedBefore=digest(parent/'mapped.v'),mappedAfter=digest(d.out/'mapped.v'),
        selectorBefore=a,selectorAfter=b,oldDriver=old,newDriver=new,terminalChanges=changes,
        beforeDB=cert['database'],priorVerilog=cert['logicAfter'],serialProof=digest(parent/'serial-eco.json'),
        planner=digest(__file__),script=digest(src),patch=digest(tcl))
    for k,suffix in [('odb','odb'),('def','def'),('nl','nl.v'),('pnl','pnl.v')]:
        nextfile=d.root/('entryhi.'+suffix)
        if k in ('nl','pnl'):audit(state[k],nextfile,changes)
        state[k]=str(nextfile)
    for t in ('sdc','vh'):
        if state.get(t):
            origin=Path(state[t]);dst=d.root/('placed-'+origin.name)
            shutil.copyfile(origin,dst);state[t]=str(dst)
    state['json_h']=str(d.root/'header.json');state['sdf']=None
    save(d.root/'entryhi.json',state)
    save(d.root/'entryhi-eco.json',dict(**info,database=digest(state['odb']),verilog=digest(state['nl']),powered=digest(state['pnl'])))
    for file in ['entryhi-eco.json','entryhi.log','entryhi-nets.tcl']:d.stash(d.root/file)
    print('Checked all placement-stage Verilog names and powered connections',flush=True)
    return d.root/'entryhi.json'

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('parent',type=Path,nargs='+')
    for p in ap.parse_args().parent:reconnect(Design(p.name),p,True)

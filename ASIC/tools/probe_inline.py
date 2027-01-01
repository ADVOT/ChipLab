"""Resolve one passive wrapper connection by positional SPICE substitution.

Magic promotes the separate pin fragments that touch the parent. A 4 KiB
layout can produce a single core instance with > 1 million arguments.
Keep the complete extraction, inline that one call, read back the new
subcircuit and check every ordered pin independently. Netgen still compares
all the devices, including the original cell-level MOS, to powered Verilog.
"""
from probe_drc import *
from itertools import zip_longest
from collections import Counter

def require(ok,issue):
    if not ok:raise ValueError(issue)

def records(path):
    with Path(path).open() as f:
        parts=[]
        for line in f:
            if line.startswith('+'):
                require(parts,'continuation')
                parts.append(line[1:].strip());continue
            if parts:yield ' '.join(parts)
            parts=[line.rstrip()]
        if parts:yield ' '.join(parts)

def isolate(src,dest,name,top):
    chunks=iter(records(src));masters={};lead=[]
    for line in chunks:
        if line.startswith('.subckt '+name+' '):
            pins=line.split()[2:];break
        if line.startswith('.subckt '):
            _,cell,*ports=line.split()
            require(cell.startswith(CELL) and cell not in masters,'unexpected master '+cell)
            masters[cell]=len(ports)
        lead.append(line)
    else:raise ValueError('missing wrapper boundary')
    require(len(set(pins))==len(pins) and len({s.lower() for s in pins})==len(pins),'ambiguous boundary')
    # Get the single positional call without storing all internal instances.
    count=0
    for line in chunks:
        if line=='.ends':break
        if line.strip():
            require(line.startswith('X'),'non-cell record inside core')
            count+=1
    more=[v for v in chunks if v.strip()]
    require(len(more)==3 and more[0].startswith('.subckt '+top+' ') and more[2]=='.ends','more than one call')
    public=more[0].split()[2:]
    call=more[1].split()
    require(len(call)==len(pins)+2 and call[0].startswith('X') and call[-1]==name,'port arity or callee')
    supplied=call[1:-1]
    del call,more
    parent=set(supplied)
    require(set(public)<=parent and len(parent)==len({v.lower() for v in parent}),'parent node collision')
    binding=dict(zip(pins,supplied,strict=True))
    reserved='cl_local__'
    require(all(not v.lower().startswith(reserved) for v in parent),'scope collision')
    text='\n'.join(lead)+'\n'
    del lead
    def cells():
        lines=iter(records(src))
        for row in lines:
            if row.startswith('.subckt '+name+' '):break
        for row in lines:
            if row=='.ends':break
            if row.strip():
                t=row.split()
                require(len(t)==masters[t[-1]]+2,'master arity: '+t[0])
                yield t
    def write(f,parts):
        line=parts[0]
        for item in parts[1:]:
            if len(line)+len(item)>116:
                f.write(line+'\n');line='+'
            line+=' '+item
        f.write(line+'\n')
    with dest.open('w') as out:
        out.write(text)
        write(out,['.subckt',top,*public])
        for row in cells():
            write(out,[row[0],*(binding[n] if n in binding else reserved+n for n in row[1:-1]),row[-1]])
        out.write('.ends\n')
    # Independent rank lookup on read-back. Distinct callee nodes bound to
    # one actual argument must join; new local nodes must never escape.
    del binding
    rank={n:i for i,n in enumerate(pins)}
    del pins
    local={};names=set();coverage=Counter();endpoints=0
    def converted():
        lines=iter(records(dest))
        before=[]
        for row in lines:
            if row.startswith('.subckt '+top+' '):
                require(row.split()[2:]==public,'external pin permutation')
                break
            before.append(row)
        require('\n'.join(before)+'\n'==text,'device definitions changed')
        for row in lines:
            if row=='.ends':break
            yield row.split()
        else:raise ValueError('truncated output')
        require(not any(lines),'trailing records')
    for x,y in zip_longest(cells(),converted()):
        require(x and y and len(x)==len(y) and x[0]==y[0] and x[-1]==y[-1],'instance mismatch')
        require(x[0].lower() not in names,'duplicate instance')
        names.add(x[0].lower());coverage[x[-1]]+=1
        for n,v in zip(x[1:-1],y[1:-1],strict=True):
            endpoints+=1
            if n in rank:require(v==supplied[rank[n]],'pin mismatch '+n)
            else:require(v not in parent and local.setdefault(n,v)==v,'cross-scope collision')
    require(len(set(v.lower() for v in local.values()))==len(local) and len(names)==count,'merged internal signals')
    return dict(result='PASS',raw=digest(src),ready=digest(dest),masterCount=len(masters),instances=count,terminals=endpoints,
                external=len(public),local=len(local),arguments=len(supplied),nets=len(parent),coverage=coverage)

def hierarchical_binding(d,audit,work,top):
    # Some Magic extraction styles promote every routed core net, others
    # preserve just the real ports plus all other nets as private nodes.
    # Private nodes include disconnected outputs (separately counted in the
    # core's coordinate-level transistor audit) in either case.
    refpath=d.out/'origin/verified.json'
    ref=load(refpath)
    source=d.out/(d.name+'.spice')
    require(ref['status']=='PASS' and digest(source)==ref['spice'] and
            ref['gds']==load(d.out/'probe/design.json')['gds'],'unverified reference')
    require(audit['instances']==ref['calls'] and audit['terminals']==ref['pins'] and
            audit['nets']+audit['local']==ref['nets']+ref['unused'],'complete extraction net count')
    audit.update(groundTruth=digest(refpath),sourceSpice=ref['spice'],identicalPins=False)
    if audit['nets']==ref['nets']:return
    require(audit['nets']==audit['external']==audit['arguments'],'unexpected partial promotion')
    # Compare the entire unordered collection of named cell calls on disk.
    # Only the reserved prefix identifying a private net is allowed to change.
    def signature(path,cell,wrapper):
        rows=iter(records(path))
        for line in rows:
            if line.startswith('.subckt '+cell+' '):
                ports=set(line.split()[2:]);break
        else:raise ValueError('missing core '+cell)
        sig={}
        for r in rows:
            if r=='.ends':break
            if not r:continue
            name,*terms,master=r.split()
            require(name not in sig and name.startswith('X'),'unexpected instance')
            if wrapper:
                require(all(n in ports or n.startswith('cl_local__') for n in terms),'escaping local wire')
                terms=[n.removeprefix('cl_local__') for n in terms]
            sig[name]=hashlib.sha256((' '.join([master,*terms])).encode()).digest()
        require(len(sig)==ref['calls'],'call coverage')
        return ports,sig
    require(signature(source,d.name,False)==signature(work/'inline.spice',top,True),'changed instance connections')
    audit['identicalPins']=True

def run_inline(d,extract,reuse=False):
    out=d.out/'probe'
    work=d.root/'probe';work.mkdir(parents=True,exist_ok=True)
    file=out/'design.json'
    design=load(file);top=design['top'];gds=out/(top+'.gds')
    require(digest(gds)==design['probe'],'probe GDS')
    pnl=d.out/(d.name+'.pnl.v')
    if extract:
        (work/'ext').mkdir(exist_ok=True)
        annotated='\n'.join(f'readspice {f}' for f in SPICES)
        script=f"""crashbackups disable
locking disable
drc off
gds readonly true
gds maskhints true
gds flatglob sky130_ef_io__bare_pad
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
        if reuse:
            require((work/'extract.tcl').read_text()==script and
                    (work/'extracted.spice').stat().st_mtime>=gds.stat().st_mtime,'missing or stale extraction')
            t=0
        else:
            (work/'extract.tcl').write_text(script)
            t=cmd(['magic','-dnull','-noconsole','-rcfile',RC,'extract.tcl'],work,'extract.log')
        require('EXT_DONE '+top in (work/'extract.log').read_text(),'Magic extraction missing')
    else:
        t=0
        require((out/'lvs.json').exists() and digest(work/'extracted.spice')==load(out/'lvs.json')['files']['extracted.spice'],'reference')
    audit=isolate(work/'extracted.spice',work/'inline.spice',d.name,top)
    topo=load(d.out/'geometry.json')
    require(audit['external']==design['signals']+2 and audit['nets']<=topo['nets'],'unmatched graph')
    hierarchical_binding(d,audit,work,top)
    save(work/'binding.json',audit)
    print('Verified',audit['arguments'],'arguments and',audit['terminals'],'terminals',flush=True)
    values='\n'.join(f'readnet spice {f} $gold' for f in SPICES)
    body=f"""set chip [readnet spice {work}/inline.spice]
set gold [readnet verilog /dev/null]
{values}
readnet verilog {pnl} $gold
lvs "$chip {top}" "$gold {d.name}" {SET} {work}/inline.rpt -json
"""
    (work/'inline.tcl').write_text(body)
    t+=cmd(['netgen','-noconsole','-batch','source',work/'inline.tcl'],work,'inline.log')
    rep=(work/'inline.rpt').read_text()
    tail='\n'.join(rep.splitlines()[-7:])
    print(tail,flush=True)
    require('Final result: Circuits match' in tail and 'treated as black boxes' not in rep and 'failed pin matching' not in rep.lower(),'Netgen')
    if not extract:
        gold=(out/'probe.rpt').read_text()
        def signature(r):
            return sorted(re.findall(r'Device classes sky130_fd_sc_hd__.*?equivalent\.',r))
        require(signature(rep)==signature(gold) and len(signature(rep))>5,'library findings differ')
        require('Final result: Circuits match uniquely.' in gold and 'Final result: Circuits match uniquely.' in rep,'reference uniqueness')
        print('Reference and expanded LVS agree',flush=True)
    files={}
    for source in ['binding.json','inline.spice','inline.tcl','inline.log','inline.rpt']+(['extracted.spice','extract.tcl','extract.log','lvs.feedback'] if extract else []):
        label={'inline.rpt':'probe.rpt','inline.tcl':'compare.tcl','inline.log':'netgen.log'}.get(source,source) if extract else source
        files[label]=digest(d.stash(work/source,'probe/'+label))
    result=dict(core=design['gds'],probe=design['probe'],top=top,tool='lvs',elapsed=round(t,3),
            violations=0,result='PASS',files=files,libraries={str(l):digest(l) for l in [SET,RC,pnl,*SPICES]},
            positional=True,extractionReused=reuse,script=digest(__file__))
    save(out/('lvs.json' if extract else 'inline-check.json'),result)
if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('keys',nargs='+',choices=IDS)
    ap.add_argument('--extract',action='store_true')
    ap.add_argument('--reuse',action='store_true',help='resume a completed extraction after a failed comparison')
    args=ap.parse_args()
    for k in args.keys:run_inline(Design(k),args.extract,args.reuse)

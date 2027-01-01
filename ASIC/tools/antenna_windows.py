"""Pin-level antenna checks. Respect Pin and Layer boundaries in OpenROAD's text.
A report includes other loads on the same net, even if those loads are clean.
"""
from foundation import *
import re
SCRIPT=Path(__file__).with_suffix('.tcl')
RULE=re.compile(r'^\s*Required ratio:\s+([\d.]+)\s+\(Side area\)(?:\s+\((VIOLATED)\))?\s*$')
def expect(ok,msg):
    if not ok:raise ValueError('antenna: '+str(msg))
def sides(path):
    net=pin=layer=master=None
    lines=Path(path).read_text().splitlines()
    result={}
    for idx,text in enumerate(lines):
        if text.startswith('Net:'):
            net=text.split()[1];pin=layer=None
        elif text.strip().startswith('Pin:'):
            pin,master=text.split()[1:3];layer=None
        elif text.strip().startswith('Layer:'):
            layer=text.split()[1]
        else:
            match=RULE.fullmatch(text)
            if not match:continue
            partial=re.fullmatch(r'\s*Partial area ratio:\s+([\d.]+)\s*',lines[idx-1])
            k=(net,pin,layer)
            expect(all(k) and master and master.startswith('('+CELL) and partial and k not in result,k)
            value=float(partial[1]);limit=float(match[1])
            failed=bool(match[2])
            # The textual ratios are rounded. All reviewed events are away
            # from the decision boundary. Trust flags for rounded equality.
            expect(value==limit or (value>limit)==failed,k)
            result[k]=dict(ratio=value,limit=limit,failed=failed,master=master[1:-1],line=idx+1)
    expect(result and sum(r['failed'] for r in result.values())==sum('(VIOLATED)'in s for s in lines),'unparsed violation')
    return result
def violations(path):
    bad={}
    for (net,pin,layer),v in sides(path).items():
        if not v['failed']:continue
        expect(net not in bad and layer=='met1' and v['ratio']>v['limit']>0,net)
        bad[net]=dict(pin=pin,prior=v['ratio'],limit=v['limit'],priorLine=v['line'],master=v['master'])
    return bad
def rerun(d,state,work,names,signal_digest):
    work.mkdir(exist_ok=True,parents=True)
    db=state['odb']
    exe=shutil.which('openroad')
    check=work/'report.log'
    expect(exe,'missing openroad')
    version=subprocess.check_output([exe,'-version'],text=True).strip()
    env=os.environ|{'CL_AUDIT_DB':db,'CL_AUDIT_NETS':' '.join(names),'CL_AUDIT_TOP':d.name}
    cmd([exe,'-no_init','-no_splash','-threads','1','-exit',SCRIPT],work,check,env)
    route=signal_digest(work/'routed.def')
    expect(route==signal_digest(state['def']),'ODB NETS and GDS export stage NETS differ')
    out=d.out/'antenna';out.mkdir(exist_ok=True)
    files={n:digest(d.stash(work/n,'antenna/'+n))for n in ['report.log']+[x+'.rpt' for x in names]}
    audit=dict(version=version,odb=digest(db),export=digest(state['def']),route=route,files=files,
               script=digest(SCRIPT),parser=digest(__file__))
    return audit
def details(d,audit,route,rows):
    out=d.out/'antenna'
    expect(audit['route']==route and audit['script']==digest(SCRIPT) and audit['parser']==digest(__file__)
           and audit['version'] and len(audit['odb'])==len(audit['export'])==64,'stale report')
    expect(set(audit['files'])=={'report.log'}|{r['net']+'.rpt'for r in rows},'unexpected reports')
    for name,h in audit['files'].items():expect(digest(out/name)==h,name)
    log=(out/'report.log').read_text()
    expect('ANTENNA_WINDOWS_COMPLETE' in log and '(VIOLATED)' not in log and '[ERROR' not in log,'net diagnostics')
    before=sides(d.out/'antenna-before.rpt')
    by={}
    for w in rows:
        net,pin=w['net'],w['pin']
        between=log.split('BEGIN_WINDOW '+net+'\n')
        expect(len(between)==2 and between[1].count('END_WINDOW '+net+'\n')==1,net)
        block=between[1].split('END_WINDOW '+net+'\n')[0]
        file=out/(net+'.rpt')
        expect(file.read_text().strip() in block and 'Found 0 net violations.' in block and
               'Found 0 pin violations.' in block,net+' output')
        after=sides(file)
        target=(net,pin,'met1')
        expect(all(k[0]==net and not v['failed'] for k,v in after.items()) and before[target]['failed']
               and before[target]['ratio']==w['prior'] and after[target]['ratio']<=after[target]['limit']
               and before[target]['master']==after[target]['master']==w['master'],target)
        peers=[]
        for k,v in before.items():
            if k[0]!=net or k[2]!='met1':continue
            expect(k in after and v['master']==after[k]['master'],k)
            peers.append(dict(pin=k[1],master=v['master'],before=v['ratio'],after=after[k]['ratio'],
                    limit=v['limit'],newLimit=after[k]['limit'],line=v['line'],newLine=after[k]['line'],bad=v['failed']))
        expect(sum(p['bad'] for p in peers)==1 and {p['pin']for p in peers}=={k[1] for k in after if k[2]=='met1'},net)
        by[net]=dict(post=after[target]['ratio'],newLimit=after[target]['limit'],postLine=after[target]['line'],peers=peers)
    return by

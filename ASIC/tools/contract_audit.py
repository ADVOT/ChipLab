"""Verify provenance, one proof per expected query and every solicited model."""
from foundation import *
from contract_catalog import TASKS,TITLES,CHECK,SCOPES,EXAMPLES
from state_cut import StateCut
import re,argparse
EV=ASIC.parent/'Native'/'Evidence'
HERE=Path(__file__).parent
def need(v,msg):
    if not v:raise ValueError('property check '+str(msg))
def read_example(f,order):
    data=load(f);values={}
    for s in data['signal']:
        raw=s.get('data',[s['wave'][0]])[0]
        need(raw and not (set(raw)-set('01')) and s['name'] not in values,('unknown',s))
        value=int(raw,2)
        values[s['name']]=dict(name=s['name'],width=len(raw),bits=raw,
            hex=f'{value:0{(len(raw)+3)//4}X}',unsigned=str(value))
    need(set(values)==set(order),f.name+' outputs')
    return [values[n]for n in order]
def pin_model():
    # Regenerate the isolation wrapper for the lane router proof.
    s=(SRC/'chiplab_memory_banks.sv').read_text()
    s=s.replace('module chiplab_memory(','''module chiplab_memory(
    input wire [127:0] grant, output wire [127:0] writes, output wire [31:0] rr,
    output wire [3:0] cc,ww,zz,''')
    for i in range(4):
        token=f'chiplab_bank B{i}('
        s=s.replace(token,token+f'.ret(grant[{32*i}+:32]),.bw(writes[{32*i}+:32]),.br(rr[{8*i}+:8]),.bc(cc[{i}]),.be(ww[{i}]),.bz(zz[{i}]),')
    return s
def materialize(d,name):
    if name=='router':return pin_model()
    if name=='composition':
        from soc_contract import build
        return build(d.key)[1]
    if d.key=='basics':
        from unit_contract import basic_cut
        return basic_cut(d)
    if d.key in ('adder','alu'):return d.rtl.read_text()
    return StateCut(d).gate()
def audit(d,name,positive,negative):
    base=d.out/'contracts'/name;p=base/'proof.json';r=load(p)
    a=positive.split();b=negative.split()
    need(r['result']=='PASS' and r['key']==d.key and r['test']==name and r['elapsed']>0,name)
    need([t for t,_ in r['checks']]==a and [t for t,_ in r['witnesses']]==b,(d.key,name))
    need(set(r['files'])=={'harness.sv','run.ys','run.log'}|{n+'.json'for n in b},'missing proof files')
    mandatory={str(d.rtl.relative_to(ASIC)),'tools/state_cut.py','src/primitives.v'}
    if d.key!='basics':mandatory.add(str((d.src/'fabric.json').relative_to(ASIC)))
    need(mandatory<=set(r['sources']),'sources')
    for src,h in r['sources'].items():need(digest(ASIC/src)==h,src)
    for key,h in r['files'].items():need(digest(base/key)==h,base/key)
    cut=materialize(d,name);need(hashlib.sha256(cut.encode()).hexdigest()==r['cut'],'cut for '+name)
    script=(base/'run.ys').read_text();log=(base/'run.log').read_text()
    need('ERROR:'not in log and 'End of script.'in log and 'hierarchy -check -top contract'in script and
          not re.search('Warning:.*(latch|multiple conflicting|no driver|out of bounds|undriven|implicit)',log,re.I),'solver log')
    version=re.search(r'(?m)^Yosys ([^ ]+) \(git sha1 ([a-f0-9]{40})',log)
    need(version is not None,'solver version')
    marks=list(re.finditer(r'^(VERIFY|WITNESS)_(\w+)$',log,re.M))
    requests=re.findall(r'(?m)^log (VERIFY|WITNESS)_(\w+)\nsat (.+?) -show ([\w,]+) contract$',script)
    need(len(requests)==len(marks)==len(a)+len(b)==len(re.findall('^sat ',script,re.M))==log.count('SAT proof finished -'),'query count')
    claims=[];witnesses=[]
    harness=(base/'harness.sv').read_text()
    for j,(phase,label,opts,pins) in enumerate(requests):
        hit=marks[j];stop=marks[j+1].start()if j+1<len(marks)else len(log)
        sub=log[hit.end():stop]
        query=(r['checks']+r['witnesses'])[j]
        need((phase,label)==hit.groups() and label==query[0] and sub.count('SAT proof finished -')==1,'query order')
        counts=re.search(r'Solving problem with (\d+) variables and (\d+) clauses',sub)
        need(counts is not None,'SAT statistics')
        lhs=query[1].split()[0]
        declarations=list(re.finditer(r'\bassign\s+'+re.escape(lhs)+r'\b(?:\s*\[[^\]]+\])?\s*=[^;]+;',harness))
        need(len(declarations)==1,'nonunique assertion for '+label)
        h=declarations[0]
        stats=dict(variables=int(counts[1]),clauses=int(counts[2]),line=log.count('\n',0,hit.start())+1,
                   row=harness.count('\n',0,h.start())+1,statement=h.group(0))
        if phase=='VERIFY':
            need(j<len(a) and opts=='-verify -prove '+query[1] and re.fullmatch(r'\w+ 0',query[1]) and
                 'SAT proof finished - no model found: SUCCESS!'in sub,label)
            title=CHECK[label]
            if d.key=='cache' and label=='bad_memory':title='观察字与后备存储的一致性'
            if label=='bad_reset' and d.key in SYSTEM_IDS:title='普通状态复位与程序移位'
            claims.append(dict(id=label,title=title,test=query[1],**stats))
        else:
            need(j>=len(a) and opts=='-falsify -prove '+query[1]+' -dump_json '+label+'.json' and
                'SAT proof finished - model found: FAIL!'in sub and f"WaveJSON file '{label}.json'" in sub,label)
            samples=read_example(base/(label+'.json'),pins.split(','))
            witnesses.append(dict(id=label,title=EXAMPLES[label],test=query[1],signals=samples,**stats))
    return dict(test=name,title=TITLES[name],claims=claims,models=witnesses,log=r['files']['run.log'],
         solver='Yosys '+version[1],rev=version[2],harness=r['files']['harness.sv'],proof=digest(p),elapsed=r['elapsed'])
def compute(d):
    groups=[audit(d,*args) for args in TASKS[d.key]]
    return dict(key=d.key,rtl=digest(d.rtl),scope=SCOPES[d.key],groups=groups,
        verifier=digest(__file__),labels=digest(HERE/'contract_catalog.py'),
        passed=sum(len(k['claims'])for k in groups),witnesses=sum(len(k['models'])for k in groups))
def verify(d,add,write=False):
    path=EV/(d.key+'.contracts.json')
    q=compute(d)
    if write:save(path,q,indent=None)
    need(load(path)==q,'offline evidence '+d.key)
    add('功能性质',f"{q['passed']} 项全称检查，{q['witnesses']} 组求解器实例。"+q['scope'])
    return q
if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('keys',nargs='+',choices=IDS);p.add_argument('--emit',action='store_true')
    a=p.parse_args()
    u=[verify(Design(k),lambda _,text:print(k,text.split('。')[0],flush=True),a.emit)for k in a.keys]
    print('Total',sum(t['passed']for t in u),sum(t['witnesses']for t in u))

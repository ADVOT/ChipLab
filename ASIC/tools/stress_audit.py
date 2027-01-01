"""Qualify the independent execution suite and its physical, Logisim and RTL captures.
An unsigned count alone cannot qualify a run. Re-read stream order and evidence hashes.
"""
from foundation import *
import gzip,hashlib
from functools import lru_cache

ROOT=ASIC.parent
N=ROOT/'Native'
EV=N/'Evidence'
S=ASIC/'benches/stress'
B=ASIC/'benches/extended'
TOOLS=ASIC/'tools'

def need(value,diagnosis):
    if not value: raise ValueError('suite: '+diagnosis)

def match(path,sha):
    need(len(sha)==64 and digest(path)==sha,'stale '+str(path))

def manifest(parent,checks,names,exact=True):
    need((set(checks)==set(names) if exact else set(checks)>=set(names)),'wrong file list '+str(parent))
    for p,h in checks.items():
        need(not Path(p).is_absolute() and '..' not in Path(p).parts,'path in manifest')
        match(parent/p,h)

def proof(d):
    q=load(d.out/'dtlb-proof.json')
    need(q['result']=='PASS' and q['verifiedSelectPins']==24 and q['stateBits']==324 and q['gates']==1104,'translation coverage')
    manifest(ASIC,q['sources'],[str(p.relative_to(ASIC)) for p in [TOOLS/'dtlb_formal.py',d.rtl,d.src/'dtlb.json',d.src/'fabric.json',SRC/'primitives.v']])
    for name,status in [('translation','PASS'),('legacy-selector','COUNTEREXAMPLE')]:
        a=q['analysis'][name];need(a['result']==status,'translation crosscheck')
        required={name+'.'+s for s in ('ys','sv','log')}
        if name=='legacy-selector':required.add('legacy-counterexample.json')
        need(required==set(a['files']),'SAT evidence')
        for path,h in a['files'].items():match(d.out/('dtlb-'+path),h)
        msg='no model found: SUCCESS!' if status=='PASS' else 'model found: FAIL!'
        need(msg in (d.out/('dtlb-'+name+'.log')).read_text(),'SAT status')
    bad={i['name']:i['data'][0] for i in load(d.out/'dtlb-legacy-counterexample.json')['signal'] if i.get('data')}
    need(bad['intent']=='101' and bad['expected']!=bad['chosen'],'ineffective negative control')
    return q

def leaves(add):
    r=load(ASIC/'runs/verilator-leaves.json')
    need(r['result']=='PASS' and r['patterns']==1048576 and r['output']=='PASS Verilator leaves samples=1048576','Verilator leaves')
    manifest(ROOT,r['inputs'],[str(p.relative_to(ROOT)) for p in [SRC/'primitives.v',Design('basics').rtl,
        Design('adder').rtl,ASIC/'benches/vleaf.sv',ASIC/'benches/vleaf.cpp',TOOLS/'verilate.py']])
    add('第二套 HDL 仿真',f"Verilator 组合及寄存器测试台运行 {r['patterns']:,} 次。测试台同时核对全加器输出与 32 位加法结果。")

@lru_cache
def vectors():
    p=load(S/'suite.json');s=load(EV/'stress.json');n=p['programs']
    need(n==len(p['fixtures'])==s['tests']==44+8*p['rounds'] and n>=300,'test count')
    need(s['result']=='PASS' and s['retired']==p['commits'] and s['events']==p['traps'] and s['accesses']==p['accesses']
        and s['hits']==p['hits'] and s['ramWords']==p['words']==1024*n and p['banks']==[0,1,2,3],'ISA counts')
    need(s['interrupts']==[p['causes']['0']]*2 and len(s['traces'])==n and len(p['opcodes'])>=24,'ISA coverage')
    need(s['totals']==[sum(t[m] for t in s['traces']) for m in (0,1)],'cycle totals')
    for name in ('commits','traps','accesses','hits'):
        need(p[name]==sum(f[name] for f in p['fixtures']),'ISA sum '+name)
    match(TOOLS/'isa_stress.py',p['source'])
    need(set(p['inputs'])=={'stress.hex','retire.log','soc.hex','programs.json','commits.hex'},'test inputs')
    for name,sha in p['inputs'].items():match((S if name in ('stress.hex','retire.log') else B)/name,sha)
    for attr,name in [('stimulus','stress.hex'),('timeline','cycles.hex'),('suite','suite.json')]:match(S/name,s[attr])
    z=load(EV/'replays.json');checks=load(EV/'replay-checks.json')
    match(EV/'replays.gz',z['sha']);match(TOOLS/'replay_pack.py',z['source']);match(EV/'stress.json',z['capture'])
    need(z['scenarios']==s['suite'] and z['seed']==p['seed'] and z['programs']==checks['programs']==n and
        checks['commits']==p['commits'] and checks['result']=='PASS' and checks['topics']==2*p['rounds'],'desktop fixture mismatch')
    manifest(N,checks['inputs'],['Layout/Replay.cs','Checks/ReplayChecks.cs','Evidence/replays.gz','Evidence/replays.json','Evidence/stress.json'])
    return p,s

@lru_cache
def sheet(mode):
    p,s=vectors();key=SYSTEM_IDS[mode]
    java=load(Design(key).out/'stress-logisim.json')
    desc=load(B/(key+'.sheet.json'));bd=load(B/(key+'.boundary.json'))
    match(N/'Models'/desc['sheet'],java['sheet']);match(B/(key+'.terminals.tsv'),java['terminals'])
    match(S/(key+'.edges.gz'),java['edges']);match(B/(key+'.boundary.json'),desc['boundary'])
    need(java['edges']==s['sheets'][mode] and java['simulator']=='Logisim 2.7.1' and java['status']=='PASS'
        and java['jar']==load(Design(key).out/'logisim-extension.json')['jar'] and java['tests']==p['programs']
        and java['frames']==s['totals'][mode] and java['gates']==desc['gates']==len(bd['checks']) and
        java['registers']>0 and java['inputs']==len(bd['external']) and java['outputs']==len(bd['observed'])
        and java['gateBits']==java['gates']*java['frames'] and java['outputBits']==java['outputs']*java['frames']
        and 0<java['transitions']<=java['gateBits'] and java['unknown']==java['errors']==0,'Logisim coverage')
    return java

def routed(d,mode):
    p,s=vectors();t=load(EV/(d.key+'.clock-suite.json'));flat=d.key in SOC_IDS
    names={d.key} if flat else {d.key,'cache','bank'}
    need(t['flat']==flat and t['key']==d.key and t['result']=='PASS' and set(t['layouts'])==names,'clock source')
    for k,h in t['layouts'].items():
        need(h==load(Design(k).out/'geometry.json')['atlasSha'],'layout '+k)
        match(N/'Silicon'/(k+'.die.gz'),h)
    manifest(N,t['files'],['Layout/ClockBoard.cs','Layout/ClockDie.cs','Layout/Die.cs','Layout/PhysicalState.cs',
        'Layout/Blueprint.cs','Layout/Replay.cs','Checks/ClockSuite.cs','Evidence/replays.gz','Evidence/replays.json',
        'Models/cpu.json','Models/pipe.json','Models/lru.json',*['Silicon/'+k+'.die.gz' for k in names],
        *(str(j.relative_to(N)) for j in (N/'Engine').glob('*.cs'))])
    need(all(t[k]==p[k] for k in ('programs','commits','traps','accesses')) and t['clocks']==s['totals'][mode]
        and t['held']==s['holds'][mode] and t['shift']==p['programs']*2048 and t['serial']==t['shift']*2048
        and t['sampled']==t['clocks']*t['storage'] and 0<t['changes']<=t['sampled'] and t['frames']>=t['clocks']+p['programs']
        and t['comparisons']>=2*t['sampled'] and t['signals']>t['storage']*p['programs'],'board counts')
    for i,(f,z,row) in enumerate(zip(p['fixtures'],s['traces'],t['totals'],strict=True)):
        need(row[:5]==[i,z[mode],f['commits'],f['traps'],f['accesses']] and 0<=row[5]<row[1],'board timeline')
    need(sum(v[5] for v in t['totals'])==t['held'],'held clocks')
    return t

def verilated(d,mode):
    p,s=vectors();key=SYSTEM_IDS[mode];e=d.out;r=load(e/'verilator.json')
    need(r['result']=='PASS' and r['design']==d.name and r['stats']==dict(mode=mode,programs=p['programs'],clocks=s['totals'][mode],
        commits=p['commits'],traps=p['traps'],loads=p['opcodes']['lw'],stores=p['opcodes']['sw'],hits=p['hits'],
        held=s['holds'][mode],words=p['words'],shift=2048*p['programs']),'Verilator results')
    manifest(ROOT,r['witness'],[str(x.relative_to(ROOT)) for x in [EV/'stress.json',S/'stress.hex',S/'cycles.hex',S/'suite.json',
        S/'retire.log',S/(key+'.edges.gz'),TOOLS/'verilate.py']])
    manifest(ROOT,r['compile']['inputs'],[str(x.relative_to(ROOT)) for x in [SRC/'primitives.v',d.rtl,ASIC/'benches/vchip.cpp',
        d.src/'probes.json',B/(key+'.boundary.json'),TOOLS/'monolithic.py']])
    need(set(r['files'])=={'extension.bin.gz','vchip.sv','taps.h','simulation.log','actual.log','latency.hex','observation.json','verilate.log'},'Verilator payloads')
    for name,h in r['files'].items():match(e/('verilated-'+name),h)
    need(r['files']['actual.log']==p['inputs']['retire.log'] and r['compile']['wrapper']==r['files']['vchip.sv']
        and r['compile']['mapper']==r['files']['observation.json'],'Verilator provenance')
    tap=load(e/'verilated-observation.json')
    bd=load(B/(key+'.boundary.json'));allnodes=bd['external']+bd['checks']
    omitted=set(tap['omitted']);cuts=[j for j,n in enumerate(allnodes) if n in omitted]
    need(tap['layer']==key and tap['omitted']==r['privateExcluded'] and len(omitted)==len(cuts)==64 and
        tap['nodes']==[n for n in allnodes if n not in omitted] and len(tap['nodes'])==r['signals']
        and tap['groups']==(r['signals']+31)//32,'Verilator taps')
    h=hashlib.sha256();n=0;width=4*tap['groups']
    with gzip.open(e/'verilated-extension.bin.gz','rb') as got,gzip.open(S/(key+'.edges.gz'),'rt') as want:
        for line in want:
            _,_,inputs,logic=line.split();q=inputs+logic
            need(len(q)==len(allnodes),'sheet sample width')
            pieces=[];start=0
            for j in cuts:pieces.append(q[start:j]);start=j+1
            pieces.append(q[start:])
            bits=int(''.join(pieces)[::-1],2)
            sample=got.read(width);h.update(sample);n+=1
            need(len(sample)==width and int.from_bytes(sample,'little')==bits,'Verilator sheet sample '+str(n))
        need(not got.read(1) and n==s['totals'][mode] and h.hexdigest()==r['stream'] and
             n*r['signals']==r['observedBits'],'Verilator stream totals')
    return r

def check_stress(d,add):
    flat=d.key in SOC_IDS;mode=(SOC_IDS if flat else SYSTEM_IDS).index(d.key)
    p,s=vectors();java=sheet(mode);q=proof(d);t=routed(d,mode)
    add('独立指令解释器',f"{p['programs']} 个程序，比较 {p['commits']:,} 次提交时的 PC、机器码和全部通用寄存器，核对 {p['traps']} 次异常或中断、{p['accesses']:,} 次访存及 {p['words']:,} 个最终主存字。F8 可逐条回放。")
    add('图纸逐拍对照',f"七区系统扩展图在 Logisim 2.7.1 运行 {java['frames']:,} 拍，对照 {java['gateBits']:,} 个节点样本和 {java['outputBits']:,} 个边界输出。仅驱动外部输入。")
    add('地址转换形式验证',f"从 RTL 提取 {q['gates']:,} 个逻辑实例。任取 324 位表项及 LRU 状态，在约定的译码边界内证明命中、替换、权限与更新规则。重新引入旧选择信号会产生反例。")
    add('布线网表执行',f"通过芯片串行口装载 {t['shift']:,} 位。门级时钟独立推进 {t['clocks']:,} 拍，检查 {t['sampled']:,} 个触发器采样和 {t['signals']:,} 个程序结束时的物理网络值。")
    if flat:
        r=verilated(d,mode)
        add('整片 Verilator',f"第二套 HDL 引擎完整执行同组机器码，核对 {r['observedBits']:,} 个扩展区信号样本。未连接的私有 DM 接口 64 位不参与整片比较。二值数字模型，不含传播延迟。")

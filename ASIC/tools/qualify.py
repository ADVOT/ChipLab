"""Fail-closed joining of current layout, logic, cell and native simulation evidence.
No verification mark is carried across different source or GDS revisions.
"""
from sky_cells import *
from slice_audit import check_slice
from stress_audit import check_stress,leaves
from live_audit import check_live
from static_audit import verify_static
from reach_audit import verify_reach
from clock_tree_audit import verify_tree
from path_audit import verify as verify_paths
from bridge_audit import verify as verify_bridge
from contract_audit import verify as check_properties
from epc_native import check as check_epc
from local_audit import local as check_transients
import argparse
from functools import lru_cache
from itertools import product

NATIVE=ASIC.parent/'Native'
EVIDENCE=NATIVE/'Evidence'
RUNS=ASIC/'runs'
BENCH=ASIC/'benches'
JOINED=('cpu','pipe','cache')
VIEWS=('rtl','mapped','routed')
PVT=('tt_025C_1v80','ss_100C_1v60','ff_n40C_1v95')
TITLES={'basics':'基本门、全加器与触发器','adder':'32 位加法器','alu':'32 位 ALU','grf':'寄存器堆',
    'cpu':'单周期 CPU','pipe':'五级流水线 CPU','cache':'四路 LRU Cache','bank':'主存 256 × 32 存储体',
    'corex':'系统单周期核','pipex':'系统流水线核','mx1':'整片单周期系统','mx5':'整片五级流水线系统'}
UNITS={'bank':'全 256 行行走、读写旁路、混合访问及异步清零','basics':'8 种组合输出、全加器 8 组、32 组时序向量和双边沿',
       'adder':'4,130 组向量，进位链长度覆盖 0 到 32',
       'alu':'4,096 组向量，覆盖 16 种选择码，含悬空输入约定',
       'grf':'1,024 拍，三读双写、同址写优先级、零寄存器和复位'}

def need(condition,what):
    if not condition:raise ValueError(what)

@lru_cache(None)
def sha(p):return digest(p)

def same(path,want):
    need(sha(Path(path))==want,f'input or report has changed: {path}')

def magic_inventory(d,g):
    # An independent hierarchy walk. In the Magic deck even long instance
    # connections wrap with SPICE continuations. Resistive tie cells and
    # antenna diodes must not be counted as transistors.
    path=d.out/(d.name+'.spice')
    master=Counter();actual=Counter()
    cur=None
    for l in re.sub(r'\n\+\s*',' ',path.read_text()).splitlines():
        if l.lower().startswith('.subckt'):cur=l.split()[1]
        if not l.startswith('X'):continue
        if cur==d.name:actual[l.split()[-1].removeprefix(CELL)]+=1
        elif re.search('sky130_fd_pr__(?:special_)?[np]fet',l):master[cur.removeprefix(CELL)]+=1
    expect=Counter({k:v for k,v in g['masters'].items() if not k.startswith(('fill_','tapvpwrvgnd_'))})
    need(actual==expect,'unexpected Magic cell inventory '+str((expect-actual,actual-expect)))
    need(sum(master[n]*v for n,v in actual.items())==g['transistors'],'Magic transistor inventory')
    return master

@lru_cache(None)
def check_linked(view,banks=False,extended=False):
    suite=('protected' if extended else 'system')+('-banks' if banks else '')
    root=RUNS/suite/view
    bench=BENCH/'extended' if extended else BENCH
    s=load(root/'summary.json')
    need(s['view']==view and s['result']=='PASS',view+' cross architecture')
    need(s.get('extended',False)==extended and s['structuralRam']==banks,'wrong architecture or memory model')
    for name,k in [('soc.hex','vectors'),('commits.hex','isa'),('programs.json','programData')]:same(bench/name,s[k])
    programs=load(bench/'programs.json')
    need(s['programs']==len(programs) and s['retirements']==sum(q['retired'] for q in programs),'wrong program counts')
    for k,key in zip(SYSTEM_IDS if extended else ['cpu','pipe'],['single','pipe']):
        part=s[key]
        for name,val in part['inputs'].items():same(ASIC/name,val)
        for id in ([k,'cache','bank'] if banks else [k,'cache']):
            file=Design(id).rtl if view=='rtl' else RUNS/id/(view+'.v')
            need(str(file.relative_to(ASIC)) in part['inputs'],'missing system participant '+str(file))
        same(root/(k+'-retired.log'),part['commits'])
        same(root/(k+'-test.log'),part['log'])
        need(part['test'].startswith('PASS Linked'),'not a successful program run')
    need(s['single']['commits']==s['pipe']['commits'],'different commits')
    return s

@lru_cache(None)
def check_sheet(key):
    d=Design(key);p=BENCH/'extended'
    java=load(d.out/'logisim-extension.json')
    rtl=load(d.out/'sheet-rtl.json')
    desc=load(p/(key+'.sheet.json'));bd=load(p/(key+'.boundary.json'))
    same(NATIVE/'Models'/desc['sheet'],java['sheet'])
    same(p/(key+'.edges.gz'),java['edges'])
    same(p/(key+'.terminals.tsv'),java['terminals'])
    same(p/(key+'.boundary.json'),desc['boundary'])
    same(d.src/'fabric.json',desc['fabric'])
    same(d.rtl,desc['rtl'])
    same(d.out/'sheet-rtl.gz',rtl['rtlObservation']);same(d.out/'sheet-probes.sv',rtl['bench'])
    same(d.out/'logisim-extension.json',rtl['logisim']);same(p/(key+'.sheet.json'),rtl['sheet'])
    for file,h in rtl['sources'].items():same(ASIC/file,h)
    need(str(d.rtl.relative_to(ASIC)) in rtl['sources'] and str((p/'soc.sv').relative_to(ASIC)) in rtl['sources'],'missing actual RTL')
    need(java['status']==rtl['result']=='PASS' and not java['unknown'] and not java['errors'],'Logisim system results')
    need(java['gates']==rtl['gates']==desc['gates']==len(bd['checks']) and java['inputs']==rtl['boundary']==len(bd['external']),'sheet widths')
    need(java['outputs']==len(bd['observed']) and java['tests']==rtl['programs']==len(load(p/'programs.json')),'sheet coverage')
    need(java['frames']==rtl['frames']==sum(c['cycles'][SYSTEM_IDS.index(key)] for c in load(p/'programs.json')),'sheet cycles')
    need(rtl['bits']==(java['inputs']+java['gates'])*java['frames'] and java['gateBits']==java['frames']*java['gates'],'sheet bits')
    # Re-compare the actual stable observations, even after archiving.
    import gzip
    with gzip.open(p/(key+'.edges.gz'),'rt') as ref,gzip.open(d.out/'sheet-rtl.gz','rt') as obs:
        for line in ref:
            q,t,ins,vals=line.split()
            need(obs.readline().split()==[q,t,ins+vals],'extension gate disagrees with full RTL')
        need(not obs.read().strip(),'extra samples')
    return java,rtl

def check_full_chip(d,view):
    r=load(d.out/('chip_'+view+'.json'))
    need(r.get('result')=='PASS' and r['view']==view and r['design']==d.name,'wrong whole chip test')
    for filename,h in r['inputs'].items():same(ASIC/filename,h)
    expected=d.rtl if view=='rtl' else d.out/(view+'.v')
    for file in [expected,d.src/'probes.json',BENCH/'monolithic.sv',BENCH/'extended/commits.hex',BENCH/'extended/soc.hex']:
        need(str(file.relative_to(ASIC)) in r['inputs'],'missing full die test input')
    log=d.out/('chip_'+view+'_test.log')
    same(log,r['log']);same(d.out/('chip_'+view+'_probe.vh'),r['probe'])
    same(d.out/('chip_'+view+'_retired.log'),r['reference'])
    need(log.read_text().splitlines()[0]==r['test'] and r['test'].startswith('PASS Monolithic'),'whole chip log')
    need(r['reference']==check_linked('rtl',False,True)['single']['commits'],'unmatched retirements')
    for key,n in [('cycles','cycles'),('commits','commits'),('traps','events'),('RAM','words')]:
        need((key+'='+str(r[n])) in r['test'],'wrong whole chip totals')
    return r

def check_sim(d,view,trace):
    docs=load(d.out/('sim_'+view+'.json'))
    sources=docs['inputs']
    main=d.rtl if view=='rtl' else d.out/(view+'.v')
    need(docs['view']==view and docs['result']=='PASS' and docs['design']==d.name,'wrong sim run')
    same(main,sources[main.name])
    for file,h in sources.items():
        if file in ['sky130_fd_sc_hd.v','primitives.v'] and view!='rtl':p=HD/'verilog'/file
        elif file in ['primitives.v','chiplab_memory.sv']:p=SRC/file
        elif file==main.name:p=main
        elif file in ('units.sv','bank.sv'):p=BENCH/file
        elif file.endswith('.gz'):p=NATIVE/'Checks'/file
        else:p=d.src/file
        same(p,h)
    log=d.out/('sim_'+view+'.log')
    same(log,docs['log'])
    need(log.read_text().splitlines()[0]==docs['test'] and docs['test'].startswith('PASS '),'Icarus log')
    if trace:
        known=trace['known' if view=='rtl' else 'knownPorts']
        need(f"cycles={trace['frames']} known_bits={known} mismatches=0" in docs['test'],'masked Logisim input')
        need(any(n.endswith('.hex') for n in sources) and 'trace.json' in sources,'not bound to Logisim vector')

def check_proof(d,view,syn):
    p=load(d.out/('proof_'+view+'.json'))
    need(p['result']=='PASS' and p['design']==d.name and p['stateBits']==syn['storage']==p['clockPins'],'proof width')
    for file,k in [(d.rtl,'rtl'),(SRC/'primitives.v','primitives'),(TT,'liberty'),(d.out/(view+'.v'),'implementation')]:same(file,p[k])
    log=d.out/('proof_'+view+'.log')
    same(log,p['log'])
    need('SAT proof finished - no model found: SUCCESS!' in log.read_text(),'missing SAT certificate')
    return p

def check_layout(d):
    p=load(d.out/'physical.json')
    g=load(d.out/'geometry.json')
    need(g['top']==p['top']==d.name and p['gds']==g['gds'] and p['inputs']==g['rtlSha'],'mismatched design views')
    for path,want in p['hashes'].items():same(d.out/path,want)
    for file,h in [(d.rtl,p['inputs']),(d.out/'mapped.v',p['synthesis']),(SRC/'course.sdc',p['sdc']),
        (d.out/(d.name+'.gds'),p['gds']),(d.out/(d.name+'.def'),g['def']),(NATIVE/'Silicon'/(d.key+'.die.gz'),g['atlasSha']),
        (SPICE,g['spice']),(GDS,g['library'])]:same(file,h)
    if g['logisim']:same(NATIVE/'Models'/g['logisim'],g['logisimSha'])
    need(p['results']=='PASS' and p['openPins']==0 and len(p['checks'])>=23 and not any(p['checks'].values()),'physical checks incomplete')
    need(set(p['timing'])=={k+'_'+c for k,c in product(['min','nom','max'],PVT)},'missing timing corners')
    for kind in ('setup','hold'):
        worst=min(r[kind+'Slack'] for r in p['timing'].values())
        need(worst>=0 and abs(worst-p[kind])<.0001,kind+' slack')
    for corner,t in p['timing'].items():
        need(not any(v for n,v in t.items() if not n.endswith('Slack')),corner+' STA violations')
        need('timing/'+corner+'.sdf.gz' in p['hashes'],'missing SDF')
    for view in ('abstract','transistor'):
        r=(d.out/('reports/lvs-'+view+'.rpt')).read_text()
        need('Final result: Circuits match' in r,view+' LVS mismatch')
        if view=='transistor':need('The following subcircuits were treated as black boxes' not in r,'black box LVS')
    m=load(d.out/'metal-check.json')
    need(m['result']==g['wireCheck']=='PASS' and m['nets']==g['nets']==m['connected'],'incomplete routing graph')
    need(not any(m[n] for n in ['split','conflicts','unbridged','unseeded','unresolved']),'wiring failure')
    ext=magic_inventory(d,g)
    lib=load(RUNS/'library/geometry-check.json')
    need(lib['gds']==g['library'] and lib['spice']==g['spice'],'cell revision')
    pop=0
    for k,count in g['masters'].items():
        model=lib['cells'][k]
        need(model['matched']==ext[k]==model['static']+model['toggled'],'incomplete transistor map '+k)
        pop+=model['matched']*count
    need(pop==g['transistors']==g['nmos']+g['pmos']==g['gateNetworkMatches'],'MOS total')
    return p,g

def cell_trials(g):
    db=library()
    cycled={name for name in g['masters'] if db[name].output}
    ns=0
    for corner in ['tt','ss','ff']:
        here=RUNS/'spice'/corner
        s=load(here/'summary.json')
        need(s['result']=='PASS' and s['violations']==0 and s['spice_sha256']==g['spice'],'SPICE '+corner)
        missing=cycled-set(s['cells'])
        need(not missing,'missing transient model '+str(missing))
        same(here/'bench.cir',s['deck_sha256'])
        vals=(here/'samples.csv').read_text().splitlines()[1:]
        need(len(vals)==s['measurements'] and all(z.endswith(',True') for z in vals),'SPICE sample mismatch')
        need(all(any(z.startswith(cell+',pin,') for z in vals) for cell in cycled),'missing output probes')
        ns+=sum(z.split(',')[0] in cycled for z in vals)
    return len(cycled),ns


@lru_cache(None)
def sensitivity():
    from height_profiles import magic,d25
    from formal import SWEEP
    table=NATIVE/'Silicon/stack.json'
    need(load(table)=={'origin':'top of diff','unit':'nm','version':1,'profiles':[magic(),d25()]},'wrong PDK vertical model')
    folder=RUNS/'controls';c=load(folder/'proof-sanity.json')
    for path,key in [(SRC/'grf/chiplab_grf.v','rtl'),(SRC/'primitives.v','primitives'),(TT,'liberty'),
                     (RUNS/'grf/routed.v','netlist'),(ASIC/'tools/formal.py','formal'),(ASIC/'tools/proof_sanity.py','script')]:
        same(path,c[key])
    need(c['status']=='PASS' and c['sweep']==SWEEP and c['state']==992,'SAT negative controls missing')
    for id,port in {'clean':None,'clock':'CL_clock_pins','clear':'CL_reset_active','next':'CL_next_state','external':'rd1'}.items():
        trial=c['trials'][id]
        need(trial['port']==port and trial['status']==('counterexample' if port else 'equivalent'),'undetected miter mutation')
        for suffix in ['check.ys','check.log']+(['witness.json'] if port else []):
            path=folder/(id+'-'+suffix);same(path,trial['files'][path.name])
        report=(folder/(id+'-check.log')).read_text()
        need(('model found: FAIL!' if port else 'no model found: SUCCESS!') in report,'SAT control certificate')
        if port:
            waves=load(folder/(id+'-witness.json'))['signal']
            values={w['name']:w['data'][0] if w.get('data') else w['wave'][0] for w in waves}
            need(all(values[k][0]=='1' for k in ('in_we','in_wd','trigger')),'miter witness does not activate injected fault')
    f=load(RUNS/'library/negative-controls.json')
    need(f['clean']['islands'][1:]==[1,1] and f['gate_miswire']=='detected' and f['missing_upper']['unbridged']==1 and
         f['short']['conflicts']>0 and f['open']['islands'][1]==2,'physical controls not detected')
    return c

def check_interfaces(d,g,proof,add):
    key=d.key
    s=NATIVE/'Silicon'
    p=load(d.out/'ports.json')
    a=load(EVIDENCE/(key+'.ports.json'))
    file=s/(key+'.ports.json')
    same(file,a['index'])
    need(load(file)==p and p['result']==a['result']=='PASS' and p['key']==a['key']==key and
         p['gds']==g['gds']==a['gds'] and p['def']==g['def'] and a['atlas']==g['atlasSha'],'different port views')
    items=p['terminals'];signals=p['signals']
    need(len(items)==signals+2==len({t['net'] for t in items})==len({t['name'] for t in items}) and signals==a['signals'],'port set')
    need(sum(len(t['shapes']) for t in items)==p['pinShapes']==a['shapes'] and
         sum(len(t['labels']) for t in items)==p['texts']==a['labels'],'port geometry counts')
    for direction,field in [('INPUT','primaryInputs'),('OUTPUT','primaryOutputs')]:
        need(sum(t['direction']==direction for t in items)==proof[field],'GDS vs formal interface '+field)
    need(sorted(t['name'] for t in items if t['net']<2)==['VGND','VPWR'],'supply set')
    for t in items:
        need(t['labels'] and t['shapes'] and all(any(n==z and l<=a1<r and b<=a2<u for z,l,b,r,u in t['shapes'])
            for n,a1,a2 in t['labels']),'label without GDS terminal')
    add('真实端子',f"{signals:,} 条信号和两组电源网。{p['pinShapes']:,} 个 GDS 引脚图形与相应导体相交，文字标记落在同层的端子中。")
    stacks=load(EVIDENCE/(key+'.stack.json'))
    same(s/'stack.json',stacks['table'])
    need(stacks['result']=='PASS' and stacks['gds']==g['gds'] and stacks['atlas']==g['atlasSha'] and stacks['profiles']==2
         and stacks['sections']>=2*stacks['mos']>0 and 0<stacks['polys']<stacks['contacts'] and stacks['patches']>=len(g['masters']),'3D section geometry')
    add('立体剖面',f"抽取 {stacks['patches']} 种单元与朝向组合，核对 {stacks['sections']:,} 个穿过沟道的 1 nm 切面。横向取自 GDS，高度取自 Magic 或 KLayout D25 的模型。")
    drive=load(EVIDENCE/'channel-paths.json')
    need(drive['result']=='PASS' and drive['gds'][key]==g['gds'] and drive['checks']>=drive['branches']+drive['off']+drive['floating']
       and 0<drive['alternative']<drive['branches'] and 0<drive['internalNodes']<drive['branches'],'channel drive checks')
    add('导通路径',f"在所用标准单元库中独立枚举 {drive['checks']:,} 个开关状态，核对引脚、内部节点及旁路。这里只判断静态数字连通性。")
    control=sensitivity()
    if key in SOC_IDS:
        for v in ('mapped','routed'):
            log=(d.out/('proof_'+v+'.log')).read_text(errors='replace')
            rec=load(d.out/('proof_'+v+'.json'))
            need(rec['reduction']=='ABC '+control['sweep'] and rec['yosys']==control['yosys'] and
                 'ABC: + &fraig' in log and 'ABC: + &get -n' in log,'wrong miter reduction')
    if key in SOC_IDS or key=='grf':
        add('故障注入','对照组使用独立的寄存器堆副本。对下一状态、时钟、异步清零、读出口的条件接错分别找到反例。几何检查另检出短路、开路、通孔缺上层、错接栅极。')

def check_difference(d,g,add):
    folder=d.out/'difference'
    j=load(EVIDENCE/(d.key+'.difference.json'))
    tests=load(folder/'verified.json')
    case=load(folder/'case.json')
    need(j['key']==d.key and tests['result']==j['result']=='PASS' and case==tests['vector']==j['fixture'],'force comparison')
    need(case['gds']==g['gds']==j['gds'] and case['atlas']==g['atlasSha']==j['atlas'],'force layout')
    need(tests['wires']==g['nets']-2 and tests['comparisons']==3*tests['wires'],'digital net coverage')
    mandatory={HD/'verilog/primitives.v',HD/'verilog/sky130_fd_sc_hd.v',d.out/'routed.v',ASIC/'tools/difference.py'}
    mandatory.update(folder/n for n in ['case.json','force.sv','signals.txt','reference.tsv'])
    need({ASIC/n for n in tests['sources']}==mandatory,'external force source list')
    for src,h in tests['sources'].items():same(ASIC/src,h)
    initial,trial,released=(folder/'signals.txt').read_text().splitlines()
    rows=[s.split() for s in (folder/'reference.tsv').read_text().splitlines()]
    names,before,after=zip(*rows)
    need(len(set(names))==len(names)==tests['wires'] and initial==released==''.join(before)
        and trial==''.join(after) and set(initial+trial)<=set('01'),'all forced signals')
    need(str(case['from'])==before[names.index(case['source'])]!=after[names.index(case['source'])] and
         sum(a!=b for a,b in zip(before,after))==case['changed']>0,'terminal override changed')
    need(j['nets']==j['trials']*g['nets'] and j['trials']>=12 and j['masked']>0,'Boolean difference sweeps')
    message=f"独立逻辑全扫 {j['trials']} 例。Icarus 在实际布线网表上对 {case['source']} 强制反相并释放，前、中、后逐位核对 {tests['comparisons']:,} 个网值。"
    if j['carry'] is not None:
        c=j['carry']
        need(c['source']==case['source'] and c['changed']==case['changed'] and c['changedSumBits']==16,'carry response')
        if d.key not in ['alu','adder']:
            piped=d.key in ['pipe','pipex','mx5']
            tags=['M_ALU','M_Result'] if piped else ['$t0']
            need(sorted(c['data'])==sorted(f'{k}[{n}]' for n in range(16,32) for k in tags),'carry D destinations')
            message+=' C16 差异到达'+(' EX/MEM 的 M_ALU 和 M_Result' if piped else ' $t0')+' 的高 16 位。'
    add('单网反相',message)

def check_transient(d,g,add):
    """Verify evidence from ngspice and the independent placed-netlist reader."""
    import csv
    key=d.key; rows=[]; total=0; weak=0; floating=0; wave_samples=0
    adder=key=='adder'
    states=4 if adder else 54
    pins=33 if adder else 11
    for corner,vdd,temp,rc in [('tt',1.8,25,'nom'),('ss',1.6,100,'max'),('ff',1.95,-40,'min')]:
        path=d.out/'pex'/corner
        q=load(path/'verified.json')
        w=load(EVIDENCE/(key+'.'+corner+'.transient.json'))
        s=q['summary'];counts=s['samples']
        need(q['key']==w['key']==key and q['corner']==w['corner']==corner and q['result']==w['result']=='PASS','wrong PEX run')
        need((q['vdd'],q['temperature'],q['rc'],q['loadFf'],q['rampPs'])==(vdd,temp,rc,25,120),'corner/loads')
        need(q['devices']==g['transistors'] and q['gds']==w['gds']==g['gds'] and w['atlas']==g['atlasSha'],'extraction provenance')
        need(q['trace']==w['trace'] and q['steps']==w['samples']>100 and w['steps']==states,'playback timeline')
        same(NATIVE/'Silicon'/(key+'.'+corner+'.pex.gz'),w['trace'])
        need(set(q['inputs'])=={str((d.out/p).relative_to(ASIC)) for p in (d.name+'.gds',d.name+'.spice','routed.v','timing/'+rc+'.spef.gz')},'PEX files')
        need(set(q['files'])=={'macro.cir','analysis.log','bindings.json','readings.csv','diffusion.csv'},'measurement files')
        need(set(q['libraries'])=={str(SPICE),str(PDK/'libs.tech/ngspice/sky130.lib.spice')},'library inputs')
        for name,h in q['inputs'].items():same(ASIC/name,h)
        for name,h in q['libraries'].items():same(name,h)
        for name,h in q['files'].items():same(path/name,h)
        pairs=load(path/'bindings.json')
        need(all(q[k]==val for k,val in pairs['summary'].items()) and q['logic']==len(pairs['instances']),'PEX bindings')
        need(len(pairs['spefOwner'])==len(pairs['spefNodes']) and q['Cc']>0 and q['Cg']>0 and q['R']>0,'incomplete RC')
        need(counts['spef']==states*len(pairs['spefNodes']) and counts['output']==states*pins and
             min(counts['gate'],counts['strongDiffusion'])>0 and not s['wrong'] and s['minHigh']>=.8*vdd and s['maxLow']<=.2*vdd,'logic rails')
        with (path/'readings.csv').open() as fd:
            seen=set()
            for row in csv.DictReader(fd):
                pair=int(row['index']),row['port']
                value=float(row['measured_V'])
                need(0<=pair[0]<states and pair not in seen and row['logic'] in ('0','1') and
                    (value<=.2*vdd if row['logic']=='0' else value>=.8*vdd),'external pin voltage')
                seen.add(pair)
            need(len(seen)==states*pins and len({name for _,name in seen})==pins,'output samples')
        with (path/'diffusion.csv').open() as fd:
            diff=list(csv.DictReader(fd))
        need(len(diff)==w['limited']+w['floating'] and sum(r['classification']=='floating' for r in diff)==s['floatingExcluded']==w['floating']
            and sum(r['classification']=='pass-limited' for r in diff)==s['passLimited']==w['limited']
            and sum(r['outside20_80']=='1' for r in diff)==s['passOutsideRails']==w['outside']
            and sum(r['opposite50']=='1' for r in diff)==s['passOppositeHalf']==w['midpoint'],'internal voltages')
        need(w['portChecks']==states*q['ports'] and w['transistors']==states*g['logicMos'] and w['nodes']>0,'switch checks')
        need(w['crossings']==sum(len(z['carry']) for z in s['edges'])==(63 if adder else 0),'50% crossings')
        if adder:
            need([z['rise'] for z in s['edges']]==[True,False],'directions')
            for edge in s['edges']:
                last=edge['time']
                for i,c in enumerate(edge['carry']):
                    need(c['bit']==i and c['time']>last and abs(c['delay']+edge['time']-c['time'])<=.0002
                         and pairs['instances'][c['instance']]['signals']['X']==c['node'],'physical carry order')
                    last=c['time']
            rows.append(f"{corner.upper()} {s['edges'][0]['carry'][-1]['delay']/1000:.3f} ns")
        total+=sum(counts.values());weak+=w['limited'];floating+=w['floating'];wave_samples+=q['steps']
    add('提取后瞬态',f"实际版图 {g['transistors']:,} 个 MOS，信号线分布 RC 和耦合电容。TT、SS、FF 共 {wave_samples:,} 个时刻，{total:,} 次稳态电压检查。供电理想化。")
    if rows:add('进位延迟','从 B₀ 到 C₃₁ 的 50% 上升时间差，'+'，'.join(rows)+'。另核对至 C₃₂ 的下降沿。')
    add('内部扩散区',f"{weak:,} 次弱传输、{floating:,} 次悬浮单列。只对端口、互连、控制栅和全强度驱动节点要求 20% / 80% 门限。",'范围')

def check_addu(d,g,timing,add):
    doc=load(ASIC.parent/'verification/adder'/(d.key+'.json'))
    need(doc['result']=='PASS' and doc['id']==d.key and doc['gds']==g['gds'] and doc['atlas']==g['atlasSha'] and
         doc['index']==timing['index'] and 'addu  $t0, $t1, $t2' in doc['program'],'different carry trace')
    need(len(doc['details'])==10 and {x['corner'] for x in doc['details']}=={'delta'}|{v['id'] for v in timing['corners']},'missing carry corners')
    total=0;wires={}
    for t in doc['details']:
        need(t['unit']==('stage' if t['corner']=='delta' else 'ps') and t['causalGates']>0 and t['maxDepth']>0,'untraced corner')
        seen=set()
        for row in t['rows']:
            i=row['bit'];s=row['signal']
            need(0<=i<32 and s in ('sum','carry_out') and (s,i) not in seen,'bad adder signal')
            seen.add((s,i))
            need(row['instance'] and row['net'] and wires.setdefault((s,i),(row['instance'],row['net']))==(row['instance'],row['net']),'unstable net mapping')
            prev=row['Input'];ts=-1;group=-1
            for e in row['Changes']:
                need(e['Time']>=ts and e['Group']>group and e['From']==prev and e['To']==1-prev,'event sequence')
                ts=e['Time'];group=e['Group'];prev=e['To'];total+=1
            need(prev==row['Final']==int((i==31)==(s=='sum')),'0x7fffffff + 1')
            if s=='carry_out' and i<31:need(row['Used'],'unused carry')
        need(seen=={('sum',i) for i in range(32)}|{('carry_out',i) for i in range(32 if d.key=='adder' else 31)},'carry net set')
    need(total==doc['changes'] and total>0,'adder transitions')
    add('addu 事件',f"0x7FFFFFFF 加 1 得 0x80000000。{len(wires)} 条可观测和位与进位信号，9 组 SDF 与 δ 合计检查 {total:,} 次翻转及来源。")

def check_external(d,g,add):
    k=d.key
    pipe=k in ('pipex','mx5')
    bench=BENCH/'inputs';cases=load(bench/'programs.json')
    counts=dict(programs=len(cases),commits=sum(t['retired'] for t in cases),RAM=1024*len(cases),
                cycles=sum(t['cycles'][pipe] for t in cases),accesses=sum(t['accesses'] for t in cases))
    traps=sum(len(t['exceptions']) for t in cases)
    if k in SOC_IDS:counts['traps']=traps
    p=load(EVIDENCE/(k+'.pins.json'))
    same(bench/'soc.hex',p['vector'])
    need(p['result']=='PASS' and p['gds']==g['gds'] and p['samples']==counts['cycles'],'input schedule or clock count')
    words=(bench/'commits.hex').read_text().lower().split()
    need(len(words)==36*counts['commits'] and len(cases)>=6 and traps>0,'empty external event test')
    for v in VIEWS:
        tag='pins_'+v
        p=load(d.out/(tag+'.json'))
        need(p['result']=='PASS' and p['view']==v and p['design']==d.name and p['counts']==counts,'pin suite '+tag)
        for src,h in p['inputs'].items():same(ASIC/src,h)
        for name,h in p['outputs'].items():same(d.out/(tag+'_'+name),h)
        path=d.rtl if v=='rtl' else d.out/(v+'.v')
        for src in [path,bench/'soc.hex',bench/'commits.hex',bench/'programs.json']+([d.src/'probes.json'] if k in SOC_IDS else []):
            need(str(src.relative_to(ASIC)) in p['inputs'],'unbound schedule '+tag)
        need(set(p['outputs'])=={'inputs.sv','test.log','retired.log'}|({'probe.vh'} if k in SOC_IDS else set()),'missing pin trial artifact')
        log=(d.out/(tag+'_test.log')).read_text().splitlines()[0]
        need(log.startswith('PASS ') and all(f'{a}={n}' in log for a,n in counts.items()),'wrong successful log')
        need((d.out/(tag+'_retired.log')).read_text().lower().split()==words,'retirement mismatch in '+tag)
    add('外部引脚',f"同时中断、掩码和总线等待等 {len(cases)} 组，核对 {counts['cycles']} 拍、{traps} 次异常或中断、{counts['commits']} 次提交。RTL、映射和布线后三种视图一致。")

def inline_check(out,v,graph):
    record=load(out/'binding.json')
    need(record['result']=='PASS' and record['raw']==v['files']['extracted.spice'] and
         record['ready']==v['files']['inline.spice'] and record['arguments']>=record['nets']>=record['external'] and
         record['external']==load(out/'design.json')['signals']+2 and record['instances']==sum(record['coverage'].values())
         and record['terminals']>record['instances'],'incomplete binding of hierarchical SPICE')
    source=out.parent/'origin/verified.json'
    ref=load(source)
    need(record['groundTruth']==digest(source) and record['instances']==ref['calls'] and
         record['terminals']==ref['pins'] and record['nets']+record['local']==graph['nets']+ref['unused'] and
         (record['nets']==graph['nets'] or (record['nets']==record['external']==record['arguments']
          and record['identicalPins'] and record['sourceSpice']==ref['spice'])),'core extraction boundary')

def check_probe(d,g,add):
    out=d.out/'probe'
    need((out/'verified.json').is_file(),'missing probe verification '+d.key)
    v=load(out/'verified.json')
    same(EVIDENCE/(d.key+'.probe.json'),sha(out/'verified.json'))
    same(NATIVE/'Silicon'/(d.key+'.probe.json'),v['index'])
    same(out/(v['top']+'.gds'),v['probe'])
    need(v['result']=='PASS' and v['key']==d.key and v['core']==g['gds'] and v['nets']==g['nets'],'wrong probe version')
    need(set(v['hashes'])=={'design.json','continuity.json','klayout.json','magic.json','lvs.json'},'incomplete probe checks')
    for file,h in v['hashes'].items():same(out/file,h)
    a=load(out/'continuity.json')
    need(a['result']=='PASS' and a['probe']==v['probe'] and a['core']==g['gds'] and a['identicalHierarchy'] and
         a['identicalMasks'] and a['connected']==g['nets'] and a['conflicts']==a['unbridged']==a['unseeded']==0,'probe geometry')
    same(ASIC/'tools/metal_graph.cpp',a['metal']);same(ASIC/'tools/probe_graph.py',a['script'])
    same(d.out/'ports.json',a['ports'])
    plan=load(out/'design.json')
    same(PDK/'libs.ref/sky130_fd_io/gds/sky130_ef_io__bare_pad.gds',plan['source'])
    need(plan['atlas']==g['atlasSha'] and plan['probe']==v['probe'] and plan['gds']==g['gds'],'probe design')
    for name in ['magic','klayout','lvs']:
        record=load(out/(name+'.json'))
        need(record['tool']==name and record['probe']==v['probe'] and record['core']==g['gds'] and
             record['result']=='PASS' and record['violations']==0 and record['files'],'probe check failed '+name)
        if name=='lvs' and record.get('positional'):
            same(ASIC/'tools/probe_inline.py',record['script'])
            inline_check(out,record,g)
        else:same(ASIC/'tools/probe_drc.py',record['script'])
        for file,h in record['files'].items():same(out/file,h)
        for src,h in record['libraries'].items():same(Path(src),h)
    r=load(EVIDENCE/(d.key+'.probe-ui.json'))
    need(r['result']=='PASS' and r['atlas']==g['atlasSha'] and r['probe']==v['probe'] and r['signals']==v['signals']
         and r['shapes']==v['outerShapes'] and r['pads']==v['pads'] and r['vias']==170*v['pads'],'interactive pad mapping')
    add('无源探针版',f"{v['signals']} 个信号和 {v['supply']} 个供电焊盘。另做 Magic、KLayout DRC 与晶体管 LVS。按坐标核对 {v['outerShapes']:,} 个新增金属或通孔图形和所有接入网络。")
    folder=d.out/'carrier';pkg=load(folder/'geometry.json')
    same(EVIDENCE/(d.key+'.carrier.json'),sha(folder/'geometry.json'))
    same(NATIVE/'Silicon'/(d.key+'.carrier.json'),pkg['index'])
    need(pkg['schema']==1 and pkg['key']==d.key and pkg['result']=='PASS' and pkg['branches']==pkg['pads']==v['pads']==r['lands'] and
         pkg['gds']==v['core']==g['gds'] and pkg['probe']==v['probe'] and pkg['source']==v['index'] and
         pkg['carrier']==r['carrier']==pkg['hashes'][d.name+'_lga.gds'] and pkg['index']==r['carrierIndex'] and
         pkg['signals']==v['signals'] and r['rejected']==2 and pkg['pinLimitReview']==(v['pads']>256) and
         set(pkg['tools'])=={'carrier.py','carrier_check.py'} and set(pkg['hashes'])=={d.name+'_lga.gds','lands.csv','bonds.csv','layers.json'},
         'LGA geometry or crossed bond control')
    for file,h in pkg['tools'].items():same(ASIC/'tools'/file,h)
    for file,h in pkg['hashes'].items():same(folder/file,h)
    extra='超过参考指南 256 根常规数量，需专项装配评审。' if pkg['pinLimitReview'] else ''
    add('定制载板几何',f"逐一反查 {v['pads']} 个 76/20 开口至 LGA 触点。载板边长 {pkg['side']/1e6:.2f} mm。两项交换起点的负例均被拒绝。"+extra)
    add('封装范围','载板 GDS 与键合曲线为独立的几何设计，未经过装配厂认证。线径、弧高、裸片厚度与触点尺寸均为设计值。无电气、材料和机械可靠性签核。','范围')
    h=v.get('diodeBoundary')
    if h:
        same(HD/'spice/sky130_fd_sc_hd.spice',h['pdkSpice'])
        need(h['areaNm2']==434700 and h['perimeterNm']==2640 and h['contacts']==4,'antenna geometry')
    note='天线二极管边界另有 1 项警告，已比对工艺库、接点和结区几何。' if h else ''
    add('提取提醒',f"Magic 对去耦单元的短接源漏给出 {v['decapWarnings']} 项警告。逐一检查源漏与电源连接。"+note,'说明')
    add('外圈范围','焊盘版本无 I/O 驱动、键合和静电保护。上面的静态时序和 SDF 针对原核心，未计入外圈负载。','范围')

@lru_cache(None)
def switch_audit():
    import gzip
    here=RUNS/'library'
    sr=load(EVIDENCE/'switch-faults.json')
    vectors=here/'cuts.json.gz'
    for path,name in [(vectors,'reference'),(here/'cells.json','cells'),
                      (NATIVE/'Layout/SwitchSurvey.cs','solver'),(NATIVE/'Checks/CutChecks.cs','harness')]:
        same(path,sr[name])
    gold=json.loads(gzip.decompress(vectors.read_bytes()))
    same(ASIC/'tools/fault_vectors.py',gold['script'])
    same(SPICE,gold['spice'])
    need(sr['result']==gold['result']=='PASS' and gold['cells']==sr['cells']
         and len(gold['masters'])==sr['masters'] and sr['nodes']>sr['checks']==gold['tests']>0
         and sr['vectors']==gold['vectors'] and all(sr[k]==gold['counts'][k] for k in
            ('conflict','multiple','absent','visible')),'open/bridge sweep mismatch')
    return sr,gold,load(here/'cells.json')['masters']

def check_rc(d,g,add):
    s=load(d.out/'spef.json')
    need(s['schema']==1 and s['result']=='PASS' and s['key']==d.key and s['design']==d.name and s['gds']==g['gds'] and
         s['atlas']==g['atlasSha'] and s['nets']==g['nets'] and s['outputLoad']==25,'SPEF version binding')
    same(NATIVE/'Silicon'/(d.key+'.rc'),s['index'])
    same(ASIC/'tools/spef_index.py',s['script']);same(d.out/'course.sdc',s['sdc'])
    r=load(EVIDENCE/(d.key+'.rc.json'))
    same(NATIVE/'Layout/Hardwired.cs',r['constants'])
    same(NATIVE/'Layout/RcAtlas.cs',r['solver']);same(NATIVE/'Checks/RcChecks.cs',r['harness'])
    need(r['key']==d.key and r['result']=='PASS' and r['atlas']==s['atlas'] and r['rc']==s['index'] and
         0<=r['constantCount']<s['nets']-2,'RC atlas has changed')
    targets=set()
    if r['carry']:
        path=ASIC.parent/'verification/adder'/(d.key+'.json')
        same(path,r['carry'])
        targets={q['net'] for q in load(path)['details'][0]['rows'] if q['bit']==15 and q['signal']=='carry_out'}
        need(len(targets)==1,'missing carry 16 trace')
    lookup={a['rc']:a for a in r['stats']};variants={v['rc'] for v in s['variants']}
    need(lookup.keys()==variants=={'nom','min','max'} and len(s['variants'])==len(r['stats'])==3,'RC corners')
    cells={t['id'] for t in s['liberty']}
    need(cells==set(PVT) and len(s['liberty'])==3,'pin corners')
    for lib in s['liberty']:same(HD/'lib'/(CELL+lib['id']+'.lib'),lib['sha'])
    for v in s['variants']:
        name=v['rc'];same(d.out/'timing'/(name+'.spef.gz'),v['sha'])
        x=lookup[name]
        need(x['nodes']==v['nodes']==x['nets']+v['resistors'] and x['resistors']==v['resistors']
             and x['coupling']==v['coupling'] and x['pins']==v['terminals'] and x['nets']==s['nets']-2
             and x['maxError']<=1e-7 and x['nchecks']==6*x['resistors'],'Elmore residual '+name)
    here=d.out/'rc-check'
    ng=load(here/'audit.json');wv=load(here/'wave.json');play=load(EVIDENCE/(d.key+'.rc-ui.json'))
    same(ASIC/'tools/rc_spice.py',ng['script']);same(EVIDENCE/(d.key+'.rc.json'),ng['native'])
    same(ASIC/'tools/rc_wave.py',wv['script']);same(here/'audit.json',wv['audit'])
    same(EVIDENCE/(d.key+'.rc-wave.gz'),wv['index'])
    same(NATIVE/'Layout/RcWave.cs',play['solver']);same(NATIVE/'Checks/WaveChecks.cs',play['harness'])
    runs=ng['experiments']
    need(ng['result']==play['result']=='PASS' and play['atlas']==g['atlasSha'] and wv['key']==play['key']==d.key and
         ng['index']==wv['rc']==play['rc']==s['index'] and play['index']==wv['index'] and wv['samples'] and
         len(runs)==len(wv['samples'])==len(r['tests'])==play['trials']>=18 and
         sum(z['samples'] for z in runs)==play['points'],'RC experiment vectors')
    need(ng['bound']==.001 and ng['maxRelativeError']==max(z['fractionalError'] for z in runs)<.001,'ngspice vs RC moment')
    allcorners=set(product(variants,cells,[True,False]))
    for reason in ['max-moment']+(['addu.C16'] if targets else []):
        need({(z['rc'],z['pvt'],z['rise']) for z in r['tests'] if z['temporal']==reason}==allcorners,'RC scenario '+reason)
    for z,t,w in zip(runs,r['tests'],wv['samples']):
        need(z['reference']==t and t['constant']==-1 and (t['temporal']=='max-moment' or t['net'] in targets),'RC receiver selection')
        need(t['momentFs']==w['moment']>0 and abs(z['firstMomentFs']/t['momentFs']-1)<.001 and
             w['integral']==z['firstMomentFs'] and w['mid']==z['halfHeightFs'] and w['count']==z['samples']
             and w['purpose']==t['temporal'] and w['net']==t['netId'] and w['tag']==z['tag']
             and all(w[k]==t[k] for k in ['rc','pvt','rise','drive','sink']),'RC waveform identity')
        need(set(z['files'])=={z['tag']+suffix for suffix in ('.cir','.log','.dat.gz')} and
             w['source']==z['files'][z['tag']+'.dat.gz'],'RC experiment archive')
        for f,h in z['files'].items():same(here/f,h)
    n=sum(z['nchecks'] for z in r['stats'])
    add('互连寄生参数',f"{s['nets']-2:,} 条信号网，三档 SPEF 和三组 Liberty，分上升及下降。核对 {n:,} 个节点的一阶矩方程，含接收引脚负载。")
    add('局部 RC 实验',f"按原始 SPEF 独立搭建 {len(runs)} 次 ngspice 实验，重读 {play['points']:,} 个样点。积分与一阶矩偏差均小于 0.1%。理想源、邻线静止，不是全片延时。")
    high_f=max(z['fixedFanout'] for z in r['stats']);high_c=max(z['fixedHighC'] for z in r['stats'])
    active_f=max(z['possibleFanout'] for z in r['stats']);active_c=max(z['possibleHighC'] for z in r['stats'])
    if high_f+high_c+active_f+active_c:
        add('额外负载统计',f"{r['constantCount']:,} 条网经组合传播证实为常量。按原始接收端数大于 12、静止邻线总容超过 200 fF，常量中分别最多 {high_f}、{high_c} 条，其他信号中 {active_f}、{active_c} 条。此统计独立于 STA 计数。",'说明')

def check_routes(d,g,add):
    r=load(EVIDENCE/(d.key+'.routes.json'))
    f=NATIVE/'Silicon'/(d.key+'.probe.json')
    same(NATIVE/'Silicon'/(d.key+'.ports.json'),r['ports'])
    source=NATIVE/'Layout/Conductor.cs'
    same(source,r['solver']);same(NATIVE/'Checks/ConductorChecks.cs',r['harness'])
    need(r['result']=='PASS' and r['key']==d.key and r['atlas']==g['atlasSha'] and
         r['portsSeen']==load(d.out/'ports.json')['signals'] and
         r['networks']==g['nets']-2 and r['masks']==sum(r['visits']) and
         sum(r['hist'])==r['pins']==r['samples']+r['local']+r['networks'] and
         r['pathTiles']>=r['samples']>0 and r['edges']>=r['masks']-r['local']-r['networks'] and
         0<r['top']<=g['routingRectangles'],'conductor witness mismatch')
    need(r['probe']==(sha(f) if f.exists() else '') and r['pads']==(r['portsSeen'] if f.exists() else 0),'routing boundary')
    add('电极连通',f"逐网核对 {r['networks']:,} 条信号网，另验 {r['local']:,} 种单元朝向与内部节点组合。合计 {r['samples']:,} 条端点间物理路径，含 {r['pads']} 个信号焊盘。供电网由全片检查单独覆盖。")

def check_local_switch(d,g,add):
    sr,gold,lib=switch_audit()
    need(sr['layouts'][d.key]==g['gds'] and gold['spice']==g['spice'],'fault sweep refers to other PDK or layout')
    chosen=[k for k in g['masters'] if lib[k]['mos']]
    tests=0
    for k in chosen:
        samples=gold['masters'][k];devices={t['id'] for t in lib[k]['mos']}
        need(len(samples)==len(lib[k]['states']) and all(x['sample']==i and set(x['cuts'])==devices
             and all(len(a)==2 for a in x['cuts'].values()) for i,x in enumerate(samples)),'incomplete MOS cuts '+k)
        tests+=len(samples)*len(devices)*2
    add('单管干预',f'本片 {len(chosen)} 类含 MOS 的单元，按库类型核对 {tests:,} 次逐管断开或导通。独立比较固定栅极下的连通区与所有自洽静态解。')
    add('开关实验范围','相同结构按类型复用。实验保持单元外部输入，允许悬空、冲突、无解或多解。未模拟电荷存储与故障后续时序。','范围')

@lru_cache(None)
def walk_audit():
    r=load(EVIDENCE/'walks.json')
    sources={p.relative_to(NATIVE).as_posix() for p in (NATIVE/'Engine').glob('*.cs')}
    need(set(r['sources'])==sources|{'Checks/WalkChecks.cs','Models/cpu.json','Models/pipe.json','Models/lru.json'},'instruction walk source set')
    for key,value in r['sources'].items():same(NATIVE/key,value)
    need(r['status']=='PASS' and r['profiles']==4 and r['edges']==r['instructions']+r['isolated']
         and r['buses']>=r['stages']>=r['edges'] and min(r[k] for k in
          ('addu','commits','holds','flushed','faults','isolated'))>0,'instruction walk coverage')
    return r

def check_origin(d,g,p,add):
    folder=d.out/'origin'
    proof=load(folder/'verified.json')
    r=load(EVIDENCE/(d.key+'.origin.json'))
    need(proof['status']==r['result']=='PASS' and proof['schema']==1 and proof['extraction']==p['extraction'] and
         proof['instances']==g['instances'] and proof['nets']==g['nets'] and proof['mos']==g['transistors'] and
         proof['gds']==g['gds'] and proof['atlas']==g['atlasSha'] and proof['key']==d.key and
         all(proof[k]==r[k] for k in ['gds','atlas','key','index','spice','mos']),'Magic anchors')
    same(NATIVE/'Silicon'/(d.key+'.magic.gz'),proof['index'])
    same(d.out/(d.name+'.spice'),proof['spice'])
    same(ASIC/'tools/magic_trace.py',proof['reader']);same(ASIC/'tools/sky_cells.py',proof['sky'])
    need(set(r['files'])=={'Layout/MagicTrace.cs','Checks/MagicChecks.cs','Layout/Die.cs'},'Native Magic source list')
    for src,value in r['files'].items():same(NATIVE/src,value)
    masters={k:v for k,v in g['masters'].items() if not k.startswith(('fill_','tap'))}
    need(set(proof['inputs'])=={CELL+key+'.ext' for key in masters}|{'placements.txt.gz'},'extraction files')
    for k,v in proof['inputs'].items():same(folder/k,v)
    need(0<=proof['parallel']==r['Parallel']<=proof['mos'] and proof['calls']==r['Calls']==sum(masters.values()) and
         proof['pins']==r['Pins']>0 and proof['diodes']==masters.get('diode_2',0) and
         proof['resistors']==2*sum(v for k,v in masters.items() if k.startswith('conb')) and r['roundtrips']>0,'netlist identity')
    add('器件定位',f"按 Magic .ext 的坐标及实例方向核对 {proof['mos']:,} 个沟道。桌面程序复读原始 SPICE，检查 {proof['calls']:,} 个实例、{proof['pins']:,} 个端子。")
    if proof['parallel']:
        add('名称边界',f"{proof['parallel']:,} 个沟道属于并联等价组。各沟道有独立物理坐标，SPICE 名称显示全部同端点、同尺寸的候选。",'范围')

def cold_boot(d,g,add):
    r=load(EVIDENCE/(d.key+'.cold.json'))
    serial=2048 if d.key in SYSTEM_IDS+SOC_IDS else 0 if d.key in ('cache','bank') else 1024
    need(set(r['files'])=={'Layout/ClockDie.cs','Layout/Die.cs','Checks/ColdChecks.cs'},'serial playback dependencies')
    for key,value in r['files'].items():same(NATIVE/key,value)
    need(r['result']=='PASS' and r['key']==d.key and r['atlas']==g['atlasSha'] and
        r['seeds']==2 and r['pulses']==serial and r['checks']==2*serial*(serial+1) and
        r['compared']==2*serial**2 and r['ff']==load(d.out/'synthesis.json')['storage'] and
        (r['cone']>0)==(serial>0),'physical cold boot')
    if serial:
        add('串行装载',f"从物理连线恢复 {serial:,} 级移位顺序，穷举各级移入与保持选择。两种初态共核对 {r['checks']:,} 个历史位次，未移入的位显示为未知。")
    else:
        add('上电清零',f"从置一状态经实际复位网络清零 {r['ff']:,} 个触发器。逐个检查时钟与异步清零的极性和独立性。")
    key='cache' if d.key=='bank' else d.key
    record=load(EVIDENCE/(key+'.boot.json'))
    sources={p.relative_to(NATIVE).as_posix() for p in (NATIVE/'Engine').glob('*.cs')}
    files=sources|{'Layout/ClockBoard.cs','Layout/ClockDie.cs','Layout/Die.cs','Layout/PhysicalState.cs',
                 'Layout/Blueprint.cs','Models/cpu.json','Models/pipe.json','Models/lru.json','Checks/BoardChecks.cs'}
    need(set(record['files'])==files,'independent board coverage dependencies')
    for src,value in record['files'].items():same(NATIVE/src,value)
    flat=key in SOC_IDS
    need(set(record['layouts'])==({key} if flat else {key,'cache','bank'}),'board sockets')
    total=0
    for part,value in record['layouts'].items():
        same(NATIVE/'Silicon'/(part+'.die.gz'),value)
        total+=load(RUNS/part/'synthesis.json')['storage']*(4 if part=='bank' else 1)
    need(record['result']=='PASS' and record['key']==key and record['flat']==flat and
        record['layouts'][d.key]==g['atlasSha'] and record['storage']==total and record['serial']==serial and
        record['loaded']==record['cold']*serial**2 and record['mutation'] and record['back']>=record['cold']>0 and
        record['samples']>=total*record['clocks'] and record['checks']>=record['samples'] and
        min(record[k] for k in ['ops','frames','clocks','transitions'])>0 and
        (record['submits']>0)==(key!='cache'),'independent physical executor')
    need(record.get('eliminated')==98304+1024*flat,'unselected RAM partition')
    private=record.get('privateRead')
    if key=='mx1':
        need(private and len(set(private['addr']))==5 and private['steps']==private['reverse']==8
             and private['held']==4 and private['high']==private['low']==31 and private['blocked']==7,'detached private DM proof')
        add('私有 DM 隔离','原图的 5 位读地址保持仅在教学图中更新。核对字选择与 32 个选通器，正逆各 8 拍、含 4 拍等待，故意修改的 7 个输入均在采样前拦截。')
    else:need(private is None,'unexpected detached storage')
    label='独立整片' if flat else '独立 Cache 与主存' if key=='cache' else '分片互连'
    add(label,f"{total:,} 个物理触发器，{record['cold']} 次上电、{record['clocks']:,} 拍和 {record['back']} 次回退。核对 {record['checks']:,} 位次。故意改变一个 Q，在上升沿前拦截。")
    add('计算边界','网表按端口独立求值，由物理 D 端决定下一状态。零延迟二值模式使用组合单元静态真值表，时序单元按边沿更新。','范围')

def check_scope(d,g,timing,add):
    k=d.key
    if k=='basics':return # Independent voltage workstation, no mapped teaching state.
    s=load(EVIDENCE/(k+'.scope.json'))
    need(s['key']==k and s['result']=='PASS' and s['gds']==g['gds'],'scope revision')
    need([r['corner'] for r in s['models']]==['delta']+[c['id'] for c in timing['corners']],'scope coverage')
    need(s['verified']==sum(r['signals'] for r in s['models']) and s['probes']==sum(r['probes'] for r in s['models'])
         and all(r['probes']>0 and r['signals']>=r['probes']*r['samples'] and r['groups']>0 and
             1<r['samples']<=r['groups']+1 for r in s['models']),'scope samples')
    need(set(s['files'])=={'Layout/EdgeScope.cs','Layout/Propagation.cs','Layout/TimedPropagation.cs','Checks/ScopeTests.cs',
                            'Silicon/'+k+'.delay.gz','Silicon/'+k+'.die.gz'},'scope sources')
    for f,h in s['files'].items():same(NATIVE/f,h)
    add('数字示波器',f"一个真实采样区间，δ 和九种 SDF 条件，抽取 {s['probes']:,} 段器件历史。将 {s['verified']:,} 个波形读数与独立跳转至相应事件时的网络、引脚和数字开关解核对。")
    if k=='cpu':
        q=load(EVIDENCE/'scope-roundtrip.json')
        need(q['result']=='PASS' and q['gds']==g['gds'] and q['gate']==q['driver']+q['gap'] and
             q['nets']==g['nets'] and q['driverFlips']>0 and q['localFlips']>0 and q['gap']>0,'VCD samples')
        names={Path(f).name for f in q['files']}
        need(len(q['files'])==7 and names=={'addu-all.vcd','addu-scope.vcd','addu-scope.csv','addu-wave.json',
             'vcd_verify.py','EdgeScope.cs','EdgeView.cs'},'VCD ledger')
        for f,h in q['files'].items():same(ASIC.parent/f,h)
        add('VCD 回读',f"PyVCD {q['pyvcd']} 独立读取 {q['nets']:,} 条网线的初末值，核对 {q['driverFlips']:,} 次驱动变化及事件顺序。T{q['device']} 的栅极比驱动端晚 {q['gap']} ps 更新。")

def qualification(d):
    p,g=check_layout(d)
    syn=load(d.out/'synthesis.json')
    for path,k in [(d.rtl,'rtl'),(SRC/'primitives.v','primitives'),(SRC/'sky130_map.v','techmap'),(TT,'liberty'),
                   (d.out/'mapped.v','verilog')]:same(path,syn[k])
    rows=[]
    def add(name,text,status='PASS'):rows.append(dict(name=name,detail=text,status=status))
    audit=load(d.out/'clock-audit.json')
    need(audit['result']=='PASS' and audit['design']==d.name and audit['period']==p['period'] and audit['gds']==p['gds'],'stale clock audit')
    need(set(audit['corners'])==set(p['timing']),'clock coverage')
    for key,c in audit['corners'].items():
        need((syn['storage']>0)==c['physicalPort']==c['propagated'],'inconsistent clock mode')
        for file,want in c['files'].items():same(d.out/'reports/clocks'/(key+'.'+file),want)
    verify_paths(d,g,add)
    check_properties(d,add)
    if d.key in ('corex','mx1'):
        from irq_audit import verify as verify_eco
        verify_eco(d,g,add)
        if d.key=='mx1':
            from met3_regression import verify as verify_notch
            verify_notch(d,g,add)
    if d.key in SYSTEM_IDS+SOC_IDS:check_epc(d,g,add)
    if d.key in SOC_IDS:verify_bridge(d,g,add)
    if syn['storage']:
        verify_tree(d,g,add)
        lo=min(c['riseMinNs'] for c in audit['corners'].values())
        hi=max(c['riseMaxNs'] for c in audit['corners'].values())
        add('时钟传播',f'九组条件均核对实际时钟源、传播约束、路径和端点到达时间。上升沿插入延迟跨角范围 {lo:.4f}–{hi:.4f} ns。')
        if any(c['inconsistentStockReportHeader'] for c in audit['corners'].values()):
            add('报告勘误','原始 LibreLane 3.1.1 的 clock.rpt 表头把传播标志写入了虚拟时钟字段。按 resolved.sdc、unpropagated.rpt 和实际路径交叉核对。','说明')
    else:add('组合时序','使用虚拟时钟作为输入与输出约束参考。这个组合模块没有时钟端口。')
    trace=None
    if d.key in JOINED:
        trace=load(d.src/'trace.json')
        same(NATIVE/'Checks'/(d.key+'.trace.gz'),trace['captureSha'])
        need(trace['sha256']==g['logisimSha'],'circuit SHA')
    if d.key in CLASSROOM:
        for v in VIEWS:check_sim(d,v,trace)
    if d.key in SYSTEM_IDS+SOC_IDS:
        cases=load(BENCH/'extended/programs.json')
        refs=[check_linked(v,False,True) for v in VIEWS]
        need(len(set(r['single']['commits'] for r in refs))==1,'system CPU simulations disagree')
        baseline=refs[0];traps=sum(len(p['exceptions']) for p in cases)
        key=d.key if d.key in SYSTEM_IDS else SYSTEM_IDS[SOC_IDS.index(d.key)]
        java,rtl=check_sheet(key)
        add('系统扩展图',f"Logisim 2.7.1 只接收边界输入。{java['gates']:,} 个门及寄存器逐拍比较。连入原核的 RTL 与同组输入及门输出核对 {rtl['bits']:,} 位次。")
        add('验证边界','扩展图由硬件连接导出，原课程图独立保存。七个扩展区以外的电路不在这张图内。整机另用独立指令模型和两条提交序列作功能对照。','范围')
        add('指令级比对',f"按独立参考模型运行 {len(cases)} 个程序。每种核 {baseline['retirements']} 次提交、{traps} 次异常或中断，逐条核对寄存器，末态核对 {baseline['wordsPerCPU']:,} 个主存字。")
        if d.key in SOC_IDS:
            results=[check_full_chip(d,v) for v in VIEWS]
            need(len(set(r['reference'] for r in results))==1,'chip retirements disagree')
            add('整片 Icarus',f"未外挂行为存储器。RTL、映射和布线网表各完成 {results[0]['cycles']:,} 拍，通过片内触发器探针验证 31 个可写寄存器及全部主存。")
        else:
            for v in VIEWS:
                need(check_linked(v,True,True)['single']['commits']==baseline['single']['commits'],'structural bank mismatch')
            add('整机 Icarus','RTL、映射与布线网表各接通 LRU 及四个存储体，逐拍核对 33 组信号，并与行为主存结果比较。')
    elif trace:
        add('Logisim 与 RTL',f"{trace['frames']} 帧，{trace['known']:,} 个已知位一致。未定或不参与的 {trace['excluded']:,} 个位次不计入。")
        add('门级仿真',f"映射后、布线后各核对 {trace['knownPorts']:,} 个 Logisim 端口已知位。")
    else:
        add('Icarus',UNITS[d.key]+'。RTL、映射后、布线后分别复测。')
    a=check_proof(d,'mapped',syn);b=check_proof(d,'routed',syn)
    need(all(a[k]==b[k] for k in ['primaryInputs','primaryOutputs','stateBits','clockPins','asyncResetBits']),'different proof interfaces')
    if d.key in SOC_IDS:
        need('reports/sta-edition.json' in p['hashes'] and all(('reports/'+corner+'.clock-latency.rpt.gz') in p['hashes'] for corner in p['timing']),'clock insertion delay report')
        add('时钟报告','整片记录所有时钟端点的延迟范围。单独的寄存器对偏斜枚举未运行。传播时钟、全路径建立与保持、违例计数仍保留。','范围')
    add('Yosys SAT',f"映射及布线两次证明。{b['primaryInputs']:,} 输入、{b['primaryOutputs']:,} 输出、{b['stateBits']:,} 个状态位。任意前态及二值输入，比较下一状态、时钟与复位。")
    check_interfaces(d,g,b,add)
    if d.key in SYSTEM_IDS+SOC_IDS:check_external(d,g,add)
    add('DRC 与 XOR','最终 GDS 的 KLayout、Magic 规则检查均为零违规，两套导出版图的掩模异或差异为零。布线器的 DRC 计数对应布线阶段，后续局部改线另查最终版图。')
    add('GDS 与 SPICE',f"从实际 GDS 提取后经 Netgen LVS。跨层检查 {g['nets']:,} 条网，无短路、分裂、悬空通孔或未关联导体。")
    add('STA · 9 角',f"周期 {p['period']:g} ns，最差建立 {p['setup']:+.4f} ns、保持 {p['hold']:+.4f} ns。OpenSTA 报告的转换时间、电容、扇出违规均为零。")
    n,probes=cell_trials(g)
    add('ngspice',f"本版图 {n} 类有输出的标准单元，TT、SS、FF 共 {probes:,} 个稳定采样点。输入斜坡 120 ps，输出负载 8 fF。")
    if d.key in ('basics','adder'):check_transient(d,g,add)
    if d.key!='basics':check_difference(d,g,add)
    hardware={}
    timing=load(d.out/'delays.json')
    need(timing['gds']==g['gds'] and timing['atlas']==g['atlasSha'] and len(timing['corners'])==9,'stale SDF')
    same(NATIVE/'Silicon'/(d.key+'.delay.gz'),timing['index'])
    for tt in timing['corners']:same(d.out/'timing'/(tt['id']+'.sdf.gz'),tt['sha256'])
    if d.key in SYSTEM_IDS+SOC_IDS+['adder','alu','cpu','pipe']:check_addu(d,g,timing,add)
    if d.key!='basics':
        if d.key in ['cpu','pipe']+SYSTEM_IDS+SOC_IDS:
            raw={}
            check_live(d.key,g,add,export=raw)
            verify_static(d.key,g,add)
            seq=verify_reach(d.key,g,add,raw=raw)
            replay=load(EVIDENCE/(d.key+'.reach-play.json'))
            need(replay['result']=='PASS' and replay['atlas']==g['atlasSha'] and replay['gds']==g['gds'] and
                 replay['key']==d.key and replay['devices']==seq['reached'] and replay['excluded']==len(seq['excluded']),
                 'sequential reach replay')
            traceinfo=load(EVIDENCE/(d.key+'.reach.json'))
            ids={r['Trial'] for r in traceinfo['Witnesses']}
            need(replay['samples']==len(ids)==len(replay['programs']) and set(replay['programs'])==ids and
                 replay['moments']>=len(ids)*25,'unreplayed sequential programs')
            files=replay['files']
            need(set(files)=={'Layout/ReachTimeline.cs','Layout/ReachReview.cs','Checks/ReachTests.cs',
                 'Evidence/'+d.key+'.reach-check.json'},'sequential replay provenance')
            for filename,h in files.items():same(NATIVE/filename,h)
            add('按沿定位',f"复位后从头运行 {len(ids)} 组新增命中程序，并跨时钟沿跳转复算 {replay['moments']:,} 个窗口样本。F4 可查看复位实验和端口输入。")
            del raw
        else:check_live(d.key,g,add)
        w=load(EVIDENCE/(d.key+'.sdf.json'))
        need(w['index']==timing['index'] and w['gds']==g['gds'] and w['result']=='PASS' and
             len(w['corners'])==9 and all(v['traces']>0 for v in w['corners']),'SDF replay not verified')
        check_transients(d,g,timing,w,add)
        add('SDF 回放',f"9 组提取数据，{sum(v['traces'] for v in w['corners']):,} 次数字回放。驱动端、接收引脚倒退及重放终值均与稳态吻合。中间事件为时序估计。")
    if d.key in JOINED:
        tests=[check_linked(v) for v in VIEWS]
        need(len(set(q['single']['commits'] for q in tests))==1,'simulation levels disagree')
        s=tests[-1]
        add('双核提交对照',f"三个视图各执行 {s['programs']} 个程序。两套核各提交 {s['retirements']:,} 条，逐次核对寄存器及存储效果，并检查每套 {s['wordsPerCPU']:,} 个内存字。")
        jobs={'cpu':['Single.Linked','Single.Original'],'pipe':['Pipeline.Linked','Pipeline.Original'],
              'cache':['Single.Linked','Pipeline.Linked','Cache.Linked']}[d.key]
        for job in jobs:
            label,route=job.split('.')
            v=load(EVIDENCE/(d.key+'.'+job+'.physical.json'))
            need(v['result']=='PASS' and v['gds']==g['gds'] and v['atlas']==g['atlasSha'] and
                 v['mos']==g['transistors'] and v['epochs']>0 and v['mode']==label and v['route']==route,'desktop replay '+job)
            hardware[job]=v
            add({'Single':'单周期','Pipeline':'流水线','Cache':'独立'}[label]+(' · 联机' if route=='Linked' else ' · 原 DM'),
                f"{v['epochs']:,} 个状态，{v['stateChecks']+v['outputChecks']:,} 次逐位比对。{v['observedBoth']:,} / {v['mos']:,} 个 MOS 在样本中出现过两种开关状态。")
    elif d.key in SYSTEM_IDS+SOC_IDS:
        mode='Single' if d.key in ('corex','mx1') else 'Pipeline'
        job=mode+'.Linked'
        z=load(EVIDENCE/(d.key+'.'+job+'.physical.json'))
        need(z['gds']==g['gds'] and z['atlas']==g['atlasSha'] and z['result']=='PASS' and z['mos']==g['transistors'],'system playback')
        hardware[job]=z
        add('桌面联动',f"{z['epochs']:,} 个状态，{z['stateChecks']+z['outputChecks']:,} 次逐位比对。{z['observedBoth']:,} / {z['mos']:,} 个 MOS 在样本中经历过两种开关状态。")
    elif d.key in ['grf','alu','adder']:
        z=load(EVIDENCE/(d.key+'.Single.Linked.physical.json'))
        need(z['gds']==g['gds'] and z['atlas']==g['atlasSha'] and z['result']=='PASS','cut macro mismatch')
        hardware['Single.Linked']=z
        add('单周期联动',f"{z['epochs']} 个状态，{z['stateChecks']+z['outputChecks']:,} 次逐位比对。{z['observedBoth']:,} / {z['mos']:,} 个 MOS 在样本中出现过两种开关状态。")
    elif d.key=='bank':
        for mode,bank in product(['Single','Pipeline','Cache'],range(4)):
            job=mode+'.Linked.B'+str(bank)
            z=load(EVIDENCE/('bank.'+job+'.physical.json'))
            need(z['gds']==g['gds'] and z['atlas']==g['atlasSha'] and z['result']=='PASS' and z['bank']==bank,'bank mismatch')
            hardware[job]=z
        add('存储体联动',f"4 个逻辑存储体共用此版图。三种运行模式累计 {sum(z['epochs'] for z in hardware.values()):,} 个状态。")
        ss=[check_linked(v,True) for v in VIEWS]
        need(all(s['single']['commits']==check_linked(v)['single']['commits'] for v,s in zip(VIEWS,ss)),'physical RAM changed program')
        add('主存整机替换',f"替换行为级 RAM，三种电路视图的双核提交结果相同，每次通过真实读端口核对 {ss[0]['wordsPerCPU']:,} 个字。")
    if d.key in SYSTEM_IDS+SOC_IDS:check_stress(d,add)
    if d.key in ('basics','adder'):leaves(add)
    from physical_lesson_audit import verify as verify_desktop
    verify_desktop(d,g,b['stateBits'],add)
    check_origin(d,g,p,add)
    check_scope(d,g,timing,add)
    if d.key in ('cpu','pipe',*SYSTEM_IDS,*SOC_IDS):check_slice(d,g,timing,add,same)
    if d.key in (*JOINED,*SYSTEM_IDS,*SOC_IDS,'bank'):cold_boot(d,g,add)
    check_probe(d,g,add)
    check_local_switch(d,g,add)
    check_routes(d,g,add)
    check_rc(d,g,add)
    if d.key in (*JOINED,*SYSTEM_IDS,*SOC_IDS):
        w=walk_audit()
        add('指令追踪',f"桌面逻辑全套共 {w['instructions']} 条动态指令、{w['isolated']} 次独立 Cache 请求，核对 {w['buses']:,} 组信号。含 {w['holds']} 个重复阶段、{w['flushed']} 次冲刷和 {w['faults']} 次异常。")
    add('覆盖边界','逐器件连接已核对。未穷举所有执行序列，未对全芯片做晶体管瞬态或实硅测试。','范围')
    return dict(design=d.name,key=d.key,topic=TITLES[d.key],status='PASS',items=rows,gds=g['gds'],atlas=g['atlasSha'],delay=timing['index'],
        rtl=g['rtlSha'],logisim=g['logisimSha'],properties=sha(EVIDENCE/(d.key+'.contracts.json')),
        simulations=hardware,period=p['period'],setup=p['setup'],hold=p['hold'],
        instances=g['instances'],mos=g['transistors'],decap=g['decapMos'],area=p['widthArea'],width=g['width'],height=g['height'],
        nets=g['nets'],storage=b['stateBits'],generation=p['physical'],extraction=p['extraction'],
        timingNote='时钟与接口采用 course.sdc。输入最短 2.50 ns、最长为周期的 15%，输出负载 25 fF。TT、SS、FF 分别配三档提取 RC。组合电路采用虚拟时钟。该约束属于本模块，不代表整机频率。')

def main():
    ap=argparse.ArgumentParser()
    ap.add_argument('designs',nargs='*',metavar='KEY')
    args=ap.parse_args()
    reports={}
    for key in args.designs or IDS:
        d=Design(key)
        r=qualification(d)
        reports[key]=r
        save(EVIDENCE/(key+'.validation.json'),r)
        print('PASS',key,r['generation'],r['mos'],'MOS,',len(r['items'])-1,'checks',flush=True)
    if set(IDS)==reports.keys():
        save(ASIC/'runs/qualification.json',dict(reports=reports,isa=sha(ASIC/'isa.json'),
            tools={p.name:sha(p) for p in sorted((ASIC/'tools').iterdir()) if p.suffix in ('.py','.tcl','.cpp')},
            readme='Scope is per design. These tests are not a fabrication qualification.'))

if __name__=='__main__':main()

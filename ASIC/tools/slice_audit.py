"""Join the adder's dynamic traces to the running core, its metal and transistor netlists.
A passing report requires the actual interventions, not just a claimed bit count."""
from foundation import *
from itertools import combinations
import re

CASES={'tt':('nom_tt_025C_1v80',1.8,25),'ss':('max_ss_100C_1v60',1.6,100),'ff':('min_ff_n40C_1v95',1.95,-40)}
NATIVE=ASIC.parent/'Native'
EV=NATIVE/'Evidence'
SIL=NATIVE/'Silicon'

def check_slice(d,g,timing,add,same):
    def ok(value,label):
        if not value:raise ValueError(f'{d.key} adder experiment: {label}')
    def verify(where,manifest,required):
        ok(set(manifest)==set(required),'manifest '+str(where))
        for f,hashcode in manifest.items():same(where/f,hashcode)

    key=d.key
    root=d.out/'slice'
    q=load(root/'stimulus.json')
    piped=key in ('pipe','pipex','mx5')
    ok(q['result']=='PASS' and q['key']==key and q['gds']==g['gds'] and q['atlas']==g['atlasSha'] and
       q['delay']==timing['index'] and q['flat']==(key in SOC_IDS),'stimulus revision')
    same(SIL/(key+'.magic.gz'),q['origin'])
    verify(NATIVE,q['files'],('Checks/AdderSlice.cs','Layout/CarryTrace.cs','Layout/TimedPropagation.cs',
                                'Layout/Propagation.cs','Layout/DelayAtlas.cs'))
    ok(q['words']==[0x3c097fff,0x3529ffff,0x240a0001,0x012a4021,0xac080000,0x8c100000]+([0]*58 if key in SYSTEM_IDS+SOC_IDS else []) and q['op']==0x012a4021 and
       (q['clock'],q['submitted'])==((6,8) if piped else (4,4)),'input program and writeback')
    cells={c['Name']:c for c in q['cells']}
    watch=q['watches']
    ok(len(cells)==len(q['cells']) and len(cells)>=157 and {c['bit'] for c in cells.values() if c['bit']>=0}==set(range(32)) and
       all(c['bit']>=0 or (c['bit']==c['local']==-1 and 'buf' in c['master'] and c['pins']['A']!=c['pins']['X'] and
           q['signals'][c['pins']['A']]==q['signals'][c['pins']['X']]) for c in cells.values()) and
       set(watch)==({'S'+str(i) for i in range(32)}|{'C'+str(i) for i in range(1,32)}) and
       sum(watch[f'S{i}']['final']<<i for i in range(32))==0x80000000 and
       all(watch[f'C{i}']['final']==1 for i in range(1,32)),'adder outputs')
    ok(set(q['events'])==CASES.keys(),'corner coverage')
    source=q['events']['tt']['inputs']
    groups={}
    for name,w in source.items():
        if len(w)==1 or w[0][1]!=w[-1][1]:continue
        gate,pin=name.split(':')
        ok(len(w)==3 and w[0][1]!=w[1][1] and pin=='B','operand pulse identity')
        groups.setdefault(cells[gate]['bit'],set()).add(name)
    ok(set(groups)==({0,5,14} if piped else {5,14}) and all(len(t)==2 for t in groups.values()),'pulse coverage')
    cuts={'no'+'-'.join(map(str,b)):b for n in range(1,len(groups)+1) for b in combinations(sorted(groups,reverse=True),n)}
    ok({p.parent.name for p in root.glob('*/verified.json')}==CASES.keys()|cuts.keys(),'missing corner or intervention')
    hashes={t['id']:t['sha256'] for t in timing['corners']}
    control=load(root/'tt/verified.json')
    lines=(root/'tt/slice.cir').read_text().splitlines()
    baseline=load(root/'tt/readings.json')['watched']
    bindings=load(root/'tt/bindings.json')
    changes=[];observations=0;disagreements=[];tx_trials=0
    for run in [*CASES,*cuts]:
        out=root/run
        corner='tt' if run in cuts else run
        pvt,vdd,temp=CASES[corner];rc=pvt.split('_',1)[0]
        event=q['events'][corner]
        a=load(out/'verified.json');b=load(EV/(key+'.'+run+'.slice.json'))
        ok(a['result']==b['result']=='PASS' and a['gds']==b['gds']==q['gds'] and a['atlas']==b['atlas']==q['atlas']
           and a['key']==b['key']==key and b['corner']==corner and b['variant']==run and
           a['samples']==b['samples']>1000 and a['trace']==b['trace'] and len(a['raw'])==64,'revision '+run)
        suffix=corner+('.'+run if run in cuts else '')
        same(SIL/(key+'.'+suffix+'.slice.gz'),a['trace'])
        verify(NATIVE,b['files'],['Layout/SliceInfo.cs','Layout/ExtractedTrace.cs','Checks/SliceReplay.cs'])
        base=control if run in cuts else a
        if run not in cuts:
            same(root/'stimulus.json',a['input'])
            verify(ASIC/'tools',a['source'],['addu_spice.py','extracted_spice.py','magic_trace.py','rc_spice.py','channels.py','sky_cells.py'])
            verify(out,a['files'],['analysis.log','readings.json','bindings.json','slice.cir'])
            same(PDK/'libs.tech/ngspice/sky130.lib.spice',a['library'])
            same(HD/'lib'/(CELL+pvt.split('_',1)[1]+'.lib'),a['liberty'])
            same(d.out/'timing'/(rc+'.spef.gz'),a['spef'])
            meta=load(out/'bindings.json')
            ok(all(a[k]==v for k,v in meta['meta'].items()) and set(meta['view'])==cells.keys() and
                all(meta['view'][n]['magic']==c['magic'] and meta['view'][n]['master']==c['master'] and
                    meta['view'][n]['bit']==c['bit'] for n,c in cells.items()),'Magic transistor bindings')
            deck=(out/'slice.cir').read_text()
            ok(a['corner']==corner and a['rc']==rc and a['vdd']==vdd and a['temp']==temp and
               a['ramp']==120 and a['origin']==q['origin'] and a['delay']==q['delay'] and a['sdf']==event['Sha256']==hashes[pvt]
               and a['drivers']==a['cells']==len(cells) and a['portCount']==len(event['inputs'])==128 and
               a['mos']==len(re.findall(r'^X\d+_',deck,re.M))>1000 and min(a['resistors'],a['coupled'],a['loads'])>0 and
               all(a[t]==q[t] for t in ['program','op','clock','submitted']),'extracted deck '+run)
        else:
            same(ASIC/'tools/pulse_control.py',a['source'])
            verify(out,a['files'],['analysis.log','readings.json','pulse.cir'])
            target=set.union(*(groups[j] for j in cuts[run]))
            ok(a['control']==control['trace'] and a['experiment']==run and tuple(a['bits'])==cuts[run] and
               target==a['edits'].keys() and a['reference']==control['files']['slice.cir'],'control revision')
            changed=(out/'pulse.cir').read_text().splitlines()
            indices={i for i,(x,y) in enumerate(zip(lines,changed,strict=True),1) if x!=y}
            ok(len(indices)==len(target) and indices=={t['index'] for t in a['edits'].values()},'different deck rows')
            for term,item in a['edits'].items():
                j=item['index']-1
                stem=f"Vb{sorted(source).index(term)} {bindings['nodes'][term]} 0 "
                ok(lines[j]==item['source'] and lines[j].startswith(stem+'PWL(') and item['original']==source[term] and
                   changed[j]==item['changed']==stem+str(source[term][0][1]*vdd),'intervention outside target '+term)
            changes.append(len(target))
        s=a['summary'];r=load(out/'readings.json')
        outputs=r['nets'];digi=event['digital']
        ok(s==r['summary'] and s['wrong']==0 and s['edges']==[] and s['minHigh']>=.8*vdd and s['maxLow']<=.2*vdd and
           s['samples']['boundary']==256 and s['samples']['output']==2*len(cells) and outputs.keys()==digi.keys() and
           r['watched']=={l:outputs[t['net']] for l,t in watch.items()},'settled voltages '+run)
        for net,w in outputs.items():
            transitions=w['analog']
            ok(w['digital']==digi[net][1:] and [w['initial'],w['final']]==q['signals'][net] and
               (transitions[-1][1] if transitions else w['initial'])==w['final'],'endpoints '+net)
        ok(b['stages']==32 and b['clock']==q['clock'] and b['wb']==q['submitted'] and b['transistors']==2*base['mos']
           and b['changed']==len(a.get('edits',{})) and b['largest']<=.2 and b['edges']==s['totalAnalog']==sum(len(o['analog']) for o in outputs.values())
           and b['weak']==s['passLimited'] and b['floating']==s['floatingExcluded'] and
           s['totalDigital']==sum(len(o['digital']) for o in outputs.values()) and
           s['differentCounts']==sum(len(o['analog'])!=len(o['digital']) for o in outputs.values()),'native replay '+run)
        if run in cuts:
            def rise(z):return next((t for t,level in z['analog'] if level),None)
            expected={}
            for name in ['C1','C6','C15','C16','C31','S31']:
                t,u=rise(baseline[name]),rise(r['watched'][name])
                if t is not None and u is not None:expected[name]=round(u-t,4)
            ok(a['deltaPs']==expected,'derived delay '+run)
        else:disagreements.append(str(s['differentCounts']))
        observations+=s['totalAnalog'];tx_trials+=b['transistors']
    add('片内 addu',f"EX 第 {q['clock']} 拍，写回第 {q['submitted']} 拍。{len(cells)} 个实际单元、{control['mos']:,} 管。3 个工艺角和 {len(cuts)} 组脉冲对照，读回 {observations:,} 个过半电源门限的事件，核对 {tx_trials:,} 个起止开关状态。")
    add('局部瞬态',f"输入按 SDF 时刻施加 120 ps 斜坡，内部使用提取 RC 和 MOS。外部邻线静止、负载近似。TT / SS / FF 与数字事件数不同的驱动网各 {' / '.join(disagreements)} 条。对照实验仅改动 {min(changes)}–{max(changes)} 处输入源。",'范围')

"""Tie STA, the routed archive and the desktop path traversal to one generation."""
from foundation import *
import path_checks
from stress_audit import N,EV,need,manifest
import gzip
def verify(d,g,add):
    k=d.key
    q=path_checks.check(d)
    r=load(EV/(k+'.sta-check.json'))
    names=['Checks/TimingPathTests.cs','Layout/TimingPaths.cs','Layout/ClockTree.cs','Layout/Conductor.cs','Layout/DelayAtlas.cs',
           'Layout/Die.cs','Layout/PortMap.cs',f'Silicon/{k}.ports.json',f'Silicon/{k}.delay.gz',f'Silicon/{k}.sta.gz']
    manifest(N,r['files'],names)
    need(r['result']==q['result']=='PASS' and k==q['key']==r['key'] and r['atlas']==g['atlasSha'] and
         r['gds']==q['gds']==g['gds'] and q['corners']==9 and r['files'][names[-1]]==q['sha'] and
         q['maxDifferencePs']<.2 and r['segments']==q['wires'] and
         q['sdfArcs']==r['segments']+r['gates'] and q['multi']==r['multi'] and
         abs(q['maxArcDeltaPs']-max(r['wireError'],r['arcError']))<.00001 and r['vias']>0,'STA witness')
    v=json.loads(gzip.decompress((N/names[-1]).read_bytes()))
    actual={(row['corner'],row['group'],row['late']):row for row in r['points']}
    need(q['paths']==r['paths']==len(actual)==len(r['points']),'path coverage')
    delta=0;clocks=0;flipped=0
    for group in v['groups']:
        for path in group['paths']:
            row=actual.pop((group['corner'],path['category'],path['late']))
            legs=[path['launch'],path['data'],path['capture']]
            need(path['start']==row['start'] and path['end']==row['end'] and
                 path['slack']==row['Slack'] and row['size']*2==sum(map(len,legs)),'path replay')
            clocks+=int(bool(legs[0]))+int(bool(legs[2]))
            for leg in legs:
                for n in leg:
                    if 'slots' not in n:continue
                    a=n['slots'][n['chosen']]
                    delta+=int(a[2 if path['late'] else 0]!=max(t[1] for t in n['slots']))
                    flipped+=int(a[0]>a[2])
    need(not actual and delta==r['differ'] and clocks==r['arrivals'] and flipped==r['reversed'],'SDF projection counts')
    add('静态路径',f"九角重算 {r['paths']} 条报告路径，复核 {r['segments']:,} 段真实互连和 {r['gates']:,} 次门延迟。全局裕量与原报告的最大差为 {q['maxDifferencePs']:.4f} ps。")
    add('SDF 核对',f"逐段比对原始早、晚分析值，最大差 {q['maxArcDeltaPs']:.4f} ps。{delta:,} 项与事件回放的中间值不同。静态路径不等于指令引起的翻转。")

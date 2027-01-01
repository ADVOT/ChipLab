"""Retain the rejected EXL branch as a physical counterexample, not a sign-off.
The two active-cell netlists must stay identical across the metal-only edit.
For both paths compare exact polygons, in database units, with a GDS crop.
"""
from irq_masks import *
from pathlib import Path
import argparse

RULE_NM=300
FILES=['route.json','irq-eco.json','drc.magic.rpt']
def summary(old,new,first,second,report):
    need(old['region']==new['region'] and old['router']==new['router'] and old['layers']==new['layers']
         and old['box']==new['box'] and old['vias']==new['vias']==6 and
         old['length']==new['length'] and old['nodes'][0]==new['nodes'][0] and
         old['nodes'][-1]==new['nodes'][-1],'branch endpoints')
    need(first['before']==second['before'] and first['pins']==second['pins'] and
         first['otherDEF']==second['otherDEF'] and first['after']['def']!=second['after']['def'] and
         all(first['after'][k]==second['after'][k] for k in ('nl','pnl')),'logical ECO changed')
    need(first['files']['route.json']==digest(report.parent/'route.json') and
         'Metal3 spacing' in report.read_text() and '(met3.2)' in report.read_text(),'missing counterexample')
    measurements=[]
    for r in (old,new):
        masks=shapes(r['lines'])
        notch=list(masks[5].notch_check(400).each())
        need(len(notch)==1,'expected a single jog on M3')
        edge=notch[0]
        measurements.append(dict(distanceNm=edge.distance(),
          edgePairs=[[line.p1.x,line.p1.y,line.p2.x,line.p2.y] for line in (edge.first,edge.second)],
          errorsAtRule=masks[5].notch_check(RULE_NM).count()))
    need(measurements[0]['errorsAtRule']==1 and measurements[0]['distanceNm']<RULE_NM and
         measurements[1]['errorsAtRule']==0 and measurements[1]['distanceNm']>=RULE_NM,'no DRC improvement')
    touched=[i for i,(src,dst) in enumerate(zip(shapes(old['lines']),shapes(new['lines']))) if not (src^dst).is_empty()]
    need(touched==[3,4,5] and old['length']==114095,'unexpected mask delta')
    return dict(rule='met3.2',mask=[70,20],requiredNm=RULE_NM,before=measurements[0],after=measurements[1],
        viaCount=old['vias'],branchNm=old['length'],masksChanged=[old['layers'][i] for i in touched],
        head=old['head'],signal=old['after'],avoid=new['options'],units='nm')

def compare(r,gds,expected):
    sc=clip(gds,r['box'],'chiplab_mx1')
    for i,(scene,base,delta) in enumerate(zip(sc,expected['scene'],r['masks'],strict=True)):
        rebuilt=(region(base)-region(delta['loss']))+region(delta['gain'])
        need((scene^rebuilt).is_empty(),('GDS does not match route',gds,i))
    return [flatten(s) for s in sc]

def archive(d,folder,rejected):
    out=d.out/'m3-counterexample'
    out.mkdir(exist_ok=True)
    for name in FILES:d.stash(folder/name,'m3-counterexample/'+name)
    old=load(out/'route.json')
    crop=compare(old,rejected,load(d.out/'irq-region.json'))
    save(out/'rejected.json',dict(gds=digest(rejected),box=old['box'],layers=old['layers'],
        files={n:digest(out/n) for n in FILES},m3=crop[5]))
    print('Rejected route identified in previous GDS',flush=True)

def evaluate(d,gds):
    out=d.out/'m3-counterexample'
    meta=load(out/'rejected.json');old=load(out/'route.json')
    e=load(d.out/'irq-eco.json');p=load(d.out/'irq-route.json')
    need(meta['files']=={n:digest(out/n) for n in FILES} and old['box']==meta['box']
            and old['layers']==meta['layers'] and e['files']['route.json']==digest(d.out/'irq-route.json'),'inputs changed')
    m=summary(old,p,load(out/'irq-eco.json'),e,out/'drc.magic.rpt')
    rg=load(d.out/'irq-region.json')
    need(p['region']==digest(d.out/'irq-region.json'),'GDS region')
    delta=old['masks'][5]
    need((region(meta['m3'])^((region(rg['scene'][5])-region(delta['loss']))+region(delta['gain']))).is_empty(),
         'rejected crop not supported by route')
    if gds:compare(p,gds,rg)
    return dict(**m,key='mx1',previous=meta['gds'],gds=digest(gds) if gds else None,
      counterexample=digest(out/'rejected.json'),source=digest(__file__),eco=digest(d.out/'irq-eco.json'),
      priorRects=old['masks'][5]['gain'],currentRects=p['masks'][5]['gain'],
      scope='Single branch within the recorded eightMask GDS window. This test does not replace full DRC or LVS.')

def verify(d,g,add):
    q=evaluate(d,d.out/(d.name+'.gds'))
    need(q['gds']==g['gds'] and q==load(d.out/'met3-repair.json')==load(ASIC.parent/'Native/Silicon/mx1.notch.json'),
            'unbound M3 experiment')
    add('金属间距反例',f"同一分支的 M3 凹口从 {q['before']['distanceNm']} nm 扩到 {q['after']['distanceNm']} nm。门级网表、带电源的网表、线长与通孔数不变。")

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('--source',type=Path,help='archive of the rejected route')
    ap.add_argument('--rejected',type=Path,help='GDS rejected by Magic')
    ap.add_argument('--gds',type=Path,help='corrected GDS')
    a=ap.parse_args();d=Design('mx1')
    if a.source:archive(d,a.source,a.rejected)
    v=evaluate(d,a.gds)
    if a.gds:
        save(d.out/'met3-repair.json',v)
        save(ASIC.parent/'Native/Silicon/mx1.notch.json',v)
    print('M3 clearance',v['before']['distanceNm'],'->',v['after']['distanceNm'],'nm; corrected GDS checked:',bool(a.gds))

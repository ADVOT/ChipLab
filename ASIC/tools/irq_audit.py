"""Re-read every changed mask and link the bit-level EXL regression to GDS."""
from irq_masks import *
from bridge_audit import signals
from pathlib import Path
import mmap
HERE=Path(__file__).parent
SILICON=ASIC.parent/'Native'/'Silicon'
def check_delta(d,gds):
    obs=d.out
    e=load(obs/'irq-eco.json');p=load(obs/'irq-route.json');r=load(obs/'irq-region.json')
    need(e['result']=='PASS' and not e['upstreamDRC'] and not e['remainingAntenna'] and
        e['mapped']==digest(obs/'mapped.v') and e['sourceGds']==r['gds'] and
        e['before']['def']==r['beforeDef'] and e['key']==d.key,'mismatched route stage')
    for name,h in e['files'].items():need(digest(obs/('irq-'+name))==h,name)
    for name,h in e['tools'].items():need(digest(HERE/name)==h,name)
    chk=(obs/'irq-irq.log').read_text()
    need('IRQ_ROUTE_COMPLETE'in chk and 'Found 0 net violations.'in chk and 'Found 0 pin violations.'in chk and
         not (obs/'irq-irq.rpt').stat().st_size,'antenna post-check')
    name,drv,old,start,end,_=CHIP[d.key]
    need(e['pins']==[dict(inst=name,pin='A',prior=old,next=NEW)] and
        p['region']==digest(obs/'irq-region.json') and p['patch']==digest(obs/'irq-irq.def') and
        p['driver']==drv and p['head']==name and p['after']==NEW and p['prior']==old and
        p['box']==r['box'] and p['layers']==r['layers']==list(map(list,LAYERS)),'stale data')
    window=clip(gds,p['box'],d.name);areas=[]
    for i,(layer,g,raw,want) in enumerate(zip(LAYERS,window,r['scene'],p['masks'],strict=True)):
        before=region(raw)
        gain=g-before;loss=before-g
        for observed,k0 in [(gain,'gain'),(loss,'loss')]:
            diff=observed^region(want[k0])
            need(diff.is_empty(),('wrong GDS delta',i,layer,k0,diff.bbox(),diff.area()))
        areas.append([gain.area(),loss.area()])
    vias=sum(1 for x in p['lines'] if '_PR'in x)
    need(vias==p['vias'] and not sum(areas[0]) and any(x[1]for x in areas),'unchanged contacts')
    for i in (2,4,6):
        area=22500 if i==2 else 40000
        n0=sum(1 for t in p['lines'] if t.endswith(f'M{i//2}M{i//2+1}_PR'))
        need(areas[i][0]==n0*area,('added cuts',i,n0,areas[i]))
    return dict(key=d.key,prior=r['gds'],gds=digest(gds),method='KLayout/GDSII',
            tool=digest(__file__),eco=digest(obs/'irq-eco.json'),name=name,driver=drv,old=old,new=NEW,
            box=p['box'],layers=p['layers'],changes=p['masks'],areas=areas,points=p['nodes'],
            vias=vias,branch=p['length'],beforeSha=e['before']['def'],afterSha=e['after']['def'])
def wires_same(d,newdef):
    with open(newdef,'rb') as f,mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ) as b:
        for n in (CHIP[d.key][2],NEW):
            need(fragment(b,n)[2]==(d.out/('irq-emitted-'+n+'.def')).read_text().rstrip(),'different DEF '+n)
    return signals(newdef)
def create(d,prior_gds):
    r=load(d.out/'irq-region.json')
    need(digest(prior_gds)==r['gds'] and all((g^region(b)).is_empty() for g,b in
         zip(clip(prior_gds,r['box'],d.name),r['scene'],strict=True)),'unaligned prior GDS')
    stage=d.root/'irq'
    run=d.root/'runs'/(d.root/'latest').read_text().strip()
    state=load(next(run.glob('*-klayout-streamout/state_out.json')))
    q=check_delta(d,state['gds'])
    need(q['afterSha']==digest(stage/'fixed.def'),'after DEF')
    route=wires_same(d,state['def'])
    need(route==signals(stage/'fixed.def'),'different signal NETS at fill')
    data=dict(q,result='PASS',revision=run.name,route=route)
    if d.key=='mx1':
        # This design received a separate M1/M2 antenna fix before the EXL change.
        # The common jumper audit re-extracts that other window and checks its
        # original fragment, coordinates, and full five-layer mask delta again.
        old=load(BASE/'before/ASIC/runs/mx1/bridge-mask.json')
        antenna=load(d.out/'bridge.json')
        need(old['gds']==q['prior'] and antenna['after']==load(d.out/'irq-eco.json')['before']
             and old['bridge']==digest(d.out/'bridge.json'),'route ancestry')
        updated=dict(old,revision=run.name,gds=q['gds'],route=route,exlStage=q['eco'])
        save(d.out/'bridge-mask.json',updated)
        save(SILICON/'mx1.jumper.json',updated,indent=None)
    save(d.out/'irq-mask.json',data)
    save(SILICON/(d.key+'.eco.json'),data,indent=None)
    print('PASS initial EXL GDS vs emitted DEF',d.key,'8 masks, nm² (+/-)',q['areas'],flush=True)
def verify(d,g,add):
    data=load(d.out/'irq-mask.json')
    base=d.out/d.name
    q=check_delta(d,base.with_suffix('.gds'))
    need(data==load(SILICON/(d.key+'.eco.json')) and data==dict(q,result='PASS',
        revision=load(d.out/'physical.json')['physical'],route=wires_same(d,base.with_suffix('.def')))
        and data['gds']==g['gds'],'physical revision')
    if d.key=='mx1':need(load(d.out/'bridge-mask.json')['exlStage']==q['eco'],'jumper link')
    add('EPC 改线',f"{q['name']}.A 从 {q['old']} 接到 {q['driver']}.X。新增 {q['branch']/1000:.3f} µm 分支和 {q['vias']} 个通孔。8 个局部掩膜与旧版的差集逐层核对，其余 DEF 字节一致。")
if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('key',choices=CHIP);ap.add_argument('--old-gds',type=Path)
    a=ap.parse_args();d=Design(a.key)
    if a.old_gds:create(d,a.old_gds)
    else:verify(d,load(d.out/'geometry.json'),print)

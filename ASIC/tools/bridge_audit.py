"""Check the physical metal added by the antenna repair at exact GDS coordinates.

The early stream may precede filler insertion. Compare clipped local mask sets,
not file bytes. Outside the reviewed windows compare the complete routed NETS
section across filler insertion and the prior ECO's isolation certificate.
"""
from foundation import *
from antenna_bridge import SPANS,fragment
import antenna_windows as pincheck
import argparse,mmap,re

MASKS=((67,44,9),(68,20,10),(68,44,11),(69,20,12),(69,44,13))
def need(q,why):
    if not q:raise ValueError('jumper check: '+str(why))

def signals(path):
    with open(path,'rb') as f,mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ) as b:
        m=re.search(rb'^NETS (\d+) ;',b,re.M)
        i=m.start();j=b.find(b'\nEND NETS',m.end())
        need(j>i,'missing NETS')
        return dict(nets=int(m[1]),size=j-i,sha=hashlib.sha256(memoryview(b)[i:j]).hexdigest())

def original(d):
    t=d.out/'bridge.json'
    q=load(t)
    need(q['top']==d.name and q['spans']==[list(s) for s in SPANS[d.key]] and
         q['unmodifiedOtherDEF'] and q['unmodifiedPoweredAndDigital'] and not q['antenna'] and
         not q['upstreamRouterViolations'],'bridge evidence')
    for f in ('nl','pnl'):need(q['before'][f]==q['after'][f],f)
    for file,h in q['files'].items():need(digest(d.out/file)==h,file)
    for file,h in q['tools'].items():need(digest(ASIC/'tools'/file)==h,file)
    src=d.out/'antenna-before.rpt'
    need(digest(src)==q['sourceReport'],'antenna analysis')
    log=(d.out/'bridge.log').read_text()
    need('ROUTE_BRIDGE_COMPLETE' in log and all('Found 0 '+x+' violations.' in log for x in ('pin','net'))
         and not (d.out/'bridge.rpt').stat().st_size,'antenna postcheck')
    fails=pincheck.violations(src)
    need(set(fails)=={s[0] for s in q['spans']},'prior violations')
    return q,fails

def extract(gds,boxes,top):
    import klayout.db as k
    options=k.LoadLayoutOptions();mapping=k.LayerMap()
    for i,(la,dt,_) in enumerate(MASKS):mapping.map(k.LayerInfo(la,dt),i)
    options.set_layer_map(mapping,False)
    l=k.Layout();l.read(str(gds),options)
    c=l.top_cell()
    need(l.dbu==.001 and c.name==top,'GDS units or top')
    def pieces(i,b):
        area=k.Region(c.begin_shapes_rec_touching(i,b))&k.Region(b)
        cells=area.merged().decompose_trapezoids_to_region()
        out=[]
        for p in cells.each():
            need(p.is_box(),'rectangular routing')
            s=p.bbox()
            out.append([MASKS[i][2],s.left,s.bottom,s.right,s.top])
        return sorted(out)
    return [[a for i in range(len(MASKS)) for a in pieces(i,k.Box(*b))] for b in boxes]

def compare(row):
    import klayout.db as k
    y=row['y'];s=row['left'];e=row['right']
    def region(src,z):
        out=k.Region()
        for layer,*box in row[src]:
            if layer==z:out.insert(k.Box(*box))
        return out
    old={z:region('original',z) for _,_,z in MASKS}
    new={z:region('repaired',z) for _,_,z in MASKS}
    target=k.Region(k.Box(s-300,y-70,e+300,y+70))
    need((target-old[10]).is_empty(),'missing continuous old M1')
    lower=k.Region();upper=k.Region();cut=k.Region()
    for x in [s,e]:
        lower.insert(k.Box(x-160,y-130,x+160,y+130))
        upper.insert(k.Box(x-130,y-160,x+130,y+160))
        cut.insert(k.Box(x-75,y-75,x+75,y+75))
    mid=k.Region(k.Box(s,y-70,e,y+70))
    need((old[11]&cut).is_empty() and (old[12]&(upper+mid)).is_empty(),'occupied repair window')
    exp={9:old[9],10:(old[10]-mid)+lower,11:old[11]+cut,12:old[12]+upper+mid,13:old[13]}
    for z in old:
        diff=exp[z].merged()^new[z].merged()
        need(diff.is_empty(),(row['net'],z,str(diff)[:125]))
    return dict(added=[(new[z]-old[z]).area() for z in old],removed=[(old[z]-new[z]).area() for z in old])

def create(d,before,run):
    q,fails=original(d)
    state=load(next(run.glob('*-klayout-streamout/state_out.json')))
    fixed=d.root/('bridge-'+before.parents[1].name)/'fixed.def'
    if not fixed.is_file():
        choices=[p for p in d.root.glob('bridge-*/fixed.def') if digest(p)==q['after']['def']]
        need(len(choices)==1,'corrected source DEF')
        fixed=choices[0]
    need(digest(fixed)==q['after']['def'],'wrong source')
    route=signals(fixed)
    need(route==signals(state['def']),'changed signal wires on fill')
    windows=[]
    for n,level,axis,y,_,_,s,e in q['spans']:
        need(level==1 and axis=='X','unexpected direction')
        windows.append(dict(net=n,**fails[n],y=y,left=s,right=e,box=[s-300,y-300,e+300,y+300]))
    for file,name in [(before,'original'),(state['gds'],'repaired')]:
        for w,polys in zip(windows,extract(file,[w['box'] for w in windows],d.name)):
            w[name]=polys
    for w in windows:w['delta']=compare(w)
    result=dict(key=d.key,revision=run.name,gds=digest(state['gds']),priorGds=digest(before),
                tool=digest(__file__),bridge=digest(d.out/'bridge.json'),route=route,
                windows=windows,vias=2*len(windows),masks=MASKS,result='PASS')
    save(d.out/'bridge-mask.json',result)
    save(ASIC.parent/'Native'/'Silicon'/(d.key+'.jumper.json'),result,indent=None)
    print('GDS jumpers',d.key,len(windows),route['nets'],[w['delta'] for w in windows],flush=True)

def certify(d,before,run,work):
    """Reparse from scratch, including on the subsequent MX1 EXL revision."""
    q,fails=original(d)
    state=load(next(run.glob('*-klayout-streamout/state_out.json')))
    data=load(d.out/'bridge-mask.json')
    need(data['key']==d.key and data['revision']==run.name and data['bridge']==digest(d.out/'bridge.json')
         and data['priorGds']==digest(before) and data['gds']==digest(state['gds'])
         and data['route']==signals(state['def']) and len(data['windows'])==len(fails),'physical inputs')
    if d.key=='mx1':
        eco=load(d.out/'irq-mask.json')
        need(eco['eco']==data['exlStage'] and eco['gds']==data['gds'] and eco['route']==data['route'],'EXL stage')
    windows=data['windows']
    for w,r in zip(windows,q['spans'],strict=True):
        need([w['net'],w['y'],w['left'],w['right']]==[r[0],r[3],r[6],r[7]],'span')
        w.update(fails[w['net']])
    data['audit']=pincheck.rerun(d,state,work,list(fails),signals)
    more=pincheck.details(d,data['audit'],data['route'],windows)
    for w in windows:w.update(more[w['net']])
    for file,name in [(before,'original'),(state['gds'],'repaired')]:
        polys=extract(file,[w['box'] for w in windows],d.name)
        for w,clip in zip(windows,polys,strict=True):need(clip==w[name],name+' '+w['net'])
    for w in windows:need(w['delta']==compare(w),'delta')
    data['tool']=digest(__file__)
    save(d.out/'bridge-mask.json',data)
    save(ASIC.parent/'Native'/'Silicon'/(d.key+'.jumper.json'),data,indent=None)
    print('PASS',d.key,'pin and layer pairs',[(w['pin'],w['prior'],w['post']) for w in windows],flush=True)

def check_bindings(d,g,data,add):
    root=ASIC.parent/'Native'
    path=root/'Evidence'/(d.key+'.jumper-check.json')
    public=load(path)
    need(public['key']==d.key and public['atlas']==g['atlasSha'] and public['gds']==g['gds'] and
        public['result']=='PASS' and len(public['paths'])==len(data['windows']),'desktop conductor')
    files=['Silicon/'+d.key+'.jumper.json','Layout/AntennaBridge.cs','Layout/Conductor.cs','Checks/JumperChecks.cs']
    need(public['files']=={f:digest(root/f) for f in files},'desktop inputs')
    seen=set()
    for rec,w in zip(public['paths'],data['windows'],strict=True):
        ids=rec['ids'];n=len(ids)
        need(rec['net']==w['net'] and rec['pin']==w['pin'] and n>=2 and len(set(ids))==n and
             not (seen&set(ids)) and all(0<i<=g['transistors'] for i in ids) and
             len(rec['types'])==len(rec['drivers'])==len(rec['traces'])==len(rec['spans'])==n and
             set(rec['types'])=={'NMOS','PMOS'} and min(rec['traces'])>=3 and set(rec['spans'])<={0,1,2} and
             all(title.endswith(('.D','.S'))for title in rec['drivers']) and
             rec['tiles']>5 and rec['cuts']==0 and rec['nets']==1 and rec['levels']==[0,1],w['net']+' MOS')
        seen.update(ids)
        need(len(rec['holes'])==2 and all(b['Width']==150 and b['Height']==150 and (b['X'],b['Y'])==(x,w['y'])
            for b,x in zip(rec['holes'],[w['left'],w['right']])),w['net']+' cuts')
    add('金属跳线定位',f"将局部 GDS 中的 {data['vias']} 个 V1 通孔逐个绑定到本版线网，核对 {len(seen)} 只栅极的驱动路径及邻近图形。天线检查是制造约束，不表示运行中发生翻转。")

def verify(d,g,add):
    q,fails=original(d)
    data=load(d.out/'bridge-mask.json')
    need(data==load(ASIC.parent/'Native'/'Silicon'/(d.key+'.jumper.json')),'desktop window')
    need(data['gds']==g['gds'] and data['result']=='PASS' and data['key']==d.key and
         data['revision']==load(d.out/'physical.json')['physical'] and
         data['bridge']==digest(d.out/'bridge.json') and data['tool']==digest(__file__) and
         data['masks']==list(map(list,MASKS)),'bridge data')
    final=d.out/(d.name+'.def')
    need(data['route']==signals(final) and len(data['windows'])*2==data['vias']==2*len(fails),'DEF after filler')
    # This re-check is intentionally independent of the cached GDS clip.
    rows=data['windows']
    details=pincheck.details(d,data['audit'],data['route'],rows)
    need(data['audit']['export']==digest(final) and len(rows)==len(fails),'post DEF')
    gds=extract(d.out/(d.name+'.gds'),[w['box'] for w in rows],d.name)
    with final.open('rb') as f,mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ) as b:
        original_def=(d.out/'bridge.def').read_bytes()
        for w,ref,shape in zip(rows,q['spans'],gds):
            n,_,_,y,_,_,s,e=ref
            need((n,y,s,e)==(w['net'],w['y'],w['left'],w['right']) and
                 w['box']==[s-300,y-300,e+300,y+300] and shape==w['repaired'] and
                 all(w[k]==v for k,v in (fails[n]|details[n]).items()),n)
            need(fragment(b,n)[2]==fragment(original_def,n)[2] and compare(w)==w['delta'],n+' geometry')
    check_bindings(d,g,data,add)
    add('天线侧壁比','逐引脚比对 OpenROAD 的 met1 侧壁面积比。'+'、'.join(f"{w['pin']} {w['prior']:.2f} → {w['post']:.2f}（上限 {w['newLimit']:g}）" for w in rows)+'。')
    add('金属跳线',f"修复 {len(rows)} 条 M1 天线违规，新增 {data['vias']} 个通孔。填充前后 {data['route']['nets']:,} 条信号网的 DEF 一致。逐窗核对 GDS 的 M1、V1、M2 及上下接触层。布线器计数取自改线前，改线后天线复检为零。")

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('key',choices=SOC_IDS);ap.add_argument('--before',type=Path)
    ap.add_argument('--certify',type=Path,help='scratch folder to recheck selected pins against final database')
    a=ap.parse_args();d=Design(a.key)
    if a.certify:
        if not a.before:ap.error('--certify needs --before')
        certify(d,a.before,d.root/'runs'/(d.root/'latest').read_text().strip(),a.certify)
    elif a.before:create(d,a.before,d.root/'runs'/(d.root/'latest').read_text().strip())
    else:verify(d,load(d.out/'geometry.json'),print)

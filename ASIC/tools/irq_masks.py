"""Read the old tape geometry in nm and isolate exactly two signal networks.

The GDS region is authoritative for obstacles. Derive the removed rectangles
from the existing routed DEF with dimensions checked against SKY130 HD TLEF.
The final GDS comparison repeats this calculation independently of the search.
"""
from foundation import *
from antenna_bridge import fragment
from entryhi_eco import need
import klayout.db as k
import re,argparse
# Width, height in half-nanometer-count units (= half extents in nm).
V={'L1M1_PR_MR':[(0,85,85),(1,145,115)],
   'M1M2_PR':[(1,160,130),(2,75,75),(3,130,160)],
   'M2M3_PR':[(3,140,185),(4,100,100),(5,165,165)],
   'M3M4_PR':[(5,190,160),(6,100,100),(7,165,165)]}
LAYERS=[(67,44),(68,20),(68,44),(69,20),(69,44),(70,20),(70,44),(71,20)]
CHIP={
 'corex':('U017522','U017438','net5376',(394165,798490),(367310,751230),
     ['met1 ( 393990 798490 ) ( 394165 * )','met1 ( 393990 798490 ) M1M2_PR']),
 'mx1':('U015360','U015276','n296448',(1588785,1845350),(1589070,1957890),
     ['met1 ( 1586770 1845350 ) ( 1588785 * )'])}
NEW='n299097'
def contact(x,y):return f'li1 ( {x} {y} ) L1M1_PR_MR'
def shapes(route):
    s=[k.Region() for _ in LAYERS]
    def rect(i,x,y,a,b):
        s[i].insert(k.Box(x,y,a,b))
    for r in route:
        g=re.fullmatch(r'(li1|met[1-4]) \( (\d+) (\d+) \) (.+)',r)
        need(g,('bad line',r))
        layer,x,y,z=g.groups();x=int(x);y=int(y)
        if z in V:
            for i,u,v in V[z]:rect(i,x-u,y-v,x+u,y+v)
        else:
            l=int(layer[3]);h=70 if l<=2 else 150
            _,a,b,_=z.split()
            a=x if a=='*' else int(a);b=y if b=='*' else int(b)
            need((x==a)^(y==b),'non-orthogonal')
            rect(l*2-1,min(x,a)-h,min(y,b)-h,max(x,a)+h,max(y,b)+h)
    return [a.merged() for a in s]
def flatten(reg):
    r=[]
    for p in reg.merged().decompose_trapezoids_to_region().each():
        need(p.is_box(),('not a box',p));b=p.bbox()
        r.append([b.left,b.bottom,b.right,b.top])
    return sorted(r)
def region(lst):
    s=k.Region()
    for p in lst:s.insert(k.Box(*p))
    return s.merged()
def clip(gds,box,top):
    opt=k.LoadLayoutOptions();ll=k.LayerMap()
    for i,(l,t) in enumerate(LAYERS):ll.map(k.LayerInfo(l,t),i)
    opt.set_layer_map(ll,False)
    l=k.Layout();l.read(str(gds),opt)
    c=l.top_cell();b=k.Box(*box)
    need(l.dbu==.001 and c.name==top,'GDS top')
    return [(k.Region(c.begin_shapes_rec_touching(i,b))&k.Region(b)).merged() for i in range(len(LAYERS))]
def wires(t):
    return [a.strip().removeprefix('+ ROUTED ').removeprefix('NEW ').removesuffix(';').strip() for a in t.splitlines()[1:]]
def check_lef():
    tlef=HD/'techlef/sky130_fd_sc_hd__nom.tlef'
    text=tlef.read_text()
    names=['mcon','met1','via','met2','via2','met3','via3','met4']
    for via,items in V.items():
        actual=text.split('\nVIA '+via+' ',1)[1].split('\nEND ',1)[0]
        for i,u,v in items:
            rec=actual.split('LAYER '+names[i]+' ;',1)[1].split(';',1)[0].split()
            need(rec[0]=='RECT' and [round(float(z)*1000)for z in rec[1:]]==[-u,-v,u,v],via)
    return digest(tlef)
def crop(d,state,gds):
    name,drive,prior,s,t,cut=CHIP[d.key]
    si=load(state)
    df=Path(si['def']).read_bytes()
    old,new=[fragment(df,n)[2]for n in (prior,NEW)]
    need(f'( {name} A )'in old and f'( {drive} X )'in new,'source names')
    wo,wn=wires(old),wires(new)
    cut=cut+[contact(*s)]
    for r in cut:need(wo.count(r)==1,'stale wire '+r)
    keep=[r for r in wo if r not in cut]
    need(contact(*t) in wn,'mux output')
    b=[min(s[0],t[0])-16400,min(s[1],t[1])-14200,max(s[0],t[0])+16400,max(s[1],t[1])+14200]
    scene=clip(gds,b,d.name)
    clean=[]
    for i,(g,p,q,r) in enumerate(zip(scene,shapes(wo),shapes(wn),shapes(keep))):
        need((((p+q)&k.Region(k.Box(*b)))-g).is_empty(),('DEF shapes do not match original GDS',i))
        clean.append(flatten((g-(p+q))+(r&k.Region(k.Box(*b)))))
    dst=d.root/'irq';dst.mkdir(exist_ok=True)
    data=dict(design=d.name,old=old,new=new,keep=keep,source=wn,cut=cut,box=b,scene=list(map(flatten,scene)),
        obstacles=clean,layers=LAYERS,gds=digest(gds),state=digest(state),path=str(state),
        beforeDef=digest(si['def']),viaShapes=check_lef(),reader=digest(__file__))
    save(dst/'region.json',data,indent=None)
    print('Isolated inverter and mux',d.key,[len(q) for q in clean],flush=True)
if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('key',choices=CHIP);ap.add_argument('state',type=Path);ap.add_argument('gds',type=Path)
    a=ap.parse_args();crop(Design(a.key),a.state,a.gds)

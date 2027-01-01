"""Constrained grid route for the retired EXL inverter. Only one new branch.

Use a closed GDS window, actual metal widths and via footprints, clearance to
foreign metal and same-mask cuts. No global rip-up, no placement changes.
This geometric search is not a DRC engine. Submit all successful candidates
to both DRC decks, antenna analysis and LVS before enabling the new data.
"""
from irq_masks import *
import numpy as np,heapq,bisect
SPACE=[None,140,170,140,200,300,200,300]
def grid(a,b,step,*stops):
    return sorted(set(range(((a+1900)//step+1)*step,b-1900,step))|set(stops))
def route(d,avoid=()):
    st=d.root/'irq'
    r=load(st/'region.json')
    need(r['reader']==digest(Path(__file__).with_name('irq_masks.py')),'reader')
    name,drive,prior,start,end,_=CHIP[d.key]
    a,b,c,e=r['box']
    xs=grid(a,c,230,start[0],end[0]);ys=grid(b,e,170,start[1],end[1])
    nx,ny=len(xs),len(ys)
    def free_set(items):
        m=np.ones((nx,ny),bool)
        for l,u,v in items:
            for x0,y0,x1,y1 in r['obstacles'][l]:
                h=SPACE[l]
                if min(x1-x0,y1-y0)>=3000:h=280 if l<5 else 400
                i=bisect.bisect_right(xs,x0-u-h);j=bisect.bisect_left(xs,x1+u+h)
                k=bisect.bisect_right(ys,y0-v-h);p=bisect.bisect_left(ys,y1+v+h)
                if i<j and k<p:m[i:j,k:p]=False
        return m
    free=[None]+[free_set([(i*2-1,70,70)if i<3 else(i*2-1,150,150)])for i in range(1,5)]
    up=[None]+[free_set(V[f'M{i}M{i+1}_PR'])for i in range(1,4)]
    # Existing source cuts may be joined by metal, not by another nearby cut.
    for l,reg in enumerate(shapes(r['source'])):
        if not l or l&1:continue
        f=up[l//2];gap=320 if l==2 else 400
        for x,y,z,w in flatten(reg):
            x=(x+z)//2;y=(y+w)//2
            f[bisect.bisect_right(xs,x-gap):bisect.bisect_left(xs,x+gap),
              bisect.bisect_right(ys,y-gap):bisect.bisect_left(ys,y+gap)]=False
    for l,x,y,z,w in avoid:
        free[l][bisect.bisect_left(xs,x):bisect.bisect_right(xs,z),
                bisect.bisect_left(ys,y):bisect.bisect_right(ys,w)]=False
    p=(xs.index(start[0]),ys.index(start[1]),1)
    goal=(xs.index(end[0]),ys.index(end[1]),2 if d.key=='corex' else 1)
    for i,j,l in (p,goal):need(free[l][i,j],('no pin access',i,j,l))
    def weight(i,j,l):
        return abs(xs[i]-end[0])+abs(ys[j]-end[1])+abs(l-goal[2])*1350
    prev={p:None};cost={p:0};axis={p:0};queued=[(weight(*p),0,p)]
    while queued:
        _,g,at=heapq.heappop(queued)
        if g!=cost[at]:continue
        if at==goal:break
        i,j,l=at
        def push(pos,step,dir0):
            t=g+step+(175 if axis[at] and dir0 and axis[at]!=dir0 else 0)
            if t<cost.get(pos,10**12):
                cost[pos]=t;prev[pos]=at;axis[pos]=dir0
                heapq.heappush(queued,(t+weight(*pos),t,pos))
        for dx,dy in ((1,0),(-1,0),(0,1),(0,-1)):
            u=i+dx;v=j+dy
            if not (0<=u<nx and 0<=v<ny and free[l][u,v]):continue
            dist=abs(xs[u]-xs[i])+abs(ys[v]-ys[j])
            direct=bool(dx)==(l%2==1)
            # Prefer the ordinary SKY130 routing track and long uninterrupted
            # metal. Deviations on the manufacturing grid are still legal.
            track=[0,ys[v]%340==170,xs[u]%460==230,ys[v]%680==340,xs[u]%920==460][l]
            penalty=0 if track else dist//4
            push((u,v,l),dist+penalty+(0 if direct else dist*2),1 if dx else 2)
        for nl in (l-1,l+1):
            if not(1<=nl<=4 and up[min(l,nl)][i,j] and free[nl][i,j]):continue
            if l>=3:
                # A tiny standalone M3 patch between two vias fails min area.
                o=at
                while prev[o] and prev[o][2]==l:o=prev[o]
                if abs(xs[o[0]]-xs[i])+abs(ys[o[1]]-ys[j])<600:continue
            push((i,j,nl),1550,0)
    else:raise ValueError('no free track inside the selected window')
    nodes=[]
    while at is not None:
        i,j,l=at
        q=[xs[i],ys[j],l]
        if len(nodes)>=2 and sum(1 for u,v,w in zip(nodes[-2],nodes[-1],q) if u==v==w)==2 and nodes[-2][2]==l:
            nodes[-1]=q
        else:nodes.append(q)
        at=prev[at]
    nodes.reverse()
    path=[];length=0;vias=0
    for (x,y,l),(u,v,z) in zip(nodes,nodes[1:]):
        if l!=z:
            need(x==u and y==v and abs(l-z)==1,'bad via')
            l=min(l,z);path.append(f'met{l} ( {x} {y} ) M{l}M{l+1}_PR')
            vias+=1
        else:
            need((x==u)^(y==v),'bad segment')
            length+=abs(u-x)+abs(v-y)
            path.append(f"met{l} ( {min(x,u)} {min(y,v)} ) ( {max(x,u) if x!=u else '*'} {max(y,v) if y!=v else '*'} )")
    # End where the new wire touches the real mux trace. There must be no
    # overlapping DEF segments which a later extractor could double count.
    if d.key=='mx1' and nodes[-1][2]==nodes[-2][2]==1:
        last=shapes([path[-1]])[1]-shapes(r['source'])[1]
        if last.is_empty():
            length-=sum(abs(x-y) for x,y in zip(nodes[-2],nodes[-1]))
            nodes=nodes[:-1];path=path[:-1]
    def record(h,items):
        return h+'\n      + ROUTED '+'\n      NEW '.join(items)+' ;'
    prev=r['old'].splitlines()[0].replace(f'( {name} A ) ','')
    nex=r['new'].splitlines()[0].replace(' + USE',f' ( {name} A ) + USE')
    nw=r['source']+[contact(*start)]+path
    delta=[];areas=[None,83000,None,67600,None,240000,None,240000]
    for l,(old,signal,other) in enumerate(zip(r['scene'],shapes(nw),r['obstacles'])):
        after=signal+region(other)
        if l&1:
            for poly in signal.merged().each():
                need(poly.area()>=areas[l],('min area',l,poly.area(),poly.bbox()))
        delta.append(dict(gain=flatten(after-region(old)),loss=flatten(region(old)-after)))
    records={prior:record(prev,r['keep']),NEW:record(nex,nw)}
    (st/'irq.def').write_text('NETS 2 ;\n'+'\n'.join(records.values())+'\nEND NETS\n')
    out=dict(head=name,pin='A',driver=drive,prior=prior,after=NEW,units='nm',nodes=nodes,
             length=length,vias=vias,lines=path,masks=delta,records=records,box=r['box'],layers=LAYERS,
             options=list(avoid),region=digest(st/'region.json'),router=digest(__file__),patch=digest(st/'irq.def'))
    save(st/'route.json',out)
    print(d.key,length,'nm,',vias,'vias',len(nodes),'nodes',nodes,flush=True)
if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('key',choices=CHIP);ap.add_argument('--avoid',default='[]')
    a=ap.parse_args();route(Design(a.key),json.loads(a.avoid))

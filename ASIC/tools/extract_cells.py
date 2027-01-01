"""Independent SKY130 HD geometry-to-channel mapping for the microscope.

All coordinates are taken from GDS in 1 nm database units. Merge conducting
polygons, split the diffusion at real channel crossings, follow contacts and
metal vias, and biject the resulting graph onto the PDK SPICE subcircuit.
"""
from channels import *
import klayout.db as k
import argparse

# layer, datatype, layer purpose in the SKY130A PDK
LAYER=[(64,20,'nwell'),(93,44,'nsdm'),(94,20,'psdm'),(78,44,'hvtp'),
       (65,20,'diff'),(65,44,'tap'),(66,20,'poly'),(66,44,'licon1'),
       (67,20,'li1'),(67,44,'mcon'),(68,20,'met1'),(68,44,'via'),
       (69,20,'met2'),(69,44,'via2'),(70,20,'met3'),(70,44,'via3'),
       (71,20,'met4'),(71,44,'via4'),(72,20,'met5'),(66,15,'poly.short'),
       (95,20,'npc'),(125,44,'lvtn')]
LABELS={v[2]:i for i,v in enumerate(LAYER)}
CONTACT={7:([4,5,6],8),9:([8],10),11:([10],12),13:([12],14),15:([14],16),17:([16],18)}
CONDUCTORS=(4,5,6,8,10,12,14,16,18)
def box(b):return [b.left,b.bottom,b.right,b.top]
def rects(p):
    if p.is_box():
        yield box(p.bbox())
    else:
        for q in p.decompose_trapezoids():
            if not q.is_box():raise ValueError('Nonrectangular geometry requires a polygon path: '+str(q))
            yield box(q.bbox())

def isomorphism(extracted,model,pinmap):
    """D/S may exchange in a physical MOS. Preserve G, B, type, W/L & multiplicity."""
    def ref(t):return (t.signature,t.g,t.s,t.d)
    reference=list(map(ref,model.mos))
    if len(reference)!=len(extracted):raise ValueError(f'{model.name}: channel count {len(extracted)} vs {len(reference)}')
    def colors(devices):
        color=defaultdict(list)
        for sig,g,s,d in devices:
            color[g].append(('gate',sig))
            color[s].append(('end',sig))
            color[d].append(('end',sig))
        return {n:tuple(sorted(v)) for n,v in color.items()}
    obs=colors(extracted)
    exp=colors(reference)
    if Counter(obs.values())!=Counter(exp.values()):
        print('observed',Counter(x[0] for x in extracted),'reference',Counter(x[0] for x in reference))
        raise ValueError(f'{model.name} different net incidence or physical channel type / dimensions')
    cand={n:[q for q in exp if exp[q]==obs[n] and (pinmap.get(n,q)==q) and
             (q not in model.pins or pinmap.get(n)==q)] for n in obs}
    order=sorted(cand,key=lambda x:(len(cand[x]),-len(obs[x])))
    def normalized(sig,g,s,d):return sig,g,min(s,d),max(s,d)
    ref_counts=Counter(normalized(*t) for t in reference)
    mapping={}
    def consistent():
        counts=Counter(normalized(sig,mapping[g],mapping[s],mapping[d])
                       for sig,g,s,d in extracted if g in mapping and s in mapping and d in mapping)
        return not bool(counts-ref_counts)
    def visit(i):
        if i==len(order):return True
        n=order[i]
        for q in cand[n]:
            if q in mapping.values():continue
            mapping[n]=q
            if consistent() and visit(i+1):return True
            del mapping[n]
        return False
    if not visit(0):raise ValueError(f'{model.name}: no GDS ↔ SPICE bijection')
    by_term=defaultdict(list)
    for t in reversed(model.mos):by_term[normalized(*ref(t))].append(t)
    pairing=[]
    for sig,g,s,d in extracted:
        pairing.append(by_term[normalized(sig,mapping[g],mapping[s],mapping[d])].pop())
    if any(by_term.values()) or len(mapping)!=len(exp):raise ValueError('not a bijection')
    return mapping,pairing

def extract(layout,m,cell=None,raw=False):
    if not cell:cell=layout.cell(CELL+m.name)
    if cell is None:raise ValueError(m.name+' no GDS')
    if abs(layout.dbu-.001)>1e-11:raise ValueError('database units')
    frame=cell.bbox(layout.layer(81,4))
    if frame.empty():frame=cell.bbox(layout.layer(236,0))
    if frame.empty() or frame.left!=0 or frame.bottom!=0:raise ValueError((m.name,str(frame)))
    regs=[k.Region(cell.begin_shapes_rec(layout.layer(a,b))).merged() for a,b,_ in LAYER]
    channels=(regs[4]&regs[6]).merged()
    # Preserve the full masks visually while splitting electrical islands.
    regs[4]=(regs[4]-channels).merged()
    regs[6]=(regs[6]-regs[19]).merged()
    pieces=[]
    layers=defaultdict(list)
    roots=[]
    def add(z,p):
        n=len(pieces);pieces.append((p,z));layers[z].append(n);roots.append(n)
        return n
    def root(n):
        while roots[n]!=n:
            roots[n]=roots[roots[n]];n=roots[n]
        return n
    def at(zz,point):
        hits=[i for z in zz for i in layers[z] if pieces[i][0].inside(point)]
        if len(hits)!=1:raise ValueError((m.name,zz,str(point),'expected one contact',hits))
        return hits[0]
    for layer,region in enumerate(regs):
        if layer not in CONTACT:
            for p in region.each():add(layer,p)
    for z,(below,above) in CONTACT.items():
        for p in regs[z].each():
            pt=p.bbox().center()
            n=add(z,p)
            a=at(below,pt);b=at([above],pt)
            roots[root(n)]=root(a);roots[root(b)]=root(a)
    pinmap={}
    for z in (6,8,10,12,14,16,18):
        for shape in cell.shapes(layout.layer(LAYER[z][0],5)).each():
            if not shape.is_text():continue
            txt=shape.text
            node=root(at([z],k.Point(txt.x,txt.y)))
            if pinmap.setdefault(node,txt.string)!=txt.string:
                raise ValueError((m.name,'short between labels',pinmap[node],txt.string))
    for pin in m.pins:
        if pin in ('VNB','VPB'):continue
        if pin not in pinmap.values():raise ValueError((m.name,'missing pin',pin))
    def covers(z,poly):
        return (k.Region(poly)-regs[z]).is_empty()
    found=[]
    bboxes=[]
    for g in channels.each():
        if not g.is_box():raise ValueError((m.name,'irregular gate',g.to_s()))
        b=g.bbox();ct=b.center()
        # SKY130 HD transistors have horizontal channels including long-L decaps.
        left=root(at([4],k.Point(b.left-1,ct.y)))
        right=root(at([4],k.Point(b.right+1,ct.y)))
        gate=root(at([6],ct))
        p=covers(0,g)
        body='VPB' if p else 'VNB'
        if not covers(2 if p else 1,g):raise ValueError((m.name,'implant',str(b)))
        model='pfet_01v8' if p else 'nfet_01v8'
        if p and covers(3,g):model+='_hvt'
        if not p and covers(21,g):model+='_lvt'
        # SKY130 special_* models use the same primitive with the narrow-width wrapper.
        if b.height()<420:model='special_'+model
        found.append(((model,b.height(),b.width(),body),gate,left,right))
        bboxes.append(box(b))
    mapping,ordered=isomorphism(found,m,pinmap)
    nets=pinmap|mapping
    if m.name.startswith('conb_'):
        endpoints=[]
        for p in regs[19].each():
            b=p.bbox()
            a=root(at([6],k.Point(b.center().x,b.bottom-1)))
            c=root(at([6],k.Point(b.center().x,b.top+1)))
            endpoints.append(frozenset((nets[a],nets[c])))
        if Counter(endpoints)!=Counter(frozenset(t[1:3]) for t in m.other):
            raise ValueError((m.name,'resistor tie mismatch'))
    # Body access in a standard cell is row-shared. Pin labels for the well
    # and substrate are checked here, inter-row continuity belongs to full LVS.
    for pin,sub in [('VNB',59),('VPB',5)]:
        if pin in m.pins:
            labels=[q.text.string for q in cell.shapes(layout.layer(64,sub)).each() if q.is_text()]
            if pin not in labels:raise ValueError((m.name,pin,'missing bulk marker'))
    idx={q:i for i,q in enumerate(m.nodes)}
    mos=[]
    for j,t in enumerate(ordered):
        _,gate,left,right=found[j]
        mos.append(dict(id=t.ident,model=t.model,gate=idx[t.g],drain=idx[t.d],source=idx[t.s],
                bulk=idx[t.b],drainLeft=t.d==nets[left],p=t.p,box=bboxes[j]))
    shapes=[]
    for j,(p,z) in enumerate(pieces):
        net=idx.get(nets.get(root(j)),-1)
        if z==0 and 'VPB' in idx:net=idx['VPB']
        if z in CONDUCTORS and net<0 and z not in (5,):
            if not m.name.startswith(('fill_','tap','decap','diode')):
                raise ValueError((m.name,'unnamed conductor',z,p.to_s()[:90]))
        for box_nm in rects(p):shapes.append([z,net,*box_nm])
    for j,rect in enumerate(bboxes):shapes.append([4,-1,*rect])
    states=vectors(m)
    return dict(name=m.name,width=frame.width(),height=frame.height(),shapes=shapes,mos=mos,
            matched=len(mos),contacts=sum(len(layers[z]) for z in CONTACT),**states)

def main():
    ap=argparse.ArgumentParser()
    ap.add_argument('cells',nargs='*')
    args=ap.parse_args()
    db=library()
    names=sorted(set(args.cells or (used()+['decap_3','decap_4','decap_6','decap_8','decap_12','fill_1','tapvpwrvgnd_1','diode_2',
        'buf_2','buf_4','buf_6','buf_8','buf_12','buf_16','clkbuf_1','clkbuf_2','clkbuf_4','clkbuf_8','clkbuf_16','inv_2','inv_4','inv_8'])))
    layout=k.Layout();layout.read(str(GDS))
    complete={}
    for n in names:
        if n not in db:raise ValueError(n)
        complete[n]=extract(layout,db[n])
    report={'gds':digest(GDS),'spice':digest(SPICE),'models':len(complete),
        'channels':sum(m['matched'] for m in complete.values()),'contacts':sum(m['contacts'] for m in complete.values()),
        'cells':{n:{a:r[a] for a in ('width','height','matched','contacts','static','toggled')} for n,r in complete.items()}}
    out=ASIC/'runs/library'
    out.mkdir(parents=True,exist_ok=True)
    save(out/'cells.json',{'layers':LAYER,'masters':complete},None)
    save(out/'geometry-check.json',report)
    print('PASS GDS-SPICE cell graph bijections:',report['models'],'masters',report['channels'],'MOS',report['contacts'],'contacts')
if __name__=='__main__':main()
